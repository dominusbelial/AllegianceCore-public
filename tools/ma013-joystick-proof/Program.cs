// MA013 — the joystick page in the real game: a loopback server, the real window, fake
// joysticks in place of the hardware read, and key presses through the game's own keyboard
// path. It opens F6, binds a separate stick and throttle by moving them, saves, unplugs one
// while the page is open, and then flies the ship with the saved file.
//
//   ma013-joystick-proof <output dir> [--skin classic|modern|jet] [--sizes 1920x1080,800x480] [--shots]
//
// Run it from the repository root. The player's own settings are never read or written.
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Srv = Allegiance.Server.Server;

string Option(string name, string fallback) =>
    Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : fallback;
string output = Path.GetFullPath(args.Length > 0 && !args[0].StartsWith('-') ? args[0] : ".scratch/ma013");
string skin = Option("--skin", "classic");
var sizes = Option("--sizes", "1920x1080,800x480").Split(',').Select(s => s.Split('x'))
    .Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
Directory.CreateDirectory(output);
string profile = Path.Combine(output, "profile-" + skin);
if (Directory.Exists(profile)) Directory.Delete(profile, true);   // only ever made here
Directory.CreateDirectory(profile);
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(profile, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_KEYMAP", Path.Combine(profile, "keymap.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(profile, "hud.json"));
File.WriteAllText(Path.Combine(profile, "player.json"), skin == "jet" ? """{ "visuals": { "hud.jetSkin": true } }""" : "{}");
new HudSettings { Skin = skin, ControlHintSeen = true }.Save(Path.Combine(profile, "hud.json"));

string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "MA013 joystick proof", Map = "m2scatter.igc", Teams = 2,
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
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "MA013 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = sizes[0].X, WindowHeight = sizes[0].Y,
        AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" },
    });
    game.Content.RootDirectory = content;
    var proof = new JoystickProof(game, output, skin, profile, sizes, args.Contains("--shots"));
    game.Components.Add(proof);
    game.Run();
    failures = proof.Done ? proof.Failures : 1;
}
finally { stop.Cancel(); ticker.Join(); }
Console.WriteLine(failures == 0 ? "MA013_PASS" : $"MA013_FAIL {failures}");
return failures == 0 ? 0 : 1;

