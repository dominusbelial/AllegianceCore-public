using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.ClientCore.MonoGame.Discovery;
using Allegiance.Core.Discovery;
using Allegiance.Server;

namespace RsDirectoryOracle;

/// <summary>
/// The two genuine-process modes: `probe` runs the unchanged C# client
/// discovery code (DiscoveryEngine.ProbeTargetAsync) against a live responder,
/// and `live` drives the production LobbyHeartbeat against a real lobby over
/// real HTTP (used by the RS-H32 genuine-lobby proof).
/// </summary>
internal static class Probe
{
    public static int Run(string[] args)
    {
        if (args[0] == "probe" && args.Length >= 3)
        {
            var target = new DiscoveryTarget(args[1], int.Parse(args[2]), DiscoverySource.Manual);
            using var engine = new DiscoveryEngine(2000);
            DiscoveredServer? found = engine.ProbeTargetAsync(target);
            var dump = new JsonObject
            {
                ["found"] = found is not null,
                ["name"] = found?.Name,
                ["address"] = found?.Address,
                ["port"] = found?.Port,
                ["map"] = found?.Map,
                ["players"] = found?.Players,
                ["maxPlayers"] = found?.MaxPlayers,
                ["version"] = found?.Version,
                ["udpPort"] = found?.UdpPort,
                ["hostLink"] = found?.HostLink.ToString(),
                ["magic"] = DiscoveryProtocol.Magic,
                ["version1"] = DiscoveryProtocol.Version,
            };
            Console.WriteLine(dump.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
            return found is null ? 1 : 0;
        }
        if (args[0] == "live" && args.Length >= 5)
        {
            string url = args[1], name = args[2];
            int port = int.Parse(args[3]);
            double seconds = double.Parse(args[4]);
            var config = new LobbyConfig { Url = url, DisplayName = name, PublicAddress = "127.0.0.1", HeartbeatIntervalSeconds = 25, Location = "" };
            using var heartbeat = new LobbyHeartbeat(config, () => 0, "RS-H32 Probe", "PCore001.igc", "216", port);
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            string snapshot = "";
            while (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(200);
                snapshot = (string)typeof(LobbyHeartbeat).GetProperty("TestStateSnapshot",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(heartbeat)!;
                if (snapshot.Split('|')[0] != "-") break;
            }
            Console.WriteLine($"{{\"state\":\"{snapshot}\",\"seconds\":{seconds}}}");
            Thread.Sleep(1000);
            return 0;
        }
        Console.Error.WriteLine("probe <host> <port> | live <url> <name> <port> <seconds>");
        return 2;
    }
}
