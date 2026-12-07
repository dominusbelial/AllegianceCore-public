using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Server;

namespace RsDirectoryOracle;

/// <summary>Scripted replay of the unchanged <see cref="DiscoveryResponder"/>.</summary>
internal static class DiscoveryOracle
{
    internal sealed record Row(
        int Step, string Op, string? RequestHex, string? ReplyHex, int ReplyBytes,
        long Answered, long Dropped, int WindowCount);

    private static readonly PropertyInfo BoundPort =
        typeof(DiscoveryResponder).GetProperty("BoundPort", Program.Private)!;

    public static int Run(string scriptPath)
    {
        JsonNode root = Program.Parse(scriptPath);
        JsonNode settings = root["settings"]!;
        JsonNode snapshot = root["snapshot"]!;
        int rate = settings["rateLimitPerSecond"]!.GetValue<int>();
        int boundPort = settings["boundPort"]!.GetValue<int>();

        string name = snapshot["name"]!.GetValue<string>();
        string map = snapshot["map"]!.GetValue<string>();
        int players = snapshot["players"]!.GetValue<int>();
        int maxPlayers = snapshot["maxPlayers"]!.GetValue<int>();
        string version = snapshot["version"]!.GetValue<string>();
        int gamePort = snapshot["gamePort"]!.GetValue<int>();
        int? udpPort = snapshot["udpPort"]?.GetValue<int>();
        NetworkLink link = Enum.Parse<NetworkLink>(snapshot["hostLink"]!.GetValue<string>(), ignoreCase: true);

        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        using var responder = new DiscoveryResponder(
            () => new DiscoverySnapshot(name, map, players, maxPlayers, version, gamePort, udpPort, link),
            0, rate, "", udp);
        BoundPort.SetValue(responder, boundPort);

        var rows = new List<Row>();
        int step = 0;
        foreach (JsonNode? node in root["actions"]!.AsArray())
        {
            JsonNode action = node!;
            string op = action["op"]!.GetValue<string>();
            string? requestHex = null, replyHex = null;
            int replyBytes = 0;
            switch (op)
            {
                case "send":
                {
                    byte[] data = Convert.FromHexString(action["hex"]!.GetValue<string>());
                    requestHex = Convert.ToHexString(data).ToLowerInvariant();
                    byte[]? reply = responder.ProcessRequest(data, data.Length, null);
                    if (reply is not null) { replyHex = Convert.ToHexString(reply).ToLowerInvariant(); replyBytes = reply.Length; }
                    break;
                }
                case "window":
                {
                    // Deterministic clock emulation: the responder reads
                    // DateTime.UtcNow only through its window start, so pinning
                    // the start to `elapsedMs` ago is exactly a clock advance.
                    int elapsed = action["elapsedMs"]!.GetValue<int>();
                    int count = action["count"]!.GetValue<int>();
                    Program.Set(responder, "_windowStartUtc", DateTime.UtcNow.AddMilliseconds(-elapsed));
                    Program.Set(responder, "_requestsInWindow", count);
                    break;
                }
                case "snapshot":
                {
                    name = action["name"]?.GetValue<string>() ?? name;
                    map = action["map"]?.GetValue<string>() ?? map;
                    players = action["players"]?.GetValue<int>() ?? players;
                    maxPlayers = action["maxPlayers"]?.GetValue<int>() ?? maxPlayers;
                    version = action["version"]?.GetValue<string>() ?? version;
                    gamePort = action["gamePort"]?.GetValue<int>() ?? gamePort;
                    udpPort = action["udpPort"] is { } u ? u.GetValue<int>() : udpPort;
                    if (action["hostLink"] is { } h) link = Enum.Parse<NetworkLink>(h.GetValue<string>(), ignoreCase: true);
                    break;
                }
                default: throw new InvalidDataException($"unknown op {op}");
            }
            rows.Add(new Row(step++, op, requestHex, replyHex, replyBytes,
                responder.RequestsAnswered, responder.RequestsDropped,
                Program.Get<int>(responder, "_requestsInWindow")));
        }
        Console.WriteLine(Program.Print(rows));
        return 0;
    }
}
