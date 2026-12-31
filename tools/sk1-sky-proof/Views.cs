using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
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
using Vec = System.Numerics.Vector3;

/// <summary>One picture: a sector, where the pilot looks, and what is in front.</summary>
internal sealed record Shot(string Name, short Sector, Vec Forward)
{
    public string? Model { get; init; } = "fig30";
    public bool Hud { get; init; }
    public bool Fight { get; init; }
    public string Tier { get; init; } = "procedural";
    /// <summary>Degrees the ship in front is turned from flying away from the pilot, and how much of the height it fills.</summary>
    public float Turn { get; init; } = 145f;
    public float Fill { get; init; } = 0.32f;
    public Vector2 Offset { get; init; } = new(-0.28f, -0.12f);
    public Vec At { get; init; } = new(0, 0, 4000);
    /// <summary>The rocks around the planet, and the match clock of the first picture; a film runs at <see cref="ClockSpeed"/>.</summary>
    public double? Groups { get; init; }
    /// <summary>Do not wait for the full size: for checks of what exists, not of how it looks.</summary>
    public bool SmallSkyIsEnough { get; init; }

    // SU1 — for the sun's proof (Sun.cs).
    /// <summary>The new sun's flag and glare setting; null leaves both as they are.</summary>
    public bool? Sun { get; init; }
    public SunGlare Glare { get; init; } = SunGlare.Normal;
    /// <summary>SK2 — the sky's light on hulls; null leaves it as it is.</summary>
    public bool? SkyLight { get; init; }
    // SK3B — for the planets' proof (Planet.cs).
    /// <summary>The planets' flag; null leaves it as it is.</summary>
    public bool? Planet { get; init; }
    /// <summary>The sector's data instead of the map's own: another planet, another sun.</summary>
    public DataClusterIGC? Cluster { get; init; }
    /// <summary>Degrees the planet has turned, brightness of the planet, and the cheap form; null leaves the client's own.</summary>
    public double? Turned { get; init; }
    /// <summary>The map's own planet picture instead, as without a planet pack.</summary>
    public bool PlanetPicture { get; init; }
    /// <summary>The HUD seen from the cockpit instead of from behind the ship.</summary>
    public bool Inside { get; init; }
    public float? Dim { get; init; }
    /// <summary>Seconds on the planet's clock (clouds, lightning); in a film it runs at this speed, 30 pictures a second.</summary>
    public double? Clock { get; init; }
    public double ClockSpeed { get; init; } = 1;
    public double TurnPerFrame { get; init; }
    public EffectsDetail? Effects { get; init; }
    /// <summary>Lightning in the sky, with this chance; in a film it runs at real speed.</summary>
    public int? Storm { get; init; }
    /// <summary>A rock before the sun, and the match clock of the first picture; a film runs at <see cref="ClockSpeed"/>.</summary>
    public (SkyBody Body, double Clock)? Eclipse { get; init; }
    /// <summary>More ships, stations and rocks, placed from the pilot; the message id is the place in the list.</summary>
    public IReadOnlyList<Body> Bodies { get; init; } = [];
    /// <summary>A film: this many pictures, 1/30 s apart, each with its own view and bodies.</summary>
    public int Frames { get; init; }
    public Func<int, (Vec Forward, IReadOnlyList<Body> Bodies)>? Film { get; init; }
    /// <summary>The ship in <see cref="Bodies"/> that is the pilot's target.</summary>
    public int Target { get; init; } = -1;
    /// <summary>The camera of a view with the HUD, but nothing of the HUD on it.</summary>
    public bool NoMarks { get; init; }
}

/// <summary>Something in front of the pilot. <paramref name="At"/> counts from the pilot; <paramref name="Forward"/> is where it points.</summary>
internal sealed record Body(BodyKind Kind, string Model, Vec At, Vec Forward, float Radius = 0, byte Side = 1, bool Cloaked = false, float Throttle = -1f);
internal enum BodyKind { Ship, Station, Rock, Missile }

