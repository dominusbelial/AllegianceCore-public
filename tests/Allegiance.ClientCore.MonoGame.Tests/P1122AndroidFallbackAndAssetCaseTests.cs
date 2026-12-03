using System.IO;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.ClientCore.Vr;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1122b — the fall-back runs the game flat inside the immersive activity,
/// proven without an Android SDK or a headset. <c>VrActivity</c> is an Android
/// type and cannot be constructed here, so its shape is pinned on the source text
/// exactly as the P1117 guards do; the decision, its wording and its idempotence
/// live in <see cref="VrFallback"/> / <see cref="VrFallbackReporter"/>, which this
/// class exercises directly.
/// </summary>
public class P1122bAndroidFallbackTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string HeadSource(string relative) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "src/Allegiance.ClientCore.Android", relative));

    /// <summary>The text of one method, signature to its matching closing brace.
    /// The activities are Android types, so their bodies are read as source; brace
    /// matching keeps a method's own comments out of an absence assertion.</summary>
    private static string MethodBody(string text, string signature)
    {
        int at = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{signature}' not found");
        int open = text.IndexOf('{', at);
        Assert.True(open > at, $"no body after '{signature}'");
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[open..(i + 1)];
        }
        Assert.Fail($"unbalanced body after '{signature}'");
        return string.Empty;
    }

    [Fact]
    public void A_start_failure_before_the_first_frame_runs_flat_in_this_activity()
    {
        // P1122b option A: OpenXR never took the app, and instead of handing over
        // to the panel the SAME activity/game keeps drawing flat.
        var fallback = new VrFallbackReporter();
        Assert.True(fallback.TryReport(
            sessionStarted: false,
            "xrEnumerateInstanceExtensionProperties failed: ErrorRuntimeUnavailable",
            out string line));

        Assert.Contains("[android] OpenXR", line);
        Assert.Contains("before the first frame", line);
        Assert.Contains("running flat in this activity", line);
        Assert.Contains("ErrorRuntimeUnavailable", line);
        Assert.DoesNotContain("panel", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MainActivity", line);
    }

    [Fact]
    public void A_session_lost_after_frames_were_shown_keeps_running_flat_in_this_activity()
    {
        // P1117 §5 / P1122b: a lost session is not a failed start; the wording says
        // so, and the outcome is the same flat continuation.
        var fallback = new VrFallbackReporter();
        Assert.True(fallback.TryReport(
            sessionStarted: true,
            "the OpenXR session ended (Stopping)",
            out string line));

        Assert.Contains("[android] OpenXR", line);
        Assert.Contains("session lost after it started", line);
        Assert.Contains("running flat in this activity", line);
        Assert.DoesNotContain("panel", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MainActivity", line);
    }

    [Fact]
    public void Repeated_unavailable_reports_are_idempotent()
    {
        var fallback = new VrFallbackReporter();
        Assert.True(fallback.TryReport(false, "first", out string first));
        Assert.NotEmpty(first);

        Assert.False(fallback.TryReport(false, "second", out string second));
        Assert.False(fallback.TryReport(true, "third", out string third));
        Assert.Equal(string.Empty, second);
        Assert.Equal(string.Empty, third);
    }

    [Fact]
    public void The_immersive_activity_runs_flat_and_never_starts_the_panel_or_stops_the_loop()
    {
        string head = HeadSource("VrActivity.cs");
        string fallBack = MethodBody(head, "private void FallBack(string reason)");

        // The decision goes through the model, with the presenter's flag.
        Assert.Contains("TryReport(_presenter?.SessionStarted == true", fallBack);

        // No second activity, no finish, and no loop stop: the game keeps running
        // flat in this activity (one Game per process).
        Assert.DoesNotContain("StartActivity", fallBack);
        Assert.DoesNotContain("MainActivity", fallBack);
        Assert.DoesNotContain("Finish()", fallBack);
        Assert.DoesNotContain("StopGameLoop", fallBack);

        // And nothing tears the in-process skirmish down either: it keeps running.
        Assert.DoesNotContain("NotifyDestroyed", fallBack);
        Assert.DoesNotContain("NotifyPaused", fallBack);

        // The presenter's callback is still wired to it, on the UI thread.
        Assert.Contains("presenter.Unavailable = reason =>", head);
        Assert.Contains("RunOnUiThread(() => FallBack(reason))", head);
    }

    [Fact]
    public void A_loader_failure_still_boots_the_same_game_flat()
    {
        // The P1122 code returned from OnCreate after a presenter-construction
        // failure, leaving no game behind; P1122b logs and keeps booting.
        string onCreate = MethodBody(HeadSource("VrActivity.cs"),
            "protected override void OnCreate(Bundle? savedInstanceState)");
        Assert.DoesNotContain("return;", onCreate);
        Assert.Contains("_game = AndroidGameBoot.Create(this)", onCreate);
        Assert.Contains("if (presenter is not null) _game.AttachVrFrameSink(presenter)", onCreate);
    }

    [Fact]
    public void The_normal_exit_stops_the_loop_before_the_game_is_disposed()
    {
        // StopGameLoop now exists only for OnDestroy (normal exit), and there it
        // still runs before the dispose that triggers AndroidGameActivity's own.
        string head = HeadSource("VrActivity.cs");
        string destroy = MethodBody(head, "protected override void OnDestroy()");
        int stop = destroy.IndexOf("StopGameLoop();", StringComparison.Ordinal);
        int dispose = destroy.IndexOf("_game?.Dispose();", StringComparison.Ordinal);
        Assert.True(stop >= 0 && dispose > stop, "OnDestroy must stop the loop before disposing");

        Assert.Equal(
            new[] { VrFallbackStep.StopGameLoop, VrFallbackStep.DisposeGame },
            VrFallback.Shutdown);

        // MonoGame's own loop exit, not Game.Exit (which only backgrounds Android).
        Assert.Contains("MonoGameAndroidGameView view", head);
        Assert.Contains("view.Stop();", head);
    }

    [Fact]
    public void A_failure_before_the_first_frame_hands_the_flat_pacing_back()
    {
        // Item 1's "confirm it, do not duplicate it": the game's own sink host
        // drops a sink that reports Failed from BeginFrame and restores the pacing
        // it saved at attach, so the flat activity never re-implements this.
        var pacing = new Pacing();
        var host = new VrFrameSinkHost(pacing, _ => { });
        var sink = new PreStartFailureSink();
        host.Attach(sink);
        Assert.False(pacing.FixedTimeStep);
        Assert.Equal(TimeSpan.Zero, pacing.InactiveSleep);

        Assert.Null(host.BeginFrame());

        Assert.False(host.Attached);
        Assert.Equal(1, sink.Disposed);
        Assert.True(pacing.FixedTimeStep);
        Assert.Equal(TimeSpan.FromMilliseconds(20), pacing.InactiveSleep);
    }

    private sealed class Pacing : IVrPacingTarget
    {
        public bool FixedTimeStep { get; set; } = true;
        public TimeSpan InactiveSleep { get; set; } = TimeSpan.FromMilliseconds(20);
        public void DisableVsync() { }
    }

    private sealed class PreStartFailureSink : IVrFrameSink
    {
        public bool Failed { get; private set; }
        public int Disposed { get; private set; }

        public VrStereoFrame? BeginFrame()
        {
            Failed = true;      // what OpenXrPresenter does on a first-frame failure
            return null;
        }

        public void SubmitFrame(int backBufferWidth, int backBufferHeight, VrEyeImages eyes) { }
        public void Dispose() => Disposed++;
    }
}

/// <summary>
/// P1122 — case-blind artwork resolution. Native ran on Windows' case-blind file
/// system, so names like <c>misslebmp</c> (<c>WinTrek/artwork.h</c>) resolve to the
/// tree's <c>Misslebmp.mdl</c>. Both sources consult one lower-cased index; the
/// Android one walks the asset manager's names (<see cref="CaseBlindAssetIndex.BuildTree"/>),
/// the desktop one walks the artwork directory.
/// </summary>
public class P1122CaseBlindAssetTests
{
    private static string TempDir()
    {
        string d = Path.Combine(Path.GetTempPath(), "p1122-assets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void DirectoryAssetSource_prefers_the_exact_name()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "Targetedbmp.mdl"), "upper");
            File.WriteAllText(Path.Combine(dir, "targetedbmp.mdl"), "lower");
            var src = new DirectoryAssetSource(dir);

            Assert.True(src.Exists("Targetedbmp.mdl"));
            Assert.True(src.Exists("targetedbmp.mdl"));
            using (var r = new StreamReader(src.OpenRead("Targetedbmp.mdl"))) Assert.Equal("upper", r.ReadToEnd());
            using (var r = new StreamReader(src.OpenRead("targetedbmp.mdl"))) Assert.Equal("lower", r.ReadToEnd());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void DirectoryAssetSource_resolves_a_case_only_hit()
    {
        string dir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "hdsky"));
            File.WriteAllText(Path.Combine(dir, "Misslebmp.mdl"), "missile");
            File.WriteAllText(Path.Combine(dir, "hdsky", "Stars_Equirect.png"), "sky");
            var src = new DirectoryAssetSource(dir);

            Assert.True(src.Exists("misslebmp.mdl"));
            Assert.True(src.Exists("MISSLEBMP.MDL"));
            using (var r = new StreamReader(src.OpenRead("misslebmp.mdl"))) Assert.Equal("missile", r.ReadToEnd());
            Assert.True(src.Exists("HDSKY/stars_equirect.png"));
            using (var r = new StreamReader(src.OpenRead("hdsky/stars_equirect.png"))) Assert.Equal("sky", r.ReadToEnd());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void DirectoryAssetSource_reports_a_miss_and_never_guesses_an_ambiguous_name()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "Ambig.mdl"), "one");
            File.WriteAllText(Path.Combine(dir, "aMBig.mdl"), "two");
            var log = new List<string>();
            var src = new DirectoryAssetSource(dir, log.Add);

            // Neither spelling was asked for exactly, and two files fold together:
            // that is an ambiguity, so nothing resolves and the log says why.
            Assert.False(src.Exists("ambig.mdl"));
            Assert.Throws<FileNotFoundException>(() => src.OpenRead("ambig.mdl"));
            Assert.Contains(log, line => line.Contains("ambiguous", StringComparison.Ordinal)
                && line.Contains("Ambig.mdl", StringComparison.Ordinal)
                && line.Contains("aMBig.mdl", StringComparison.Ordinal));

            // A plain miss says nothing (it is not ambiguous) and still throws.
            Assert.False(src.Exists("nosuchfile.mdl"));
            Assert.Throws<FileNotFoundException>(() => src.OpenRead("nosuchfile.mdl"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void DirectoryAssetSource_names_the_real_spelling_of_a_case_only_match()
    {
        // Reporting callers (HangarArt.ResolvePath, docs, logs) get the artwork's
        // real name, never the requested casing (P1122).
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "BtnQuitbmp.mdl"), "quit");
            var src = new DirectoryAssetSource(dir);

            Assert.Equal("BtnQuitbmp.mdl", src.ResolveName("btnquitbmp.mdl"));
            Assert.Equal("BtnQuitbmp.mdl", src.ResolveName("BtnQuitbmp.mdl"));
            Assert.Null(src.ResolveName("nosuchfile.mdl"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void DirectoryAssetSource_resolves_a_case_only_directory_for_enumeration()
    {
        string dir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "SubDir"));
            File.WriteAllText(Path.Combine(dir, "SubDir", "B.mdl"), "b");
            var src = new DirectoryAssetSource(dir);

            Assert.Contains("SubDir/B.mdl", src.Enumerate("subdir"));
            Assert.Contains("SubDir/B.mdl", src.Enumerate("SUBDIR"));
            Assert.Equal(["SubDir/B.mdl"], src.Enumerate("subdir").ToArray());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void The_android_asset_managers_name_walk_indexes_files_and_directories()
    {
        // AndroidAssetSource cannot be constructed without a Java AssetManager, so
        // its index construction runs here over an in-memory APK-shaped tree:
        // AssetManager.List returns files AND directories, and the directory
        // predicate tells them apart (the walk never opens a file). This is the
        // code AndroidAssetSource delegates to.
        var files = new HashSet<string>(StringComparer.Ordinal)
        {
            "Targetedbmp.mdl",
            "Misslebmp.mdl",
            "hdsky/stars/stars_equirect.png",
            "hdsky/other/ping.png",
        };
        var directories = new HashSet<string>(StringComparer.Ordinal) { "hdsky", "hdsky/stars", "hdsky/other" };

        var index = CaseBlindAssetIndex.BuildTree(
            relativeDirectory =>
            {
                // Children of this directory, from the fake tree.
                string prefix = relativeDirectory.Length == 0 ? "" : relativeDirectory + "/";
                return files.Concat(directories)
                    .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
                    .Where(name => !name[prefix.Length..].Contains('/'))
                    .Select(name => name[prefix.Length..])
                    .ToArray();
            },
            relativePath => directories.Contains(relativePath));

        Assert.True(index.TryResolve("misslebmp.mdl", out string? resolved, out string? ambiguity));
        Assert.Null(ambiguity);
        Assert.Equal("Misslebmp.mdl", resolved);
        Assert.True(index.TryResolve("HDSKY/STARS/stars_equirect.png", out resolved, out ambiguity));
        Assert.Equal("hdsky/stars/stars_equirect.png", resolved);
        Assert.True(index.TryResolveDirectory("HDSKY", out resolved, out ambiguity));
        Assert.Equal("hdsky", resolved);
        Assert.False(index.TryResolve("nosuchfile.mdl", out resolved, out ambiguity));
        Assert.Null(ambiguity);
    }

    [Fact]
    public void The_asset_managers_name_walk_reports_an_ambiguous_fold()
    {
        // Two packed names folding together: the lookup resolves nothing and says
        // which spellings collided (the same rule the desktop source proves above;
        // this is the Android walk's index).
        var files = new[] { "Ambig.mdl", "aMBig.mdl" };
        var index = CaseBlindAssetIndex.BuildTree(
            relativeDirectory => relativeDirectory.Length == 0 ? files : Array.Empty<string>(),
            _ => false);

        Assert.False(index.TryResolve("ambig.mdl", out string? resolved, out string? ambiguity));
        Assert.Null(resolved);
        Assert.NotNull(ambiguity);
        Assert.Contains("Ambig.mdl", ambiguity!);
        Assert.Contains("aMBig.mdl", ambiguity!);
    }

    [Fact]
    public void The_packed_name_set_resolves_the_three_case_only_art_names()
    {
        // The APK packs exactly packaging/artwork-manifest.txt (P1119), so its name
        // set is the manifest's: the client asks lowercase (native's Windows-era
        // spelling) and the pack carries the corpus spelling.
        string root = RepoRoot();
        var names = File.ReadAllLines(Path.Combine(root, "packaging", "artwork-manifest.txt"))
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToArray();
        var index = CaseBlindAssetIndex.Build(names);

        Assert.True(index.TryResolve("misslebmp.mdl", out string? missile, out _));
        Assert.Equal("Misslebmp.mdl", missile);
        Assert.True(index.TryResolve("stationbmp.mdl", out string? station, out _));
        Assert.Equal("Stationbmp.mdl", station);
        Assert.True(index.TryResolve("targetedbmp.mdl", out string? targeted, out _));
        Assert.Equal("Targetedbmp.mdl", targeted);

        // No two manifest entries fold together (the packed set is unambiguous).
        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
