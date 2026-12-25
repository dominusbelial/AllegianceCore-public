using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using FltBot = global::Allegiance.Bot.Bot;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// P169 — Wingman combat AI, Stage 3: aim leading (<c>solveForLead</c>).
/// Native solves where to point so a shot intercepts a MOVING target
/// (<c>src/Igc/common.cpp:121-149</c>), the Wingman turns to that LEAD point and
/// fires within 0.10 rad of it (<c>shipIGC.cpp:2463-2476,2600</c>), with the
/// target's velocity scaled by skill 0.75 (<c>shipIGC.cpp:2359</c>).
///
/// <list type="bullet">
/// <item><b>Discriminator (loopback-free, deterministic)</b> — directly invokes
/// the port's private <see cref="Ship.SolveForLead"/> (via reflection, the same
/// pattern <c>NpcCrossClusterLiveTests</c> already uses for private members) on
/// a geometrically-constructed laterally-moving target and asserts the solved
/// aim direction (a) swings toward the target's motion and (b) ACTUALLY
/// intercepts the target's future position sphere. This fails if lead-solving
/// were removed or incorrect, cleanly and without any sim variance.</item>
/// <item><b>Live loopback gate discriminator</b> — a real Wingman NPC in a
/// booted server starts out facing an enemy that flies across its nose, with a
/// slow projectile whose lead angle is far outside the gate. It must hold fire
/// there, turn, and fire facing the lead point instead of the enemy.</item>
/// </list>
/// Harness mirrors P162's <c>NpcWingmanAttackLiveTests</c>.
/// </summary>
[Collection("LiveNetwork")]
public sealed class NpcWingmanLeadLiveTests
{
    private static readonly string ArtRoot = TestArtRoot.Value;

    // Native's gate is 0.10 rad (shipIGC.cpp:2476,2600). The second number is
    // "clearly outside": the test measures one tick (50 ms) apart from the gate.
    private const float GateAngle = 0.10f;
    private const float ClearlyOutside = 0.20f;
    private const float ShootSkill = 0.75f;   // shipIGC.cpp:2359

    private static StaticCore Core()
    {
        var file = IgcReader.ParseFile(Path.Combine(ArtRoot, "PCore001.igc"));
        if (file.Wrapper != IgcWrapper.VersionAndDataSize)
            throw new InvalidDataException("PCore001.igc is not a static core");
        return StaticCore.Load(file);
    }