/// <summary>The real client on a real map from a loopback server that stops after logon. The pilot's ship and the ship in
/// front are then placed through the client's normal messages, so the same list gives the same views in every build.</summary>
internal static class Views
{
    /// <summary>Height of the view in these pictures (native's 50 degrees).</summary>
    public const float FieldOfView = 50f * MathF.PI / 180f;

    public static int Run(string art, string map, string output, int width, int height, IReadOnlyList<Shot> shots, bool timing = false,
        IAssetSource? assets = null, Action<Game1, Shot>? after = null)
    {
        Directory.CreateDirectory(output = Path.GetFullPath(output));
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(new Allegiance.Server.ServerConfig
        {
            ArtPath = art, StaticCore = "PCore001.igc", Port = 0,
            Games = [new() { Name = "SK1 proof", Map = map + ".igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        server.Missions[0].Stage = MissionStage.Started;
        // SDL's offscreen driver keeps the size a window was made with, and MonoGame first makes every window at its default size.
        if (Environment.GetEnvironmentVariable("SDL_VIDEODRIVER") == "offscreen")
            (FirstWidth(null!), FirstHeight(null!)) = (width, height);
        using var game = new Game1(new Game1.LaunchOptions
        {
            DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "Pilot",
            WindowWidth = width, WindowHeight = height, OwnShipPrediction = false, SkyTier = shots[0].Tier, SkyTierGiven = true,
            // For checking combinations: SK1_VISUALS as for --visuals, SK1_BLOOM=1.
            VisualsOverride = Environment.GetEnvironmentVariable("SK1_VISUALS"), Bloom = Environment.GetEnvironmentVariable("SK1_BLOOM") == "1",
            AssetSource = assets ?? new DirectoryAssetSource(art),
            AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
        });
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx"))) repo = repo.Parent ?? throw new DirectoryNotFoundException("repository");
        string build = AppContext.BaseDirectory.Contains("/Release/") ? "Release" : "Debug";
        game.Content.RootDirectory = Path.Combine(repo.FullName, $"src/Allegiance.ClientCore.MonoGame/bin/{build}/net10.0/Content");
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
        ticker.Start();
        var script = new Script(game, server.Missions[0].Core, output, shots, () => { stop.Cancel(); ticker.Join(); }, timing, after);
        game.Components.Add(script);
        try { game.Run(); } finally { stop.Cancel(); ticker.Join(); }
        return script.Done ? 0 : 1;
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.StaticField, Name = nameof(GraphicsDeviceManager.DefaultBackBufferWidth))]
    private static extern ref int FirstWidth(GraphicsDeviceManager type);
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.StaticField, Name = nameof(GraphicsDeviceManager.DefaultBackBufferHeight))]
    private static extern ref int FirstHeight(GraphicsDeviceManager type);

    /// <summary>The camera of a shot: the horizon is the map's plane, as for a pilot who has not rolled.</summary>
    private static Orientation Facing(Vec forward)
    {
        var up = Math.Abs(forward.Z) > 0.98f ? new SimVec(0, 1, 0) : new SimVec(0, 0, 1);
        var o = new Orientation();
        o.Set(new SimVec(forward.X, forward.Y, forward.Z), up);
        return o;
    }

    private sealed class Script(Game1 game, StaticCore core, string output, IReadOnlyList<Shot> shots, Action freeze, bool timing, Action<Game1, Shot>? after) : DrawableGameComponent(game)
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const short Id = 21000;
        private const int FirstBody = 22000;
        private int _filmed, _still;
        private PlanetRenderer? _globe;
        private readonly Dictionary<short, DataClusterIGC> _mapped = [];
        private long _resident, _streamed, _lit;
        private SimVec Origin => new(shots[_shot].At.X, shots[_shot].At.Y, shots[_shot].At.Z);
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly List<double> _frames = [];
        private readonly List<long> _allocated = [];
        private long _allocatedAt;
        private long _last, _began;
        private bool _frozen, _entered;
        private int _shot, _count;
        private uint _time;
        private object? _graph;
        public bool Done { get; private set; }

        private T Get<T>(string name) => (T)(typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).GetValue(game)!;
        private void Set(string name, object value) => (typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).SetValue(game, value);
        private void Call(string name, params object[] with) => (typeof(Game1).GetMethod(name, Hidden) ?? throw new MissingMethodException(name)).Invoke(game, with);

        public override void Update(GameTime time)
        {
            if (_watch.Elapsed.TotalSeconds > 60 + 25 * shots.Count + 2 * shots.Sum(s => s.Film is null ? 0 : s.Frames)) { Console.WriteLine($"[sk1] timed out at {shots[_shot].Name}"); game.Exit(); return; }
            if (Done || Get<object>("_state").ToString() != "Flying") return;
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate)
            {
                var world = session.World;
                if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
                if (!_frozen) { freeze(); _frozen = true; _time = own.Latest.Time; }
                typeof(ConnectionSession).GetField("_unansweredPings", Hidden)!.SetValue(session, 0);   // the stopped server never answers
                Place(world, own, shots[_shot]);
            }
        }

