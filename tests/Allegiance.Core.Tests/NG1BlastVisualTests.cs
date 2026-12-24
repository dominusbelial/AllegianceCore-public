using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Cfg = global::Allegiance.Server.ServerConfig;
using FltBot = global::Allegiance.Bot.Bot;
using Gm = global::Allegiance.Server.GameConfig;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>NG1 — the explosions native draws from <c>clusterIGC.cpp:407</c> for a gun
/// round with blast power (<c>projectileIGC.cpp:131,212</c>) and for an aleph bomb
/// (<c>warpIGC.h:57-87</c>): one per blast, at the right point and sector, and only for
/// viewers who know of the round or the aleph.</summary>
[Collection("LiveNetwork")]
public sealed class NG1BlastVisualTests
{
    // ── simulation: how many, and where ──────────────────────────────────────

    private sealed class Site : IIgcSite
    {
        public readonly List<(Projectile Round, Vector3 Position, float Radius)> Rounds = [];
        public void BlastRoundExplodedEvent(Projectile round, Vector3 position, float blastRadius) =>
            Rounds.Add((round, position, blastRadius));
    }

    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));

    private static DataProjectileTypeIGC BlastType(float lifespan) => Core.Value.ProjectileTypes.Values
        .First(p => p.BlastPower != 0f) with { Power = 1f, BlastPower = 5f, BlastRadius = 120f, Lifespan = lifespan };

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("impact")]
    [InlineData("expiry")]
    [InlineData("both")]
    [InlineData("no-blast-power")]
    public void Round_explodes_exactly_once_at_its_end_point(string kind)
    {
        Require.Artwork();
        var site = new Site();
        var core = Core.Value;
        short civ = core.Civilizations.Keys.Min();
        var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc"))).Clusters[0];
        var mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
            [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], site);
        mission.Stage = MissionStage.Started;
        var sector = mission.Sectors[0];
        var hull = core.HullTypes.Values.Where(h => h.Length >= 4f).MaxBy(h => h.HitPoints);
        float r = 0.5f * hull.Length;
        if (kind != "expiry")
            mission.PlaceShip(new Ship(101, hull, Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 1 }, sector);

        var type = BlastType(kind is "expiry" or "both" ? 0.05f : 5f);
        if (kind == "no-blast-power") type = type with { BlastPower = 0f };
        var start = new Vector3(0f, 0f, -(r + 1f));
        var round = new Projectile(103, sector, type, start, new Vector3(0f, 0f, 100f), new Vector3(0f, 0f, 1f), sector.LastUpdate);
        sector.Add(round);
        for (int i = 0; i < 8; i++) sector.Update(sector.LastUpdate + 0.06);

        Assert.DoesNotContain(round, sector.Models);
        if (kind == "no-blast-power") { Assert.Empty(site.Rounds); return; }
        var blast = Assert.Single(site.Rounds);
        Assert.Same(round, blast.Round);
        Assert.Equal(120f, blast.Radius);                       // e.radius, clusterIGC.cpp:407
        if (kind == "expiry") Assert.Equal(start.Z + 5f, blast.Position.Z, 2);   // 0.05 s at 100 u/s (projectileIGC.cpp:136-137)
        else Assert.InRange(blast.Position.Z, start.Z, start.Z + 6.5f);          // on contact: inside the first 0.06 s step
    }

    // ── live server: who is told ─────────────────────────────────────────────

    private sealed class Seat : IDisposable
    {
        public Srv Server = new();
        public FltBot[] Bots = [new(), new(), new()];           // sides A, B, A
        public Ship[] Ships = [];
        public Mission Mission => Ships[0].Mission!;
        public void Dispose() { foreach (var b in Bots) b.Dispose(); Server.Dispose(); }
        public void Pump(Func<bool> done, int max)
        {
            for (int n = 0; n < max && !done(); n++) { Server.TickSim(); Thread.Sleep(1); }
        }
    }

    private static Seat SeatThree()
    {
        var seat = new Seat();
        int placed = 0;
        seat.Server.ShipSpawner = (core, mission, id) =>
        {
            var hull = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter));
            // The enemy sits far outside scanner range, so it only knows what it is sent.
            var ship = new Ship(id, hull, new Vector3(placed == 1 ? 60000f : 0f, placed * 500f, 0f), Vector3.Zero, Orientation.Identity)
                { SideId = mission.Sides[placed++ % 2].Id };
            mission.PlaceShip(ship, mission.Sectors[0]);
            return (ship, mission.Sectors[0]);
        };
        seat.Server.Boot(new Cfg
        {
            ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            Games = [new Gm { Name = "NG1", Map = "XXV_simple.igc", MapSeed = 1, Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        foreach (var m in seat.Server.Missions) m.Stage = MissionStage.Started;
        for (int i = 0; i < 3; i++)
        {
            int n = i;
            seat.Bots[n].Connect(seat.Server.BoundPort, $"ng1_{n}");
            seat.Bots[n].SendLogonRequest(new LogonRequest
            {
                CharacterName = $"ng1_{n}", ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
                FedsrvVer = LogonRequest.MsgVer, Time = 1u, DwCookie = uint.MaxValue, CrcFileList = -1,
                SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0, SteamID = 99500000000000000ul, DrmHash = "ng1",
            });
            seat.Pump(() => seat.Bots[n].ShipAssignment is not null, 4000);   // one at a time: placement order = bot order
            Assert.NotNull(seat.Bots[n].ShipAssignment);
        }
        seat.Ships = seat.Bots.Select(b => seat.Server.Ships.First(s => s.Ship.Id == b.ShipAssignment!.Ship.ShipId).Ship).ToArray();
        Assert.Equal(seat.Ships[0].SideId, seat.Ships[2].SideId);
        Assert.NotEqual(seat.Ships[0].SideId, seat.Ships[1].SideId);
        return seat;
    }

    private static Projectile Fire(Seat seat, Vector3 at, float lifespan)
    {
        var shooter = seat.Ships[0];
        var sector = shooter.Sector!;
        var round = new Projectile(9001, sector, BlastType(lifespan), at, new Vector3(0f, 10f, 0f), new Vector3(0f, 1f, 0f),
            sector.LastUpdate, shooter);
        sector.Add(round);
        seat.Mission.Site.ProjectileCreatedEvent(round);
        return round;
    }

    private static ExplosionEvent[] Blasts(FltBot bot, int type) => bot.ExplosionEvents.Where(e => e.Type == type).ToArray();

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Blast_round_explosion_reaches_every_viewer_of_the_round_once()
    {
        Require.Artwork();
        using var seat = SeatThree();
        short sector = seat.Ships[0].Sector!.Id;
        Fire(seat, new Vector3(0f, 0f, 3000f), 0.5f);
        seat.Pump(() => seat.Bots.All(b => Blasts(b, ExplosionType.Missile).Length > 0), 1000);
        seat.Pump(() => false, 40);                             // room for a wrong second one
        foreach (var bot in seat.Bots)
        {
            var e = Assert.Single(Blasts(bot, ExplosionType.Missile));
            Assert.Equal(sector, e.ClusterId);
            Assert.Equal(120f, e.Scale);
            Assert.Equal(Vector3.Zero, e.Velocity);
            Assert.True((e.Position - new Vector3(0f, 5f, 3000f)).Length() < 0.1f, $"burnout point, got {e.Position}");
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Blast_round_explosion_is_withheld_from_those_who_never_had_the_round_or_left()
    {
        Require.Artwork();
        using var seat = SeatThree();
        var home = seat.Ships[0].Sector!;
        var away = seat.Mission.Sectors.First(s => s != home);
        // The enemy never sees the cloaked shooter, so it is never sent the round.
        typeof(Ship).GetField("_cloakEmitterActive", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(seat.Ships[0], true);
        Assert.True(seat.Ships[0].IsCloaked && !seat.Ships[0].SeenBySide(seat.Ships[1].SideId!.Value));
        Fire(seat, new Vector3(0f, 0f, 3000f), 1f);
        // The team-mate has the round, then leaves the sector before it explodes.
        seat.Mission.PlaceShip(seat.Ships[2], away);
        typeof(Srv).GetMethod("SendOwnerSetCluster", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(seat.Server, [seat.Ships[2], away]);        // the server's own bookkeeping for a sector change
        seat.Pump(() => Blasts(seat.Bots[0], ExplosionType.Missile).Length > 0, 1000);
        seat.Pump(() => false, 60);
        Assert.Single(Blasts(seat.Bots[0], ExplosionType.Missile));
        Assert.Empty(Blasts(seat.Bots[1], ExplosionType.Missile));
        Assert.Empty(Blasts(seat.Bots[2], ExplosionType.Missile));
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Aleph_bomb_explodes_at_the_right_mouths_for_sides_that_know_the_aleph(bool dual)
    {
        Require.Artwork();
        using var seat = SeatThree();
        short sideA = seat.Ships[0].SideId!.Value, sideB = seat.Ships[1].SideId!.Value;
        var (near, warp) = seat.Mission.Sectors.SelectMany(s => s.Warps.Select(w => (Sector: s, Warp: w)))
            .First(x => x.Warp.Partner() is not null && x.Warp.Destination != x.Sector && !x.Warp.SeenBySide(sideB));
        var far = warp.Partner()!;
        warp.SideVisibility.RevealToSide(sideA);
        far.SideVisibility.RevealToSide(sideA);
        var type = seat.Mission.Core.MissileTypes.Values.First(m => m.HasWarpBombCapability)
            with { EabmCapabilities = (short)(dual ? 0x02 : 0x04) };   // igc.h:772-773
        near.Add(new Missile(9002, near, type, warp.Position, Vector3.Zero, new Vector3(0f, 0f, -1f), near.LastUpdate, seat.Ships[0]));

        var a = new[] { seat.Bots[0], seat.Bots[2] };
        seat.Pump(() => seat.Bots.All(b => b.WarpBombs.Count > 0), 400);
        Assert.All(seat.Bots, b => Assert.Single(b.WarpBombs));
        Assert.All(seat.Bots, b => Assert.Empty(Blasts(b, ExplosionType.BigShip)));   // armed, not yet exploded
        int expected = dual ? 2 : 1;
        seat.Pump(() => a.All(b => Blasts(b, ExplosionType.BigShip).Length >= expected), 1500);
        seat.Pump(() => false, 40);

        foreach (var bot in a)
        {
            var got = Blasts(bot, ExplosionType.BigShip);
            Assert.Equal(expected, got.Length);
            Assert.All(got, e => Assert.Equal(type.BlastRadius, e.Scale));
            Assert.Single(got, e => e.ClusterId == warp.Destination!.Id && e.Position == far.Position);
            Assert.Equal(dual ? 1 : 0, got.Count(e => e.ClusterId == near.Id && e.Position == warp.Position));
        }
        Assert.False(warp.SeenBySide(sideB));                   // still true at the end: the reason side B got nothing
        Assert.Empty(Blasts(seat.Bots[1], ExplosionType.BigShip));
    }
}
