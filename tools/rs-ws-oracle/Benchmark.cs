using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Transport;
using Allegiance.Server;

namespace RsWsOracle;

/// <summary>Report-only per-upgrade loopback cost. Same request bytes, same
/// connect/write/read-head region on both implementations; no speed threshold.</summary>
internal static class Benchmark
{
    internal const string RequestText =
        "GET /game HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
        "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n" +
        "Origin: http://localhost\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n\r\n";

    private sealed class Site : ITransportSite
    {
        public void OnPeerJoined(ConnectionId id, string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data) { }
    }

    internal static double Quantile(double[] values, double q)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        int index = Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * q) - 1);
        return sorted[index];
    }

    private static (byte[] All, bool Complete) One(ushort port, byte[] request)
    {
        using var client = new TcpClient { NoDelay = true };
        client.Connect(IPAddress.Loopback, port);
        NetworkStream stream = client.GetStream();
        stream.Write(request);
        var all = new List<byte>(512);
        var buffer = new byte[1024];
        client.ReceiveTimeout = 5000;
        while (true)
        {
            int n = stream.Read(buffer, 0, buffer.Length);
            if (n == 0) break;
            all.AddRange(buffer[..n]);
            for (int i = 0; i + 3 < all.Count; i++)
                if (all[i] == (byte)'\r' && all[i + 1] == (byte)'\n' && all[i + 2] == (byte)'\r' && all[i + 3] == (byte)'\n')
                    return ([.. all], true);
        }
        return ([.. all], false);
    }

    public static int Run(string[] args)
    {
        int count = args.Length > 1 ? int.Parse(args[1]) : 1000;
        int warmup = args.Length > 2 ? int.Parse(args[2]) : 50;
        var config = new WebSocketConfig
        {
            Enabled = true, Port = 0, BindAddress = "127.0.0.1", Path = "/game",
            AllowedOrigins = ["http://localhost"], AllowLoopbackDevelopment = true,
            MaxConnections = 200000, MaxConnectionsPerIp = 200000, MaxPendingHandshakes = 4096,
            HandshakeAttemptsPerWindow = 100000000, HandshakeAttemptsPerIpPerWindow = 100000000,
        };
        var site = new Site();
        using var host = new WebSocketServerTransport(site, config);
        host.Host(0, IPAddress.Loopback);
        byte[] request = Encoding.Latin1.GetBytes(RequestText);
        bool saw101 = false;
        for (int i = 0; i < warmup; i++)
        {
            var (all, complete) = One(host.BoundPort, request);
            saw101 |= complete && Encoding.Latin1.GetString(all).Contains(" 101 ");
        }
        var ns = new double[count];
        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int i = 0; i < count; i++)
        {
            long start = Stopwatch.GetTimestamp();
            var (all, complete) = One(host.BoundPort, request);
            ns[i] = (Stopwatch.GetTimestamp() - start) * 1_000_000_000.0 / Stopwatch.Frequency;
            saw101 |= complete && Encoding.Latin1.GetString(all).Contains(" 101 ");
        }
        long allocatedAfter = GC.GetTotalAllocatedBytes(precise: true);
        host.Shutdown();
        var ordered = (double[])ns.Clone();
        Array.Sort(ordered);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode = "upgrade-loopback",
            upgrades = count,
            medianNs = ordered[count / 2],
            p99Ns = Quantile(ns, 0.99),
            meanNs = ns.Average(),
            managedBytesPerUpgrade = (allocatedAfter - allocatedBefore) / (double)count,
            sawAccepted = saw101,
            region = "TCP connect + request write + response head read",
        }, new JsonSerializerOptions { WriteIndented = true }));
        return saw101 ? 0 : 1;
    }
}
