using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Transport;
using Allegiance.Server;

namespace RsWsOracle;

/// <summary>Report-only per-message round trip at N peers through the unchanged
/// production listener and send queue: one masked 512-byte frame in, one
/// 512-byte reply out. No threshold; the Rust side measures the same region.</summary>
internal static class PeerBenchmark
{
    private sealed class Site : ITransportSite
    {
        public WebSocketServerTransport? Host;
        public readonly List<ConnectionId> Joined = [];
        public int Received;
        public bool Reply = true;
        private static readonly byte[] Body = [.. Enumerable.Repeat((byte)0x5A, 512)];

        public void OnPeerJoined(ConnectionId id, string name)
        {
            lock (Joined) Joined.Add(id);
        }

        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }

        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data)
        {
            if (Reply) Host?.Send(from, Body, guaranteed: true);
            Interlocked.Increment(ref Received);
        }
    }

    private static bool Upgrade(TcpClient client, ushort port)
    {
        client.NoDelay = true;
        client.Connect(IPAddress.Loopback, port);
        NetworkStream stream = client.GetStream();
        stream.Write(Encoding.Latin1.GetBytes(Benchmark.RequestText));
        var head = new List<byte>(256);
        Span<byte> one = stackalloc byte[256];
        while (true)
        {
            int n = stream.Read(one);
            if (n == 0) return false;
            head.AddRange(one[..n].ToArray());
            for (int i = 0; i + 3 < head.Count; i++)
                if (head[i] == (byte)'\r' && head[i + 1] == (byte)'\n' &&
                    head[i + 2] == (byte)'\r' && head[i + 3] == (byte)'\n')
                    return Encoding.Latin1.GetString([.. head]).Contains(" 101 ");
        }
    }

    private static byte[] MaskedFrame()
    {
        byte[] mask = [0x12, 0x34, 0x56, 0x78];
        var frame = new byte[8 + 512];
        frame[0] = 0x82;
        frame[1] = 0x80 | 126;
        frame[2] = 0x02;
        frame[3] = 0x00;
        mask.CopyTo(frame, 4);
        for (int i = 0; i < 512; i++) frame[8 + i] = (byte)(0x5A ^ mask[i & 3]);
        return frame;
    }

    public static int Run(string[] args)
    {
        int messages = args.Length > 1 ? int.Parse(args[1]) : 1000;
        int peers = args.Length > 2 ? int.Parse(args[2]) : 1;
        var config = new WebSocketConfig
        {
            Enabled = true, Port = 0, BindAddress = "127.0.0.1", Path = "/game",
            AllowedOrigins = ["http://localhost"], AllowLoopbackDevelopment = true,
            MaxConnections = 200000, MaxConnectionsPerIp = 200000, MaxPendingHandshakes = 8192,
            HandshakeAttemptsPerWindow = 100000000, HandshakeAttemptsPerIpPerWindow = 100000000,
        };
        var site = new Site();
        using var host = new WebSocketServerTransport(site, config);
        host.Host(0, IPAddress.Loopback);
        site.Host = host;
        var clients = new List<TcpClient>(peers);
        for (int i = 0; i < peers; i++)
        {
            var client = new TcpClient { ReceiveTimeout = 10000 };
            if (!Upgrade(client, host.BoundPort))
            {
                Console.Error.WriteLine($"peer {i}: upgrade refused");
                client.Dispose();
                return 1;
            }
            clients.Add(client);
        }
        ConnectionId[] ids = [];
        var joinWatch = Stopwatch.StartNew();
        while (joinWatch.ElapsedMilliseconds < 10000)
        {
            lock (site.Joined) ids = [.. site.Joined];
            if (ids.Length == peers) break;
            Thread.Sleep(1);
        }
        if (ids.Length != peers)
        {
            Console.Error.WriteLine($"joined {ids.Length} of {peers} peers");
            return 1;
        }

        byte[] frame = MaskedFrame();
        byte[] reply = new byte[516];
        var streams = clients.Select(c => c.GetStream()).ToArray();

        // Warmup: one peer, a short burst, so the pools and the threads are hot.
        int warm = Math.Min(256, messages);
        for (int i = 0; i < warm; i++)
        {
            streams[0].Write(frame);
            WaitFor(site, i + 1, $"warmup {i}");
            ReadExactly(streams[0], reply);
        }
        Volatile.Write(ref site.Received, 0);
        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var samples = new double[messages];
        for (int i = 0; i < messages; i++)
        {
            int slot = i % peers;
            long start = Stopwatch.GetTimestamp();
            streams[slot].Write(frame);
            WaitFor(site, i + 1, $"message {i}");
            ReadExactly(streams[slot], reply);
            samples[i] = (Stopwatch.GetTimestamp() - start) * 1_000_000_000.0 / Stopwatch.Frequency;
        }
        long allocatedAfter = GC.GetTotalAllocatedBytes(precise: true);
        var ordered = (double[])samples.Clone();
        Array.Sort(ordered);
        for (int i = 0; i < peers; i++) clients[i].Dispose();
        host.Shutdown();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode = "ws-peer-peers",
            peers,
            messagesPerPeer = messages / peers,
            messages,
            medianNs = ordered[messages / 2],
            p99Ns = Benchmark.Quantile(samples, 0.99),
            meanNs = samples.Average(),
            managedBytesPerMessage = (allocatedAfter - allocatedBefore) / (double)messages,
            sawReplies = reply[0] == 0x82 && reply[1] == 0x7E && reply[4] == 0x5A,
            region = "one 512-byte masked frame in (parse/assemble/deliver) + one 512-byte reply out (queue/write) over loopback, round robin",
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static void WaitFor(Site site, int expected, string what)
    {
        var watch = Stopwatch.StartNew();
        while (Volatile.Read(ref site.Received) < expected)
        {
            if (watch.ElapsedMilliseconds > 20000) throw new TimeoutException(what);
            Thread.SpinWait(64);
        }
    }

    private static void ReadExactly(NetworkStream stream, byte[] buffer)
    {
        int filled = 0;
        while (filled < buffer.Length)
        {
            int n = stream.Read(buffer, filled, buffer.Length - filled);
            if (n == 0) throw new IOException("peer closed while reading a reply");
            filled += n;
        }
    }
}
