// MA030 — the VR HUD at any window size, without a headset: the real Game1 and a
// loopback server, with a fake IVrFrameSink that hands out two fixed eye views.
// Every check reads what the game's own VR path made (its HUD image, zone quads,
// eye images and pointer), so it covers the wiring the zone tests cannot.
//
//   ma030-vr-hud-proof <output dir> [--sizes 800x480,1920x1080] [--shots] [--record]
//
// --shots writes the left eye, the HUD image and the window's mirror per size.
// --record prints what was found and checks nothing (for the base commit, where
// most sizes have no zones). Run it from the repository root.
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Srv = Allegiance.Server.Server;

string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/ma030");
int sizesAt = Array.IndexOf(args, "--sizes");
var sizes = (sizesAt >= 0 ? args[sizesAt + 1] : "1280x720,800x480,1366x768,1920x1080,2560x1440,3440x1440")
    .Split(',').Select(s => s.Split('x')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
if (sizesAt >= 0 && output == Path.GetFullPath(args[sizesAt + 1])) output = Path.GetFullPath(".scratch/ma030");
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
string settings = Path.Combine(output, "hud.json");
new HudSettings { Skin = HudSkinIds.Classic, ControlHintSeen = true }.Save(settings);
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", settings);
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "MA030 VR HUD proof", Map = "m2scatter.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }]
});
server.Missions[0].Stage = MissionStage.Started;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() =>
{
    while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(20); }
});
ticker.Start();
int failures;
try
{
    var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = false, LaunchHull = "" };
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "MA030 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = sizes[0].X, WindowHeight = sizes[0].Y, AutoProof = plan
    });
    game.Content.RootDirectory = content;
    var sink = new FakeHeadset(args.Contains("--shots") ? new Point(1440, 1600) : new Point(480, 534));
    game.AttachVrFrameSink(sink);
    var proof = new VrHudProof(game, sink, plan, output, sizes, args.Contains("--shots"), args.Contains("--record"));
    game.Components.Add(proof);
    game.Run();
    failures = proof.Failures;
}
finally { stop.Cancel(); ticker.Join(); }
Console.WriteLine(failures == 0 ? "MA030_PASS" : $"MA030_FAIL {failures}");
return failures == 0 ? 0 : 1;

/// <summary>A headset that always looks ahead and slightly down, so the zones
/// above and below the flight block are both in its view.</summary>
sealed class FakeHeadset(Point eye) : IVrFrameSink
{
    public bool Failed { get; set; }
    public VrControllerState Controllers { get; set; }
    public VrEyeImages Eyes { get; private set; }
    public Point Window { get; private set; }
    public int Stereo { get; private set; }
    public VrStereoFrame? BeginFrame()
    {
        var look = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathHelper.ToRadians(-6f));
        return new VrStereoFrame(
            new VrEyeView(look, new Vector3(-0.032f, 0f, 0f), -0.86f, 0.8f, 0.82f, -0.86f),
            new VrEyeView(look, new Vector3(0.032f, 0f, 0f), -0.8f, 0.86f, 0.82f, -0.86f), eye.X, eye.Y);
    }
    public void SubmitFrame(int backBufferWidth, int backBufferHeight, VrEyeImages eyes)
    {
        Window = new Point(backBufferWidth, backBufferHeight);
        Eyes = eyes;
        if (eyes.Present) Stereo++;
    }
    public void Dispose() { }
}

