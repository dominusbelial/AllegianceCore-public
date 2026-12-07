using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Transport;
using Allegiance.Server;

namespace RsWsOracle;

/// <summary>
/// Independent oracle: drives the real WebSocketServerTransport (unchanged
/// production source) on loopback with raw client bytes, and dumps the observed
/// response bytes, resolved source address and admission lease counts.
/// </summary>
internal static class Program
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    internal const BindingFlags Private = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    internal static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Private)!.GetValue(target)!;
    internal static void Set(object target, string name, object value) => target.GetType().GetField(name, Private)!.SetValue(target, value);

    private static void Await(Func<bool> predicate, string what, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!predicate()) { if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException(what); Thread.Sleep(1); }
    }

    internal static bool IsClosed(TcpClient client)
    {
        try { return client.Client.Poll(0, SelectMode.SelectRead) && client.Client.Available == 0; }
        catch (SocketException) { return true; }
        catch (ObjectDisposedException) { return true; }
    }

    internal sealed record Counters(int Attempts, int Live, int Pending, int Sources);

    internal sealed class Admission
    {
        private readonly object _owner;
        internal Admission(object owner) => _owner = owner;
        internal Counters Snapshot()
        {
            lock (Get<object>(_owner, "_gate"))
                return new(Get<int>(_owner, "_attempts"), Get<int>(_owner, "_live"), Get<int>(_owner, "_pending"),
                    ((IDictionary)Get<object>(_owner, "_sources")).Count);
        }
        internal Dictionary<string, (int Live, int Attempts)> Table()
        {
            var result = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
            lock (Get<object>(_owner, "_gate"))
            {
                foreach (DictionaryEntry entry in (IDictionary)Get<object>(_owner, "_sources"))
                {
                    object source = entry.Value!;
                    result[((IPAddress)entry.Key!).ToString()] =
                        (Get<int>(source, "Live"), Get<int>(source, "Attempts"));
                }
            }
            return result;
        }
        internal static string? Charged(Dictionary<string, (int Live, int Attempts)> before, Dictionary<string, (int Live, int Attempts)> after)
        {
            string[] charged = [.. after
                .Where(p => !before.TryGetValue(p.Key, out var old) || p.Value.Attempts > old.Attempts || p.Value.Live > old.Live)
                .Select(p => p.Key).Order(StringComparer.Ordinal)];
            return charged.Length switch { 0 => null, 1 => charged[0], _ => string.Join(",", charged) };
        }
    }

    internal static (string StatusLine, string[] Headers, bool DatePresent, byte[] Body, byte[] Head) Parse(byte[] bytes)
    {
        int end = -1;
        for (int i = 0; i + 3 < bytes.Length; i++)
            if (bytes[i] == (byte)'\r' && bytes[i + 1] == (byte)'\n' && bytes[i + 2] == (byte)'\r' && bytes[i + 3] == (byte)'\n') { end = i + 4; break; }
        if (end < 0) return ("", [], false, bytes, []);
        string head = Encoding.Latin1.GetString(bytes, 0, end - 4);
        string[] lines = head.Split("\r\n");
        var headers = new List<string>();
        bool date = false;
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon < 0) { headers.Add(line); continue; }
            string name = line[..colon], value = line[(colon + 1)..].TrimStart(' ');
            if (name == "Date") { date = true; headers.Add(name + ": <date>"); }
            else headers.Add(name + ": " + value);
        }
        return (lines[0], [.. headers], date, bytes[end..], bytes[..end]);
    }

    private static (byte[] Head, byte[] Body) ReadResponse(TcpClient client, int timeoutMs)
    {
        NetworkStream stream = client.GetStream();
        var all = new List<byte>();
        var buffer = new byte[8192];
        client.ReceiveTimeout = timeoutMs;
        try
        {
            while (true)
            {
                int n = stream.Read(buffer, 0, buffer.Length);
                if (n == 0) break;
                all.AddRange(buffer[..n]);
                for (int i = 0; i + 3 < all.Count; i++)
                    if (all[i] == (byte)'\r' && all[i + 1] == (byte)'\n' && all[i + 2] == (byte)'\r' && all[i + 3] == (byte)'\n')
                    {
                        var parsed = Parse([.. all]);
                        return (parsed.Head, parsed.Body);
                    }
            }
        }
        catch (IOException) { }
        return ([.. all], []);
    }

    private sealed class Drive
    {
        internal readonly WebSocketServerTransport Host;
        internal readonly Admission Physical, Sources;
        internal readonly Site Site = new();
        private readonly Dictionary<int, TcpClient> _clients = [];
        private readonly Dictionary<int, uint> _peers = [];
        private readonly Dictionary<int, Dictionary<string, (int Live, int Attempts)>> _tables = [];

        internal Drive(WebSocketConfig config)
        {
            Host = new WebSocketServerTransport(Site, config);
            Host.Host(0, IPAddress.Loopback);
            Physical = new Admission(Get<object>(Host, "_physical"));
            Sources = new Admission(Get<object>(Host, "_sources"));
        }

        internal Row Run(JsonElement action, int step)
        {
            int connection = action.GetProperty("connection").GetInt32();
            string op = action.GetProperty("op").GetString()!;
            string outcome = "pending", statusLine = "";
            string[] headers = [];
            bool datePresent = false;
            byte[] body = [];
            string? charged = null, physicalKey = null, address = null;
            int? status = null;
            long? peerId = null;
            switch (op)
            {
                case "connect":
                {
                    Counters before = Physical.Snapshot();
                    var tableBefore = Physical.Table();
                    var client = new TcpClient { NoDelay = true } ;
                    client.Connect(IPAddress.Loopback, Host.BoundPort);
                    _clients.Add(connection, client);
                    Await(() => Physical.Snapshot().Live > before.Live || IsClosed(client), "physical admission", 4000);
                    if (Physical.Snapshot().Live > before.Live) outcome = "accepted";
                    else
                    {
                        outcome = "refused-physical";
                        Await(() => IsClosed(client), "physical refusal closure", 4000);
                    }
                    physicalKey = Admission.Charged(tableBefore, Physical.Table());
                    break;
                }
                case "send":
                {
                    byte[] data = Encoding.Latin1.GetBytes(action.GetProperty("text").GetString()!);
                    int chunk = action.TryGetProperty("chunk", out var c) ? c.GetInt32() : Math.Max(1, data.Length);
                    if (!_tables.ContainsKey(connection)) _tables[connection] = Sources.Table();
                    NetworkStream stream = _clients[connection].GetStream();
                    try
                    {
                        for (int off = 0; off < data.Length; off += chunk)
                        {
                            stream.Write(data.AsSpan(off, Math.Min(chunk, data.Length - off)));
                            if (chunk < data.Length) Thread.Sleep(1);
                        }
                        outcome = "sent";
                    }
                    catch (IOException error)
                    {
                        Console.Error.WriteLine($"send-reset step={step} connection={connection} physical={Physical.Snapshot()} source={Sources.Snapshot()} error={error.Message}");
                        outcome = "send-reset";
                    }
                    break;
                }
                case "response":
                {
                    var (head, extra) = ReadResponse(_clients[connection], 4000);
                    var parsed = Parse(head);
                    statusLine = parsed.StatusLine;
                    headers = parsed.Headers;
                    datePresent = parsed.DatePresent;
                    body = extra.Length > 0 ? extra : parsed.Body;
                    if (head.Length == 0) outcome = IsClosed(_clients[connection]) ? "closed" : "pending";
                    else
                    {
                        status = statusLine.Length >= 12 && int.TryParse(statusLine.AsSpan(9, 3), out int code) ? code : null;
                        outcome = status == 101 ? "accepted" : "refused";
                    }
                    if (_tables.Remove(connection, out var tableBefore)) charged = Admission.Charged(tableBefore, Sources.Table());
                    if (outcome == "accepted")
                    {
                        Await(() => Site.Joins.Count > 0, "join callback");
                        if (!Site.Joins.TryDequeue(out var join)) throw new InvalidDataException("missing join");
                        _peers[connection] = join.Id;
                        peerId = join.Id;
                        address = Host.PeerAddress(new ConnectionId(join.Id))?.ToString();
                    }
                    break;
                }
                case "stall":
                    Thread.Sleep(action.GetProperty("delayMs").GetInt32());
                    outcome = "stalled";
                    break;
                case "close":
                {
                    int leftBefore = Site.Left;
                    bool joined = _peers.Remove(connection);
                    _clients[connection].Close();
                    if (joined) Await(() => Site.Left > leftBefore, "peer left");
                    outcome = "closed";
                    break;
                }
                case "set_next_id":
                    Set(Host, "_nextId", action.GetProperty("value").GetInt64());
                    outcome = "set";
                    break;
                case "shutdown":
                    Host.Shutdown();
                    outcome = "shutdown";
                    break;
                default: throw new InvalidDataException("unknown op " + op);
            }
            // Lease release and callback completion are asynchronous; wait for a
            // snapshot that two consecutive reads agree on.
            Counters p = Physical.Snapshot(), s = Sources.Snapshot();
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 2000)
            {
                Thread.Sleep(20);
                Counters p2 = Physical.Snapshot(), s2 = Sources.Snapshot();
                if (p2 == p && s2 == s) break;
                p = p2;
                s = s2;
            }
            if (Environment.GetEnvironmentVariable("WSD_TRACE") == "1")
                Console.Error.WriteLine($"trace step={step} conn={connection} op={op} outcome={outcome} status={status} p={p} s={s}");
            return new Row(step, connection, op, outcome, status, statusLine, headers, datePresent,
                Convert.ToHexString(body).ToLowerInvariant(), peerId, address, charged, physicalKey, p, s);
        }

        internal void Dispose()
        {
            Host.Shutdown();
            foreach (TcpClient client in _clients.Values) client.Dispose();
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "client") return Client.Run(args);
        if (args.Length > 0 && args[0] == "bench") return Benchmark.Run(args);
        if (args.Length > 0 && args[0] == "peerbench") return PeerBenchmark.Run(args);
        // RS-H31 framing/send-queue differential and unchanged-client logon.
        if (args.Length > 0 && args[0] == "peer") return PeerOracle.Run(args);
        if (args.Length > 0 && args[0] == "logon-server") return PeerOracle.LogonServer();
        if (args.Length > 0 && args[0] == "logon-client") return PeerOracle.LogonClient(args);
        using var script = JsonDocument.Parse(File.ReadAllText(args[0]));
        JsonElement root = script.RootElement, settings = root.GetProperty("settings");
        var config = new WebSocketConfig
        {
            Enabled = true, Port = 0, BindAddress = "127.0.0.1",
            Path = settings.GetProperty("path").GetString()!,
            AllowedOrigins = [.. settings.GetProperty("allowedOrigins").EnumerateArray().Select(e => e.GetString()!)],
            KnownProxies = [.. settings.GetProperty("knownProxies").EnumerateArray().Select(e => e.GetString()!)],
            AllowLoopbackDevelopment = settings.GetProperty("allowLoopbackDevelopment").GetBoolean(),
            MaxConnections = settings.GetProperty("maxConnections").GetInt32(),
            MaxConnectionsPerIp = settings.GetProperty("maxPerIp").GetInt32(),
            MaxPendingHandshakes = settings.GetProperty("maxPending").GetInt32(),
            HandshakeAttemptsPerWindow = settings.GetProperty("attemptsPerWindow").GetInt32(),
            HandshakeAttemptsPerIpPerWindow = settings.GetProperty("attemptsPerIpPerWindow").GetInt32(),
            MaxTrackedSources = settings.GetProperty("maxTrackedSources").GetInt32(),
            HandshakeWindowSeconds = settings.GetProperty("handshakeWindowSeconds").GetDouble(),
            HandshakeTimeoutSeconds = settings.GetProperty("handshakeTimeoutSeconds").GetDouble(),
        };
        using var log = new StringWriter();
        TextWriter output = Console.Out;
        Console.SetOut(TextWriter.Synchronized(log));
        var drive = new Drive(config);
        var rows = new List<Row>();
        try
        {
            int step = 0;
            foreach (JsonElement action in root.GetProperty("actions").EnumerateArray()) rows.Add(drive.Run(action, step++));
        }
        finally
        {
            drive.Dispose();
            Console.SetOut(output);
        }
        output.WriteLine(JsonSerializer.Serialize(Canonical(JsonSerializer.SerializeToElement(rows, JsonOptions)), JsonOptions));
        return 0;
    }

    private static object? Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => new SortedDictionary<string, object?>(e.EnumerateObject().ToDictionary(p => p.Name, p => Canonical(p.Value)), StringComparer.Ordinal),
        JsonValueKind.Array => e.EnumerateArray().Select(Canonical).ToArray(),
        _ => JsonSerializer.Deserialize<object>(e.GetRawText())
    };
}

internal sealed class Site : ITransportSite
{
    public readonly ConcurrentQueue<(uint Id, string Name)> Joins = new();
    public int Left;
    public void OnPeerJoined(ConnectionId id, string name) => Joins.Enqueue((id.Value, name));
    public void OnPeerLeft(ConnectionId id) => Interlocked.Increment(ref Left);
    public void OnSessionLost() { }
    public void OnReceive(ConnectionId from, ReadOnlySpan<byte> bytes) { }
}

internal sealed record Row(int Step, int Connection, string Op, string Outcome, int? Status, string StatusLine,
    string[] Headers, bool DatePresent, string BodyHex, long? PeerId, string? PeerAddress, string? SourceKey,
    string? PhysicalKey, Program.Counters Physical, Program.Counters Source);
