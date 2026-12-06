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

namespace RsTcpOracle;

internal static class Program
{
    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    internal static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    internal static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Private)!.GetValue(target)!;
    internal static void Static(string name, object value) => typeof(TcpTransport).GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, value);
    internal static void Await(Func<bool> predicate, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!predicate()) { if (sw.ElapsedMilliseconds > 10000) throw new TimeoutException(what); Thread.Sleep(1); }
    }
    internal static LogonRequest Request() => new()
    {
        CharacterName = "rs-h25-pilot", ZoneTicket = [1,2,3,4], CDKey = "SYNTHETIC", MissionPassword = "",
        FedsrvVer = LogonRequest.MsgVer, Time = 707, DwCookie = uint.MaxValue, CrcFileList = -1,
        SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0, SteamID = 0, DrmHash = "public-proof"
    };
    public static int Main(string[] args)
    {
        if (args[0] == "peer")
        {
            using var bot = new Allegiance.Bot.Bot { TransportProtocol = "tcp" };
            bot.Connect(ushort.Parse(args[1]), "rs-h25-pilot");
            bot.SendLogonRequest(Request());
            // Bot's unmodified writer is asynchronous. Keep it alive until the
            // orchestrator has observed the packet; no reply/handler is required.
            Console.WriteLine("sent"); Console.Out.Flush(); Console.ReadLine();
            return 0;
        }
        if (args[0] == "packet")
        {
            Console.WriteLine(Convert.ToHexString(FedPacket.Pack(Request().Encode())).ToLowerInvariant());
            return 0;
        }
        if (args[0] == "bench") return Benchmark.Run(args);
        using var script = JsonDocument.Parse(File.ReadAllText(args[0]));
        var root = script.RootElement;
        var settings = root.GetProperty("settings");
        TcpTransport.MaxConnections = settings.GetProperty("maxConnections").GetInt32();
        TcpTransport.MaxConnectionsPerIp = settings.GetProperty("maxPerIp").GetInt32();
        TcpTransport.MaxPendingHandshake = settings.GetProperty("maxPending").GetInt32();
        TcpTransport.ServerInboundMaxFrame = settings.GetProperty("maxFrame").GetUInt32();
        Static("GreetTimeout", TimeSpan.FromMilliseconds(settings.GetProperty("greetMs").GetInt64()));
        TcpTransport.DataFrameReadTimeout = TimeSpan.FromMilliseconds(settings.GetProperty("frameMs").GetInt64());
        TcpTransport.DataLinkIdleTimeout = TimeSpan.FromMilliseconds(settings.GetProperty("idleMs").GetInt64());
        var output = Console.Out;
        using var log = new StringWriter();
        Console.SetOut(TextWriter.Synchronized(log));
        var site = new Site();
        var host = new TcpTransport(site, TransportMode.Pool, 1);
        host.Host(0, IPAddress.Loopback);
        var clients = new Dictionary<int, TcpClient>();
        var ids = new Dictionary<int, uint>();
        var closed = new HashSet<int>();
        var rows = new List<Row>();
        int step = 0;
        try
        {
            foreach (var action in root.GetProperty("actions").EnumerateArray())
            {
                int connection = action.GetProperty("connection").GetInt32();
                string op = action.GetProperty("op").GetString()!;
                string bytes = action.TryGetProperty("hex", out var h) ? h.GetString()! : "";
                string outcome = "pending", reason = "", name = "";
                switch (op)
                {
                    case "connect":
                        int oldPending = Snapshot(host).Pending;
                        int logStart = log.GetStringBuilder().Length;
                        var client = new TcpClient { NoDelay = true };
                        client.Connect(IPAddress.Loopback, host.BoundPort);
                        clients.Add(connection, client);
                        Await(() => Snapshot(host).Pending > oldPending || log.ToString()[logStart..].Contains("refused connection"), "accept/refusal");
                        string text = log.ToString()[logStart..];
                        if (text.Contains("refused connection"))
                        {
                            outcome = text.Contains("total connection cap") ? "refused-total" : text.Contains("per-IP cap") ? "refused-per-ip" : "refused-pending";
                            closed.Add(connection);
                            Await(() => IsClosed(client), "refusal socket closure");
                        }
                        else outcome = "accepted";
                        break;
                    case "send":
                        byte[] data = Convert.FromHexString(bytes);
                        int chunk = action.TryGetProperty("chunk", out var c) ? c.GetInt32() : Math.Max(1,data.Length);
                        for (int off = 0; off < data.Length; off += chunk)
                        {
                            clients[connection].GetStream().Write(data.AsSpan(off, Math.Min(chunk,data.Length-off)));
                            if (chunk == 1) Thread.Sleep(1);
                        }
                        string until = action.GetProperty("until").GetString()!;
                        if (until == "joined")
                        {
                            Await(() => site.Joins.Count > 0, "join");
                            if (!site.Joins.TryDequeue(out var join)) throw new Exception("missing join");
                            ids.Add(connection,join.Id); name = Convert.ToHexString(Encoding.UTF8.GetBytes(join.Name)).ToLowerInvariant();
                            Await(() => Snapshot(host).Pending == 0 || Snapshot(host).Pending == action.GetProperty("pending").GetInt32(), "greet release");
                            outcome = "joined";
                        }
                        else if (until == "packet")
                        {
                            int count = action.TryGetProperty("packets",out var pc) ? pc.GetInt32() : 1;
                            Await(() => site.Packets.Count >= count, "packet");
                            var packets = new List<string>();
                            for (int i=0;i<count;i++) { if (!site.Packets.TryDequeue(out var packet)) throw new Exception("missing packet"); packets.Add(Convert.ToHexString(packet).ToLowerInvariant()); }
                            bytes = string.Join("/",packets);
                            outcome = "packet";
                        }
                        else if (until == "closed") goto case "expire";
                        else Thread.Sleep(25); // partial read barrier, never serialized as time
                        break;
                    case "eof":
                        clients[connection].Client.Shutdown(SocketShutdown.Send);
                        goto case "expire";
                    case "observe":
                        Thread.Sleep(action.GetProperty("delayMs").GetInt32());
                        if (!IsClosed(clients[connection])) break;
                        goto case "expire";
                    case "expire":
                        Await(() => IsClosed(clients[connection]), "socket closure");
                        // Observe non-destructively first. Repeated Drain calls
                        // can lose a concurrent Add between enumeration and Clear.
                        var counts = Get<ConcurrentDictionary<DisconnectReason,int>>(host,"_disconnectCounts");
                        Await(() => !counts.IsEmpty, "disconnect reason recorded");
                        var disconnects = host.DrainDisconnectCounts();
                        if (disconnects.Sum(kv => kv.Value) != 1) throw new Exception("ambiguous close");
                        reason = disconnects.Single().Key.ToString(); outcome = "closed";
                        closed.Add(connection);
                        Await(() => Snapshot(host).Pending + Snapshot(host).Established == clients.Count - closed.Count, "slot release");
                        break;
                    case "shutdown":
                        host.Shutdown(); closed.UnionWith(clients.Keys); outcome = "shutdown"; reason = "Shutdown";
                        break;
                }
                var snap = Snapshot(host);
                rows.Add(new Row(step++,connection,ids.GetValueOrDefault(connection),
                    closed.Contains(connection) ? "closed" : ids.ContainsKey(connection) ? "data" : "greeting",bytes,name,outcome,reason,snap.Pending,snap.Established,snap.Source));
            }
        }
        finally { host.Shutdown(); foreach (var c in clients.Values) c.Dispose(); Console.SetOut(output); }
        output.WriteLine(JsonSerializer.Serialize(Canonical(JsonSerializer.SerializeToElement(rows,JsonOptions)),JsonOptions));
        return 0;
    }
    private static object? Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => new SortedDictionary<string,object?>(e.EnumerateObject().ToDictionary(p=>p.Name,p=>Canonical(p.Value)),StringComparer.Ordinal),
        JsonValueKind.Array => e.EnumerateArray().Select(Canonical).ToArray(),
        _ => JsonSerializer.Deserialize<object>(e.GetRawText())
    };
    internal static bool IsClosed(TcpClient c)
    {
        try { return c.Client.Poll(0,SelectMode.SelectRead) && c.Client.Available == 0; }
        catch (SocketException) { return true; }
    }
    internal static (int Pending,int Established,int Source) Snapshot(TcpTransport host)
    {
        lock (Get<object>(host,"_gate"))
        {
            var sources = Get<IDictionary>(host,"_activeByIp");
            return (Get<int>(host,"_pendingGreets"),Get<IDictionary>(host,"_peers").Count,
                sources.Contains(IPAddress.Loopback) ? (int)sources[IPAddress.Loopback]! : 0);
        }
    }
}
internal sealed class Site : ITransportSite
{
    public readonly ConcurrentQueue<(uint Id,string Name)> Joins = new();
    public readonly ConcurrentQueue<byte[]> Packets = new();
    public void OnPeerJoined(ConnectionId id,string name) => Joins.Enqueue((id.Value,name));
    public void OnPeerLeft(ConnectionId id) { }
    public void OnSessionLost() { }
    public void OnReceive(ConnectionId from,ReadOnlySpan<byte> bytes) => Packets.Enqueue(bytes.ToArray());
}
internal sealed record Row(int Step,int Connection,uint Id,string Phase,string Bytes,string NameUtf8,string Outcome,string Reason,int Pending,int Established,int Source);
