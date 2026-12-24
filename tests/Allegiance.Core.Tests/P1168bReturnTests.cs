using System.Reflection;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Collision;
using Allegiance.Core.Identity;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>P1168b — a zombie game remembers who was infected or converted until the match ends: dropping,
/// resuming, quitting, rejoining and the next match. Side 0 is the human side, side 1 the hive.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1168bReturnTests
{
    private const string Key = "p1168b-bot-key-for-tests";
    private const uint Token = 0xB168;
    private const double Grace = 3;
    private const int Out = (int)(Grace * 20) + 20;               // ticks that outlast the grace period

    /// <summary>A match in flight: HUMAN and MATE against HIVE. In Humans vs AI the hive pilot is a logged-in bot.</summary>
    private sealed class Match : IDisposable
    {
        public readonly World W;
        public readonly bool VsAi;
        public Ship Human = null!, Mate = null!, Hive = null!;
        private int _next = 10;

        public Match(bool vsAi, bool grace = true, bool mate = true, Action<ServerConfig>? configure = null)
        {
            VsAi = vsAi;
            W = new World(World.On, configure: c =>
            {
                c.Reconnect = new() { Enabled = grace, GraceSeconds = Grace };
                c.BotAuthenticationSecret = Key;
                if (vsAi) c.Games[0].HumansVsAi = new() { HumanSide = 0, AiSide = 1 };
                configure?.Invoke(c);
            });
            Human = Join(1, "HUMAN", 0);
            if (mate) Mate = Join(2, "MATE", 0);
            Hive = Join(3, "mcp-hive", 1, Key);
            Start();
        }

        public void Start()
        {
            W.Mission.Stage = MissionStage.Started;
            var sector = Human.Sector!;
            int n = 0;
            foreach (var ship in new[] { Human, Mate, Hive }) if (ship is not null) W.Launch(ship, sector, new Vector3(4000 + 600 * n++, 3000, 3000));
            W.Tick(2);
        }

        public short Logon(int conn, string name, string key = "", uint token = Token, string? account = null)
        {
            W.Send(conn, new LogonRequest
            {
                CharacterName = name, CDKey = key, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, DwCookie = uint.MaxValue,
                SteamAuthTicket = new byte[16], ResumeToken = token,
                Terms = new() { Rulesets = Allegiance.Core.Content.KnownRulesets.All },   // MA-042: knows the zombie rules
            });
            if (account is not null) Identify(conn, account, name);
            var ack = LogonAck.Decode(W.SentTo(conn, LogonAck.Fmid)[^1]);
            Assert.True(ack.FValidated, ack.CharNameOrFailureReason);
            return ack.ShipID;
        }
        public void Identify(int conn, string account, string name) =>
            W.Server.TestSetIdentity(Id(conn), new JoinIdentity("test", "test", account, name, 0, long.MaxValue, account));
        public void Ask(int conn, short side) { W.Send(conn, new PositionReq { SideId = side }); W.Tick(3); }
        public Ship Join(int conn, string name, short side, string key = "", string? account = null)
        {
            short id = Logon(conn, name, key, account: account);
            Ask(conn, side);
            return Assert.IsType<Ship>(Find(id));
        }
        public Ship? Find(short id) => W.Server.Ships.FirstOrDefault(s => s.Ship.Id == id)?.Ship;
        public Ship Of(int conn) => Assert.IsType<Ship>(Find(LogonAck.Decode(W.SentTo(conn, LogonAck.Fmid)[^1]).ShipID));
        public void Drop(int conn, int ticks = 2) { W.Server.TestHandleTransportEvent(2, Id(conn), null); W.Tick(ticks); }
        public void Quit(int conn) { W.Send(conn, new Logoff()); W.Tick(2); }
        public int NewConn() => _next++;
        public DelPositionReqReason[] Refusals(int conn) => [.. W.SentTo(conn, DelPositionReq.Fmid).Select(m => DelPositionReq.Decode(m).Reason)];
        public string[] Lines(int conn) => [.. W.SentTo(conn, ChatMessage.Fmid).Select(m => ChatMessage.Decode(m).Message).Where(t => t.Contains("infected"))];
        public void Convert(Ship ship) { W.Hit(ship, Hive, 0.6f); W.Tick(2); Assert.Equal((short?)1, ship.SideId); }
        public void Fly(Ship ship) { W.Launch(ship, ship.Mission == Hive.Mission ? Hive.Sector! : ship.Sector!, new Vector3(4000, 6000, 3000)); W.Tick(2); }
        public void Dock(Ship ship)
        {
            var home = W.Mission.Sectors.SelectMany(s => s.Stations).First(s => s.SideId == ship.SideId);
            Assert.True(W.Mission.Site.DockWithStationEvent(ship, new DockStation(home)));
            W.Tick(2);
        }
        public void GameOver() => typeof(Srv).GetMethod("DeclareGameOver", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(W.Server, [W.Mission, (short)1, "test"]);
        /// <summary>Everybody's side in this mission by connection; the bot is 3.</summary>
        public short? SideOf(int conn) => W.Server.TestSnapshotPeers().Where(p => p.Conn == Id(conn)).Select(p => p.Ship.SideId).FirstOrDefault();
        public double LevelOf(int conn) => W.Level(W.Server.TestSnapshotPeers().First(p => p.Conn == Id(conn)).Ship);
        private static ConnectionId Id(int conn) => new((uint)conn);
        public void Dispose() => W.Dispose();
    }

    private static InfectionUpdate[] Told(World w, int conn) => [.. w.SentTo(conn, InfectionUpdate.Fmid).Select(m => InfectionUpdate.Decode(m))];

    // ── 1. converted, then gone ──────────────────────────────────────────────

    /// <summary>Asked for the human side they are refused, any other way they are back in the hive.</summary>
    private static Ship AssertOnlyTheHiveTakesThem(Match m, int conn, string name = "HUMAN", string? account = null, short pick = 1)
    {
        short id = m.Logon(conn, name, token: 99, account: account);
        m.Ask(conn, 0);
        Assert.Null(m.Find(id));
        Assert.Equal([DelPositionReqReason.NoDefections], m.Refusals(conn));
        m.Ask(conn, pick);
        var ship = Assert.IsType<Ship>(m.Find(id));
        Assert.Equal((short?)1, ship.SideId);
        Assert.NotNull(ship.StationId);
        Assert.Single(m.Refusals(conn));
        return ship;
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resuming_in_time_a_converted_pilot_keeps_the_same_seat_in_the_hive(bool vsAi)
    {
        using var m = new Match(vsAi);
        m.Convert(m.Human);
        m.Drop(1, 10);
        Assert.Equal(1, m.W.Server.ReconnectParkedShipCount);
        short id = m.Logon(11, "HUMAN");
        m.W.Tick(5);
        Assert.Equal(m.Human.Id, id);
        Assert.Same(m.Human, m.Of(11));
        Assert.Equal((short?)1, m.Human.SideId);
        Assert.NotNull(m.Human.StationId);
        Assert.Contains(m.W.SentTo(11, PlayerInfo.Fmid).Select(b => PlayerInfo.Decode(b)), p => p.ShipId == id && p.ISide == 1);
        Assert.Equal(0, m.W.Server.ReconnectParkedShipCount);
    }

    [SkippableTheory]
    [InlineData("grace over", true, 1)]
    [InlineData("grace over", true, -1)]
    [InlineData("grace over", false, 1)]
    [InlineData("grace over", false, -1)]
    [InlineData("still in grace, new client", true, -1)]
    [InlineData("no grace", true, 1)]
    [InlineData("quit", true, -1)]
    [InlineData("quit", false, 1)]
    public void However_a_converted_pilot_left_only_the_hive_takes_them_back(string how, bool vsAi, short pick)
    {
        using var m = new Match(vsAi, grace: how != "no grace");
        m.Convert(m.Human);
        if (how == "quit") m.Quit(1); else m.Drop(1, how == "grace over" ? Out : 2);
        var back = AssertOnlyTheHiveTakesThem(m, 11, "human", pick: pick);      // names are compared without case
        // And once more, through quick play: it has its own choice of side.
        m.Quit(11);
        m.W.Config.QuickPlayBalance = true;
        Assert.Equal((short?)1, m.Join(12, "HUMAN", -1).SideId);
        Assert.NotSame(back, m.Of(12));
    }

    [SkippableTheory]
    [InlineData("full")]
    [InlineData("locked")]
    [InlineData("private")]
    public void Nothing_closes_the_hive_to_a_converted_pilot_who_returns(string why)
    {
        using var m = new Match(vsAi: true, configure: c => c.Games[0].MaxPlayersPerTeam = 2);
        m.Convert(m.Human);
        m.Quit(1);
        if (why == "full") m.Join(4, "mcp-filler", 1, Key);
        if (why == "locked") m.W.Mission.LockSides = true;
        if (why == "private") { m.W.Mission.RequiresInvitation = true; m.W.Mission.AddInvitation(0, "HUMAN"); }
        m.Logon(5, "mcp-late", Key);
        m.Ask(5, 1);
        if (why == "full") Assert.Equal([DelPositionReqReason.TeamFull], m.Refusals(5));     // the limit still holds for others
        AssertOnlyTheHiveTakesThem(m, 11);
    }

    [SkippableFact]
    public void Stepping_back_to_the_team_lobby_is_no_way_out_and_no_dead_end()
    {
        using var m = new Match(vsAi: true);
        m.Convert(m.Human);
        m.W.Mission.Sides[1].AutoAccept = false;                  // the hive is led by a bot, which answers nobody
        m.W.Send(1, new QuitSide { ShipId = m.Human.Id, Reason = QuitSideReason.Quit });
        m.W.Tick(2);
        Assert.Equal((short?)-2, m.Human.SideId);
        m.Ask(1, 0);
        Assert.Equal([DelPositionReqReason.NoDefections], m.Refusals(1));
        m.Ask(1, 1);
        Assert.Equal((short?)1, m.Human.SideId);
    }

    [SkippableFact]
    public void An_account_is_recognised_under_another_name_and_a_stranger_is_not_mistaken_for_it()
    {
        using var m = new Match(vsAi: true);
        m.Identify(1, "acc-1", "HUMAN");
        m.Convert(m.Human);
        m.Quit(1);
        AssertOnlyTheHiveTakesThem(m, 11, "RENAMED", "acc-1");
        m.Quit(11);
        Assert.Equal((short?)0, m.Join(12, "HUMAN", 0, account: "acc-2").SideId);     // another account that now has the name
        Assert.Equal((short?)0, m.Join(13, "SOMEBODY", 0).SideId);                    // the known gap: a new name, no account
        m.Quit(12);
        Assert.Equal((short?)0, m.Join(14, "HUMAN", 0, Key).SideId);                  // a logged-in bot is never matched
    }

    [SkippableFact]
    public void When_the_hive_has_no_station_the_human_side_takes_them()
    {
        using var m = new Match(vsAi: true);
        m.Convert(m.Human);
        m.Quit(1);
        foreach (var sector in m.W.Mission.Sectors)
            foreach (var station in sector.StationRuntimes.Where(s => s.SideId == 1).ToArray()) sector.RemoveStation(station);
        Assert.Equal((short?)0, m.Join(11, "HUMAN", 0).SideId);
    }

    // ── 2. infected, then gone ───────────────────────────────────────────────

    [SkippableTheory]
    [InlineData(0.2f)]                                            // 40 %: fades
    [InlineData(0.35f)]                                           // 70 %: holds
    public void Resuming_in_time_changes_nothing_about_an_infection(float share)
    {
        using var stayed = new Match(vsAi: true);
        using var left = new Match(vsAi: true);
        foreach (var m in new[] { stayed, left }) m.W.Hit(m.Human, m.Hive, share);
        left.Drop(1, 50);
        stayed.W.Tick(50);
        Assert.Same(left.Human, left.Find(left.Logon(11, "HUMAN")));
        foreach (var m in new[] { stayed, left }) m.W.Tick(60);
        Assert.True(left.W.Level(left.Human) > 0);
        Assert.Equal(stayed.W.Level(stayed.Human), left.W.Level(left.Human), 2);
        Assert.All(Told(left.W, 11), t => Assert.False(t.Carried));
        Assert.Equal(InfectionUpdate.Percent(left.W.Level(left.Human)), Told(left.W, 11)[^1].LevelPercent);
        left.Dock(left.Human);                                    // and a dock still cures
        left.Fly(left.Human);
        Assert.Equal(0, left.W.Level(left.Human));
        Assert.Equal(InfectionReason.Docked, Told(left.W, 11)[^1].Reason);
    }

    [SkippableTheory]
    [InlineData("quit")]
    [InlineData("no grace")]
    [InlineData("grace over")]
    [InlineData("still in grace, new client")]
    [InlineData("team lobby")]
    public void Leaving_infected_and_coming_back_is_no_cure(string how)
    {
        using var m = new Match(vsAi: true, grace: how != "no grace");
        m.W.Hit(m.Human, m.Hive, 0.35f);
        m.W.Tick();
        int conn = 11;
        if (how == "team lobby")
        {
            conn = 1;
            m.W.Mission.Sides[0].AutoAccept = true;
            m.W.Send(1, new QuitSide { ShipId = m.Human.Id, Reason = QuitSideReason.Quit });
            m.W.Tick(2);
            m.Ask(1, 0);
        }
        else
        {
            if (how == "quit") m.Quit(1); else m.Drop(1, how == "grace over" ? Out : 2);
            m.W.Tick(200);                                        // time away is no cure either
            m.Logon(conn, "HUMAN", token: 99);
            m.Ask(conn, 0);
        }
        var ship = m.Of(conn);
        Assert.Equal((short?)0, ship.SideId);
        Assert.Equal(0, m.W.Level(ship));                         // nobody is infected in a hangar
        for (int trip = 0; trip < 2; trip++)
        {
            m.Fly(ship);
            Assert.Equal(0.7, m.W.Level(ship), 2);
            Assert.True(Told(m.W, conn)[^1] is { LevelPercent: >= 69 and <= 70, Holding: true, Carried: true, HiveSideId: 1 });
            m.Dock(ship);
            Assert.Equal(0, m.W.Level(ship));
            Assert.Equal(InfectionReason.ShipChanged, Told(m.W, conn)[^1].Reason);              // not "cured"
        }
        m.Fly(ship);
        m.Drop(conn, Out);                                        // the same trick twice
        ship = m.Join(12, "HUMAN", 0);
        m.Fly(ship);
        Assert.Equal(0.7, m.W.Level(ship), 2);
        m.W.Hit(ship, m.Hive, 0.2f);
        m.W.Tick(2);
        Assert.Equal((short?)1, ship.SideId);
        Assert.NotEmpty(m.Lines(12));
    }

    [SkippableFact]
    public void Time_away_does_not_fade_an_infection_and_flying_does()
    {
        using var m = new Match(vsAi: true, grace: false);
        m.W.Hit(m.Human, m.Hive, 0.1f);                           // 20 %, gone after 15 s of flying
        m.W.Tick();
        m.Quit(1);
        m.W.Tick(500);
        var ship = m.Join(11, "HUMAN", 0);
        m.Fly(ship);
        Assert.Equal(0.2, m.W.Level(ship), 2);
        m.W.Tick(320);
        Assert.Equal(0, m.W.Level(ship));
        Assert.Equal(InfectionReason.Faded, Told(m.W, 11)[^1].Reason);
        m.Dock(ship);
        m.Fly(ship);
        Assert.Equal(0, m.W.Level(ship));                         // gone for good
    }

    [SkippableFact]
    public void Losing_the_ship_ends_an_infection_that_was_brought_back()
    {
        using var m = new Match(vsAi: true, grace: false);
        m.W.Hit(m.Human, m.Hive, 0.35f);
        m.W.Tick();
        m.Quit(1);
        var ship = m.Join(11, "HUMAN", 0);
        m.Fly(ship);
        m.W.Hit(ship, m.Hive, 5f, part: (short)(m.W.Lance + 1));
        m.W.Tick(2);
        Assert.True(ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod));
        m.Fly(ship);
        Assert.Equal(0, m.W.Level(ship));
    }

    // ── full while away ──────────────────────────────────────────────────────

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_meter_that_fills_while_the_pilot_is_away_converts_them(bool vsAi)
    {
        using var m = new Match(vsAi);
        m.W.Hit(m.Human, m.Hive, 0.3f);
        m.Drop(1);
        m.W.Hit(m.Human, m.Hive, 0.3f);
        m.W.Tick(2);
        Assert.Equal("HUMAN was infected and has joined Bravo.", Assert.Single(m.Lines(2)));
        Assert.Equal(0, m.W.Server.ReconnectParkedShipCount);
        Assert.Contains(m.W.SentTo(2, QuitMission.Fmid), b => QuitMission.Decode(b).ShipId == m.Human.Id);
        Assert.Equal(MissionStage.Started, m.W.Mission.Stage);
        AssertOnlyTheHiveTakesThem(m, 11);                        // even inside the grace period
        m.W.Tick(Out);
        Assert.Equal((short?)1, m.SideOf(11));
    }

    [SkippableFact]
    public void With_no_seat_in_the_hive_an_away_pilot_only_loses_the_ship()
    {
        using var m = new Match(vsAi: false, configure: c => c.Games[0].MaxPlayersPerTeam = 2);
        m.Join(4, "OTHER", 1);
        m.Drop(1);
        m.W.Hit(m.Human, m.Hive, 0.6f);
        m.W.Tick(2);
        Assert.Empty(m.Lines(2));
        var ship = m.Join(11, "HUMAN", 0);
        m.Fly(ship);
        Assert.Equal(((short?)0, 0d), (ship.SideId, m.W.Level(ship)));
    }

    [SkippableFact]
    public void A_bot_that_drops_is_never_converted_or_remembered()
    {
        using var m = new Match(vsAi: true);
        var bot = m.Join(4, "mcp-friend", 0, Key);
        m.Fly(bot);
        m.W.Hit(bot, m.Hive, 0.3f);
        m.Drop(4);
        m.W.Hit(bot, m.Hive, 0.3f);
        m.W.Tick(2);
        Assert.Empty(m.Lines(2));
        bot = m.Join(5, "mcp-friend", 0, Key);
        m.Fly(bot);
        Assert.Equal(((short?)0, 0d), (bot.SideId, m.W.Level(bot)));
    }

    // ── 3. the next match ────────────────────────────────────────────────────

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_matches_on_everybody_is_human_and_clean_each_time(bool vsAi)
    {
        using var m = new Match(vsAi);
        for (int match = 0; match < 2; match++)
        {
            (m.Human, m.Mate, m.Hive) = (Now(m, 1), Now(m, 2), Now(m, 3));
            if (match > 0) m.Start();
            m.W.Hit(m.Mate, m.Hive, 0.3f);
            m.Convert(m.Human);
            m.GameOver();
            m.W.Tick(5);
            Assert.Equal(((short?)0, (short?)0, (short?)1), (m.SideOf(1), m.SideOf(2), m.SideOf(3)));
            Assert.Equal((0d, 0d), (m.LevelOf(1), m.LevelOf(2)));
            Assert.Equal(MissionStage.NotStarted, m.W.Mission.Stage);
        }
        // A brought-back infection stays behind too.
        (m.Human, m.Mate, m.Hive) = (Now(m, 1), Now(m, 2), Now(m, 3));
        m.Start();
        m.W.Hit(m.Human, m.Hive, 0.35f);
        m.W.Tick();
        m.Quit(1);
        m.Fly(m.Join(11, "HUMAN", 0));
        Assert.Equal(0.7, m.LevelOf(11), 2);
        m.GameOver();
        m.W.Tick(5);
        m.W.Mission.Stage = MissionStage.Started;
        m.Fly(Now(m, 11));
        Assert.Equal(((short?)0, 0d), (m.SideOf(11), m.LevelOf(11)));
    }

    private static Ship Now(Match m, int conn) => m.W.Server.TestSnapshotPeers().First(p => p.Conn == new ConnectionId((uint)conn)).Ship;

    [SkippableFact]
    public void A_big_match_change_spread_over_ticks_brings_everybody_home()
    {
        using var m = new Match(vsAi: true);
        for (int i = 0; i < 20; i++) m.Join(40 + i, "PILOT" + i, 0);
        for (int i = 0; i < 20; i++) { var ship = Now(m, 40 + i); m.Fly(ship); m.Convert(ship); }
        m.GameOver();
        m.W.Tick(60);
        for (int i = 0; i < 20; i++) Assert.Equal((short?)0, m.SideOf(40 + i));
        Assert.Equal((short?)1, m.SideOf(3));
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dropped_in_one_match_and_back_in_the_next_they_start_clean_on_the_human_side(bool insideTheOldWindow)
    {
        using var m = new Match(vsAi: true);
        m.Convert(m.Human);
        m.Drop(1, 5);
        m.GameOver();
        m.W.Tick(insideTheOldWindow ? 2 : Out);
        Assert.Equal(0, m.W.Server.ReconnectParkedShipCount);
        m.W.Mission.Stage = MissionStage.Started;
        Assert.Equal((short?)0, m.Join(11, "HUMAN", 0).SideId);
        Assert.Empty(m.Refusals(11));
        m.Fly(m.Of(11));
        Assert.Equal(0, m.LevelOf(11));
    }

    // ── commander and last human ─────────────────────────────────────────────

    [SkippableFact]
    public void A_converted_commander_who_reconnects_commands_neither_side()
    {
        using var m = new Match(vsAi: true);
        Assert.Equal(m.Human.Id, m.W.Mission.Sides[0].LeaderShipId);
        m.Convert(m.Human);
        m.Drop(1, Out);
        AssertOnlyTheHiveTakesThem(m, 11);
        Assert.Equal((m.Mate.Id, m.Hive.Id), (m.W.Mission.Sides[0].LeaderShipId, m.W.Mission.Sides[1].LeaderShipId));
        m.GameOver();
        m.W.Tick(5);
        Assert.Equal(((short?)0, Now(m, 2).Id), (m.SideOf(11), m.W.Mission.Sides[0].LeaderShipId));
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_last_human_converted_ends_the_match_and_starts_the_next_as_a_human(bool away)
    {
        using var m = new Match(vsAi: true, mate: false);
        var match = m.W.Mission;
        if (away) m.Drop(1);
        m.W.Hit(m.Human, m.Hive, 0.6f);
        m.W.Tick(5);
        Assert.Equal(MissionStage.Over, match.Stage);
        Assert.Equal([(short)1], m.W.SentTo(3, GameOver.Fmid).Select(b => GameOver.Decode(b).SideWinner));
        if (away) Assert.Equal((short?)0, m.Join(11, "HUMAN", 0).SideId);
        else Assert.Equal((short?)0, m.SideOf(1));
        Assert.Equal((short?)1, m.SideOf(3));
    }

    // ── two real clients ─────────────────────────────────────────────────────

    [SkippableFact]
    public void Two_clients_drop_resume_quit_and_rejoin_over_loopback()
    {
        using var w = new World(World.On, configure: c =>
        {
            c.Reconnect = new() { Enabled = true, GraceSeconds = 60 };
            c.BotAuthenticationSecret = Key;
            c.Games[0].HumansVsAi = new() { HumanSide = 0, AiSide = 1 };
        });
        using var victim = Client(w, "VICTIM", 0, 60);
        using var friend = Client(w, "FRIEND", 0, 0);
        w.Send(90, new LogonRequest { CharacterName = "mcp-hive", CDKey = Key, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, DwCookie = uint.MaxValue, SteamAuthTicket = new byte[16], Terms = new() { Rulesets = Allegiance.Core.Content.KnownRulesets.All } });
        w.Send(90, new PositionReq { SideId = 1 });
        w.Tick(3);
        var hive = w.Server.Ships.Single(s => s.Ship.SideId == 1).Ship;
        w.Mission.Stage = MissionStage.Started;
        var ship = w.Server.Ships.Single(s => s.Ship.Id == victim.World.MyShipId).Ship;
        var mate = w.Server.Ships.Single(s => s.Ship.Id == friend.World.MyShipId).Ship;
        w.Launch(ship, ship.Sector!, new Vector3(4000, 3000, 3000));
        w.Launch(mate, ship.Sector!, new Vector3(4000, 3600, 3000));
        w.Launch(hive, ship.Sector!, new Vector3(4600, 3000, 3000));
        w.Hit(ship, hive, 0.35f);
        Pump(w, () => victim.World.Infection.Percent == 70, "infected");

        void Cut(int back)
        {
            var conn = w.Server.TestSnapshotPeers().First(p => p.Ship == ship).Conn;
            w.Server.Host.Transport!.ClosePeer(conn, DisconnectReason.ReadErrorOrEof);
            Pump(w, () => w.Server.ReconnectResumedTotal == back && w.Server.Ships.Any(s => s.Ship == ship), "resumed");
        }
        Cut(1);
        Pump(w, () => victim.World.Infection is { Percent: 70, Carried: false }, "still infected after the resume");
        Assert.Equal((short)0, victim.World.MySideId);

        w.Hit(ship, hive, 0.2f);
        Pump(w, () => victim.World.MySideId == 1, "converted");
        Cut(2);
        Pump(w, () => victim.World.MySideId == 1 && victim.World.Ships.TryGetValue(ship.Id, out var s) && s.StationId >= 0, "back in the hive");
        Assert.Equal((short)1, friend.World.Ships[ship.Id].SideId);

        victim.Dispose();                                         // quits, and starts the game again
        Pump(w, () => w.Server.Ships.All(s => s.Ship != ship), "gone");
        using var again = new ConnectionSession();
        Logon(w, again, "VICTIM");
        again.SendPositionReq(0);
        Pump(w, () => again.World.MyPositionRequestResult?.Reason == DelPositionReqReason.NoDefections, "refused");
        again.SendPositionReq(1);
        Pump(w, () => again.World.MySideId == 1, "the hive took them");
    }

    private static void Logon(World w, ConnectionSession s, string name)
    {
        s.World.MissionCoreResolver = _ => w.Mission.Core;
        s.InstalledTerms = needs => new() { Rulesets = Allegiance.Core.Content.KnownRulesets.All, Content = needs.Content };   // MA-042
        s.Connect(w.Server.BoundPort, name);
        s.SendLogonRequest(new LogonRequest
        {
            CharacterName = name, CDKey = "", MissionPassword = "", FedsrvVer = LogonRequest.MsgVer,
            Time = 1u, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], DrmHash = "p1168b",
        });
        Pump(w, () => s.Ack is not null, "logged on");
        Assert.True(s.Ack!.FValidated, s.Ack.CharNameOrFailureReason);
    }

    private static ConnectionSession Client(World w, string name, short side, double reconnect)
    {
        var s = new ConnectionSession();
        if (reconnect > 0) s.EnableAutoReconnect(reconnect);
        Logon(w, s, name);
        s.SendPositionReq(side);
        Pump(w, () => s.World.MyShipId is { } id && w.Server.Ships.Any(x => x.Ship.Id == id && x.Ship.SideId == side), "seated");
        return s;
    }

    private static void Pump(World w, Func<bool> done, string what)
    {
        for (int i = 0; i < 8000; i++) { if (done()) return; w.Tick(); Thread.Sleep(1); }
        Assert.Fail("timed out: " + what);
    }
}
