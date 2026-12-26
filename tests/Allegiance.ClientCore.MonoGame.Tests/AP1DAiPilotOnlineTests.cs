using System.Diagnostics;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.TransportProof;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>AP1D — the AI pilot on somebody else's server, in the same flight frames as offline.</summary>
public sealed partial class AP1AiPilotTests
{
    private void Online(bool allowed = true)
    {
        Set("_skirmish", null);
        if (allowed) _session.World.Apply(new AiPilots { Allowed = true });
    }
    private ushort Asked => Get<ushort>("_aiAsked");
    private void Answer(bool flying, ushort number, bool allowed = true) => _session.World.Apply(new AiPilots { Allowed = allowed, Flying = flying, Number = number });
    private bool Said(string words) => _session.World.Events.Chats.Any(l => l.Message.Contains(words));
    private int Requests => _wire.Sent.Count(m => m == AiPilots.Fmid);

    [Fact]
    public void AP1D_online_the_ship_changes_hands_in_the_frame_of_the_key_and_the_server_is_told_both_times()
    {
        Online();
        Assert.Null(Call("WhyNoAiPilot"));
        HandOver(brain: false);
        Assert.True(BotFlies);                                        // before the server has answered
        Assert.Equal(1, Requests);
        Answer(flying: true, Asked);
        Frame();
        Assert.True(BotFlies);
        var (mine, flown) = Frame(Keys.Left);
        Assert.False(BotFlies);
        Assert.Equal(mine, flown);
        Assert.Equal(2, Requests);
    }

    [Fact]
    public void AP1D_the_server_says_no()
    {
        Online();
        HandOver(brain: false);
        Answer(flying: false, Asked);
        Frame();
        Assert.False(BotFlies);
        Assert.True(Said("the server does not allow it now"));
        HandOver(brain: false);
        Answer(flying: false, Asked, allowed: false);
        Frame();
        Assert.False(BotFlies);
        Assert.True(Said("this server does not allow it"));
    }

    [Fact]
    public void AP1D_a_server_that_never_answers_ends_it_after_five_seconds()
    {
        Online();
        Set("_nowSeconds", 100.0);
        HandOver(brain: false);
        Set("_nowSeconds", 104.9); Frame();
        Assert.True(BotFlies);
        Set("_nowSeconds", 105.1); Frame();
        Assert.False(BotFlies);
        Assert.True(Said("the server does not answer"));
    }

    [Fact]
    public void AP1D_a_late_answer_to_an_earlier_press_ends_nothing()
    {
        Online();
        HandOver(brain: false);
        ushort first = Asked;
        Frame();                                                      // hands off: a key held since before the hand-over is no press
        Frame(Keys.Left); Frame();
        HandOver(brain: false);
        Answer(flying: true, first); Frame();
        Answer(flying: false, (ushort)(first + 1)); Frame();          // the answer to "I fly again"
        Assert.True(BotFlies);
        Answer(flying: true, Asked); Frame();
        Assert.True(BotFlies);
        Answer(flying: false, Asked); Frame();                        // the server ends it later
        Assert.False(BotFlies);
    }

