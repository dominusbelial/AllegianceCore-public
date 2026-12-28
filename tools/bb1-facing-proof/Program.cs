using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using Srv = Allegiance.Server.Server;

// BB1 — each camera-facing effect in the real Game1 flight window, with the camera level at 0° (down world -Z) and turned
// 45°. Same frozen-server harness as ng4-glow-proof. It uses only types that predate BB1, so the same source also builds
// against an older tree for the "before" pictures.
// Usage: bb1-facing-proof <output-directory> native|enhanced [effect,effect,...]
//          Prints, per picture, how many pixels are lit and the box they fill.
//        bb1-facing-proof sweep
//          Draws one quad of each renderer at every 15° of heading and at pitched/rolled poses, and prints how much its
//          width and height on screen vary.
if (args is ["sweep"]) { using var sweep = new Sweep(); sweep.Run(); return; }
string output = Path.GetFullPath(args[0]);
bool native = args[1] == "native";
string[] effects = args.Length > 2 ? args[2].Split(',')
    : native ? ["explosion", "chaff", "mines", "dust", "subtledust"] : ["explosion", "sparks", "smoke"];
Directory.CreateDirectory(output);
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "BB1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "BB1 proof",
    WindowWidth = 640, WindowHeight = 480, OwnShipPrediction = false,
    EffectsRequested = native ? EffectsQuality.Native : EffectsQuality.Enhanced, EffectsDetail = EffectsDetail.Medium,
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var scenes = effects.SelectMany(e => new[] { (e, 0f), (e, 45f) }).ToArray();
game.Components.Add(new Proof(game, server.Missions[0].Core, output, native ? "native" : "enhanced", scenes,
    () => { stop.Cancel(); ticker.Join(); }));
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); }

