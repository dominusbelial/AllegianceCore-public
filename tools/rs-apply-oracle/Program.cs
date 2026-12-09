// RS-H68 — the C# driver of the apply/recover differential.
//
// Uses the unchanged production components: `UpdateState` writes the staged
// state exactly as RS-H67's `UpdateClient` leaves it, and `UpdateApplier`
// applies and recovers it. Nothing in `src/Allegiance.Update/` is edited; the
// only test hook is the production `UpdateApplyTestSeam` (internal), which this
// driver installs through reflection precisely as
// `tests/Allegiance.Update.Tests` does through `InternalsVisibleTo`. A "process
// death" at a step is a plain exception the applier deliberately does not catch,
// so it stops the run with the journal and the partial tree on disk — byte for
// byte what a kill leaves.
//
//   dotnet <dll> <workspace-dir>
//
// Output is line-oriented (`field|value`), one block per case and boot, so the
// Rust driver's dump can be compared byte for byte. Cases and boots are
// sequential: a crash case's later boots run on the tree the crash left.
using Allegiance.Update;
using System.Diagnostics;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace RsApplyOracle;

/// <summary>One staged file: tree path, body, Unix mode.</summary>
internal sealed record StageFile(string Path, string Body, string Mode = "644");

/// <summary>One boot: an optional injected fault and whether the state is separate.</summary>
internal sealed record RunPlan(bool SeparateRoots, string? Step = null, int Ordinal = 0, bool Fail = false);

internal sealed record ApplyCaseDef(
    string Name,
    StageFile[] Staged,
    string[] Install,
    string[] Obsolete,
    RunPlan[] Runs,
    bool SeparateRoots = false,
    bool CorruptJournal = false,
    string? MissingStaged = null);

internal static class Program
{
    private const string Stamp = "2026-01-02T03:04:05+00:00";
    private const string OldServer = "#!/bin/sh\nexit 0\n";
    private const string NewServer = "#!/bin/sh\n# v2\nexit 0\n";

    private static string _workspace = "";

    public static int Main(string[] args)
    {
        _workspace = args.Length > 0 ? args[0] : ".scratch/rs-h68-workspace";
        Directory.CreateDirectory(_workspace);

        var output = new StringBuilder();
        var order = new List<string>();
        foreach (var definition in Cases())
        {
            Prepare(definition);
            order.Add(definition.Name);
        }
        File.WriteAllText(Path.Combine(_workspace, "cases.json"),
            System.Text.Json.JsonSerializer.Serialize(order));

        foreach (var definition in Cases())
            RunCase(definition, output);
        Console.Out.Write(output.ToString());
        return 0;
    }

    // ------------------------------------------------------------------ cases

    /// <summary>The stageable v2 release: two replaced files (one executable),
    /// one unchanged, one new file and one file in a new directory.</summary>
    private static StageFile[] Release() =>
    [
        new("bin/game.dll", "version-2-binary"),
        new("bin/server", NewServer, "755"),
        new("keep.txt", "same bytes"),
        new("launch.sh", "#!/bin/sh\nexit 0\n", "755"),
        new("nested/created.dll", "brand-new"),
    ];

    /// <summary>The pending install set (the changed files, manifest order).</summary>
    private static string[] Install() => ["bin/game.dll", "bin/server", "launch.sh", "nested/created.dll"];

    private static string[] Obsolete() => ["bin/second.dll", "old.txt"];

