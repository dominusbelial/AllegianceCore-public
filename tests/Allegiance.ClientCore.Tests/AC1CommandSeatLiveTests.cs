using System.Diagnostics;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>AC1 — a thousand random changes of the command against a real local server with the real bot commanders, but without a fleet. What
/// counts is the server's own state: its team leader, and the money in the side's research. The player never buys here, so every coin in it
/// was spent by the AI.</summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
public sealed class AC1CommandSeatLiveTests(ITestOutputHelper output)
{
    private const string Pilot = "ac1-pilot";

    [SkippableFact]
    public async Task A_thousand_changes_on_a_real_server_leave_one_commander_and_no_purchase_while_the_player_commands()
    {
        Require.Artwork();
        using var server = new Allegiance.Server.Server();
        server.Boot(new SkirmishOptions { Size = SkirmishSize.Small, StartCountdownSeconds = 1 }.CreateConfig());
        var gate = new object();
        long ticks = 0;
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() =>
        {
            while (!stop.IsCancellationRequested) { double cost; lock (gate) cost = server.TickWork(); Interlocked.Increment(ref ticks); server.TickCadence(cost); }
        }) { IsBackground = true };
        ticker.Start();
        try
        {
            using var settings = DriverEnvironment.Activate(new Dictionary<string, string?> { ["ALLEGIANCE_LOCAL_PILOT"] = Pilot, ["ALLEGIANCE_SKIRMISH_COMMANDER"] = "" });
            using var bots = new BotManager("127.0.0.1", server.BoundPort, new WorkerPartition(0, 1));
            bots.SetHumanCommandSide(0);
            using var session = Join(server.BoundPort);
            await Until(session, () => session.World.Mission?.Stage == MissionStageMessage.StageStarted, "the start of the battle");
            await Until(session, () => bots.ResearchStatus().Any(r => r.Side == 0), "the AI commander");

            var random = new Random(11);
            var watch = Stopwatch.StartNew();
            double longestTake = 0, longestGive = 0, nextAsk = 0;
            long spentByAi = Spent();
            for (int i = 0; i < 500; i++)
            {
                bots.SetPlayerCommands(new(true));
                long told = Interlocked.Read(ref ticks);
                while (Interlocked.Read(ref ticks) < told + 3) await Task.Delay(1);          // what was on its way has arrived
                long before = Spent();
                await Seat(player: true, i % 25 == 0);
                Assert.DoesNotContain(bots.ResearchStatus(), r => r.Side == 0);
                Assert.Equal(before, Spent());
                bots.SetPlayerCommands(new(false, []));
                await Seat(player: false, i % 25 == 0);
            }
            output.WriteLine($"1000 changes in {watch.Elapsed.TotalSeconds:F0} s; the server's leader followed after {longestTake:F0} ms at most to the player, {longestGive:F0} ms to the AI; the AI spent {Spent() - spentByAi} in between");
            Assert.True(Spent() > spentByAi, "the AI never bought anything, so the test shows nothing");
            Assert.InRange(longestTake, 0, 5000);
            Assert.InRange(longestGive, 0, 5000);
            int commanders;
            lock (gate) commanders = server.Ships.Count(l => SkirmishHost.IsBotCommander(l.Ship.Name, 0));
            Assert.Equal(1, commanders);

            long Spent() { lock (gate) return server.Missions[0].Sides[0].Buckets.Sum(b => (long)b.InvestedMoney); }

            // The game's part (Game1.AiCommander.cs) as a small loop; settled: until the server agrees, else for a random moment.
            async Task Seat(bool player, bool settled)
            {
                var wait = Stopwatch.StartNew();
                int moment = random.Next(10) == 0 ? 120 : random.Next(20);
                nextAsk = 0;
                while (true)
                {
                    bool agreed;
                    short ai;
                    lock (gate) ai = SkirmishHost.BotCommanderShip(server, 0) ?? -1;
                    lock (session.Gate)
                    {
                        var world = session.World;
                        short me = world.MyShipId!.Value, leader = world.TeamLeaderShipIdFor(0) ?? -1;
                        short? pays = world.AutoDonateTargetByShipId.TryGetValue(me, out short to) ? to : null;
                        if (wait.Elapsed.TotalMilliseconds >= nextAsk)
                        {
                            nextAsk = wait.Elapsed.TotalMilliseconds + 1000;
                            if (player) session.SendAutoDonate(-1);
                            else if (leader == me && ai >= 0) { session.SendSetTeamLeader(0, ai); session.SendAutoDonate(ai, world.MyMoney ?? 0); world.ZeroOwnWallet(); }
                            else if (leader != me && pays != leader) session.SendAutoDonate(leader);
                        }
                        session.SendPing();
                        agreed = player ? world.IsTeamLeader : leader != me;
                    }
                    if (settled ? agreed : wait.ElapsedMilliseconds >= moment) break;
                    Assert.True(wait.Elapsed.TotalSeconds < 10, $"the server's leader did not follow (player {player})");
                    await Task.Delay(2);
                }
                if (!settled) return;
                if (player) longestTake = Math.Max(longestTake, wait.Elapsed.TotalMilliseconds); else longestGive = Math.Max(longestGive, wait.Elapsed.TotalMilliseconds);
            }
        }
        finally { stop.Cancel(); ticker.Join(5000); }
    }

    private static ConnectionSession Join(ushort port)
    {
        var session = new ConnectionSession();
        session.World.ShowBotPilotNames = true;       // as in the game
        session.Connect(port, Pilot);
        session.SendLogonRequest(new()
        {
            CharacterName = Pilot, FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
            Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72802,
        });
        session.WaitForAck(10000);
        session.SendPositionReq(0);
        return session;
    }

    private static async Task Until(ConnectionSession session, Func<bool> done, string what)
    {
        bool ready = false;
        for (var wait = Stopwatch.StartNew(); ; await Task.Delay(50))
        {
            lock (session.Gate)
            {
                if (!ready && session.World.MyShipId is { } me) { session.SendPlayerReady(true, me); ready = true; }
                session.SendPing();
            }
            if (done()) return;
            Assert.True(wait.Elapsed.TotalSeconds < 60, what);
        }
    }
}
