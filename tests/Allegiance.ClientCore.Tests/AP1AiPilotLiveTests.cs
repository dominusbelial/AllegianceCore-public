using System.Diagnostics;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>AP1 — the AI pilot against a real local server with no other ship in the battle: it launches the player's ship out of the
/// hangar by itself and finds its way out of the home sector. The game's part (its flight step) is a small loop here.</summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
public sealed class AP1AiPilotLiveTests(ITestOutputHelper output)
{
    [SkippableFact]
    public async Task It_launches_from_the_hangar_and_leaves_the_home_sector()
    {
        Require.Artwork();
        using var server = new Allegiance.Server.Server();
        server.Boot(new SkirmishOptions { Size = SkirmishSize.Small, TechMode = "unlocked", StartCountdownSeconds = 1 }.CreateConfig());
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) server.TickCadence(server.TickWork()); }) { IsBackground = true };
        ticker.Start();
        try { await Fly(server.BoundPort); }
        finally { stop.Cancel(); ticker.Join(5000); }
    }

    private async Task Fly(ushort port)
    {
        using var session = new ConnectionSession();
        session.Connect(port, "ap1-pilot");
        session.SendLogonRequest(new()
        {
            CharacterName = "ap1-pilot", FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL",
            MissionPassword = "pw", Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72701,
        });
        session.WaitForAck(10000);
        session.SendPositionReq(0);
        await Until(() => session.World.MyShipId is not null, 20, "seat");
        lock (session.Gate) session.SendPlayerReady(true, session.World.MyShipId!.Value);
        await Until(() => session.World.Mission?.Stage == MissionStageMessage.StageStarted, 60, "start of the battle");

        using var pilot = new Allegiance.Tools.McpSpawner.AiPilot(() => null);
        var lease = pilot.HandOver(session)!;
        var watch = Stopwatch.StartNew();
        short home = -1, sector = -1;
        double launched = 0;
        while (watch.Elapsed.TotalSeconds < 150 && !(home >= 0 && sector != home))
        {
            lock (session.Gate)
                if (session.World.MyShipId is { } id && session.World.Ships.TryGetValue(id, out var ship) && ship.StationId < 0 && ship.Latest is { } pose)
                {
                    if (home < 0) { home = ship.SectorId; launched = watch.Elapsed.TotalSeconds; }
                    sector = ship.SectorId;
                    lease.ShowPose(id, pose.Position, pose.Velocity, pose.Orientation);
                }
                else lease.HidePose();
            if (lease.TryRead(Environment.TickCount64, out var controls, out int state)) session.CommandControls(controls, state);
            await Task.Delay(40);
        }
        output.WriteLine($"launched after {launched:F1} s from sector {home}, in sector {sector} after {watch.Elapsed.TotalSeconds:F1} s; {pilot.PassTimes().Length} passes");
        Assert.True(home >= 0, "the AI pilot never launched");
        Assert.NotEqual(home, sector);
        lease.Revoke();

        async Task Until(Func<bool> done, double seconds, string what)
        {
            for (var wait = Stopwatch.StartNew(); ; await Task.Delay(50))
            {
                lock (session.Gate) if (done()) return;
                if (wait.Elapsed.TotalSeconds > seconds) throw new TimeoutException(what);
            }
        }
    }
}
