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

// BB3 — the shock ring around the Volumetric fireballs, in the real Game1 flight window. Same frozen-server harness as
// bb2-shock-ring-proof, with the two Volumetric techniques, HD lighting and bloom, the ejecta look and frame times.
// It names nothing that BB3 added, so it also builds against an older tree for the "before" pictures.
//
//   bb3-volumetric-ring-proof <out-dir> native|enhanced|raymarch|displaced [WxH] [hd] [ejecta] [cockpit]
//                             [what=fighter,station,...] [from=above,45,side,below,inside] [age=0.7] [tag=name]
//       One picture per object and camera. Prints how many pixels are lit, how many are white, and the box they fill.
//   bb3-volumetric-ring-proof perf raymarch|displaced [WxH] [hd] [ejecta] [seconds=30]
//       Ten blasts at once, held at 0.5 s. Where the tree draws the ring, it is switched off and on every 10 frames, so
//       both arms see the same load from other programs. Prints the median and mean frame time of each arm.
//   bb3-volumetric-ring-proof check raymarch|displaced [WxH] [hd] [ejecta]
//       For BB3VolumetricRingTests: a station and an asteroid blast, each with the ring switched off and on. The station's
//       must gain a ring and the asteroid's must have none.
//
// Run from the repository root, under xvfb-run or with SDL_VIDEODRIVER=offscreen.
string Option(string key, string otherwise) =>
    args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
bool perf = args[0] == "perf", check = args[0] == "check";
string output = perf || check ? "" : Path.GetFullPath(args[0]), tier = args[1];
bool hd = args.Contains("hd"), ejecta = args.Contains("ejecta"), cockpit = args.Contains("cockpit");
var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x')) ?? "1920x1080").Split('x').Select(int.Parse).ToArray();
float age = float.Parse(Option("age", perf ? "0.5" : "0.7"), System.Globalization.CultureInfo.InvariantCulture);
if (output != "") Directory.CreateDirectory(output);
string work = Directory.CreateTempSubdirectory("bb3-").FullName;   // the player's own files stay out of it
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
if (perf) Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin",
    new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "BB3 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "BB3 proof",
    WindowWidth = size[0], WindowHeight = size[1], OwnShipPrediction = false,
    EffectsRequested = tier switch { "native" => EffectsQuality.Native, "enhanced" => EffectsQuality.Enhanced, _ => EffectsQuality.Volumetric },
    VolumetricTech = tier == "displaced" ? VolumetricTechnique.DisplacedSphereB : VolumetricTechnique.RaymarchA,
    EffectsDetail = hd ? EffectsDetail.High : EffectsDetail.Medium, BloomOverride = hd ? true : null,
    VisualsOverride = $"explosions.ejecta={(ejecta ? "on" : "off")},cockpit-interior={(cockpit ? "on" : "off")}" + (args.Contains("thick") ? ",stationRing.look=a" : ""),
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var scenes = perf ? [("ten", "45")] : check ? [("station", "45"), ("asteroid", "45")] : Option("what", "fighter,station").Split(',')
    .SelectMany(o => Option("from", "above,45,side").Split(',').Select(f => (o, f))).ToArray();
game.Components.Add(new Proof(game, server.Missions[0].Core, output, tier + Option("tag", ""), age, hd, ejecta, scenes,
    perf ? float.Parse(Option("seconds", "30")) : 0f, tier is "raymarch" or "displaced", check,
    () => { stop.Cancel(); ticker.Join(); }));
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }

