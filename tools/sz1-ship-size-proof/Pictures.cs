using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using Srv = Allegiance.Server.Server;
using Vector3 = Microsoft.Xna.Framework.Vector3;

/// <summary>The real flight window on a loopback server that is frozen after logon; one ship is then placed through the client's
/// normal messages. The camera depends on the hull's length only, so pictures from two builds can be laid over each other.</summary>
static class Pictures
{
    /// <summary>One picture. <c>Around</c> and <c>Above</c> are degrees from straight behind; <c>Shots</c> holds a round at every gun.</summary>
    private sealed record Scene(string Name, string Model, float Around = 145f, float Above = 25f, bool Shots = false, float Distance = 2.9f);

    private static readonly Scene[] All =
    [
        new("pod", "utl22"), new("fighter", "fig30"), new("scout", "fig05"), new("bomber", "bom05b"), new("miner", "utl19"),
        new("constructor", "utl01"), new("carrier", "cap503"),
        new("shot-fighter", "fig30", Around: 0f, Above: 65f, Shots: true), new("shot-scout", "fig05", Around: 0f, Above: 65f, Shots: true),
        new("shot-front", "fig30", Around: 145f, Shots: true),
    ];

    public static int Run(string output, (int W, int H) size, string[]? names)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
        string local = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
        // "name" is one of the scenes above; "name=model" draws that scene with another ship; "own...=model" is the pilot's own
        // ship in the chase view.
        var scenes = names is null ? All : [.. names.Select(n => n.Split('=')).Select(n =>
        {
            var scene = All.FirstOrDefault(s => s.Name == n[0]) ?? new Scene(n[0], n[1]);
            return n.Length > 1 ? scene with { Model = n[1], Name = n[0] } : scene;
        })];
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(new Allegiance.Server.ServerConfig
        {
            ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
            Games = [new() { Name = "SZ1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        server.Missions[0].Stage = MissionStage.Started;
        using var game = new Game1(new Game1.LaunchOptions
        {
            DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "SZ1 proof",
            WindowWidth = size.W, WindowHeight = size.H, OwnShipPrediction = false, VisualsOverride = Environment.GetEnvironmentVariable("SZ1_VISUALS"),
            AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
        });
        game.Content.RootDirectory = content;
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
        ticker.Start();
        var script = new Script(game, server.Missions[0].Core, output, scenes, () => { stop.Cancel(); ticker.Join(); });
        game.Components.Add(script);
        try { game.Run(); } finally { stop.Cancel(); ticker.Join(); }
        return script.Done ? 0 : 1;
    }

    private sealed class Script(Game1 game, StaticCore core, string output, Scene[] scenes, Action freeze) : DrawableGameComponent(game)
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const short Id = 21000, Round = 1;
        private static readonly SimVec Origin = new(0, 6000, 0);
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private bool _frozen, _started;
        private double _sceneAt;
        private int _scene, _frames;
        private uint _serverTime;
        public bool Done { get; private set; }

        private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
        private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
        /// <summary>The game's own switch: it also loads what the sky needs.</summary>
        private void Sky(string tier) => typeof(Game1).GetMethod("SelectSkyTier", Hidden)!.Invoke(game, [tier]);

        public override void Update(GameTime time)
        {
            if (_watch.Elapsed.TotalSeconds > 100) { Console.WriteLine($"[sz1] timed out at scene {_scene}"); game.Exit(); return; }
            if (Done || Get<object>("_state").ToString() != "Flying") return;
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate)
            {
                var world = session.World;
                if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
                if (!_frozen) { freeze(); _frozen = true; _serverTime = own.Latest.Time; }
                if (!_started) { _sceneAt = _watch.Elapsed.TotalSeconds; _started = true; _frames = 0; }
                Place(world, own, scenes[_scene]);
            }
        }

        private void Place(ClientWorld world, ShipEntity own, Scene scene)
        {
            Set("_briefingDismissed", true); Set("_hideHud", true); Sky("black");
            var ahead = new Orientation(); ahead.Set(new SimVec(0, 0, 1), new SimVec(0, 1, 0));
            if (scene.Name.StartsWith("own", StringComparison.Ordinal))
            {
                var mine = core.HullTypes.Values.First(h => h.ModelName.Trim() == scene.Model);
                if (own.HullId != mine.HullId) typeof(ShipEntity).GetProperty("HullId")!.SetValue(own, mine.HullId);
                typeof(ShipEntity).GetProperty("Latest")!.SetValue(own, ServerShipUpdate.FromModel(own.ShipId, new Ship(own.ShipId, mine, Origin, SimVec.Zero, ahead), own.Latest!.Time));
                Set("_cameraMode", CameraMode.Chase);
                return;
            }
            // The pilot's own ship waits out of view.
            var hidden = new Ship(own.ShipId, core.HullTypes[own.HullId], Origin + new SimVec(0, 3000, 0), SimVec.Zero, Orientation.Identity);
            typeof(ShipEntity).GetProperty("Latest")!.SetValue(own, ServerShipUpdate.FromModel(own.ShipId, hidden, own.Latest!.Time));
            var hull = core.HullTypes.Values.First(h => h.ModelName.Trim() == scene.Model);
            if (!world.Ships.TryGetValue(Id, out var known) || known.HullId != hull.HullId)
                world.Apply(new ExportShip { ShipId = Id, HullId = hull.HullId, SideId = 0, CharacterName = "" });
            var ship = new Ship(Id, hull, Origin, SimVec.Zero, ahead) { Controls = new ControlData(0, 0, 0, -1f) };
            _serverTime += 16;
            world.Apply(HeavyShipsUpdate.FromShips(_serverTime, Origin, [ship]));
            if (scene.Shots)
            {
                // A fresh round each frame at the server's own muzzle point, all but standing still: where a shot leaves the ship.
                var cvh = CvhReader.Parse(File.ReadAllText(Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), scene.Model + ".cvh")));
                var guns = HullWeaponPositions.Compute(hull, cvh);
                for (int i = 0; i < hull.MaxWeapons; i++)
                    if (hull.Hardpoints[i].Fixed && guns[i].LengthSquared() > 0)
                        world.Apply(new ProjectileInstance { ProjectileTypeId = Round, LauncherId = Id, Lifespan = .02f, TimeCreate = _serverTime,
                            Position = Origin + guns[i] * ahead, Forward = ahead.GetForward(), Velocity = ahead.GetForward() });
            }
            var back = Vector3.Transform(new Vector3(0, 0, -1), Matrix.CreateRotationX(MathHelper.ToRadians(scene.Above)) * Matrix.CreateRotationY(MathHelper.ToRadians(scene.Around)));
            var target = new Vector3(Origin.X, Origin.Y, Origin.Z);
            var eye = target + back * MathF.Max(hull.Length * .5f * scene.Distance, 14f);   // the free camera draws nothing nearer than 10
            var forward = Vector3.Normalize(target - eye);
            var camera = Get<FreeCam>("_freeCam");
            camera.Position = eye;
            camera.Yaw = MathF.Atan2(forward.X, forward.Z); camera.Pitch = MathF.Asin(forward.Y);
            camera.ResetVelocity();
            Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        }

        public override void Draw(GameTime gameTime)
        {
            if (Done || !_started || ++_frames < 8 || _watch.Elapsed.TotalSeconds - _sceneAt < 1.2) return;
            var scene = scenes[_scene];
            Shot.Save(game, Path.Combine(output, scene.Name + ".png"));
            Console.WriteLine($"[sz1] {scene.Name}: {scene.Model}, rounds drawn {Get<System.Collections.ICollection>("_drawBolts").Count}");
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate) session.World.Apply(new ShipDelete { ShipId = Id, Sdr = ShipDelete.SdrTerminate });
            _started = false;
            if (++_scene == scenes.Length) { _scene--; Done = true; Console.WriteLine("SZ1_PICTURES_DONE"); game.Exit(); }
        }
    }
}

static class Shot
{
    public static void Save(Game game, string path)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height];
        gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var texture = new Texture2D(gd, width, height);
        texture.SetData(pixels);
        using var file = File.Create(path);
        texture.SaveAsPng(file, width, height);
    }
}
