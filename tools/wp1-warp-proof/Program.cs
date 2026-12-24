// WP1 — the warps of one sector from above, in the real game: Game1 in a real window against a
// loopback server with the real art, once per map seed.
//
//   wp1-warp-proof <output dir> --map-seed 1 [--sizes 1920x1080,800x480] [--styles modern,classic]
//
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
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Srv = Allegiance.Server.Server;

string Option(string name, string fallback) => Array.IndexOf(args, name) is var i && i >= 0 ? args[i + 1] : fallback;
string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/wp1/captures");
int seed = int.Parse(Option("--map-seed", "1"));
var sizes = Option("--sizes", "1920x1080,800x480").Split(',').Select(s => s.Split('x')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
var styles = Option("--styles", $"{HudSkinIds.Modern},{HudSkinIds.Classic}").Split(',');
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
try { if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content); }
catch (IOException) when (Directory.Exists(localContent)) { }
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("wp1-").FullName;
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
    Games = [new Allegiance.Server.GameConfig { Name = "WP1 warps", Map = "m2xspiderw.igc", MapSeed = seed, Teams = 2,
        CivIds = [25, 3], SideNames = ["Alpha", "Bravo"], ShowMap = true, GameLengthSeconds = 1800 }]
});
server.Missions[0].Stage = MissionStage.Started;
server.Missions[0].SeedStartingVisibility();
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(20); } });
ticker.Start();
bool finished;
try
{
    var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = false, LaunchHull = "" };
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "WP1 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = sizes[0].X, WindowHeight = sizes[0].Y, AutoProof = plan
    });
    game.Content.RootDirectory = content;
    var proof = new FromAbove(game, plan, output, sizes, styles, seed);
    game.Components.Add(proof);
    game.Run();
    finished = proof.Finished;
}
finally
{
    stop.Cancel();
    ticker.Join();
    Directory.Delete(profile, true);
}
Console.WriteLine(finished ? "WP1_PASS" : "WP1_FAIL");
return finished ? 0 : 1;

sealed class FromAbove(Game1 game, AutoProofPlan plan, string output, Point[] sizes, string[] styles, int seed) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator? _script;
    private string? _shot;
    public bool Finished { get; private set; }

    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)(typeof(Game1).GetProperty(name, Hidden) is { } property ? property.GetValue(game) : Field(name).GetValue(game))!;
    private void Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 300) throw new TimeoutException("the WP1 proof did not finish");
        if (_shot is not null || Get<object>("_state").ToString() != "Flying") return;
        _script ??= Script();
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    public override void Draw(GameTime gameTime)
    {
        if (_shot is not { } name) return;
        _shot = null;
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var picture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        picture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + ".png"));
        picture.SaveAsPng(file, picture.Width, picture.Height);
    }

    private void LookDown()
    {
        var camera = Get<CommandCamera>("_commandCamera");
        camera.TopDown = true;
        typeof(CommandCamera).GetProperty(nameof(CommandCamera.Focus))!.SetValue(camera, Vector3.Zero);
        typeof(CommandCamera).GetProperty(nameof(CommandCamera.Distance))!.SetValue(camera, 13000f);
    }

    private IEnumerator Script()
    {
        Call("DismissBriefing");
        while (!Get<bool>("_dockedActive")) yield return null;
        plan.AutoLaunchRequested = true;
        while (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull) yield return null;
        for (int i = 0; i < 60; i++) yield return null;
        Call("ApplyCommandCameraMode", "ViewCommand");
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
            foreach (var warp in session.World.Warps.Values.Where(w => w.ClusterId == session.World.Ships[session.World.MyShipId!.Value].SectorId))
                Console.WriteLine($"seed {seed} sector {warp.ClusterId} warp {warp.WarpId} at ({warp.Position[0]:0},{warp.Position[1]:0},{warp.Position[2]:0})");
        foreach (string style in styles)
        {
            object skins = Field("_hudSkins").GetValue(game)!;
            skins.GetType().GetMethod("Request", [typeof(string)])!.Invoke(skins, [style]);
            Get<HudSettings>("_hudSettings").Skin = style;
            foreach (var size in sizes)
            {
                var graphics = Get<GraphicsDeviceManager>("_graphics");
                graphics.PreferredBackBufferWidth = size.X;
                graphics.PreferredBackBufferHeight = size.Y;
                graphics.ApplyChanges();
                Call("DismissBriefing");
                var slide = Stopwatch.StartNew();
                while (slide.Elapsed.TotalSeconds < 2) { LookDown(); yield return null; }
                LookDown();
                _shot = $"seed-{seed}-{style}-{size.X}x{size.Y}";
                yield return null;
            }
        }
    }
}
