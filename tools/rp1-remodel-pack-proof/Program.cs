// RP1 — the remodel download, measured and photographed. Nothing leaves this machine: the packs are made up and the server is 127.0.0.1.
//   --bench <scratch> [MB]     a made-up pack from a local server: time, highest memory, disk
//   --shots <out> --width 1280 --height 720      every state of the menu in the Classic and the Modern style (states are set by hand)
//   --play <out>               the real thing with real clicks: offer, download, pause, a match, restart needed; run it twice for the restart
// The two last ones need ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json and a screen (xvfb-run).
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.SinglePlayer;
using Allegiance.Update.Remodel;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : fallback;
if (args is ["--serve", var web, var portText])
{
    Bench.Serve(web, int.Parse(portText), () => 0);
    Console.In.ReadToEnd();   // ends with its parent
    return 0;
}
if (args.Contains("--bench")) return Bench.Run(Path.GetFullPath(Arg("--bench", "")), args.Length > 2 ? int.Parse(args[2]) : 300);

if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
string scratch = Path.GetDirectoryName(Path.GetFullPath(profile))!;
bool play = args.Contains("--play");
string output = Path.GetFullPath(Arg(play ? "--play" : "--shots", ""));
Directory.CreateDirectory(output);
if (!File.Exists(profile)) new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "RP1Pilot", Skirmish = SkirmishPrefs.From(new SkirmishOptions()) }.Save();

string keys = Path.Combine(scratch, "public.pem"), site = Path.Combine(scratch, "web");
bool again = File.Exists(keys);
if (play && !again)
{
    var (secret, open) = Bench.Keys();
    string standard = Path.Combine(scratch, "made-up"), full = Path.Combine(scratch, "made-up-full");
    Bench.MakePack(standard, 24_000_000, 30);
    Bench.MakePack(full, 60_000_000, 40);
    foreach (var (kind, folder) in new[] { (RemodelPackKind.Standard, standard), (RemodelPackKind.Full, full) })
        RemodelPackBuilder.Build(new() { Folder = folder, Output = site, Kind = kind, Version = "1.0.0", PrivateKeyPem = secret, PartLimit = 9_000_000, Quality = 4 });
    File.WriteAllText(keys, open);
}
long speed = 1_500_000;
using var server = play ? Bench.Serve(site, 38918, () => speed) : null;

string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
int width = int.Parse(Arg("--width", "1280")), height = int.Parse(Arg("--height", "720"));
using var game = new Game1(new Game1.LaunchOptions
{
    Intro = true, PlayerName = "RP1Pilot", WindowWidth = width, WindowHeight = height,
    // Port 9 has no server here: the pictures' states are set by hand.
    RemodelPackSource = () => RemodelPackSource.ForLocalProof(play ? "http://127.0.0.1:38918/" : "http://127.0.0.1:9/"),
    RemodelPackKey = play ? File.ReadAllText(keys) : Bench.Keys().Public,
});
game.Content.RootDirectory = content;
var proof = new Proof(game, output, $"{width}x{height}", !play ? 0 : again ? 2 : 1, value => speed = value);
game.Components.Add(proof);
game.Run();
return proof.Finished ? 0 : 1;

