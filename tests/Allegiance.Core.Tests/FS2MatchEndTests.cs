using System.Reflection;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>FS2 — every way a match can end (the table in <c>FINAL_SHOT_FS2.md</c>): who wins, when it is said, what is named as the event that
/// decided it, and what is on the server's tape. Side 0 has HUMAN (connection 1), side 1 HIVE and HIVEB (2 and 3).</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class FS2MatchEndTests
{
    private const double Wait = 2;   // short, so that the tests are; the shipped value is 6

    private static World Match(double wait, Action<MissionGoals>? goals = null, ZombieModeConfig? zombie = null, bool tape = true) => new(zombie, configure: c =>
    {
        c.LiveSettings = new() { FinalExplosionSeconds = wait, TimeDilation = "off" };
        c.FinalTape = tape;
        goals?.Invoke(c.Games[0].Goals = new());
    });

    private static Station[] Bases(Mission mission, short side) => [.. mission.Sectors.SelectMany(s => s.StationRuntimes).Where(s => s.SideId == side && !s.Type.HasCapability(DataStationTypeIGC.SabmPedestal))];
    private static object? Hidden(World w, string method, params object?[] args)
        => typeof(Srv).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w.Server, args);

    /// <summary>The steps of Sector's own bookkeeping when a shot takes the last of a base (Sector.cs, "Death bookkeeping").</summary>
    private static void Destroy(Mission mission, Station station, Ship by)
    {
        mission.Sectors.First(s => s.Id == station.ClusterId).RemoveStation(station);
        mission.Site.KillStationEvent(station, by, 1f);
        mission.NotifyStationVictory(station, by);
        mission.Site.SideLostRestartStation(mission, station.SideId);
    }

    /// <summary>The steps of Sector's own when a boarding ship docks at an enemy base, or a capture missile hits.</summary>
    private static void Capture(Mission mission, Station station, Ship by)
    {
        short old = station.SideId;
        mission.Site.CaptureStationEvent(by, station);
        station.Capture(by.SideId!.Value);
        mission.NotifyStationVictory(station, by, captured: true, oldSide: old);
        mission.Site.SideLostRestartStation(mission, old);
    }

    private static void ComeHome(World w, Ship ship, short flag)
    {
        ship.Flag = flag;
        var home = Bases(w.Mission, ship.SideId!.Value)[0];
        Assert.True(ship.Mission!.Site.DockWithStationEvent(ship, new DockStation(home.Data)));
    }

    private static void Die(World w, Ship ship, Ship by)
    {
        ship.ChangeHull(w.Mission.Core.HullTypes[w.Mission.Sides[ship.SideId!.Value].Civilization.Lifepod]);   // their second ship is their pod
        w.Hit(ship, by, 50f);
    }

    /// <summary>The order of everything one client was sent.</summary>
    private static List<byte[]> Sent(World w, uint conn)
    {
        lock (w.Wire) return [.. w.Wire.Where(m => m.Conn == conn).SelectMany(m => FedPacket.Unpack(Convert.FromHexString(m.Hex)).ToArray())];
    }

    private static GameOver? Result(World w, int conn) => w.SentTo(conn, GameOver.Fmid).Select(m => GameOver.Decode(m)).SingleOrDefault();

    private static FinalTape? AskTape(World w, int conn, short subject, ushort version = FinalTape.Version)
    {
        int before = w.SentTo(conn, FinalTapePart.Fmid).Count;
        w.Send(conn, new FinalTapePart { Subject = subject, Version = version });
        List<FinalTapePart> parts = [];
        bool came = SpinWait.SpinUntil(() =>
        {
            w.Tick();
            parts = [.. w.SentTo(conn, FinalTapePart.Fmid).Skip(before).Select(m => FinalTapePart.Decode(m))];
            return parts.Count > 0 && parts.Sum(p => p.Part.Length) == parts[0].Total;
        }, 10_000);
        Assert.True(came, "no answer");
        return parts[0].Total == 0 ? null : FinalTape.Unpack([.. parts.SelectMany(p => p.Part)]);
    }

    private sealed record Row(string Name, FinalEventKind Kind, short Winner, Action<MissionGoals>? Goals, Func<World, Ship, Ship, short> Do, bool Zombie = false, Action<World>? Before = null)
    {
        public override string ToString() => Name;
    }

    /// <summary>HUMAN and HIVE act; the answer is the number of the base or ship the event is about.</summary>
    private static readonly Row[] Rows =
    [
        new("the last base is destroyed", FinalEventKind.BaseDestroyed, 1, null, (w, human, hive) =>
        {
            var bases = Bases(w.Mission, 0);
            foreach (var station in bases) Destroy(w.Mission, station, hive);
            return bases[^1].StationId;
        }),
        new("the last base is captured", FinalEventKind.BaseCaptured, 1, null, (w, human, hive) =>
        {
            var bases = Bases(w.Mission, 0);
            foreach (var station in bases) Capture(w.Mission, station, hive);
            return bases[^1].StationId;
        }),
        new("a base is destroyed: conquest", FinalEventKind.BaseDestroyed, 1, g => g.ConquestPercentage = 60, (w, human, hive) =>
        {
            var station = Flag(w, 0);
            Destroy(w.Mission, station, hive);
            return station.StationId;
        }, Before: w => { Add(w, 0); Add(w, 1); }),
        new("a base is captured: conquest", FinalEventKind.BaseCaptured, 1, g => g.ConquestPercentage = 60, (w, human, hive) =>
        {
            var station = Flag(w, 0);
            Capture(w.Mission, station, hive);
            return station.StationId;
        }, Before: w => { Add(w, 0); Add(w, 1); }),
        new("a base is built: conquest", FinalEventKind.BaseBuilt, 1, g => g.ConquestPercentage = 60, (w, human, hive) =>
        {
            var station = Add(w, 1);
            w.Mission.NotifyStationVictory(station, hive, built: true);
            return station.StationId;
        }),
        new("a base is built: territory", FinalEventKind.BaseBuilt, 1, g => g.TerritoryPercentage = 60, (w, human, hive) =>
        {
            Station station = null!;
            foreach (var sector in w.Mission.Sectors.Where(s => s.StationRuntimes.All(b => b.SideId != 1)).ToArray())
            {
                foreach (var other in sector.StationRuntimes.ToArray()) sector.RemoveStation(other);
                station = Add(w, 1, sector);
            }
            w.Mission.NotifyStationVictory(station, hive, built: true);
            return station.StationId;
        }),
        new("a base is destroyed: territory", FinalEventKind.BaseDestroyed, 1, g => g.TerritoryPercentage = 60, (w, human, hive) =>
        {
            var station = Flag(w, 0);
            Destroy(w.Mission, station, hive);
            return station.StationId;
        }, Before: OneBaseInTheWay),
        new("a base is captured: territory", FinalEventKind.BaseCaptured, 1, g => g.TerritoryPercentage = 60, (w, human, hive) =>
        {
            var station = Flag(w, 0);
            Capture(w.Mission, station, hive);
            return station.StationId;
        }, Before: OneBaseInTheWay),
        new("the kill of a deathmatch", FinalEventKind.ShipDestroyed, 1, g => g.TeamKills = 1, (w, human, hive) => { w.Hit(human, hive, 5f); return human.Id; }),
        new("the last life of the last pilot", FinalEventKind.ShipDestroyed, 1, null, (w, human, hive) => { Die(w, human, hive); return human.Id; },
            Before: w => w.Mission.Lives = 0),
        new("the flag comes home", FinalEventKind.FlagHome, 1, g => g.Flags = 1, (w, human, hive) => { ComeHome(w, hive, 0); return hive.StationId!.Value; }),
        new("a flag comes home and its owner has no place left for it", FinalEventKind.FlagHome, 1, g => g.Flags = 9, (w, human, hive) =>
        {
            foreach (var sector in w.Mission.Sectors)
                foreach (var pedestal in sector.StationRuntimes.Where(s => s.SideId == 0 && s.Type.HasCapability(DataStationTypeIGC.SabmPedestal)).ToArray()) sector.RemoveStation(pedestal);
            ComeHome(w, hive, 0);
            return hive.StationId!.Value;
        }),
        new("the artifact comes home", FinalEventKind.ArtifactHome, 1, g => g.Artifacts = 1, (w, human, hive) => { ComeHome(w, hive, Side.ArtifactSentinelFlag); return hive.StationId!.Value; }),
        new("the last human is infected", FinalEventKind.ShipDestroyed, 1, null, (w, human, hive) => { w.Hit(human, hive, 0.6f); w.Tick(); return human.Id; }, Zombie: true),
    ];

    private static Station Flag(World w, short side) => w.Mission.Sectors.SelectMany(s => s.StationRuntimes).First(s => s.SideId == side && s.StationId >= 20000);
    private static short _next = 20000;
    private static Station Add(World w, short side, Sector? sector = null)
    {
        sector ??= w.Mission.Sectors[0];
        var type = w.Mission.Core.StationTypes.Values.First() with { SabmCapabilities = DataStationTypeIGC.SabmFlag };
        // For the goals of bases only those of the test count.
        foreach (var s in w.Mission.Sectors.SelectMany(s => s.StationRuntimes).ToArray())
            if (s.StationId < 20000 && s.Type.HasCapability(DataStationTypeIGC.SabmFlag) && w.Mission.ConquestEnabled)
                typeof(Station).GetProperty(nameof(Station.Type))!.SetValue(s, s.Type with { SabmCapabilities = (short)(s.Type.SabmCapabilities & ~DataStationTypeIGC.SabmFlag) });
        var station = new Station(new DataStationIGC([0, 0, -1000], [0, 1, 0], [1, 0, 0], [0, 0, 0, 1], sector.Id, side, _next++, type.StationTypeId, 1, 1, "Goal base"), type);
        w.Mission.PlaceStation(station, sector);
        return station;
    }

    /// <summary>Side 1 needs every sector but the home of side 0, and one more base of side 0 stands in its own.</summary>
    private static void OneBaseInTheWay(World w)
    {
        var home = w.Mission.Sectors.First(s => s.StationRuntimes.Any(b => b.SideId == 0));
        var others = w.Mission.Sectors.Where(s => s != home).ToArray();
        foreach (var sector in others)
        {
            foreach (var other in sector.StationRuntimes.Where(b => b.SideId != 1).ToArray()) sector.RemoveStation(other);
            if (sector.StationRuntimes.Count == 0) Add(w, 1, sector);
        }
        Add(w, 0, others[0]);
        w.Mission.Goals = w.Mission.Goals with { TerritoryPercentage = (byte)(100 * others.Length / w.Mission.Sectors.Count) };
        w.Mission.RecomputeConquestAndTerritory(null);
    }

    public static TheoryData<int, double> Every()
    {
        var data = new TheoryData<int, double>();
        for (int i = 0; i < Rows.Length; i++) { data.Add(i, 0); data.Add(i, Wait); }
        return data;
    }

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public void Every_end_with_a_moment_names_it_and_keeps_it(int row, double wait)
    {
        var (name, kind, winner, goals, act, zombie, before) = Rows[row];
        using var w = Match(wait, goals, zombie ? World.On : null);
        var (human, hive, _) = w.Fight();
        before?.Invoke(w);
        w.Tick(40);
        Assert.Null(Result(w, 1));
        var mission = w.Mission;
        double at = w.Server.SimNow;
        short[] sectors = [.. mission.Sectors.Select(s => s.Id)];

        short subject = act(w, human, hive);
        // The rules have decided in this tick; only what is said may wait.
        if (wait > 0)
        {
            w.Tick((int)(wait * 20) - 6);
            Assert.True(Result(w, 1) is null, name);
            Assert.Equal(MissionStage.Started, mission.Stage);
            Assert.Empty(w.SentTo(1, FinalEvent.Fmid));                       // nothing leaves the server before the result
            Assert.Null(AskTape(w, 1, subject));
        }
        for (int i = 0; i < 80 && Result(w, 1) is null; i++) w.Tick();
        Assert.InRange(w.Server.SimNow - at, 0, wait + 0.7);

        foreach (uint conn in new uint[] { 1, 2, 3 })
        {
            Assert.Equal(winner, Result(w, (int)conn)!.SideWinner);
            var sent = Sent(w, conn);
            int over = sent.FindIndex(m => FedMessageHeader.Read(m).Fmid == GameOver.Fmid);
            Assert.Equal(FinalEvent.Fmid, FedMessageHeader.Read(sent[over - 1]).Fmid);
            Assert.Single(sent, m => FedMessageHeader.Read(m).Fmid == FinalEvent.Fmid);
        }
        var what = FinalEvent.Decode(w.SentTo(1, FinalEvent.Fmid)[0]);
        Assert.Equal((kind, subject, hive.Id, "HIVE", (short)1), (what.Kind, what.Subject, what.Actor, what.ActorName, what.Side));
        Assert.InRange(what.Ago, Math.Max(0, wait - 0.3), wait + 0.3);
        Assert.True(what.SubjectName.Length > 0);
        Assert.Contains(what.Sector, sectors);
        if (kind == FinalEventKind.ShipDestroyed)
        {
            Assert.Equal("HUMAN", what.SubjectName);
            Assert.True(what.Blast > 0 && what.Radius > 0);
            Assert.InRange(what.Position.X, 3000, 5000);                    // where the ship was, not where the pod or the pilot is
        }

        w.Tick(60);                                                           // everybody is in the next match by now
        Assert.NotSame(mission, w.Mission);
        var tape = AskTape(w, 1, subject)!;
        Assert.Equal((kind, subject, what.Sector), (tape.What.Kind, tape.What.Subject, tape.Sector));
        Assert.Contains(tape.Frames, f => f.At == tape.At);
        Assert.InRange(tape.Frames[^1].At - tape.At, wait - 0.3, wait + 0.3);
        if (kind == FinalEventKind.ShipDestroyed)
            Assert.Contains(tape.Frames.SelectMany(f => f.Blasts), b => Math.Abs(b.Position.X - what.Position.X) < 100);
        Assert.Null(AskTape(w, 1, subject));                                  // once for each
        Assert.Equal(kind == FinalEventKind.BaseDestroyed, AskTape(w, 2, subject, version: 0) is not null);   // a client from before FS2
    }

    // ---- the ends without a moment ----

    private static readonly (string Name, Action<World> Do)[] Quiet =
    [
        ("the clock", w => { w.Mission.Goals.GameLengthSeconds = 1; w.Mission.CountdownStart = w.Mission.LastUpdate - 5; w.Tick(25); }),
        ("a side resigns", w => Hidden(w, "ApplyResign", w.Mission, new PendingBallot { VotingSideId = 0 })),
        ("a draw is agreed", w => Hidden(w, "DeclareDraw", w.Mission)),
        ("the technology that wins", w => w.Mission.Site.ProsperityArtifactComputed(w.Mission, true, w.Mission.Sides[1])),
        ("the showcase's own deadline", w =>
        {
            var armed = (Dictionary<Mission, (double Deadline, short ArmedBy)>)typeof(Srv).GetField("_researchFinales", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w.Server)!;
            armed[w.Mission] = (w.Server.SimNow, 1);
            w.Tick(3);
        }),
        ("the last pilot leaves", w => { w.Send(1, new QuitMission { ShipId = w.Server.Ships.First(s => s.Ship.SideId == 0).Ship.Id, Reason = QuitSideReason.Quit }); w.Tick(3); }),
    ];

    [SkippableTheory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void An_end_without_a_moment_is_told_at_once_and_has_no_replay(int row)
    {
        using var w = Match(Wait);
        w.Fight();
        w.Tick(20);
        var mission = w.Mission;
        double at = w.Server.SimNow;
        Quiet[row].Do(w);
        Assert.True(Result(w, 2) is not null, Quiet[row].Name);
        Assert.Equal(MissionStage.Over, mission.Stage);
        Assert.InRange(w.Server.SimNow - at, 0, 1.4);
        Assert.Empty(w.SentTo(2, FinalEvent.Fmid));
        w.Tick(40);
        Assert.Null(AskTape(w, 2, 5));
    }

    /// <summary>Three sides: the beaten one is out at once, as native (FedSrv/fsmission.cpp:5318-5427), and the others fight on.</summary>
    [SkippableFact]
    public void A_beaten_side_among_three_does_not_end_the_match()
    {
        using var w = new World(null, configure: c =>
        {
            c.LiveSettings = new() { FinalExplosionSeconds = Wait, DebugMode = false };
            c.FinalTape = true;
            c.Games[0].Teams = 3; c.Games[0].CivIds = [1, 3, 1]; c.Games[0].SideNames = ["Alpha", "Bravo", "Gamma"];
            c.Games[0].Map = ""; c.Games[0].MapGen = new() { Type = "SingleRing" };
        });
        var (human, hive, _) = w.Fight();
        w.Seat(4, "THIRD", 2);
        w.Tick(5);
        foreach (var station in Bases(w.Mission, 0)) Destroy(w.Mission, station, hive);
        w.Tick(60);
        Assert.False(w.Mission.Sides[0].Active);
        Assert.Equal(MissionStage.Started, w.Mission.Stage);
        Assert.Empty(w.SentTo(4, FinalEvent.Fmid));
        Assert.Empty(w.SentTo(1, FinalEvent.Fmid));
    }

    // ---- two at once, and what may change a result that waits ----

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(Wait)]
    public void Of_two_deciding_kills_in_one_tick_the_first_counts(double wait)
    {
        using var w = Match(wait, g => g.TeamKills = 1);
        var (human, hive, _) = w.Fight();
        w.Tick(5);
        w.Hit(human, hive, 5f);
        w.Hit(hive, human, 5f);
        w.Tick((int)(wait * 20) + 10);
        Assert.Equal((short)1, Result(w, 1)!.SideWinner);
        Assert.Equal(human.Id, FinalEvent.Decode(Assert.Single(w.SentTo(1, FinalEvent.Fmid))).Subject);
        w.Tick(40);
        Assert.Equal(human.Id, AskTape(w, 1, human.Id)!.What.Subject);
    }

    [SkippableFact]
    public void A_base_and_a_kill_in_one_tick_give_one_result_and_one_event()
    {
        using var w = Match(Wait, g => g.TeamKills = 1);
        var (human, hive, _) = w.Fight();
        w.Tick(5);
        var bases = Bases(w.Mission, 1);
        foreach (var station in bases) Destroy(w.Mission, station, human);   // side 0 has won
        w.Hit(human, hive, 5f);                                               // too late for side 1
        w.Tick(60);
        Assert.Equal((short)0, Result(w, 1)!.SideWinner);
        var what = FinalEvent.Decode(Assert.Single(w.SentTo(2, FinalEvent.Fmid)));
        Assert.Equal((FinalEventKind.BaseDestroyed, bases[^1].StationId), (what.Kind, what.Subject));
    }

    [SkippableFact]
    public void Nothing_that_happens_while_the_result_waits_changes_it()
    {
        using var w = Match(Wait, g => g.TeamKills = 1);
        var (human, hive, _) = w.Fight();
        w.Tick(5);
        w.Hit(human, hive, 5f);
        w.Tick(5);
        foreach (var station in Bases(w.Mission, 1)) Destroy(w.Mission, station, human);
        Hidden(w, "ApplyResign", w.Mission, new PendingBallot { VotingSideId = 1 });
        Hidden(w, "DeclareDraw", w.Mission);
        Assert.Null(Result(w, 1));
        w.Tick(60);
        Assert.Equal((short)1, Result(w, 1)!.SideWinner);
        Assert.Equal(human.Id, FinalEvent.Decode(Assert.Single(w.SentTo(1, FinalEvent.Fmid))).Subject);
    }

    // ---- off, and where the server looks ----

    [SkippableFact]
    public void Without_the_setting_nothing_is_kept_and_nobody_gets_a_tape()
    {
        using var w = Match(0, g => g.TeamKills = 1, tape: false);
        var (human, hive, _) = w.Fight();
        w.Tick(20);
        w.Hit(human, hive, 5f);
        w.Tick(40);
        Assert.Single(w.SentTo(1, FinalEvent.Fmid));                          // the name of the event is no secret after the result
        Assert.Null(AskTape(w, 1, human.Id));
        var kept = (System.Collections.IEnumerable)typeof(Srv).GetField("_finalTapes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w.Server)!;
        Assert.Empty(kept.Cast<object>());
    }

    [SkippableFact]
    public void Only_sectors_in_which_the_match_can_end_now_are_kept()
    {
        using var w = Match(0, g => { });
        var (human, hive, hive2) = w.Fight();
        var mission = w.Mission;
        var arena = human.Sector!;
        var other = mission.Sectors.First(s => s != arena);
        w.Launch(hive2, other, new(4000, 3000, 3000));
        foreach (var sector in mission.Sectors)                               // the fixture moves ships without taking them out of the old sector
            foreach (var ship in sector.Models.OfType<Ship>().Where(s => s.Sector != sector).ToArray()) { var now = ship.Sector!; sector.Remove(ship); mission.PlaceShip(ship, now); }
        short[] Where(int lately = 0) => [.. w.Server.WhereTheMatchCanEnd(mission, _ => lately).Order()];
        var lastBases = mission.LastRestartBases().Select(b => b.Data.ClusterId).Distinct().Order().ToArray();
        Assert.Equal(lastBases, Where());

        // From here on every side has a second base, so that bases do not count.
        foreach (short side in new short[] { 0, 1 })
        {
            var first = Bases(mission, side)[0];
            mission.PlaceStation(new Station(new DataStationIGC([9000, 0, 0], [0, 1, 0], [1, 0, 0], [0, 0, 0, 1], first.Data.ClusterId, side, (short)(21000 + side), first.Data.StationTypeId, 1, 1, "Second"), first.Type), mission.Sectors.First(s => s.Id == first.Data.ClusterId));
        }
        Assert.Empty(Where());

        // Kills: far from the goal nothing; near it, or as fast as that, the sectors in which they fight.
        mission.Goals.TeamKills = 20;
        Assert.Empty(Where());
        Assert.Equal([arena.Id], Where(lately: 14));
        mission.Sides[1].Kills = 17;
        Assert.Equal([arena.Id], Where());                                    // HIVEB is alone in the other one
        mission.Goals.TeamKills = 0;

        // Flags: only a carrier whose flag would win.
        mission.Goals.Flags = 2;
        hive2.Flag = 0;
        Assert.Equal(mission.Sectors.SelectMany(s => s.StationRuntimes).Any(s => s.SideId == 0 && s.Type.HasCapability(DataStationTypeIGC.SabmPedestal)) ? [] : [other.Id], Where());
        mission.Sides[1].Flags = 1;
        Assert.Equal([other.Id], Where());
        hive2.Flag = null; mission.Goals.Flags = 0;

        // Lives: the last pilots of a side on their last one.
        mission.Lives = 1;
        Assert.Empty(Where());
        w.Server.Ships.First(s => s.Ship == human).PlayerScore.Deaths = 1;
        Assert.Equal([arena.Id], Where());
    }
}