sealed class VrHudProof(Game1 game, FakeHeadset sink, AutoProofPlan plan, string output, Point[] sizes, bool shots, bool record)
    : GameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<string> _zones720 = [];
    private string? _shown;
    private readonly HashSet<RenderTarget2D> _targets = [];
    private IEnumerator? _script;
    private int _wait;
    private bool _landed;
    public int Failures { get; private set; }

    private T? Get<T>(string name) => (T?)(typeof(Game1).GetProperty(name, Hidden) is { } property
        ? property.GetValue(game) : Field(name).GetValue(game));
    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private void Set(string name, object? value) => Field(name).SetValue(game, value);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);
    private RenderTarget2D? HudImage => Get<RenderTarget2D>("_vrHudImage");
    private bool Eyes => Get<bool>("_vrEyesDrawn");

    private void Check(bool good, string what)
    {
        if (good || record) return;
        Failures++;
        Console.WriteLine("MA030_CHECK_FAILED " + what);
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 240) throw new TimeoutException("the MA030 proof did not finish");
        if (Get<object>("_state")!.ToString() != "Flying") return;
        if (_landed) Land(true);
        if (_wait > 0) { _wait--; return; }
        _script ??= Script();
        if (!_script.MoveNext()) { game.Exit(); return; }
        _wait = _script.Current is int frames ? frames : 0;
    }

    /// <summary>The client told that its ship is in the station: what the server's
    /// dock message does to it, without flying the approach.</summary>
    private void Land(bool docked)
    {
        var session = Get<ConnectionSession>("_session")!;
        lock (session.Gate)
        {
            var ship = session.World.Ships[session.World.MyShipId!.Value];
            ship.GetType().GetProperty("StationId")!.SetValue(ship, docked ? session.World.Stations.Keys.First() : (short)-1);
        }
        Set("_cameraMode", docked ? CameraMode.Command : CameraMode.Cockpit);
    }

    private void Resize(Point size)
    {
        var graphics = Get<GraphicsDeviceManager>("_graphics")!;
        graphics.PreferredBackBufferWidth = size.X;
        graphics.PreferredBackBufferHeight = size.Y;
        graphics.ApplyChanges();
    }

    private IEnumerator Script()
    {
        Call("DismissBriefing");
        while (!Get<bool>("_dockedActive") || !Get<bool>("_nativeHangarScreen")) yield return 0;
        yield return 5;
        // Before the first launch there is no scene, so the hangar goes out flat on
        // the presenter's screen, in the window's own pixels.
        foreach (var size in sizes)
        {
            Resize(size);
            yield return 3;
            foreach (var step in HangarPointer(size, stereo: false)) yield return step;
        }
        sink.Controllers = default;
        Resize(sizes[0]);

        plan.AutoLaunchRequested = true;
        while (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim")!.HaveHull) yield return 0;
        SelectStation();
        Call("DismissBriefing");
        // The lines below go to everyone, which this option (on by default) hides.
        Set("_chatFilterChatsToAll", false);
        var world = Get<ConnectionSession>("_session")!;
        lock (world.Gate)
            foreach (var line in new[] { "Miner reports: helium in sector 4", "Enemy scouts at the aleph", "All ships: defend the garrison" })
                world.World.PostSystemLine(line);
        yield return 40;
        Call("DismissBriefing");
        foreach (var size in sizes)
        {
            Resize(size);
            yield return 4;
            foreach (var step in Flight(size)) yield return step;
        }
        // Docked in the command view: the scene is in the eyes and the controller
        // still points, so this is the pointer on the modal panel.
        _landed = true;
        yield return 10;
        var slides = Get<object>("_paneSlides")!;
        while ((float)slides.GetType().GetMethod("Progress")!.Invoke(slides, [SlidingPane.CommandPane, Get<double>("_nowSeconds")])! < 1f)
            yield return 0;
        foreach (var size in sizes)
        {
            Resize(size);
            yield return 3;
            foreach (var step in CommandPointer(size)) yield return step;
            if (shots) Save($"{size.X}x{size.Y}-command-eye", Get<RenderTarget2D>("_vrLeftEye"));
        }
        sink.Controllers = default;
        _landed = false;
        Land(false);
        yield return 10;
        // Full screen and back, then the headset goes away: the window's own HUD
        // returns at the window's size and nothing of the VR HUD is left behind.
        var graphics = Get<GraphicsDeviceManager>("_graphics")!;
        graphics.HardwareModeSwitch = false;
        graphics.ToggleFullScreen();
        yield return 4;
        Check(game.Window.ClientBounds.Width > 0 && Zoned(), "zones in full screen");
        Console.WriteLine($"MA030 full screen: window {sink.Window}, HUD image {HudImage?.Width}x{HudImage?.Height}, zoned {Zoned()}");
        graphics.ToggleFullScreen();
        yield return 4;
        Check(Zoned(), "zones after full screen");
        foreach (var name in new[] { "_vrHudImage", "_vrFlightImage", "_vrTargetImage", "_vrLeftEye", "_vrRightEye" })
            if (Get<RenderTarget2D>(name) is { } target) _targets.Add(target);
        sink.Failed = true;
        yield return 4;
        Check(!Eyes && HudImage is null && _targets.All(t => t.IsDisposed), "the VR targets are released with the headset");
        var flat = (Viewport?)typeof(Game1).GetProperty("HudViewport", Hidden)?.GetValue(game);
        Check(flat is { } v && v.Width == game.GraphicsDevice.PresentationParameters.BackBufferWidth, "a flat frame is laid out in the window");
    }

    /// <summary>A ray through the middle of each hangar button must light that
    /// button. The button is where the hangar drew it, and the ray goes to that
    /// point of the quad the headset shows: the modal panel for a stereo frame, the
    /// presenter's screen for a flat one.</summary>
    private IEnumerable<int> HangarPointer(Point size, bool stereo)
    {
        Check(Eyes == stereo && sink.Eyes.Present == stereo, $"{size}: the hangar frame is {(stereo ? "stereo" : "flat")}");
        var image = Eyes && HudImage is { } hud ? new Point(hud.Width, hud.Height) : sink.Window;
        Check(image == (stereo ? new Point(1280, 720) : size), $"{size}: the hangar is laid out in {image}");
        int hits = 0, tried = 0;
        foreach (var action in new[] { HangarAction.Launch, HangarAction.Loadout, HangarAction.Exit })
        {
            var rect = HangarScreen.Rect(image.X, image.Y, action);
            if (rect.Width <= 0) continue;
            // The middle, and just inside two corners: the edge is where a wrong quad shows.
            foreach (var pixel in new[] { rect.Center, new Point(rect.Left + 3, rect.Top + 3), new Point(rect.Right - 4, rect.Bottom - 4) })
            {
                if (HangarControls.Hit(image.X, image.Y, pixel.X, pixel.Y, true) != action) continue;
                sink.Controllers = default(VrControllerState) with { AimValid = true, AimDirection = RayTo(pixel, image, Eyes) };
                yield return 1;
                var hover = Get<HangarAction>("_hangarHover");
                tried++;
                if (hover == action) hits++;
                Check(hover == action, $"{size}: the ray through {action} at {pixel} hits {hover}");
            }
        }
        Console.WriteLine($"MA030 {size.X}x{size.Y} hangar {(Eyes ? "stereo" : "flat")}: laid out {image.X}x{image.Y}, pointer {hits}/{tried}");
        Check(tried >= 6, $"{size}: hangar buttons to point at");
    }

    /// <summary>A click with the controller's ray on each verb of the command bar
    /// must arm that verb.</summary>
    private IEnumerable<int> CommandPointer(Point size)
    {
        Check(Eyes && (bool)Call("VrHudModalOpen", [null])!, $"{size}: the docked command view is a modal screen in the eyes");
        if (!Eyes || HudImage is not { } hud) { Console.WriteLine($"MA030 {size.X}x{size.Y} command view: flat"); yield break; }
        var image = new Point(hud.Width, hud.Height);
        int hits = 0, tried = 0;
        foreach (int verb in new[] { 0, 2, 4 })
        {
            var cells = from x in Enumerable.Range(0, image.X) from y in Enumerable.Range(0, 80)
                where CommandBarLayout.VerbColumn(x, y) == verb && !CommandBarLayout.InWingCombo(x, y) select new Point(x, y);
            if (!cells.Any()) continue;
            var cell = cells.Aggregate((x: 0L, y: 0L, n: 0), (a, p) => (a.x + p.X, a.y + p.Y, a.n + 1));
            var pixel = new Point((int)(CommandBarLayout.Left(image.X, 1f) + cell.x / cell.n), (int)(CommandBarLayout.Top(image.Y, 1f) + cell.y / cell.n));
            var aim = default(VrControllerState) with { AimValid = true, AimDirection = RayTo(pixel, image, true) };
            Set("_commandVerb", (short)-7);
            sink.Controllers = aim;
            yield return 1;
            sink.Controllers = aim with { Select = true };
            yield return 1;
            sink.Controllers = aim;
            yield return 1;
            tried++;
            short armed = Get<short>("_commandVerb");
            if (armed == CommandBarLayout.VerbCommandId(verb)) hits++;
            Check(armed == CommandBarLayout.VerbCommandId(verb), $"{size}: the ray through verb {verb} at {pixel} arms {armed}");
        }
        Console.WriteLine($"MA030 {size.X}x{size.Y} command view: laid out {image.X}x{image.Y}, pointer {hits}/{tried}");
        Check(tried == 3, $"{size}: three verbs to click");
    }

    private static Vector3 RayTo(Point pixel, Point image, bool stereo)
    {
        var (tl, tr, bl, _) = stereo ? VrScreenPointer.ModalCorners(image.X, image.Y) : VrScreenPointer.FlatCorners(image.X, image.Y);
        return Vector3.Normalize(tl + (tr - tl) * ((pixel.X + .5f) / image.X) + (bl - tl) * ((pixel.Y + .5f) / image.Y));
    }

    private void SelectStation()
    {
        var session = Get<ConnectionSession>("_session")!;
        lock (session.Gate)
        {
            var station = session.World.Stations.Values.First();
            var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
            var kind = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!;
            Set("_autoTarget", Activator.CreateInstance(type, Enum.Parse(kind, "Station"), station.StationId, station.Name, (short)-1, true, (short)-1));
        }
    }

    private bool Zoned() => Eyes && Get<bool>("_vrZonesFit") && Quads().Count > 0;

    private List<string> Quads() => Get<IEnumerable>("_vrZoneQuads")!.Cast<object>()
        .Select(q => Convert.ToString(q, CultureInfo.InvariantCulture)!).ToList();

    private IEnumerable<int> Flight(Point size)
    {
        string at = $"{size.X}x{size.Y}";
        var pp = game.GraphicsDevice.PresentationParameters;
        Check(pp.BackBufferWidth == size.X && pp.BackBufferHeight == size.Y && sink.Window == size, $"{at}: the window took its size");
        var quads = Quads();
        Console.WriteLine($"MA030 {at} flight: HUD image {HudImage?.Width}x{HudImage?.Height}, zoned {Zoned()}, "
            + $"{quads.Count} cut-outs, target pane {Get<object>("_vrTargetImage") is not null}, flight block {Get<object>("_vrFlightImage") is not null}");
        Check(Zoned(), $"{at}: Classic is in its zones");
        if (_zones720.Count == 0) _zones720.AddRange(quads);
        Check(quads.SequenceEqual(_zones720), $"{at}: the same cut-outs in the same places");
        Check(Get<object>("_vrTargetImage") is not null, $"{at}: the target pane has its image");
        // A steady size makes nothing: the same quads and the same targets.
        var images = new[] { "_vrHudImage", "_vrFlightImage", "_vrTargetImage" }.Select(n => Get<RenderTarget2D>(n)).ToArray();
        yield return 5;
        Check(images.SequenceEqual(new[] { "_vrHudImage", "_vrFlightImage", "_vrTargetImage" }.Select(n => Get<RenderTarget2D>(n))),
            $"{at}: the targets are kept from frame to frame");
        foreach (var image in images) if (image is not null) _targets.Add(image);
        if (!record) Check(_targets.Count == 3, $"{at}: a new window size makes no new HUD target ({_targets.Count})");
        string shown = ShownElements();
        _shown ??= shown;
        Console.WriteLine($"MA030 {at} shows: {shown}");
        Check(shown == _shown && shown.Contains("comms") && shown.Contains("minimap") && shown.Contains("systems"),
            $"{at}: the same elements show as at the first size ({_shown})");
        if (shots)
        {
            Save($"{at}-flight-eye", Get<RenderTarget2D>("_vrLeftEye"));
            Save($"{at}-flight-hud", HudImage);
            // The game's own capture, taken by its frame loop after the mirror is drawn.
            Set("_autoshotDir", output); Set("_autoShotName", $"{at}-flight-window"); Set("_autoShotScheduled", true);
            yield return 2;
        }
        Set("_minimapExpanded", true);
        yield return 3;
        Check(Eyes && (bool)Call("VrHudModalOpen", [null])! && !(bool)Call("VrHudZoned", [null])!, $"{at}: the starmap opens as a modal screen");
        if (shots) Save($"{at}-starmap-eye", Get<RenderTarget2D>("_vrLeftEye"));
        Set("_minimapExpanded", false);
        yield return 3;
        Check(Zoned() && Quads().SequenceEqual(_zones720), $"{at}: the zones return after a modal screen");
    }

    /// <summary>The cut-outs something is drawn in, on the HUD image and, for the
    /// target pane, on its own.</summary>
    private string ShownElements()
    {
        if (HudImage is not { } hud || Get<RenderTarget2D>("_vrTargetImage") is not { } pane) return "";
        var shown = new List<string>();
        var pixels = Pixels(hud);
        var panePixels = Pixels(pane);
        foreach (var cutout in VrHudZones.ClassicCutouts(hud.Width, hud.Height))
            if (Lit(pixels, hud.Width, cutout.Source) || cutout.Name == "target" && panePixels.Any(p => p.A > 0)) shown.Add(cutout.Name);
        return string.Join(", ", shown);
    }

    private static Color[] Pixels(Texture2D image)
    {
        var pixels = new Color[image.Width * image.Height];
        image.GetData(pixels);
        return pixels;
    }

    private static bool Lit(Color[] pixels, int width, Rectangle area)
    {
        int lit = 0;
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                if (x >= 0 && x < width && y >= 0 && y * width + x < pixels.Length && pixels[y * width + x].A > 0 && ++lit >= 20) return true;
        return false;
    }

    private void Save(string name, RenderTarget2D? image)
    {
        if (image is null) return;
        using var file = File.Create(Path.Combine(output, name + ".png"));
        image.SaveAsPng(file, image.Width, image.Height);
    }
}
