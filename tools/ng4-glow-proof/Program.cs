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

// NG4 — engine glows in the real Game1 flight window (loopback logon, then the server is frozen and the
// client's ships and missile are set through its normal message path).
// Usage: ng4-glow-proof <output-directory> [scene,scene,...] | ng4-glow-proof perf | ng4-glow-proof sizes
if (args is ["sizes"]) { Sizes.Print(); return; }
if (args is ["perf"]) { using var perf = new PerfGame(); perf.Run(); return; }
string output = Path.GetFullPath(args.Length > 0 ? args[0] : ".scratch/ng4");
var all = Scene.All();
var scenes = args.Length > 1 ? args[1].Split(',').Select(n => all.Single(s => s.Name == n)).ToArray() : all;
Directory.CreateDirectory(output);
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "NG4 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "NG4 proof",
    WindowWidth = 960, WindowHeight = 540, OwnShipPrediction = false,
    EffectsRequested = EffectsQuality.Enhanced, EffectsDetail = EffectsDetail.Medium,
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
game.Components.Add(new Proof(game, server.Missions[0].Core, output, scenes, () => { stop.Cancel(); ticker.Join(); }));
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); }

/// <summary>One picture. Ships stand side by side, one per side id, all with the same thrust.</summary>
sealed record Scene(string Name, string Model, short[] Sides, float Thrust, bool Afterburner = false, bool Tint = false,
    string Sky = "", float Heading = 180f, float Distance = 4.2f, short Missile = 0, int Keys = 0, bool GlowFromThrust = false)
{
    public static Scene[] All()
    {
        var list = new List<Scene>
        {
            new("twin", "fig30", [0], 1f), new("four", "bom05b", [0], 1f), new("eight", "cap503", [0], 1f),
            new("smoke-only", "cap08", [0], 1f),
            new("missile-lit", "", [], 0, Missile: 34),
            new("sides-dark-25", "fig30", [0, 1, 2, 3, 4, 5], .25f, Tint: true), new("sides-dark-100", "fig30", [0, 1, 2, 3, 4, 5], 1f, Tint: true),
        };
        // globe10 is the brightest nebula in the artwork; the ships face its brightest part, as measured from the sky-* pictures.
        foreach (string sky in new[] { "native", "hd" })
        {
            for (int heading = 0; heading < 360; heading += 45) list.Add(new($"sky-{sky}-{heading}", "", [], 0, Sky: sky, Heading: heading));
            foreach (var (label, thrust) in new[] { ("25", .25f), ("60", .6f), ("100", 1f) })
                list.Add(new($"sides-{sky}-{label}", "fig30", [0, 1, 2, 3, 4, 5], thrust, Tint: true, Sky: sky, Heading: sky == "hd" ? 225f : 270f));
        }
        // NG4B — glow size on small, medium and capital hulls, the idle frames the glow is measured against,
        // and the thrust-forward key at zero throttle.
        short[] six = [0, 1, 2, 3, 4, 5];
        foreach (string sky in new[] { "dark", "hd" })
            list.Add(new($"sides-{sky}-0", "fig30", six, 0, Tint: true, Sky: sky == "hd" ? "hd" : "", Heading: sky == "hd" ? 225f : 180f));
        foreach (bool on in new[] { false, true })
            foreach (bool tint in new[] { false, true })
                list.Add(new($"keys-{(on ? "on" : "off")}-{(tint ? "tint" : "parity")}", "fig30", [0, 1], 0, Tint: tint,
                    Keys: ShipControlState.ForwardButton, GlowFromThrust: on));
        foreach (var (label, thrust, burner) in new[] { ("0", 0f, false), ("25", .25f, false), ("60", .6f, false), ("100", 1f, false), ("ab", 1f, true) })
            foreach (var (hull, model) in new[] { ("twin", "fig30"), ("four", "bom05b"), ("eight", "cap503") })
                foreach (bool tint in new[] { false, true })
                    list.Add(new($"size-{hull}-{label}-{(tint ? "tint" : "parity")}", model, [1], thrust, burner, tint));
        // Afterburner last: its smoke outlives the picture.
        foreach (var (label, thrust, burner) in new[] { ("25", .25f, false), ("60", .6f, false), ("100", 1f, false), ("ab", 1f, true) })
            foreach (bool tint in new[] { false, true })
                list.Add(new($"throttle-{label}-{(tint ? "tint" : "parity")}", "fig30", [0, 1], thrust, burner, tint));
        return [.. list];
    }
}

