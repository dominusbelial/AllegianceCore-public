// MA039 — record a real skirmish in the real client window and watch it again, with real X key and mouse events.
//
//   DISPLAY=:N ma039-recording-proof <output dir> [--size 1920x1080] [--style Classic|Modern] [--seconds 60]
//   DISPLAY=:N ma039-recording-proof <output dir> --cost        frame time and allocation, recorder on and off in turn
//   DISPLAY=:N ma039-recording-proof <output dir> --older       MA039B: list and play the files of another version
//
// Everything lives below the output directory: settings, recordings and pictures. Run it from the repository root.
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Model;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

string output = Path.GetFullPath(args[0]);
string Option(string name, string fallback) => Array.IndexOf(args, name) is >= 0 and var i ? args[i + 1] : fallback;
var size = Option("--size", "1920x1080").Split('x').Select(int.Parse).ToArray();
bool cost = args.Contains("--cost"), older = args.Contains("--older");
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent))
    Directory.CreateSymbolicLink(localContent, Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content"));
// Nothing here may touch the real profile: some settings only follow the config directory.
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(output, "config"));
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(output, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(output, "hud.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(output, "graphics.json"));
new HudSettings { Style = Enum.Parse<HudStyle>(Option("--style", "Classic")), ControlHintSeen = true }.Save(Path.Combine(output, "hud.json"));
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "Pilot", Lobby = "http://127.0.0.1:1" }.Save();
Directory.CreateDirectory(Path.Combine(output, "config"));
KeyBindingStore.Instance.Map.ResetToDefaults();

var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = false, LaunchHull = "" };
using var game = new Game1(new Game1.LaunchOptions
{
    PlayerName = "Pilot", LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = size[0], WindowHeight = size[1], AutoProof = plan,
});
game.Content.RootDirectory = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
using var x = new XInput(Environment.GetEnvironmentVariable("DISPLAY") ?? throw new InvalidOperationException("DISPLAY"));
var proof = new Proof(game, plan, x, output, cost, older, float.Parse(Option("--seconds", "60"), CultureInfo.InvariantCulture));
game.Components.Add(proof);
game.Run();
Console.WriteLine(proof.Failures == 0 ? "MA039_PASS" : $"MA039_FAIL {proof.Failures}");
return proof.Failures == 0 ? 0 : 1;

