using System.Reflection;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>P1189 — the Cure Lance: P1166's meter and P1168's conversion the other way round. Side 0 is the human side,
/// side 1 the hive. On the stock core two stock part ids play the two Lances.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1189CureTests
{
    private const string Key = "p1189-bot-key-for-tests";
    private const int Human = 1, Hive = 2, Mate = 3;

    /// <summary>HUMAN and MATE against a hive with one bot (<c>mcp-hive</c>).</summary>
    private sealed class Match : IDisposable
    {
        public readonly World W;
        public readonly Ship H, M, B;
        public short Cure => (short)(W.Lance + 1);
        public short Other => (short)(W.Lance + 2);

        public Match(bool vsAi = false, bool mate = true, bool bot = true, double grace = 0, Action<ServerConfig>? configure = null)
        {
            var rules = World.On;
            rules.CuringPartIds = [(short)(P1166InfectionMeterTests.Gun(P1166InfectionMeterTests.Core.Value).PartId + 1)];
            W = new World(rules, configure: c =>
            {
                if (bot) c.BotAuthenticationSecret = Key;
                if (grace > 0) c.Reconnect = new() { Enabled = true, GraceSeconds = grace };
                if (vsAi) c.Games[0].HumansVsAi = new() { HumanSide = 0, AiSide = 1 };
                configure?.Invoke(c);
            });
            H = Join(Human, "HUMAN", 0);
            M = mate ? Join(Mate, "MATE", 0) : null!;
            B = Join(Hive, "mcp-hive", 1, bot ? Key : "");
            W.Mission.Stage = MissionStage.Started;
            int n = 0;
            foreach (var ship in new[] { H, M, B }) if (ship is not null) W.Launch(ship, H.Sector!, new Vector3(4000 + 600 * n++, 3000, 3000));
            W.Tick(2);
        }

        public short Logon(int conn, string name, string key = "", uint token = 7)
        {
            W.Send(conn, new LogonRequest { CharacterName = name, CDKey = key, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, DwCookie = uint.MaxValue,
                SteamAuthTicket = new byte[16], ResumeToken = token, Terms = new() { Rulesets = KnownRulesets.All } });
            var ack = LogonAck.Decode(W.SentTo(conn, LogonAck.Fmid)[^1]);
            Assert.True(ack.FValidated, ack.CharNameOrFailureReason);
            return ack.ShipID;
        }
        public void Ask(int conn, short side) { W.Send(conn, new PositionReq { SideId = side }); W.Tick(3); }
        public Ship Join(int conn, string name, short side, string key = "")
        {
            short id = Logon(conn, name, key);
            Ask(conn, side);
            return W.Server.Ships.First(s => s.Ship.Id == id).Ship;
        }
        public DelPositionReqReason[] Refusals(int conn) => [.. W.SentTo(conn, DelPositionReq.Fmid).Select(m => DelPositionReq.Decode(m).Reason)];
        public string[] Lines(int conn, string word = "cured") =>
            [.. W.SentTo(conn, ChatMessage.Fmid).Select(m => ChatMessage.Decode(m).Message).Where(t => t.Contains(word))];
        public InfectionUpdate[] Told(int conn) => [.. W.SentTo(conn, InfectionUpdate.Fmid).Select(m => InfectionUpdate.Decode(m))];
        public void Fly(Ship ship) { W.Launch(ship, B.Sector ?? ship.Mission!.Sectors[0], new Vector3(4000, 6000 + 100 * (ship.Id % 10), 3000)); W.Tick(2); }
        /// <summary>Converted, and flying a hive fighter again.</summary>
        public void Convert(Ship ship)
        {
            W.Hit(ship, B, 0.6f);
            W.Tick(2);
            Assert.Equal((short?)1, ship.SideId);
            Fly(ship);
        }
        public void CureHit(Ship ship, float share) => W.Hit(ship, M, share, Cure);
        public void Raze(short side)
        {
            foreach (var sector in W.Mission.Sectors)
                foreach (var station in sector.StationRuntimes.Where(s => s.SideId == side).ToArray()) sector.RemoveStation(station);
        }
        public void Drop(int conn, int ticks = 2) { W.Server.TestHandleTransportEvent(2, new ConnectionId((uint)conn), null); W.Tick(ticks); }
        public void Quit(int conn) { W.Send(conn, new Logoff()); W.Tick(2); }
        public Ship Now(int conn) => W.Server.TestSnapshotPeers().First(p => p.Conn == new ConnectionId((uint)conn)).Ship;
        public void Dispose() => W.Dispose();
    }

    private static bool IsPod(Ship s) => s.HullType.HasCapability(DataHullTypeIGC.HabmLifepod);

    private static void AssertHome(Match m, Ship ship)
    {
        Assert.Equal((short?)0, ship.SideId);
        Assert.True(IsPod(ship));
        Assert.Contains(m.W.Mission.Sectors.SelectMany(s => s.StationRuntimes), s => s.SideId == 0 && s.StationId == ship.StationId);
    }

    private static void AssertPodInHive(Ship ship)
    {
        Assert.Equal(((short?)1, true, (short?)null, false), (ship.SideId, IsPod(ship), ship.StationId, ship.Dead));
    }

    // ── there and back ───────────────────────────────────────────────────────

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Convert_cure_convert_and_cure_again(bool vsAi)
    {
        using var m = new Match(vsAi);
        for (int round = 1; round <= 2; round++)
        {
            m.Convert(m.H);
            Assert.Equal(round, m.Lines(Mate, "infected").Length);
            var score = m.W.Server.Ships.Single(s => s.Ship == m.H).PlayerScore;
            score.Score = 500;
            m.CureHit(m.H, 0.3f);
            Assert.Equal(0.6, m.W.Level(m.H), 3);
            m.CureHit(m.H, 0.3f);
            Assert.False(IsPod(m.H));                             // never from inside the hit loop
            m.W.Tick(2);
            AssertHome(m, m.H);
            Assert.Equal(500f, score.Score);
            Assert.Equal(0, m.W.Level(m.H));
            foreach (int conn in new[] { Human, Mate, Hive }) Assert.Equal(round, m.Lines(conn).Length);
            Assert.Equal("HUMAN was cured and is back home with Alpha.", m.Lines(Hive)[^1]);
            m.Fly(m.H);
        }
        Assert.Equal([false, true, false, true], m.W.Full.Select(f => f.Cure));
        Assert.Equal(MissionStage.Started, m.W.Mission.Stage);
    }

    [SkippableFact]
    public void The_cure_fades_holds_and_ends_at_a_dock_by_the_rule_of_the_infection()
    {
        using var m = new Match();
        m.Convert(m.H);
        m.CureHit(m.H, 0.1f);                                     // 20 %: three seconds, then 12 s to nothing
        m.W.Tick(9 * 20);
        Assert.Equal(0.1, m.W.Level(m.H), 2);
        m.W.Tick(7 * 20);
        Assert.Equal(0, m.W.Level(m.H));
        Assert.Equal(InfectionReason.Faded, m.Told(Human)[^1].Reason);
        m.CureHit(m.H, 0.3f);
        m.W.Tick(400);
        Assert.Equal(0.6, m.W.Level(m.H), 3);
        var hive = m.W.Mission.Sectors.SelectMany(s => s.Stations).First(s => s.SideId == 1);
        m.W.Mission.Site.DockWithStationEvent(m.H, new DockStation(hive));
        m.W.Tick(2);
        Assert.Equal((0d, (short?)1), (m.W.Level(m.H), m.H.SideId));
        Assert.Equal(InfectionReason.Docked, m.Told(Human)[^1].Reason);
    }

    // ── what does not count ──────────────────────────────────────────────────

    [SkippableFact]
    public void Each_gun_works_only_in_its_own_direction()
    {
        using var m = new Match(bot: false, configure: c => c.Games[0].AllowFriendlyFire = true);
        var born = m.B;                                           // a human who started in the hive
        m.CureHit(m.H, 0.01f);                                    // an ally, with friendly fire on
        m.W.Hit(m.H, m.B, 0.1f, m.Cure);                          // a Cure Lance in hive hands does not infect
        Assert.Equal(0, m.W.Level(m.H));
        m.CureHit(born, 0.6f);                                    // never converted: only a strong gun
        m.W.Tick(2);
        Assert.Equal(((short?)1, 0d, false), (born.SideId, m.W.Level(born), IsPod(born)));

        m.Convert(m.H);
        foreach (short part in new[] { m.W.Lance, m.Other })      // a captured hive Lance, and any other gun
        {
            m.W.Hit(m.H, m.M, 0.3f, part);
            Assert.Equal(0, m.W.Level(m.H));
        }
        m.W.Hit(m.H, m.B, 0.1f, m.Cure);                          // a hive mate cannot cure
        Assert.Equal(0, m.W.Level(m.H));
        m.W.Tick(2);
        m.Fly(m.H);
        m.CureHit(m.H, 0.3f);
        m.W.Hit(m.H, m.M, 0.05f, m.W.Lance);                      // one meter: the infection cannot join it
        Assert.True(m.W.Server.InfectionOf(m.H) is { Cure: true, Level: > 0.59 and < 0.61, HiveSideId: 0 });
        Assert.Single(m.W.Full);
    }

    [SkippableFact]
    public void Bots_and_drones_of_the_hive_are_only_hurt()
    {
        using var m = new Match(vsAi: true);
        m.CureHit(m.B, 0.6f);
        m.W.Tick(2);
        Assert.Equal(((short?)1, false), (m.B.SideId, IsPod(m.B)));
        Assert.Equal(0.4f, m.B.Fraction, 1);
        short wingman = m.W.Mission.Core.DroneTypes.Values.First(d => d.PilotType == Ship.PilotTypeWingman).DroneTypeId;
        var drone = m.W.Server.SpawnNpcShip(m.W.Mission, m.B.Sector!, 1, new Vector3(3000, 3000, 6000), wingman);
        drone.ClearLoadout();
        drone.ChangeHull(P1166InfectionMeterTests.Fighter(m.W.Mission.Core));
        m.W.Tick();
        m.CureHit(drone, 0.6f);
        m.W.Tick(2);
        Assert.Equal((short?)1, drone.SideId);
        Assert.Empty(m.W.Full);
        Assert.Empty(m.Lines(Mate));
        Assert.Empty(m.Told(Hive));
    }

    // ── the awkward moments ──────────────────────────────────────────────────

    [SkippableFact]
    public void A_kill_in_the_curing_tick_wins_and_the_pilot_stays_in_the_hive()
    {
        using var m = new Match();
        m.Convert(m.H);
        m.CureHit(m.H, 0.6f);
        m.W.Hit(m.H, m.M, 5f, m.Other);
        m.W.Tick(3);
        AssertPodInHive(m.H);
        Assert.Single(m.W.Full);                                  // the infection only
        Assert.Empty(m.Lines(Mate));
        m.Fly(m.H);
        Assert.Equal(0, m.W.Level(m.H));
        m.CureHit(m.H, 0.6f);                                     // and a cure still works afterwards
        m.W.Tick(2);
        AssertHome(m, m.H);
    }

    [SkippableTheory]
    [InlineData("no base")]
    [InlineData("lost in the tick")]
    [InlineData("full")]
    public void Without_a_seat_at_home_the_pilot_loses_the_ship_and_stays_in_the_hive(string why)
    {
        using var m = new Match(configure: c => { if (why == "full") c.Games[0].MaxPlayersPerTeam = 2; });
        m.Convert(m.H);
        if (why == "full") m.Join(5, "NEWCOMER", 0);
        if (why == "no base") m.Raze(0);
        m.CureHit(m.H, 0.6f);
        if (why == "lost in the tick") m.Raze(0);
        m.W.Tick(3);
        AssertPodInHive(m.H);
        Assert.Empty(m.Lines(Mate));
        Assert.Equal(2, m.W.Full.Count);
    }

    [SkippableFact]
    public void A_cured_commander_hands_over_the_hive_and_does_not_lead_at_home()
    {
        using var m = new Match();
        m.Convert(m.H);
        m.W.Mission.Sides[1].LeaderShipId = m.H.Id;
        Assert.Equal(m.M.Id, m.W.Mission.Sides[0].LeaderShipId);
        m.CureHit(m.H, 0.6f);
        m.W.Tick(3);
        AssertHome(m, m.H);
        Assert.Equal((m.M.Id, m.B.Id), (m.W.Mission.Sides[0].LeaderShipId, m.W.Mission.Sides[1].LeaderShipId));
    }

    /// <summary>An empty side loses, as always: the last player to be cured out of the hive wins the match for the humans.
    /// A connected bot keeps the hive going.</summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Curing_the_last_hive_human(bool botStays)
    {
        using var m = new Match();
        m.Convert(m.H);
        var match = m.W.Mission;
        if (!botStays) { m.Quit(Hive); Assert.Equal(MissionStage.Started, match.Stage); }
        m.CureHit(m.H, 0.6f);
        m.W.Tick(3);
        Assert.Single(m.Lines(Human));
        Assert.Equal(botStays ? MissionStage.Started : MissionStage.Over, match.Stage);
        if (botStays) AssertHome(m, m.H);
        else Assert.Equal([(short)0], m.W.SentTo(Mate, GameOver.Fmid).Select(b => GameOver.Decode(b).SideWinner));
    }

    // ── leaving and coming back (P1168b) ─────────────────────────────────────

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cured_pilot_who_quits_comes_back_human(bool vsAi)
    {
        using var m = new Match(vsAi);
        m.Convert(m.H);
        m.CureHit(m.H, 0.6f);
        m.W.Tick(2);
        m.Quit(Human);
        m.Logon(11, "HUMAN");
        m.Ask(11, 1);
        Assert.Equal([vsAi ? DelPositionReqReason.BotsOnTeam0Only : DelPositionReqReason.NoDefections], m.Refusals(11));
        m.Ask(11, 0);
        var ship = m.Now(11);
        Assert.Equal((short?)0, ship.SideId);
        m.Fly(ship);
        Assert.Equal(0, m.W.Level(ship));
        m.Convert(ship);
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cure_that_fills_while_the_pilot_is_away_brings_them_home(bool vsAi)
    {
        using var m = new Match(vsAi, grace: 5);
        m.Convert(m.H);
        m.CureHit(m.H, 0.3f);
        m.Drop(Human);
        m.CureHit(m.H, 0.3f);
        m.W.Tick(2);
        Assert.Single(m.Lines(Mate));
        Assert.Equal(0, m.W.Server.ReconnectParkedShipCount);
        m.Logon(11, "HUMAN");
        m.Ask(11, 0);
        Assert.Empty(m.Refusals(11));
        Assert.Equal((short?)0, m.Now(11).SideId);
    }

    [SkippableFact]
    public void Quitting_is_no_way_out_of_a_cure_either()
    {
        using var m = new Match(vsAi: true);
        m.Convert(m.H);
        m.CureHit(m.H, 0.35f);
        m.W.Tick();
        m.Quit(Human);
        m.W.Tick(100);
        var ship = m.Join(11, "HUMAN", 1);
        m.Fly(ship);
        Assert.True(m.Told(11)[^1] is { LevelPercent: >= 69 and <= 70, Cure: true, Carried: true, HiveSideId: 0 });
        m.CureHit(ship, 0.2f);
        m.W.Tick(2);
        AssertHome(m, ship);
        m.Fly(ship);
        Assert.Equal(0, m.W.Level(ship));
    }

    [SkippableFact]
    public void With_the_hive_gone_a_half_cured_pilot_is_seated_at_home_and_clean()
    {
        using var m = new Match(vsAi: true);
        m.Convert(m.H);
        m.CureHit(m.H, 0.35f);
        m.W.Tick();
        m.Quit(Human);
        m.Raze(1);
        var ship = m.Join(11, "HUMAN", 0);
        m.Fly(ship);
        Assert.Equal(((short?)0, 0d), (ship.SideId, m.W.Level(ship)));
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void After_a_cure_the_next_match_starts_human(bool vsAi)
    {
        using var m = new Match(vsAi);
        m.Convert(m.H);
        m.CureHit(m.H, 0.6f);
        m.W.Tick(2);
        typeof(Srv).GetMethod("DeclareGameOver", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(m.W.Server, [m.W.Mission, (short)1, "test"]);
        m.W.Tick(5);
        Assert.Equal(((short?)0, (short?)1), (m.Now(Human).SideId, m.Now(Hive).SideId));
    }

    // ── the gauge ────────────────────────────────────────────────────────────

    [SkippableFact]
    public void Only_the_pilot_being_cured_is_told_and_before_the_side_change()
    {
        using var m = new Match();
        m.Convert(m.H);
        int before = m.Told(Human).Length;
        m.CureHit(m.H, 0.3f);
        m.W.Tick(5);
        m.CureHit(m.H, 0.3f);
        m.W.Tick(2);
        var told = m.Told(Human).Skip(before).ToArray();
        Assert.All(told[..^1], t => Assert.Equal((true, (short)0, m.H.Id), (t.Cure, t.HiveSideId, t.ShipId)));
        Assert.Equal((100, InfectionReason.Death), (told[^2].LevelPercent, told[^1].Reason));
        Assert.Empty(m.Told(Mate));
        Assert.Empty(m.Told(Hive));
        var order = m.W.Wire.Where(p => p.Conn == Human).SelectMany(p => FedPacket.Unpack(Convert.FromHexString(p.Hex))).ToList();
        int full = order.FindLastIndex(b => FedMessageHeader.Read(b).Fmid == InfectionUpdate.Fmid && InfectionUpdate.Decode(b).LevelPercent == 100);
        int home = order.FindLastIndex(b => FedMessageHeader.Read(b).Fmid == JoinSide.Fmid && JoinSide.Decode(b) is { SideId: 0 } j && j.ShipId == m.H.Id);
        Assert.True(full >= 0 && home > full, $"{full}, {home}");
    }

    // ── settings ─────────────────────────────────────────────────────────────

    [Fact]
    public void Settings()
    {
        Assert.Equal([1011], new ZombieModeConfig().CuringPartIds);
        new ZombieModeConfig { Enabled = true, CuringPartIds = [] }.Validate();
        foreach (short[] bad in new short[][] { [-1], [1010], [1011, 1010], null! })
            Assert.Throws<InvalidDataException>(new ZombieModeConfig { CuringPartIds = bad }.Validate);
    }

    // ── the crystal core: who may buy it ─────────────────────────────────────

    private static World Crystal(bool zombie, Action<ServerConfig>? configure = null) => new(new ZombieModeConfig { Enabled = zombie }, configure: c =>
    {
        c.StaticCore = P1189ModeOffPinTests.CrystalCore.Value;
        c.Games[0].CivIds = [1, 150];
        c.Games[0].ZombieMode!.InfectingPartIds = [1010];
        configure?.Invoke(c);
    });

    private static bool MayBuy(Mission mission, int side) => TechTreeBitMask.FromBytes(mission.Core.PartTypes[1011].TtbmRequired)
        .IsSubsetOf(mission.Sides[side].Techs);

    [SkippableTheory]
    [InlineData("on", true, false)]
    [InlineData("off", false, false)]
    [InlineData("no cure", false, false)]
    [InlineData("two human races", true, true)]
    [InlineData("vs ai", true, false)]                            // both sides are human races; only side 0 is the human side
    [InlineData("no research", true, false)]
    public void The_human_side_is_offered_the_gun_in_zombie_games_only(string game, bool side0, bool side1)
    {
        Require.Artwork();
        using var w = Crystal(game != "off", c =>
        {
            if (game is "two human races" or "vs ai") c.Games[0].CivIds = [1, 3];
            if (game == "no cure") c.Games[0].ZombieMode!.CuringPartIds = [];
            if (game == "no research") c.Games[0].AllowDevelopments = false;
            if (game != "vs ai") return;
            c.BotAuthenticationSecret = Key;
            c.Games[0].HumansVsAi = new() { HumanSide = 0, AiSide = 1 };
        });
        w.Tick();
        Assert.Equal((side0, side1), (MayBuy(w.Mission, 0), MayBuy(w.Mission, 1)));
        w.Seat(1, "ONE", 0);
        typeof(Srv).GetMethod("DeclareGameOver", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w.Server, [w.Mission, (short)1, "test"]);
        w.Tick(5);
        Assert.Equal((side0, side1), (MayBuy(w.Mission, 0), MayBuy(w.Mission, 1)));   // the next match too
    }

    // ── two real clients, the real guns ──────────────────────────────────────

    /// <summary>Convert, buy a Cure Lance in the shop, shoot the converted pilot home with it, convert them again.</summary>
    [SkippableFact]
    public void Two_clients_play_it_with_the_crystal_core()
    {
        Require.Artwork();
        using var w = Crystal(zombie: true);
        using var victim = Client(w, "VICTIM", 0);
        using var friend = Client(w, "FRIEND", 0);
        var hive = w.Seat(90, "HIVE", 1);
        w.Mission.Stage = MissionStage.Started;
        Ship Own(ConnectionSession s) => w.Server.Ships.Single(x => x.Ship.Id == s.World.MyShipId).Ship;
        var (pilot, mate) = (Own(victim), Own(friend));
        var sector = pilot.Sector!;
        w.Launch(pilot, sector, new Vector3(4000, 3000, 3000));
        w.Launch(hive, sector, new Vector3(4600, 3000, 3000));
        Pump(w, () => victim.World.Ships.TryGetValue(pilot.Id, out var s) && s.StationId == -1, "flying");

        void Infect()
        {
            w.Hit(pilot, hive, 0.6f, 1010);
            Pump(w, () => victim.World.MySideId == 1 && victim.World.Ships[pilot.Id].StationId >= 0 && !victim.World.Infection.Active, "converted");
            Assert.Equal(InfectionState.HiveNotice, victim.World.Infection.TakeNotice(victim.World.MySideId, matchRunning: true));
        }
        Infect();

        // The client's own picture of the shop: the friend's side has the bit, the hive's has not.
        var cure = TechTreeBitMask.FromBytes(w.Mission.Core.PartTypes[1011].TtbmRequired);
        Assert.True(cure.IsSubsetOf(friend.World.DevelopmentTechsFor(0)!.Value));
        Assert.False(cure.IsSubsetOf(victim.World.DevelopmentTechsFor(1)!.Value));
        var hull = w.Mission.Core.HullTypes.Values.OrderBy(h => h.HullId).First(h => !h.HasCapability(DataHullTypeIGC.HabmLifepod)
            && h.HasCapability(DataHullTypeIGC.HabmFighter) && h.CanMountPart(w.Mission.Core.PartTypes[1011], 0)
            && TechTreeBitMask.FromBytes(h.TtbmRequired).IsSubsetOf(w.Mission.Sides[0].Techs));
        w.Server.Ships.Single(s => s.Ship == mate).Wallet.Money = 1_000_000;
        friend.SendBuyLoadout(hull.HullId, fLaunch: true, [new ExpandedPartData(1011, 1, 0, ExpandedPartData.FullyMounted)]);
        Pump(w, () => friend.World.Ships[mate.Id].StationId == -1, "bought and launched");
        Assert.Contains(mate.Parts, p => p.PartId == 1011);

        var arena = mate.Sector!;
        w.Launch(pilot, arena, mate.Position + mate.Orientation.GetForward() * 150f);
        for (int i = 0; i < 2000 && pilot.SideId == 1; i++)
        {
            pilot.Position = mate.Position + mate.Orientation.GetForward() * 150f;
            pilot.Velocity = mate.Velocity;
            mate.Energy = mate.EffectiveMaxEnergy();
            mate.StateM |= ShipControlState.AllWeapons;
            w.Tick();
            if (i % 10 == 0) Thread.Sleep(1);
        }
        Assert.Equal((short?)0, pilot.SideId);                    // by real rounds, before the hull was gone
        Assert.True(w.Full[^1] is { Cure: true, WeaponPartId: 1011 });
        Pump(w, () => victim.World.MySideId == 0 && victim.World.Ships[pilot.Id].StationId >= 0 && !victim.World.Infection.Active, "home");
        Assert.Equal(InfectionState.HomeNotice, victim.World.Infection.TakeNotice(victim.World.MySideId, matchRunning: true));
        Pump(w, () => friend.World.Events.Chats.Any(c => c.Message == "VICTIM was cured and is back home with Alpha."), "the chat line");
        Assert.Null(friend.World.Infection.TakeNotice(friend.World.MySideId, matchRunning: true));

        w.Launch(pilot, sector, new Vector3(4000, 3000, 3000));
        if (hive.Sector != sector) w.Launch(hive, sector, new Vector3(4600, 3000, 3000));
        w.Tick(3);
        Infect();
    }

    private static ConnectionSession Client(World w, string name, short side)
    {
        var s = new ConnectionSession();
        s.World.MissionCoreResolver = _ => w.Mission.Core;
        s.InstalledTerms = needs => new() { Rulesets = KnownRulesets.All, Content = needs.Content };
        s.Connect(w.Server.BoundPort, name);
        s.SendLogonRequest(new LogonRequest { CharacterName = name, FedsrvVer = LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16] });
        Pump(w, () => s.Ack is not null, "logged on");
        Assert.True(s.Ack!.FValidated, s.Ack.CharNameOrFailureReason);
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
