using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-018 — a player's connection is really cut between a real client and a real server on loopback, and
/// the client must say how it ended. The server's clock is its tick count, so only the client's own window is wall
/// time, and it is short.</summary>
[Collection("LiveNetwork")]
public sealed class MA018ReconnectTests
{
    private static Srv Boot(double? grace, string? password = null)
    {
        var server = new Srv
        {
            ShipSpawner = (core, mission, id) =>
            {
                var hull = core.HullTypes.Values.OrderBy(h => h.HullId).First();
                var ship = new Ship(id, hull, new Vector3(300f, 740f, 890f), Vector3.Zero, Orientation.Identity)
                { SideId = mission.Sides[0].Id };
                mission.PlaceShip(ship, mission.Sectors[0]);
                return (ship, mission.Sectors[0]);
            },
        };
        server.Boot(new Cfg
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
            UpdatesPerSecond = 20, SideSelectAutoSeatSeconds = 30,
            Reconnect = new() { Enabled = grace is not null, GraceSeconds = grace ?? 5 },
            Games = [new Gm { Name = "MA018", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], Password = password ?? "" }],
        });
        foreach (var mission in server.Missions) mission.Stage = MissionStage.Started;
        return server;
    }

    private static bool Pump(Func<bool> done, params Srv[] servers) => Pump(2, done, servers);

    private static bool Pump(int tickMs, Func<bool> done, params Srv[] servers)
    {
        long until = Environment.TickCount64 + 15_000;
        while (!done())
        {
            if (Environment.TickCount64 > until) return false;
            foreach (var server in servers) server.TickSim();
            Thread.Sleep(tickMs);
        }
        return true;
    }

    private static (ConnectionSession Session, short Ship) Seat(Srv server, Wire wire, double? window, string? password = null)
    {
        var session = new ConnectionSession { ReconnectForPlayer = true };
        if (window is { } seconds) session.EnableAutoReconnect(seconds);
        else session.ReconnectWhenOffered();   // MA-018B: what the game does
        session.Connect(wire.Port, "MA018");
        session.SendLogonRequest(new LogonRequest
        {
            CharacterName = "MA018", FedsrvVer = LogonRequest.MsgVer, Time = 1, DwCookie = uint.MaxValue,
            CrcFileList = -1, MissionPassword = password,
        });
        Assert.True(Pump(() => session.Ack is not null, server));
        Assert.True(session.Ack!.FValidated, session.Ack.CharNameOrFailureReason);
        session.SendPositionReq(-1);
        Assert.True(Pump(() => { lock (session.Gate) return session.World.MyShipId is not null && session.World.MySideId is not null; }, server));
        // The game asks for the server's clock about once a second.
        session.SendPing();
        Assert.True(Pump(() => session.TakePingEchoes().Count > 0, server));
        lock (session.Gate) return (session, session.World.MyShipId!.Value);
    }

    private static ReconnectEnding? EndOf(ConnectionSession session, params Srv[] servers)
    {
        Assert.True(Pump(() => session.ReconnectRound > 0 && !session.ReconnectPending, servers), "the attempt never ended");
        return session.Ending;
    }

    private static Ship ShipOf(Srv server, short id) =>
        server.Missions[0].Sectors.SelectMany(s => s.Models).OfType<Ship>().Single(s => s.Id == id);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Back_in_time_is_the_same_ship_and_the_game_stays_frozen_until_then()
    {
        Require.Artwork();
        using var server = Boot(300);   // server seconds; the pump runs them much faster than real ones
        using var wire = new Wire(server.BoundPort);
        var (session, ship) = Seat(server, wire, 5);
        using var _ = session;
        wire.Swallow = true;   // the first try gets no answer, so there is a gap to look at
        wire.Cut();
        long atCut = wire.BytesFromClient;
        Assert.True(Pump(() => session.Reconnecting && session.Connected, server));
        lock (session.Gate) Assert.Equal(ship, session.World.MyShipId);
        Assert.InRange(session.ReconnectSecondsLeft, 0.1, 5);
        // Once the new logon is out, nothing else may follow it: twenty inputs add not one byte.
        long before = -1;
        Assert.True(Pump(() => { long now = wire.BytesFromClient; bool still = now > atCut && now == before; before = now; Thread.Sleep(60); return still; }, server));
        for (int i = 0; i < 20; i++) session.CommandControls(new ControlData(1, 1, 1, 1), ShipControlState.AfterburnerButton);
        Thread.Sleep(60);
        Assert.Equal(before, wire.BytesFromClient);
        Assert.True(session.ReconnectPending);
        Assert.False(session.Lost);
        wire.Swallow = false;
        Assert.Equal(ReconnectEnding.SameShip, EndOf(session, server));
        Assert.True(Pump(() => { lock (session.Gate) return session.World.MyShipId == ship && session.World.Ships.ContainsKey(ship); }, server));
        // The same input does go out again now, so the count above can see it.
        before = wire.BytesFromClient;
        session.CommandControls(new ControlData(1, 1, 1, 1), ShipControlState.AfterburnerButton);
        Assert.True(Pump(() => wire.BytesFromClient > before, server));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Ship_destroyed_in_the_gap_is_reported_and_the_player_is_back_at_the_side_choice()
    {
        Require.Artwork();
        using var server = Boot(300);
        using var wire = new Wire(server.BoundPort) { Swallow = false };
        var (session, id) = Seat(server, wire, 5);
        using var _ = session;
        wire.Swallow = true;
        wire.Cut();
        Assert.True(Pump(() => server.ReconnectParkedShipCount == 1, server));
        var ship = ShipOf(server, id);
        ship.Sector!.Terminate(ship);
        ship.Sector = null;
        wire.Swallow = false;
        Assert.Equal(ReconnectEnding.ShipLost, EndOf(session, server));
        Assert.True(session.Connected);
        Assert.False(session.Lost);
        lock (session.Gate) { Assert.Null(session.World.MyShipId); Assert.NotNull(session.World.SideRoster); }
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(true, ReconnectEnding.TooLate)]      // the line is open but nobody answers in time
    [InlineData(false, ReconnectEnding.ServerGone)]  // nothing listens there any more
    public void Window_runs_out(bool swallow, ReconnectEnding expected)
    {
        Require.Artwork();
        using var server = Boot(1);
        using var wire = new Wire(server.BoundPort);
        var (session, _) = Seat(server, wire, 1);
        using var owned = session;
        int raised = 0;
        session.SessionLost += () => Interlocked.Increment(ref raised);
        if (swallow) { wire.Swallow = true; wire.Cut(); } else wire.Close();
        Assert.Equal(expected, EndOf(session, server));
        Assert.True(Pump(() => Volatile.Read(ref raised) == 1, server));
        Assert.True(session.Lost);
        Assert.InRange(session.ResumeAttempts, 1, 4);
        Assert.True(Pump(() => server.ReconnectExpiredTotal == 1, server));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Refused_when_the_match_is_over()
    {
        Require.Artwork();
        using var server = Boot(5);
        using var wire = new Wire(server.BoundPort);
        var (session, _) = Seat(server, wire, 5);
        using var owned = session;
        // The server is not ticked between these two, so the finished match is not replaced yet.
        wire.Swallow = true;
        wire.Cut();
        Assert.True(Pump(() => server.ReconnectParkedShipCount == 1, server));
        server.Missions[0].Stage = MissionStage.Over;
        wire.Swallow = false;
        Assert.Equal(ReconnectEnding.MatchOver, EndOf(session, server));
        Assert.True(session.Lost);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Refused_with_a_wrong_password_after_one_try()
    {
        Require.Artwork();
        using var old = Boot(null, "first");
        using var changed = Boot(null, "second");
        using var wire = new Wire(old.BoundPort);
        var (session, _) = Seat(old, wire, 5, "first");
        using var owned = session;
        wire.Target = changed.BoundPort;
        wire.Cut();
        Assert.Equal(ReconnectEnding.WrongPassword, EndOf(session, old, changed));
        // Each wrong password counts towards the server's lock-out, so it must not be sent again.
        Assert.Equal(1, session.ResumeAttempts);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Restarted_server_is_recognised_by_its_clock()
    {
        Require.Artwork();
        using var old = Boot(5);
        for (int i = 0; i < 400; i++) old.TickSim();
        using var fresh = Boot(5);
        using var wire = new Wire(old.BoundPort);
        var (session, _) = Seat(old, wire, 5);
        using var owned = session;
        wire.Target = fresh.BoundPort;
        wire.Cut();
        Assert.Equal(ReconnectEnding.ServerRestarted, EndOf(session, fresh));
        Assert.True(session.Lost);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Seat_still_taken_by_the_old_connection_is_tried_again_and_then_named()
    {
        Require.Artwork();
        using var server = Boot(5);
        using var wire = new Wire(server.BoundPort);
        var (session, _) = Seat(server, wire, 1.2);
        using var owned = session;
        wire.CutClientSideOnly();   // the server has not noticed: it still sees the old player
        Assert.Equal(ReconnectEnding.SeatTaken, EndOf(session, server));
        Assert.InRange(session.ResumeAttempts, 2, 4);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Player_can_stop_and_nothing_is_dialled_afterwards()
    {
        Require.Artwork();
        using var server = Boot(5);
        using var wire = new Wire(server.BoundPort);
        var (session, _) = Seat(server, wire, 5);
        using var owned = session;
        wire.Swallow = true;
        wire.Cut();
        Assert.True(Pump(() => session.ResumeAttempts > 0, server));
        Assert.True(session.CancelReconnect());
        Assert.False(session.CancelReconnect());
        Assert.Equal(ReconnectEnding.Cancelled, session.Ending);
        Assert.True(session.Lost);
        int attempts = session.ResumeAttempts;
        for (int i = 0; i < 200; i++) { server.TickSim(); Thread.Sleep(2); }
        Assert.Equal(attempts, session.ResumeAttempts);
        Assert.False(session.Reconnecting);
        Assert.Equal(ReconnectEnding.Cancelled, session.Ending);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Kicked_player_does_not_come_back()
    {
        Require.Artwork();
        using var server = Boot(5);
        using var wire = new Wire(server.BoundPort);
        var (session, ship) = Seat(server, wire, 5);
        using var owned = session;
        var seats = (System.Collections.IDictionary)typeof(Srv).GetField("_peerShips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
        object peer = seats.Keys.Cast<object>().Single();
        typeof(Srv).GetMethod("BootAdminPlayer", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(server, [peer, ship, QuitSideReason.AdminBooted, ""]);
        Assert.True(Pump(() => session.Lost, server));
        wire.Cut();
        for (int i = 0; i < 100; i++) { server.TickSim(); Thread.Sleep(2); }
        Assert.Equal(0, session.ResumeAttempts);
        Assert.Equal(0, session.ReconnectRound);
        Assert.Equal(0, server.ReconnectParkedShipCount);
        lock (session.Gate) Assert.Equal(QuitSideReason.AdminBooted, session.World.OwnMissionDeparture!.Reason);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Without_an_offer_the_loss_is_final_at_once_and_a_reused_session_forgets_an_older_offer()
    {
        Require.Artwork();
        using var server = Boot(null);
        using var wire = new Wire(server.BoundPort);
        var (session, _) = Seat(server, wire, 5);
        using var owned = session;
        session.DisableAutoReconnect();
        wire.Cut();
        Assert.True(Pump(() => session.Lost, server));
        Assert.Equal(0, session.ReconnectRound);
        Assert.Null(session.Ending);
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(5)]
    [InlineData(20)]
    public void Client_uses_the_time_the_server_holds_the_ship(double grace)
    {
        Require.Artwork();
        using var server = Boot(grace);
        using var wire = new Wire(server.BoundPort);
        var (session, ship) = Seat(server, wire, null);
        using var _ = session;
        Assert.Equal(grace, session.OfferedReconnectSeconds);
        wire.Swallow = true;
        wire.Cut();
        // At the real tick rate: the server's window is counted in ticks, and here it is as long as the client's.
        Assert.True(Pump(50, () => session.ReconnectPending, server));
        Assert.InRange(session.ReconnectSecondsLeft, grace - 1.5, grace);
        Assert.True(Pump(50, () => server.ReconnectParkedShipCount == 1, server));
        wire.Swallow = false;
        Assert.True(Pump(50, () => !session.ReconnectPending, server));
        Assert.Equal(ReconnectEnding.SameShip, session.Ending);
        Assert.True(Pump(() => { lock (session.Gate) return session.World.MyShipId == ship; }, server));
        Assert.Equal(grace, session.OfferedReconnectSeconds);
        Assert.True(session.AutoReconnect);   // the next loss too
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Client_asks_a_server_with_the_default_setting_and_takes_no_for_an_answer()
    {
        Require.Artwork();
        using var server = Boot(null);
        using var wire = new Wire(server.BoundPort);
        var (session, id) = Seat(server, wire, null);
        using var _ = session;
        Assert.Equal(session.ResumeToken, server.Ships.Single(s => s.Ship.Id == id).ResumeToken);   // it did ask
        Assert.Null(session.OfferedReconnectSeconds);
        Assert.False(session.AutoReconnect);
        wire.Cut();
        Assert.True(Pump(() => session.Lost, server));
        Assert.Equal(ReconnectEnding.NotOffered, session.Ending);
        Assert.Equal((0, 0), (session.ReconnectRound, session.ResumeAttempts));
    }

    /// <summary>The line goes silent in flight and closes two seconds later: those two seconds are gone.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Seconds_left_count_from_the_silence_not_from_the_close()
    {
        Require.Artwork();
        using var server = Boot(20);
        using var wire = new Wire(server.BoundPort);
        var (session, _) = Seat(server, wire, null);
        using var owned = session;
        Assert.True(Pump(() => { lock (session.Gate) return session.World.Ships.TryGetValue(session.World.MyShipId!.Value, out var own) && own.Latest is not null; }, server));
        wire.Mute = true;
        long silent = Environment.TickCount64;
        Assert.True(Pump(() => Environment.TickCount64 - silent > 2000, server));
        wire.Swallow = true;
        wire.Cut();
        Assert.True(Pump(() => session.ReconnectPending, server));
        double gone = (Environment.TickCount64 - silent) / 1000.0;
        Assert.InRange(session.ReconnectSecondsLeft, 20 - gone - 0.75, 20 - gone + 0.25);
    }

    [Fact]
    public void Every_ending_says_what_to_do_and_the_seconds_are_not_spoken()
    {
        var waiting = ReconnectNotice.Waiting(3.2);
        Assert.Equal("Connection lost, reconnecting", waiting.Title);
        Assert.Contains("4 seconds left", waiting.Message);
        Assert.Contains("1 second left", ReconnectNotice.Waiting(0.4).Message);
        Assert.EndsWith("The time may be up. Still trying.", ReconnectNotice.Waiting(0).Message);
        Assert.Equal(waiting.Announcement, ReconnectNotice.Waiting(1).Announcement);
        Assert.Equal([ReconnectAction.Cancel], waiting.Actions);
        foreach (var ending in Enum.GetValues<ReconnectEnding>())
        {
            var notice = ReconnectNotice.Ended(ending, "your client is too old");
            Assert.DoesNotContain("\n", notice.Announcement);
            if (ending is ReconnectEnding.SameShip or ReconnectEnding.BackInLobby) Assert.Empty(notice.Actions);
            else Assert.Contains(ReconnectAction.ServerList, notice.Actions);
            Assert.All(notice.Title + notice.Message, c => Assert.InRange(c, ' ', '~'));   // the HUD fonts
        }
        Assert.Contains("your client is too old", ReconnectNotice.Ended(ReconnectEnding.Refused, "your client is too old.").Message);
    }

    /// <summary>A loopback line between client and server that can be cut, moved to another server, or left open
    /// without passing anything on.</summary>
    private sealed class Wire : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly List<(Socket Client, Socket? Server)> _lines = [];
        private long _bytes;
        private volatile bool _closed;

        public Wire(ushort target)
        {
            Target = target;
            _listener.Start();
            Port = (ushort)((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Accept();
        }

        public ushort Port { get; }
        public volatile ushort Target;
        public volatile bool Swallow;
        /// <summary>The line stays open and passes nothing on, in either direction.</summary>
        public volatile bool Mute;
        public long BytesFromClient => Interlocked.Read(ref _bytes);

        private async Task Accept()
        {
            while (true)
            {
                Socket client;
                try { client = await _listener.AcceptSocketAsync(); }
                catch (Exception) { return; }
                if (_closed) { client.Dispose(); continue; }
                Socket? server = null;
                if (!Swallow)
                {
                    server = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try { await server.ConnectAsync(IPAddress.Loopback, Target); }
                    catch (Exception) { client.Dispose(); server.Dispose(); continue; }
                }
                client.NoDelay = true;
                lock (_lines) _lines.Add((client, server));
                _ = Copy(client, server, count: true);
                if (server is not null) _ = Copy(server, client, count: false);
            }
        }

        private async Task Copy(Socket from, Socket? to, bool count)
        {
            var buffer = new byte[16384];
            try
            {
                while (await from.ReceiveAsync(buffer) is > 0 and var n)
                {
                    if (count) Interlocked.Add(ref _bytes, n);
                    if (to is not null && !Mute) await to.SendAsync(buffer.AsMemory(0, n));
                }
            }
            catch (Exception) { }   // cut
        }

        public void Cut() => Cut(both: true);
        public void CutClientSideOnly() => Cut(both: false);
        private void Cut(bool both)
        {
            lock (_lines)
            {
                foreach (var (client, server) in _lines) { client.Dispose(); if (both) server?.Dispose(); }
                if (both) _lines.Clear();
            }
        }

        public void Close() { _closed = true; _listener.Stop(); Cut(); }
        public void Dispose() => Close();
    }
}