sealed class Proof(Game1 game, StaticCore core, string output, string tier, (string Effect, float Heading)[] scenes, Action freeze)
    : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Vector3 Origin = new(0, 6000, 0);
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private bool _frozen, _started;
    private double _sceneAt;
    private int _scene, _frames, _updates;
    private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
    private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
    /// <summary>The game's own switch: it also loads what the sky needs.</summary>
    private void Sky(string tier) => typeof(Game1).GetMethod("SelectSkyTier", Hidden)!.Invoke(game, [tier]);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);

    // Dust and smoke need time to build up; the rest hold one pose.
    private static double Settle(string effect) => effect is "dust" or "subtledust" or "smoke" ? 2.5 : 1.0;

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > 100) throw new TimeoutException($"BB1 proof timed out at scene {_scene}");
        if (Get<object>("_state").ToString() != "Flying") return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen) { freeze(); _frozen = true; }
            var (effect, heading) = scenes[_scene];
            float turn = MathHelper.ToRadians(heading);
            var forward = new Vector3(MathF.Sin(turn), 0, -MathF.Cos(turn));
            var right = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn));
            if (!_started)
            {
                _started = true; _frames = _updates = 0; _sceneAt = _watch.Elapsed.TotalSeconds;
                Begin(world, own, effect, forward, right);
            }
            Hold(world, own, effect, forward, right);
        }
    }

    private void Begin(ClientWorld world, ShipEntity own, string effect, Vector3 forward, Vector3 right)
    {
        long now = Environment.TickCount64;
        world.PruneExpiredExplosions(now + 600_000);
        switch (effect)
        {
            case "explosion" or "sparks":
                world.Apply(new ExplosionEvent { Type = 3, ClusterId = own.SectorId, Position = S(Origin + forward * (effect == "sparks" ? 90 : 220)), Velocity = SimVec.Zero, Scale = 35 });
                break;
            case "chaff":
                world.Apply(new CreateChaff { P0 = S(Origin + forward * 25), V0 = SimVec.Zero, Etid = core.ChaffTypes.Keys.Min() });
                break;
            case "mines":
                world.Apply(new ExportMine { Mine = new DataMineExport(S(Origin + forward * 45), 0, 23000, true, own.SectorId,
                    core.MineTypes.Keys.Min(), own.ShipId, own.SideId, 240, true) });
                break;
            case "smoke":
                world.Apply(new FireMissile { Lock = 1f, MissileTypeId = 34, LauncherId = own.ShipId, ClusterId = own.SectorId, TargetId = -1,
                    Entries = [new MissileLaunchData(S(Origin + forward * 14 - right * 13), S(right), SimVec.Zero, 22000)] });
                break;
        }
    }

    private void Hold(ClientWorld world, ShipEntity own, string effect, Vector3 forward, Vector3 right)
    {
        Set("_briefingDismissed", true); Set("_hideHud", true); Sky("black");
        Get<VisualOptions>("_visuals").SetToggle(VisualFlags.SubtleDustKey, effect == "subtledust");
        float seconds = (float)(_watch.Elapsed.TotalSeconds - _sceneAt);
        long now = Environment.TickCount64;
        _updates++;
        // The pilot's own ship waits behind the camera.
        var hidden = new Ship(own.ShipId, core.HullTypes[own.HullId], S(Origin - forward * 2000), SimVec.Zero, Orientation.Identity);
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(own, ServerShipUpdate.FromModel(own.ShipId, hidden, own.Latest!.Time));
        foreach (var e in world.Explosions) e.ReceivedLocalMs = now - (effect == "sparks" ? 220 : 470);
        if (effect == "chaff") foreach (var c in world.Chaff) { double off = c.ElapsedSeconds(now) - 1.0; c.StartClientSeconds += off; c.ReceivedLocalMs += (long)(off * 1000); }
        if (effect == "smoke")
            world.Apply(new MissileUpdate { Records = [new MissileStateRecord(22000, 34, own.SectorId,
                S(Origin + forward * 14 + right * (seconds * 8 - 13)), S(right))] });
        var eye = Origin + (effect is "dust" or "subtledust" ? forward * (_updates * 2f) : Vector3.Zero);
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye; camera.Yaw = MathF.Atan2(forward.X, forward.Z); camera.Pitch = 0;
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
    }

    public override void Draw(GameTime gameTime)
    {
        if (!_started) return;
        var (effect, heading) = scenes[_scene];
        if (++_frames < 8 || _watch.Elapsed.TotalSeconds - _sceneAt < Settle(effect)) return;
        Save($"{tier}-{effect}-{heading:0}");
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            short sector = world.Ships[world.MyShipId!.Value].SectorId;
            if (effect == "smoke") world.Apply(new MissileDestroyed { MissileId = 22000, ClusterId = sector });
            if (effect == "mines") world.Apply(new MineDestroyed { MineId = 23000, ClusterId = sector });
            world.PruneExpiredExplosions(Environment.TickCount64 + 600_000);
            foreach (var c in world.Chaff) { c.StartClientSeconds -= 600; c.ReceivedLocalMs -= 600_000; }
        }
        _started = false;
        if (++_scene == scenes.Length) { _scene--; Console.WriteLine("BB1_PROOF_DONE"); game.Exit(); }
    }

    private void Save(string name)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height]; gd.GetBackBufferData(pixels);
        int lit = 0, x0 = width, x1 = -1, y0 = height, y1 = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i].A = 255;
            if (pixels[i].R + pixels[i].G + pixels[i].B <= 45) continue;
            lit++; int x = i % width, y = i / width;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        }
        Console.WriteLine($"[bb1] {name}: lit={lit} box={x1 - x0 + 1}x{y1 - y0 + 1}");
        using var texture = new Texture2D(gd, width, height); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + ".png"));
        texture.SaveAsPng(file, width, height);
    }
}

