// AS2 — remodelled asteroids through the real Game1 frame loop, on a fixed replay clock.
//
//   as2-rock-proof check                                    the rules on real GL, with a made-up pack (needs no artwork)
//   as2-rock-proof shots OUT_DIR WxH [classic|pbr|off]      pictures: seven rocks, both switches, pane, command view
//   as2-rock-proof frames OUT_FILE [on|off|none]            SHA-256 of frames of one scene (none = flag not named)
//   as2-rock-proof identity OUT_FILE on|off [STEP]          the recorded battle: everything the game knows, one line per drawn frame
//   as2-rock-proof cost quiet|full|ships WxH [classic|pbr [PICTURE]]  frame time with the flag off and on, interleaved
//   as2-rock-proof live OUT_DIR on|off|flight               a real match on a loopback server; flight = switched on after launch
//   as2-rock-proof memory                                   graphics memory per rock
//
// Run from the repository root; needs ALLEGIANCE_ARTWORK_PATH, and ALLEGIANCE_REMODEL_PACK_PATH for the flag to do
// anything. `frames` and `identity` name no AS2 type, so with -p:BaseTree=true they also build against the older tree.
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

internal static partial class Program
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] Rocks = ["bgrnd03", "bgrnd05", "bgrnd51", "bgrnd52", "bgrnd53", "bgrnd55", "bgrnd56"];
    private static Game1 _game = null!;
    private static bool _hud;

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private static T Get<T>(string name) => (T)Info(name).GetValue(_game)!;
    private static void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private static ConnectionSession Session => Get<ConnectionSession>("_session");
    private static BattleReplay Replay => Get<BattleReplay>("_benchReplay");

    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string work = Path.GetFullPath(Path.Combine(".scratch", "as2", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(work);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "as2-player.json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(work, "hud.json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        try
        {
            switch (args.FirstOrDefault())
            {
#if !BASE_TREE
                case "live": Live(work, args); break;
                case "check": using (var check = new RockCheck(work)) check.Check(); break;
#endif
                case "shots": Shots(work, args); break;
                case "frames": Frames(work, args); break;
                case "identity": Identity(work, args); break;
                case "cost": Cost(work, args); break;
                case "memory": Memory(work); break;
                default: Console.Error.WriteLine("see the top of Program.cs"); return 2;
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { _game?.Dispose(); Directory.Delete(work, true); }
    }

    private static void Start(string work, string size, string? visuals, string replay)
    {
        string[] wh = size.Split('x');
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        _game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, WindowWidth = int.Parse(wh[0]), WindowHeight = int.Parse(wh[1]), VisualsOverride = visuals,
            Benchmark = BenchmarkCommand.Parse(["--benchmark", "replay:" + replay]),
            AssetSource = new DirectoryAssetSource(ExternalPaths.Resolve(ExternalResourceKind.Artwork))
        });
        _game.Content.RootDirectory = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
        for (int i = 0; i < 12; i++) Frame();
    }

    private static readonly PropertyInfo Overlay = typeof(ClientFrameTelemetry).GetProperty(nameof(ClientFrameTelemetry.Overlay))!;

    private static void Frame()
    {
        Set("_hudHidden", !_hud);
        // It prints wall-clock timings.
        if (Info("_frameTelemetry").GetValue(_game) is { } telemetry) Overlay.SetValue(telemetry, "");
        _game.RunOneFrame();
    }

    private static Point Size => new(_game.GraphicsDevice.PresentationParameters.BackBufferWidth, _game.GraphicsDevice.PresentationParameters.BackBufferHeight);

    private static Color[] Grab()
    {
        var pixels = new Color[Size.X * Size.Y];
        _game.GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    private static string Hash<T>(T[] data) where T : struct => Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(data.AsSpan())));

    private static void Save(string path, Color[] pixels, int width)
    {
        using var image = new Texture2D(_game.GraphicsDevice, width, pixels.Length / width);
        image.SetData(pixels);
        using var file = File.Create(path);
        image.SaveAsPng(file, width, image.Height);
    }

    private static Color[] Crop(Color[] from, int width, Rectangle area)
    {
        var result = new Color[area.Width * area.Height];
        for (int y = 0; y < area.Height; y++) Array.Copy(from, (area.Y + y) * width + area.X, result, y * area.Width, area.Width);
        return result;
    }

    /// <summary>Tiles of one size, left to right, then down, a black line between them.</summary>
    private static (Color[] Pixels, int Width) Sheet(List<Color[]> tiles, int tileWidth, int columns, int zoom = 1)
    {
        int tileHeight = tiles[0].Length / tileWidth, w = tileWidth * zoom + 2, h = tileHeight * zoom + 2;
        int width = columns * w, rows = (tiles.Count + columns - 1) / columns;
        var sheet = Enumerable.Repeat(Color.Black, width * rows * h).ToArray();
        for (int t = 0; t < tiles.Count; t++)
            for (int y = 0; y < tileHeight * zoom; y++)
                for (int x = 0; x < tileWidth * zoom; x++)
                    sheet[(t / columns * h + y) * width + t % columns * w + x] = tiles[t][y / zoom * tileWidth + x / zoom];
        return (sheet, width);
    }

    private static (Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up, Matrix Projection) Camera()
    {
        var (view, projection, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        return (eye, new(-view.M13, -view.M23, -view.M33), new(view.M11, view.M21, view.M31), new(view.M12, view.M22, view.M32), projection);
    }

    private static DataAsteroidIGC Rock(string model, short id, Vector3 at, short radius, float turn = 0, float spin = 0)
    {
        var row = Enumerable.Range(0, NativeAsteroidTypes.Count).Select(NativeAsteroidTypes.GetTypeDefaults).First(r => r.ModelName == model);
        return new DataAsteroidIGC(10f, [at.X, at.Y, at.Z], [0f, 1f, 0f], [MathF.Sin(turn), 0f, -MathF.Cos(turn)],
            [0f, 1f, 0f, spin], row.OreMax * 100, row.OreMax * 100, row.Capabilities, id, 100f, radius, model, "", row.IconName, 1, row.Prefix + id, 255);
    }

    private static void Put(DataAsteroidIGC rock) { lock (Session.Gate) Session.World.Apply(new ExportAsteroid { Asteroid = rock }); }

    /// <summary>Straight from the table: this replay has no mission, and without one the client ignores AsteroidDestroyed.</summary>
    private static void Clear()
    {
        lock (Session.Gate) ((IDictionary)Session.World.Asteroids).Clear();
    }

    /// <summary>Where on the screen a rock stands alone, clear of the player's ship.</summary>
    private static readonly Vector2 Spot = new(-.4f, .3f);

    private static void PutAlone(string model, short radius, float pixels)
    {
        Clear();
        var cam = Camera();
        // Its pixel size follows the true distance, so step out along the ray to the spot.
        var ray = Vector3.Normalize(cam.Forward + cam.Right * (Spot.X / cam.Projection.M11) + cam.Up * (Spot.Y / cam.Projection.M22));
        Put(Rock(model, 100, cam.Eye + ray * DistanceFor(radius, pixels), radius, .6f));
    }

    private static Color[] Tile(int size) =>
        Crop(Grab(), Size.X, new((int)((Spot.X + 1) / 2 * Size.X) - size / 2, (int)((1 - Spot.Y) / 2 * Size.Y) - size / 2, size, size));

    /// <summary>The distance at which a rock is this many pixels across.</summary>
    private static float DistanceFor(float radius, float pixels) => radius * Camera().Projection.M22 * Size.Y / pixels;

    private static void Light(string mode)
    {
        dynamic settings = Get<object>("_upscaling");
        settings.HdTextures = mode != "off"; settings.HdPbr = mode == "pbr";
        typeof(Game1).GetMethod("SyncHdMaterialMode", Hidden)!.Invoke(_game, null);
    }

    private static void Turn(bool on) => Get<VisualOptions>("_visuals").SetToggle("asteroids.remodel", on);

    private static IDictionary Details => Get<IDictionary>("_rockDetails");
    /// <summary>What the rule remembers for a rock; between two limits it keeps it.</summary>
    private static void Remember(short id, int detail) =>
        Details[id] = Enum.ToObject(Details.GetType().GetGenericArguments()[1], detail);

    /// <summary>How many rocks were drawn with each mesh in the last frame.</summary>
    private static string Meshes() => string.Join(' ', Get<IEnumerable>("_drawRookDepth").Cast<ITuple>().GroupBy(r => r[5]!.ToString()).Select(g => $"{g.Key}={g.Count()}"));

    // ── pictures ──────────────────────────────────────────────────────────────

    private static void Shots(string work, string[] args)
    {
        string dir = args[1], size = args[2], light = args.ElementAtOrDefault(3) ?? "classic";
        Directory.CreateDirectory(dir);
        Start(work, size, "asteroids.remodel=on", WriteReplay(work));
        Light(light);
        string name(string what) => Path.Combine(dir, $"{what}-{light}-{size}.png");

        // Every rock alone, classic above remodelled, large and then small.
        foreach (var (pixels, label) in new[] { (Size.Y * .5f, "rocks-close"), (90f, "rocks-far") })
        {
            int tile = (int)(pixels * 1.15f);
            var tiles = new List<Color[]>();
            foreach (bool on in new[] { false, true })
                foreach (string rock in Rocks)
                {
                    Turn(on); PutAlone(rock, 200, pixels);
                    Frame(); Frame();
                    tiles.Add(Tile(tile));
                }
            var (sheet, width) = Sheet(tiles, tile, Rocks.Length);
            Save(name(label), sheet, width);
            for (int i = 0; i < Rocks.Length; i++)
                Console.WriteLine($"{label} {Rocks[i]}: mean colour classic {Mean(tiles[i])}, remodelled {Mean(tiles[i + Rocks.Length])}");
        }

        // Both switches: the same moment with the mesh on either side of it.
        Turn(true);
        foreach (var (pixels, before, after, label) in new[] { (RockDetailMiddle.Close, 1, 2, "switch-close"), (RockDetailMiddle.Classic, 0, 1, "switch-tiny") })
        {
            int tile = (int)(pixels * 1.15f);
            var tiles = new List<Color[]>[] { [], [] };
            foreach (string rock in Rocks)
            {
                // A large rock is out of view range before it is tiny.
                PutAlone(rock, (short)(pixels < 50 ? 40 : 200), pixels);
                Frame();
                for (int side = 0; side < 2; side++)
                {
                    Remember(100, side == 0 ? before : after);
                    Frame();
                    if (Convert.ToInt32(Details[(short)100]) != (side == 0 ? before : after)) throw new InvalidOperationException("the rule left the margin");
                    tiles[side].Add(Tile(tile));
                }
                var (a, b) = (tiles[0][^1], tiles[1][^1]);
                Console.WriteLine($"{label} {rock}: {pixels} px, mean difference {Difference(a, b):0.00} of 255, mean colour {Mean(a)} then {Mean(b)}");
            }
            var (sheet, width) = Sheet([.. tiles[0], .. tiles[1]], tile, Rocks.Length, pixels < 50 ? 4 : 1);
            Save(name(label), sheet, width);
        }

        // One view with every kind at several distances, flag off and on; then the same sector from the command camera.
        Clear();
        var here = Camera();
        for (int i = 0; i < 21; i++)
        {
            float distance = new[] { 1500f, 4000f, 9000f }[i / 7], side = (i % 7 - 3) * .27f + i / 7 * .06f;
            Put(Rock(Rocks[(i * 3) % 7], (short)(100 + i), here.Eye + (here.Forward + here.Right * side + here.Up * (.22f - i / 7 * .13f)) * distance, (short)(i < 7 ? 140 : 200), i));
        }
        foreach (string label in new[] { "flight", "command" })
        {
            if (label == "command")
            {
                // The benchmark's own camera only runs while it measures.
                Set("_benchReplayWarmupUntil", int.MaxValue); Set("_benchMeasuring", false);
                Set("_cameraMode", Enum.Parse(Info("_cameraMode").FieldType, "Command"));
            }
            foreach (bool on in new[] { false, true })
            {
                Turn(on);
                for (int i = 0; i < 40; i++) Frame();
                Save(name($"{label}-{(on ? "on" : "off")}"), Grab(), Size.X);
                Console.WriteLine($"{label} {(on ? "on" : "off")}: camera at {Camera().Eye}; meshes {Meshes()}");
            }
        }
        Set("_cameraMode", Enum.Parse(Info("_cameraMode").FieldType, "Chase"));
        Set("_benchMeasuring", true);

        // The target pane, in both HUD styles.
        Clear(); Frame();
        here = Camera();
        Put(Rock("bgrnd52", 100, here.Eye + here.Forward * 1800 + here.Up * 250, 200, .6f));
        _hud = true;
        var target = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
        var kind = Enum.Parse(typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!, "Asteroid");
        foreach (string skin in new[] { "classic", "modern" })
        {
            Get<Allegiance.ClientCore.MonoGame.Rendering.Skins.HudSkinSwitcher>("_hudSkins").Request(skin);
            foreach (bool on in new[] { false, true })
            {
                Turn(on);
                Set("_autoTarget", Activator.CreateInstance(target, kind, (short)100, "Si100", OrderChange.CidNone, true, (short)-1));
                for (int i = 0; i < 150; i++) Frame();
                Save(name($"target-{skin}-{(on ? "on" : "off")}"), Grab(), Size.X);
            }
        }
        Console.WriteLine("AS2_SHOTS_DONE");
    }

    /// <summary>Between the two limits of each switch in RockDetailRule.</summary>
    private static class RockDetailMiddle { public const float Close = 288, Classic = 28; }

    private static string Mean(Color[] tile)
    {
        // The rock only: the middle of the tile.
        int w = (int)Math.Sqrt(tile.Length), q = w / 4;
        var middle = Crop(tile, w, new(q, q, w - 2 * q, w - 2 * q));
        return $"({middle.Average(c => c.R):0} {middle.Average(c => c.G):0} {middle.Average(c => c.B):0})";
    }
    private static double Difference(Color[] a, Color[] b) =>
        a.Zip(b, (p, q) => (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B)) / 3d).Average();

    // ── the same frames ───────────────────────────────────────────────────────

    private static void Frames(string work, string[] args)
    {
        string flag = args.ElementAtOrDefault(2) ?? "none";
        Start(work, "960x540", flag == "none" ? null : "asteroids.remodel=" + flag, WriteReplay(work));
        var cam = Camera();
        for (int i = 0; i < 21; i++)
            Put(Rock(Rocks[i % 7], (short)(100 + i), cam.Eye + (cam.Forward + cam.Right * ((i % 7 - 3) * .27f) + cam.Up * (.22f - i / 7 * .13f)) * (1200f * (1 + i / 7 * 2)), 150, i, .2f));
        using var file = new StreamWriter(args[1]);
        foreach (string light in new[] { "off", "classic", "pbr" })
        {
            Light(light);
            for (int i = 0; i < 20; i++) { Frame(); file.WriteLine($"{light} {i} {Hash(Grab())}"); }
        }
        Console.WriteLine("AS2_FRAMES_DONE");
    }

    // ── the same game ─────────────────────────────────────────────────────────

    private static void Identity(string work, string[] args)
    {
        // Every packet is played; only every STEP-th moment is drawn and written down.
        int step = int.Parse(args.ElementAtOrDefault(3) ?? "4"), frames = 0;
        Start(work, "640x360", args[2] == "none" ? null : "asteroids.remodel=" + args[2], Path.GetFullPath("data/benchmarks/battle.alr"));
        // The recording's sectors hold the map's own rocks. These add every remodelled model, and one is destroyed on the way.
        lock (Session.Gate)
        {
            var own = Session.World.Ships[Session.World.MyShipId!.Value];
            for (int i = 0; i < 14; i++)
            {
                float a = i * MathF.Tau / 14;
                Put(Rock(Rocks[i % 7], (short)(20000 + i), PoseConverter.ToXna(own.Latest!.Position) + new Vector3(MathF.Cos(a) * 900, (i % 3 - 1) * 200, MathF.Sin(a) * 900), 150, i, .3f) with { ClusterId = own.SectorId });
            }
        }
        using var file = new StreamWriter(args[1]);
        int targets = 0, mined = 0, explosions = 0, drawn = 0, remodelled = 0; var ores = new Dictionary<short, float>(); int hits = 0, shots = 0; var hulls = new Dictionary<short, float>();
        long end = Replay.DurationMicroseconds * BattleReplay.FramesPerSecond / 1_000_000 - 2 * step;
        for (int i = 0; Replay.Frame < end; i++, frames++)
        {
            for (int k = 1; k < step; k++) Replay.Advance(Session);
            if (i == 300) lock (Session.Gate) Session.World.Apply(new AsteroidDestroyed { AsteroidId = 20003, ClusterId = Session.World.Asteroids[20003].ClusterId });
            if (i % 60 == 30)
                lock (Session.Gate) Session.World.Apply(new AsteroidMined { AsteroidId = 20005, BpOreFraction = (byte)(240 - i / 8 % 240) });
            Frame();
            var bytes = new MemoryStream(); var to = new BinaryWriter(bytes);
            lock (Session.Gate)
            {
                var world = Session.World;
                foreach (var (id, rock) in world.Asteroids.OrderBy(r => r.Key))
                {
                    to.Write(id); foreach (float v in rock.Position) to.Write(v); to.Write(rock.Radius); to.Write(rock.ClusterId);
                    if (!world.AsteroidLive.TryGetValue(id, out var live)) continue;
                    to.Write(live.OreFraction); to.Write(live.Fraction);
                    if (ores.TryGetValue(id, out float ore) && ore != live.OreFraction) mined++;
                    ores[id] = live.OreFraction;
                }
                explosions = Math.Max(explosions, world.Explosions.Count); shots = Math.Max(shots, world.Projectiles.Count); to.Write(world.Projectiles.Count);
                foreach (var e in world.Explosions) { to.Write(e.Type); to.Write(e.Position.X); to.Write(e.Position.Y); to.Write(e.Position.Z); }
                foreach (var ship in world.Ships.Values.OrderBy(s => s.ShipId))
                    if (ship.Latest is { } l)
                    {
                        to.Write(l.HullFraction); to.Write(l.ShieldFraction);
                        float strength = l.HullFraction + l.ShieldFraction;
                        if (hulls.TryGetValue(ship.ShipId, out float was) && strength < was) hits++;
                        hulls[ship.ShipId] = strength;
                    }
            }
            // The drawing side: placement, spin and native scale of every rock (all but the mesh choice).
            foreach (ITuple rock in Get<IEnumerable>("_drawRookDepth"))
            {
                drawn++;
                for (int k = 0; k < 5; k++)
                    if (rock[k] is Matrix m) foreach (float v in Matrix.ToFloatArray(m)) to.Write(v);
                    else to.Write(Convert.ToString(rock[k], CultureInfo.InvariantCulture)!);
                if (rock.Length > 5 && Convert.ToInt32(rock[5]) > 0) remodelled++;
            }
            // Targeting: the ordered list the target key steps through, and the nearest thing under the crosshair.
            string list = "";
            object?[] pose = [null, null, null];
            if ((bool)typeof(Game1).GetMethod("TryOwnPose", Hidden)!.Invoke(_game, pose)!)
            {
                var found = ((IEnumerable)typeof(Game1).GetMethod("CollectTargetCandidates", Hidden, [typeof(SimVec), typeof(Orientation)])!
                    .Invoke(_game, [pose[0], pose[1]])!).Cast<object>().ToArray();
                targets += found.Length;
                list = string.Join(';', found.Select(f => f.ToString()));
            }
            foreach (var contact in Get<IEnumerable>("_drawRadarContacts")) to.Write(contact.ToString()!);
            file.WriteLine($"{i} {Replay.FrameStateHash(Session)} {Hash(bytes.ToArray())} {list}");
        }
        Console.WriteLine($"AS2_IDENTITY flag={args[2]} frames={frames} rocksDrawn={drawn} remodelled={remodelled} candidates={targets} oreChanges={mined} damage={hits} mostExplosions={explosions} mostShots={shots} destroyedRockGone={!Session.World.Asteroids.ContainsKey(20003)} replayFrame={Replay.Frame}");
    }

    // ── cost ──────────────────────────────────────────────────────────────────

    private static void Cost(string work, string[] args)
    {
        int ships = args[1] == "ships" ? 199 : 0;
        Start(work, args[2], "asteroids.remodel=on", WriteReplay(work));
        Light(args.ElementAtOrDefault(3) ?? "classic");
        var cam = Camera();
        var random = new Random(1);
        int rocks = args[1] switch { "quiet" => 8, "full" => 120, _ => 40 };
        for (int i = 0; i < rocks; i++)
        {
            // Spread over the view: few near, many far, as in a sector.
            float distance = 700 + 9000 * MathF.Pow(random.NextSingle(), .7f);
            Put(Rock(Rocks[i % 7], (short)(100 + i), cam.Eye + (cam.Forward + cam.Right * (random.NextSingle() - .5f) * 1.5f + cam.Up * (random.NextSingle() - .5f) * .9f) * distance,
                (short)(i % 7 < 2 ? 300 : 150), i, .1f));
        }
        AddShips(ships);
        var times = new Dictionary<bool, List<double>> { [false] = [], [true] = [] };
        var triangles = new Dictionary<bool, long>();
        foreach (bool on in new[] { true, false })
        {
            Turn(on);
            for (int i = 0; i < 10; i++) Frame();
            if (args.ElementAtOrDefault(4) is { } picture) Save($"{picture}-{(on ? "on" : "off")}.png", Grab(), Size.X);
        }
        string meshes = "";
        var renderer = Get<NativeAsteroidRenderer>("_nativeAsteroidRenderer");
        // Off and on take turns in short blocks, so other work on the machine falls on both.
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 40 && times[true].Count < 600)
            foreach (bool on in new[] { false, true })
            {
                Turn(on);
                for (int i = 0; i < 13; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    Frame();
                    // Software GL does the drawing on other threads: wait for the picture before stopping the clock.
                    _game.GraphicsDevice.GetBackBufferData(new Rectangle(0, 0, 1, 1), new Color[1], 0, 1);
                    if (i >= 3) times[on].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);   // the first ones load
                }
                triangles[on] = Get<IEnumerable>("_drawRookDepth").Cast<ITuple>().Sum(r => Convert.ToInt32(r[5]) switch
                    { 2 => 28_000L, 1 => 7_898L, _ => renderer.GeometryFor((string)r[4]!)!.TriangleCount });
                if (on) meshes = Meshes();
            }
        foreach (var (on, list) in times)
        {
            list.Sort();
            Console.WriteLine($"AS2_COST {args[1]} {args[2]} {args.ElementAtOrDefault(3) ?? "classic"} flag={(on ? "on " : "off")} rocks={rocks} ships={ships + 1} frames={list.Count} "
                + $"median={list[list.Count / 2]:0.0} ms p95={list[list.Count * 95 / 100]:0.0} ms rockTriangles={triangles[on]} (drawn twice: depth and colour){(on ? " meshes: " + meshes : "")}");
        }
    }

    private static void Memory(string work)
    {
        Start(work, "960x540", "asteroids.remodel=on", WriteReplay(work));
        Light("pbr");
        dynamic hd = Get<object>("_hdMaterials");
        var renderer = Get<NativeAsteroidRenderer>("_nativeAsteroidRenderer");
        dynamic remodel = typeof(NativeAsteroidRenderer).GetProperty("Remodel")!.GetValue(renderer)!;
        foreach (string rock in Rocks)
        {
            (int, long) before = remodel.Loaded; long maps = hd.ResidentBytes;
            Clear();
            var cam = Camera();
            Put(Rock(rock, 100, cam.Eye + cam.Forward * 420 + cam.Up * 40, 200));
            for (int i = 0; i < 4; i++) Frame();
            (int, long) after = remodel.Loaded;
            Console.WriteLine($"AS2_MEMORY {rock}: meshes and base texture {(after.Item2 - before.Item2) / 1048576d:0.0} MiB, HD maps {((long)hd.ResidentBytes - maps) / 1048576d:0.0} MiB; "
                + $"all so far {after.Item2 / 1048576d:0.0} + {(long)hd.ResidentBytes / 1048576d:0.0} MiB for {after.Item1} rocks");
        }
    }

    /// <summary>Ships at rest in front of the camera, of both sides and many hulls.</summary>
    private static void AddShips(int count)
    {
        var cam = Camera();
        var random = new Random(2);
        short[] hulls = [.. Get<Dictionary<short, DataHullTypeIGC>>("_hullById").Keys.Order().Take(20)];
        lock (Session.Gate)
            for (short i = 0; i < count; i++)
            {
                var world = Session.World;
                short id = (short)(9000 + i);
                world.Apply(new ExportShip { ShipId = id, HullId = hulls[i % hulls.Length], SideId = (short)(i % 2), CharacterName = "Ship " + i });
                var at = cam.Eye + (cam.Forward + cam.Right * (random.NextSingle() - .5f) * 1.3f + cam.Up * (random.NextSingle() - .5f) * .7f) * (200 + 2500 * random.NextSingle());
                void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[id], value);
                With("SectorId", (short)1); With("PoseSectorId", (short)1); With("StationId", (short)-1);
                With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false);
                With("Latest", ServerShipUpdate.FromValues(id, 0, default, 0, new SimVec(at.X, at.Y, at.Z), Orientation.Identity, SimVec.Zero, [0, 0, 0], .65f, 1, 1, 1, 1, 0, 1));
            }
    }

    /// <summary>One ship at rest in sector 1.</summary>
    private static string WriteReplay(string work)
    {
        string recording = Path.Combine(work, "flight.alr");
        using var writer = new BinaryWriter(new GZipStream(File.Create(recording), CompressionLevel.Fastest));
        writer.Write("P729RPL2");
        void Packet(long us, byte[] message)
        {
            var packet = FedPacket.Pack(message);
            writer.Write(us); writer.Write(packet.Length); writer.Write(packet);
        }
        ServerShipUpdate Pose(short id, SimVec at) => ServerShipUpdate.FromValues(id, 0, default, 0, at,
            Orientation.Identity, SimVec.Zero, [0, 0, 0], .65f, 1, 1, 1, 1, 0, 1);
        Packet(0, new ExportShip { ShipId = 7, SideId = 0, HullId = 1, CharacterName = "Pilot" }.Encode());
        Packet(0, new SetCluster { Ship = Pose(7, default), SectorId = 1 }.Encode());
        Packet(590_000_000, new Ping().Encode());
        return recording;
    }
}
