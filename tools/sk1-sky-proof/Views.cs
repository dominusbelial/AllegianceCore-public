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
    /// <summary>Do not wait for the full size: for checks of what exists, not of how it looks.</summary>
    public bool SmallSkyIsEnough { get; init; }
}

/// <summary>The real client on a real map from a loopback server that stops after logon. The pilot's ship and the ship in
/// front are then placed through the client's normal messages, so the same list gives the same views in every build.</summary>
internal static class Views
{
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
        private SimVec Origin => new(shots[_shot].At.X, shots[_shot].At.Y, shots[_shot].At.Z);
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly List<double> _frames = [];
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
            if (_watch.Elapsed.TotalSeconds > 60 + 25 * shots.Count) { Console.WriteLine($"[sk1] timed out at {shots[_shot].Name}"); game.Exit(); return; }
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
            Set("_briefingDismissed", true); Set("_hideHud", !shot.Hud); Set("_hudHidden", !shot.Hud);
            // Hiding the HUD keeps the mini-map. It has nothing to draw while the map's graph is away; the first frames need it.
            var graph = typeof(ClientWorld).GetProperty("Graph")!;
            _graph ??= graph.GetValue(world);
            graph.SetValue(world, shot.Hud || _count < 4 ? _graph : null);
            Set("_cameraMode", shot.Hud ? CameraMode.Chase : CameraMode.Cockpit);
            var facing = Facing(shot.Forward);
            var hull = core.HullTypes[own.HullId];
            _time += 16;
            var pose = new Ship(own.ShipId, hull, Origin, SimVec.Zero, facing);
            var update = ServerShipUpdate.FromModel(own.ShipId, pose, _time);
            // A last message of the server may still have put the pilot back into the first sector.
            if (_entered && own.SectorId != shot.Sector) _entered = false;
            if (!_entered)
            {
                _entered = true; _count = 0; _began = Stopwatch.GetTimestamp(); _frames.Clear(); _last = _began;
                world.Apply(new SetCluster { Ship = update, SectorId = shot.Sector });
                if (shot.Model is not null) Meet(world, Id, shot.Model, 1, "Raider");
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
            _last = now; _count++;
            double seconds = Stopwatch.GetElapsedTime(_began, now).TotalSeconds;
            var sky = Get<ProceduralSkyRenderer?>("_proceduralSky");
            var shot = shots[_shot];
            bool settled = shot.Tier != "procedural" || sky is { Settled: true } || (shot.SmallSkyIsEnough && sky?.Light is not null);
            if (_count < (timing ? 120 : 40) || seconds < (timing ? 2.5 : 1.2) || !settled) return;
            Save(game, Path.Combine(output, shot.Name + ".png"));
            after?.Invoke(game, shot);
            var sorted = _frames.Skip(30).Order().ToArray();
            Console.WriteLine($"[sk1] {shot.Name} sector {shot.Sector} {shot.Tier}: settled {settled} after {seconds:0.0} s, frames {sorted.Length}, "
                + $"median {sorted[sorted.Length / 2]:0.0} ms, worst {_frames.Max():0.0} ms, first {string.Join(' ', _frames.Take(6).Select(x => x.ToString("0")))}, sky on card {(sky?.TextureBytes ?? 0) / 1048576.0:0.0} MB");
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate)
                for (short i = Id; i < Id + 5; i++)
                    if (session.World.Ships.ContainsKey(i)) session.World.Apply(new ShipDelete { ShipId = i, Sdr = ShipDelete.SdrTerminate });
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
