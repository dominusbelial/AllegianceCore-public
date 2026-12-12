using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;

namespace RsWsOracle;

/// <summary>
/// RS-H31 differential: drives the unchanged production WebSocket listener
/// (<see cref="WebSocketServerTransport"/> + <see cref="WebSocketSendQueue"/>) on
/// loopback with authored frame bytes and dumps the same canonical rows the Rust
/// <c>net::ws_peer</c> driver produces, plus the unchanged-client logon path.
/// No C# source is modified; the existing internal test gate and queue fields are
/// observed only, as the RS-H27 oracle does.
/// </summary>
internal static class PeerOracle
{
    private const string Request =
        "GET /game HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
        "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n" +
        "Origin: http://localhost\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n\r\n";

    // ── canonical receipts shared with the Rust driver ──────────────────────
    private static string Digest(ReadOnlySpan<byte> bytes)
    {
        ulong hash = 0xcbf29ce484222325UL;
        foreach (byte b in bytes) { hash ^= b; hash *= 0x100000001b3UL; }
        return hash.ToString("x16");
    }

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    private static Dictionary<string, object?> Payload(string prefix, ReadOnlySpan<byte> bytes)
    {
        var entry = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["len"] = bytes.Length,
            [prefix + "Digest"] = Digest(bytes),
        };
        if (bytes.Length <= 64) entry[prefix + "Hex"] = Hex(bytes);
        return entry;
    }

    private sealed class PeerSite : ITransportSite
    {
        public readonly ConcurrentQueue<(uint Id, string Name)> Joins = new();
        public readonly ConcurrentQueue<byte[]> Received = new();
        public int Left;
        // Total messages delivered: the `recv` op waits for it instead of a
        // fixed window when the server's answer to a frame is "nothing".
        public int ReceivedCount;
        public void OnPeerJoined(ConnectionId id, string name) => Joins.Enqueue((id.Value, name));
        public void OnPeerLeft(ConnectionId id) => Interlocked.Increment(ref Left);
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> bytes)
        { Interlocked.Increment(ref ReceivedCount); Received.Enqueue(bytes.ToArray()); }
    }

    private static WebSocketConfig Config(JsonElement settings)
    {
        int I(string name, int fallback) => settings.TryGetProperty(name, out var v) ? v.GetInt32() : fallback;
        double D(string name, double fallback) => settings.TryGetProperty(name, out var v) ? v.GetDouble() : fallback;
        return new WebSocketConfig
        {
            Enabled = true, Port = 0, BindAddress = "127.0.0.1", Path = "/game",
            AllowedOrigins = ["http://localhost"], KnownProxies = [],
            AllowLoopbackDevelopment = true,
            MaxConnections = 4096, MaxConnectionsPerIp = 4096, MaxPendingHandshakes = 4096,
            HandshakeAttemptsPerWindow = 1_000_000, HandshakeAttemptsPerIpPerWindow = 1_000_000,
            MaxTrackedSources = 4096, HandshakeWindowSeconds = 60, HandshakeTimeoutSeconds = 10,
            AuthenticationTimeoutSeconds = D("authenticationTimeoutSeconds", 60),
            FragmentProgressTimeoutSeconds = D("fragmentProgressTimeoutSeconds", 5),
            MessageTimeoutSeconds = D("messageTimeoutSeconds", 30),
            IdleTimeoutSeconds = D("idleTimeoutSeconds", 30),
            PreLogonMaxMessageBytes = I("preLogonMaxMessageBytes", 16 * 1024),
            MaxFragments = I("maxFragments", 256),
            MaxQueuedBytes = I("maxQueuedBytes", 32 * 1024 * 1024),
            MaxQueuedEntries = I("maxQueuedEntries", 8192),
            MaxGuaranteedAgeSeconds = D("maxGuaranteedAgeSeconds", 60),
            SendTimeoutSeconds = D("sendTimeoutSeconds", 30),
        };
    }

    /// <summary>One peer's queue views through production internals.</summary>
    private sealed class Queues
    {
        private readonly object _host;
        private readonly IDictionary _peers;
        internal Queues(object host) { _host = host; _peers = Program.Get<IDictionary>(host, "_peers"); }
        internal object? Peer(uint id)
        {
            foreach (DictionaryEntry entry in _peers)
                if (entry.Key is ConnectionId key && key.Value == id) return entry.Value;
            return null;
        }
        internal static object Queue(object peer) => Program.Get<object>(peer, "Queue");
        internal static bool Closed(object peer) => Program.Get<bool>(peer, "Closed");
        internal static bool Inflight(object peer)
            => Program.Get<object?>(Queue(peer), "_inflight") is not null;
        internal static (long Bytes, int Entries) Storage(object peer)
        {
            object queue = Queue(peer);
            var storage = queue.GetType().GetProperty("Storage", Program.Private)!.GetValue(queue)!;
            return ((long, int))storage;
        }
        internal static (int Ordered, int Stream, long Bytes, long Age) Sample(object peer)
        {
            object queue = Queue(peer);
            var sample = queue.GetType().GetMethod("Sample", Program.Private)!.Invoke(queue, [Environment.TickCount64])!;
            return ((int, int, long, long))sample;
        }
        internal bool Any() => _peers.Count > 0;
    }

    private sealed class Drive
    {
        private readonly WebSocketServerTransport _host;
        private readonly PeerSite _site = new();
        private readonly EgressAccounting _egress;
        private readonly ReliableTelemetry _reliable = new();
        private readonly Queues _queues;
        private readonly Dictionary<int, TcpClient> _clients = [];
        private readonly Dictionary<int, uint> _ids = [];
        // Site deliveries seen before the current frame was written: the `recv`
        // barrier uses it to tell "processed, no answer" from "not processed".
        private readonly Dictionary<int, long> _frameBaseline = [];
        private readonly SemaphoreSlim _wait = new(0, 1);
        private readonly SemaphoreSlim _blocked = new(0, 1);
        private volatile bool _gate;
        private int _expectedLefts;
        private readonly List<Row> _rows = [];

        internal Drive(JsonElement settings)
        {
            // Transport metrics are opt-in at construction (`EgressAccounting`).
            Environment.SetEnvironmentVariable("ALLEGIANCE_BENCHMARK_METRICS", "1");
            _egress = new EgressAccounting();
            var config = Config(settings);
            _host = new WebSocketServerTransport(_site, config) { Egress = _egress, Reliable = _reliable };
            _host.Host(0, IPAddress.Loopback);
            _queues = new Queues(_host);
            var property = typeof(WebSocketServerTransport).GetProperty("BeforeWriteForTesting", Program.Private)!;
            property.SetValue(_host, (Func<CancellationToken, Task>)Gate);
        }

        private async Task Gate(CancellationToken token)
        {
            if (!_gate) return;
            _blocked.Release();
            await _wait.WaitAsync(token).ConfigureAwait(false);
        }

        private void Await(Func<bool> predicate, string what, int timeoutMs = 2500)
        {
            var sw = Stopwatch.StartNew();
            while (!predicate())
            {
                if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException(what);
                Thread.Sleep(1);
            }
        }

        /// <summary>Wait for an observable server-side event; fail loudly on timeout.</summary>
        private void Observe(Func<bool> observed, string what, int step, string op, int timeoutMs = 12000)
        {
            var sw = Stopwatch.StartNew();
            while (!observed())
            {
                if (sw.ElapsedMilliseconds > timeoutMs)
                    throw new TimeoutException($"step {step} op {op}: server-side event '{what}' not observed within {timeoutMs} ms");
                Thread.Sleep(1);
            }
        }

        /// <summary>A complete server close frame is already in the received bytes.</summary>
        private static bool HasCloseFrame(List<byte> bytes)
        {
            int at = 0;
            while (at + 2 <= bytes.Count)
            {
                int first = bytes[at], length = bytes[at + 1] & 0x7F, header = 2;
                if (length == 126 && at + 4 <= bytes.Count) { length = (bytes[at + 2] << 8) | bytes[at + 3]; header = 4; }
                else if (length == 127 && at + 10 <= bytes.Count) { length = (int)BitConverter.ToUInt64([.. bytes.Skip(at + 2).Take(8)]); header = 10; }
                if (at + header + length > bytes.Count) return false;
                if ((first & 0x0F) == 8) return true;
                at += header + length;
            }
            return false;
        }

        private Row Run(JsonElement action, int step)
        {
            int connection = action.GetProperty("connection").GetInt32();
            string op = action.GetProperty("op").GetString()!;
            byte[] body = action.TryGetProperty("hex", out var hexValue)
                ? Convert.FromHexString(hexValue.GetString()!) : Encoding.Latin1.GetBytes(action.TryGetProperty("text", out var text) ? text.GetString()! : "");
            var frames = new List<Dictionary<string, object?>>();
            bool closed = false;
            string outcome = "";
            switch (op)
            {
                case "upgrade":
                {
                    var client = new TcpClient { NoDelay = true };
                    client.Connect(IPAddress.Loopback, _host.BoundPort);
                    var stream = client.GetStream();
                    stream.Write(Encoding.Latin1.GetBytes(Request));
                    var head = new List<byte>();
                    var buffer = new byte[512];
                    client.ReceiveTimeout = 4000;
                    while (true)
                    {
                        int n = stream.Read(buffer, 0, buffer.Length);
                        if (n == 0) break;
                        head.AddRange(buffer.AsSpan(0, n).ToArray());
                        if (head.Count >= 4 && Encoding.Latin1.GetString([.. head]).Contains("\r\n\r\n")) break;
                    }
                    string status = Encoding.Latin1.GetString([.. head]).Split("\r\n")[0];
                    outcome = status.Contains(" 101 ") ? "accepted" : "refused";
                    Await(() => _site.Joins.Count > 0, "join");
                    if (_site.Joins.TryDequeue(out var join)) _ids[connection] = join.Id;
                    _expectedLefts++;
                    _clients[connection] = client;
                    client.ReceiveTimeout = 200;
                    break;
                }
                case "authenticate":
                    _host.MarkPeerAuthenticated(new ConnectionId(_ids[connection]));
                    outcome = "authenticated";
                    break;
                case "frame":
                {
                    int chunk = action.TryGetProperty("chunk", out var c) ? c.GetInt32() : 0;
                    try
                    {
                        _frameBaseline[connection] = _site.ReceivedCount;
                        NetworkStream stream = _clients[connection].GetStream();
                        if (chunk <= 0 || chunk >= body.Length) stream.Write(body);
                        else
                            for (int offset = 0; offset < body.Length; offset += chunk)
                            {
                                stream.Write(body.AsSpan(offset, Math.Min(chunk, body.Length - offset)));
                                Thread.Sleep(1);
                            }
                        outcome = "sent";
                    }
                    catch (IOException) { outcome = "send-reset"; }
                    catch (InvalidOperationException) { outcome = "send-reset"; }
                    break;
                }
                case "recv":
                {
                    int timeout = action.TryGetProperty("timeoutMs", out var t) ? t.GetInt32() : 150;
                    var client = _clients[connection];
                    client.ReceiveTimeout = timeout;
                    uint id = _ids[connection];
                    long baseline = _frameBaseline.TryGetValue(connection, out long sent) ? sent : 0;
                    object? peer = _queues.Peer(id);
                    // A gated writer (BeforeWriteForTesting) cannot write during
                    // this step, so "no answer" is already determined.
                    bool gated = _gate;
                    // The step's server side is done once the socket carries its
                    // answer, a message reached the site (the answer is
                    // "nothing"), or the peer retired/closed (nothing more can
                    // come). The delivery baseline is the frame this step sent,
                    // not the recv itself: a message may arrive during `frame`.
                    Observe(() => gated || client.Client.Available > 0 || Program.IsClosed(client)
                        || peer is null || Queues.Closed(peer) || _site.ReceivedCount > baseline,
                        "server answer or frame processing", step, op);
                    var all = new List<byte>();
                    var buffer = new byte[4096];
                    try
                    {
                        NetworkStream stream = client.GetStream();
                        while (true)
                        {
                            int n = stream.Read(buffer, 0, buffer.Length);
                            if (n == 0) { closed = true; break; }
                            all.AddRange(buffer.AsSpan(0, n).ToArray());
                            // A server close frame ends the step: the transport's
                            // later FIN is not step output, so do not wait for it.
                            if (HasCloseFrame(all)) break;
                        }
                    }
                    catch (IOException) { }
                    catch (SocketException) { closed = true; }
                    catch (InvalidOperationException) { closed = true; }
                    if (all.Count == 0 && Program.IsClosed(client)) closed = true;
                    int at = 0;
                    while (at + 2 <= all.Count)
                    {
                        byte first = all[at];
                        int length = all[at + 1] & 0x7F, header = 2;
                        if (length == 126 && at + 4 <= all.Count)
                        { length = (all[at + 2] << 8) | all[at + 3]; header = 4; }
                        else if (length == 127 && at + 10 <= all.Count)
                        { length = (int)BitConverter.ToUInt64([.. all.Skip(at + 2).Take(8)]); header = 10; }
                        if (at + header + length > all.Count) break;
                        var frame = new Dictionary<string, object?>(StringComparer.Ordinal)
                        {
                            ["opcode"] = first & 0x0F,
                            ["fin"] = (first & 0x80) != 0,
                        };
                        foreach (var pair in Payload("payload", all.GetRange(at + header, length).ToArray()))
                            frame[pair.Key] = pair.Value;
                        frames.Add(frame);
                        at += header + length;
                    }
                    outcome = frames.Count > 0 ? "read" : closed ? "closed" : "empty";
                    break;
                }
                case "queue":
                {
                    string kind = action.TryGetProperty("kind", out var k) ? k.GetString()! : "send";
                    int key = action.TryGetProperty("key", out var keyValue) ? keyValue.GetInt32() : 0;
                    var id = new ConnectionId(_ids[connection]);
                    switch (kind)
                    {
                        case "coalesce": _host.SendCoalescing(id, body, key); break;
                        case "guaranteed": _host.SendGuaranteedCoalescing(id, body, key); break;
                        default: _host.Send(id, body, true); break;
                    }
                    outcome = "queued:None";
                    break;
                }
                case "gate":
                    _gate = true;
                    outcome = "gated";
                    break;
                case "hold":
                    if (_blocked.Wait(2500)) outcome = "held"; else throw new TimeoutException("hold");
                    break;
                case "release":
                {
                    _gate = false;
                    if (_wait.CurrentCount == 0) _wait.Release();
                    Thread.Sleep(2);
                    object? peer = _queues.Peer(_ids[connection]);
                    if (peer is not null)
                        Await(() =>
                        {
                            if (Queues.Closed(peer)) return true;
                            var storage = Queues.Storage(peer);
                            return storage.Bytes == 0 && !Queues.Inflight(peer);
                        }, "writer drain");
                    outcome = "released";
                    break;
                }
                case "flush":
                {
                    _host.ClosePeerAfterFlush(new ConnectionId(_ids[connection]));
                    Thread.Sleep(30);
                    outcome = "flushed";
                    break;
                }
                case "cancel":
                    _host.ClosePeer(new ConnectionId(_ids[connection]), DisconnectReason.ReadErrorOrEof);
                    Thread.Sleep(20);
                    outcome = "cancelled";
                    break;
                case "stall":
                    Thread.Sleep(action.GetProperty("delayMs").GetInt32());
                    outcome = "stalled";
                    break;
                case "close":
                {
                    bool joined = _ids.Remove(connection, out uint id);
                    _clients[connection].Close();
                    // A peer retired earlier by the transport still counts as left.
                    if (joined) Await(() => _site.Left >= _expectedLefts, "peer left");
                    outcome = "closed";
                    break;
                }
                default: throw new InvalidDataException("unknown op " + op);
            }
            Thread.Sleep(25);
            var delivered = new List<Dictionary<string, object?>>();
            while (_site.Received.TryDequeue(out byte[]? message)) delivered.Add(Payload("message", message));
            var row = new Row(step, connection, op, outcome, closed, frames, delivered, Receipts());
            _rows.Add(row);
            return row;
        }

        private Dictionary<string, object?> Receipts()
        {
            var window = _egress.DrainTransportWindows().First(w => w.Protocol == "ws");
            var reliable = _reliable.DrainWindow();
            int peers = 0, ordered = 0, stream = 0, entries = 0;
            long bytes = 0;
            foreach (DictionaryEntry entry in Program.Get<IDictionary>(_host, "_peers"))
            {
                object peer = entry.Value!;
                if (Queues.Closed(peer)) continue;
                var sample = Queues.Sample(peer);
                ordered = Math.Max(ordered, sample.Ordered);
                stream = Math.Max(stream, sample.Stream);
                var storage = Queues.Storage(peer);
                bytes += storage.Bytes;
                entries = Math.Max(entries, storage.Entries);
                peers++;
            }
            var disconnects = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (var pair in window.Disconnects.OrderBy(p => p.Key, StringComparer.Ordinal))
                disconnects[pair.Key] = pair.Value;
            return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["sends"] = window.Sends,
                ["sentBytes"] = window.Bytes,
                ["drops"] = window.Drops,
                ["droppedBytes"] = window.DroppedBytes,
                ["queueBytesHighWater"] = window.QueueBytesHighWater,
                ["queueEntriesHighWater"] = window.QueueEntriesHighWater,
                ["ordered"] = ordered,
                ["stream"] = stream,
                ["queuedBytes"] = bytes,
                ["queuedEntries"] = entries,
                ["peers"] = peers,
                ["enqueued"] = _host.TotalEnqueuedBytes,
                ["written"] = _host.TotalWrittenBytes,
                ["coalesced"] = reliable.Coalesced,
                ["shed"] = reliable.Shed,
                ["disconnects"] = disconnects,
            };
        }

        internal void Run(JsonElement script)
        {
            int step = 0;
            foreach (JsonElement action in script.GetProperty("actions").EnumerateArray()) Run(action, step++);
            Console.WriteLine(JsonSerializer.Serialize(Canonical(JsonSerializer.SerializeToElement(_rows, Program.JsonOptions)), Program.JsonOptions));
            Console.Out.Flush();
        }
    }

    private static object? Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => new SortedDictionary<string, object?>(e.EnumerateObject().ToDictionary(p => p.Name, p => Canonical(p.Value)), StringComparer.Ordinal),
        JsonValueKind.Array => e.EnumerateArray().Select(Canonical).ToArray(),
        _ => JsonSerializer.Deserialize<object>(e.GetRawText())
    };

    internal static int Run(string[] args)
    {
        using var script = JsonDocument.Parse(File.ReadAllText(args[1]));
        var drive = new Drive(script.RootElement.GetProperty("settings"));
        drive.Run(script.RootElement);
        return 0;
    }

    // ── unchanged client logon (item 4) ─────────────────────────────────────
    private sealed class ClientSite : ITransportSite
    {
        public readonly TaskCompletionSource<byte[]> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnPeerJoined(ConnectionId id, string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> bytes) => Reply.TrySetResult(bytes.ToArray());
    }

    internal static LogonRequest Fixture()
        => new()
        {
            CharacterName = "rs-h31-pilot",
            CDKey = "RSH31-CDKEY-0000",
            MissionPassword = "fixture",
            FedsrvVer = LogonRequest.MsgVer,
            Time = 12_345_678,
            DwCookie = uint.MaxValue,
            CrcFileList = 7,
        };

    internal static LogonAck FixtureReply()
        => new()
        {
            CharNameOrFailureReason = "rs-h31-pilot",
            TimeServer = 12_345_678,
            ShipID = 42,
            FValidated = true,
            FRetry = false,
            Cookie = 7,
        };

    private static Dictionary<string, object?> Decode(LogonRequest request) => new(StringComparer.Ordinal)
    {
        ["fmid"] = LogonRequest.Fmid,
        ["characterName"] = request.CharacterName ?? "",
        ["fedsrvVer"] = request.FedsrvVer,
        ["versionMatches"] = request.VersionMatches,
        ["crcFileList"] = request.CrcFileList,
    };

    internal static int LogonServer()
    {
        var site = new PeerSite();
        var config = new WebSocketConfig
        {
            Enabled = true, Port = 0, BindAddress = "127.0.0.1", Path = "/game",
            AllowedOrigins = ["http://localhost"], KnownProxies = [],
            AllowLoopbackDevelopment = true, MaxConnections = 64, MaxConnectionsPerIp = 64,
            MaxPendingHandshakes = 64, HandshakeAttemptsPerWindow = 1024,
            HandshakeAttemptsPerIpPerWindow = 1024,
        };
        using var host = new WebSocketServerTransport(site, config);
        host.Host(0, IPAddress.Loopback);
        Console.WriteLine(host.BoundPort);
        Console.Out.Flush();
        var deadline = Stopwatch.StartNew();
        byte[]? received = null;
        var receipt = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        while (deadline.ElapsedMilliseconds < 10_000 && received is null)
        {
            if (site.Received.TryDequeue(out byte[]? bytes))
            {
                received = bytes;
                var request = LogonRequest.Decode(bytes);
                var detail = new SortedDictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["request"] = Payload("request", bytes),
                    ["decoded"] = Decode(request),
                };
                byte[] reply = FixtureReply().Encode();
                var ids = Program.Get<IDictionary>(host, "_peers");
                foreach (DictionaryEntry entry in ids)
                    host.Send((ConnectionId)entry.Key!, reply, true);
                receipt["receipt"] = detail;
                receipt["reply"] = Payload("reply", reply);
                receipt["replyHex"] = Hex(reply);
                break;
            }
            Thread.Sleep(1);
        }
        Console.WriteLine(JsonSerializer.Serialize(Canonical(JsonSerializer.SerializeToElement(receipt, Program.JsonOptions)), Program.JsonOptions));
        Console.Out.Flush();
        Thread.Sleep(200);
        host.Shutdown();
        return received is null ? 1 : 0;
    }

    internal static int LogonClient(string[] args)
    {
        ushort port = ushort.Parse(args[1]);
        var site = new ClientSite();
        using var client = new WebSocketTransport(site,
            WebSocketEndpoint.FromConfiguration($"ws://127.0.0.1:{port}/game"), "http://localhost");
        byte[] request = Fixture().Encode();
        client.Join("127.0.0.1", port, "rs-h31-pilot");
        client.Send(ConnectionId.Me, request, true);
        if (!site.Reply.Task.Wait(TimeSpan.FromSeconds(10)))
        {
            Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object?> { ["connected"] = true, ["reply"] = null }, Program.JsonOptions));
            client.Shutdown();
            return 1;
        }
        byte[] reply = site.Reply.Task.Result;
        LogonAck ack = LogonAck.Decode(reply);
        var decoded = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["fmid"] = LogonAck.Fmid,
            ["timeServer"] = ack.TimeServer,
            ["shipId"] = ack.ShipID,
            ["fValidated"] = ack.FValidated,
            ["fRetry"] = ack.FRetry,
            ["cookie"] = ack.Cookie,
            ["characterName"] = ack.CharNameOrFailureReason ?? "",
        };
        var receipt = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["connected"] = client.IsConnected,
            ["protocol"] = client.ProtocolName,
            ["request"] = Payload("request", request),
            ["reply"] = Payload("reply", reply),
            ["replyHex"] = Hex(reply),
            ["decoded"] = decoded,
        };
        Console.WriteLine(JsonSerializer.Serialize(receipt, Program.JsonOptions));
        client.Shutdown();
        return 0;
    }

    internal sealed record Row(int Step, int Connection, string Op, string Outcome, bool Closed,
        List<Dictionary<string, object?>> Frames, List<Dictionary<string, object?>> Delivered,
        Dictionary<string, object?> Receipts);
}
