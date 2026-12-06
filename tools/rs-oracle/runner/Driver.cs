using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using RsOracle.Diff;

namespace RsOracle.Runner;

/// <summary>RS-H05 — the driver's side process: one fresh OS process running the
/// shared scenario in replay mode, driven over the documented stdin/stdout line
/// protocol (READY / TICK / CHECKPOINT / DUMP / ERROR / BYE).</summary>
public sealed class SideProcess : IDisposable
{
    private readonly Process _process;
    private readonly StreamWriter _input;
    private readonly StreamReader _output;
    private readonly StringBuilder _stderr = new();

    public SideProcess(string name, string arguments, string workingDirectory)
    {
        Name = name;
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        psi.ArgumentList.Add(typeof(SideProcess).Assembly.Location);
        foreach (string argument in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            psi.ArgumentList.Add(argument);
        _process = Process.Start(psi) ?? throw new InvalidOperationException("cannot start the replay host");
        _input = _process.StandardInput;
        _output = _process.StandardOutput;
        _input.AutoFlush = true;
        // The host's server logging goes to stderr; drain it continuously so a full
        // pipe can never block the child, and keep the tail for error messages.
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (_stderr)
            {
                _stderr.AppendLine(e.Data);
                if (_stderr.Length > 8192) _stderr.Remove(0, _stderr.Length - 4096);
            }
        };
        _process.BeginErrorReadLine();
    }

    public string Name { get; }

    private string Stderr() { lock (_stderr) return _stderr.ToString(); }

    /// <summary>Read one unsolicited line (the READY banner).</summary>
    public string ReadLine()
    {
        string? line = _output.ReadLine();
        if (line is null)
        {
            throw new InvalidOperationException($"{Name}: the host exited without a banner: {Stderr()}");
        }
        return line;
    }

    /// <summary>Send one command and read exactly one reply line.</summary>
    public string Command(string command)
    {
        _input.WriteLine(command);
        string? line = _output.ReadLine();
        if (line is null)
        {
            throw new InvalidOperationException($"{Name}: the host exited without a reply to '{command}': {Stderr()}");
        }
        return line;
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _input.WriteLine("quit");
                _process.StandardOutput.ReadLine();
            }
        }
        catch (IOException) { }
        try { _process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        _process.Dispose();
    }
}

public sealed record DriveOptions(
    Manifest Manifest,
    string TapePath,
    string WorkDirectory,
    string LeftName = "A",
    string RightName = "B",
    (int Tick, bool Reversed)? LeftTie = null,
    int RightFlipPoseTick = -1,
    (int Tick, uint Peer, int Offset)? RightPerturbOffer = null,
    (ushort Stream, long Ordinal, int Tick)? RightSkipDraw = null,
    int CheckpointEvery = 10,
    bool DrillDown = true,
    bool Bisect = true,
    bool SelectedOnly = false,
    WorldMode World = WorldMode.Synthetic,
    string ConfigPath = "",
    int Seed = 0,
    string SidecarPath = "")
{
    public int Ticks => Manifest.Ticks;
}

public sealed record DriveResult(
    Divergence? Divergence,
    int TicksCompared,
    Checkpoint? LastCommon,
    string ArtifactDirectory);