sealed class Proof(Game1 game, StaticCore core, string output, string tier, float age, bool hd, bool ejecta,
    (string Object, string From)[] scenes, float perfSeconds, bool volumetric, bool check, Action freeze) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Vector3 Origin = new(0, 6000, 0);
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private bool _frozen, _placed;
    private int _scene, _frames;
    private static FieldInfo? Info(string name) => typeof(Game1).GetField(name, Hidden);
    private T Get<T>(string name) => (T)Info(name)!.GetValue(game)!;
    private void Set(string name, object? value) => Info(name)!.SetValue(game, value);
    /// <summary>The game's own switch: it also loads what the sky needs.</summary>
    private void Sky(string tier) => typeof(Game1).GetMethod("SelectSkyTier", Hidden)!.Invoke(game, [tier]);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > 150) throw new TimeoutException($"BB3 proof timed out at scene {_scene}");
        if (check) Set("_gameSeconds", 10d);   // or the churning fire would count as a difference
        // Software rendering is slow: keep the tier and its quality where a graphics card would have them.
        Set("_volBudgetSum", 0d); Set("_volBudgetCount", 0d); Set("_volBudgetWindow", 0d);
        (Info("_volumetricRenderer")?.GetValue(game) as VolumetricRenderer)?.Budget.Reset();
        (Info("_volumetricNearRenderer")?.GetValue(game) as VolumetricRenderer)?.Budget.Reset();
        if (Get<object>("_state").ToString() != "Flying") return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen) { freeze(); _frozen = true; }
            var (what, from) = scenes[_scene];
            Aim(own, what, from);
            if (!_placed) { Place(world, own, what); _placed = true; _frames = 0; }
            // A long stall can let held blasts expire: put them back, and leave those frames out of the timing.
            if (perfSeconds > 0f && world.Explosions.Count != 10)
            {
                Console.WriteLine($"[bb3] {world.Explosions.Count} of 10 blasts left at frame {_frames}: replaced");
                world.PruneExpiredExplosions(Environment.TickCount64 + 600_000);
                Place(world, own, what); _skip = 20;
            }
            long now = Environment.TickCount64;
            foreach (var e in world.Explosions) e.ReceivedLocalMs = now - (long)(age * 1000f);
        }
    }

    private static int TypeOf(string what) => what switch
    {
        "mine" => ExplosionType.Mine, "missile" => ExplosionType.Missile, "bigship" => ExplosionType.BigShip,
        "station" => ExplosionType.SmallStation, "asteroid" => ExplosionType.Asteroid, "bigstation" => ExplosionType.LargeStation,
        _ => ExplosionType.SmallShip,
    };

    private void Place(ClientWorld world, ShipEntity own, string what)
    {
        void Blast(int type, Vector3 at)
        {
            world.Apply(new ExplosionEvent { Type = type, ClusterId = own.SectorId, Position = S(at), Velocity = SimVec.Zero, Scale = 35 });
            // A level body turned 30 degrees, so its plane is the horizontal one. BB2 proves how a blast finds its object.
            world.Explosions[^1].RingAxes = new(new SimVec(-0.5f, 0, -0.8660254f), new SimVec(0.8660254f, 0, -0.5f));
        }
        if (what != "ten") { Blast(TypeOf(what), Origin); return; }
        for (int i = 0; i < 10; i++)
            Blast(i % 5 == 4 ? ExplosionType.BigShip : ExplosionType.SmallShip, Origin + new Vector3((i % 5 - 2) * 130, 0, (i / 5 - 0.5f) * 220));
    }

    private void Aim(ShipEntity own, string what, string from)
    {
        Set("_briefingDismissed", true); Set("_hideHud", true); Sky("black");
        Get<VisualOptions>("_visuals").SetToggle(VisualFlags.SubtleDustKey, false);
        float pitch = from switch
        {
            "above" => -MathHelper.PiOver2 + 0.02f, "side" => 0f, "below" => MathHelper.PiOver4, "inside" => -0.3f, _ => -MathHelper.PiOver4
        };
        var preset = ExplosionPresets.For(TypeOf(what));
        float distance = what switch { "ten" => 600, "station" => 1500, "fighter" => 130, _ => MathF.Max(preset.RadiusShockWave, preset.RadiusExplosion) * 1.86f };
        // Within the ring as it is at this age, and outside the middle of the fireball.
        if (from == "inside") distance = MathF.Max(preset.RadiusShockWave * age * 0.75f, 4f);
        var forward = new Vector3(0, MathF.Sin(pitch), -MathF.Cos(pitch));
        var eye = Origin - forward * distance;
        var hidden = new Ship(own.ShipId, core.HullTypes[own.HullId], S(eye - forward * 2000), SimVec.Zero, Orientation.Identity);
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(own, ServerShipUpdate.FromModel(own.ShipId, hidden, own.Latest!.Time));
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye; camera.Yaw = MathF.PI; camera.Pitch = pitch;
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
    }

    public override void Draw(GameTime gameTime)
    {
        if (!_frozen || !_placed) return;
        ++_frames;
        if (perfSeconds > 0f) { Time(); return; }
        if (check) { Check(); return; }
        if (_frames < 8) return;
        var (what, from) = scenes[_scene];
        Save($"{tier}{(hd ? "-hd" : "")}{(ejecta ? "-ejecta" : "")}-{what}-{from}");
        Clear();
        if (++_scene == scenes.Length) { _scene--; Finish(); }
    }

    private void Clear()
    {
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate) session.World.PruneExpiredExplosions(Environment.TickCount64 + 600_000);
        _placed = false;
    }

    private void Finish()
    {
        if (volumetric && Get<EffectsQuality>("_effectsQuality") != EffectsQuality.Volumetric) throw new InvalidOperationException("the Volumetric tier fell back");
        Console.WriteLine("BB3_PROOF_DONE");
        game.Exit();
    }

    private readonly List<double> _with = [], _without = [];
    private readonly Stopwatch _frame = new();
    private double _perfStart;
    private object? _ring;
    private bool _off;
    private int _skip;

    private void Time()
    {
        // Reading one pixel back makes the frame wait until it has really been drawn.
        game.GraphicsDevice.GetBackBufferData(new Rectangle(0, 0, 1, 1), new Color[1], 0, 1);
        double ms = _frame.Elapsed.TotalMilliseconds;
        _frame.Restart();
        const int Block = 10;
        var field = Info("_shockRings");
        if (_frames == 30) { _perfStart = _watch.Elapsed.TotalSeconds; _ring = field?.GetValue(game); }
        if (_frames <= 30) return;
        int at = (_frames - 31) % Block;
        if (_skip > 0) _skip--;
        else if (at > 1) (_off || field is null ? _without : _with).Add(ms);   // the first two frames straddle the switch
        if (at == Block - 1 && field is not null) { _off = !_off; Set("_shockRings", _off ? null : _ring); }
        if (_watch.Elapsed.TotalSeconds - _perfStart < perfSeconds) return;
        foreach (var (name, list) in new[] { ("ring", _with), ("no ring", _without) })
        {
            if (list.Count == 0) continue;
            list.Sort();
            Console.WriteLine($"[bb3] perf {tier}{(hd ? " hd" : "")}{(ejecta ? " ejecta" : "")} {name}: frames={list.Count} " +
                $"median={list[list.Count / 2]:0.00} ms mean={list.Average():0.00} ms p10={list[list.Count / 10]:0.00} ms");
        }
        Finish();
    }

    private Color[]? _plain;

    private void Check()
    {
        if (_frames == 1) { _ring ??= Get<object>("_shockRings"); Set("_shockRings", null); }
        if (_frames is not (8 or 11)) return;
        var gd = game.GraphicsDevice;
        var pixels = new Color[gd.PresentationParameters.BackBufferWidth * gd.PresentationParameters.BackBufferHeight];
        gd.GetBackBufferData(pixels);
        if (_frames == 8) { _plain = pixels; Set("_shockRings", _ring); return; }
        int brighter = 0;
        for (int i = 0; i < pixels.Length; i++)
            if (pixels[i].R - _plain![i].R > 8) brighter++;
        float share = brighter / (float)pixels.Length;
        string what = scenes[_scene].Object;
        // Smoke moves a little between two frames, so for the asteroid the count of rings decides, not the pixels.
        int rings = ((System.Collections.ICollection)_ring!.GetType().GetProperty("Rings")!.GetValue(_ring)!).Count;
        Console.WriteLine($"[bb3] check {tier} {what}: rings={rings}, {share:P2} of the picture is brighter with them switched on");
        if (what == "station" ? rings != 1 || share < 0.03f : rings != 0) throw new InvalidOperationException($"wrong ring for a {what} blast");
        Clear();
        if (++_scene == scenes.Length) { _scene--; Console.WriteLine("BB3_CHECK_PASS"); Finish(); }
    }

    private void Save(string name)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height]; gd.GetBackBufferData(pixels);
        int lit = 0, white = 0, x0 = width, x1 = -1, y0 = height, y1 = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i].A = 255;
            if (Math.Min(pixels[i].R, Math.Min(pixels[i].G, pixels[i].B)) >= 235) white++;
            if (pixels[i].R + pixels[i].G + pixels[i].B <= 45) continue;
            lit++; int x = i % width, y = i / width;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        }
        Console.WriteLine($"[bb3] {name} {width}x{height}: lit={lit} white={white} box={x1 - x0 + 1}x{y1 - y0 + 1}");
        using var texture = new Texture2D(gd, width, height); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, $"{name}-{width}.png"));
        texture.SaveAsPng(file, width, height);
    }
}