sealed class Proof(Game1 game, StaticCore core, string output, Scene[] scenes, Action freeze) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const float SettleSeconds = 1.2f;
    private static readonly SimVec Origin = new(0, 6000, 0);
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private bool _frozen, _started;
    private double _sceneAt;
    private int _scene, _frames;
    private uint _serverTime;
    private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
    private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
    private static void Property(object target, string name, object value) => target.GetType().GetProperty(name)!.SetValue(target, value);

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > 170) throw new TimeoutException($"NG4 proof timed out at scene {_scene}");
        if (Get<object>("_state").ToString() != "Flying") return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen) { freeze(); _frozen = true; _serverTime = own.Latest.Time; }
            var scene = scenes[_scene];
            if (!_started) { Begin(world, own); _sceneAt = _watch.Elapsed.TotalSeconds; _started = true; _frames = 0; }
            Place(world, own, scene);
        }
    }

    private static short Id(int index) => (short)(21000 + index);

    private void Begin(ClientWorld world, ShipEntity own)
    {
        world.Apply(new SideRoster { Sides = [.. Enumerable.Range(0, 6).Select(i =>
        {
            var c = SidePalette.ColorFor((short)i);
            return new SideRoster.SideRecord((short)i, (short)(i % 2 == 0 ? 1 : 3), 1, "Side " + i, c.R, c.G, c.B);
        })] });
        if (scenes[_scene].Missile is var type and > 0)
            world.Apply(new FireMissile { Lock = 1f, MissileTypeId = type, LauncherId = own.ShipId, ClusterId = own.SectorId, TargetId = -1,
                Entries = [new MissileLaunchData(Origin, new SimVec(0, 0, -1), SimVec.Zero, 22000)] });
    }

    private void Place(ClientWorld world, ShipEntity own, Scene scene)
    {
        Set("_briefingDismissed", true); Set("_hideHud", true);
        Set("_skyTier", scene.Sky == "" ? "black" : scene.Sky);
        if (scene.Sky != "" && world.Clusters[own.SectorId] is var cluster && cluster.PosterName != "globe10")
            world.Apply(new ExportCluster { Cluster = cluster with { PosterName = "globe10", PlanetName = "" } });
        var visuals = Get<VisualOptions>("_visuals");
        visuals.SetToggle("engine.factionTint", scene.Tint);      // unknown to older builds, which ignore it
        visuals.SetToggle("engine.glowFromThrust", scene.GlowFromThrust);
        float seconds = (float)(_watch.Elapsed.TotalSeconds - _sceneAt);
        float heading = scene.Heading * MathF.PI / 180f;
        var looking = new SimVec(MathF.Sin(heading), 0, MathF.Cos(heading));
        var facing = new Orientation(); facing.Set(looking, new SimVec(0, 1, 0));
        var right = facing.GetRight();
        float reach = 16f;
        // The pilot's own ship waits out of view.
        var hidden = new Ship(own.ShipId, core.HullTypes[own.HullId], Origin + new SimVec(0, 3000, 0), SimVec.Zero, Orientation.Identity);
        Property(own, "Latest", ServerShipUpdate.FromModel(own.ShipId, hidden, own.Latest!.Time));
        var ships = new List<Ship>();
        if (scene.Model != "")
        {
            var hull = core.HullTypes.Values.First(h => h.ModelName.Trim() == scene.Model);
            float radius = hull.Length * .5f, spacing = radius * 2.3f;
            for (int i = 0; i < scene.Sides.Length; i++)
            {
                if (!world.Ships.TryGetValue(Id(i), out var known) || known.HullId != hull.HullId || known.SideId != scene.Sides[i])
                    world.Apply(new ExportShip { ShipId = Id(i), HullId = hull.HullId, SideId = scene.Sides[i], CharacterName = "" });
                var ship = new Ship(Id(i), hull, Origin + right * ((i - (scene.Sides.Length - 1) * .5f) * spacing), SimVec.Zero, facing)
                { StateM = scene.Keys | (scene.Afterburner ? ShipControlState.AfterburnerButton : 0), Controls = new ControlData(0, 0, 0, scene.Thrust * 2f - 1f) };
                ships.Add(ship);
            }
            reach = radius * scene.Distance * MathF.Max(1f, scene.Sides.Length * .55f);
            _serverTime += 16;
            world.Apply(HeavyShipsUpdate.FromShips(_serverTime, Origin, ships));
        }
        var target = Origin;
        if (scene.Missile > 0)
        {
            target = Origin + new SimVec(0, 0, -120f * seconds);
            world.Apply(new MissileUpdate { Records = [new MissileStateRecord(22000, scene.Missile, own.SectorId, target, new SimVec(0, 0, -1))] });
            looking = new SimVec(-.75f, 0, -.65f).Normalize();
            reach = 26f;
        }
        var eye = V(target) - V(looking) * reach + Vector3.Up * reach * .28f;
        var forward = Vector3.Normalize(V(target) - eye);
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        camera.Yaw = MathF.Atan2(forward.X, forward.Z); camera.Pitch = MathF.Asin(forward.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
    }

    private static Vector3 V(SimVec v) => new(v.X, v.Y, v.Z);

    public override void Draw(GameTime gameTime)
    {
        if (!_started || ++_frames < 8 || _watch.Elapsed.TotalSeconds - _sceneAt < SettleSeconds) return;
        var scene = scenes[_scene];
        var glows = Get<List<EngineGlowView>>("_drawNozzleGlows");
        Console.WriteLine($"[ng4] {scene.Name}: glows={glows.Count} half={string.Join('/', glows.Select(g => g.HalfExtent.ToString("0.0")).Distinct())}");
        Save(scene.Name);
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            if (scene.Missile > 0) session.World.Apply(new MissileDestroyed { MissileId = 22000, ClusterId = session.World.Ships[session.World.MyShipId!.Value].SectorId });
            for (int i = 0; i < 6; i++) session.World.Apply(new ShipDelete { ShipId = Id(i), Sdr = ShipDelete.SdrTerminate });
        }
        _started = false;
        if (++_scene == scenes.Length) { _scene--; Console.WriteLine("NG4_PROOF_DONE"); game.Exit(); }
    }

    private void Save(string name)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height]; gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var texture = new Texture2D(gd, width, height); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + ".png"));
        texture.SaveAsPng(file, width, height);
    }
}