    private static ApplyCaseDef[] Cases() =>
    [
        new("clean-apply", Release(), Install(), Obsolete(), [new RunPlan(false)]),
        // Three failing boots reach the retry cap: the fourth boot has no marker.
        new("attempt-limit", Release(), Install(), Obsolete(),
        [
            new RunPlan(false, "AfterCopy", 1, Fail: true),
            new RunPlan(false, "AfterCopy", 1, Fail: true),
            new RunPlan(false, "AfterCopy", 1, Fail: true),
            new RunPlan(false),
        ]),
        new("corrupt-journal", Release(), Install(), Obsolete(), [new RunPlan(false)], CorruptJournal: true),
        new("missing-staged", Release(), Install(), Obsolete(), [new RunPlan(false)], MissingStaged: "bin/server"),
        // Only the deletions; the player's own file must survive.
        new("obsolete-only", Release(), [], Obsolete(), [new RunPlan(false)]),
        // The state directory is a separate physical directory, reachable at
        // <appRoot>/autoupdate (C# has no separate-root parameter).
        new("separate-roots", Release(), Install(), Obsolete(), [new RunPlan(true)], SeparateRoots: true),
        // Interruption after every persistent step, then two restarts.
        new("crash-backup-1", Release(), Install(), Obsolete(),
            [new RunPlan(false, "Backup", 1), new RunPlan(false), new RunPlan(false)]),
        new("crash-mode-1", Release(), Install(), Obsolete(),
            [new RunPlan(false, "Mode", 1), new RunPlan(false), new RunPlan(false)]),
        new("crash-copy-1", Release(), Install(), Obsolete(),
            [new RunPlan(false, "AfterCopy", 1), new RunPlan(false), new RunPlan(false)]),
        new("crash-copy-2", Release(), Install(), Obsolete(),
            [new RunPlan(false, "AfterCopy", 2), new RunPlan(false), new RunPlan(false)]),
        new("crash-delete-1", Release(), Install(), Obsolete(),
            [new RunPlan(false, "AfterDelete", 1), new RunPlan(false), new RunPlan(false)]),
        new("crash-before-commit", Release(), Install(), Obsolete(),
            [new RunPlan(false, "BeforeCommit", 1), new RunPlan(false), new RunPlan(false)]),
        new("crash-after-installed", Release(), Install(), Obsolete(),
            [new RunPlan(false, "AfterInstalled", 1), new RunPlan(false), new RunPlan(false)]),
        new("crash-after-commit", Release(), Install(), Obsolete(),
            [new RunPlan(false, "AfterCommit", 1), new RunPlan(false), new RunPlan(false)]),
    ];

    // -------------------------------------------------------------- workspace

    /// <summary>One `install-initial` directory per case: the v1 application
    /// tree plus the staged state RS-H67 leaves (`staging/`, the verified
    /// manifest snapshot and `pending.json`). Both arms copy it, so the two
    /// appliers start from identical bytes.</summary>
    private static void Prepare(ApplyCaseDef definition)
    {
        string directory = Path.Combine(_workspace, definition.Name);
        if (Directory.Exists(directory)) RemoveCaseDirectory(directory);
        string initial = Path.Combine(directory, "install-initial");
        Directory.CreateDirectory(initial);

        Write(initial, "bin/server", OldServer, "755");
        Write(initial, "bin/game.dll", "version-1-binary");
        Write(initial, "bin/second.dll", "version-1-second");
        Write(initial, "keep.txt", "same bytes");
        Write(initial, "old.txt", "old-only");
        Write(initial, "player-notes.txt", "mine");

        // The release the initial tree came from (P969 ships this with every
        // bundle), written by the production state writer before the state dir
        // exists in the tree listing.
        var installed = UpdateManifestBuilder.Build(initial, "1.0.0",
            DateTimeOffset.Parse(Stamp, CultureInfo.InvariantCulture));
        UpdateState.WriteInstalled(initial, installed);

        var files = new List<UpdateFileEntry>();
        foreach (var file in definition.Staged)
        {
            byte[] body = Encoding.UTF8.GetBytes(file.Body);
            files.Add(new UpdateFileEntry(file.Path, body.LongLength, Sha(body), file.Mode));
        }
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        var manifest = new UpdateManifest
        {
            Version = "2.0.0",
            GeneratedAtUtc = DateTimeOffset.Parse(Stamp, CultureInfo.InvariantCulture),
            Files = files,
        };
        var byPath = manifest.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);

        string staging = Path.Combine(UpdateState.StateDirectory(initial), "staging");
        foreach (var rel in definition.Install)
        {
            var entry = byPath[rel];
            byte[] body = Encoding.UTF8.GetBytes(definition.Staged.First(f => f.Path == rel).Body);
            string path = Path.Combine(staging, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, body);
            UpdateManifestBuilder.ApplyMode(path, entry.UnixMode);
        }
        if (definition.MissingStaged is { } missing)
            File.Delete(Path.Combine(staging, missing.Replace('/', Path.DirectorySeparatorChar)));

        File.WriteAllBytes(Path.Combine(UpdateState.StateDirectory(initial), "staged-manifest.json"),
            UpdateManifestBuilder.Serialize(manifest));
        UpdateState.WritePending(initial, new UpdatePendingUpdate(
            manifest.Version, definition.Install.ToList(), definition.Obsolete.ToList()));