/// <summary>
/// RS-H05 — the differential driver. Two fresh processes boot the same world from
/// the same manifest, are fed the same tape and stepped one logical tick at a time;
/// the driver compares admission first, then the RS-H04 state hashes in stage order,
/// then offers and callbacks, stops at the first differing tick, keeps the last
/// common checkpoint, bisects the interval by replaying from boot, and drills down
/// to the field or the offer byte.
/// </summary>
public static class Driver
{
    public static DriveResult Run(DriveOptions options)
    {
        options = options with
        {
            WorkDirectory = Path.GetFullPath(options.WorkDirectory),
            TapePath = Path.GetFullPath(options.TapePath),
        };
        Directory.CreateDirectory(options.WorkDirectory);
        string manifestPath = Path.Combine(options.WorkDirectory, "manifest.json");
        if (options.World == WorldMode.Synthetic)
            File.WriteAllText(manifestPath, options.Manifest.ToJson());
        string checkpointPath = Path.Combine(options.WorkDirectory, "checkpoints.txt");
        if (File.Exists(checkpointPath)) File.Delete(checkpointPath);

        string leftArgs = HostArguments(options, options.LeftName, manifestPath, flipPose: -1, perturb: null, skip: null);
        string rightArgs = HostArguments(options, options.RightName, manifestPath, options.RightFlipPoseTick,
            options.RightPerturbOffer, options.RightSkipDraw);

        using var left = new SideProcess(options.LeftName, leftArgs, options.WorkDirectory);
        using var right = new SideProcess(options.RightName, rightArgs, options.WorkDirectory);
        ReadReady(left);
        ReadReady(right);

        Checkpoint? lastCommon = null;
        Divergence? divergence = null;
        int compared = 0;
        for (int tick = 1; tick <= options.Ticks; tick++)
        {
            var a = Step(left, tick);
            var b = Step(right, tick);
            compared++;
            if (b.Error is { } error) { divergence = error; break; }
            if (a.Error is { } leftError) { divergence = leftError; break; }
            var diff = options.SelectedOnly
                ? FirstDiff.CompareSelected(a.Line!, b.Line!)
                : FirstDiff.Compare(a.Line!, b.Line!, options.LeftName, options.RightName);
            if (diff is not null) { divergence = diff; break; }

            if (options.CheckpointEvery > 0 && tick % options.CheckpointEvery == 0)
            {
                string ca = left.Command("checkpoint");
                string cb = right.Command("checkpoint");
                var cka = ParseCheckpoint(ca);
                var ckb = ParseCheckpoint(cb);
                CheckpointFile.Append(checkpointPath, cka);
                if (cka.SameAs(ckb)) lastCommon = cka;
            }
        }

        string artifacts = options.WorkDirectory;
        if (divergence is null)
            return new DriveResult(null, compared, lastCommon, artifacts);

        // Last common checkpoint artifact (kept after divergence too).
        if (lastCommon is not null)
            CheckpointFile.WriteLastCommon(Path.Combine(artifacts, "checkpoint-last-common.txt"), lastCommon, 0);

        string drill = "";
        if (options.DrillDown)
        {
            var (drilled, text) = DrillDown(options, left, right, divergence);
            drill = text;
            if (drilled is not null)
                divergence = divergence with
                {
                    Field = drilled.Field,
                    Offset = drilled.Offset,
                    Fmid = drilled.Fmid,
                    Message = drilled.Message,
                };
        }

        if (options.Bisect && lastCommon is not null && (int)divergence.Tick - (int)lastCommon.Tick > 2)
        {
            int first = Bisect(options, (int)lastCommon.Tick, (int)divergence.Tick);
            if (first > 0)
                divergence = divergence with
                {
                    Message = $"{divergence.Message} (bisect confirmed first divergent tick {first} between checkpoints {lastCommon.Tick} and {divergence.Tick})",
                };
        }

        File.WriteAllText(Path.Combine(artifacts, "divergence.json"), divergence.ToJson() + "\n");
        if (drill.Length > 0)
            File.WriteAllText(Path.Combine(artifacts, "diff.txt"), drill + "\n");
        return new DriveResult(divergence, compared, lastCommon, artifacts);
    }

    private static string HostArguments(DriveOptions options, string name, string manifestPath,
        int flipPose, (int Tick, uint Peer, int Offset)? perturb, (ushort Stream, long Ordinal, int Tick)? skip)
    {
        var sb = new StringBuilder();
        sb.Append("host ");
        if (options.World == WorldMode.Config)
            sb.Append("--config ").Append(options.ConfigPath)
              .Append(" --seed ").Append(options.Seed)
              .Append(" --ticks ").Append(options.Ticks);
        else
            sb.Append("--manifest ").Append(manifestPath);
        sb.Append(" --mode replay --tape ").Append(options.TapePath)
          .Append(" --side-tape ").Append(Path.Combine(options.WorkDirectory, name + ".alj"))
          .Append(" --name ").Append(name)
          .Append(" --offer-bytes ").Append(Path.Combine(options.WorkDirectory, name + ".offers"))
          .Append(" --dump-dir ").Append(options.WorkDirectory);
        if (options.SelectedOnly) sb.Append(" --selected-only");
        if (flipPose >= 0) sb.Append(" --flip-pose ").Append(flipPose);
        if (perturb is { } p) sb.Append(" --perturb-offer ").Append($"{p.Tick}:{p.Peer}:{p.Offset}");
        if (skip is { } s) sb.Append(" --skip-draw ").Append($"{s.Tick}:{s.Stream}:{s.Ordinal}");
        return sb.ToString();
    }

    private static void ReadReady(SideProcess side)
    {
        string ready = side.ReadLine();
        if (!ready.StartsWith("READY", StringComparison.Ordinal))
            throw new InvalidOperationException($"{side.Name}: expected READY, got '{ready}'");
    }

    private sealed record StepResult(TickLine? Line, Divergence? Error);

    private static StepResult Step(SideProcess side, int tick)
    {
        string line = side.Command("step");
        if (line.StartsWith("ERROR ", StringComparison.Ordinal))
            return new StepResult(null, ParseError(line[6..], tick));
        if (line.StartsWith("TICK ", StringComparison.Ordinal))
            return new StepResult(TickLines.Parse(line[5..]), null);
        throw new InvalidOperationException($"{side.Name}: unexpected reply '{line}'");
    }

