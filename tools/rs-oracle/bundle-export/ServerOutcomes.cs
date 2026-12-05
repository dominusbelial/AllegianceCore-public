using System.Collections;
using System.Net;
using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;

namespace RsOracle.Bundles;

// Offline calls to the existing dispatcher/test seams. No listener, auth keys,
// runtime files, host tasks or production behavior changes are involved.
public static class ServerOutcomes
{
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    public static void Export(StaticCore core, MissionMap map)
    {
        var outcomes = new List<object>();
        byte[] unknown = FedPacket.Pack(new byte[] { 4, 0, 255, 255 });
        byte[] ping = FedPacket.Pack(new Ping { TimeClient = 123 }.Encode());
        var malformed = new List<(string Name, byte[] Packet)> { ("unknown-id", unknown), ("unknown-id-flood", unknown) };
        foreach (bool seated in new[] { false, true })
        foreach (var (name, packet) in malformed)
        {
            var server = new Srv(); var transport = new OfflineTransport();
            var hostType = typeof(Srv).Assembly.GetType("Allegiance.Server.ServerHost", true)!;
            var host = Activator.CreateInstance(hostType)!;
            hostType.GetProperty("Transport")!.SetValue(host, transport);
            void Set(string field, object value) => typeof(Srv).GetField(field, Instance)!.SetValue(server, value);
            Set("_host", host); Set("_config", new ServerConfig()); Set("_simNow", 1d);
            var peer = new ConnectionId(7);
            if (seated)
            {
                var ship = new Ship(7, core.HullTypes.Values.Single(), Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 0 };
                var sector = new Sector(map.Clusters.Single());
                typeof(Srv).GetMethod("TestSeedPeers", Instance)!.Invoke(server, [new List<(ConnectionId, Ship, Sector)> { (peer, ship, sector) }]);
            }
            // Pin only diagnostic clocks/windows via existing in-memory fields,
            // keeping flood receipts reproducible under a stalled CI scheduler.
            object limiter = typeof(Srv).GetField("_unsupportedLog", Instance)!.GetValue(server)!;
            limiter.GetType().GetProperty("WindowMs")!.SetValue(limiter, long.MaxValue);
            var trapField = typeof(Srv).GetField("_trapHackLimiter", Instance)!;
            trapField.SetValue(server, Activator.CreateInstance(trapField.FieldType, [8, 1000L, (Func<long>)(() => 1000L)])!);
            var process = typeof(Srv).GetMethod("TestProcessDatagram", Instance)!;
            using var log = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
            var previous = Console.Out;
            int count = name.EndsWith("flood", StringComparison.Ordinal) ? 106 : 1;
            try
            {
                Console.SetOut(log);
                for (int i = 0; i < count; i++) process.Invoke(server, [peer, packet]);
                process.Invoke(server, [peer, ping]);
            }
            finally { Console.SetOut(previous); }
            var peers = (IDictionary)typeof(Srv).GetField("_peerShips", Instance)!.GetValue(server)!;
            var lines = log.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            int traps = lines.Count(l => l.StartsWith("[traphack] kind=", StringComparison.Ordinal));
            int refusals = lines.Count(l => l.Contains(": unsupported fmid", StringComparison.Ordinal));
            int summaries = lines.Count(l => l.Contains("more unsupported-fmid", StringComparison.Ordinal));
            if (transport.Closed.Count != 0 || peers.Contains(peer) != seated || transport.Sent.Count != 1 || traps != (seated ? Math.Min(count, 8) : 0) || refusals != Math.Min(count, 5) || summaries != (count == 106 ? 1 : 0))
                throw new InvalidOperationException("offline dispatch refusal/state drift");
            var echo = Ping.Decode(FedPacket.Unpack(transport.Sent.Single())[0]);
            if (echo.TimeClient != 123 || echo.TimeServer != 1000) throw new InvalidOperationException("valid input after refusal did not recover");
            outcomes.Add(new { name, provenance = "csharp-production", layer = "Server.ProcessDatagram", nativeCitations = new[] { "FedSrv/FedSrv.CPP:7811-7814" },
                initial = new { seated, peer = 7, ship = seated ? 7 : (int?)null, sector = seated ? 0 : (int?)null, simTime = 1, diagnosticClockMs = 1000, diagnosticWindow = "fixed single window" },
                inputHex = Convert.ToHexStringLower(packet), repetitions = count, status = "ignored", exceptionType = (string?)null,
                logs = lines, trapRecords = traps, refusalLogs = refusals, summaryLogs = summaries, closed = transport.Closed.Count, peerStillSeated = peers.Contains(peer),
                nextValidInputHex = Convert.ToHexStringLower(ping), nextValidReplyHex = Convert.ToHexStringLower(transport.Sent.Single()) });
        }
        Program.Write("dispatcher-outcomes.json", outcomes);
        foreach (var file in new[] { "src/Allegiance.Server/Server.Dispatch.cs", "src/Allegiance.Server/TrapHack.cs", "src/Allegiance.Server/PerPeerRateLimiter.cs", "src/Allegiance.Server/InboundPacket.cs", "src/Allegiance.Server/Server.BroadcastTestSeams.cs" })
            WireSources.Inputs.Add(new(file, Program.Hash(File.ReadAllBytes(Path.Combine(Program.Root, file)))));
    }
    private sealed class OfflineTransport : IServerTransport
    {
        public readonly List<byte[]> Sent = [];
        public readonly HashSet<ConnectionId> Closed = [];
        public bool IsConnected => true;
        public ConnectionId LocalId => ConnectionId.Server;
        public ushort BoundPort => 0;
        public long TotalWrittenBytes => 0;
        public long TotalEnqueuedBytes => 0;
        public EgressAccounting? Egress => null;
        public ReliableTelemetry? Reliable => null;
        public void Host(ushort port = 0) => throw new NotSupportedException();
        public void Host(ushort port, IPAddress? bindAddress) => throw new NotSupportedException();
        public void Join(string address, ushort port, string playerName) => throw new NotSupportedException();
        public void Shutdown() { }
        public void Send(ConnectionId target, ReadOnlySpan<byte> data, bool guaranteed) => Sent.Add(data.ToArray());
        public void SendCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey) => Sent.Add(data.ToArray());
        public void SendGuaranteedCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey) => Sent.Add(data.ToArray());
        public IPAddress? PeerAddress(ConnectionId id) => null;
        public bool IsPeerLoopback(ConnectionId id) => false;
        public void SetPeerHuman(ConnectionId id, bool human) { }
        public bool IsPeerClosed(ConnectionId id) => Closed.Contains(id);
        public void ClosePeer(ConnectionId id, DisconnectReason reason = DisconnectReason.Shutdown) => Closed.Add(id);
        public void ClosePeerAfterFlush(ConnectionId id) => Closed.Add(id);
        public IReadOnlyDictionary<DisconnectReason, int> DrainDisconnectCounts() => new Dictionary<DisconnectReason, int>();
        public (int Peers, int MaxOrderedPending, int MaxStreamPending, long MaxQueuedBytes, long TotalQueuedBytes, long MaxOldestGuaranteedMs) SamplePeerQueues() => default;
    }
}