sealed class JoystickProof(Game1 game, string output, string skin, string profile, Point[] sizes, bool shots) : GameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<JoystickDeviceSample> _plugged = [];
    private IEnumerator? _script;
    private int _wait;
    public int Failures { get; private set; }
    public bool Done { get; private set; }

    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T? Get<T>(string name) => (T?)Field(name).GetValue(game);
    private void Set(string name, object? value) => Field(name).SetValue(game, value);
    private JoystickBindingPage? Page => Get<JoystickBindingPage>("_joystickPage");
    private OwnShipSimulator Ship => Get<OwnShipSimulator>("_ownSim")!;

    private void Check(bool good, string what)
    {
        Console.WriteLine((good ? "MA013 ok      " : "MA013_CHECK_FAILED ") + what);
        if (!good) Failures++;
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 100) throw new TimeoutException("the MA013 proof did not finish");
        if (Get<object>("_state")!.ToString() != "Flying") return;
        if (_wait > 0) { _wait--; return; }
        _script ??= Script();
        if (!_script.MoveNext()) { Done = true; game.Exit(); return; }
        _wait = _script.Current is int frames ? frames : 0;
    }

    private IEnumerable Tap(params Keys[] keys)
    {
        foreach (var key in keys)
        {
            Set("_p949ProofKeys", new[] { key });
            yield return 1;
            Set("_p949ProofKeys", null);
            yield return 1;
        }
    }

    private IEnumerable Shoot(string name)
    {
        if (!shots) yield break;
        foreach (var size in sizes)
        {
            var graphics = Get<GraphicsDeviceManager>("_graphics")!;
            graphics.PreferredBackBufferWidth = size.X;
            graphics.PreferredBackBufferHeight = size.Y;
            graphics.ApplyChanges();
            yield return 3;
            Set("_autoshotDir", output);
            Set("_autoShotName", $"{name}-{skin}-{size.X}x{size.Y}");
            Set("_autoShotScheduled", true);
            while (Get<bool>("_autoShotScheduled")) yield return 0;
        }
    }

    /// <summary>Walk the cursor to a row with the arrow keys.</summary>
    private IEnumerable Walk(JoystickPageRow row)
    {
        var rows = Page!.Rows.ToList();
        int steps = rows.IndexOf(row) - rows.IndexOf(Page.Selected);
        for (int i = 0; i < Math.Abs(steps); i++)
            foreach (var wait in Tap(steps < 0 ? Keys.Up : Keys.Down)) yield return wait;
        Check(Page.Selected == row, "the cursor is on " + JoystickBindingPage.RowLabel(row));
    }

    private IEnumerator Script()
    {
        game.JoystickSource = () => _plugged;
        typeof(Game1).GetMethod("DismissBriefing", Hidden)!.Invoke(game, null);
        while (Get<bool>("_dockedActive") || !Ship.HaveHull) yield return 0;
        yield return 60;
        typeof(Game1).GetMethod("DismissBriefing", Hidden)!.Invoke(game, null);

        foreach (var wait in Tap(Keys.F6)) yield return wait;
        Check(Get<bool>("_keyBindVisible"), "F6 opens the Controls screen");
        foreach (var wait in Shoot("1-controls-no-stick")) yield return wait;
        foreach (var wait in Tap(Keys.J)) yield return wait;
        Check(Page is null, "J does nothing without a joystick");

        int[] stickAxes = new int[5], leverAxes = [-32767, 0];
        bool[] stickButtons = new bool[16], leverButtons = new bool[8];
        var hats = new JoystickHatDirection[1];
        var stick = new JoystickDeviceSample(0, "Acme Flight Stick", stickAxes, stickButtons, hats);
        var lever = new JoystickDeviceSample(1, "Zeta Throttle Quadrant", leverAxes, leverButtons, []);
        _plugged.AddRange([stick, lever]);
        yield return 2;
        foreach (var wait in Tap(Keys.J)) yield return wait;
        Check(Page is not null, "J opens the joystick page");

        // Yaw on the twist, pitch on the stick, throttle on the other device.
        foreach (var (role, axes, axis) in new[] { (JoystickRole.Yaw, stickAxes, 4), (JoystickRole.Pitch, stickAxes, 1),
                     (JoystickRole.Throttle, leverAxes, 0) })
        {
            foreach (var wait in Walk(new(Role: role))) yield return wait;
            foreach (var wait in Tap(Keys.Enter)) yield return wait;
            if (role == JoystickRole.Throttle) foreach (var wait in Shoot("2-waiting")) yield return wait;
            axes[axis] = 32767;
            yield return 2;
            Check(Page!.Phase == JoystickPagePhase.Browse, $"{role} is taken: {Page.BindingLabel(Page.Selected)}");
            axes[axis] = role == JoystickRole.Throttle ? -32767 : 0;
        }
        foreach (var wait in Tap(Keys.Right, Keys.Right)) yield return wait;

        foreach (var wait in Walk(new(Command: JoystickCommand.TargetEnemy))) yield return wait;
        foreach (var wait in Tap(Keys.Enter)) yield return wait;
        hats[0] = JoystickHatDirection.UpRight;
        yield return 20;
        hats[0] = JoystickHatDirection.Centered;
        yield return 2;
        Check(Page!.BindingLabel(Page.Selected) == "[1] hat 0 up-right", "a hat direction is taken");

        // A button that already fires.
        foreach (var wait in Walk(new(Command: JoystickCommand.FireMissile))) yield return wait;
        foreach (var wait in Tap(Keys.Enter)) yield return wait;
        stickButtons[1] = true;
        yield return 2;
        stickButtons[1] = false;
        Check(Page!.Phase == JoystickPagePhase.Conflict, "a used button asks: " + Page.Message);
        foreach (var wait in Shoot("3-conflict")) yield return wait;
        foreach (var wait in Tap(Keys.Escape)) yield return wait;
        Check(Page is { Phase: JoystickPagePhase.Browse } && Get<bool>("_keyBindVisible"), "Escape goes back one step only");

        stickAxes[4] = 15000; stickAxes[0] = -9000; stickButtons[1] = stickButtons[6] = true; leverAxes[0] = 12000;
        hats[0] = JoystickHatDirection.Left;
        foreach (var wait in Walk(new(Role: JoystickRole.Yaw))) yield return wait;
        foreach (var wait in Shoot("4-live")) yield return wait;
        Array.Clear(stickAxes); Array.Clear(stickButtons); leverAxes[0] = -32767; hats[0] = default;

        // The stick goes away with the page open, and comes back.
        _plugged.Remove(stick);
        yield return 3;
        Check(Page is { Changed: true, Devices.Count: 1 }, "unplugging the stick keeps the page and its changes");
        _plugged.Insert(0, stick);
        yield return 3;

        foreach (var wait in Tap(Keys.Space)) yield return wait;
        string file = Path.Combine(profile, "joystick.json");
        Check(File.Exists(file) && Page is { Changed: false }, "Space saves: " + Page!.Message);
        foreach (var wait in Shoot("5-saved")) yield return wait;
        foreach (var wait in Tap(Keys.Escape, Keys.Escape)) yield return wait;
        Check(!Get<bool>("_keyBindVisible"), "Escape twice leaves the Controls screen");

        // Start again from the file alone, as a new run of the game would.
        Set("_joystickBindings", null);
        yield return 10;
        var forward = Ship.Orientation.GetForward();
        var right = Ship.Orientation.GetRight();
        stickAxes[4] = 32767;
        yield return 40;
        stickAxes[4] = 0;
        float turned = Ship.Orientation.GetForward() * right;
        Check(turned > 0.05f, $"twisting the stick right turns the ship right ({turned:0.00}, forward {Ship.Orientation.GetForward() * forward:0.00})");
        // The ship launches near full speed and changes speed slowly: brake first, then push.
        leverAxes[0] = 0;
        yield return 5;
        leverAxes[0] = -32767;
        yield return 5;
        float start = Ship.Velocity.Length(), low = Ship.Controls.Throttle;
        double limit = _watch.Elapsed.TotalSeconds + 15;
        while (Ship.Velocity.Length() > start - 25f && _watch.Elapsed.TotalSeconds < limit) yield return 0;
        float slow = Ship.Velocity.Length();
        leverAxes[0] = 32767;
        yield return 5;
        float full = Ship.Controls.Throttle;
        limit = _watch.Elapsed.TotalSeconds + 15;
        while (Ship.Velocity.Length() < slow + 20f && _watch.Elapsed.TotalSeconds < limit) yield return 0;
        float fast = Ship.Velocity.Length();
        Check(low == -1f && full == 1f, $"the lever moves the throttle from {low:0.00} to {full:0.00}");
        Check(slow <= start - 25f && fast >= slow + 20f,
            $"the lever slows the ship and speeds it up ({start:0}, {slow:0}, {fast:0})");
        foreach (var wait in Shoot("6-flying")) yield return wait;
    }
}
