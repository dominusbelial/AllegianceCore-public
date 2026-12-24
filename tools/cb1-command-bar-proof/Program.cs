// CB1 — the command bar in the real game: Game1 in a real window against a
// loopback server, with the real art. The mouse goes in where the training
// pilot's does, so hover, press and release take the player's own path.
//
//   cb1-command-bar-proof <output dir> [--sizes 1920x1080,800x480] [--styles classic,modern] [--pictures-only]
//
// Writes one picture per scene, style and size, and checks what each click did. CB2 adds the
// pill, the wing menu, the lines at the foot and the bytes a drawn frame allocates.
// --pictures-only skips the checks (to photograph a build from before CB1).
// Run it from the repository root, with a display (Xvfb is enough).
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Srv = Allegiance.Server.Server;

string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/cb1/captures");
int sizesAt = Array.IndexOf(args, "--sizes");
var sizes = (sizesAt >= 0 ? args[sizesAt + 1] : "1920x1080,800x480")
    .Split(',').Select(s => s.Split('x')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
int stylesAt = Array.IndexOf(args, "--styles");
var styles = (stylesAt >= 0 ? args[stylesAt + 1] : $"{HudSkinIds.Classic},{HudSkinIds.Modern}").Split(',');
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
// Several of these may start together, one per style and size.
try { if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content); }
catch (IOException) when (Directory.Exists(localContent)) { }
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("cb1-").FullName;
string player = Path.Combine(profile, "player.json"), hud = Path.Combine(profile, "hud.json");
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", player);
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", hud);
new HudSettings { Skin = HudSkinIds.Classic, ControlHintSeen = true }.Save(hud);
new IntroPreferences().Save(player);
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "CB1 command bar", Map = "m2scatter.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }]
});
server.Missions[0].Stage = MissionStage.Started;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(20); } });
ticker.Start();
int failures;
try
{
    var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = false, LaunchHull = "" };
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "CB1 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = sizes[0].X, WindowHeight = sizes[0].Y, AutoProof = plan
    });
    game.Content.RootDirectory = content;
    var proof = new BarScenes(game, plan, output, sizes, styles, !args.Contains("--pictures-only"));
    game.Components.Add(proof);
    game.Run();
    failures = proof.Finished ? proof.Failures : proof.Failures + 1;
}
finally
{
    stop.Cancel();
    ticker.Join();
    Directory.Delete(profile, true);
}
Console.WriteLine(failures == 0 ? "CB1_PASS" : $"CB1_FAIL {failures}");
return failures == 0 ? 0 : 1;