/// <summary>Every renderer that builds camera-facing quads, one quad dead ahead, measured on screen.</summary>
sealed class Sweep : Game
{
    private const int Size = 1024;
    private readonly GraphicsDeviceManager _graphics;
    public Sweep() => _graphics = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 240 };

    protected override void Draw(GameTime gameTime)
    {
        var gd = GraphicsDevice;
        var assets = new Allegiance.ClientCore.MonoGame.Assets.DirectoryAssetSource(ExternalPaths.Require(ExternalResourceKind.Artwork));
        using var white = new Texture2D(gd, 1, 1); white.SetData([Color.White]);
        using var target = new RenderTarget2D(gd, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24);
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver2, 1, .1f, 10000);
        using var batcher = new ParticleBillboardBatcher(gd);
        using var lod = new ShipLodSpriteRenderer(gd);
        lod.RegisterTexture("quad", white);
        var chaffStem = ChaffModelSource.DefaultStem;
        using var chaff = new ChaffRenderer(gd, new Dictionary<string, Texture2D> { [chaffStem] = Copy(gd) });
        using var mine = new MineRenderer(gd, new MdlTexture(1, 1, [255, 255, 255, 255]));
        using var explosion = new ExplosionRenderer(gd, ExplosionAssets.Load(gd, assets));
        using var dust = new AmbientDustRenderer(gd, assets);
        // Type 1 0.85 s in: its shock ring has outgrown the fireballs, which sit at fixed places in the world.
        var blast = new ExplosionEntity { Type = 1, ClusterId = 1, Position = SimVec.Zero, Velocity = SimVec.Zero, ReceivedLocalMs = 0 };
        // A mine's decals also sit at fixed places in the world, all within its radius: next to nothing here.
        (string Name, Action<Vector3, Matrix> Draw)[] kinds =
        [
            ("batcher (smoke, sparks, trails, glow, strobes, warp)", (f, v) => batcher.Draw([new ParticleBillboard(f * 3, 1, Color.White, 0)], white, v, projection)),
            ("distant-ship sprite", (f, v) => lod.Draw([new FarSprite("quad", f * 3, 1, Color.White, 0)], v, projection)),
            ("explosion ring", (f, v) => explosion.Draw([blast], 1, 850, -f * 100, v, projection)),
            ("chaff", (f, v) => chaff.Draw(f * 3, 1, chaffStem, 0, v, projection)),
            ("mine", (f, v) => mine.DrawCloud(f * 3, .001f, 1, 1, Vector3.Zero, v, projection)),
            ("dust", (f, v) => dust.Draw([new AmbientDustView(new SimVec(f.X * 3, f.Y * 3, f.Z * 3), 1, Vector3.One)], Vector3.Zero, v, projection)),
        ];
        var poses = Enumerable.Range(0, 24).Select(i => (Yaw: i * 15f, Pitch: 0f, Roll: 0f))
            .Concat([(45, 30, 0), (45, 0, 40), (135, -50, 25), (225, 70, -60), (300, -20, 110)]).ToArray();
        foreach (var (name, draw) in kinds)
        {
            var sizes = new List<(int W, int H)>();
            foreach (var (yaw, pitch, roll) in poses)
            {
                var turn = Matrix.CreateFromYawPitchRoll(MathHelper.ToRadians(yaw), MathHelper.ToRadians(pitch), MathHelper.ToRadians(roll));
                var forward = Vector3.TransformNormal(Vector3.Forward, turn);
                gd.SetRenderTarget(target); gd.Clear(Color.Black);
                draw(forward, Matrix.CreateLookAt(Vector3.Zero, forward, Vector3.TransformNormal(Vector3.Up, turn)));
                gd.SetRenderTarget(null);
                sizes.Add(Box(target));
            }
            int gone = sizes.RemoveAll(s => s.W <= 0);
            Console.WriteLine($"[bb1] sweep {name}: width {sizes.Min(s => s.W)}-{sizes.Max(s => s.W)} px, height {sizes.Min(s => s.H)}-{sizes.Max(s => s.H)} px over {poses.Length} poses, not visible in {gone}");
        }
        Exit();
    }

    private static Texture2D Copy(GraphicsDevice gd) { var t = new Texture2D(gd, 1, 1); t.SetData([Color.White]); return t; }

    private static (int, int) Box(RenderTarget2D target)
    {
        var pixels = new Color[Size * Size]; target.GetData(pixels);
        int x0 = Size, x1 = -1, y0 = Size, y1 = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].R + pixels[i].G + pixels[i].B < 24) continue;
            int x = i % Size, y = i / Size;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        }
        return (x1 - x0 + 1, y1 - y0 + 1);
    }
}