sealed class Proof(Game1 game, string output, string size, int part, Action<long> setSpeed) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator<Func<bool>>? _script;
    private double _since;
    private string _skin = HudSkinIds.Classic;
    private string? _shot;
    public bool Finished { get; private set; }

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private void Set(string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private object? Call(string method, params object?[] with) => typeof(Game1).GetMethod(method, Hidden)!.Invoke(game, with);
    private string State => Get<object>("_state").ToString()!;
    private string View => Get<object>("_introView").ToString()!;
    private void Go(string view) { var field = typeof(Game1).GetField("_introView", Hidden)!; field.SetValue(game, Enum.Parse(field.FieldType, view)); }
    private RemodelPackService Service => Get<RemodelPackService>("_remodels");
    private RemodelStatus Status
    {
        get => Service.Status;
        set => typeof(RemodelPackService).GetField("_status", Hidden)!.SetValue(Service, value);
    }
    private RemodelPackScreenModel Screen => Get<RemodelPackScreenModel>("_remodelScreen");
    private void Check(bool good, string what) { if (!good) throw new InvalidOperationException("RP1 proof: " + what); Console.WriteLine("[rp1-proof] ok: " + what); }

    public override void Update(GameTime gameTime)
    {
        _script ??= (part == 0 ? Pictures() : part == 1 ? Play() : Restarted()).GetEnumerator();
        if (_watch.Elapsed.TotalSeconds - _since > 90) throw new TimeoutException($"RP1 proof stuck in {State}/{View}: {Status}");
        if (_script.Current is { } ready && !ready()) return;
        _since = _watch.Elapsed.TotalSeconds;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    private Func<bool> After(double seconds)
    {
        double until = _watch.Elapsed.TotalSeconds + seconds;
        return () => _watch.Elapsed.TotalSeconds >= until;
    }

    /// <summary>Two drawn frames, however slow a frame is here.</summary>
    private Func<bool> Frames(int count = 2)
    {
        long from = _drawn;
        return () => _drawn >= from + count;
    }
    private long _drawn;

    private IEnumerable<Func<bool>> Press(params Keys[] keys)
    {
        foreach (var key in keys)
        {
            Set("_introProofKeys", new[] { key }); yield return Frames();
            Set("_introProofKeys", Array.Empty<Keys>()); yield return Frames();
        }
    }

    private IEnumerable<Func<bool>> Click(IntroRect at)
    {
        MouseState Mouse(ButtonState left) => new((int)at.CenterX, (int)at.CenterY, 0, left, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        Set("_quickPlayMouse", Mouse(ButtonState.Released)); yield return Frames();
        Set("_quickPlayMouse", Mouse(ButtonState.Pressed)); yield return Frames();
        Set("_quickPlayMouse", Mouse(ButtonState.Released)); yield return Frames();
        Set("_quickPlayMouse", null);
    }

    private void Skin(string id)
    {
        _skin = id;
        Get<HudSettings>("_hudSettings").Style = id == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
        Get<ScreenSkinRegistry>("_screenSkins").Publish(id, id == HudSkinIds.Jet);
    }

    private IEnumerable<Func<bool>> Shot(string name)
    {
        yield return Frames();
        Skin(_skin);   // a style change republishes the chrome on its own frame: ask again after it
        yield return Frames();
        if (Get<ScreenSkinRegistry>("_screenSkins").Active.Id != _skin) throw new InvalidOperationException($"{name}: the {_skin} chrome is not active");
        _shot = Path.Combine(output, $"{name}_{_skin}_{size}.jpg");
        yield return () => _shot is null;
    }

    private IEnumerable<Func<bool>> Both(string name, bool jet = false)
    {
        foreach (string style in jet ? new[] { HudSkinIds.Classic, HudSkinIds.Modern, HudSkinIds.Jet } : [HudSkinIds.Classic, HudSkinIds.Modern])
        {
            Skin(style);
            foreach (var w in Shot(name)) yield return w;
        }
        Skin(HudSkinIds.Classic);
        Console.WriteLine($"[rp1-proof] {name} state={State} view={View} {RemodelPackScreenModel.Short(Status)}");
    }

    public override void Draw(GameTime gameTime)
    {
        _drawn++;
        if (_shot is not { } path) return;
        _shot = null;
        if (Get<bool>("_graphicsSettingsVisible")) Call("DrawGpuBudgetOverlay");   // the game draws the panel after its components
        int w = GraphicsDevice.PresentationParameters.BackBufferWidth, h = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        AddToSheet(pixels, w, h);
        using var picture = new Texture2D(GraphicsDevice, w, h);
        picture.SetData(pixels);
        using var file = File.Create(path);
        picture.SaveAsJpeg(file, w, h);
    }

    // Six pictures on one sheet, so that a person can look through all of them; of a large window only the middle.
    private const int TileW = 1280, TileH = 720;
    private readonly Color[] _sheet = new Color[TileW * 2 * TileH * 3];
    private int _onSheet, _sheets;
    private void AddToSheet(Color[] pixels, int w, int h)
    {
        int left = (w - TileW) / 2, top = Math.Min(h - TileH, h * 13 / 100), tile = _onSheet++;
        if (h <= TileH) top = 0;
        for (int y = 0; y < TileH; y++)
            Array.Copy(pixels, (top + y) * w + left, _sheet, (tile / 2 * TileH + y) * TileW * 2 + tile % 2 * TileW, TileW);
        if (_onSheet == 6) SaveSheet();
    }

    private void SaveSheet()
    {
        if (_onSheet == 0) return;
        using var picture = new Texture2D(GraphicsDevice, TileW * 2, TileH * 3);
        picture.SetData(_sheet);
        using var file = File.Create(Path.Combine(output, $"sheet-{size}-{++_sheets:00}.jpg"));
        picture.SaveAsJpeg(file, picture.Width, picture.Height);
        Array.Clear(_sheet);
        _onSheet = 0;
    }

    private static RemodelPackManifest Pack(string kind, string version, long packed, long unpacked, int parts) => new()
    {
        Format = RemodelPackFormat.Format, Name = "Remodelled ships", Version = version, Kind = kind, UnpackedBytes = unpacked, FileCount = 1500,
        Index = new("x", 1, ""), Parts = [.. Enumerable.Range(0, parts).Select(_ => new RemodelPackPart("x", packed / parts, "", unpacked / parts))],
    };

    private IEnumerable<Func<bool>> Pictures()
    {
        yield return () => State == "Intro" && Status.Look == RemodelLook.Unreachable;
        yield return After(1);
        var offers = new RemodelStatus
        {
            Look = RemodelLook.Published, Standard = Pack("standard", "1.0.0", 1_890_000_000, 4_100_000_000, 1), Full = Pack("full", "1.0.0", 5_700_000_000, 12_000_000_000, 4),
        };
        var full = offers with { Kind = RemodelPackKind.Full, Version = "1.0.0", Total = 5_700_000_000, Done = 2_310_000_000, Part = 2, Parts = 4, Phase = RemodelPhase.Downloading, SecondsLeft = 760 };
        var installed = offers with { Installed = new("standard-1.0.0-00000000", "standard", "Remodelled ships", "1.0.0", null, true) };
        float w = game.GraphicsDevice.Viewport.Width, h = game.GraphicsDevice.Viewport.Height;
        var none = offers with { Look = RemodelLook.NotPublished, Standard = null, Full = null };

        // The main menu.
        Status = none;
        foreach (var x in Both("menu-0-not-published")) yield return x;
        Status = offers;
        foreach (var x in Both("menu-1-offer", jet: true)) yield return x;
        foreach (var x in Press(Keys.Down, Keys.Down, Keys.Right, Keys.Right)) yield return x;
        Check(Get<int>("_remodelFocus") == 1, "RIGHT twice stands on the offer");
        foreach (var x in Both("menu-2-offer-chosen")) yield return x;
        foreach (var x in Press(Keys.Right)) yield return x;
        Check(Get<int>("_remodelFocus") == 2, "RIGHT again stands on \"Don't show again\"");
        foreach (var x in Press(Keys.Down)) yield return x;
        Check(Get<int>("_remodelFocus") == 0 && !Get<bool>("_quickPlayFocused"), "DOWN returns to the column");
        Status = full;
        foreach (var x in Both("menu-3-downloading")) yield return x;
        Status = installed with { RestartNeeded = true };
        foreach (var x in Both("menu-4-restart")) yield return x;

        // The options.
        Go("Settings"); Get<OptionsMenuModel>("_optionsMenu").Reset();
        Status = none;
        foreach (var x in Both("options-0-not-published", jet: true)) yield return x;
        Status = full;
        foreach (var x in Both("options-1-downloading")) yield return x;
        foreach (var x in Press(Keys.Down, Keys.Enter)) yield return x;
        Check(View == "Remodels", "ENTER on the options row opens the screen");
        foreach (var x in Press(Keys.Escape)) yield return x;
        Check(View == "Settings", "ESC goes back to the options");

        // The screen.
        Call("EnterRemodels", false);
        yield return () => Status.Look == RemodelLook.Unreachable;
        (string, RemodelStatus)[] states =
        [
            ("choices", offers), ("looking", new() { Look = RemodelLook.Looking }), ("not-published", none), ("unreachable", none with { Look = RemodelLook.Unreachable }),
            ("no-key", none with { Look = RemodelLook.NoKey }), ("own-folder", none with { OwnFolder = true }),
            ("preparing", full with { Phase = RemodelPhase.Preparing, Total = 0 }), ("downloading", full), ("unpacking", full with { Phase = RemodelPhase.Unpacking, SecondsLeft = null }),
            ("checking", full with { Phase = RemodelPhase.Checking, Done = 8_000_000_000, Total = 12_000_000_000 }),
            ("retrying", full with { Phase = RemodelPhase.Retrying, Problem = "The connection broke." }),
            ("paused", full with { Phase = RemodelPhase.Paused }),
            ("failed", full with { Phase = RemodelPhase.Failed, Problem = "Not enough room on the disk: 14.0 GB are needed, 3.2 GB are free. Make room, then try again." }),
            ("restart", installed with { RestartNeeded = true }), ("installed", installed),
            ("newer", installed with { Standard = Pack("standard", "1.1.0", 1_900_000_000, 4_200_000_000, 1) }),
            ("removed", offers with { RestartNeeded = true }),
            ("damaged", installed with { Damage = "The remodel pack is damaged (fig31.mdl is missing). The classic look is shown." }),
        ];
        foreach (var (name, status) in states)
        {
            Status = status;
            Screen.Open(status);
            foreach (var x in Both("screen-" + name, jet: name is "choices" or "downloading")) yield return x;
        }
        Status = full; Screen.Open(full);
        foreach (var x in Click(Screen.Row(1, w, h))) yield return x;
        Check(Screen.Asking == RemodelPackScreenModel.Command.Cancel, "a click on Cancel asks first");
        foreach (var x in Both("screen-ask-cancel")) yield return x;
        foreach (var x in Press(Keys.Escape)) yield return x;
        Check(View == "Remodels" && Screen.Asking == RemodelPackScreenModel.Command.None, "ESC answers no");
        Status = installed; Screen.Open(installed);
        foreach (var x in Click(Screen.Row(1, w, h))) yield return x;
        Check(Screen.Asking == RemodelPackScreenModel.Command.Remove, "a click on Remove asks first");
        foreach (var x in Both("screen-ask-remove")) yield return x;

        // The graphics panel, at its last row.
        Go("Main"); Status = full;
        Set("_graphicsSettingsVisible", true);
        Set("_graphicsRow", (int)typeof(Game1).GetProperty("PanelRowCount", Hidden)!.GetValue(game)! - 1);
        foreach (var x in Both("panel-menu")) yield return x;
        Set("_graphicsSettingsVisible", false);
        foreach (var x in Match()) yield return x;
        Status = full with { Phase = RemodelPhase.PausedForMatch };
        yield return After(1);
        foreach (var x in Both("match-line")) yield return x;
        Set("_graphicsSettingsVisible", true);
        Set("_graphicsRow", (int)typeof(Game1).GetProperty("PanelRowCount", Hidden)!.GetValue(game)! - 1);
        foreach (var x in Both("match-panel")) yield return x;
        Set("_graphicsSettingsVisible", false);
        SaveSheet();
        Console.WriteLine("[rp1-proof] all pictures taken");
    }

    private IEnumerable<Func<bool>> Match()
    {
        Call("StartQuickSkirmish");
        yield return () => State == "Flying";
        yield return After(4);
    }

    private IntroRect Offer(int which)
    {
        float w = game.GraphicsDevice.Viewport.Width, h = game.GraphicsDevice.Viewport.Height;
        return RemodelPackScreenModel.MainMenuPlaces(w, h, (IntroEntry[])typeof(Game1).GetProperty("IntroEntries", Hidden)!.GetValue(game)!, 2)[which];
    }

    private IEnumerable<Func<bool>> Play()
    {
        float w = game.GraphicsDevice.Viewport.Width, h = game.GraphicsDevice.Viewport.Height;
        yield return () => State == "Intro" && Status.Look == RemodelLook.Published;
        yield return After(1);
        Check(!Status.Busy && Status.Installed is null, "nothing is downloaded before the player says so");
        foreach (var x in Click(Offer(0))) yield return x;
        Check(View == "Remodels", "a click on the offer opens the screen");
        yield return () => Status.Look == RemodelLook.Published;
        yield return Frames();
        foreach (var x in Click(Screen.Row(0, w, h))) yield return x;
        yield return () => Status is { Phase: RemodelPhase.Downloading, Done: > 2_000_000 };
        foreach (var x in Shot("play-downloading")) yield return x;
        foreach (var x in Click(Screen.Row(0, w, h))) yield return x;
        yield return () => Status.Phase == RemodelPhase.Paused;
        long at = Status.Done;
        yield return After(1.5);
        Check(Status.Done == at, "Pause stops it");
        foreach (var x in Press(Keys.Enter)) yield return x;
        yield return () => Status.Phase == RemodelPhase.Downloading && Status.Done > at;
        Check(true, "ENTER on Go on continues where it stopped");
        foreach (var x in Press(Keys.Escape)) yield return x;
        Check(View == "Main", "ESC leads back to the menu, the download goes on");

        foreach (var x in Match()) yield return x;
        yield return () => Status.Phase == RemodelPhase.PausedForMatch;
        yield return Frames();
        Console.WriteLine($"[rp1-proof] line: {Call("RemodelWaitLine")} until {Get<double>("_remodelLineUntil"):0.0} now {Get<double>("_nowSeconds"):0.0}");
        at = Status.Done;
        Check(((string?)Call("RemodelWaitLine"))?.Contains("waits during the match") == true, "the match has the line that says so");
        yield return After(1.5);
        Check(Status.Done == at, "it waits during the match");
        foreach (var x in Shot("play-match")) yield return x;
        Call("UseRemodelRow");
        yield return () => Status.Phase == RemodelPhase.Downloading && Status.Done > at;
        Check(true, "the panel's row makes it go on during the match");
        setSpeed(0);
        yield return () => !Status.Busy;
        Check(Status is { Installed.Version: "1.0.0", RestartNeeded: true }, "installed; a restart is needed");
        Call("StopSkirmish");
        yield return () => State == "Intro";
        yield return After(1);
        Go("Main");
        foreach (var x in Shot("play-restart")) yield return x;
        Console.WriteLine("[rp1-proof] first run done");
    }

    private IEnumerable<Func<bool>> Restarted()
    {
        yield return () => State == "Intro";
        yield return After(1);
        Check(Status is { Installed: { Version: "1.0.0", Opened: true }, RestartNeeded: false, Damage: "" }, "the next start uses the pack");
        Check(Get<NativeShipRenderer>("_nativeShipRenderer").HasRemodel, "the ship renderer has it");
        Check(IntroPreferences.Load().Remodelled, "the ships have the remodelled look after the first pack");
        Call("EnterRemodels", false);
        yield return () => Status.Look == RemodelLook.Published;
        foreach (var x in Shot("play-installed")) yield return x;
        Console.WriteLine("[rp1-proof] second run done");
    }
}