internal sealed class Proof(Game1 game, AutoProofPlan plan, XInput x, string output, bool cost, bool older, float seconds) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const byte Enter = 36, Escape = 9, Space = 65, F = 41, V = 55;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator? _script;
    private double _until;
    private string? _step;
    public int Failures { get; private set; }

    private T? Get<T>(string name) => (T?)(typeof(Game1).GetProperty(name, Hidden) is { } p ? p.GetValue(game) : Field(name).GetValue(game));
    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private void Set(string name, object? value) => Field(name).SetValue(game, value);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);
    private string State => Get<object>("_state")!.ToString()!;
    private string View => Get<object>("_introView")!.ToString()!;
    private ConnectionSession Session => Get<ConnectionSession>("_session")!;

    private void Check(bool good, string what)
    {
        Console.WriteLine((good ? "MA039 ok   " : "MA039 FAIL ") + what);
        if (!good) Failures++;
    }

    public override void Update(GameTime gameTime)
    {
        double now = _watch.Elapsed.TotalSeconds;
        if (now > 900) { Check(false, "timeout in " + _step); game.Exit(); return; }
        if (now < _until) return;
        _script ??= cost ? Cost() : older ? Older() : Script();
        if (!_script.MoveNext()) { game.Exit(); return; }
        _until = _watch.Elapsed.TotalSeconds + Convert.ToDouble(_script.Current, CultureInfo.InvariantCulture);
    }

    private IEnumerable Shot(string name)
    {
        Set("_autoshotDir", output); Set("_autoShotName", name); Set("_autoShotScheduled", true);
        while (Get<bool>("_autoShotScheduled")) yield return 0;
        using var picture = Texture2D.FromFile(GraphicsDevice, Path.Combine(output, name + ".png"));
        using var file = File.Create(Path.Combine(output, name + ".jpg"));   // small enough for the report
        picture.SaveAsJpeg(file, picture.Width, picture.Height);
    }
    private IEnumerable Press(byte key) { x.Key(key, true); yield return .25; x.Key(key, false); yield return .25; }
    private IEnumerable Click(float px, float py)
    {
        x.Move(px, py); yield return .25; x.Button(1, true); yield return .25; x.Button(1, false); yield return .25;
    }

    private IEnumerable Fly(double length)
    {
        Call("BeginSkirmish", new SkirmishOptions { Size = SkirmishSize.Small, Seed = 39, StartCountdownSeconds = 5, TechMode = "unlocked",
            StartAsSpectator = false, Goals = new MissionGoals { GameLengthSeconds = (float)length } }, "Pilot");
        _step = "hangar";
        while (State != "Flying" || !Get<bool>("_dockedActive")) yield return .2;
    }

    private IEnumerator Script()
    {
        yield return 3;
        // An explicit lobby address (it keeps this off the public lobby) starts the client in the lobby browser.
        Set("_state", Enum.Parse(Field("_state").FieldType, "Intro"));
        Set("_introView", Enum.Parse(Field("_introView").FieldType, "Main"));
        yield return 1;
        foreach (var s in Shot("1-menu")) yield return s;
        Call("ToggleRecordMatches");
        Check(IntroPreferences.Load().RecordMatches, "the option is saved in the player's settings");
        // The options page.
        Set("_introIndex", 4); Call("ActivateIntroMain");
        var options = Get<OptionsMenuModel>("_optionsMenu")!;
        options.Row0 = 2; options.Activate((OptionsMenuModel.OptionsState)Call("CurrentOptionsState")!);
        options.Row0 = 8;
        yield return .5;
        foreach (var s in Shot("2-options")) yield return s;
        Set("_introView", Enum.Parse(Field("_introView").FieldType, "Main"));

        foreach (var s in Fly(seconds)) yield return s;
        _step = "recording";
        while (Get<MatchRecorder>("_matchRecorder")?.State != MatchRecorderState.Recording) yield return .1;
        Call("DismissBriefing");
        yield return 1;
        foreach (var s in Shot("3-recording-hangar")) yield return s;
        plan.AutoLaunchRequested = true;
        _step = "launch";
        while (Get<bool>("_dockedActive")) yield return .1;
        yield return 6;
        Call("DismissBriefing");
        foreach (var s in Shot("4-recording-flight")) yield return s;
        _step = "match end";
        while (Session.World.GameOverResult is null) yield return .1;
        yield return 3;
        string first = Get<MatchRecorder>("_matchRecorder")!.LastFile!;
        yield return 1;
        Call("StopSkirmish");
        yield return 2;
        Check(Get<MatchRecorder>("_matchRecorder") is null, "the recorder ended with the match");
        string folder = Path.GetDirectoryName(first)!;
        // Beside it: an old build's file, a cut one and a foreign one.
        var bytes = File.ReadAllBytes(first);
        File.WriteAllBytes(Path.Combine(folder, "cut.alrec"), bytes[..(bytes.Length / 2)]);
        File.WriteAllText(Path.Combine(folder, "holiday-photo.alrec"), "not a recording");

        // The list, reached and used with real input.
        _step = "list";
        var entries = Get<IntroEntry[]>("IntroEntries")!;
        Set("_introView", Enum.Parse(Field("_introView").FieldType, "Main"));
        Set("_introIndex", Array.FindIndex(entries, e => e.Command == IntroCommand.WatchRecording));
        foreach (var s in Press(Enter)) yield return s;
        yield return 1;
        Check(View == "Recordings", "Enter on the menu row opens the list");
        var list = Get<RecordingsScreenModel>("_recordings")!;
        Check(list.Entries.Count(e => e.Problem is null) >= 1 && list.Entries.Count(e => e.Problem is not null) == 2, $"{list.Entries.Count} files listed, 2 with a reason");
        float w = GraphicsDevice.Viewport.Width, h = GraphicsDevice.Viewport.Height;
        int bad = list.Entries.ToList().FindIndex(e => e.Path.EndsWith("cut.alrec"));
        IntroRect Row(int index) => RecordingsScreenModel.Band(index - list.Window(h).First, w);
        foreach (var s in Click(Row(bad).CenterX, Row(bad).CenterY)) yield return s;
        yield return .5;
        Check(list.Selected == bad && list.Message.StartsWith("This recording is cut short") && View == "Recordings", "a click on the cut file is refused: " + list.Message);
        foreach (var s in Shot("5-list")) yield return s;
        int good = list.Entries.ToList().FindIndex(e => e.Path == first);
        foreach (var s in Click(Row(good).CenterX, Row(good).CenterY)) yield return s;
        _step = "opening";
        while (!Get<bool>("Rewatching")) yield return .1;

        // Playback.
        _step = "playback";
        var controls = Get<RewatchControls>("_rewatchControls")!;
        double At() => Get<double>("_rewatchMicroseconds") / 1e6;
        double length = Get<MatchReplay>("_rewatch")!.DurationMicroseconds / 1e6;
        double a = At(), clock = _watch.Elapsed.TotalSeconds;
        yield return 3;
        double rate = (At() - a) / (_watch.Elapsed.TotalSeconds - clock);
        Check(rate is > .8 and < 1.2, $"normal speed plays {rate:0.00} s a second");
        _step = "the pilot in flight";
        while (Get<bool>("_rewatchDocked")) { if (At() > length - 5) break; yield return .05; }
        var poses = new HashSet<object>();
        clock = _watch.Elapsed.TotalSeconds;
        while (_watch.Elapsed.TotalSeconds < clock + 5)
        {
            if (Session.World.Ships.GetValueOrDefault(Session.World.MyShipId ?? -1)?.Latest is { } pose) poses.Add(pose);
            yield return 0;
        }
        Console.WriteLine($"MA039 own ship: {poses.Count / 5d:0.0} positions a second in the stream");
        foreach (var s in Shot("6-own-view")) yield return s;
        foreach (var s in Press(V)) yield return s;
        Check(controls.Director, "V switches to the director");
        yield return 2;
        foreach (var s in Shot("7-director")) yield return s;
        foreach (var s in Press(Space)) yield return s;
        a = At();
        var before = Picture();
        yield return 1;
        Check(controls.Paused && At() == a, "SPACE pauses");
        Check(before.AsSpan().SequenceEqual(Picture()), "a paused picture stands still");
        foreach (var s in Shot("8-paused")) yield return s;
        var pause = RewatchControls.Rect(RewatchButton.Pause, w);
        foreach (var s in Click(pause.CenterX, pause.CenterY)) yield return s;
        Check(!controls.Paused, "a click on the button plays on");
        foreach (var s in Press(F)) yield return s;
        foreach (var s in Press(F)) yield return s;
        a = At(); clock = _watch.Elapsed.TotalSeconds;
        yield return 2;
        rate = (At() - a) / (_watch.Elapsed.TotalSeconds - clock);
        Check(controls.Speed == 4 && (rate is > 3.2 and < 4.8 || At() >= length), $"4x plays {rate:0.00} s a second");
        _step = "the end";
        while (!Get<MatchReplay>("_rewatch")!.Finished) yield return .1;
        yield return 1;
        Check(Session.World.GameOverResult is not null, "the result is on screen at the end");
        foreach (var s in Shot("9-end")) yield return s;
        foreach (var s in Press(Escape)) yield return s;
        yield return .5;
        Check(!Get<bool>("Rewatching") && State == "Intro" && View == "Recordings", "ESC returns to the list");
        foreach (var s in Press(Escape)) yield return s;
        Check(View == "Main", "ESC returns to the menu");

        // Playing for real still works afterwards, and with the option off there is no recorder.
        Call("ToggleRecordMatches");
        int files = Directory.GetFiles(folder).Length;
        foreach (var s in Fly(600)) yield return s;
        Check(Get<bool>("_ownShipPrediction"), "own-ship prediction is back");
        yield return 4;
        Check(Get<MatchRecorder>("_matchRecorder") is null && Session.Recording is null && Directory.GetFiles(folder).Length == files, "off: no recorder and no file");
        foreach (var s in Shot("10-off-hangar")) yield return s;
        Call("StopSkirmish");
        yield return 2;
    }

    /// <summary>MA039B — the committed recordings of version 1.2.3, one per file format, and two that must be refused.</summary>
    private IEnumerator Older()
    {
        yield return 3;
        const string fixtures = "tests/Allegiance.ClientCore.Tests/Fixtures/recordings/";
        string folder = Directory.CreateDirectory(Path.Combine(output, "recordings")).FullName;
        File.Copy(fixtures + "ma039-format1.alrec", Path.Combine(folder, "format1.alrec"), true);
        File.Copy(fixtures + "ma039b-format2.alrec", Path.Combine(folder, "format2.alrec"), true);
        var bytes = File.ReadAllBytes(fixtures + "ma039b-format2.alrec");
        var head = MatchRecordingHeader.Read(new MemoryStream(bytes), play: false);
        void Variant(string name, MatchRecordingHeader with) => File.WriteAllBytes(Path.Combine(folder, name), [.. with.Encode(), .. bytes[MatchRecordingHeader.Size..]]);
        string mine = (string)typeof(Game1).GetField("InstalledClientVersion", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        Variant("own.alrec", head with { GameVersion = mine });
        Variant("newer.alrec", head with { GameVersion = "9.0.0", Layouts = new Dictionary<ushort, byte> { [Allegiance.Core.Wire.SetCluster.Fmid] = 2 } });
        Variant("othercore.alrec", head with { CoreContent = 1 });

        Set("_state", Enum.Parse(Field("_state").FieldType, "Intro"));
        Set("_introView", Enum.Parse(Field("_introView").FieldType, "Main"));
        // The client has just played with another core; the recording must bring its own.
        var strange = (StaticCore?)Call("ResolveAssetMissionCore", "PCore002") ?? throw new FileNotFoundException("PCore002");
        Call("UseMissionCore", strange);
        Set("_introIndex", Array.FindIndex(Get<IntroEntry[]>("IntroEntries")!, e => e.Command == IntroCommand.WatchRecording));
        foreach (var s in Press(Enter)) yield return s;
        yield return 1;
        var list = Get<RecordingsScreenModel>("_recordings")!;
        Check(View == "Recordings" && list.Entries.Count == 5, $"{list.Entries.Count} files listed");
        float w = GraphicsDevice.Viewport.Width, h = GraphicsDevice.Viewport.Height;
        int Index(string name) => list.Entries.ToList().FindIndex(e => e.Path.EndsWith(name, StringComparison.Ordinal));
        IntroRect Row(string name) => RecordingsScreenModel.Band(Index(name) - list.Window(h).First, w);
        x.Move(Row("format1.alrec").CenterX, Row("format1.alrec").CenterY);
        yield return .5;
        Check(list.Selected == Index("format1.alrec") && RecordingsScreenModel.VersionNote(list.Entries[list.Selected]) == "Made by version 1.2.3; may look different.", "the note on a recording of another version");
        Check(list.Entries[Index("own.alrec")].OtherVersion is null, "no note on this version's own file");
        foreach (var s in Shot("1-list-note")) yield return s;
        foreach (var (name, words) in new[] { ("newer.alrec", "Update the game to watch"), ("othercore.alrec", "another version of the game data") })
        {
            foreach (var s in Click(Row(name).CenterX, Row(name).CenterY)) yield return s;
            yield return 1;
            Check(!Get<bool>("Rewatching") && View == "Recordings" && list.Message.Contains(words, StringComparison.Ordinal), "refused: " + list.Message);
            foreach (var s in Shot("2-refused-" + name[..^6])) yield return s;
        }
        foreach (string name in new[] { "format2", "format1" })
        {
            foreach (var s in Click(Row(name + ".alrec").CenterX, Row(name + ".alrec").CenterY)) yield return s;
            _step = "opening " + name;
            while (!Get<bool>("Rewatching")) yield return .1;
            var replay = Get<MatchReplay>("_rewatch")!;
            Check(replay.Header.GameVersion == "1.2.3" && replay.Header.Format == (name == "format1" ? 1 : 2), $"playing format {replay.Header.Format} of version {replay.Header.GameVersion}");
            Check(!ReferenceEquals(Get<StaticCore>("_missionCatalogCore"), strange), "drawn with the core of the recording");
            _step = "flight in " + name;
            while (Get<double>("_rewatchMicroseconds") < 15e6 || Get<bool>("_rewatchDocked")) yield return .1;
            foreach (var s in Shot("3-" + name + "-own-view")) yield return s;
            foreach (var s in Press(V)) yield return s;
            yield return 2;
            foreach (var s in Shot("4-" + name + "-director")) yield return s;
            foreach (var s in Press(F)) yield return s;
            foreach (var s in Press(F)) yield return s;
            _step = "the end of " + name;
            while (Get<MatchReplay>("_rewatch") is { Finished: false }) yield return .1;
            yield return 1;
            Check(Get<bool>("Rewatching") && Session.World.GameOverResult is not null && Session.MalformedMessageCount == 0, "played to the end with its result");
            foreach (var s in Shot("5-" + name + "-end")) yield return s;
            foreach (var s in Press(Escape)) yield return s;
            yield return 1;
            Check(View == "Recordings", "ESC returns to the list");
        }
    }

    private Color[] Picture()
    {
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        return pixels;
    }

    /// <summary>One match, the recorder detached and attached in turn for five seconds each, so both arms see the
    /// same battle, machine load and warm-up.</summary>
    private IEnumerator Cost()
    {
        yield return 3;
        Set("_state", Enum.Parse(Field("_state").FieldType, "Intro"));
        Call("ToggleRecordMatches");
        foreach (var s in Fly(3600)) yield return s;
        plan.AutoLaunchRequested = true;
        while (Get<bool>("_dockedActive") || Get<MatchRecorder>("_matchRecorder")?.State != MatchRecorderState.Recording) yield return .1;
        yield return 20;
        var recorder = Get<MatchRecorder>("_matchRecorder")!;
        var frames = new[] { new List<double>(), new List<double>() };
        var allocated = new double[2];
        var time = new double[2];
        for (int round = 0; round < 40; round++)
        {
            int arm = round % 2 ^ (round / 2 % 2);   // off on on off
            Session.Recording = arm == 1 ? recorder : null;
            yield return .5;                          // let the last block of the other arm be written
            long bytes = GC.GetTotalAllocatedBytes(), start = Stopwatch.GetTimestamp(), last = start;
            while (Stopwatch.GetElapsedTime(start).TotalSeconds < 5)
            {
                yield return 0;
                long now = Stopwatch.GetTimestamp();
                frames[arm].Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
            }
            allocated[arm] += GC.GetTotalAllocatedBytes() - bytes;
            time[arm] += Stopwatch.GetElapsedTime(start).TotalSeconds;
        }
        for (int arm = 0; arm < 2; arm++)
        {
            var f = frames[arm];
            f.Sort();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"MA039 cost {(arm == 1 ? "on " : "off")}: frames {f.Count} mean {f.Average():0.000} p50 {f[f.Count / 2]:0.000} p95 {f[f.Count * 95 / 100]:0.000} p99 {f[f.Count * 99 / 100]:0.000} ms; allocated {allocated[arm] / time[arm] / 1e6:0.000} MB/s"));
        }
        Check(recorder.State == MatchRecorderState.Recording, "still recording");
        Call("StopSkirmish");
        yield return 2;
    }
}
