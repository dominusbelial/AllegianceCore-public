using System.Diagnostics;
using System.Text.Json;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.Tests;

/// <summary>SS2 — commander "You" on the second side: the seat, the lead, the AI commander on the other side only, and an
/// order a bot obeys. The long economic proof on side 0 stays with P728.</summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
public class SS2CommanderSideLiveTests
{
    [SkippableFact]
    public async Task You_command_the_second_side()
    {
        Require.Artwork();
        using var host = await SkirmishHost.StartAsync(new() { Commander = SkirmishCommander.You, PlayerCiv = 18, PlayerSide = 1 });
        Assert.Equal((short)1, host.PlayerSide);
        using var pilot = new ConnectionSession();
        const string name = "skirmish-test-pilot";
        pilot.Connect(host.Port, name);
        pilot.SendLogonRequest(new() { CharacterName = name, FedsrvVer = LogonRequest.MsgVer,
            ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw", CrcFileList = -1, SteamAuthTicket = new byte[16] });
        pilot.WaitForAck(10000);
        pilot.SendPositionReq(1);
        bool ready = false;
        async Task Until(Func<bool> done, string what, int seconds = 90)
        {
            for (var timer = Stopwatch.StartNew(); timer.Elapsed.TotalSeconds < seconds; await Task.Delay(100))
            {
                lock (pilot.Gate)
                {
                    if (!ready && pilot.World.MyShipId is { } id) { pilot.SendAutoDonate(-1); pilot.SendPlayerReady(true, id); ready = true; }
                    if (!pilot.World.IsTeamLeader && pilot.World.MyShipId is { } self && pilot.World.AutoDonateTargetByShipId.ContainsKey(self)) pilot.SendAutoDonate(-1);
                    pilot.SendPing();
                }
                if (done()) return;
                Assert.True(host.BotsAlive, host.Failure);
            }
            Assert.Fail(what);
        }
        await Until(() => { lock (pilot.Gate) return pilot.World is { IsTeamLeader: true, MySideId: 1 } && pilot.World.Mission?.Stage == MissionStageMessage.StageStarted; },
            "the player does not lead side 1");
        Assert.Equal([3, 18], host.Options.CreateConfig().Games![0].CivIds!);
        // Only the other side has an AI commander, and the bots of both sides are 4 and 5.
        await Until(() => host.Stats.ValueKind == JsonValueKind.Object && host.Stats.GetProperty("workers").EnumerateArray()
            .Any(w => w.GetProperty("report").TryGetProperty("research", out var r) && r.GetArrayLength() == 1 && r[0].GetProperty("Side").GetInt32() == 0),
            "the AI commander is not on side 0 alone");
        short[] Bots(int side) { lock (pilot.Gate) return [.. pilot.World.Ships.Values.Where(x => x.SideId == side && x.CharacterName.StartsWith("mcp-w")).Select(x => x.ShipId)]; }
        await Until(() => Bots(1).Length == 4, "side 1 does not have four bots and a free place");
        lock (pilot.Gate) Assert.DoesNotContain(pilot.World.Ships.Values, x => x.CharacterName.StartsWith("research-cmd1-"));

        // The commander screen's own message; a durable target beside its own base, as in P728.
        short target = host.OnSimulation(s =>
        {
            var mission = s.Missions[0];
            var type = mission.Core.DroneTypes.Values.Where(d => d.PilotType == Ship.PilotTypeBuilder)
                .OrderByDescending(d => mission.Core.HullTypes[d.HullTypeId].HitPoints).First();
            var (sector, station) = mission.Sectors.SelectMany(c => c.StationRuntimes.Select(st => (c, st))).First(x => x.st.SideId == 0 && !x.st.Dead);
            return s.SpawnNpcShip(mission, sector, 0, station.Center + new Allegiance.Core.Collision.Vector3(1000, 0, 0), type.DroneTypeId).Id;
        });
        long asked = 0;
        short[] mine = Bots(1);
        await Until(() =>
        {
            if (Environment.TickCount64 - asked > 2000)
            {
                asked = Environment.TickCount64;
                foreach (short bot in mine)
                    pilot.SendChat("", ChatTarget.Individual, bot, commandId: OrderChange.CidAttack, otTarget: (short)IgcObjectType.Ship, oidTarget: target);
            }
            return host.Stats.GetProperty("workers").EnumerateArray().Any(w => w.GetProperty("report").GetProperty("commanderOrders")
                .EnumerateArray().Any(o => mine.Contains(o.GetProperty("Ship").GetInt16()) && o.GetProperty("OrderedTarget").GetInt16() == target));
        }, "no bot of side 1 took the order");
        Assert.Equal(0, host.OnSimulation(s => s.SimPassStageFailures));
    }
}
