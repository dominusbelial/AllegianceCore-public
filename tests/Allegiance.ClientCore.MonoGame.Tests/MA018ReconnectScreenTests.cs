using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-018 — the desktop's side: who may reconnect, what the panel does with keys, and where its buttons lead.
/// The peer is a scripted server on loopback; the real server is in <c>MA018ReconnectTests</c>.</summary>
[Collection("LiveNetwork")]
public sealed class MA018ReconnectScreenTests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Variable = "ALLEGIANCE_RECONNECT_GRACE_SECONDS";
    private readonly string? _before = Environment.GetEnvironmentVariable(Variable);
    public void Dispose() => Environment.SetEnvironmentVariable(Variable, _before);

    private static object? Get(Game1 game, string field) => typeof(Game1).GetField(field, Hidden)!.GetValue(game);
    private static void Set(Game1 game, string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private static object? Call(Game1 game, string method, params object?[] arguments) => typeof(Game1).GetMethod(method, Hidden)!.Invoke(game, arguments);
    private static ReconnectNotice? Notice(Game1 game) => (ReconnectNotice?)Get(game, "_reconnectNotice");
    private static string State(Game1 game) => Get(game, "_state")!.ToString()!;
    private static bool Update(Game1 game) => (bool)Call(game, "UpdateReconnect", 1 / 60d)!;

    private static Game1 NewGame(HudStyle style, ConnectionSession session, string state = "Flying")
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        Set(game, "_session", session);
        Set(game, "_hudSettings", new HudSettings { Style = style });
        Set(game, "_introProofKeys", Array.Empty<Keys>());   // keys come from the test, and focus is not needed
        Set(game, "_lanJoinPassword", new StringBuilder());
        var field = typeof(Game1).GetField("_state", Hidden)!;
        field.SetValue(game, Enum.Parse(field.FieldType, state));
        return game;
    }

    private static void Press(Game1 game, params Keys[] keys)
    {
        foreach (var held in new[] { [], keys, Array.Empty<Keys>() })
        {
            Set(game, "_introProofKeys", held);
            Update(game);
        }
    }

    [Fact]
    public void Only_a_remote_server_with_an_offer_arms_it()
    {
        Environment.SetEnvironmentVariable(Variable, null);
        using var session = new ConnectionSession();
        var game = NewGame(HudStyle.Modern, session);
        Call(game, "ArmReconnect", false);
        Assert.False(session.AutoReconnect);   // MA-018B: the server has not answered yet
        Assert.True(session.ReconnectForPlayer);

        Environment.SetEnvironmentVariable(Variable, "5");
        Call(game, "ArmReconnect", false);
        Assert.True(session.AutoReconnect);
        Assert.True(session.ReconnectForPlayer);

        // The same session is reused for the next join, so each local kind must also switch it off again.
        Call(game, "ArmReconnect", true);
        Assert.False(session.AutoReconnect);
        foreach (string field in new[] { "_skirmish", "_trainingSession", "_embeddedHost", "_benchmark" })
        {
            Call(game, "ArmReconnect", false);
            Assert.True(session.AutoReconnect);
            Set(game, field, RuntimeHelpers.GetUninitializedObject(typeof(Game1).GetField(field, Hidden)!.FieldType));
            Call(game, "ArmReconnect", false);
            Assert.False(session.AutoReconnect);
            Assert.False(session.ReconnectForPlayer);
            Set(game, field, null);
        }
    }

    [Theory]
    [InlineData(HudStyle.Classic)]
    [InlineData(HudStyle.Modern)]
    public async Task Waiting_panel_owns_the_keys_and_only_Escape_stops_it(HudStyle style)
    {
        await using var peer = new Peer();
        using var session = await peer.JoinAsync(window: 20);
        var game = NewGame(style, session);
        Assert.False(Update(game));
        peer.Answer = false;
        peer.Cut();
        await Until(() => session.ReconnectPending);
        Assert.True(Update(game));
        Assert.Equal(ReconnectNotice.WaitingTitle, Notice(game)!.Title);
        Assert.True((bool)typeof(Game1).GetProperty("ChatTextBlocked", Hidden)!.GetValue(game)!);
        Press(game, Keys.Enter);
        Press(game, Keys.Space, Keys.B, Keys.W);
        Assert.True(session.ReconnectPending);
        Press(game, Keys.Escape);
        Update(game);
        Assert.Equal(ReconnectEnding.Cancelled, session.Ending);
        Assert.Null(Notice(game));
        Assert.Equal("Lobby", State(game));
        Assert.True(session.IsDisposed);
    }

    [Theory]
    [InlineData(HudStyle.Classic)]
    [InlineData(HudStyle.Modern)]
    public async Task Back_in_the_same_ship_returns_the_game_but_not_the_keys_held_meanwhile(HudStyle style)
    {
        await using var peer = new Peer();
        using var session = await peer.JoinAsync(window: 20);
        var game = NewGame(style, session);
        peer.Cut();
        await Until(() => session.ReconnectRound == 1);
        Set(game, "_introProofKeys", new[] { Keys.Space });
        Assert.True(Update(game));
        await Until(() => session.Ending is not null);
        Assert.Equal(ReconnectEnding.SameShip, session.Ending);
        // The scripted server repeats no world, so the panel stays until its limit. A key first pressed now counts too.
        Set(game, "_introProofKeys", new[] { Keys.Space, Keys.F });
        Assert.True(Update(game));
        Set(game, "_reconnectLoading", 60d);
        Assert.False(Update(game));
        Assert.Equal("Flying", State(game));
        Assert.Contains("same ship", (string)Get(game, "_reconnectToast")!);
        var keys = (KeyboardState)Call(game, "WithoutReconnectKeys", new KeyboardState(Keys.Space, Keys.F, Keys.W))!;
        Assert.Equal([Keys.W], keys.GetPressedKeys());
        Call(game, "WithoutReconnectKeys", new KeyboardState());
        Assert.True(((KeyboardState)Call(game, "WithoutReconnectKeys", new KeyboardState(Keys.Space))!).IsKeyDown(Keys.Space));
    }

    [Theory]
    [InlineData(HudStyle.Classic)]
    [InlineData(HudStyle.Modern)]
    public async Task Refusal_shows_the_servers_reason_and_leads_to_the_server_list(HudStyle style)
    {
        await using var peer = new Peer();
        using var session = await peer.JoinAsync(window: 20);
        var game = NewGame(style, session);
        peer.Refusal = "your client is older than this server's minimum";
        peer.Cut();
        await Until(() => session.ReconnectRound == 1);
        Update(game);
        await Until(() => session.Lost);
        Assert.True(Update(game));
        Assert.Contains(peer.Refusal, Notice(game)!.Message);
        Assert.Equal([ReconnectAction.JoinAgain, ReconnectAction.ServerList], Notice(game)!.Actions);
        Assert.Equal("Disconnected", State(game));
        Press(game, Keys.Right);
        Assert.Equal(1, Get(game, "_reconnectSelected"));
        Press(game, Keys.Enter);
        Assert.Equal("Lobby", State(game));
        Assert.Equal("The server refused.", Get(game, "_lobbyError"));
    }

    /// <summary>MA-018B — the ordinary way in: the game arms the session, the logon asks, the answer decides.</summary>
    [Theory]
    [InlineData(HudStyle.Classic, 5000u, null, "5 seconds left")]
    [InlineData(HudStyle.Modern, 20_000u, null, "20 seconds left")]
    [InlineData(HudStyle.Modern, 20_000u, "9", "9 seconds left")]   // a test's own number wins
    public async Task Panel_counts_down_the_servers_time(HudStyle style, uint offer, string? variable, string expected)
    {
        Environment.SetEnvironmentVariable(Variable, variable);
        await using var peer = new Peer { Offer = offer };
        Game1 game = null!;
        using var session = await peer.JoinAsync(s => Call(game = NewGame(style, s), "ArmReconnect", false));
        Assert.Equal(session.ResumeToken, peer.Token);
        peer.Answer = false;
        peer.Cut();
        await Until(() => session.ReconnectPending);
        Assert.True(Update(game));
        Assert.Contains(expected, Notice(game)!.Message);
        session.CancelReconnect();
    }

    [Theory]
    [InlineData(HudStyle.Classic)]
    [InlineData(HudStyle.Modern)]
    public async Task Server_without_an_offer_leaves_the_usual_screen(HudStyle style)
    {
        Environment.SetEnvironmentVariable(Variable, null);
        await using var peer = new Peer();
        Game1 game = null!;
        using var session = await peer.JoinAsync(s => Call(game = NewGame(style, s), "ArmReconnect", false));
        Assert.Equal(session.ResumeToken, peer.Token);
        peer.Cut();
        Assert.True(session.Lost);
        Assert.False(Update(game));
        Assert.Null(Notice(game));
        Assert.Equal(1, peer.Logons);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "_skirmish")]
    [InlineData(false, "_trainingSession")]
    [InlineData(false, "_embeddedHost")]
    [InlineData(false, "_benchmark")]
    public async Task Games_on_this_computer_send_no_token_and_ignore_an_offer(bool training, string? field)
    {
        Environment.SetEnvironmentVariable(Variable, null);
        await using var peer = new Peer { Offer = 5000 };
        using var session = await peer.JoinAsync(s =>
        {
            var game = NewGame(HudStyle.Modern, s);
            if (field is not null) Set(game, field, RuntimeHelpers.GetUninitializedObject(typeof(Game1).GetField(field, Hidden)!.FieldType));
            Call(game, "ArmReconnect", training);
        });
        Assert.Equal(0u, peer.Token);
        peer.Cut();
        Assert.True(session.Lost);
        Assert.Equal(1, peer.Logons);
    }

    /// <summary>MA-018B — what the seconds are counted from. The server was last heard three seconds before the loss.</summary>
    [Theory]
    [InlineData(true, null, 17)]     // flying: the server never pauses there
    [InlineData(false, 2500, 17)]    // docked, and a ping stayed without an answer
    [InlineData(false, 300, 20)]     // docked, the last ping is too young to say anything
    [InlineData(false, null, 20)]    // docked, nobody had anything to say
    [InlineData(true, null, 0, 40)]  // silent for longer than the server holds the ship: zero, but it still tries
    public async Task Seconds_count_from_the_moment_the_line_dropped(bool flying, int? pingAgo, double expected, int heardAgo = 3)
    {
        await using var peer = new Peer { Offer = 20_000 };
        using var session = await peer.JoinAsync(s => s.ReconnectWhenOffered());
        peer.Answer = false;
        lock (session.Gate)
        {
            object own = typeof(ClientWorld).GetMethod("Upsert", Hidden, [typeof(short)])!.Invoke(session.World, [(short)123])!;
            typeof(ShipEntity).GetProperty("StationId")!.SetValue(own, (short)(flying ? -1 : 4));
            void Field(string name, object? value) => typeof(ConnectionSession).GetField(name, Hidden)!.SetValue(session, value);
            Field("_lastServerMessageTick", Environment.TickCount64 - heardAgo * 1000);
            Field("_unansweredSince", pingAgo is { } ms ? Environment.TickCount64 - ms : null);
        }
        peer.Cut();
        Assert.InRange(session.ReconnectSecondsLeft, Math.Max(0, expected - 0.5), expected);
        await Until(() => session.ResumeAttempts > 0);
        Assert.True(session.ReconnectPending);
        session.CancelReconnect();
    }

    private static async Task Until(Func<bool> done)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!done()) await Task.Delay(5, limit.Token);
    }

    /// <summary>A server that only knows the logon, behind the session's transport seam.</summary>
    private sealed class Peer : ITransport, IAsyncDisposable
    {
        private ITransportSite _site = null!;
        private bool _first = true;
        public bool Answer = true;
        public string? Refusal;
        public uint? Offer;
        public uint Token;
        public int Logons;
        public string ProtocolName => "test";
        public bool IsConnected { get; private set; }
        public ConnectionId LocalId => ConnectionId.Server;
        public ushort BoundPort => 0;

        public Task<ConnectionSession> JoinAsync(double window) =>
            JoinAsync(s => { s.ReconnectForPlayer = true; s.EnableAutoReconnect(window); });

        public async Task<ConnectionSession> JoinAsync(Action<ConnectionSession> arm)
        {
            var session = new ConnectionSession();
            typeof(ConnectionSession).GetProperty("TransportFactoryForTesting", Hidden)!
                .SetValue(session, (Func<ITransportSite, ITransport>)(site => { _site = site; return this; }));
            arm(session);
            await session.ConnectAsync(6073, "MA018");
            session.SendLogonRequest(new LogonRequest { CharacterName = "MA018", FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1 });
            Assert.True(session.Ack!.FValidated);
            typeof(ClientWorld).GetProperty("MyShipId")!.SetValue(session.World, (short)123);
            return session;
        }

        public void Cut() { IsConnected = false; _site.OnSessionLost(); }
        public void Host(ushort port = 0) => throw new NotSupportedException();
        public void Join(string address, ushort port, string name) => throw new NotSupportedException();
        public Task JoinAsync(string address, ushort port, string name, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); IsConnected = true; return Task.CompletedTask; }
        public void Shutdown() => IsConnected = false;
        public void Send(ConnectionId target, ReadOnlySpan<byte> data, bool guaranteed)
        {
            foreach (byte[] message in FedPacket.Unpack(data))
            {
                if (FedMessageHeader.Read(message).Fmid != LogonRequest.Fmid) continue;
                Logons++;
                Token = LogonRequest.Decode(message).ResumeToken;
                if (!Answer) continue;
                bool ok = Refusal is null;
                string text = ok ? _first ? "MA018" : "Welcome back MA018" : Refusal!;
                _first = false;
                _site.OnReceive(ConnectionId.Server, FedPacket.Pack(new LogonAck
                { FValidated = ok, ShipID = (short)(ok ? 123 : 0), CharNameOrFailureReason = text, ReconnectGraceMs = ok ? Offer : null }.Encode()));
            }
        }
        public void SendCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int key) => Send(target, data, false);
        public void SendGuaranteedCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int key) => Send(target, data, true);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
