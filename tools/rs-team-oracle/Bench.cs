using System.Diagnostics;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsTeamOracle;

/// <summary>
/// Cost note (report only): one mission-parameter change and one team-info
/// relay per iteration, measured in the oracle's Debug build against four
/// seated peers.
/// </summary>
internal static class Bench
{
    public static int Run(TextWriter stdout)
    {
        var config = new JsonObject
        {
            ["maps"] = new JsonArray(
                new JsonObject { ["file"] = "XXV_simple", ["friendly"] = "25AnniSimple", ["teams"] = 2 }),
            ["maxPlayersPerTeam"] = 4,
            ["missions"] = new JsonArray(new JsonObject
            {
                ["cookie"] = 1,
                ["over"] = false,
                ["stage"] = 0,
                ["password"] = "",
                ["sides"] = Sides(),
            }),
        };
        using var server = Program.Boot(config);
        var capture = new Program.Capture();
        capture.Attach(server);
        for (uint peer = 11; peer <= 14; peer++)
        {
            var since = (Dictionary<ConnectionId, long>)Program.Get(server, "_preLogonSinceMs")!;
            since[new ConnectionId(peer)] = Environment.TickCount64;
            Program.Dispatch(server, peer, new LogonRequest
            {
                CharacterName = $"Pilot{peer}",
                FedsrvVer = LogonRequest.MsgVer,
                Time = 100,
                DwCookie = uint.MaxValue,
                CrcFileList = -1,
            }.Encode());
            Program.Dispatch(server, peer,
                new PositionReq { SideId = (short)(peer % 2) }.Encode());
        }
        Program.Call(server, "AdvanceSideSelection", 0.0);
        var mission = server.Missions[0];
        var current = (MissionParamsMsg)Program.Call(server, "ParamsOf", mission)!;
        var msg = MissionParamsMsg.DecodeParams(current.Encode().AsSpan(4, 252).ToArray());
        msg.NMaxPlayersPerTeam = 2;
        msg.IMaxImbalance = 1;
        msg.IGoalConquestPercentage = 100;
        var bytes = msg.Encode();
        var teamInfo = new SetTeamInfo { SquadId = -1, SideId = 1, SideName = "Renamed" }.Encode();
        const int iterations = 2000;
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            capture.Packets.Clear();
            Program.Dispatch(server, 11, bytes);
        }
        double paramsUs = clock.Elapsed.TotalMilliseconds * 1000 / iterations;
        clock.Restart();
        for (int i = 0; i < iterations; i++)
        {
            capture.Packets.Clear();
            Program.Dispatch(server, 11, teamInfo);
        }
        double infoUs = clock.Elapsed.TotalMilliseconds * 1000 / iterations;
        stdout.Write(Program.Print(new JsonObject
        {
            ["iterations"] = iterations,
            ["paramsMicroseconds"] = paramsUs,
            ["membershipMicroseconds"] = infoUs,
        }));
        stdout.Flush();
        return 0;
    }

    private static JsonArray Sides() => new(
        new JsonObject { ["id"] = 0, ["civId"] = 1, ["name"] = "Alpha",
            ["rgba"] = new JsonArray(1060945085, 1059102881, 0, 1065353216) },
        new JsonObject { ["id"] = 1, ["civId"] = 3, ["name"] = "Bravo",
            ["rgba"] = new JsonArray(0, 1057655435, 1062853082, 1065353216) });
}
