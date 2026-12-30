using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Xunit.Abstractions;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

[Collection("LiveNetwork")]
public sealed class P660NextMatchLiveTests(ITestOutputHelper output)
{
    private static double Scale(Srv server) => (double)typeof(Srv)
        .GetField("_timeScale", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;

    internal static void End(Srv server) => typeof(Srv)
        .GetMethod("DeclareGameOver", BindingFlags.Instance | BindingFlags.NonPublic)!
        .Invoke(server, [server.Missions[0], (short)0, "P660 forced conquest"]);

    internal static ServerConfig Config(bool enabled, string dilation = "off", double intermission = 2) => new()
    {
        Port = 0,
        SideSelectAutoSeatSeconds = 30,   // P763: these ConnectionSession peers never send POSITIONREQ
        LiveSettings = new()
        {
            TimeDilation = dilation,
            AutoNextMatch = new() { Enabled = enabled, IntermissionSeconds = intermission },
            TestHarness = new() { Enabled = true, Money = 1_000_000, IgnoreTechGate = true },
        },
        Games = [new() { Name = "P660", Map = "m2xspiderw.igc", Teams = 2,
            CivIds = [25, 3], SideNames = ["Alpha", "Bravo"] }],
    };

    /// <summary>
    /// P1056 — deterministic reproduction of the 14.9 s countdown reading, with
    /// ordered steps and no wall-clock waits: the disabled ready-up countdown is
    /// armed inside the game-over rotation, so the briefing clock starts at that
    /// tick, and any later sample is short by however many ticks the sample
    /// lagged. Three ticks here would have read 14.85 s; production's own span
    /// from the arming tick is 15 s + the single completion tick.
    /// </summary>
    [SkippableFact]
    public void Disabled_ready_up_countdown_is_armed_on_the_rotation_tick_and_completes_one_tick_past_its_deadline()
    {
        Require.Artwork();
        using var server = new Srv();
        server.SpawnInitialMinersAtBoot = false;
        server.Boot(Config(false, "off", 8));
        using var a = Connect(server, "P1056-count-A", 10561);
        using var b = Connect(server, "P1056-count-B", 10562);
        const double late = 2636.1478201210366;   // the P660 late-game clock
        typeof(Srv).GetField("_simNow", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(server, late);
        server.Missions[0].Update(late);
        var flags = (System.Collections.IDictionary)typeof(Srv)
            .GetField("_playerReady", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
        var peers = (System.Collections.IDictionary)typeof(Srv)
            .GetField("_peerShips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
        foreach (var key in peers.Keys) flags[key] = true;
        server.Missions[0].Stage = MissionStage.Started;
        End(server);
        var fresh = server.Missions[0];
        Assert.Equal(MissionStage.Starting, fresh.Stage);   // armed inside the rotation
        var deadlines = (Dictionary<Mission, double>)typeof(Srv)
            .GetField("_startCountdownDeadline", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
        Assert.True(deadlines.TryGetValue(fresh, out var deadline), "countdown was not armed");
        Assert.Equal(late + 15.0, deadline);                // exactly 15 s after the rotation tick
        Assert.Equal(15.0, deadline - late, 9);

        // A client observation that lags three ticks: this is the sample point the
        // flaky assertion used (server.SimNow after the reseat pump).
        for (int i = 0; i < 3; i++) server.TickSim();
        Assert.Equal(0.15, server.SimNow - late, 9);
        Assert.Equal(14.85, deadline - server.SimNow, 9);
        Assert.True(deadline - server.SimNow < 14.94, "the lagging sample must fall outside the 14.94 s floor");

        // The server-side span from the arming tick is what the test now measures.
        Pump(server, () => fresh.Stage == MissionStage.Started);
        Assert.InRange(server.SimNow - late, 15.0, 15.06);
        Assert.InRange(server.SimNow - deadline, 0, 0.06);   // strict expiry, one tick past target
        Assert.Equal(0, server.SimPassStageFailures);
    }

    /// <summary>autoNextMatch.singleMatch: with everybody ready, by the timer or by the owner's START_GAME, no second match begins.
    /// The first one is not held back, and everybody stays connected.</summary>
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_single_match_is_not_followed_by_another(bool enabled)
    {
        Require.Artwork();
        using var server = new Srv();
        server.SpawnInitialMinersAtBoot = false;
        var config = Config(enabled, "off", 1);
        config.LiveSettings!.AutoNextMatch.SingleMatch = true;
        server.Boot(config);
        using var a = Connect(server, "mcp-single-A", 10571);
        using var b = Connect(server, "single-B", 10572);
        void ReadyAll()
        {
            var flags = (System.Collections.IDictionary)typeof(Srv).GetField("_playerReady", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
            var peers = (System.Collections.IDictionary)typeof(Srv).GetField("_peerShips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
            foreach (var key in peers.Keys) flags[key] = true;
            foreach (var side in server.Missions[0].Sides) side.Ready = true;
            typeof(Srv).GetMethod("TryAutoStart", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, [server.Missions[0]]);
        }
        ReadyAll();
        Assert.Equal(MissionStage.Starting, server.Missions[0].Stage);   // the one match does start
        Pump(server, () => server.Missions[0].Stage == MissionStage.Started);

        var played = server.Missions[0];
        End(server);
        var fresh = server.Missions[0];
        Assert.NotSame(played, fresh);
        double ended = server.SimNow;
        Pump(server, () => server.SimNow > ended + 3);
        ReadyAll();
        typeof(Srv).GetMethod("StartCountdown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, [fresh, 15f]);   // what START_GAME ends in
        Pump(server, () => server.SimNow > ended + 40);
        Assert.Same(fresh, server.Missions[0]);
        Assert.Equal(MissionStage.NotStarted, fresh.Stage);
        Assert.All(new[] { a, b }, peer => Assert.True(Read(peer, () => peer.World.MyShipId is not null)));
        Assert.All(new[] { a, b }, peer => Assert.True(Read(peer, () => peer.World.Events.Chats.Any(SingleMatchNotice.Is))));

        // A person has to ask for one more, not a bot; that one is single again.
        a.SendStartGame();
        ended = server.SimNow;
        Pump(server, () => server.SimNow > ended + 3);
        Assert.Equal(MissionStage.NotStarted, fresh.Stage);
        b.SendStartGame();
        Pump(server, () => fresh.Stage == MissionStage.Started);
        End(server);
        var third = server.Missions[0];
        Assert.NotSame(fresh, third);
        ended = server.SimNow;
        Pump(server, () => server.SimNow > ended + 40);
        Assert.Equal(MissionStage.NotStarted, third.Stage);
        Assert.Equal(0, server.SimPassStageFailures);
    }

    internal static bool Read(ConnectionSession peer, Func<bool> predicate)
    { lock (peer.Gate) return predicate(); }

    internal static void Pump(Srv server, Func<bool> done, int max = 5000, int tickSleepMs = 1)
    {
        for (int i = 0; i < max; i++)
        {
            if (done()) return;
            server.TickSim(); Thread.Sleep(tickSleepMs);
        }
        Assert.True(done(), "loopback condition timed out");
    }

    internal static Ship ServerShip(Srv server, short id)
    {
        var peers = (System.Collections.IDictionary)typeof(Srv).GetField("_peerShips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
        foreach (var live in peers.Values)
            if (live!.GetType().GetProperty("Ship")!.GetValue(live) is Ship ship && ship.Id == id) return ship;
        throw new InvalidOperationException($"no player ship {id}");
    }

    internal static ConnectionSession Connect(Srv server, string name, ulong id)
    {
        var peer = new ConnectionSession();
        peer.Connect(server.BoundPort, name);
        peer.SendLogonRequest(new()
        {
            CharacterName = name, FedsrvVer = LogonRequest.MsgVer,
            ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
            Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = id,
        });
        Pump(server, () => Read(peer, () => peer.World.MyShipId is not null && peer.World.MySideId is not null));
        return peer;
    }

    [SkippableTheory]
    [InlineData(false, "off")]
    [InlineData(false, "auto")]
    [InlineData(true, "off")]
    [InlineData(true, "auto")]
    public void Late_game_over_rebuild_ready_countdown_started_has_no_clock_jump(bool enabled, string dilation)
    {
        Require.Artwork();
        var saved = Console.Out;
        using var log = new StringWriter();
        Console.SetOut(log);
        try
        {
            using var server = new Srv();
            server.SpawnInitialMinersAtBoot = false;
            server.Boot(Config(enabled, dilation, 8));
            using var a = Connect(server, "P660-human-A", 66001);
            using var b = Connect(server, "P660-human-B", 66002);
            var oldIds = new[] { a.World.MyShipId!.Value, b.World.MyShipId!.Value };
            var sides = new[] { a.World.MySideId!.Value, b.World.MySideId!.Value };
            Assert.NotEqual(sides[0], sides[1]);
            // Simulate a late game on the exact clash41 clock. NotStarted still
            // ticks normally; the old game ends before we tick its ships again.
            const double late = 2636.1478201210366;
            typeof(Srv).GetField("_simNow", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(server, late);
            server.Missions[0].Update(late);
            if (dilation == "auto")
            {
                var observe = typeof(Srv).GetMethod("ObserveTimeDilation", BindingFlags.Instance | BindingFlags.NonPublic)!;
                for (int i = 0; i < 20; i++) observe.Invoke(server, [0.2, 1.0]);
                Assert.True(Scale(server) < 1, "auto dilation must actually slow sim time");
            }
            // Preserve every ready flag to reproduce the original migration
            // starting before the first fresh-mission Update (disabled policy).
            var flags = (System.Collections.IDictionary)typeof(Srv)
                .GetField("_playerReady", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
            var peers = (System.Collections.IDictionary)typeof(Srv)
                .GetField("_peerShips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
            foreach (var key in peers.Keys) flags[key] = true;
            var old = server.Missions[0]; old.Stage = MissionStage.Started;
            var watch = Stopwatch.StartNew();
            End(server);
            var fresh = server.Missions[0];
            Assert.NotSame(old, fresh);
            Assert.Equal(late, fresh.LastUpdate);
            Assert.All(fresh.Sectors, sector => Assert.Equal(late, sector.LastUpdate));
            Assert.Equal(enabled ? MissionStage.NotStarted : MissionStage.Starting, fresh.Stage);
            // P1056 — where the briefing clock starts. Production arms the
            // countdown on a server tick: StartCountdown → StartCountdownAt
            // (Server.Lobby.cs:2097-2098) records target = that tick's _simNow +
            // 15 s, and AdvanceStartCountdowns starts the match on the first tick
            // strictly past target (Server.Lobby.cs:2154; native
            // fsmission.cpp:1926-1938 sets timeStart = Time::Now() +
            // fStartCountdown, FedSrv.CPP:8235 tests now > timeStart). With
            // AutoNextMatch disabled the preserved ready flags finish the
            // rotation's TryAutoStart in the same call (Server.Lobby.cs:1232 →
            // :1959), so the countdown begins at THIS clock (== late). Sampling
            // it below, after waiting for the migrated peers to see their new
            // ship, charged their load-dependent lag (1–3 ticks) to the
            // briefing and read 14.9 s. Enabled missions arm it at the
            // intermission deadline instead, captured after the server-side pump.
            double briefingAt = enabled ? double.NaN : server.SimNow;
            Pump(server, () => Read(a, () => a.World.MyShipId != oldIds[0]
                && (!enabled || a.World.GameOverResult is not null && a.World.IsIntermission))
                && Read(b, () => b.World.MyShipId != oldIds[1]
                    && (!enabled || b.World.IsIntermission && b.World.GameOverResult is not null)));
            double intermissionAt = server.SimNow;
            if (enabled)
            {
                Assert.True(Read(a, () => a.World.CountdownRemainingSeconds() is > 0 and <= 8));
                Assert.True(Read(b, () => b.World.IsIntermission && b.World.GameOverResult is not null));
                // Even ready packets from both clients must not skip the timer.
                a.SendPlayerReady(true, a.World.MyShipId!.Value);
                b.SendPlayerReady(true, b.World.MyShipId!.Value);
                for (int i = 0; i < 10; i++) { server.TickSim(); Thread.Sleep(1); }
                Assert.Equal(MissionStage.NotStarted, fresh.Stage);
                Pump(server, () => fresh.Stage == MissionStage.Starting);
                Assert.InRange(server.SimNow - late, 8, 8.06);
                briefingAt = server.SimNow;   // the server tick that armed the countdown
            }
            Pump(server, () => Read(a, () => a.World.Mission?.Stage == (int)MissionStage.Starting
                && a.World.GameOverResult is null && a.World.CountdownRemainingSeconds() is > 0 and <= 15));
            Pump(server, () => fresh.Stage == MissionStage.Started);
            Assert.InRange(server.SimNow - briefingAt, 14.94, 15.06);
            // A subsequent real update must also work; stage changes alone
            // used to hide the simpass exception behind its isolation barrier.
            for (int i = 0; i < 10; i++) server.TickSim();
            Assert.Equal(server.SimNow, fresh.LastUpdate);
            Pump(server, () => Read(a, () => a.World.Mission?.Stage == (int)MissionStage.Started)
                && Read(b, () => b.World.Mission?.Stage == (int)MissionStage.Started));
            for (int i = 0; i < 2; i++)
            {
                var peer = i == 0 ? a : b;
                Assert.True(peer.Connected);
                Assert.Equal(sides[i], peer.World.MySideId);
                var ship = server.Ships.Single(s => s.Ship.Id == peer.World.MyShipId).Ship;
                Assert.Same(fresh, ship.Mission);
                Assert.NotEqual(oldIds[i], ship.Id);
            }
            Assert.Equal(0, server.SimPassStageFailures);
            Assert.DoesNotContain("[simpass]", log.ToString());
            output.WriteLine($"enabled={enabled} dilation={dilation} scale={Scale(server):F3}; "
                + $"freshClock={late:R}; intermission observed at +{intermissionAt - late:F3}s; "
                + $"briefing at +{briefingAt - late:F3}s; started at +{server.SimNow - late:F3}s; wall={watch.Elapsed.TotalSeconds:F3}s; exceptions=0");
        }
        finally { Console.SetOut(saved); }
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unready_players_wait_when_disabled_and_auto_start_when_enabled(bool enabled)
    {
        Require.Artwork();
        using var server = new Srv(); server.SpawnInitialMinersAtBoot = false;
        server.Boot(Config(enabled));
        using var a = Connect(server, "P660-unready-A", 66011);
        using var b = Connect(server, "P660-unready-B", 66012);
        server.Missions[0].Stage = MissionStage.Started;
        End(server);
        for (int i = 0; i < 100; i++) { server.TickSim(); Thread.Sleep(1); }
        Assert.Equal(enabled ? MissionStage.Starting : MissionStage.NotStarted, server.Missions[0].Stage);
        if (!enabled)
        {
            Assert.Null(a.World.CountdownStartLocalMs);
            a.SendPlayerReady(true, a.World.MyShipId!.Value);
            b.SendPlayerReady(true, b.World.MyShipId!.Value);
        }
        Pump(server, () => server.Missions[0].Stage == MissionStage.Started);
        Assert.True(a.Connected && b.Connected);
    }

    [SkippableFact]
    public void Two_consecutive_matches_deliver_both_players_results_and_reseat_every_peer()
    {
        Require.Artwork();
        using var server = new Srv();
        server.SpawnInitialMinersAtBoot = false;
        server.Boot(Config(true));
        using var a = Connect(server, "P660-two-A", 66031);
        using var b = Connect(server, "P660-two-B", 66032);
        var peers = new[] { a, b };
        var sides = peers.Select(p => p.World.MySideId).ToArray();
        // Use the real ready/countdown transition and wait until both clients
        // have received Started before ending the first match. A direct Stage
        // assignment bypasses the stage broadcast and leaves join traffic in flight.
        a.SendPlayerReady(true, a.World.MyShipId!.Value);
        b.SendPlayerReady(true, b.World.MyShipId!.Value);
        Pump(server, () => server.Missions[0].Stage == MissionStage.Started
            && peers.All(p => Read(p, () => p.World.Mission?.Stage == (int)MissionStage.Started)));
        for (int round = 0; round < 2; round++)
        {
            var old = server.Missions[0];
            var oldIds = peers.Select(p => p.World.MyShipId).ToArray();
            foreach (var live in server.Ships) live.PlayerScore.AddRescue();
            // P1142 E-05 adaptation: native's roster gate requires
            // TimePlayed > 0 (fsmission.cpp:3118) and TimePlayed is the sum of
            // Connect intervals (igc.h:5602-5613) — ending the match in the
            // same tick it started would legitimately yield zero played time
            // and an empty roster. Give the match ~1 s of real play so both
            // players carry a non-zero stint into the results.
            for (int i = 0; i < 20; i++) server.TickSim();
            End(server);
            try
            {
                // A 2 s simulation hold is only 40 ms with the usual accelerated
                // pump. Pool workers can batch the join burst across that entire
                // window, so pace this observation at the production 20 Hz rate.
                Pump(server, () => peers.All(p => Read(p, () => p.World.IsIntermission
                    && p.World.GameOverResult is not null && p.World.GameOverPlayersList.Count == 2
                    && p.World.GameOverPlayersList.All(e => e.Rescues == 1))), max: 100, tickSleepMs: 50);
            }
            catch
            {
                foreach (var p in peers)
                    lock (p.Gate) Console.WriteLine(($"[p660diag] round={round} intermission={p.World.IsIntermission} result={p.World.GameOverResult is not null} "
                        + $"players=[{string.Join(",", p.World.GameOverPlayersList.Select(e => $"{e.CharacterName}:r{e.Rescues}"))}]"));
                throw;
            }
            foreach (var peer in peers)
                Assert.True(Read(peer, () => peer.World.GameOverPlayersList.Select(e => e.CharacterName).Order()
                    .SequenceEqual(new[] { "P660-two-A", "P660-two-B" })));
            Pump(server, () => server.Missions[0].Stage == MissionStage.Started
                && peers.All(p => Read(p, () => p.World.Mission?.Stage == (int)MissionStage.Started
                    && p.World.GameOverResult is null)));
            Assert.NotSame(old, server.Missions[0]);
            for (int i = 0; i < peers.Length; i++)
            {
                Assert.True(peers[i].Connected);
                Assert.NotEqual(oldIds[i], peers[i].World.MyShipId);
                Assert.Equal(sides[i], peers[i].World.MySideId);
                Assert.Same(server.Missions[0], server.Ships.Single(l => l.Ship.Id == peers[i].World.MyShipId).Ship.Mission);
            }
        }
        Assert.Equal(0, server.SimPassStageFailures);
    }
}