    private static Cfg Config(int port = 0) => new()
    {
        ArtPath = ArtRoot,
        StaticCore = "PCore001.igc",
        Port = port,
        UpdatesPerSecond = 20,
        LiveSettings = new() { TimeDilation = "off" },   // a busy machine must not change the tick length
        Games =
        [
            new Gm { Name = "P169 Wingman Lead Test", Map = "XXV_simple.igc", MapSeed = 1, Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] },
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 556u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16],
        SteamAuthTicketLength = 0, SteamID = 55300000000000005ul, DrmHash = "p169wingman",
    };

    private static int Pump(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    private static (Srv Server, Mission Mission, Sector Sector, short NpcSide, short PeerSide, short WingmanDroneId)
        Boot()
    {
        var server = new Srv();
        Mission? mission = null;
        Sector? sector = null;
        short npcSide = 0, peerSide = 0, wingDroneId = 0;

        server.ShipSpawner = (_, m, id) =>
        {
            mission = m;
            sector = m.Sectors[0];
            var core = m.Core;
            peerSide = m.Sides[0].Id;
            npcSide = m.Sides.First(s => s.Id != peerSide).Id;
            wingDroneId = core.DroneTypes.First(kv => kv.Value.PilotType == Ship.PilotTypeWingman).Key;
            var hull = core.HullTypes.Values.OrderByDescending(h => h.ScannerRange).First();
            var ship = new Ship(id, hull, new Vector3(985f, 630f, 618f), Vector3.Zero, Orientation.Identity) { SideId = peerSide };
            m.PlaceShip(ship, sector);
            return (ship, sector);
        };

        server.Boot(Config());
        foreach (var __m in server.Missions) __m.Stage = MissionStage.Started;  // P180: test assumes an immediately-flyable/started mission; bypass the ready-up lobby
        // P178: keep the bot SEATED (no `using` → not disposed at Boot return)
        // so the mission stays Started — the server's win-by-elimination now
        // (correctly) ends a mission when its last player leaves. The server
        // closes this socket at teardown.
        var bot = new FltBot();
        bot.Connect(server.BoundPort, "p169_wingman");
        bot.SendLogonRequest(Request("p169_wingman"));
        Pump(server, () => mission is not null && bot.ShipAssignment is not null, 4000);

        Assert.NotNull(mission); Assert.NotNull(sector);
        Assert.True(wingDroneId != 0, "core must expose a Wingman pilot-type drone");
        return (server, mission!, sector!, npcSide, peerSide, wingDroneId);
    }

    /// <summary>First fightable (dispersion-0, power&gt;0) weapon — used for the
    /// deterministic geometry discriminator where any sane projectile works.</summary>
    private static (DataHullTypeIGC hull, DataPartTypeIGC.Weapon weapon, DataProjectileTypeIGC proj) FirstFightable(StaticCore core)
    {
        foreach (var hull in core.HullTypes.Values
                     .Where(h => h.MaxEnergy > 0 && h.MaxAmmo > 0 && h.Hardpoints.Length > 0 && h.Hardpoints[0].Fixed)
                     .OrderBy(h => h.HullId))
        {
            foreach (var p in core.PartTypes.Values.Where(p => p.EquipmentType == EquipmentType.Weapon)
                         .Select(p => (DataPartTypeIGC.Weapon)p.Type)
                         .Where(w => w.Dispersion == 0f && w.EnergyPerShot <= hull.MaxEnergy)
                         .OrderBy(w => w.EnergyPerShot))
            {
                if (core.ProjectileTypes.TryGetValue(p.ProjectileTypeId, out var pt) && pt.Power > 0f)
                    return (hull, p, pt);
            }
        }
        throw new InvalidOperationException("no fightable hull+weapon in the representative core");
    }

    /// <summary>A mountable weapon whose projectile is the SLOWEST in the core —
    /// maximizes the lead angle (atan(lateralSpeed / projectileSpeed)) for a
    /// given lateral target speed, so the lead-ahead direction visibly exceeds
    /// the 0.90 facing tolerance and the gate genuinely discriminates leading
    /// from raw facing.</summary>
    private static (DataHullTypeIGC hull, DataPartTypeIGC.Weapon weapon, DataProjectileTypeIGC proj) SlowestProjectileWeapon(StaticCore core)
    {
        DataPartTypeIGC.Weapon? best = null;
        DataProjectileTypeIGC bp = default;
        float bs = float.MaxValue;
        foreach (var p in core.PartTypes.Values.Where(p => p.EquipmentType == EquipmentType.Weapon)
                     .Select(p => (DataPartTypeIGC.Weapon)p.Type))
        {
            if (core.ProjectileTypes.TryGetValue(p.ProjectileTypeId, out var pt) && pt.Speed > 0f && pt.Speed < bs)
            {
                bs = pt.Speed; best = p; bp = pt;
            }
        }
        if (best is null)
            throw new InvalidOperationException("no weapon with a projectile in the representative core");
        var hull = core.HullTypes.Values
            .Where(h => h.Hardpoints.Length > 0 && h.Hardpoints[0].Fixed && h.MaxEnergy >= best!.EnergyPerShot)
            .OrderBy(h => h.HullId).First();
        return (hull, best, bp);
    }

    /// <summary>Reflection access to the port's private instance
    /// <c>Ship.SolveForLead</c> (same pattern as the private-member reflection in
    /// <c>NpcCrossClusterLiveTests</c>). Returns the intercept time and fills
    /// <c>dir</c> with the world-space unit lead direction.</summary>
    private static float SolveLead(Ship shooter, Ship target, Weapon weapon, float skill, out Vector3 dir)
    {
        var mi = typeof(Ship).GetMethod("SolveForLead", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Ship.SolveForLead not found");
        var args = new object[] { target, weapon, skill, null! };
        float t = (float)(mi.Invoke(shooter, args) ?? 0f);
        dir = (Vector3)args[3]!;
        return t;
    }

    private static float AngleTo(Ship s, Vector3 worldDir)
        => MathF.Acos(Math.Clamp(-s.Orientation.TimesInverse(worldDir / worldDir.Length()).Z, -1f, 1f));

    /// <summary>⭐ Deterministic discriminator: <c>SolveForLead</c> on a
    /// geometrically-constructed laterally-moving target must produce a lead
    /// direction that (a) swings toward the target's motion and (b) actually
    /// intercepts the target's future position sphere — the round fired along
    /// <c>dir</c> lands on the target's radius at the solved time. Cleanly fails
    /// if lead-solving is removed or wrong; no sim variance.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void SolveForLead_intercepts_a_laterally_moving_target()
    {
        Require.Artwork();
        var core = Core();
        var (hull, weaponType, proj) = FirstFightable(core);

        // Target at the origin drifting +Y at 150 u/s; shooter 500 units out on
        // the −X axis, stationary. Raw line-of-sight is exactly +X; a real lead
        // must swing toward +Y so the shot meets the target as it crosses.
        var shooter = new Ship((short)1, hull, new Vector3(-500f, 0f, 0f), Vector3.Zero, Orientation.Identity);
        var target = new Ship((short)2, hull, Vector3.Zero, new Vector3(0f, 150f, 0f), Orientation.Identity);
        var weapon = new Weapon(shooter, weaponType, proj, 0);

        float t = SolveLead(shooter, target, weapon, skill: 1.0f, out var dir);

        var raw = target.Position - shooter.Position; raw /= raw.Length();   // +X
        float leadY = dir.Y;
        float dot = dir.X * raw.X + dir.Y * raw.Y + dir.Z * raw.Z;
        Console.WriteLine($"P169-GEO: t={t:F3}, projSpeed={proj.Speed:F1}, projAbs={proj.AbsoluteF}, dir=({dir.X:F3},{dir.Y:F3},{dir.Z:F3}), dot(raw)={dot:F3}");

        Assert.True(leadY > 0.06f,
            $"the lead direction must swing toward the target's lateral motion: dir.Y={leadY:F3}");
        Assert.True(dot < 0.996f,
            $"the lead direction must differ measurably from the raw line-of-sight: dot={dot:F3}");

        // True intercept: the round's position at the solved time must sit on the
        // target's radius sphere centred on the target's FUTURE position.
        Vector3 pf = shooter.Position + dir * (proj.Speed * t);
        Vector3 tf = target.Position + target.Velocity * t;
        float radius = 0.5f * hull.Length;
        float gap = (pf - tf).Length();
        Console.WriteLine($"P169-INTERCEPT: |pf - tf|={gap:F3}, targetRadius={radius:F3}");
        Assert.True(MathF.Abs(gap - radius) < 0.601f,
            $"the solved aim must intercept the target's future sphere: |pf-tf|={gap:F3} should ≈ radius {radius:F3}");
    }

    /// <summary>⭐ Live loopback gate discriminator: a real Wingman NPC with a
    /// slow-projectile weapon starts out facing an enemy that flies across its
    /// nose. The enemy is held at one bearing and only its velocity says "moving",
    /// so the lead angle stays put and it cannot fly into an asteroid. A gate on
    /// the raw position fires at once; the lead gate holds, turns, and fires at
    /// the lead point.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Wingman_fire_gate_leads_a_laterally_moving_enemy()
    {
        Require.Artwork();
        var (srv, mission, sector, npcSide, peerSide, wingDroneId) = Boot();
        using (srv)
        {
            var core = mission.Core;
            Vector3 ep = new(600f, 585f, 545f);
            var (fhull, weapon, proj) = SlowestProjectileWeapon(core);
            // A small hull: the solve aims at the target's sphere, so a big one hides the lead.
            var enemy = new Ship((short)5001, fhull, ep, Vector3.Zero, Orientation.Identity) { SideId = peerSide };
            mission.PlaceShip(enemy, sector);

            float fireRange = proj.Speed * proj.Lifespan;
            Vector3 toEnemy = new(fireRange * 0.6f, 0f, 0f);
            Vector3 wp = ep - toEnemy;
            var wingman = srv.SpawnNpcShip(mission, sector, npcSide, wp, wingDroneId);
            Assert.Equal(Ship.PilotTypeWingman, wingman.PilotType);
            // P956 — a spawned Wingman now arrives with its hull's preferred
            // parts (native CreateDrone, Igc/common.cpp:2462-2480). This fixture
            // prescribes its own slow projectile and indexes Weapons[0], so clear
            // the stock loadout first (the explicit-unarmed-ship pattern P872's
            // guard test uses) and pin that the prescribed weapon is the only one.
            wingman.ClearLoadout();
            wingman.ChangeHull(fhull);
            wingman.Energy = fhull.MaxEnergy * 100f;
            wingman.Ammo = 10000;
            wingman.MountWeapon(weapon);
            Assert.Single(wingman.Weapons);

            // Acquire the enemy (ours is nearer than the parked peer at
            // (985,630,618), so the nearest-enemy search must choose it).
            Pump(srv, () => wingman.AttackTarget is not null, 800);
            Assert.Same(enemy, wingman.AttackTarget);

            // Nose on the enemy, at rest: where a gate on the raw position fires.
            var facing = new Orientation();
            facing.Yaw(-MathF.PI / 2);
            wingman.SetOrientation(facing);
            wingman.Velocity = Vector3.Zero;

            int ticks = 0, heldOnRaw = 0;
            const int MaxTicks = 200;   // 10 s of game time
            while (true)
            {
                enemy.Position = wingman.Position + toEnemy;
                enemy.Velocity = new(0f, 0.868f * proj.Speed, 0f);
                SolveLead(wingman, enemy, wingman.Weapons[0], ShootSkill, out var leadDir);
                float rawAngle = AngleTo(wingman, toEnemy), leadAngle = AngleTo(wingman, leadDir);

                srv.TickSim();
                Assert.Same(enemy, wingman.AttackTarget);
                Assert.False(enemy.Dead, "the enemy must live: nothing on the map may decide this test");
                bool firing = (wingman.StateM & ShipControlState.AllWeapons) != 0;
                if (rawAngle <= GateAngle && leadAngle > ClearlyOutside)
                {
                    heldOnRaw++;
                    Assert.False(firing, $"tick {ticks}: fired at the enemy's raw position (raw {rawAngle:F3} rad, lead {leadAngle:F3} rad)");
                }
                if (firing)
                {
                    Console.WriteLine($"P169-SNAP: fired at tick {ticks}, raw={rawAngle:F3}, lead={leadAngle:F3}, heldOnRaw={heldOnRaw}");
                    Assert.True(leadAngle <= ClearlyOutside, $"fired {leadAngle:F3} rad off the lead point");
                    Assert.True(rawAngle > ClearlyOutside, $"fired while still facing the raw position ({rawAngle:F3} rad)");
                    break;
                }
                Assert.True(++ticks < MaxTicks, $"never fired: raw {rawAngle:F3} rad, lead {leadAngle:F3} rad");
            }
            Assert.True(heldOnRaw > 0, "the Wingman never faced the raw position, so holding fire there was not tested");
        }
    }
}