        private void Place(ClientWorld world, ShipEntity own, Shot shot)
        {
            Call("SelectSkyTier", shot.Tier);
            if (shot.Sun is not null) Get<NativeShipRenderer>("_nativeShipRenderer").Look = ShipLook.Remodelled;   // classic without a remodel pack
            Set("_briefingDismissed", true); Set("_hideHud", !shot.Hud || shot.NoMarks); Set("_hudHidden", !shot.Hud || shot.NoMarks);
            // Hiding the HUD keeps the mini-map. It has nothing to draw while the map's graph is away; the first frames need it.
            var graph = typeof(ClientWorld).GetProperty("Graph")!;
            _graph ??= graph.GetValue(world);
            graph.SetValue(world, shot.Hud || _count < 4 ? _graph : null);
            Set("_cameraMode", shot.Hud && !shot.Inside ? CameraMode.Chase : CameraMode.Cockpit);
            var facing = Facing(shot.Film is { } turn ? turn(_filmed).Forward : shot.Forward);
            if (shot.Sun is { } sun)
            {
                Get<VisualOptions>("_visuals").SetToggle(VisualFlags.SunKey, sun);
                Get<UpscalingSettings>("_upscaling").SunGlare = shot.Glare;
            }
            if (shot.SkyLight is { } lit) Get<VisualOptions>("_visuals").SetToggle(VisualFlags.SkyLightKey, lit);
            if (shot.Storm is { } storm && Get<ProceduralSkyRenderer?>("_proceduralSky") is { } stormy)
            {
                Get<VisualOptions>("_visuals").SetToggle(VisualFlags.SkyLightningKey, true);
                stormy.AlwaysSprites = shot.Name.StartsWith("sprites", StringComparison.Ordinal);
                (stormy.LightningSeed, stormy.LightningClock) = (storm, Environment.GetEnvironmentVariable("STORM_CLOCK") == "game" ? null : timing ? 100 + _count / 15.0 : 100 + _filmed / 30.0);   // measured: a storm four times as fast
            }
            if (shot.Eclipse is { } eclipse)
            {
                Get<VisualOptions>("_visuals").SetToggle(VisualFlags.EclipsesKey, true);
                game.EclipseClock = eclipse.Clock + (timing ? _count / 60.0 : 0) + _filmed / 30.0 * shot.ClockSpeed;
                if (Get<SkyBodiesRenderer?>("_skyBodies") is { } rocks && !(rocks.Given is [var was] && was == eclipse.Body)) rocks.Given = [eclipse.Body];
            }
            if (shot.Groups is { } groups)
            {
                Get<VisualOptions>("_visuals").SetToggle(VisualFlags.EclipsesKey, true);
                game.EclipseClock = groups + _filmed / 30.0 * shot.ClockSpeed;
            }
            if (shot.Planet is { } planets) Get<VisualOptions>("_visuals").SetToggle(VisualFlags.PlanetsKey, planets);
            if (shot.Effects is { } effects) Get<UpscalingSettings>("_upscaling").Effects = effects;
            if (shot.PlanetPicture && Get<PlanetRenderer?>("_planets") is { } shown) { _globe = shown; Set("_planets", null!); }
            else if (!shot.PlanetPicture && _globe is not null) { Set("_planets", _globe); _globe = null; }
            if (Get<PlanetRenderer?>("_planets") is { } globe)
            {
                (globe.Turned, globe.Dim) = (shot.Turned is { } from ? from + _filmed * shot.TurnPerFrame : null, shot.Dim);
                globe.Clock = shot.Clock is { } clock ? clock + _filmed / 30.0 * shot.ClockSpeed : null;
            }
            var clusters = (Dictionary<short, DataClusterIGC>)typeof(ClientWorld).GetField("_clusters", Hidden)!.GetValue(world)!;
            _mapped.TryAdd(shot.Sector, clusters[shot.Sector]);
            var wanted = shot.Cluster ?? _mapped[shot.Sector];
            if (clusters[shot.Sector] != wanted) clusters[shot.Sector] = wanted;
            var hull = core.HullTypes[own.HullId];
            _time += 16;
            var pose = new Ship(own.ShipId, hull, Origin, SimVec.Zero, facing);
            var update = ServerShipUpdate.FromModel(own.ShipId, pose, _time);
            // A last message of the server may still have put the pilot back into the first sector.
            if (_entered && own.SectorId != shot.Sector) _entered = false;
            if (!_entered)
            {
                _entered = true; _count = 0; _lit = 0; _began = Stopwatch.GetTimestamp(); _frames.Clear(); _allocated.Clear(); _last = _began;
                world.Apply(new SetCluster { Ship = update, SectorId = shot.Sector });
                if (shot.Model is not null) Meet(world, Id, shot.Model, 1, "Raider");
                for (int i = 0; i < shot.Bodies.Count; i++)
                    if (shot.Bodies[i] is { Kind: BodyKind.Ship } b) Meet(world, FirstBody + i, b.Model, b.Side, "Raider " + (i + 1));
                if (shot.Fight)
                {
                    Meet(world, Id + 1, "fig05", 1, "Scout"); Meet(world, Id + 2, "bom05b", 1, "Bomber");
                    Meet(world, Id + 3, "fig30", 0, "Wingman"); Meet(world, Id + 4, "fig05", 0, "Escort");
                }
            }
            typeof(ShipEntity).GetProperty("Latest")!.SetValue(own, update);
            var others = new List<Ship>();
            if (shot.Model is not null) others.Add(Front(Id, shot.Model, facing, shot.Turn, shot.Fill, shot.Offset));
            if (shot.Fight)
            {
                others.Add(Front(Id + 1, "fig05", facing, 200, 0.05f, new(0.30f, 0.22f)));
                others.Add(Front(Id + 2, "bom05b", facing, 170, 0.07f, new(0.12f, 0.05f)));
                others.Add(Front(Id + 3, "fig30", facing, 20, 0.10f, new(0.45f, -0.10f)));
                others.Add(Front(Id + 4, "fig05", facing, -30, 0.04f, new(-0.10f, 0.30f)));
            }
            var bodies = shot.Film is { } film ? film(_filmed).Bodies : shot.Bodies;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                float[] at = [Origin.X + b.At.X, Origin.Y + b.At.Y, Origin.Z + b.At.Z], forward = [b.Forward.X, b.Forward.Y, b.Forward.Z];
                float[] up = Math.Abs(b.Forward.Z) > 0.95f ? [1, 0, 0] : [0, 0, 1];
                if (b.Kind == BodyKind.Rock)
                    world.Apply(new ExportAsteroid { Asteroid = new(1f, at, up, forward, [0, 0, 1, 0], 0, 0, 0, (short)(FirstBody + i), 1000, (short)b.Radius, b.Model, b.Model + "bmp", "", shot.Sector, "Rock", 240) });
                else if (b.Kind == BodyKind.Missile)
                    world.Apply(new FireMissile { MissileTypeId = core.MissileTypes.Values.First().ExpendableTypeId, LauncherId = FirstBody, ClusterId = shot.Sector, TargetType = 0, TargetId = own.ShipId,
                        Entries = [new(new SimVec(at[0], at[1], at[2]), new SimVec(forward[0], forward[1], forward[2]), SimVec.Zero, (short)(FirstBody + i))] });
                else if (b.Kind == BodyKind.Station)
                    world.Apply(new ExportStation { Station = new(at, up, forward, [0, 0, 1, 0], shot.Sector, b.Side, (short)(FirstBody + i),
                        core.StationTypes.Values.First(t => t.ModelName.Trim() == b.Model).StationTypeId, 255, 255, "Outpost") });
                else
                {
                    var o = new Orientation();
                    o.Set(new SimVec(b.Forward.X, b.Forward.Y, b.Forward.Z), new SimVec(up[0], up[1], up[2]));
                    others.Add(new Ship((short)(FirstBody + i), Hull(b.Model), new SimVec(at[0], at[1], at[2]), SimVec.Zero, o) { Controls = new ControlData(0, 0, 0, b.Throttle), StateM = b.Cloaked ? ShipControlState.CloakActive : 0 });
                }
            }
            if (shot.Target >= 0)
                Set("_autoTarget", Activator.CreateInstance(Nullable.GetUnderlyingType(typeof(Game1).GetField("_autoTarget", Hidden)!.FieldType)!, Hidden | BindingFlags.Public | BindingFlags.CreateInstance, null,
                    [Enum.Parse(typeof(Game1).GetNestedType("TargetKind", Hidden | BindingFlags.Public)!, "Ship"), (short)(FirstBody + shot.Target), "Raider", OrderChange.CidNone, true, (short)-1], null)!);
            if (others.Count > 0) world.Apply(HeavyShipsUpdate.FromShips(_time, Origin, [.. others]));
        }

        private DataHullTypeIGC Hull(string model) => core.HullTypes.Values.First(h => h.ModelName.Trim() == model);

        private void Meet(ClientWorld world, int id, string model, byte side, string name)
            => world.Apply(new ExportShip { ShipId = (short)id, HullId = Hull(model).HullId, SideId = side, CharacterName = name });

        private Ship Front(int id, string model, Orientation view, float turn, float fill, Vector2 offset)
        {
            var hull = Hull(model);
            // 45 degrees of view height or more: near enough for every camera.
            float ahead = hull.Length / (fill * 2f * MathF.Tan(MathHelper.ToRadians(25f)));
            var f = view.GetForward(); var r = view.GetRight(); var u = view.GetUp();
            var at = Origin + f * ahead + r * (offset.X * ahead * 0.93f) + u * (offset.Y * ahead * 0.93f);
            float a = MathHelper.ToRadians(turn);
            var o = new Orientation();
            o.Set(f * MathF.Cos(a) + r * MathF.Sin(a) - u * 0.25f, u);
            return new Ship((short)id, hull, at, SimVec.Zero, o) { Controls = new ControlData(0, 0, 0, -1f) };
        }

        public override void Draw(GameTime gameTime)
        {
            if (Done || !_entered) return;
            // Software GL draws on other threads: wait for the picture before reading the clock.
            game.GraphicsDevice.GetBackBufferData(new Rectangle(0, 0, 1, 1), new Color[1], 0, 1);
            long now = Stopwatch.GetTimestamp();
            _frames.Add(Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds);
            // Before this script's own work: what the client allocated on its thread since the last frame, message handling included.
            _allocated.Add(GC.GetAllocatedBytesForCurrentThread() - _allocatedAt);
            _allocatedAt = GC.GetAllocatedBytesForCurrentThread();
            _last = now; _count++;
            double seconds = Stopwatch.GetElapsedTime(_began, now).TotalSeconds;
            var sky = Get<ProceduralSkyRenderer?>("_proceduralSky");
            var shot = shots[_shot];
            if (sky?.Light is null || shot.Cluster is { } own && sky.Look != SectorLook.From(own)) _lit = 0; else if (_lit == 0) _lit = now;   // the small sky is there and fades in
            bool settled = shot.Tier != "procedural" || sky is { Settled: true } || (shot.SmallSkyIsEnough && _lit > 0 && Stopwatch.GetElapsedTime(_lit, now).TotalSeconds > 1);
            if (shot.Planet == true && Get<PlanetRenderer?>("_planets") is { } planet) settled &= planet.Settled || sky?.Look?.Planet is not { } p || planet.Failed(p.World);
            // The maps of rocks, ships and stations stream in; half-loaded ones look different.
            if (shot.Bodies.Count > 0 && !timing && _filmed == 0)
            {
                long resident = Get<HdMaterialRenderer>("_hdMaterials").ResidentBytes;
                if (resident != _resident) (_resident, _streamed) = (resident, now);
                bool packs = Environment.GetEnvironmentVariable("ALLEGIANCE_HD_PACK_PATH") is not null;
                settled &= seconds > (_shot == 0 ? 14 : 4) && (seconds > 40 || ((resident > 0 || !packs) && Stopwatch.GetElapsedTime(_streamed, now).TotalSeconds > 2.5));
            }
            if (_count < (!timing ? 40 : shot.Bodies.Count > 50 ? 28 : 200) || seconds < (timing ? 2.5 : 1.2) || !settled) { _still = 0; return; }
            if (!timing && _filmed == 0 && ++_still < 4) return;   // one slow frame can span a whole fade: that picture still shows its start
            if (shot.Film is not null)
            {
                Save(game, Path.Combine(output, $"{shot.Name}-{_filmed:000}.png"));
                if (++_filmed < shot.Frames) return;
                _filmed = 0;
            }
            else Save(game, Path.Combine(output, shot.Name + ".png"));
            after?.Invoke(game, shot);
            var sorted = _frames.Skip(timing && shot.Bodies.Count > 50 ? 8 : 30).Order().ToArray();
            Console.WriteLine($"[sk1] {shot.Name} sector {shot.Sector} {shot.Tier}: settled {settled} after {seconds:0.0} s, frames {sorted.Length}, "
                + $"median {sorted[sorted.Length / 2]:0.00} ms, p95 {sorted[sorted.Length * 95 / 100]:0.00}, p99 {sorted[sorted.Length * 99 / 100]:0.00}, worst {_frames.Max():0.0} ms, first {string.Join(' ', _frames.Take(6).Select(x => x.ToString("0")))}, sky on card {(sky?.TextureBytes ?? 0) / 1048576.0:0.0} MB, allocated per frame {_allocated.TakeLast(20).Order().ElementAt(Math.Min(10, _allocated.Count - 1))} bytes");
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate)
                for (short i = Id; i < Id + 5; i++)
                    if (session.World.Ships.ContainsKey(i)) session.World.Apply(new ShipDelete { ShipId = i, Sdr = ShipDelete.SdrTerminate });
            lock (session.Gate)
                for (int i = 0; i < shot.Bodies.Count; i++)
                {
                    short id = (short)(FirstBody + i);
                    if (shot.Bodies[i].Kind == BodyKind.Ship) session.World.Apply(new ShipDelete { ShipId = id, Sdr = ShipDelete.SdrTerminate });
                    else foreach (string list in new[] { "_stations", "_asteroids", "_missiles" })
                        ((System.Collections.IDictionary)typeof(ClientWorld).GetField(list, Hidden)!.GetValue(session.World)!).Remove(id);
                }
            _entered = false;
            if (++_shot == shots.Count) { _shot--; Done = true; Console.WriteLine("SK1_VIEWS_DONE"); game.Exit(); }
        }
    }

    private static void Save(Game game, string path)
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