sealed class BarScenes(Game1 game, AutoProofPlan plan, string output, Point[] sizes, string[] styles, bool check) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const short Miner = 900;
    private static readonly Point Away = new(-400, -400);
    private readonly Action _drawBar = typeof(Game1).GetMethod("DrawCommandBar", Hidden)!.CreateDelegate<Action>(game);
    private readonly Action _drawMenu = typeof(Game1).GetMethod("DrawWingMenu", Hidden)!.CreateDelegate<Action>(game);
    private string? _measure;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator? _script;
    private string? _shot;
    private Point _size;
    public int Failures { get; private set; }
    public bool Finished { get; private set; }

    private T Get<T>(string name) => (T)(typeof(Game1).GetProperty(name, Hidden) is { } property
        ? property.GetValue(game) : Field(name).GetValue(game))!;
    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);

    private void Check(bool good, string what)
    {
        if (!check) return;
        Console.WriteLine($"CB1 {(good ? "ok" : "CHECK_FAILED")} {what}");
        if (!good) Failures++;
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 500) throw new TimeoutException("the CB1 proof did not finish");
        if (_shot is not null || Get<object>("_state").ToString() != "Flying") return;
        _script ??= Script();
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    // P1060's rule: warm, then one window free of collections, and not one byte.
    private void Measure(string what)
    {
        var batch = Get<SpriteBatch>("_spriteBatch");
        void Run(int count)
        {
            for (int i = 0; i < count; i++) { batch.Begin(); _drawBar(); batch.End(); _drawMenu(); }
        }
        Run(300);
        if (!GC.TryStartNoGCRegion(16 << 20)) throw new InvalidOperationException("no collection-free window");
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(300);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.EndNoGCRegion();
        Check(bytes == 0, $"{what}: 300 drawn frames of the bar and menu allocate {bytes} bytes");
    }

    public override void Draw(GameTime gameTime)
    {
        if (_measure is { } what) { _measure = null; Measure(what); }
        if (_shot is not { } name) return;
        _shot = null;
        var pp = GraphicsDevice.PresentationParameters;
        if (pp.BackBufferWidth != _size.X || pp.BackBufferHeight != _size.Y)
        { Console.WriteLine($"CB1 CHECK_FAILED {name}: the window is {pp.BackBufferWidth}x{pp.BackBufferHeight}"); Failures++; }
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var picture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        picture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + ".png"));
        picture.SaveAsPng(file, picture.Width, picture.Height);
    }

    // Panel-local point of a button, from dialog.mdl:38-49,73-87.
    private static Point Recipient(int column) => new(4 + 53 * column + 26, 8 + 10);
    private static readonly Point Wing = new(216 + 27, 8 + 10);
    private static Point Verb(int column) => new(2 + 30 * column + 15, 38 + 20);

    private CommandBarWingMenu Menu => Get<CommandBarWingMenu>("WingMenu");
    private Point Row(int row) => new(Menu.X + 20, Menu.Y + 1 + 14 * row + 7);
    private string Word => Get<CommandBarHover>("CommandBarHover").Text;
    private void Keys(params Microsoft.Xna.Framework.Input.Keys[] keys) => Field("_introProofKeys").SetValue(game, keys);

    private void Screen(Point at, bool down, bool right = false) =>
        Field("_proofMouse").SetValue(game, (MouseState?)new MouseState(at.X, at.Y, 0,
            down ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released,
            right ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released));

    private void Mouse(Point panel, bool down)
    {
        int left = (int)CommandBarLayout.Left(_size.X, 1f), top = (int)CommandBarLayout.Top(_size.Y, 1f);
        Field("_proofMouse").SetValue(game, (MouseState?)new MouseState(left + panel.X, top + panel.Y, 0,
            down ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released,
            ButtonState.Released, ButtonState.Released));
    }

    private static IEnumerable<int> Frames(int count) { for (int i = 0; i < count; i++) yield return i; }

    private IEnumerable<int> Click(Point panel)
    {
        Mouse(panel, false);
        foreach (int i in Frames(2)) yield return i;
        Mouse(panel, true);
        foreach (int i in Frames(2)) yield return i;
        Mouse(panel, false);
        foreach (int i in Frames(3)) yield return i;
    }

    private void Commandee(short? ship, string name)
    {
        var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
        var kind = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!;
        Field("_commandee").SetValue(game, ship is { } id
            ? Activator.CreateInstance(type, Enum.Parse(kind, "Ship"), id, name, (short)0, true, (short)-1) : null);
        ((IList)Field("_commandGroup").GetValue(game)!).Clear();
    }

    private static void Cargo(ConnectionSession session)
    {
        lock (session.Gate)
        {
            var world = session.World;
            var own = world.Ships[world.MyShipId!.Value];
            var part = own.Loadout![0];
            own.GetType().GetProperty("Cargo")!.SetValue(own, Enumerable.Range(1, 4)
                .Select(slot => part with { MountId = unchecked((byte)-slot), Amount = 3 }).ToArray());
        }
    }

    private void StopComposing() => Call("SetComposeState", NativeComposeState.NotComposing);

    private IEnumerator Script()
    {
        Call("DismissBriefing");
        while (!Get<bool>("_dockedActive")) yield return null;
        plan.AutoLaunchRequested = true;
        while (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull) yield return null;
        foreach (int i in Frames(60)) yield return i;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            // A miner of ours, as PLAYERINFO describes one: pilot type 0.
            short side = session.World.MySideId ?? 0;
            session.World.Apply(new ExportShip { ShipId = Miner, SideId = side, CharacterName = "Miner 1" });
            session.World.Apply(new PlayerInfo { ShipId = Miner, ISide = side, CharacterName = "Miner 1", PilotType = 0 });
        }
        Field("_proofEnabled").SetValue(game, true);
        _size = sizes[0];
        Mouse(Away, false);
        Call("ApplyCommandCameraMode", "ViewCommand");
        foreach (string style in styles)
        {
            if (style == HudSkinIds.Jet)
            {
                // Jet is behind a flag that starts off.
                object visuals = Field("_visuals").GetValue(game)!;
                ((Dictionary<string, bool>)visuals.GetType().GetField("_toggles", Hidden)!.GetValue(visuals)!)[VisualFlags.JetSkinKey] = true;
            }
            object skins = Field("_hudSkins").GetValue(game)!;
            skins.GetType().GetMethod("Request", [typeof(string)])!.Invoke(skins, [style]);
            Get<HudSettings>("_hudSettings").Skin = style;
            foreach (var size in sizes)
            {
                var graphics = Get<GraphicsDeviceManager>("_graphics");
                graphics.PreferredBackBufferWidth = size.X;
                graphics.PreferredBackBufferHeight = size.Y;
                graphics.ApplyChanges();
                _size = size;
                Commandee(null, "");
                StopComposing();
                Field("_commandVerb").SetValue(game, (short)0);
                Mouse(Away, false);
                Call("DismissBriefing");
                var slide = Stopwatch.StartNew();
                while (slide.Elapsed.TotalSeconds < 1) yield return null;
                string at = $"{style}-{size.X}x{size.Y}";
                string drawn = ((HudSkinSwitcher)skins).Active.Renderer.Id;
                if (drawn != style) { Console.WriteLine($"CB1 CHECK_FAILED {at}: the skin is {drawn}"); Failures++; }
                Call("PushOrdinaryTip", "Enemy Scout was killed");
                foreach (int i in Frames(3)) yield return i;
                _shot = $"{at}-idle"; yield return null;

                Mouse(Verb(4), false);
                foreach (int i in Frames(3)) yield return i;
                Check(Word == "Goto", $"{at}: the pill says Goto, not '{Word}'");
                _shot = $"{at}-verb-hover"; yield return null;
                Mouse(Verb(7), false);
                foreach (int i in Frames(3)) yield return i;
                Check(Word == "Mine", $"{at}: a grey order is named too ('{Word}')");
                _shot = $"{at}-verb-disabled"; yield return null;
                Mouse(Verb(4), false);
                foreach (int i in Frames(3)) yield return i;
                Mouse(Verb(4), true);
                foreach (int i in Frames(3)) yield return i;
                Check(Get<short>("_commandVerb") == 0, $"{at}: a verb does nothing while the button is held");
                _shot = $"{at}-verb-pressed"; yield return null;
                Mouse(Away, true);
                foreach (int i in Frames(3)) yield return i;
                Mouse(Away, false);
                foreach (int i in Frames(3)) yield return i;
                Check(Get<short>("_commandVerb") == 0, $"{at}: letting go off the button does nothing");
                foreach (int i in Click(Verb(4))) yield return i;
                Check(Get<short>("_commandVerb") == OrderChange.CidGoto, $"{at}: a click arms Go To");
                foreach (int i in Click(Verb(7))) yield return i;
                Check(Get<short>("_commandVerb") == OrderChange.CidGoto, $"{at}: Mine is off for a player's ship");
                StopComposing();

                foreach (int column in new[] { 1, 2, 3, 0 })
                {
                    foreach (int i in Click(Recipient(column))) yield return i;
                    Check(Get<int>("_commandRecipientColumn") == column, $"{at}: recipient {column}");
                    Mouse(Away, false);
                    StopComposing();
                    var pane = Stopwatch.StartNew();
                    while (pane.Elapsed.TotalSeconds < .8) yield return null;
                    _shot = $"{at}-recipient-{column}"; yield return null;
                }

                int wing = Get<int>("_commandWing");
                foreach (int i in Click(Wing)) yield return i;
                Check(Menu.IsOpen && Get<int>("_commandWing") == wing, $"{at}: the wing button opens its menu and changes nothing");
                Check(Menu.X >= 0 && Menu.Y >= 0 && Menu.X + CommandBarWingMenu.Width <= size.X && Menu.Y + CommandBarWingMenu.Height <= size.Y,
                    $"{at}: the menu is inside the window");
                Screen(Row(6), false);
                foreach (int i in Frames(3)) yield return i;
                if (style != HudSkinIds.Jet) _measure = at;     // Jet draws its own bar
                _shot = $"{at}-wing-menu"; yield return null;
                // A press outside, on the open map: closed, and the map never has the button.
                foreach (bool right in new[] { false, true })
                {
                    if (!Menu.IsOpen) foreach (int i in Click(Wing)) yield return i;
                    var map = new Point(size.X / 2, size.Y / 4);
                    bool reached = false;
                    foreach (int step in Frames(9))
                    {
                        bool press = step is >= 2 and < 6;
                        Screen(map, press && !right, press && right);
                        yield return null;
                        reached |= Get<bool>("_ptrLeftDown") || Get<bool>("_ptrRightDown");
                    }
                    Check(!Menu.IsOpen && !reached, $"{at}: a {(right ? "right" : "left")} press on the map closes the menu and goes no further");
                }
                foreach (int i in Click(Wing)) yield return i;
                Keys(Microsoft.Xna.Framework.Input.Keys.Escape);
                foreach (int i in Frames(5)) yield return i;
                Check(!Menu.IsOpen && !Get<bool>("_mainMenuVisible") && Get<CameraMode>("_cameraMode") == CameraMode.Command,
                    $"{at}: Escape closes the menu, not the view, and opens no other");
                Keys();
                foreach (int i in Frames(3)) yield return i;
                Check(!Get<bool>("_mainMenuVisible"), $"{at}: letting Escape go does nothing");
                foreach (int i in Click(Wing)) yield return i;
                Screen(Row(1), false);
                foreach (int i in Frames(2)) yield return i;
                Screen(Row(1), true);
                foreach (int i in Frames(2)) yield return i;
                Screen(Row(1), false);
                foreach (int i in Frames(2)) yield return i;
                Check(!Menu.IsOpen && Get<int>("_commandWing") == 1, $"{at}: a click on a row chooses that wing");
                Mouse(Away, false);
                foreach (int i in Frames(3)) yield return i;
                _shot = $"{at}-wing"; yield return null;
                Call("ClearWingRecipient");

                Commandee(Miner, "Miner 1");
                foreach (int i in Frames(3)) yield return i;
                _shot = $"{at}-miner"; yield return null;
                foreach (int i in Click(Verb(0))) yield return i;
                Check(Get<short>("_commandVerb") == OrderChange.CidGoto, $"{at}: Attack is off for a miner");
                foreach (int i in Click(Verb(7))) yield return i;
                Check(Get<short>("_commandVerb") == OrderChange.CidMine, $"{at}: Mine is on for a miner");
                Commandee(null, "");
                StopComposing();
                Field("_commandWing").SetValue(game, 0);

                // Cargo aboard: the long WEAPONS and CARGO lines, in the cockpit and with the bar.
                Mouse(Away, false);
                Cargo(session);
                foreach (int i in Frames(3)) yield return i;
                _shot = $"{at}-cargo"; yield return null;
                Call("ApplyCommandCameraMode", "ViewCommand");
                var gone = Stopwatch.StartNew();
                while (gone.Elapsed.TotalSeconds < 1) yield return null;
                Check(Get<CameraMode>("_cameraMode") == CameraMode.Cockpit, $"{at}: back in the cockpit");
                _shot = $"{at}-cargo-cockpit"; yield return null;
                Call("ApplyCommandCameraMode", "ViewCommand");
            }
        }
    }
}
