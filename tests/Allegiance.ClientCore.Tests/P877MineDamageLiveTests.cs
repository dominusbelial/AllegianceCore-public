using System.Reflection;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Srv = Allegiance.Server.Server;
using Gm = Allegiance.Server.GameConfig;

namespace Allegiance.ClientCore.Tests;

/// <summary>P877 live proof: a CHASED bot mines its wake and the mine damages
/// its pursuer on the real in-process server. The pursued scout flies with an
/// astern pursuer chasing it plus a wingman making it locally outmatched; the
/// dispenser law drops the prox mine at the ship's position (a dispenser drops
/// at the ship — Igc/dispenserigc.cpp), the pursuer flies through it, and the
/// mine blast damages the pursuer (Sector.ResolveMineDetonations →
/// Ship.ReceiveDamage with the mine's launcher). Also proves the P877 coverage
/// counters light up from real wire traffic (the pursuer's own VictimDamaged
/// unicast attributes the blast to the mine's launcher).</summary>
[Collection("P877Coverage")]
public sealed class P877MineDamageLiveTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL",
        MissionPassword = "pw", FedsrvVer = LogonRequest.MsgVer, Time = 877,
        DwCookie = uint.MaxValue, // NA = first mission (P883: an unknown cookie is DPR_NoMission)
        CrcFileList = -1, SteamAuthTicket = new byte[16],
        SteamAuthTicketLength = 0, SteamID = 8770000000000000000ul, DrmHash = "p877",
    };

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Chased_bot_wake_mine_damages_pursuer()
    {
        Require.Artwork();
        // TF11 — WeaponCoverage.Global is process-wide and the coverage unit
        // test (P877DispenserTests.Coverage_counters_attribute_escape_and_aleph_mine_damage)
        // leaves EscapeMineHits=1 behind. A stale counter satisfied the loop's
        // early-exit and the final hits>0 assertion without this run scoring
        // any hit, so reset it like the BotManager constructor does
        // (BotManager.cs:236).
        WeaponCoverage.Global.BeginRun();
        using var server = new Srv();
        var core0 = StaticCore.Load(IgcReader.ParseFile(Path.Combine(
            ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc")));
        short scoutHull = core0.HullTypes.Values.First(h => h.Name == "Scout").HullId;

        // TF13 — the suite brief's spawn comment said the third spawner call is
        // a wingman; it never happens (every call past the first re-uses the
        // pursuer slot, and only two clients ever join), so the escape gate here
        // is met by LOW HULL, not by being outmatched. First spawned ship = the
        // pursued scout (side 0), nose −Z, in open space; the second = its
        // pursuer (side 1), 400 u dead astern (+Z) facing the same way.
        int spawned = 0;
        Ship botShip = null!, pursuerShip = null!;
        server.ShipSpawner = (core, mission, shipId) =>
        {
            var hull = core.HullTypes.Values.First(h => h.HullId == scoutHull);
            Vector3 basePos = new(750f, 760f, 940f);
            var ship = spawned switch
            {
                0 => botShip = new Ship(shipId, hull, basePos, Vector3.Zero, Orientation.Identity)
                { SideId = mission.Sides[0].Id },
                _ => pursuerShip = new Ship(shipId, hull, basePos + new Vector3(0, 0, 400), Vector3.Zero, Orientation.Identity)
                { SideId = mission.Sides[1].Id },
            };
            spawned++;
            // The pursuers carry guns. The scout's prox-mine dispenser is
            // mounted AFTER its client joined (below) so the real same-side
            // LOADOUT_CHANGE broadcast populates the client's Loadout — at
            // spawn time the mission site is not wired yet.
            if (spawned >= 2)
            {
                var gun = core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Weapon && p.GroupId == 0);
                ship.MountPart(gun, 1, 0, ExpandedPartData.FullyMounted, freeSpawn: true);
            }
            mission.PlaceShip(ship, mission.Sectors[0]);
            return (ship, mission.Sectors[0]);
        };
        server.Boot(new()
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork),
            StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            SideSelectAutoSeatSeconds = 30,
            Games = [new Gm { Name = "P877 wake mines", Map = "XXV_simple.igc", Teams = 2,
                CivIds = [25, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        foreach (var m in server.Missions) m.Stage = MissionStage.Started;

        var mission = server.Missions[0];

        // TF13 — the seats are handed out in LOGON order
        // (Server.Lobby.cs:1123-1127, PendingSideSelect.JoinSeq), and this
        // spawner gives spawn #0 the FRONT slot and spawn #1 the rear slot.
        // Logging both peers on at once races those two logons: the pursuer can
        // take spawn #0 and the bot the rear ship, which inverts the whole
        // premise (the bot then flies full hull, carries the gun instead of the
        // dispenser, and has no pursuer behind it — "never dropped a wake
        // mine", observed 1 run in 40 at load average 14 to 28). So the bot
        // takes its seat and its ship FIRST, then the pursuer joins, and each
        // asks for its own side so the ship the spawner placed for it is the
        // ship it flies (an explicit side keeps the spawner's position:
        // Server.Lobby.cs:4654-4655 only relocates on a side mismatch).
        using var botCs = new ConnectionSession();
        using var pursuerCs = new ConnectionSession();
        botCs.Connect(server.BoundPort, "p877-bot");
        botCs.SendLogonRequest(Request("p877-bot"));
        botCs.SendPositionReq(mission.Sides[0].Id);
        Pump(server, () => botCs.World.MyShipId is not null);
        pursuerCs.Connect(server.BoundPort, "p877-pursuer");
        pursuerCs.SendLogonRequest(Request("p877-pursuer"));
        pursuerCs.SendPositionReq(mission.Sides[1].Id);
        Pump(server, () => pursuerCs.World.MyShipId is not null);
        short botId = botCs.World.MyShipId!.Value, pursuerId = pursuerCs.World.MyShipId!.Value;
        Assert.True(botShip.Id == botId && pursuerShip.Id == pursuerId
                && botShip.SideId == mission.Sides[0].Id && pursuerShip.SideId == mission.Sides[1].Id,
            $"the seats did not land on the ships this harness built (bot session on {botId}, "
            + $"spawned front ship {botShip.Id}/side {botShip.SideId}; pursuer session on {pursuerId}, "
            + $"spawned rear ship {pursuerShip.Id}/side {pursuerShip.SideId})");

        // The dispenser law reads the real mounted inventory.
        botCs.World.PartTypeResolver = id => Catalog.RepresentativeCore().TryBuildExpendableLauncher(id, out var p) ? p : null;
        var botType = typeof(BotManager).GetNestedType("ActiveBot", BindingFlags.NonPublic)!;
        var bot = Activator.CreateInstance(botType, Fields, null,
            ["p877-bot", scoutHull, "fighter", (short)0, (short)0, "combat", 0.0], null)!;
        botType.GetField("Cs", Fields)!.SetValue(bot, botCs);
        botType.GetField("ShipId", Fields)!.SetValue(bot, botId);
        botType.GetField("WingmanBehaviour", Fields)!.SetValue(bot, Showcase.WbbmUseMines);
        botType.GetField("SpawnPending", Fields)!.SetValue(bot, false);

        // The scout's prox-mine dispenser: mounted server-side (FreeSpawn — no
        // purchase path involved); the real same-side LOADOUT_CHANGE broadcast
        // carries it to the bot's own ClientWorld.
        Assert.True(core0.TryBuildExpendableLauncher(59, out var mineType), "prox mine launcher missing from the core");
        botShip.MountPart(mineType, 5, 0, ExpandedPartData.FullyMounted, freeSpawn: true);
        Pump(server, () => botCs.World.Ships.TryGetValue(botId, out var me2) && (me2.Loadout?.Count ?? 0) > 0);
        // The bot is genuinely in danger: chew its hull down server-side so the
        // dispenser law's low-hull danger gate reflects real server state.
        botShip.ReceiveDamage(16, botShip.EffectiveMaxHitPoints() * 0.7f, 1.0,
            botShip.Position, botShip.Position, null);

        // Fly: the bot flees full-throttle along its nose (−Z); the pursuer
        // chases it through the bot's wake. Identical hulls + identical throttle
        // hold the gap (closing-or-holding gate).
        //
        // TF13 — the harness now waits for the two STATES it needs instead of
        // one wall-clock run of everything:
        //   (1) the drop: a mine launched by this bot is really in the bot's own
        //       client world (the server made it from the FM_C_FIRE_EXPENDABLE
        //       the dispenser law sent and the mine broadcast carried it back);
        //   (2) the damage: the pursuer's streamed hull drops below 1 AND the
        //       launcher's own P877 counter scores the escape-mine hit.
        // The 45 s / 20000-tick caps are unchanged; they only stop a runaway.
        bool dropSeen = false;
        long hits = 0;
        int ticks = 0;
        float pursuerHullAtStart = 1f;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        bool Damaged() => pursuerHullAtStart < 1f && hits > 0;
        void Step()
        {
            server.TickSim();
            ticks++;
            lock (botCs.Gate)
            {
                if (botCs.World.Ships.TryGetValue(botId, out var me) && me.Latest is not null
                    && me.StationId < 0)
                    botCs.CommandControls(new ControlData(0f, 0f, 0f, 1f), 0);
            }
            lock (pursuerCs.Gate)
            {
                if (pursuerCs.World.Ships.TryGetValue(pursuerId, out var me) && me.Latest is not null
                    && me.StationId < 0
                    && botCs.World.Ships.TryGetValue(botId, out var prey) && prey.Latest is not null)
                {
                    pursuerHullAtStart = Math.Min(pursuerHullAtStart, me.Latest.HullFraction);
                    pursuerCs.CommandControls(AutopilotSteering.Pursue(
                        prey.Latest.Position, me.Latest.Orientation, prey.Latest.Position), 0);
                }
            }
            // The dispenser law runs on the harness cadence (the manager loop's
            // ~1 Hz decision tick in production).
            if (ticks % 20 == 0)
            {
                TraceDecision(botType, bot, botCs, botId, pursuerId, ticks / 20.0, mission.Sectors[0],
                    botShip, pursuerShip);
                MaybeUseDispensers(bot, botCs, ticks / 20.0);
                if (!dropSeen)
                    lock (botCs.Gate)
                    {
                        dropSeen = botCs.World.Mines.Values.Any(mn => mn.LauncherShipId == botId);
                    }
            }
            // The pursuer's own VictimDamaged unicast is what attributes mine
            // blast damage to the mine's launcher (this bot).
            if (ticks % 40 == 0)
                WeaponCoverage.Global.SweepBot(botCs);   // the LAUNCHER's sweep watches its victims
            hits = WeaponCoverage.Global.EscapeMineHits;
        }
        while (!dropSeen && ticks < 20000 && timer.Elapsed < TimeSpan.FromSeconds(45)) Step();
        while (!Damaged() && ticks < 20000 && timer.Elapsed < TimeSpan.FromSeconds(45)) Step();

        // The last in-loop sweep can predate the final hull drop; sweep once
        // more so the counter assertion reflects this run, not a stale value.
        WeaponCoverage.Global.SweepBot(botCs);
        hits = WeaponCoverage.Global.EscapeMineHits;

        Assert.True(dropSeen, "the chased bot never dropped a wake mine");
        // TF11 — a wake mine can KILL its pursuer: the server re-engages the
        // ship at (near) full hull, so the NEWEST hull snaps back to 1 and is
        // not the evidence. The damage observed at any point during the run is
        // (pursuerHullAtStart is the lowest streamed hull), and the live
        // escape-mine counter below already attributes it to the mine.
        Assert.True(pursuerHullAtStart < 1f,
            $"the pursuer never took wake-mine damage (lowest hull={pursuerHullAtStart})");
        Assert.True(hits > 0, "escape-mine coverage counters never lit up");
        foreach (var line in WeaponCoverage.Global.P877Lines()) Console.WriteLine($"P877-COUNTERS {line}");
    }

    /// <summary>TF13 — one line per decision tick. Prints exactly what
    /// MaybeUseDispensers reads from the bot's own ClientWorld (the rule's inputs)
    /// beside the server's truth: where the two ships and the launcher's mines
    /// really are. Off unless TF13_TRACE=1.</summary>
    private static readonly bool TraceOn = Environment.GetEnvironmentVariable("TF13_TRACE") == "1";

    private static void TraceDecision(Type botType, object bot, ConnectionSession cs,
        short botId, short pursuerId, double now, Sector sector, Ship botShip, Ship pursuerShip)
    {
        if (!TraceOn) return;
        double lastMineAt = (double)botType.GetField("LastMineAt", Fields)!.GetValue(bot)!;
        double escapeUntil = (double)botType.GetField("CombatEscapeUntil", Fields)!.GetValue(bot)!;
        short botSide = (short)botType.GetField("Side", Fields)!.GetValue(bot)!;
        string view;
        bool escape, covered, cooldownOk;
        lock (cs.Gate)
        {
            var world = cs.World;
            var sb = new System.Text.StringBuilder();
            sb.Append($"inGame={world.InGame} my={world.MyShipId} bot={botId}");
            if (!world.Ships.TryGetValue(botId, out var me) || me.Latest is not { } pose)
            {
                sb.Append(" me=absent");
                escape = covered = cooldownOk = false;
            }
            else
            {
                string loadout = string.Join(",", (me.Loadout ?? []).Select(p =>
                    $"{p.PartId}@{p.MountId}:{p.Amount}:{p.FractionMounted:F2}"));
                sb.Append($" station={me.StationId} parent={me.ParentId} sector={me.SectorId}")
                  .Append($" pos={pose.Position.X:F0},{pose.Position.Y:F0},{pose.Position.Z:F0}")
                  .Append($" vel={pose.Velocity.X:F0},{pose.Velocity.Y:F0},{pose.Velocity.Z:F0}")
                  .Append($" hull={pose.HullFraction:F3} shield={pose.ShieldFraction:F3}")
                  .Append($" loadout=[{loadout}]");
                var forward = pose.Orientation.GetForward();
                if (world.Ships.TryGetValue(pursuerId, out var pursuerView) && pursuerView.Latest is { } pv)
                {
                    var toPursuer = pv.Position - pose.Position;
                    sb.Append($" purView=pos {pv.Position.X:F0},{pv.Position.Y:F0},{pv.Position.Z:F0}")
                      .Append($" dist={toPursuer.Length():F1}")
                      .Append($" dotFwd={forward.X * toPursuer.X + forward.Y * toPursuer.Y + forward.Z * toPursuer.Z:F1}")
                      .Append($" open={Showcase.PursuitOpeningSpeed(pv.Position, pv.Velocity, pose.Position, pose.Velocity):F2}")
                      .Append($" purHull={pv.HullFraction:F3} vis={!pursuerView.IsNotVisible} dead={pursuerView.IsDead} sec={pursuerView.SectorId}");
                }
                else sb.Append(" purView=absent");
                int enemies = 0, friends = 1;
                foreach (var s in world.Ships.Values)
                {
                    if (s.SideId < 0 || s.IsNotVisible || s.SectorId != me.SectorId || s.IsDead || s.Latest is null) continue;
                    if (s.SideId == botSide) friends++; else enemies++;
                }
                sb.Append($" enemies={enemies} friends={friends}")
                  .Append($" otherShips=[{string.Join(",", world.Ships.Values.Where(s => s.ShipId != botId)
                        .Select(s => $"{s.ShipId}side{s.SideId}sec{s.SectorId}vis{(s.IsNotVisible ? 0 : 1)}dead{(s.IsDead ? 1 : 0)}"))}]");

                // The rule itself, with this view (the same pure functions the law calls).
                (short PursuerId, float Distance, float Opening)? pursuit = null;
                foreach (var s in world.Ships.Values)
                {
                    if (s.ShipId == botId || s.SideId < 0 || s.SideId == botSide
                        || s.IsNotVisible || s.SectorId != me.SectorId || s.Latest is not { } t || s.IsDead)
                        continue;
                    var toP = t.Position - pose.Position;
                    float distance = toP.Length();
                    if (!Showcase.IsPursuitBehind(forward, toP) || !Showcase.EnemyWithinMineRange(distance)) continue;
                    float opening = Showcase.PursuitOpeningSpeed(t.Position, t.Velocity, pose.Position, pose.Velocity);
                    if (opening >= Showcase.PursuitOpeningTolerance) continue;
                    if (pursuit is { } cur && distance >= cur.Distance) continue;
                    pursuit = (s.ShipId, distance, opening);
                }
                escape = pursuit is not null && Showcase.ShouldEscapeMine(
                    pursuerBehind: true, pursuit.Value.Distance, pursuit.Value.Opening,
                    fleeing: now < escapeUntil,
                    lowHull: pose.HullFraction <= Showcase.EscapeMineLowHullFraction,
                    lowShield: pose.ShieldFraction <= Showcase.EscapeMineLowShieldFraction,
                    outmatched: enemies > friends);
                float spacing = 200f;
                covered = world.Mines.Values.Any(m => m.SideId == botSide && m.ClusterId == me.SectorId
                    && (m.Position - pose.Position).LengthSquared() < spacing * spacing);
                sb.Append($" pursuit={pursuit?.PursuerId.ToString() ?? "none"}")
                  .Append($" fleeing={now < escapeUntil} escapeUntil={escapeUntil:F1}")
                  .Append($" escape={escape} covered={covered}")
                  .Append($" clientMines=[{string.Join(",", world.Mines.Values.Select(m =>
                        $"{m.MineId}launch{m.LauncherShipId}pos{m.Position.X:F0},{m.Position.Y:F0},{m.Position.Z:F0}"))}]");
            }
            cooldownOk = now - lastMineAt >= 3;
            sb.Append($" lastMineAt={lastMineAt:F1} sinceMine={(lastMineAt == double.NegativeInfinity ? -1 : now - lastMineAt):F2} cdOk={cooldownOk}");
            view = sb.ToString();
        }
        var mines = sector.Models.OfType<Mine>().Where(m => ReferenceEquals(m.Launcher, botShip)).ToList();
        string server = $"botSrv={botShip.Position.X:F0},{botShip.Position.Y:F0},{botShip.Position.Z:F0}"
            + $" botFrac={botShip.Fraction:F3} botDead={botShip.Dead}"
            + $" purSrv={pursuerShip.Position.X:F0},{pursuerShip.Position.Y:F0},{pursuerShip.Position.Z:F0}"
            + $" purFrac={pursuerShip.Fraction:F3} purDead={pursuerShip.Dead}"
            + $" gap={(pursuerShip.Position - botShip.Position).Length():F1}"
            + $" srvMines=[{string.Join(",", mines.Select(m =>
                $"{m.Position.X:F0},{m.Position.Y:F0},{m.Position.Z:F0} age={now - m.DeployTime:F2} armed={now >= m.DeployTime + Mine.ArmTimeSeconds}"))}]";
        Console.WriteLine($"TF13-TRACE now={now:F2} {view} | {server}");
    }

    private static void MaybeUseDispensers(object bot, ConnectionSession cs, double now)
    {
        var m = typeof(BotManager).GetMethod("MaybeUseDispensers", BindingFlags.Static | BindingFlags.NonPublic)!;
        m.Invoke(null, [bot, cs, now]);
    }

    private static void Pump(Srv server, Func<bool> done, int maxTicks = 8000)
    {
        int n = 0;
        while (!done() && n < maxTicks) { server.TickSim(); n++; Thread.Sleep(1); }
        Assert.True(done(), "P877 loopback join condition timed out");
    }
}