    [Fact]
    public void AP1D_a_new_battle_or_the_end_of_one_ends_it_online_too()
    {
        Online();
        HandOver(brain: false); Answer(flying: true, Asked);
        _session.World.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageOver });
        Frame();
        Assert.False(BotFlies);
        Assert.NotNull(Call("WhyNoAiPilot"));
    }

    [Fact]
    public void AP1D_an_open_order_is_told_at_the_take_over_and_not_carried_out()
    {
        Online();
        HandOver(brain: false); Answer(flying: true, Asked);
        var order = new QueuedCommandState(OrderChange.CidAttack, Allegiance.Core.IgcObjectType.Station, 200, 7);
        Lease.Beat(null, null, new PilotOrder(order, "Ann", "attack Outpost"));
        Frame();
        while (_wire.Sent.TryDequeue(out _)) { }
        var (mine, flown) = Frame(Keys.W);
        Assert.Equal(mine, flown);
        Assert.True(Said("Open order from Ann: attack Outpost"));
        Assert.False(Get<bool>("_autoPilotEngaged"));
        Assert.All(_wire.Sent, m => Assert.Equal(AiPilots.Fmid, m));   // only "I fly again"
    }

    /// <summary>A real server and a real UDP line on which every packet takes 150 ms each way and one in ten is lost. A second person on a
    /// good line looks on.</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    public async Task AP1D_with_150_ms_of_delay_and_lost_packets_every_take_over_is_in_the_frame_of_the_key()
    {
        Require.Artwork();
        using var server = new Allegiance.Server.Server();
        var config = new SkirmishOptions { Size = SkirmishSize.Small, TechMode = "unlocked", StartCountdownSeconds = 1 }.CreateConfig();
        config.AllowAiPilot = true;
        config.Transport = new() { Protocol = "udp" };
        server.Boot(config);
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) server.TickCadence(server.TickWork()); }) { IsBackground = true };
        ticker.Start();
        using var line = new ImpairedUdpProxy(server.UdpGameTransport!.BoundPort, loss: 0.10, delayMs: 150, jitterMs: 20) { Perfect = true };   // bad once they are in: the download at joining has its own limits
        try
        {
            using var witness = await Join(server.BoundPort, null, "Witness", 72702);
            using var far = await Join(server.BoundPort, line.Port, "Ann", 72701);
            // Both have their seats before the countdown can begin.
            foreach (var s in new[] { witness, far }) lock (s.Gate) s.SendPlayerReady(true, s.World.MyShipId!.Value);
            await Until(() => far.World.Mission?.Stage == MissionStageMessage.StageStarted && far.World.AiPilotAllowed, 60);
            line.Perfect = false;
            short me = far.World.MyShipId!.Value;
            await Until(() => witness.World.Ships.ContainsKey(me), 20);
            Set("_skirmish", null); Set("_session", far); Set("_dockedActive", false);
            var random = new Random(150);
            var clock = Stopwatch.StartNew();
            int seen = 0, early = 0;
            for (int i = 0; i < 30; i++)
            {
                Set("_nowSeconds", clock.Elapsed.TotalSeconds);
                HandOver(brain: false);
                Assert.True(BotFlies);
                int wait = i < 26 ? random.Next(20, 350) : 1500;       // most are over before the answer can be here
                for (var held = Stopwatch.StartNew(); held.ElapsedMilliseconds < wait; await Task.Delay(8))
                {
                    Set("_nowSeconds", clock.Elapsed.TotalSeconds);
                    Frame();
                    Assert.True(BotFlies, $"round {i}: {string.Join(" / ", far.World.Events.Chats.Select(c => c.Message))}");
                    if (Name(witness, me) == "Ann_bot") seen++;
                }
                lock (far.Gate) if (far.World.AiPilotAnswer != Asked) early++;
                var (mine, flown) = Frame(Keys.Left);
                Assert.False(BotFlies);                               // no answer was waited for
                Assert.Equal(mine, flown);
                for (int f = random.Next(4); f >= 0; f--) { var next = Frame(Keys.Left); Assert.Equal(next.Mine, next.Flown); }
                Frame();
            }
            Assert.True(early >= 5 && seen > 0, $"{early} taken back before the server's answer, seen {seen}");
            await Until(() => Name(witness, me) == "Ann" && !Granted(far), 10);
            Assert.True(line.Dropped > 0);
            Assert.False(far.Lost);
        }
        finally { stop.Cancel(); ticker.Join(5000); }

        static bool Granted(ConnectionSession s) { lock (s.Gate) return s.World.AiPilotGranted; }
        static string? Name(ConnectionSession s, short id) { lock (s.Gate) return s.World.Ships.TryGetValue(id, out var ship) ? ship.CharacterName : null; }

        static async Task<ConnectionSession> Join(ushort port, ushort? udp, string name, ulong steam)
        {
            var session = new ConnectionSession { World = { ShowBotPilotNames = true } };
            if (udp is { } p) { session.TransportProtocol = "udp"; session.UdpPort = p; }
            await session.ConnectAsync(port, name);
            session.SendLogonRequest(new()
            {
                CharacterName = name, FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL",
                MissionPassword = "pw", Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = steam,
            });
            session.WaitForAck(15000);
            session.SendPositionReq(0);
            await Until(() => session.World.MyShipId is not null, 20);
            return session;
        }
        static async Task Until(Func<bool> done, double seconds)
        {
            for (var wait = Stopwatch.StartNew(); !done(); await Task.Delay(20))
                if (wait.Elapsed.TotalSeconds > seconds) throw new TimeoutException();
        }
    }
}
