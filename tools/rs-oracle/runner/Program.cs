using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Determinism;
using Allegiance.Server;
using RsOracle.Diff;
using RsOracle.Journal;

namespace RsOracle.Runner;

/// <summary>
/// RS-H05 — the differential replay driver entry point.
///
///   record  --manifest m.json --tape out.alj [--ticks N]
///   host    --manifest m.json --mode replay --tape in.alj --side-tape side.alj
///           --name A --offer-bytes A.offers --dump-dir W [--flip-pose T]
///           [--perturb-offer T:PEER:OFFSET] [--skip-draw T:STREAM:ORDINAL]
///   drive   --manifest m.json --tape in.alj --workdir W [--checkpoint-every N]
///           [--flip-pose T] [--perturb-offer ...] [--skip-draw ...]
///   reduce  --manifest m.json --tape in.alj --workdir W --flip-pose T ...
///   capture --config PATH --capture PATH --out FIXTURE --seed N --oracle-sha HEX
///
/// The child protocol is stdin/stdout, one command and one reply line:
///   READY &lt;manifest digest&gt; on start
///   step                    -&gt; TICK &lt;json&gt; or ERROR &lt;json&gt;
///   checkpoint              -&gt; CHECKPOINT &lt;json&gt;
///   dump TICK STAGE PATH    -&gt; DUMP &lt;canonical digest&gt; &lt;path&gt;
///   quit                    -&gt; BYE
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0) { Usage(); return 2; }
            var map = Arguments(args);
            return args[0] switch
            {
                "record" => Record(map),
                "host" => Host(map),
                "drive" => Drive(map, reduce: false),
                "reduce" => Drive(map, reduce: true),
                "capture" => ExportCapture.Run(map),
                _ => Unknown(args[0]),
            };
        }
        catch (ConfigMismatchException e)
        {
            Console.Error.WriteLine("CONFIG-MISMATCH " + e.Message);
            return 3;
        }
        catch (TapeDivergenceException e)
        {
            Console.WriteLine("ERROR " + RngErrorJson(e, 0));
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 2;
        }
    }

    private static int Unknown(string mode) { Usage(); return 2; }

    private static void Usage()
    {
        Console.Error.WriteLine("usage: record|host|drive|reduce --manifest <path> --tape <path> ...");
    }

    private static Dictionary<string, string?> Arguments(string[] args)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) continue;
            string key = args[i][2..];
            string? value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
            map[key] = value;
        }
        return map;
    }

    /// <summary>RS-H05b — config-boot mode is selected by <c>--config</c>; the seed is
    /// imposed on that config and hashed into every tick line's world digest.</summary>
    private static bool IsConfig(Dictionary<string, string?> map) =>
        map.TryGetValue("config", out var path) && path is not null;

    private static int SeedOf(Dictionary<string, string?> map) =>
        map.TryGetValue("seed", out var value) && value is not null
            ? int.Parse(value, CultureInfo.InvariantCulture)
            : 0;

    private static ConfigScript ScriptOf(Dictionary<string, string?> map) =>
        map.TryGetValue("script", out var value) && value is not null
            ? value switch
            {
                "tie" => ConfigScript.TieCollisions,
                "warp" => ConfigScript.CrossSector,
                "budget" => ConfigScript.Backpressure,
                "rotation" => ConfigScript.Rotation,
                "combat" => ConfigScript.Combat,
                "none" => ConfigScript.None,
                _ => throw new ArgumentException($"--script '{value}' is not tie|warp|budget|rotation"),
            }
            : ConfigScript.None;

    private static string SidecarFor(string tape) =>
        tape.Length == 0 ? "" : Path.ChangeExtension(tape, ".json");

    private static Manifest ManifestOf(Dictionary<string, string?> map)
    {
        if (map.TryGetValue("manifest", out var path) && path is not null)
        {
            var manifest = Manifest.Parse(File.ReadAllText(path));
            return map.TryGetValue("ticks", out var ticks) && ticks is not null
                ? manifest with { Ticks = int.Parse(ticks, CultureInfo.InvariantCulture) }
                : manifest;
        }
        if (IsConfig(map))
        {
            int ticks = map.TryGetValue("ticks", out var t) && t is not null
                ? int.Parse(t, CultureInfo.InvariantCulture)
                : 1000;
            return new Manifest(SeedOf(map), 0, 0, ticks, "", 0);
        }
        throw new ArgumentException("--manifest is required (or --config for a config-boot run)");
    }

    private static ScenarioOptions OptionsOf(Dictionary<string, string?> map, SideMode mode)
    {
        var manifest = ManifestOf(map);
        var skip = map.TryGetValue("skip-draw", out var s) && s is not null ? ParseSkip(s) : null;
        var perturb = map.TryGetValue("perturb-offer", out var p) && p is not null ? ParsePerturb(p) : null;
        int flip = map.TryGetValue("flip-pose", out var f) && f is not null ? int.Parse(f, CultureInfo.InvariantCulture) : -1;
        string tape = map.TryGetValue("tape", out var t) && t is not null ? t : "";
        string sideTape = map.TryGetValue("side-tape", out var st) && st is not null
            ? st
            : mode == SideMode.Record && tape.Length > 0 ? tape
                : Path.Combine(Path.GetTempPath(), "rs-h05-side-" + Guid.NewGuid().ToString("N") + ".alj");
        return new ScenarioOptions
        {
            Manifest = manifest,
            Mode = mode,
            World = IsConfig(map) ? WorldMode.Config : WorldMode.Synthetic,
            ConfigPath = map.TryGetValue("config", out var cfg) && cfg is not null ? cfg : "",
            Seed = SeedOf(map),
            Script = ScriptOf(map),
            Bots = map.TryGetValue("bots", out var bn) && bn is not null ? int.Parse(bn, CultureInfo.InvariantCulture) : 3,
            TapePath = tape,
            SideTapePath = sideTape,
            SkipDraw = skip,
            FlipPoseTick = flip,
            PerturbOffer = perturb,
            OfferBytesPath = map.TryGetValue("offer-bytes", out var ob) ? ob : null,
            DumpDirectory = map.TryGetValue("dump-dir", out var dd) ? dd! : ".",
            SelectedOnly = map.ContainsKey("selected-only"),
            // RS-H12 — the config-boot record can keep the outbound 36..69 frames.
            CaptureSendFrames = map.ContainsKey("capture-s2c"),
            // RS-H14 — the range the capture keeps (additive; default 36..69).
            CaptureSendFrameRange = ParseS2cRange(map.TryGetValue("s2c-range", out var sr) ? sr : null),
            ThroughTick = map.TryGetValue("through", out var th) && th is not null ? int.Parse(th, CultureInfo.InvariantCulture) : -1,
        };
    }

    private static (int Lo, int Hi) ParseS2cRange(string? value)
    {
        // RS-H14 — "LO-HI" (inclusive); absent keeps RS-H12's 36..69.
        if (value is null) return (36, 69);
        var parts = value.Split('-', 2);
        if (parts.Length != 2) throw new ArgumentException($"--s2c-range wants LO-HI, got '{value}'");
        int lo = int.Parse(parts[0], CultureInfo.InvariantCulture);
        int hi = int.Parse(parts[1], CultureInfo.InvariantCulture);
        if (lo > hi) throw new ArgumentException($"--s2c-range LO > HI: '{value}'");
        return (lo, hi);
    }

    private static (ushort Stream, long Ordinal, int Tick)? ParseSkip(string value)
    {
        var parts = value.Split(':');
        return (ushort.Parse(parts[1], CultureInfo.InvariantCulture),
            long.Parse(parts[2], CultureInfo.InvariantCulture),
            int.Parse(parts[0], CultureInfo.InvariantCulture));
    }

    private static (int Tick, uint Peer, int Offset)? ParsePerturb(string value)
    {
        var parts = value.Split(':');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture),
            uint.Parse(parts[1], CultureInfo.InvariantCulture),
            int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    /// <summary>One-shot record run: writes the tape (and, in config-boot mode, the
    /// sidecar that pins the config bytes, seed and build) and reports the tick count.</summary>
    private static int Record(Dictionary<string, string?> map)
    {
        var options = OptionsOf(map, SideMode.Record);
        int ticks = map.TryGetValue("ticks", out var t) && t is not null
            ? int.Parse(t, CultureInfo.InvariantCulture) : options.Manifest.Ticks;
        using var session = new DifferentialSession(options);
        for (int i = 0; i < ticks; i++) session.Step();
        if (options.World == WorldMode.Config)
        {
            var sidecar = new ConfigSidecar(ConfigSidecar.CurrentFormat,
                ConfigBoot.Sha256Hex(File.ReadAllBytes(options.ConfigPath)), options.Seed, ticks,
                InboundJournal.BuildVersion, options.Script.ToString());
            sidecar.Write(SidecarFor(options.SideTapePath));
            int transfers = (int)session.Bots!.SectorTransfers;
            int rotations = session.Bots.Rotations;
            int armedAt = (int)session.Bots.ArmedAtTick;
            session.Dispose();   // flush the tape before it is measured
            // RS-H12 — the outbound capture sidecar (server→client frames in 36..69
            // through the P603 seam); written after the flush so nothing queued is
            // missed. Never part of the tape itself.
            if (options.CaptureSendFrames)
            {
                var packets = session.SendCaptures
                    .Select(c => $"{{\"peer\":{c.Peer},\"hex\":\"{Convert.ToHexStringLower(c.Packet)}\"}}")
                    .ToArray();
                File.WriteAllText(options.SideTapePath + ".s2c.json",
                    "{\"schema\":\"rs-h12-s2c/1\",\"ticks\":" + ticks +
                    // RS-H14 — the kept fmid range, recorded so a replay knows which
                    // ids the sidecar covers (the shape is unchanged; additive key).
                    ",\"range\":\"" + options.CaptureSendFrameRange.Lo + "-" +
                    options.CaptureSendFrameRange.Hi + "\"" +
                    ",\"script\":\"" + options.Script + "\",\"packets\":[" +
                    string.Join(",", packets) + "]} \n");
            }
            var counters = ConfigCounters.FromTape(options.SideTapePath, transfers, rotations);
            Console.WriteLine($"[rs-h05b] bots armed at tick {armedAt}");
            Console.WriteLine($"RECORDED {ticks} {counters.Bytes} {counters.ToJson()}");
            return 0;
        }
        Console.WriteLine($"RECORDED {ticks} {new FileInfo(options.SideTapePath).Length}");
        return 0;
    }

    /// <summary>The replay child: boots from the tape, then serves the line protocol.</summary>
    private static int Host(Dictionary<string, string?> map)
    {
        var options = OptionsOf(map, SideMode.Replay);
        if (options.World == WorldMode.Config)
            ConfigBoot.Verify(options.ConfigPath, options.Seed, SidecarFor(options.TapePath),
                JournalFile.ReadFile(options.TapePath));
        string name = map.TryGetValue("name", out var n) && n is not null ? n : "side";
        // The line protocol owns stdout; the server's boot/tick logging goes to stderr.
        var protocol = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        Console.SetOut(Console.Error);
        using var session = new DifferentialSession(options);
        protocol.WriteLine("READY " + options.WorldDigest);
        while (true)
        {
            string? line = Console.In.ReadLine();
            if (line is null) return 1;
            if (line.Length == 0) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (parts[0])
            {
                case "step":
                    try
                    {
                        var tickLine = session.Step();
                        protocol.WriteLine("TICK " + TickLineJson.Write(tickLine.WithManifest(options.WorldDigest)));
                    }
                    catch (TapeDivergenceException e)
                    {
                        protocol.WriteLine("ERROR " + RngErrorJson(e, session.Tick + 1));
                        return 0;
                    }
                    break;
                case "checkpoint":
                    protocol.WriteLine("CHECKPOINT " + session.Checkpoint().ToJson());
                    break;
                case "dump":
                {
                    byte stage = byte.Parse(parts[2], CultureInfo.InvariantCulture);
                    string path = parts[3];
                    Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                    string digest = session.Dump(stage, path);
                    protocol.WriteLine($"DUMP {digest} {path}");
                    break;
                }
                case "quit":
                    protocol.WriteLine("BYE");
                    return 0;
                default:
                    protocol.WriteLine("ERROR {\"kind\":\"protocol\",\"message\":\"unknown command\"}");
                    return 2;
            }
        }
    }

    private static string RngErrorJson(TapeDivergenceException e, long tick) =>
        $"{{\"kind\":\"rng\",\"tick\":{tick},\"stream\":{e.Stream},\"site\":{e.Site},\"ordinal\":{e.Ordinal}," +
        $"\"expected\":\"{Esc(e.Expected)}\",\"actual\":\"{Esc(e.Actual)}\",\"message\":\"{Esc(e.Message)}\"}}";

    private static string Esc(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>The differential run (or the prefix reduction that wraps it).</summary>
    private static int Drive(Dictionary<string, string?> map, bool reduce)
    {
        string tape = map["tape"] ?? throw new ArgumentException("--tape is required");
        // RS-H05b — a config tape's tick budget is the one it was recorded with: take it
        // from the sidecar unless the caller overrides it, so a smoke cannot run past the
        // tape and call the tape's end a divergence.
        if (IsConfig(map) && !(map.TryGetValue("ticks", out var ticksValue) && ticksValue is not null)
            && File.Exists(SidecarFor(tape)))
            map["ticks"] = ConfigSidecar.Read(SidecarFor(tape)).Ticks.ToString(CultureInfo.InvariantCulture);
        var manifest = ManifestOf(map);
        string work = map["workdir"] ?? Path.Combine(Path.GetTempPath(), "rs-h05-drive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var options = new DriveOptions(
            manifest, tape, work,
            LeftName: map.TryGetValue("left", out var l) && l is not null ? l : "A",
            RightName: map.TryGetValue("right", out var r) && r is not null ? r : "B",
            RightFlipPoseTick: map.TryGetValue("flip-pose", out var f) && f is not null ? int.Parse(f, CultureInfo.InvariantCulture) : -1,
            RightPerturbOffer: map.TryGetValue("perturb-offer", out var p) && p is not null ? ParsePerturb(p) : null,
            RightSkipDraw: map.TryGetValue("skip-draw", out var s) && s is not null ? ParseSkip(s) : null,
            CheckpointEvery: map.TryGetValue("checkpoint-every", out var ce) && ce is not null ? int.Parse(ce, CultureInfo.InvariantCulture) : 10,
            DrillDown: true, Bisect: true,
            SelectedOnly: map.ContainsKey("selected-only"),
            World: IsConfig(map) ? WorldMode.Config : WorldMode.Synthetic,
            ConfigPath: map.TryGetValue("config", out var cfg) && cfg is not null ? Path.GetFullPath(cfg) : "",
            Seed: SeedOf(map),
            SidecarPath: Path.GetFullPath(SidecarFor(tape)));

        if (options.World == WorldMode.Config)
            ConfigBoot.Verify(options.ConfigPath, options.Seed, options.SidecarPath,
                JournalFile.ReadFile(options.TapePath));

        var result = Driver.Run(options);
        if (!reduce)
        {
            Console.WriteLine(Summary(result));
            return 0;
        }
        return PrefixReduction(options, result);
    }

    private static string Summary(DriveResult result)
    {
        string divergence = result.Divergence is null ? "null" : result.Divergence.ToJson();
        return $"{{\"divergence\":{divergence},\"ticksCompared\":{result.TicksCompared}," +
               $"\"lastCommonTick\":{(result.LastCommon is null ? "null" : result.LastCommon.Tick.ToString(CultureInfo.InvariantCulture))}," +
               $"\"artifacts\":\"{Esc(result.ArtifactDirectory)}\"}}";
    }

    /// <summary>
    /// RS-H05 — prefix reduction: drop console commands and whole peers one at a time
    /// while the same first divergence still reproduces, then try truncating the
    /// tick budget after the divergent tick. Each candidate is verified by a fresh
    /// pair of replay processes on the reduced tape; the minimized tape is written
    /// only when a divergence survives every accepted drop.
    /// </summary>
    private static int PrefixReduction(DriveOptions options, DriveResult baseline)
    {
        if (baseline.Divergence is null)
        {
            Console.WriteLine("{\"reduction\":\"none\",\"reason\":\"no divergence on the input tape\"}");
            return 3;
        }
        var tape = AljTape.Read(options.TapePath);
        var droppedConsoles = new HashSet<long>();
        var droppedPeers = new HashSet<uint>();
        string signature = baseline.Divergence.Signature;
        int originalRecords = tape.Records.Count;

        bool TryReduced(string candidateTape)
        {
            var probe = options with
            {
                TapePath = candidateTape,
                WorkDirectory = Path.Combine(options.WorkDirectory, "reduce-" + Guid.NewGuid().ToString("N")[..8]),
                CheckpointEvery = 0,
                DrillDown = true,
                Bisect = false,
            };
            var result = Driver.Run(probe);
            return result.Divergence is not null && result.Divergence.Signature == signature;
        }

        string TryPath = Path.Combine(options.WorkDirectory, "reduction-try.alj");
        foreach (long ordinal in tape.ConsoleOrdinals.Where(o => !droppedConsoles.Contains(o)).ToArray())
        {
            var candidate = droppedConsoles.Append(ordinal).ToHashSet();
            File.WriteAllBytes(TryPath, tape.Rebuild(r => !(r.Kind == 0x0300 &&
                BinaryPrimitives.ReadUInt64LittleEndian(r.Payload.AsSpan(8)) is var o && candidate.Contains((long)o))));
            if (TryReduced(TryPath)) droppedConsoles = candidate;
        }
        foreach (uint peer in tape.Peers.Where(p => !droppedPeers.Contains(p)).ToArray())
        {
            var candidate = droppedPeers.Append(peer).ToHashSet();
            File.WriteAllBytes(TryPath, tape.Rebuild(r => r.Peer is not { } p || !candidate.Contains(p)));
            if (TryReduced(TryPath)) droppedPeers = candidate;
        }

        byte[] minimized = tape.Rebuild(r =>
            (r.Peer is not { } p || !droppedPeers.Contains(p))
            && !(r.Kind == 0x0300 && droppedConsoles.Contains((long)BinaryPrimitives.ReadUInt64LittleEndian(r.Payload.AsSpan(8)))));
        string minimizedPath = Path.Combine(options.WorkDirectory, "tape.min.alj");
        File.WriteAllBytes(minimizedPath, minimized);
        int minimizedRecords = AljTape.Read(minimizedPath).Records.Count;

        bool truncated = false;
        var manifest = options.Manifest;
        if ((int)baseline.Divergence.Tick < manifest.Ticks)
        {
            var truncation = manifest with { Ticks = (int)baseline.Divergence.Tick };
            var probe = options with
            {
                Manifest = truncation,
                TapePath = minimizedPath,
                WorkDirectory = Path.Combine(options.WorkDirectory, "reduce-truncate"),
                CheckpointEvery = 0, DrillDown = true, Bisect = false,
            };
            var result = Driver.Run(probe);
            if (result.Divergence is not null && result.Divergence.Signature == signature) truncated = true;
            if (truncated)
                File.WriteAllText(Path.Combine(options.WorkDirectory, "manifest.min.json"), truncation.ToJson());
        }

        string json = $"{{\"recordsBefore\":{originalRecords},\"recordsAfter\":{minimizedRecords}," +
            $"\"droppedConsoles\":[{string.Join(",", droppedConsoles)}]," +
            $"\"droppedPeers\":[{string.Join(",", droppedPeers)}]," +
            $"\"truncated\":{(truncated ? "true" : "false")}," +
            $"\"tape\":\"{Esc(minimizedPath)}\"," +
            $"\"signature\":\"{Esc(signature)}\"}}";
        File.WriteAllText(Path.Combine(options.WorkDirectory, "reduction.json"), json + "\n");
        Console.WriteLine(json);
        return 0;
    }
}