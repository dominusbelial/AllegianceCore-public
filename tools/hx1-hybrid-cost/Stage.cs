using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using DataStationIGC = Allegiance.Core.DataStationIGC;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>The real game on a fixed 60 Hz clock, with a sector to put blasts into.</summary>
internal sealed class Stage : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public const int WarmFrames = 60;
    public Game1 Game { get; }
    public int Width { get; }
    public int Height { get; }
    public string Detail { get; }
    public string Msaa { get; }
    public bool Battle { get; }
    private readonly object? _telemetry;
    /// <summary>How long the game has been running when a scene begins.</summary>
    public double? Clock { get; init; }
    private Scene? _scene;
    private Random _random = new(1);

    public T Field<T>(string name) => (T)(typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).GetValue(Game)!;
    /// <summary>What the near-quality fire of the last frame consisted of.</summary>
    public VolumetricRenderer? Fire => (VolumetricRenderer?)typeof(Game1).GetField("_volumetricNearRenderer", Hidden)!.GetValue(Game);
    public void Set(string name, object? value) => (typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).SetValue(Game, value);
    public object? Call(string name, params object?[] args)
        => (typeof(Game1).GetMethods(Hidden).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == args.Length) ?? throw new MissingMethodException(name)).Invoke(Game, args);

    public Stage(string work, int width, int height, string detail, string msaa, string visuals, string battle)
    {
        (Width, Height, Detail, Msaa, Battle) = (width, height, detail, msaa, battle.Length > 0);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        foreach (string name in new[] { "GRAPHICS", "HUD", "PLAYER" }) Environment.SetEnvironmentVariable($"ALLEGIANCE_{name}_SETTINGS", Path.Combine(work, name.ToLowerInvariant() + ".json"));
        // The remodelled ships take the light of explosions, the original ones do not: with ALLEGIANCE_REMODEL_PACK_PATH show those, with detailed lighting.
        if (Environment.GetEnvironmentVariable("ALLEGIANCE_REMODEL_PACK_PATH") is { Length: > 0 })
        {
            File.WriteAllText(Path.Combine(work, "player.json"), "{\"ShipLook\":\"remodelled\"}");
            File.WriteAllText(Path.Combine(work, "graphics.json"), $"{{\"HdTextures\":true,\"HdPbr\":true,\"Effects\":\"{detail}\"}}");
        }
        Environment.SetEnvironmentVariable("ALLEGIANCE_BENCHMARK_CONFIG", Path.Combine(work, "benchmark.json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_KEYMAP", Path.Combine(work, "keymap.json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{config}/net10.0/Content");
        // The shaders are looked for beside the program.
        string beside = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!Directory.Exists(beside)) Directory.CreateSymbolicLink(beside, content);
        FirstSurface(width, height);
        if (battle.Length == 0) WriteReplay(battle = Path.Combine(work, "alone.alr"));
        Game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, WindowWidth = width, WindowHeight = height,
            EffectsRequested = EffectsQuality.Volumetric, EffectsDetail = Enum.Parse<EffectsDetail>(detail),
            SkyTier = "procedural", SkyTierGiven = true, VisualsOverride = visuals,
            Benchmark = BenchmarkCommand.Parse(["--benchmark", "replay:" + battle]),
        });
        Game.Content.RootDirectory = content;
        for (int i = 0; i < 8; i++) Game.RunOneFrame();
        // The replay's own profiler prints times on the picture and asks the card for them.
        _telemetry = Field<object?>("_frameTelemetry");
        Set("_gpuTimer", null); Set("_frameTelemetry", null);
        Field<UpscalingSettings>("_upscaling").Antialiasing = Enum.Parse<Antialiasing>(msaa);
        Set("_benchReplayWarmupUntil", int.MaxValue);
        for (int i = 0; i < 90; i++) { Frame(); Thread.Sleep(2); }
        var gd = Game.GraphicsDevice.PresentationParameters;
        if (gd.BackBufferWidth != width || gd.BackBufferHeight != height) throw new InvalidOperationException($"the picture is {gd.BackBufferWidth}x{gd.BackBufferHeight}");
        if (Field<EffectsQuality>("_effectsQuality") != EffectsQuality.Volumetric) throw new InvalidOperationException("the Volumetric tier fell back");
    }

    /// <summary>LA1 — SDL's hidden driver never resizes its surface, and MonoGame first makes it 800x480: every later pixel outside
    /// that is not drawn. This makes the first one large enough.</summary>
    private static void FirstSurface(int width, int height)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(GraphicsDeviceManager).TypeHandle);
        foreach (var (name, value) in new[] { ("DefaultBackBufferWidth", width), ("DefaultBackBufferHeight", height) })
        {
            var field = typeof(GraphicsDeviceManager).GetField(name, BindingFlags.Static | BindingFlags.Public)!;
            var write = new DynamicMethod("Write" + name, null, [typeof(int)], typeof(GraphicsDeviceManager), true);
            var il = write.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Stsfld, field); il.Emit(OpCodes.Ret);
            write.Invoke(null, [value]);
        }
    }

    public bool Flag { set => Field<VisualOptions>("_visuals").SetToggle(VisualFlags.ExplosionEjectaKey, value); }
    public BattleReplay Replay => Field<BattleReplay>("_benchReplay");
    public ConnectionSession Session => Field<ConnectionSession>("_session");
    public int At => Replay.Frame - WarmFrames;
    public VolumetricRenderer? Volumes => (typeof(Game1).GetField("_volumetricNearRenderer", Hidden)?.GetValue(Game) ?? Field<VolumetricRenderer?>("_volumetricRenderer")) as VolumetricRenderer;

    /// <summary>The whole scene from its beginning, the same every time. The next frame is <see cref="At"/> 1.</summary>
    public void Begin(Scene scene, bool flag)
    {
        _scene = null;
        Flag = flag;
        Set("_frameTelemetry", _telemetry);   // the start of a run asks for it
        Call("StartBenchmarkRun");
        Set("_frameTelemetry", null);
        Set("_benchReplayWarmupUntil", int.MaxValue);
        while (At < 0) Frame();
        if (Clock is { } clock) Set("_gameSeconds", clock);
        _scene = scene; _random = new Random(1);
    }

    public void Frame()
    {
        _scene?.Play(this, _random);
        Set("_benchMeasuring", false);   // its state hash of every frame is not part of the game
        Set("_hudHidden", true);
        // Pictures and times are those of a machine that holds its frame rate.
        Volumes?.Budget.Reset();
        Game.RunOneFrame();
    }

    public (Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up, float M22, float Aspect) Camera
    {
        get
        {
            var (view, projection, eye) = Field<(Matrix, Matrix, Vector3)>("_frameCamera");
            return (eye, new(-view.M13, -view.M23, -view.M33), new(view.M11, view.M21, view.M31), new(view.M12, view.M22, view.M32), projection.M22, projection.M22 / projection.M11);
        }
    }

    /// <summary>A blast at this distance straight ahead, moved aside by shares of the half picture.</summary>
    public void Blast(int type, float distance, float across = 0f, float upward = 0f, Vector3 velocity = default)
    {
        var c = Camera;
        var at = c.Eye + c.Forward * distance + c.Right * (across * distance * c.Aspect / c.M22) + c.Up * (upward * distance / c.M22);
        lock (Session.Gate)
        {
            var world = Session.World;
            short sector = world.TelemetrySectorOverride ?? (world.MyShipId is { } id && world.Ships.TryGetValue(id, out var own) ? own.SectorId : (short)1);
            world.Apply(new ExplosionEvent { Type = type, ClusterId = sector, Position = new(at.X, at.Y, at.Z), Velocity = new(velocity.X, velocity.Y, velocity.Z), Scale = 40 });
            world.Explosions[^1].ReceivedLocalMs = Replay.Frame * 1000L / 60;
        }
    }

    private const short FallingBase = 900;

    /// <summary>A base 1,700 units ahead loses its last hull in four seconds and is destroyed. Its kind is the first of the recorded
    /// battle; without one, where the camera stays still, a Garrison.</summary>
    public void Fall(int frame)
    {
        lock (Session.Gate)
        {
            var world = Session.World;
            short sector = world.TelemetrySectorOverride ?? (world.MyShipId is { } id && world.Ships.TryGetValue(id, out var own) ? own.SectorId : (short)1);
            if (frame == 0)
            {
                var c = Camera; var at = c.Eye + c.Forward * 1700f + c.Right * 150f;
                var like = world.Stations.Count > 0 ? world.Stations.Values.OrderBy(s => s.StationId).First()
                    : new DataStationIGC([0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 1, 1, FallingBase, 44, 255, 255, "Garrison");
                Console.WriteLine($"HX1_FALL type {like.StationTypeId}");
                world.Apply(new ExportStation { Station = like with { StationId = FallingBase, ClusterId = sector, Position = [at.X, at.Y, at.Z] } });
            }
            if (frame == 10) Thread.Sleep(3000);   // the shape of the hull is sorted on another thread; a match leaves it far more time
            if (frame <= 240 && frame % 15 == 0 && world.Stations.ContainsKey(FallingBase))
                world.Apply(new StationsUpdate { Entries = [new StationsUpdateEntry { StationId = FallingBase, BpHullFraction = (byte)(62 - frame / 4) }] });
            if (frame != 240) return;
            var place = world.Stations[FallingBase].Position;
            world.Apply(new StationDestroyed { StationId = FallingBase, Launcher = -1 });
            world.Apply(new ExplosionEvent { Type = ExplosionType.LargeStation, ClusterId = sector, Position = new(place[0], place[1], place[2]), Scale = 100 });
            world.Explosions[^1].ReceivedLocalMs = Replay.Frame * 1000L / 60;
        }
    }

    /// <summary>Where a grown blast covers this share of the picture's height.</summary>
    public float DistanceFor(int type, float share) => ExplosionPresets.For(type).RadiusExplosion * 1.4f * Camera.M22 / share;

    public Color[] Grab()
    {
        var pixels = new Color[Width * Height];
        Game.GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    /// <summary>The own ship alone in a sector.</summary>
    private static void WriteReplay(string file)
    {
        using var writer = new BinaryWriter(new GZipStream(File.Create(file), CompressionLevel.Fastest));
        writer.Write("P729RPL2");
        void Packet(long us, byte[] message)
        {
            var packet = FedPacket.Pack(message);
            writer.Write(us); writer.Write(packet.Length); writer.Write(packet);
        }
        var pose = ServerShipUpdate.FromValues(7, 0, default, 0, SimVec.Zero, Orientation.Identity, SimVec.Zero, [0, 0, 0], .65f, 1, 1, 1, 1, 0, 1);
        Packet(0, new ExportShip { ShipId = 7, SideId = 0, HullId = 1, CharacterName = "Pilot" }.Encode());
        Packet(0, new SetCluster { Ship = pose, SectorId = 1 }.Encode());
        Packet(590_000_000, new Ping().Encode());
    }

    public void Dispose() => Game.Dispose();
}

/// <summary>What explodes, where and when. <paramref name="Frames"/> are played after the start, the first
/// <paramref name="Skip"/> of them without being measured.</summary>
internal sealed record Scene(string Name, int Frames, int Skip)
{
    public static Scene Named(string name) => name switch
    {
        "battle" or "calm" => new(name, 720, 300),
        "base" => new(name, 420, 0),
        "fall" => new(name, 720, 0),
        _ => new(name, 390, 0),
    };

    public void Play(Stage stage, Random random)
    {
        if (Name == "battle") { Fight(stage, random); return; }
        if (Name == "fall") { stage.Fall(stage.At); return; }
        if (stage.At != 0 || Name == "calm") return;
        int digit = Name.AsSpan().IndexOfAnyInRange('0', '9'), count = digit < 0 ? 1 : int.Parse(Name.AsSpan(digit));
        if (Name.StartsWith("far", StringComparison.Ordinal))
            for (int i = 0; i < count; i++)
                stage.Blast(i % 10 == 9 ? ExplosionType.BigShip : ExplosionType.SmallShip, 500f + 1500f * random.NextSingle(),
                    1.5f * (random.NextSingle() - 0.5f), 1.4f * (random.NextSingle() - 0.5f));
        else if (Name.StartsWith("fill", StringComparison.Ordinal))
            for (int i = 0; i < count; i++)
                stage.Blast(ExplosionType.SmallShip, stage.DistanceFor(ExplosionType.SmallShip, 1f) * (1f + 0.15f * i), i == 0 ? 0f : 0.5f * (random.NextSingle() - 0.5f), 0f);
        else if (Name == "inside") stage.Blast(ExplosionType.BigShip, 60f);
        else if (Name == "base")
        {
            stage.Blast(ExplosionType.LargeStation, 1500f, 0.1f, 0.1f);
            for (int i = 0; i < 4; i++) stage.Blast(ExplosionType.BigShip, 1300f + 200f * i, 0.8f * (random.NextSingle() - 0.5f), 0.6f * (random.NextSingle() - 0.5f));
        }
        else throw new ArgumentException(Name);
    }

    /// <summary>Per second 4 fighters, 8 missiles and 1 mine, a large ship every other second and a base after eight; from very near
    /// to far away.</summary>
    private static void Fight(Stage stage, Random random)
    {
        int frame = stage.At;
        void Some(int type, float nearest, float farthest)
        {
            float distance = nearest * MathF.Pow(farthest / nearest, random.NextSingle());
            float a = random.NextSingle() * MathF.Tau, drift = type is ExplosionType.SmallShip ? 60f : 10f;
            stage.Blast(type, distance, 1.8f * (random.NextSingle() - 0.5f), 1.6f * (random.NextSingle() - 0.5f),
                new Vector3(MathF.Cos(a), 0.3f * MathF.Sin(3f * a), MathF.Sin(a)) * drift);
        }
        if (frame % 15 == 0) Some(ExplosionType.SmallShip, 180f, 5000f);
        if (frame % 15 is 4 or 11) Some(ExplosionType.Missile, 100f, 3000f);
        if (frame % 60 == 30) Some(ExplosionType.Mine, 200f, 3000f);
        if (frame % 120 == 45) Some(ExplosionType.BigShip, 900f, 5000f);
        if (frame == 480) stage.Blast(ExplosionType.LargeStation, 3500f, -0.3f, 0.2f);
    }
}
