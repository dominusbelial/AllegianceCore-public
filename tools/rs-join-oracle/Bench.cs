using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsJoinOracle;

/// <summary>
/// Report-only cost of one fresh join's seat + launch burst at 1 and 100
/// already-seated players (RS-H53 item 5). Drives the unchanged server's
/// production join path (`AdvanceSideSelection`) and reports wall time and
/// `GC.GetAllocatedBytesForCurrentThread` for the measured join.
/// </summary>
internal static class Bench
{
    public static int Run(int seatCount, TextWriter stdout)
    {
        var results = new JsonArray();
        foreach (int seated in new[] { 1, 100 })
        {
            using var server = Boot();
            for (uint peer = 1; peer <= seated; peer++)
            {
                Program.Set(server, "_simNow", 0.0);
                Join(server, peer);
                Logon(server, peer, $"Pilot{peer}");
                Program.Dispatch(server, peer,
                    new PositionReq { SideId = (short)((peer - 1) % 2) }.Encode());
                Program.Call(server, "AdvanceSideSelection", 0.0);
            }
            uint next = (uint)seated + 1;
            Program.Set(server, "_simNow", 0.0);
            Join(server, next);
            Logon(server, next, $"Pilot{next}");
            Program.Dispatch(server, next, new PositionReq { SideId = (short)((next - 1) % 2) }.Encode());
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Program.Call(server, "AdvanceSideSelection", 0.0);
            clock.Stop();
            var allocAfter = GC.GetAllocatedBytesForCurrentThread();
            results.Add(new JsonObject
            {
                ["seatedBefore"] = seated,
                ["burstMicroseconds"] = clock.Elapsed.TotalMicroseconds,
                ["allocatedBytes"] = allocAfter - allocBefore,
            });
        }
        stdout.Write(Program.Print(results));
        stdout.Flush();
        return 0;
    }

    private static Srv Boot()
    {
        var node = JsonNode.Parse("""
        {
          "maps": [],
          "maxPlayersPerTeam": 200,
          "missions": [{ "cookie": 1, "over": false, "stage": 2, "password": "",
            "sides": [
              {"id":0,"civId":1,"name":"Alpha","rgba":[1060945085,1059102881,0,1065353216]},
              {"id":1,"civId":3,"name":"Bravo","rgba":[0,1057655435,1062853082,1065353216]}
            ] }]
        }
        """)!;
        return Program.Boot(node);
    }

    private static void Join(Srv server, uint peer)
    {
        var since = (System.Collections.Generic.Dictionary<ConnectionId, long>)
            Program.Get(server, "_preLogonSinceMs")!;
        since[new ConnectionId(peer)] = Environment.TickCount64;
    }

    private static void Logon(Srv server, uint peer, string name)
    {
        var request = new LogonRequest
        {
            CharacterName = name,
            FedsrvVer = LogonRequest.MsgVer,
            Time = 100,
            DwCookie = uint.MaxValue,
            CrcFileList = -1,
        };
        Program.Dispatch(server, peer, request.Encode());
    }
}
