using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;

namespace RsProcessOracle;

// Reflection is confined to the proof driver. All admission, socket, join,
// reconnect, console and shutdown behavior comes from the production server.
internal static class Program
{
    internal const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    internal static string? ConfigPath;
    internal static bool Configured;
    internal static object? Get(object target, string name) => target.GetType().GetField(name, F)!.GetValue(target);
    internal static void Set(object target, string name, object? value) => target.GetType().GetField(name, F)!.SetValue(target, value);
    internal static object? Call(object target, string name, params object?[] args) => target.GetType().GetMethod(name, F)!.Invoke(target, args);
    internal static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);
    internal static string Print<T>(T value) => JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true });
    internal static Server Boot(string configPath)
    {
        // Existing public simulation RNG seam freezes entropy only. Ordinary
        // mission assembly, catalogs and NotStarted state remain production.
        var server = new Server { SimulationRandom = new Random(Configured
            ? ServerConfigLoader.Load(configPath, []).BenchmarkSeed ?? 20261207 : 20261207) };
        server.Boot(ServerConfigLoader.Load(configPath, []));
        var fixturePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!, "fixture.json");
        var maps = File.Exists(fixturePath) ? JsonNode.Parse(File.ReadAllText(fixturePath))?["config"]?["maps"]?.AsArray() : null;
        if (!Configured) Set(server, "_staticMaps", maps?.Select(m => new Allegiance.Core.Wire.StaticMapRecord(
            m!["file"]!.GetValue<string>(),m["friendly"]!.GetValue<string>(),m["teams"]!.GetValue<int>())).ToArray()
            ?? Array.Empty<Allegiance.Core.Wire.StaticMapRecord>());
        // Explicit uncompressed selected-plan facts. The unchanged production
        // SendSideTechToPeer/ResearchBriefingFor decide order and payload.
        var facts = File.Exists(fixturePath) ? JsonNode.Parse(File.ReadAllText(fixturePath))?["researchBriefings"]?.AsArray() : null;
        foreach (var node in facts ?? [])
        {
            var fact = JsonSerializer.Deserialize(node!.ToJsonString(), Allegiance.Core.Wire.ResearchBriefingJsonContext.Default.ResearchBriefing)!;
            var mission = server.Missions.Single();
            mission.ResearchPlans.Add(fact.SideId, fact.Plan);
            typeof(Mission).GetProperty("ResearchEpoch")!.SetValue(mission, fact.Epoch);
            typeof(Mission).GetProperty("Research")!.SetValue(mission, fact.Settings);
            typeof(Mission).GetProperty("ShowcaseResearchTimeScale")!.SetValue(mission, fact.ResearchTimeScale);
        }
        return server;
    }
    internal sealed class Capture
    {
        internal readonly List<JsonObject> Packets = [];
        internal void Add(Allegiance.Core.Transport.ConnectionId peer, byte[] bytes)
        {
            var messages = new JsonArray();
            foreach (var message in Allegiance.Core.Wire.FedPacket.Unpack(bytes))
                messages.Add(new JsonObject { ["hex"] = Hex(message) });
            Packets.Add(new JsonObject { ["messages"] = messages, ["recipient"] = peer.Value });
        }
    }
    public static int Main(string[] args)
    {
        if(args.Length==2&&args[0]=="finale-world")return FinaleWorld.Run(args[1]);
        if (args.Length == 3 && args[0] == "token")
        {
            using var key = System.Security.Cryptography.ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(args[1]));
            string ticket = Allegiance.Core.Identity.JoinTokens.Issue(key,"https://example.invalid","synthetic-enrolled-server",
                "0000000000000000000000000000069c","CanonicalPilot",DateTimeOffset.UtcNow);
            File.WriteAllText(args[2],ticket);
            return 0;
        }
        if (args.FirstOrDefault() == "claimed-probe") return ClaimedGames.Probe(args[1..]);
        if (args.FirstOrDefault() == "claimed-request") return ClaimedGames.Request(args[1]);
        if (args.FirstOrDefault() == "ordinary-client") return FlightClient.RunOrdinary(args[1..]).GetAwaiter().GetResult();
        if (args.Length == 2 && args[0] == "dispatch-order") return DispatchOrder.Run(args[1]);
        if (args.Length == 2 && args[0] == "configured-policy") return ConfiguredPolicy.Run(args[1]);
        if (args.Length == 2 && args[0] == "live-world") return LiveWorldProbe.Run(args[1]);
        if (args.Length == 2 && args[0] is "briefings" or "briefings-decode") return Briefings.Run(args[1], args[0] == "briefings-decode");
        if (args.FirstOrDefault() == "flight-client") return FlightClient.Run(args[1..]).GetAwaiter().GetResult();
        if (args.FirstOrDefault() == "normal-client") return FlightClient.RunNormal(args[1..]).GetAwaiter().GetResult();
        if (args.FirstOrDefault() == "client") return Client.Run(args[1..]).GetAwaiter().GetResult();
        if (args.Length != 2 || args[0] is not ("serve" or "probe" or "serve-configured" or "probe-configured")) throw new ArgumentException("serve|probe <operator-config>");
        ConfigPath = args[1];
        Configured = args[0].EndsWith("-configured", StringComparison.Ordinal);
        if (args[0] is "probe" or "probe-configured")
        {
            var stdout = Console.Out;
            Console.SetOut(TextWriter.Null);
            try { return Probe.Run(stdout); }
            finally { Console.SetOut(stdout); }
        }
        using var server = Boot(args[1]);
        if (!Configured) foreach (var mission in server.Missions) mission.Stage = MissionStage.Started;
        // Keep production's H60 publisher enabled. Its snapshot boundary is
        // part of the periodic-output contract, including UDP interleaving.
        bool claimedOnly=server.Missions.Count==0;
        var flight=SessionProcess.Create(server,args[1]);
        using var stop = new CancellationTokenSource();
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal => { signal.Cancel = true; stop.Cancel(); });
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal => { signal.Cancel = true; stop.Cancel(); });
        _ = Task.Run(() => Call(server, "ReadConsoleInput", Console.In, stop.Token));
        Console.WriteLine($"port={server.BoundPort}");
        if (server.WebSocketPort > 0) Console.WriteLine($"ws_port={server.WebSocketPort}");
        var udp = server.GetType().GetProperty("UdpListenerPort", F)!.GetValue(server);
        if (udp is ushort port) Console.WriteLine($"udp_port={port}");
        while (!stop.IsCancellationRequested)
        {
            if(flight?.FreezeAfterRotation!=true) {server.TickSim();flight?.AfterTick();}
            Thread.Sleep(50);
        }
        flight?.Receipt();
        if(claimedOnly) Console.WriteLine($"[claimed] missions={server.Missions.Count} nextCookie={Get(server,"_nextMissionCookie")}");
        if (Configured) Console.WriteLine($"[ordinary] ticks={Get(server,"_loopIterations")} entities={server.Missions.Sum(m=>m.Sectors.Sum(s=>s.Models.Count))} ships={server.Missions.Sum(m=>m.Sectors.Sum(s=>s.Models.OfType<Ship>().Count()))}");
        server.Shutdown();
        return 0;
    }
}