        if (definition.CorruptJournal)
            File.WriteAllText(Path.Combine(UpdateState.StateDirectory(initial), "apply-journal.json"),
                "{\"version\":");

        File.WriteAllText(Path.Combine(directory, "case.json"), CaseScript(definition));
    }

    /// <summary>The Rust driver's script: the boot sequence and the roots flag.</summary>
    private static string CaseScript(ApplyCaseDef definition)
    {
        var script = new
        {
            runs = definition.Runs.Select(run => new
            {
                separateRoots = run.SeparateRoots,
                step = run.Step,
                ordinal = run.Ordinal,
                fail = run.Fail,
            }).ToArray(),
        };
        return System.Text.Json.JsonSerializer.Serialize(script);
    }

    private static void Write(string root, string rel, string body, string mode = "644")
    {
        string path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, body);
        UpdateManifestBuilder.ApplyMode(path, mode);
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Remove a case directory, detaching the state-root symlinks first
    /// so a recursive delete never walks into the bytes they point at.</summary>
    private static void RemoveCaseDirectory(string directory)
    {
        foreach (var arm in new[] { "app-cs", "app-rs" })
        {
            string link = Path.Combine(directory, arm, "autoupdate");
            if (Directory.Exists(link) && new DirectoryInfo(link).LinkTarget is not null)
                Directory.Delete(link);
        }
        Directory.Delete(directory, recursive: true);
    }

    // ------------------------------------------------------------------- runs

    private static void RunCase(ApplyCaseDef definition, StringBuilder output)
    {
        string directory = Path.Combine(_workspace, definition.Name);
        string armRoot = Path.Combine(directory, "app-cs");
        CopyTree(Path.Combine(directory, "install-initial"), armRoot);
        string stateRoot = UpdateState.StateDirectory(armRoot);
        if (definition.SeparateRoots)
        {
            string real = Path.GetFullPath(Path.Combine(directory, "state-cs"));
            if (Directory.Exists(real)) Directory.Delete(real, recursive: true);
            Directory.Move(stateRoot, real);
            // The link target must be absolute: the workspace argument may be a
            // relative path, and a relative link resolves against its own
            // directory.
            Directory.CreateSymbolicLink(stateRoot, real);
            stateRoot = real;
        }

        for (int run = 0; run < definition.Runs.Length; run++)
        {
            var plan = definition.Runs[run];
            InstallSeam(plan);
            var log = new StringWriter();
            bool crashed = false;
            UpdateApplyOutcome? outcome = null;
            try
            {
                outcome = UpdateApplier.ApplyPendingIfAny(armRoot, log);
            }
            catch (DriverDeath)
            {
                crashed = true;
            }
            ResetSeam();

            output.Append("== case ").Append(definition.Name).Append(" run ").Append(run + 1).Append('\n');
            if (crashed)
                output.Append("crash|").Append(Label(plan.Step!)).Append('#').Append(plan.Ordinal).Append('\n');
            else
                output.Append("outcome|").Append(outcome!.Applied ? "applied" : "failed").Append('|')
                      .Append(outcome.Version ?? "").Append('|').Append(outcome.Detail).Append('\n');
            foreach (var line in log.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
                output.Append("log|").Append(line).Append('\n');

            string server = Path.Combine(armRoot, "bin", "server");
            output.Append("exec|bin/server|").Append(File.Exists(server) ? Sha(File.ReadAllBytes(server)) : "-")
                  .Append('|').Append(File.Exists(server) ? Mode(server) : "-")
                  .Append('|').Append(ExitCode(server)).Append('\n');

            output.Append("pending|").Append(Text(UpdateState.PendingPath(armRoot))).Append('\n');
            output.Append("installed|").Append(Text(UpdateState.InstalledPath(armRoot))).Append('\n');
            output.Append("discarded|").Append(Text(UpdateState.DiscardPath(armRoot))).Append('\n');
            output.Append("journal|").Append(Text(Path.Combine(stateRoot, "apply-journal.json"))).Append('\n');

            foreach (var row in Tree(armRoot, skipState: true))
                output.Append("file|").Append(row).Append('\n');
            foreach (var row in Tree(stateRoot, skipState: false))
                output.Append("state|").Append(row).Append('\n');
        }
    }

    private static string Text(string path)
        => File.Exists(path) ? File.ReadAllText(path) : "-";

    /// <summary>Every file under <paramref name="root"/> (the state subtree of
    /// the application root excluded), `<rel>|<sha>|<mode>|<size>`, sorted.</summary>
    private static IEnumerable<string> Tree(string root, bool skipState)
    {
        if (!Directory.Exists(root)) yield break;
        var rows = new List<(string Rel, string Row)>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (skipState && rel.StartsWith(UpdateFeed.StateDir + "/", StringComparison.Ordinal)) continue;
            // A directory symlink (the separate-roots case) is not a file.
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            byte[] bytes = File.ReadAllBytes(path);
            rows.Add((rel, $"{rel}|{Sha(bytes)}|{Mode(path)}|{bytes.Length}"));
        }
        rows.Sort((a, b) => string.CompareOrdinal(a.Rel, b.Rel));
        foreach (var row in rows) yield return row.Row;
    }

    private static string Mode(string path)
        => OperatingSystem.IsWindows()
            ? "0644"
            : Convert.ToString((int)(File.GetUnixFileMode(path) & (UnixFileMode)0x1FF), 8).PadLeft(4, '0');

    /// <summary>Run the tree's server script as a real child process: 0 means it
    /// is present, intact and executable.</summary>
    private static string ExitCode(string path)
    {
        if (!File.Exists(path)) return "missing";
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process is null) return "spawn-error";
            process.WaitForExit();
            return process.ExitCode.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException
                                       or UnauthorizedAccessException)
        {
            return "spawn-error";
        }
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(source, path);
            string target = Path.Combine(destination, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, overwrite: true);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(target, File.GetUnixFileMode(path));
        }
    }

    // ------------------------------------------------------ the production seam

    private sealed class DriverDeath : Exception;

    private static RunPlan? _plan;
    private static readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal);

    private static readonly Type StepEnum = typeof(UpdateApplier).Assembly
        .GetType("Allegiance.Update.UpdateApplyStep", throwOnError: true)!;

    private static readonly FieldInfo OnStepField = typeof(UpdateApplier).Assembly
        .GetType("Allegiance.Update.UpdateApplyTestSeam", throwOnError: true)!
        .GetField("OnStep", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    /// <summary>Install the production step hook as an
    /// <c>Action&lt;UpdateApplyStep,string&gt;</c> built from a string handler, so
    /// the internal enum never has to be named in this driver.</summary>
    private static void InstallSeam(RunPlan plan)
    {
        _plan = plan;
        Counts.Clear();
        if (plan.Step is null)
        {
            OnStepField.SetValue(null, null);
            return;
        }
        var actionType = typeof(Action<,>).MakeGenericType(StepEnum, typeof(string));
        var step = Expression.Parameter(StepEnum, "step");
        var path = Expression.Parameter(typeof(string), "path");
        var handler = typeof(Program).GetMethod(nameof(HandleStep),
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var body = Expression.Call(handler,
            Expression.Call(Expression.Convert(step, typeof(object)),
                typeof(object).GetMethod(nameof(ToString))!),
            path);
        OnStepField.SetValue(null, Expression.Lambda(actionType, body, step, path).Compile());
    }

    private static void ResetSeam()
    {
        OnStepField.SetValue(null, null);
        _plan = null;
        Counts.Clear();
    }

    private static void HandleStep(string step, string _)
    {
        int count = Counts.TryGetValue(step, out var seen) ? seen + 1 : 1;
        Counts[step] = count;
        if (_plan is not { Step: { } wanted, Ordinal: var ordinal } || !string.Equals(step, wanted, StringComparison.Ordinal)
            || ordinal != count)
            return;
        if (_plan.Fail) throw new IOException($"injected: {Label(step)}#{count}");
        throw new DriverDeath();
    }

    private static string Label(string step) => step switch
    {
        "Verify" => "verify",
        "Backup" => "backup",
        "Mode" => "mode",
        "AfterCopy" => "after-copy",
        "AfterDelete" => "after-delete",
        "BeforeCommit" => "before-commit",
        "AfterInstalled" => "after-installed",
        "AfterCommit" => "after-commit",
        _ => step,
    };
}
