using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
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

/// <summary>P1168 — a full infection meter ends the ship and puts a human pilot in the hive.
/// Side 0 is the old side, side 1 the hive; a stock gun named in the test config plays the Lance.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1168ConversionTests
{
    private const int HumanConn = 1, HiveConn = 2, MateConn = 4;

    private static Srv.LiveShip Live(World w, Ship ship) => w.Server.Ships.Single(s => s.Ship == ship);
    private static bool IsPod(Ship s) => s.HullType.HasCapability(DataHullTypeIGC.HabmLifepod);
    private static Station[] Stations(World w, short side) =>
        [.. w.Mission.Sectors.SelectMany(s => s.StationRuntimes).Where(s => s.SideId == side)];
    private static string[] Lines(World w, int conn) =>
        [.. w.SentTo(conn, ChatMessage.Fmid).Select(m => ChatMessage.Decode(m).Message).Where(t => t.Contains("infected"))];
    private static KillShip[] Kills(World w, int conn, Ship victim) =>
        [.. w.SentTo(conn, KillShip.Fmid).Select(m => KillShip.Decode(m)).Where(k => k.ShipId == victim.Id)];
    private static short[] Winners(World w, int conn) =>
        [.. w.SentTo(conn, GameOver.Fmid).Select(m => GameOver.Decode(m).SideWinner)];

    /// <summary>A mate on the human's side, so a conversion does not empty it.</summary>
    private static (Ship Human, Ship Hive, Ship Hive2, Ship Mate) Fight(World w)
    {
        var mate = w.Seat(MateConn, "MATE", 0);
        var (human, hive, hive2) = w.Fight();
        w.Launch(mate, human.Sector!, new Vector3(4000, 5000, 3000));
        w.Tick();
        return (human, hive, hive2, mate);
    }

    private static void AssertInHive(World w, Ship ship)
    {
        Assert.Equal((short)1, ship.SideId);
        Assert.True(IsPod(ship));
        Assert.Contains(Stations(w, 1), s => s.StationId == ship.StationId);
    }

    private static void AssertPodAtHome(Ship ship)
    {
        Assert.Equal((short)0, ship.SideId);
        Assert.True(IsPod(ship));
        Assert.Null(ship.StationId);
        Assert.False(ship.Dead);
    }

    [SkippableFact]
    public void A_full_meter_ejects_the_pilot_and_docks_them_in_the_hive()
    {
        using var w = new World(World.On);
        var (human, hive, _, mate) = Fight(w);
        var (score, wallet) = (Live(w, human).PlayerScore, Live(w, human).Wallet);
        (score.Score, score.Kills, score.Flags) = (500, 7, 2);
        wallet.Money = 300;
        long mateMoney = Live(w, mate).Wallet.Money;
        int hiveKills = Live(w, hive).PlayerScore.Kills;

        w.Hit(human, hive, 0.6f);
        Assert.Equal((short)0, human.SideId);                     // never from inside the hit loop
        Assert.False(IsPod(human));
        w.Tick();

        AssertInHive(w, human);
        Assert.Equal(0, w.Level(human));
        Assert.Contains(w.SentTo(HumanConn, DockedNotify.Fmid), m => DockedNotify.Decode(m).StationId == human.StationId);
        Assert.Equal((500f, 7, 2, 1, 0), (score.Score, score.Kills, score.Flags, score.Ejections, score.Deaths));
        Assert.Equal(hiveKills + 1, Live(w, hive).PlayerScore.Kills);
        Assert.Equal(0, wallet.Money);
        Assert.Equal(mateMoney + 300, Live(w, mate).Wallet.Money);
        w.Tick(40);
        foreach (int conn in new[] { HumanConn, HiveConn, MateConn })
        {
            var kill = Assert.Single(Kills(w, conn, human));
            Assert.Equal((hive.Id, true, false), (kill.IdCredit, kill.BKillCredit, kill.BDeathCredit));
            Assert.Single(w.SentTo(conn, ExplosionEvent.Fmid));
            Assert.Equal("HUMAN was infected and has joined Bravo.", Assert.Single(Lines(w, conn)));
            Assert.All(w.SentTo(conn, ChatMessage.Fmid).Select(m => ChatMessage.Decode(m)).Where(m => m.Message.Contains("infected")),
                m => Assert.Equal((int)ChatTarget.IndividualNoFilter, m.ChatTarget));   // the client hides Everyone in flight
        }
        AssertInHive(w, human);
    }

    [SkippableFact]
    public void Neither_side_learns_the_others_secrets()
    {
        using var w = new World(World.On);
        var (human, hive, _, mate) = Fight(w);
        human.SetCommand(OrderChange.CmdAccepted, mate, OrderChange.CidAttack);
        human.GotoWaypoint = new GotoOrder(GotoKind.Waypoint, human.Sector!.Id, new Vector3(9000, 8000, 7000));
        w.Tick(5);
        w.Hit(human, hive, 0.6f);
        int before = w.SentTo(MateConn, ShipStatusMessage.Fmid).Count;
        w.Tick(60);

        AssertInHive(w, human);
        Assert.Null(human.GotoWaypoint);
        Assert.Null(human.AcceptedShipTarget);
        Assert.Equal(OrderChange.CidNone, human.AcceptedShipCommandId);
        Assert.False(human.SideVisibility.SeenBySide(0));          // the old side no longer sees them as its own
        var hiveStations = Stations(w, 1).Select(s => s.StationId).ToHashSet();
        Assert.DoesNotContain(w.SentTo(MateConn, ShipStatusMessage.Fmid).Skip(before).Select(m => ShipStatusMessage.Decode(m)),
            s => s.ShipId == human.Id && hiveStations.Contains(s.StationId));

        // Team chat follows the new side, both ways.
        Say(w, MateConn, mate, "old side plans");
        Say(w, HiveConn, hive, "hive plans");
        Say(w, HumanConn, human, "hello hive");
        w.Tick(3);
        Assert.False(Heard(w, HumanConn, "old side plans"));
        Assert.True(Heard(w, HumanConn, "hive plans"));
        Assert.True(Heard(w, HiveConn, "hello hive"));
        Assert.False(Heard(w, MateConn, "hello hive"));
    }

    /// <summary>The client drops its map when it changes side: what only the old side found stays secret, and
    /// what the hive finds later arrives, although this peer was told about it once before.</summary>
    [SkippableFact]
    public void An_aleph_only_the_old_side_knew_is_sent_again_when_the_hive_finds_it()
    {
        using var w = new World(World.On);
        var (human, hive, _, _) = Fight(w);
        var aleph = w.Mission.Sectors.SelectMany(s => s.Warps).First(a => !a.SeenBySide(0) && !a.SeenBySide(1));
        int Told() => w.SentTo(HumanConn, ExportWarp.Fmid)      // one message id for every kind of object
            .Count(m => BitConverter.ToInt32(m, 8) == ExportWarp.OtWarp && ExportWarp.Decode(m).Warp.WarpId == aleph.Warp.WarpId);
        aleph.SideVisibility.SetSideVisibility(0, true);
        w.Tick(10);
        Assert.Equal(1, Told());
        w.Hit(human, hive, 0.6f);
        w.Tick(20);
        AssertInHive(w, human);
        Assert.Equal(1, Told());
        aleph.SideVisibility.SetSideVisibility(1, true);
        w.Tick(20);
        Assert.Equal(2, Told());
    }

    private static void Say(World w, int conn, Ship sender, string text) => w.Send(conn, new ChatMessage
    { SidSender = sender.Id, ChatTarget = (int)ChatTarget.Team, OidRecipient = -1, Message = text, CommandID = -1 });
    private static bool Heard(World w, int conn, string text) =>
        w.SentTo(conn, ChatMessage.Fmid).Any(m => ChatMessage.Decode(m).Message == text);

    [SkippableTheory]
    [InlineData("gone before")]
    [InlineData("lost in the tick")]
    [InlineData("full")]
    public void Without_a_seat_in_the_hive_the_pilot_keeps_their_side_in_a_pod(string why)
    {
        using var w = new World(World.On, configure: c => { if (why == "full") c.Games[0].MaxPlayersPerTeam = 2; });
        var (human, hive, _, _) = Fight(w);
        void Raze() { foreach (var s in Stations(w, 1)) w.Mission.Sectors.First(x => x.StationRuntimes.Contains(s)).RemoveStation(s); }
        if (why == "gone before") Raze();
        w.Hit(human, hive, 0.6f);
        if (why == "lost in the tick") Raze();
        w.Tick(3);
        AssertPodAtHome(human);
        Assert.Single(Kills(w, HiveConn, human));
        Assert.Empty(Lines(w, HiveConn));
        Assert.Equal(1, Live(w, human).PlayerScore.Ejections);
    }

    [SkippableFact]
    public void A_computer_pilot_explodes_and_stays()
    {
        using var w = new World(World.On, configure: c => c.PlayLog.BotNames = ["HUMAN"]);
        var (human, hive, _, _) = Fight(w);
        w.Hit(human, hive, 0.6f);
        w.Tick(3);
        AssertPodAtHome(human);
        Assert.Single(Kills(w, HiveConn, human));
        Assert.Empty(Lines(w, HiveConn));

        short wingman = w.Mission.Core.DroneTypes.Values.First(d => d.PilotType == Ship.PilotTypeWingman).DroneTypeId;
        var drone = w.Server.SpawnNpcShip(w.Mission, hive.Sector!, 0, new Vector3(3000, 3000, 6000), wingman);
        drone.ClearLoadout();                                     // its shield would block the infection
        drone.ChangeHull(P1166InfectionMeterTests.Fighter(w.Mission.Core));
        w.Tick();
        w.Hit(drone, hive, 0.6f);
        w.Tick(3);
        Assert.Equal(2, w.Full.Count);
        Assert.Equal((short)0, drone.SideId);
        Assert.Empty(Lines(w, HiveConn));
    }

    [SkippableFact]
    public void A_converted_leader_hands_over_the_team_and_does_not_lead_the_hive()
    {
        using var w = new World(World.On);
        var (human, hive, _, mate) = Fight(w);
        w.Mission.Sides[0].LeaderShipId = human.Id;
        w.Mission.Sides[1].LeaderShipId = hive.Id;
        w.Hit(human, hive, 0.6f);
        w.Tick(3);
        AssertInHive(w, human);
        Assert.Equal(mate.Id, w.Mission.Sides[0].LeaderShipId);
        Assert.Equal(hive.Id, w.Mission.Sides[1].LeaderShipId);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Converting_the_last_human_wins_the_match_for_the_hive_once(bool computerHive)
    {
        using var w = new World(World.On);
        Ship human, attacker;
        if (computerHive)
        {
            human = w.Seat(HumanConn, "HUMAN", 0);
            w.Mission.Stage = MissionStage.Started;
            w.Launch(human, human.Sector!, new Vector3(4000, 3000, 3000));
            attacker = w.Server.SpawnNpcShip(w.Mission, human.Sector!, 1, new Vector3(4600, 3000, 3000));
            w.Tick();
        }
        else (human, attacker, _) = w.Fight();
        var match = w.Mission;
        w.Hit(human, attacker, 0.6f);
        w.Tick(3);
        Assert.Equal(MissionStage.Over, match.Stage);
        Assert.Equal([1], Winners(w, HumanConn));
        Assert.Single(Lines(w, HumanConn));
    }

    [SkippableFact]
    public void A_kill_in_the_filling_tick_wins_and_a_pod_killed_too_moves_nobody()
    {
        using var w = new World(World.On);
        var (human, hive, hive2, _) = Fight(w);
        w.Hit(human, hive, 0.6f);
        w.Hit(human, hive2, 5f, part: (short)(w.Lance + 1));
        Assert.True(IsPod(human));
        w.Hit(human, hive2, 50f, part: (short)(w.Lance + 1));     // and the pod in the same tick
        w.Tick(3);
        Assert.Empty(w.Full);
        Assert.Equal((short)0, human.SideId);
        Assert.Equal(1, Live(w, human).PlayerScore.Deaths);
        Assert.Empty(Lines(w, HiveConn));
    }

    [SkippableFact]
    public void A_gunner_aboard_gets_a_pod_and_stays()
    {
        using var w = new World(World.On);
        var (human, hive, _, mate) = Fight(w);
        mate.ParentShip = human;
        human.AddChildShip(mate);
        w.Tick(2);
        var from = human.Position;
        w.Hit(human, hive, 0.6f);
        w.Tick();
        AssertInHive(w, human);
        Assert.Null(mate.ParentShip);
        Assert.Empty(human.ChildShips);
        AssertPodAtHome(mate);
        Assert.InRange((mate.Position - from).Length(), 30f, 200f);
        var kill = Assert.Single(Kills(w, HiveConn, mate));
        Assert.False(kill.BDeathCredit);
        Assert.Equal((1, 0), (Live(w, mate).PlayerScore.Ejections, Live(w, mate).PlayerScore.Deaths));
    }

    [SkippableFact]
    public void Two_ships_that_fill_in_one_tick_both_convert()
    {
        using var w = new World(World.On);
        w.Seat(5, "THIRD", 0);
        var (human, hive, hive2, mate) = Fight(w);
        w.Hit(human, hive, 0.6f);
        w.Hit(mate, hive2, 0.6f);
        w.Tick(3);
        AssertInHive(w, human);
        AssertInHive(w, mate);
        Assert.Equal(2, Lines(w, HiveConn).Length);
        Assert.Equal(MissionStage.Started, w.Mission.Stage);
    }

    // ── two real clients ─────────────────────────────────────────────────────

    [SkippableFact]
    public void Two_clients_convert_dock_buy_launch_and_shoot_a_former_teammate() => Playthrough(null);

    /// <summary>The same with the prototype core and its own Lance (part 1010, hive civ 150). Private data: set
    /// <c>ALLEGIANCE_CRYSTAL_CORE</c>; skipped without it.</summary>
    [SkippableFact]
    public void Two_clients_play_it_through_with_the_crystal_core()
    {
        string? path = Environment.GetEnvironmentVariable("ALLEGIANCE_CRYSTAL_CORE");
        Skip.If(string.IsNullOrEmpty(path) || !File.Exists(path), "ALLEGIANCE_CRYSTAL_CORE is not set");
        Playthrough(Path.GetFullPath(path!));
    }

    private static void Playthrough(string? core)
    {
        using var w = new World(World.On, configure: c =>
        {
            if (core is null) return;
            c.StaticCore = core;
            c.Games[0].CivIds = [1, 150];
            c.Games[0].ZombieMode!.InfectingPartIds = [1010];
        });
        short lance = core is null ? w.Lance : (short)1010;
        using var victim = Join(w, "VICTIM", 0);
        using var friend = Join(w, "FRIEND", 0);
        var hive = w.Seat(90, "HIVE", 1);
        w.Mission.Stage = MissionStage.Started;
        Ship Own(ConnectionSession s) => w.Server.Ships.Single(x => x.Ship.Id == s.World.MyShipId).Ship;
        var (human, mate) = (Own(victim), Own(friend));
        var sector = human.Sector!;
        w.Launch(human, sector, new Vector3(4000, 3000, 3000));
        w.Launch(mate, sector, new Vector3(4000, 3600, 3000));
        w.Launch(hive, sector, new Vector3(4600, 3000, 3000));
        foreach (var client in new[] { victim, friend })
            Pump(w, () => client.World.Ships.TryGetValue(human.Id, out var seen) && seen.StationId == -1, "both see the victim fly");

        w.Hit(human, hive, 0.6f, part: lance);
        Pump(w, () => victim.World.Ships[human.Id].StationId >= 0, "the victim's client is docked");
        AssertInHive(w, human);
        // P1170: the converted pilot is told once, never "cured", and nobody else is told.
        Pump(w, () => !victim.World.Infection.Active, "the gauge is gone");
        Assert.Equal(InfectionState.HiveNotice, victim.World.Infection.TakeNotice(victim.World.MySideId, matchRunning: true));
        for (int i = 0; i < 20; i++) w.Tick();
        Assert.Null(victim.World.Infection.TakeNotice(victim.World.MySideId, matchRunning: true));
        Assert.Null(friend.World.Infection.TakeNotice(friend.World.MySideId, matchRunning: true));
        short home = victim.World.Ships[human.Id].StationId;
        Assert.Contains(Stations(w, 1), s => s.StationId == home);
        foreach (var client in new[] { victim, friend })
        {
            Pump(w, () => client.World.Events.Chats.Any(c => c.Message.Contains("infected")), "the chat line");
            Assert.Equal((short)1, client.World.Ships[human.Id].SideId);
        }
        Assert.Single(friend.World.Explosions, e => e.ClusterId == sector.Id);   // the victim's client starts a new map
        Assert.NotEqual(home, friend.World.Ships[human.Id].StationId);   // the old side is not told where

        // Buy a fighter with the gun, and launch.
        var hull = w.Mission.Core.HullTypes.Values.OrderBy(h => h.HullId).First(h => !h.HasCapability(DataHullTypeIGC.HabmLifepod)
            && h.HasCapability(DataHullTypeIGC.HabmFighter) && h.CanMountPart(w.Mission.Core.PartTypes[lance]));
        w.Mission.Sides[1].DevelopmentTechs = new TechTreeBitMask([.. Enumerable.Repeat((byte)0xFF, TechTreeBitMask.ByteCount)]);
        w.Server.Ships.Single(s => s.Ship == human).Wallet.Money = 1_000_000;
        victim.SendBuyLoadout(hull.HullId, fLaunch: true, [new ExpandedPartData(lance, 1, 0, ExpandedPartData.FullyMounted)]);
        Pump(w, () => victim.World.Ships[human.Id].StationId == -1, "bought and launched");
        Assert.True(victim.BuyLoadoutAcks.Last() is { FBoughtEverything: true, FLaunch: true });
        Assert.False(IsPod(human));                               // the shop may hand out a successor of the hull
        Assert.Equal(human.HullType.HullId, victim.World.Ships[human.Id].HullId);
        var gun = Assert.Single(human.Parts, p => p.Type.Type is DataPartTypeIGC.Weapon);
        if (core is null) w.Config.Games[0].ZombieMode!.InfectingPartIds = [gun.PartId];   // the shop sells the stock gun's successor
        else Assert.Equal(lance, gun.PartId);

        // Meet the former teammate and hold the trigger.
        var arena = human.Sector!;
        if (mate.Sector != arena) w.Mission.PlaceShip(mate, arena);
        mate.SetFraction(1f);
        for (int i = 0; i < 400 && mate.Fraction >= 1f && !IsPod(mate); i++)
        {
            mate.Position = human.Position + human.Orientation.GetForward() * 150f;
            mate.Velocity = human.Velocity;
            human.StateM |= ShipControlState.AllWeapons;
            w.Tick();
            Thread.Sleep(1);
        }
        Assert.True(mate.Fraction < 1f || IsPod(mate), "no round reached the former teammate");
        Assert.True(w.Level(mate) > 0 || mate.SideId == 1);       // and it infects
    }

    private static ConnectionSession Join(World w, string name, short side)
    {
        var s = new ConnectionSession();
        s.World.MissionCoreResolver = _ => w.Mission.Core;        // a client without the server's core refuses to join
        s.InstalledTerms = needs => new() { Rulesets = Allegiance.Core.Content.KnownRulesets.All, Content = needs.Content };   // MA-042: and says it has it
        s.Connect(w.Server.BoundPort, name);
        s.SendLogonRequest(new LogonRequest
        {
            CharacterName = name, ZoneTicket = null, CDKey = "", MissionPassword = "", FedsrvVer = LogonRequest.MsgVer,
            Time = 1u, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16],
            SteamAuthTicketLength = 0, SteamID = 1ul, DrmHash = "p1168",
        });
        Pump(w, () => s.Ack is not null, "logged on");
        s.SendPositionReq(side);
        Pump(w, () => s.World.MyShipId is { } id && w.Server.Ships.Any(x => x.Ship.Id == id && x.Ship.SideId == side), "seated");
        return s;
    }

    private static void Pump(World w, Func<bool> done, string what)
    {
        for (int i = 0; i < 4000; i++) { if (done()) return; w.Tick(); Thread.Sleep(1); }
        Assert.Fail("timed out: " + what);
    }
}
