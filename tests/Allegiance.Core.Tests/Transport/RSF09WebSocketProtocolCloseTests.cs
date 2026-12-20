using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Allegiance.Core.Transport;
using Allegiance.Server;

namespace Allegiance.Core.Tests.Transport;

/// <summary>
/// RS-F09: a protocol violation the managed WebSocket stack rejects itself must
/// always reach the wire as its RFC 6455 1002 close frame before the stream ends.
///
/// The frame is written by <c>ManagedWebSocket.CloseWithReceiveErrorAndThrowAsync</c>
/// into Kestrel's response path, and Kestrel drops response output that has not
/// reached the socket when the request handler returns (the transport therefore
/// defers the hard teardown until the peer answers the close frame). The test
/// drives that ordering with authored frame bytes on a real loopback socket, the
/// same input the rs-ws-oracle <c>frame-violations</c> script sends, and fails if
/// any connection sees EOF without the frame.
/// </summary>
[Collection("LiveNetwork")]
public sealed class RSF09WebSocketProtocolCloseTests
{
    // GET /game with the exact oracle head (P1048 admission rules satisfied).
    private static readonly byte[] Request = Encoding.Latin1.GetBytes(
        "GET /game HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
        "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n" +
        "Origin: http://localhost\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n\r\n");

    // `09 80` + mask: a fragmented control frame. The managed stack parses it,
    // rejects it and queues close 1002 (`03ea`) before throwing.
    private static readonly byte[] Violation = Convert.FromHexString("098012345678");

    private sealed class Site : ITransportSite
    {
        internal int Joined;
        public void OnPeerJoined(ConnectionId id, string name) => Interlocked.Increment(ref Joined);
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> bytes) { }
    }

    private static WebSocketConfig Settings() => new()
    {
        Enabled = true, Port = 0, BindAddress = "127.0.0.1", Path = "/game",
        AllowedOrigins = ["http://localhost"], KnownProxies = [], AllowLoopbackDevelopment = true,
    };

    /// <summary>A complete server close frame carrying the 1002 protocol-error status.</summary>
    private static bool ProtocolErrorClose(List<byte> wire)
    {
        int at = 0;
        while (at + 2 <= wire.Count)
        {
            int length = wire[at + 1] & 0x7F, header = 2;
            if (length == 126 && at + 4 <= wire.Count) { length = (wire[at + 2] << 8) | wire[at + 3]; header = 4; }
            if (at + header + length > wire.Count) return false;
            if ((wire[at] & 0x0F) == 8 && length == 2 && wire[at + header] == 0x03 && wire[at + header + 1] == 0xEA) return true;
            at += header + length;
        }
        return false;
    }

    /// <summary>One exchange: upgrade, authored violation, then read its close frame.</summary>
    private static (bool Close, bool Eof, string Wire) Exchange(ushort port)
    {
        using var client = new TcpClient { NoDelay = true };
        client.Connect(IPAddress.Loopback, port);
        NetworkStream stream = client.GetStream();
        stream.Write(Request);
        var head = new List<byte>();
        var buffer = new byte[512];
        // The upgrade head is setup, not the measured window: allow a slow runner.
        client.ReceiveTimeout = 15000;
        while (true)
        {
            int n = stream.Read(buffer, 0, buffer.Length);
            if (n == 0) throw new InvalidOperationException("upgrade closed before the response head");
            head.AddRange(buffer.AsSpan(0, n).ToArray());
            if (Encoding.Latin1.GetString([.. head]).Contains("\r\n\r\n")) break;
        }
        Assert.Contains(" 101 ", Encoding.Latin1.GetString([.. head]));
        stream.Write(Violation);
        // The oracle's `recv` window: read the server's answer, stop at its close
        // frame (a client that waits for EOF instead would wait for the server's
        // bounded close deadline, not for a frame).
        client.ReceiveTimeout = 2000;
        var all = new List<byte>();
        bool eof = false;
        while (true)
        {
            int n;
            try { n = stream.Read(buffer, 0, buffer.Length); }
            catch (IOException) { break; }
            catch (SocketException) { break; }
            if (n == 0) { eof = true; break; }
            all.AddRange(buffer.AsSpan(0, n).ToArray());
            if (ProtocolErrorClose(all)) break;
        }
        return (ProtocolErrorClose(all), eof, Convert.ToHexString([.. all]));
    }

    [Fact]
    public async Task Every_protocol_violation_sends_the_1002_close_frame_before_eof()
    {
        const int connections = 24, parallel = 8;
        var site = new Site();
        using var host = new WebSocketServerTransport(site, Settings());
        host.Host(0, IPAddress.Loopback);
        var results = new ConcurrentBag<(int Index, bool Close, bool Eof, string Wire)>();
        int next = -1;
        // Workers block on synchronous socket reads, so they run on dedicated threads:
        // on the shared pool they starved the server's own request handling on a busy
        // CI runner and the upgrade read timed out (release run 50648978254, 2026-12-20).
        var workers = Enumerable.Range(0, parallel).Select(_ => Task.Factory.StartNew(() =>
        {
            while (true)
            {
                int index = Interlocked.Increment(ref next);
                if (index >= connections) return;
                var (close, eof, wire) = Exchange(host.BoundPort);
                results.Add((index, close, eof, wire));
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        await Task.WhenAll(workers);
        Assert.Equal(connections, results.Count);
        Assert.Equal(connections, site.Joined);
        var missing = results.Where(r => !r.Close).OrderBy(r => r.Index).ToList();
        Assert.True(missing.Count == 0,
            $"{missing.Count}/{connections} connections ended without the 1002 close frame: " +
            string.Join("; ", missing.Select(r => $"#{r.Index} eof={r.Eof} wire={r.Wire}")));
    }
}