    private static Divergence ParseError(string json, int tick)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        string kind = root.GetProperty("kind").GetString() ?? "error";
        if (kind == "rng")
            return FirstDiff.FromRng(tick,
                root.GetProperty("stream").GetUInt16(),
                root.GetProperty("site").GetUInt16(),
                root.GetProperty("ordinal").GetInt64(),
                root.GetProperty("expected").GetString() ?? "",
                root.GetProperty("actual").GetString() ?? "",
                root.GetProperty("message").GetString() ?? "rng draw mismatch");
        return new Divergence(tick, kind, null, null, null, null, null, null, null, null, null, null,
            root.GetProperty("message").GetString() ?? kind);
    }

    private static Checkpoint ParseCheckpoint(string line)
    {
        const string marker = "CHECKPOINT ";
        if (!line.StartsWith(marker, StringComparison.Ordinal))
            throw new InvalidOperationException("expected a checkpoint line, got '" + line + "'");
        using var document = JsonDocument.Parse(line[marker.Length..]);
        var root = document.RootElement;
        return new Checkpoint(root.GetProperty("tick").GetInt64(), root.GetProperty("missionOrdinal").GetInt64(),
            root.GetProperty("state").GetString() ?? "", null, null);
    }

    /// <summary>Ask both sides for the labelled canonical dump of the divergent stage
    /// and diff them field by field (or diff the offer packets byte by byte).</summary>
    private static (Divergence? Drilled, string Text) DrillDown(DriveOptions options, SideProcess left, SideProcess right, Divergence divergence)
    {
        if (divergence.Component.StartsWith("offers[", StringComparison.Ordinal) && divergence.Peer is { } peer)
        {
            var offer = FirstDiff.OfferDrillDown(
                Path.Combine(options.WorkDirectory, options.LeftName + ".offers"),
                Path.Combine(options.WorkDirectory, options.RightName + ".offers"),
                divergence.Tick, peer);
            return (offer, offer is null ? "" : $"offer: {offer.Message}\n{offer.ToJson()}");
        }
        if (!divergence.Component.StartsWith("state[", StringComparison.Ordinal) || divergence.Stage is null)
            return (null, "");

        byte stage = StageCode(divergence.Stage);
        string leftPath = Path.Combine(options.WorkDirectory, $"{options.LeftName}-t{divergence.Tick}-s{stage}.dump");
        string rightPath = Path.Combine(options.WorkDirectory, $"{options.RightName}-t{divergence.Tick}-s{stage}.dump");
        string la = left.Command($"dump {divergence.Tick} {stage} {leftPath}");
        string ra = right.Command($"dump {divergence.Tick} {stage} {rightPath}");
        string leftDigest = DigestOf(la), rightDigest = DigestOf(ra);
        var field = FirstDiff.DrillDown(leftPath, rightPath, divergence.Tick, divergence.Stage);
        var sb = new StringBuilder();
        sb.AppendLine($"stage {divergence.Stage} tick {divergence.Tick}: left dump digest {leftDigest}, right {rightDigest}");
        if (field is null)
            sb.AppendLine("field drill-down found no differing labelled span (check the canonical digest)");
        else
        {
            sb.AppendLine($"field {field.Field}: {field.Message}");
            sb.AppendLine($"  old: {field.Expected}");
            sb.AppendLine($"  new: {field.Actual}");
            sb.AppendLine($"  offset {field.Offset}");
        }
        return (field, sb.ToString().TrimEnd());
    }

    private static string DigestOf(string dumpReply)
    {
        if (!dumpReply.StartsWith("DUMP ", StringComparison.Ordinal)) return dumpReply;
        var parts = dumpReply.Split(' ');
        return parts.Length > 1 ? parts[1] : "";
    }

    /// <summary>Map "drain/whole" to the composed stage byte via the names in the
    /// recorded tick lines (the child names stages with <c>HashStages.Name</c>).</summary>
    private static byte StageCode(string stage)
    {
        string phase = stage.Split('/')[0];
        string family = stage.Split('/').Length > 1 ? stage.Split('/')[1] : "whole";
        byte p = phase switch
        {
            "drain" => 1, "model" => 2, "resolution" => 3, "rules" => 4,
            "visibility" => 5, "encode" => 6, "callbacks" => 7, "offers" => 8, _ => 1,
        };
        byte f = family switch
        {
            "whole" => 0, "ships" => 1, "stations" => 2, "rocks" => 3, "ordnance" => 4,
            "treasures" => 5, "warps" => 6, "sides" => 7, "mission" => 8, _ => 0,
        };
        return (byte)((p << 4) | f);
    }

    /// <summary>Bisect the interval (lastCommon, firstDivergent] by replaying both
    /// sides from boot to a midpoint; each probe is a fresh pair of processes.</summary>
    public static int Bisect(DriveOptions options, int lastCommonTick, int firstDivergentTick)
    {
        int lo = lastCommonTick, hi = firstDivergentTick;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            int probe = Probe(options, mid);
            if (probe < 0) lo = mid;
            else hi = probe;
        }
        return hi;
    }

    /// <summary>Run a pair to <paramref name="through"/> ticks and return the first
    /// divergent tick (or -1 when the prefix is identical).</summary>
    public static int Probe(DriveOptions options, int through)
    {
        var manifest = options.Manifest with { Ticks = through };
        var probe = options with
        {
            Manifest = manifest,
            CheckpointEvery = 0,
            DrillDown = false,
            Bisect = false,
            WorkDirectory = Path.Combine(options.WorkDirectory, "probe-" + through),
        };
        var result = Run(probe);
        return result.Divergence is null ? -1 : (int)result.Divergence.Tick;
    }
}
