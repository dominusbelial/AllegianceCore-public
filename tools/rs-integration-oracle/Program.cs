using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.Update;
using ProcessProgram = RsProcessOracle.Program;

namespace RsIntegrationOracle;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args[0] == "client") return TranscriptClient.Run(args[1..]).GetAwaiter().GetResult();
        if (args[0] == "probe") return ProcessProgram.Main(args);
        if (args[0] == "create-feed") return CreateFeed(args[1]);
        if (args[0] != "serve") throw new ArgumentException("serve <config> <rng-output|off> | client <uri> <family> <output>");
        var fixture = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "fixture.json");
        bool observe = JsonNode.Parse(File.ReadAllText(fixture))?["observeRng"]?.GetValue<bool>() != false;
        return Serve(args[1], args.Length > 2 ? args[2] : observe ? Path.Combine(Path.GetDirectoryName(fixture)!, "rng.json") : "off");
    }

    private static int CreateFeed(string directory)
    {
        Directory.CreateDirectory(directory);
        var payload = System.Text.Encoding.UTF8.GetBytes("RS-H69B public synthetic update\n");
        var manifest = new UpdateManifest
        {
            Version = "69.2.0",
            GeneratedAtUtc = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero),
            Files = [new UpdateFileEntry("h69b-synthetic-update.txt", payload.Length,
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(payload)))],
        };
        var (privateKey, publicKey) = UpdateSignature.GenerateKeyPair();
        byte[] bytes = UpdateManifestBuilder.Serialize(manifest);
        var index = new UpdateFeedIndex(manifest.Version, "manifest.json", UpdateSignature.Sign(bytes, privateKey));
        File.WriteAllBytes(Path.Combine(directory, "latest.json"), UpdateManifestBuilder.SerializeIndex(index));
        File.WriteAllBytes(Path.Combine(directory, "manifest.json"), bytes);
        File.WriteAllBytes(Path.Combine(directory, "h69b-synthetic-update.txt"), payload);
        // The disposable private key never reaches disk or an output stream.
        File.WriteAllText(Path.Combine(directory, "public.pem"), publicKey);
        return 0;
    }

    private static int Serve(string configPath, string rngPath)
    {
        bool observe = rngPath != "off";
        var tape = new Counts();
        Random seed = new Random(20261207);
        using var server = new Server { SimulationRandom = observe ? new RecordingRandom(seed, TapeStreams.Mission, tape) : seed };
        // Existing RS-H03 observation seam; no new production seam or source edit.
        if (observe) ProcessProgram.Set(server, "Tape", tape);
        server.Boot(ServerConfigLoader.Load(configPath, []));
        string fixturePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!, "fixture.json");
        var fixture = JsonNode.Parse(File.ReadAllText(fixturePath))!;
        var maps = fixture["config"]?["maps"]?.AsArray();
        ProcessProgram.Set(server, "_staticMaps", maps?.Select(m => new Allegiance.Core.Wire.StaticMapRecord(
            m!["file"]!.GetValue<string>(), m["friendly"]!.GetValue<string>(), m["teams"]!.GetValue<int>())).ToArray()
            ?? []);
        foreach (var mission in server.Missions) mission.Stage = MissionStage.Started;
        var flight = RsProcessOracle.SessionProcess.Create(server, configPath);
        // H69F's existing fixture sets a separate server stream after boot.
        if (observe && flight is not null)
            ProcessProgram.Set(server, "_rand", new RecordingRandom(new Random(20261207), Counts.ServerStream, tape));
        var bootDraws = tape.Snapshot();
        using var stop = new CancellationTokenSource();
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal => { signal.Cancel = true; stop.Cancel(); });
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal => { signal.Cancel = true; stop.Cancel(); });
        _ = Task.Run(() => ProcessProgram.Call(server, "ReadConsoleInput", Console.In, stop.Token));
        Console.WriteLine($"port={server.BoundPort}");
        if (server.WebSocketPort > 0) Console.WriteLine($"ws_port={server.WebSocketPort}");
        if (server.GetType().GetProperty("UdpListenerPort", ProcessProgram.F)!.GetValue(server) is ushort port)
            Console.WriteLine($"udp_port={port}");
        // RS-F05 sync point: hold the simulation until the client's first data
        // frame has arrived, so the tape starts at a fixed simulation tick.
        // Otherwise the boot/connect jitter offsets the game-length clock and
        // the periodic cadence (matchplay-rotation differed by two ticks
        // between runs, moving its rotation 10 packets). Tapes with no
        // simulation-clock event opt out (fixture "syncToClient": false).
        if (fixture["syncToClient"]?.GetValue<bool>() == true)
        {
            var host = server.GetType().GetProperty("Host", ProcessProgram.F)!.GetValue(server)!;
            var received = host.GetType().GetProperty("PacketsReceived", ProcessProgram.F)!;
            for (int waited = 0; waited < 5000 && !stop.IsCancellationRequested
                && (long)received.GetValue(host)! == 0; waited += 5)
                Thread.Sleep(5);
        }
        while (!stop.IsCancellationRequested)
        {
            if (flight?.FreezeAfterRotation != true) { server.TickSim(); flight?.AfterTick(); }
            Thread.Sleep(50);
        }
        flight?.Receipt();
        server.Shutdown();
        if (observe) File.WriteAllText(rngPath, JsonSerializer.Serialize(new { boot = bootDraws, total = tape.Snapshot(), draws = tape.Draws,
            externalEntropy = tape.Entropy }) + "\n");
        return 0;
    }
}

// Logical public operations, not generator seeds or hashes. Streams not used by
// a fixture are explicitly zero; combat/treasure share the mission stream in
// these existing deterministic process fixtures. Typed values are retained too.
internal sealed class Counts : ISimTape
{
    internal const ushort ServerStream = 10;
    internal static readonly string[] Streams = ["mission", "warp", "map", "civ", "goals", "cadence", "timescale", "cookie", "rotation", "server"];
    internal readonly List<object> Draws = [];
    internal readonly List<object> Entropy = [];
    private readonly Dictionary<string, long> counts = Streams.ToDictionary(s => s, _ => 0L);
    public void Rng(ushort stream, ushort site, long ordinal, uint operation, long argumentA, long argumentB, ulong resultBits)
    {
        if (stream < 1 || stream > Streams.Length) throw new InvalidOperationException("unclassified RNG stream " + stream);
        string name = Streams[stream - 1];
        // RecordingRandom.NextGuidAt explicitly does not advance the wrapped
        // PRNG (TapeSeam.cs:263-271). Keep its OS entropy receipt separate from
        // seeded draw counts, including its original site/ordinal/raw halves.
        if (operation == RngOperations.Guid)
        {
            Entropy.Add(new { stream = name, site, ordinal, operation, argumentA, argumentB, bits = resultBits.ToString("x16") });
            return;
        }
        counts[name]++;
        Draws.Add(new { stream = name, site, ordinal, operation, argumentA, argumentB, bits = resultBits.ToString("x16") });
    }
    public void Time(byte source, ushort site, long valueBits) { }
    internal Dictionary<string, long> Snapshot() => new(counts);
}
