using System.Reflection;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>P1156b — BOT_LOGINS (224): its bytes, who gets it, whom it lists, and that nobody else's traffic changes.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1156BBotLoginsTests
{
    private const string Key = "p1156b-bot-key-for-tests";
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private static World Mode(bool on = true, Action<ServerConfig>? configure = null) => new(null, configure: c =>
    {
        c.BotAuthenticationSecret = Key;
        if (on) c.Games[0].HumansVsAi = new();
        configure?.Invoke(c);
    });

    private static short Logon(World w, int conn, string name, bool bot = false, uint resume = 0)
    {
        w.Send(conn, new LogonRequest
        {
            CharacterName = name, CDKey = bot ? Key : "ABCDEFGHIJKL", FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1,
            DwCookie = uint.MaxValue, SteamAuthTicket = new byte[16], ResumeToken = resume,
        });
        return LogonAck.Decode(w.SentTo(conn, LogonAck.Fmid)[^1]).ShipID;
    }
    private static short Join(World w, int conn, string name, short side, bool bot = false, uint resume = 0)
    {
        short id = Logon(w, conn, name, bot, resume);
        w.Send(conn, new PositionReq { SideId = side });
        w.Tick(3);
        Assert.Equal((short?)side, w.Server.Ships.Single(s => s.Ship.Id == id).Ship.SideId);
        return id;
    }
    private static List<short[]> Told(World w, int conn) =>
        [.. w.SentTo(conn, BotLogins.Fmid).Select(m => BotLogins.Decode(m).ShipIds.ToArray())];
    private static void Drop(World w, int conn, bool requested) => typeof(Srv).GetMethod("ReleasePeerWithReason", Hidden)!
        .Invoke(w.Server, [new ConnectionId((uint)conn), QuitSideReason.LinkDead, requested, ""]);

    [Fact]
    public void Message_lists_ship_ids_and_survives_the_round_trip()
    {
        var bytes = new BotLogins { ShipIds = [8001, -3] }.Encode();
        Assert.Equal("0800E000411FFDFF", Convert.ToHexString(bytes));
        Assert.Equal([8001, -3], BotLogins.Decode(bytes).ShipIds);
        Assert.Empty(BotLogins.Decode(new BotLogins().Encode()).ShipIds);
        Assert.Throws<ArgumentException>(() => BotLogins.Decode(bytes.AsSpan(0, 6)));
        Assert.Throws<ArgumentException>(() => BotLogins.Decode(new ShieldFlare().Encode()));
        Assert.Equal("BOT_LOGINS", FedMessageCatalog.Name(BotLogins.Fmid));
    }

    [SkippableFact]
    public void A_bot_learns_who_logged_in_as_a_bot_whatever_anybody_is_called()
    {
        using var w = Mode();
        short pretender = Join(w, 1, "mcp-b1", 0);            // a human with a bot's name
        short plain = Logon(w, 2, "Ann", bot: true);          // a bot with a human's name
        Assert.Equal([plain], Assert.Single(Told(w, 2)));     // at logon, before it has a seat
        var order = w.Wire.Where(p => p.Conn == 2).SelectMany(p => FedPacket.Unpack(Convert.FromHexString(p.Hex)))
            .Select(m => FedMessageHeader.Read(m).Fmid).ToList();
        Assert.True(order.IndexOf(BotLogins.Fmid) < order.IndexOf(SideRoster.Fmid), "before the roster");

        short other = Join(w, 3, "mcp-b2", 1, bot: true);
        Assert.Equal(new[] { plain, other }.Order(), Told(w, 2)[^1]);
        Assert.Equal(Told(w, 2)[^1], Told(w, 3)[^1]);
        int sent = Told(w, 2).Count;
        w.Tick(100);
        Assert.Equal(sent, Told(w, 2).Count);                 // only when it changes
        Drop(w, 3, requested: true);
        w.Tick(2);
        Assert.Equal([plain], Told(w, 2)[^1]);
        Assert.DoesNotContain(pretender, Told(w, 2).SelectMany(ids => ids));
        Assert.Empty(Told(w, 1));
    }

    [SkippableFact]
    public void A_bot_whose_connection_may_still_resume_does_not_turn_into_a_human()
    {
        using var w = Mode(configure: c => c.Reconnect = new() { Enabled = true, GraceSeconds = 5 });
        Join(w, 1, "Ann", 0, resume: 11);
        short watcher = Join(w, 2, "mcp-w", 1, bot: true, resume: 22), lost = Join(w, 3, "mcp-l", 1, bot: true, resume: 33);
        Drop(w, 3, requested: false);
        Drop(w, 1, requested: false);
        w.Tick(2);
        Assert.Equal(2, w.Server.ReconnectParkedShipCount);
        Assert.Equal(new[] { watcher, lost }.Order(), Told(w, 2)[^1]);
        Assert.Equal(lost, Logon(w, 4, "mcp-l", bot: true, resume: 33));                   // back in the same ship
        w.Tick(2);
        Assert.Equal(new[] { watcher, lost }.Order(), Told(w, 4)[^1]);
        Drop(w, 4, requested: false);
        w.Tick(200);                                                                       // the window is over
        Assert.Equal([watcher], Told(w, 2)[^1]);
    }

    [SkippableFact]
    public void The_next_match_gets_its_own_list()
    {
        using var w = Mode(configure: c => c.LiveSettings = new() { AutoNextMatch = new() { Enabled = true, IntermissionSeconds = 1 } });
        Join(w, 1, "Ann", 0);
        Join(w, 2, "mcp-b", 1, bot: true);
        var first = w.Mission;
        first.Stage = MissionStage.Started;
        w.Tick();
        int before = Told(w, 2).Count;
        typeof(Srv).GetMethod("DeclareGameOver", Hidden)!.Invoke(w.Server, [first, (short)1, "test"]);
        for (int i = 0; i < 400 && (ReferenceEquals(first, w.Mission) || w.Server.Ships.Count(s => ReferenceEquals(s.Ship.Mission, w.Mission)) < 2); i++) w.Tick();
        w.Tick(5);
        Assert.NotSame(first, w.Mission);
        Assert.True(Told(w, 2).Count > before);
        Assert.Equal([w.Server.Ships.Single(s => ReferenceEquals(s.Ship.Mission, w.Mission) && s.Ship.SideId == 1).Ship.Id], Told(w, 2)[^1]);
        Assert.Empty(Told(w, 1));
    }

    /// <summary>Every packet of every connection, with the message and without it.</summary>
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_logged_in_bots_of_this_mode_see_any_difference(bool mode)
    {
        List<(uint Conn, string Hex)> Play(bool send)
        {
            using var w = Mode(mode);
            if (!send) typeof(Srv).GetField("_humansVsAi", Hidden)!.SetValue(w.Server, false);
            Join(w, 1, "Ann", 0);
            Join(w, 2, "mcp-b1", 1, bot: true);
            Join(w, 3, "mcp-human", 0);
            w.Mission.Stage = MissionStage.Started;
            w.Tick(40);
            Drop(w, 2, requested: true);
            Join(w, 4, "mcp-b2", 1, bot: true);
            w.Tick(40);
            return [.. w.Wire];
        }
        var with = Play(true);
        var without = Play(false);
        bool IsList(string hex) => FedPacket.Unpack(Convert.FromHexString(hex)).Any(m => FedMessageHeader.Read(m).Fmid == BotLogins.Fmid);
        foreach (uint human in new uint[] { 1, 3 })
            Assert.Equal(without.Where(p => p.Conn == human), with.Where(p => p.Conn == human));
        // A bot's other packets are the same too: the list always travels in a packet of its own.
        Assert.Equal(without, with.Where(p => !IsList(p.Hex)));
        Assert.Equal(mode ? [2u, 4u] : [], with.Where(p => IsList(p.Hex)).Select(p => p.Conn).Distinct());
        Assert.DoesNotContain(without, p => IsList(p.Hex));
    }
}
