using System.Collections;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = Allegiance.Core.Collision.Vector3;
using Vector3 = Microsoft.Xna.Framework.Vector3;

/// <summary>The real frame loop on a recording that holds one resting ship, as in as2-rock-proof. The camera does not depend on
/// anything this task changes, so pictures from two builds can be laid over each other.</summary>
static class Scenes
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static Game1 _game = null!;
    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private static T Get<T>(string name) => (T)Info(name).GetValue(_game)!;
    private static void Set(string name, object? value) => Info(name).SetValue(_game, value);
    /// <summary>The game's own switch: it also loads what the sky needs.</summary>
    private static void Sky(string tier) => typeof(Game1).GetMethod("SelectSkyTier", Hidden)!.Invoke(_game, [tier]);
    private static ConnectionSession Session => Get<ConnectionSession>("_session");
    private static Dictionary<short, DataHullTypeIGC> Hulls => Get<Dictionary<short, DataHullTypeIGC>>("_hullById");

    private static void Start(string work, string size)
    {
        string[] wh = size.Split('x');
        string recording = Path.Combine(work, "rest.alr");
        using (var writer = new BinaryWriter(new GZipStream(File.Create(recording), CompressionLevel.Fastest)))
        {
            writer.Write("P729RPL2");
            void Packet(long us, byte[] message) { var p = FedPacket.Pack(message); writer.Write(us); writer.Write(p.Length); writer.Write(p); }
            Packet(0, new ExportShip { ShipId = 7, SideId = 0, HullId = 1, CharacterName = "Pilot" }.Encode());
            Packet(0, new SetCluster { Ship = Pose(7, default, 0), SectorId = 1 }.Encode());
            Packet(590_000_000, new Ping().Encode());
        }
        _game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, WindowWidth = int.Parse(wh[0]), WindowHeight = int.Parse(wh[1]), VisualsOverride = "asteroids.remodel=off",
            Benchmark = BenchmarkCommand.Parse(["--benchmark", "replay:" + recording]), AssetSource = new DirectoryAssetSource(Sizes.Art),
        });
        _game.Content.RootDirectory = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
        for (int i = 0; i < 12; i++) Frame();
    }

    private static ServerShipUpdate Pose(short id, Vec at, float turn)
    {
        var facing = new Orientation(); facing.Set(new Vec(MathF.Sin(turn), 0, MathF.Cos(turn)), new Vec(0, 1, 0));
        return ServerShipUpdate.FromValues(id, 0, default, 0, at, facing, Vec.Zero, [0, 0, 0], .65f, 1, 1, 1, 1, 0, 1);
    }

    private static readonly PropertyInfo Overlay = typeof(ClientFrameTelemetry).GetProperty(nameof(ClientFrameTelemetry.Overlay))!;

    private static void Frame()
    {
        Set("_hudHidden", true);
        if (Info("_frameTelemetry").GetValue(_game) is { } telemetry) Overlay.SetValue(telemetry, "");     // wall-clock timings
        _game.RunOneFrame();
    }

    /// <summary>A camera of its own, far from the pilot's ship, looking along +Z.</summary>
    private static void FreeCamera()
    {
        Set("_benchReplayWarmupUntil", int.MaxValue); Set("_benchMeasuring", false);     // the benchmark's camera only runs while it measures
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = new Vector3(0, 6000, 0); camera.Yaw = 0; camera.Pitch = 0; camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        for (int i = 0; i < 4; i++) Frame();
    }

    private static (Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up, Matrix Projection) Camera()
    {
        var (view, projection, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        return (eye, new(-view.M13, -view.M23, -view.M33), new(view.M11, view.M21, view.M31), new(view.M12, view.M22, view.M32), projection);
    }

    private static void Rock(string model, short id, Vector3 at, short radius, float turn = 0, float spin = 0)
    {
        var facing = Orientation.Identity; Vec f = facing.GetForward(), u = facing.GetUp();
        float c = MathF.Cos(turn), s = MathF.Sin(turn); f = new(f.X * c + f.Z * s, f.Y, f.Z * c - f.X * s);
        var rock = new DataAsteroidIGC(10f, [at.X, at.Y, at.Z], [u.X, u.Y, u.Z], [f.X, f.Y, f.Z], [0f, 1f, 0f, spin], 0, 0, 0, id, 100f, radius, model, "", "meteoricon", 1, "R" + id, 255);
        lock (Session.Gate) Session.World.Apply(new ExportAsteroid { Asteroid = rock });
    }

    private static DataHullTypeIGC Hull(string model) => Hulls.Values.First(h => h.ModelName.Trim() == model);

    private static void Ship(short id, string model, Vector3 at, float turn)
    {
        lock (Session.Gate)
        {
            var world = Session.World;
            world.Apply(new ExportShip { ShipId = id, HullId = Hull(model).HullId, SideId = 0, CharacterName = "" });
            void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[id], value);
            With("SectorId", (short)1); With("PoseSectorId", (short)1); With("StationId", (short)-1);
            With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false);
            With("Latest", Pose(id, new Vec(at.X, at.Y, at.Z), turn));
        }
    }

    private static void Clear()
    {
        lock (Session.Gate)
        {
            ((IDictionary)Session.World.Asteroids).Clear();
            foreach (short id in Session.World.Ships.Keys.Where(i => i >= 9000).ToArray()) ((IDictionary)Session.World.Ships).Remove(id);
        }
    }

    /// <summary>How far the hit shape of a thing of this radius reaches along a line through its centre.</summary>
    private static float Reach(string model, float radius, Vector3 along)
    {
        var body = new Collider(null, Vec.Zero, Vec.Zero, Orientation.Identity, Sizes.Hull(model), radius, true);
        var line = new Vec(along.X, along.Y, along.Z);
        return Enumerable.Range(0, body.TrueShape).Max(part =>
        {
            float reach = float.MaxValue;
            for (int i = 0; i < 20000; i++)
            {
                double y = 1 - 2 * (i + .5) / 20000, r = Math.Sqrt(1 - y * y), a = i * Math.PI * (3 - Math.Sqrt(5));
                var n = new Vec((float)(r * Math.Cos(a)), (float)y, (float)(r * Math.Sin(a)));
                float facing = n * line, support = body.GetHullExtreme(part, n) * n;
                if (facing > 1e-3f) reach = MathF.Min(reach, support / facing); else if (support < 0) return 0f;
            }
            return reach;
        });
    }

    public static int Shots(string work, string folder, string size, string? only = null)
    {
        Directory.CreateDirectory(folder);
        Start(work, size);
        Sky("black");
        FreeCamera();
        var cam = Camera();
        bool pack = Info("_rockRemodel").GetValue(_game) is not null;
        Vector3 At(float right, float up, float ahead) => cam.Eye + cam.Forward * ahead + cam.Right * right + cam.Up * up;
        void Take(string name, int frames = 6) { for (int i = 0; i < frames; i++) Frame(); Save(Path.Combine(folder, name + ".png")); }
        void Looks(string name)
        {
            foreach (bool on in pack ? new[] { false, true } : [false])
            {
                Get<VisualOptions>("_visuals").SetToggle("asteroids.remodel", on);
                Take(name + (on ? "-remodel" : "-classic"), on ? 50 : 6);
            }
            Get<VisualOptions>("_visuals").SetToggle("asteroids.remodel", false);
        }

        if (only == "miner") { Miner(); return 0; }

        // Every kind at 200 units, five to a row, at the same distance: classic, then with the pack.
        for (int i = 0; i < Sizes.RockModels.Length; i++)
            Rock(Sizes.RockModels[i], (short)(100 + i), At((i % 5 - 2) * 430, 430 - i / 5 * 430, 2200), 200, .6f);
        Looks("kinds");
        if (only == "kinds") return 0;

        // A crowded sector.
        Clear();
        Crowd(120);
        Looks("crowd");

        // A fighter whose hit shape touches the rock's, along the line between their centres, seen from the side.
        // The ship's centre stays put on the screen, and the rock comes to it.
        foreach (string rock in new[] { "bgrnd51", "bgrnd56" })
        {
            Clear();
            var toRock = new Vector3(-cam.Right.X, -cam.Right.Y, -cam.Right.Z);
            var ship = At(18, 0, 85);
            float gap = Reach("fig30", .5f * Hull("fig30").Length, toRock), rim = Reach(rock, 100, -toRock);
            Ship(9000, "fig30", ship, 0);
            Rock(rock, 100, ship + toRock * (gap + rim), 100);
            Looks("touch-" + rock);
        }

        Miner();
        Console.WriteLine("RZ1_SHOTS_DONE" + (pack ? "" : " (no remodel pack)"));
        return 0;

        void Miner()
        {
            // The miner beside a fighter, then alone at the distances where its levels of detail are drawn.
            // ALLEGIANCE_LOD_FAR_PX=1 and ALLEGIANCE_LOD_ENTER_PX=2 keep the far sprite away, so that the coarsest level is drawn.
            Clear();
            Ship(9000, "utl19", At(-13, 0, 60), 2.5f);
            Ship(9001, "fig30", At(13, 0, 60), 2.5f);
            Take("miner-near");
            foreach (float ahead in new[] { 300f, 900f, 1500f, 2000f })
            {
                Ship(9000, "utl19", At(-13, 0, ahead), 2.5f);
                Ship(9001, "fig30", At(13, 0, ahead), 2.5f);
                Take($"miner-{ahead:0}");
                float px = ShipLod.ApplyLodBias(ShipLod.ProjectedPixelRadius(cam.Forward * ahead, .5f * Hull("utl19").Length, Get<(Matrix View, Matrix, Vector3)>("_frameCamera").Item1, cam.Projection, _game.GraphicsDevice.Viewport.Height), Get<ShipLodProfile>("_shipLodProfile"));
                var ships = Get<NativeShipRenderer>("_nativeShipRenderer");
                Console.WriteLine($"[rz1] miner at {ahead:0}: pixel radius {px:0.0}, level {ShipLod.NativeLodLevelFor(px, ships.LodPixelRadii("utl19"))} of {ships.LodLevelCount("utl19")}, far sprite {ShipLod.FarAmount(px, Get<ShipLodProfile>("_shipLodProfile")):0.00}");
            }
        }
    }

    /// <summary>Spread over the view: few near, many far, as in a sector.</summary>
    private static void Crowd(int count)
    {
        var cam = Camera(); var random = new Random(1);
        string[] models = ["bgrnd03", "bgrnd05", "bgrnd51", "bgrnd52", "bgrnd53", "bgrnd55", "bgrnd56"];
        for (int i = 0; i < count; i++)
        {
            float distance = 700 + 9000 * MathF.Pow(random.NextSingle(), .7f);
            Rock(models[i % 7], (short)(100 + i), cam.Eye + (cam.Forward + cam.Right * (random.NextSingle() - .5f) * 1.5f + cam.Up * (random.NextSingle() - .5f) * .9f) * distance, (short)(i % 7 < 2 ? 300 : 150), i, .1f);
        }
    }

    /// <summary>Old and native size take turns in short blocks of one run, so that other work on the machine falls on both. The old
    /// size is made by giving the loaded models their old radius.</summary>
    public static int Cost(string work, string size, double seconds)
    {
        Start(work, size);
        Sky("black");
        FreeCamera();
        var pixels = new Color[_game.GraphicsDevice.PresentationParameters.BackBufferWidth * _game.GraphicsDevice.PresentationParameters.BackBufferHeight];
        Color[] Grab() { _game.GraphicsDevice.GetBackBufferData(pixels); return (Color[])pixels.Clone(); }
        var empty = Grab();
        Crowd(120);
        for (int i = 0; i < 5; i++) Frame();
        var rocks = Get<NativeAsteroidRenderer>("_nativeAsteroidRenderer");
        var radius = typeof(NativeShipRenderer.NativeShipGeometry).GetProperty("MaxVertexRadius")!;
        var models = Sizes.RockModels.Select(m => rocks.GeometryFor(m)!).Select(g => (Model: g, Now: g.MaxVertexRadius, Was: g.MeshRadius)).ToArray();
        var times = new List<double>[] { [], [] }; var covered = new double[2]; var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
            for (int side = 0; side < 2; side++)
            {
                foreach (var m in models) radius.SetValue(m.Model, side == 0 ? m.Was : m.Now);
                for (int i = 0; i < 12; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    Frame();
                    // Software GL draws on other threads: wait for the picture before stopping the clock.
                    _game.GraphicsDevice.GetBackBufferData(new Rectangle(0, 0, 1, 1), new Color[1], 0, 1);
                    if (i >= 2) times[side].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }
                if (covered[side] == 0) covered[side] = 100d * Grab().Zip(empty).Count(p => p.First.PackedValue != p.Second.PackedValue) / pixels.Length;
            }
        for (int side = 0; side < 2; side++)
        {
            var list = times[side]; list.Sort();
            Console.WriteLine($"RZ1_COST {size} 120 rocks, {(side == 0 ? "old size   " : "native size")}: frames {list.Count}, fastest tenth under {list[list.Count / 10]:0.0} ms, median {list[list.Count / 2]:0.0} ms, p95 {list[list.Count * 95 / 100]:0.0} ms, rocks change {covered[side]:0.0} % of the picture");
        }
        return 0;
    }

    private static void Save(string path)
    {
        var gd = _game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height];
        gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var image = new Texture2D(gd, width, height);
        image.SetData(pixels);
        using var file = File.Create(path);
        image.SaveAsPng(file, width, height);
        Console.WriteLine("[rz1] " + Path.GetFileName(path));
    }
}
