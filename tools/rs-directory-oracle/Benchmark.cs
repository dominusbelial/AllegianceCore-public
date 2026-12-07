using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Allegiance.Server;

namespace RsDirectoryOracle;

/// <summary>
/// Report-only cost measurements of the unchanged C# components: one reply on
/// the UDP responder's request path and one heartbeat publish cycle (payload
/// build plus an in-memory HTTP exchange). Allocations are the managed bytes the
/// calling thread requested.
/// </summary>
internal static class Benchmark
{
    private sealed class InstantHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
    }

    public static int Run(string[] args)
    {
        string mode = args[1];
        int iterations = int.Parse(args[2]);
        return mode switch
        {
            "discovery" => Discovery(iterations),
            "publish" => Publish(iterations),
            _ => 2,
        };
    }

    private static int Discovery(int iterations)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        using var responder = new DiscoveryResponder(
            () => new DiscoverySnapshot("RS H32 Probe", "PCore001.igc", 12, 32, "216", 6073, 6074), 0, 1000000, "", udp);
        typeof(DiscoveryResponder).GetProperty("BoundPort", Program.Private)!.SetValue(responder, 6074);
        byte[] request = Encoding.UTF8.GetBytes(
            "{\"magic\":\"allegiance-disc\",\"v\":1,\"nonce\":\"0123456789ABCDEF\"}");
        for (int i = 0; i < 2000; i++) _ = responder.ProcessRequest(request, request.Length, null);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        int length = 0;
        for (int i = 0; i < iterations; i++)
            length = responder.ProcessRequest(request, request.Length, null)?.Length ?? 0;
        clock.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"{{\"mode\":\"discovery\",\"iterations\":{iterations},\"replyBytes\":{length}," +
            $"\"nsPerReply\":{clock.Elapsed.TotalNanoseconds / iterations:F1},\"bytesPerReply\":{(double)allocated / iterations:F1}}}");
        return 0;
    }

    private static int Publish(int iterations)
    {
        var config = new LobbyConfig
        {
            Url = "http://lobby.invalid/", DisplayName = "RS H32 Probe", PublicAddress = "10.1.2.3",
            HeartbeatIntervalSeconds = 25, PublishPlayerNames = true, Location = "Somewhere",
            MinimumClientVersion = "216",
        };
        var http = new HttpClient(new InstantHandler("{\"id\":\"srv-a\",\"token\":\"tok-a\"}"))
        {
            BaseAddress = new Uri(config.Url),
        };
        var game = new LobbyGameParams(true, 0, true, true, true, true, false, true, false, false, false,
            false, -1, 1000, Teams: 2, MaxPlayersPerGame: 8, MinPlayersPerTeam: 1, MaxPlayersPerTeam: 4,
            NumPlayers: 3, NumNoatPlayers: 1, StartTimeOffsetMs: 15000u, AnySlotsAvailable: true);
        ConstructorInfo ctor = typeof(LobbyHeartbeat)
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 14 && c.GetParameters()[0].ParameterType == typeof(HttpClient));
        object heartbeat = ctor.Invoke([
            http, config, (Func<int>)(() => 3), "Mission One", "PCore001.igc", "216", 6073, null,
            (Func<IReadOnlyList<string>>)(() => new[] { "Alice", "Bob" }),
            (Func<LobbyGameParams?>)(() => game), null, null, "216", false,
        ]);
        typeof(LobbyHeartbeat).GetProperty("MaxGames", Program.Private)!.SetValue(heartbeat, 99);
        typeof(LobbyHeartbeat).GetProperty("UdpPort")!.SetValue(heartbeat, 6074);
        MethodInfo pump = typeof(LobbyHeartbeat).GetMethod("PumpAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var log = new StringWriter();
        TextWriter original = Console.Out;
        Console.SetOut(TextWriter.Synchronized(log));
        try
        {
            for (int i = 0; i < 200; i++)
                ((Task)pump.Invoke(heartbeat, [false])!).GetAwaiter().GetResult();
            long before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++)
                ((Task)pump.Invoke(heartbeat, [false])!).GetAwaiter().GetResult();
            clock.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            // The captured request body length is the serialized payload cost.
            Console.SetOut(original);
            Console.WriteLine($"{{\"mode\":\"publish\",\"iterations\":{iterations}," +
                $"\"nsPerPublish\":{clock.Elapsed.TotalNanoseconds / iterations:F1}," +
                $"\"bytesPerPublish\":{(double)allocated / iterations:F1}}}");
        }
        finally
        {
            Console.SetOut(original);
            http.Dispose();
        }
        return 0;
    }
}
