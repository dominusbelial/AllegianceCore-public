using System.Diagnostics;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;
using static Allegiance.TestInfra.BM1BombRunWorld;

namespace Allegiance.ClientCore.Tests;

/// <summary>BM1 — a small real battle, the bots of both sides split over two bot managers as the game splits them over programs. A person of
/// side 0 sits in the hangar and only listens: the AI commander orders a bomb run, the leader says yes and is in flight
/// in a bomber. Then the leader is shot down: the person and the bots both see that the run is over.</summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
public sealed class BM1BombMissionLiveTests(ITestOutputHelper output)
{
    private const string Pilot = "bm1-pilot";

    [SkippableFact]
    public async Task The_AI_commander_sends_a_leader_and_the_run_ends_for_all_when_it_is_shot_down()
    {
        Require.Artwork();
        using var server = new Allegiance.Server.Server();
        server.Boot(new SkirmishOptions { Size = SkirmishSize.Medium, TechMode = "unlocked", StartCountdownSeconds = 1, EarlyBotStrikes = true }.CreateConfig());
        using var stop = new CancellationTokenSource();
        var gate = new object();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { double cost; lock (gate) cost = server.TickWork(); server.TickCadence(cost); } }) { IsBackground = true };
        ticker.Start();
        try
        {
            using var settings = DriverEnvironment.Activate(new Dictionary<string, string?> { ["ALLEGIANCE_LOCAL_PILOT"] = Pilot, ["ALLEGIANCE_SKIRMISH_COMMANDER"] = "" });
            using var first = new BotManager("127.0.0.1", server.BoundPort, new WorkerPartition(0, 2));
            using var second = new BotManager("127.0.0.1", server.BoundPort, new WorkerPartition(1, 2));
            using var session = new ConnectionSession();
            session.Connect(server.BoundPort, Pilot);
            session.SendLogonRequest(new()
            {
                CharacterName = Pilot, FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
                Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72901,
            });
            session.WaitForAck(10000);
            session.SendPositionReq(0);
            var args = SkirmishBotsHost.SpawnArguments([6, 6], paceHome: false, earlyStrikeDeadline: 3600);
            foreach (var answer in await Task.WhenAll(Task.Run(() => McpTools.Handle("spawn_scenario", args, first)), Task.Run(() => McpTools.Handle("spawn_scenario", args, second)))) Assert.NotEqual(true, answer.IsError);

            var book = new BombMissionBook();
            var watch = Stopwatch.StartNew();
            bool ready = false, yes = false, shown = false;
            long heard = 0;
            BombMissionPhase? told = null;
            BombMission? mission = null;
            bool shot = false, tookOff = false;
            while (watch.Elapsed.TotalSeconds < 120 && !tookOff)
            {
                lock (session.Gate)
                {
                    var world = session.World;
                    if (!ready && world.MyShipId is { } me) { session.SendPlayerReady(true, me); ready = true; }
                    session.SendPing();
                    if (world.Mission?.Stage == MissionStageMessage.StageStarted)
                    {
                        if (!shown) { shown = true; Task.Run(ShowTheMap); }
                        var news = world.Events.ChatsAfter(heard).ToArray();
                        heard = world.Events.ChatSequence;
                        book.Step(world, BM1BombRunWorld.Core, 0, watch.Elapsed.TotalSeconds, news);
                        if (book.Mission is { } now && (now != mission || now.Phase != told))
                        {
                            (mission, told) = (now, now.Phase);
                            output.WriteLine($"{watch.Elapsed.TotalSeconds:F0} s: leader {now.Leader}, base {now.Base}, {now.Phase} {now.End}");
                        }
                        if (mission is not null && news.Any(c => c.SidSender == mission.Leader && (c.VoiceOver is 15 or 18 or 76 or 77 or 237))) yes = true;
                        if (shot && mission is { Open: false }) tookOff = world.Ships[mission.Leader].AcceptedCommandId != OrderChange.CidAttack;
                        if (mission is { Launched: true, Open: true } && !shot)
                            Assert.Equal(Showcase.HullRole.Bomber, Showcase.ClassifyHull(BM1BombRunWorld.Core.HullTypes[world.Ships[mission.Leader].HullId]));
                    }
                }
                if (yes && !shot && mission is { Launched: true, Open: true })
                {
                    shot = true;
                    lock (gate)
                    {
                        var leader = server.Ships.Single(l => l.Ship.Id == mission.Leader).Ship;
                        server.Host.KillShipEvent(server.SimNow, leader, null, 1000, leader.Position, leader.Position);
                    }
                }
                await Task.Delay(100);
            }
            Assert.True(mission is { Launched: true }, $"no leader launched: {mission?.Phase} {mission?.End}");
            Assert.True(yes, "the leader never said yes");
            Assert.Equal(BombMissionEnd.BomberLost, mission!.End);
            Assert.True(tookOff, "the leader still shows the order of a run that is over");
        }
        finally { stop.Cancel(); ticker.Join(5000); }

        // What the scouts find in the first minutes of a battle: the way and the bases.
        void ShowTheMap()
        {
            lock (gate)
                foreach (var sector in server.Missions[0].Sectors)
                    for (short side = 0; side < 2; side++)
                    {
                        foreach (var station in sector.StationRuntimes) station.SideVisibility.SetSideVisibility(side, true);
                        foreach (var warp in sector.Warps) warp.SideVisibility.SetSideVisibility(side, true);
                    }
        }
    }
}
