using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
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

// HH1 — the looks of a hull hit in the real Game1 flight window, on a frozen skirmish server.
//
//   hh1-hull-hits-proof <out-dir> [WxH] [key=value ...]
//     looks=classic,a      which looks, in this order      shots=d=40:age=0.1,...   the scenes, see Shot
//     sheet=name tile=640x360 crop=640x360                 one row per scene, one column per look; crop cuts the middle first
//     single=on hash=on    save each picture; print its hash (every clock steps by 1/60 s)
//     clip=4 slow=1        so many seconds of each scene and look as <look>-<n>.mp4 (needs ffmpeg); slow=4 is a quarter of the speed
//     perf=on              the time of the effect's own drawing with rate= hits a second, its draw calls and what it allocates
//     sky=red|blue|purple|black  planet=nebplnt33bmp  detail=Low|Medium|High  bloom=on|off  visuals=key=value+...  limit=300
//
// Run from the repository root under xvfb-run. The player's profile is a temporary one.
string Option(string key, string otherwise) => args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
string output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(output);
var size = (args.FirstOrDefault(a => char.IsDigit(a[0]) && a.Contains('x')) ?? "1920x1080").Split('x').Select(int.Parse).ToArray();
string work = Directory.CreateTempSubdirectory("hh1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content"), localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "HH1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "HH1 proof",
    WindowWidth = size[0], WindowHeight = size[1], OwnShipPrediction = false, SkyTier = Option("sky", "red") == "black" ? "black" : "procedural", SkyTierGiven = true, SkyLowRes = true,
    EffectsDetail = Enum.Parse<EffectsDetail>(Option("detail", "High"), true),
    BloomOverride = Option("bloom", "") switch { "on" => true, "off" => false, _ => null },
    VisualsOverride = Option("visuals", "").Replace('+', ','),
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
game.IsFixedTimeStep = true;
game.TargetElapsedTime = TimeSpan.FromSeconds(1 / 60.0 / double.Parse(Option("slow", "1"), CultureInfo.InvariantCulture));
game.MaxElapsedTime = game.TargetElapsedTime;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var stage = new Stage(game, server.Missions[0].Core, output, Option, () => { stop.Cancel(); ticker.Join(); });
game.Components.Add(stage);
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }
return stage.Done ? 0 : 1;

/// <summary>One scene, as key=value joined with ':'.
///   ship=16       a hull of about this length, or by model   station=on | probe=on   a base or a probe instead
///   d=40 side=0 height=12    the camera from the subject     from=25 rise=20         the hit, in degrees beside and above the camera
///   hits=1 every=6 walk=0    hits, frames between them, degrees from one to the next   round=10   projectile type (its power sets the strength)
///   age=0.1       seconds from the last hit to the picture   speed=0 turn=0          units and radians a second
///   shield=on     a second ship beside it takes the same hits on its shield          own=chase|cockpit  the pilot's own ship is hit; from= is then beside its nose
///   absorbed=on   the shield takes every hit
///   rate=20 ships=1          perf and battle: hits a second, spread over so many ships    cloak=on</summary>
sealed class Shot(string text)
{
    private readonly Dictionary<string, string> _parts = text.Split(':').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "on");
    public string Text => text;
    public string Word(string key, string otherwise = "") => _parts.GetValueOrDefault(key, otherwise);
    public float Value(string key, float otherwise) => _parts.TryGetValue(key, out var v) ? float.Parse(v, CultureInfo.InvariantCulture) : otherwise;
    public int Count(string key, int otherwise) => (int)Value(key, otherwise);
    public bool On(string key) => _parts.ContainsKey(key);
}

sealed class Stage(Game1 game, StaticCore core, string output, Func<string, string, string> option, Action freeze) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int Settle = 4;
    private const short FirstShip = 900, Gunner = 890;
    private static readonly Vector3 Centre = new(0f, 9000f, 0f);
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string[] _looks = option("looks", "classic,a").Split(',');
    private readonly Shot[] _shots = [.. option("shots", "d=40").Split(',').Select(s => new Shot(s))];
    private readonly float _clip = float.Parse(option("clip", "0"), CultureInfo.InvariantCulture), _slow = float.Parse(option("slow", "1"), CultureInfo.InvariantCulture);
    private readonly bool _perf = option("perf", "off") == "on";
    private readonly double _limit = double.Parse(option("limit", "300"), CultureInfo.InvariantCulture);
    private readonly List<(string Look, string Shot, int W, int H, Color[] Pixels)> _tiles = [];
    private readonly HashSet<short> _extras = [];
    private DataStationIGC _station;
    private bool _frozen;
    private int _look, _shot, _tick, _warm, _applied = -1;
    private float _owed;
    private Process? _film;
    public bool Done { get; private set; }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private void Set(string name, object? value) => Info(name).SetValue(game, value);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);
    private static float[] Arr(Vector3 v) => [v.X, v.Y, v.Z];
    private float Time => _tick / (60f * _slow);

    private static Vector3 Turned(float side, float height)
    {
        float a = MathHelper.ToRadians(side), b = MathHelper.ToRadians(height);
        return new(MathF.Sin(a) * MathF.Cos(b), MathF.Sin(b), MathF.Cos(a) * MathF.Cos(b));
    }

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > _limit) throw new TimeoutException($"HH1 proof timed out at look {_look} scene {_shot} tick {_tick}");
        if (Get<object>("_state").ToString() != "Flying" || Done) return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen)
            {
                freeze(); _frozen = true;
                _station = world.Stations.Values.First();
                ((Dictionary<short, DataWarpIGC>)world.Warps).Clear();
                var clusters = (Dictionary<short, DataClusterIGC>)world.Clusters;
                string dome = option("sky", "red") switch { "red" => "globe5", "blue" => "globe6", "purple" => "globe2", _ => clusters[own.SectorId].PosterName };
                clusters[own.SectorId] = clusters[own.SectorId] with { PosterName = dome, StarSeed = 7, LightDirection = [0.75f, -0.35f, -0.55f], LightColor = 0xFFFFFFFF };
                // The sector's own planet is taken away, or a bright one put high up behind the ship.
                clusters[own.SectorId] = clusters[own.SectorId] with { PlanetName = option("planet", ""), PlanetSinLatitude = 40, PlanetLongitude = 100, PlanetRadius = 125 };
                if (option("planet", "") != "") Console.WriteLine($"[hh1] planet towards {NativeSkyMath.PlanetDirection(40, 100)}");
            }
            Aim(world, own, _shots[_shot]);
        }
    }

    private void Aim(ClientWorld world, ShipEntity own, Shot shot)
    {
        Set("_disconnectTransitioned", true); Set("_briefingDismissed", true); Set("_hideHud", option("hud", "off") == "off");
        if (option("hud", "off") == "off") typeof(ClientWorld).GetProperty("Graph")!.SetValue(world, null);
        ((System.Collections.IDictionary)Get<object>("_navStrobeEmitters")).Clear();   // their lights blink by the wall clock
        if (option("hash", "off") == "on")
        {
            // Every scene starts at the same moment, whatever came before, and without dust.
            Set("_debrisGeo", new DebrisGeo(1, new RandomTrailSource(4)));
            Set("_gameSeconds", 40.0 + Time);
            var now = (GameTime)typeof(Game).GetField("_gameTime", Hidden)!.GetValue(game)!;
            now.TotalGameTime = TimeSpan.FromSeconds(100.0 + Time);
        }
        var pools = Get<FlightEffectPools>("_flightEffects");
        if (_tick == 0) { pools.HullHits.Reset(); pools.Shields.Reset(); Bursts(pools, "Reset"); _applied = -1; _owed = 0f; }
        var visuals = Get<VisualOptions>("_visuals");
        if (VisualFlags.Find("hullHits.look") is not null) visuals.SetChoice("hullHits.look", _looks[_look] == "a" ? 1 : 0);
        visuals.SetToggle(VisualFlags.SubtleDustKey, false);
        Set("_trailRandom", new RandomTrailSource(1000 + _tick));
        var ships = (Dictionary<short, ShipEntity>)world.Ships;
        foreach (var id in ships.Keys.Where(k => k != own.ShipId && !_extras.Contains(k)).ToArray()) ships.Remove(id);
        ((Dictionary<short, DataAsteroidIGC>)world.Asteroids).Clear();
        var stations = (Dictionary<short, DataStationIGC>)world.Stations; stations.Clear();
        ((Dictionary<short, ProbeEntity>)world.Probes).Clear();

        var toCamera = Turned(shot.Value("side", 0f), shot.Value("height", 12f));
        var moved = new Vector3(0.8f, 0.1f, -0.55f) * (shot.Value("speed", 0f) * Time);
        var middle = Centre + moved;
        string mine = shot.Word("own");
        if (mine != "")
        {
            Pose(own, S(middle), new Vector3(0f, 0f, -1f), Vector3.Zero, false);
            Fire(world, shot, own.ShipId, own.SectorId, middle, core.HullTypes[own.HullId].Length * 0.5f, Turned(180f - shot.Value("from", 25f), shot.Value("rise", 20f)), false);
            Set("_freeCamActive", false); Set("_cameraMode", mine == "cockpit" ? CameraMode.Cockpit : CameraMode.Chase);
            return;
        }
        var heading = Vector3.Normalize(Vector3.TransformNormal(new Vector3(1f, 0.05f, -0.35f), Matrix.CreateRotationY(shot.Value("turn", 0f) * Time)));
        var from = Turned(shot.Value("side", 0f) + shot.Value("from", 25f), shot.Value("height", 12f) + shot.Value("rise", 20f));
        int count = shot.Count("ships", 1);
        if (shot.On("station"))
        {
            var type = core.StationTypes[_station.StationTypeId];
            stations[_station.StationId] = _station with { ClusterId = own.SectorId, Position = Arr(middle), Up = [0f, 1f, 0f], Forward = [0.3f, 0f, -0.95f], Rotation = [0f, 1f, 0f, 0f] };
            Fire(world, shot, _station.StationId, own.SectorId, middle, type.Radius, from, false);
        }
        else if (shot.On("probe"))
        {
            var (typeId, type) = core.ProbeTypes.OrderBy(p => p.Key).First();
            ((Dictionary<short, ProbeEntity>)world.Probes)[7] = new ProbeEntity { ProbeId = 7, SideId = own.SideId, ProbetypeId = typeId, ClusterId = own.SectorId, Position = S(middle) };
            Fire(world, shot, 7, own.SectorId, middle, type.Radius, from, false);
        }
        else
        {
            string want = shot.Word("ship", "16");
            var hull = float.TryParse(want, CultureInfo.InvariantCulture, out float length)
                ? core.HullTypes.Values.OrderBy(h => h.HullId).MinBy(h => MathF.Abs(h.Length - length))!
                : core.HullTypes.Values.First(h => h.ModelName.Trim().Equals(want, StringComparison.OrdinalIgnoreCase));
            int all = shot.On("shield") ? 2 : count, wide = (int)MathF.Ceiling(MathF.Sqrt(all * 1.6f));
            for (int i = 0; i < all; i++)
            {
                var place = all == 1 ? Vector3.Zero : new Vector3((i % wide - (wide - 1) / 2f) * hull.Length * 1.7f, (i / wide - (all - 1) / wide / 2f) * hull.Length * 1.1f, -(i * 7 % 5) * hull.Length * 0.3f);
                Extra(world, own, (short)(FirstShip + i), hull, middle + place, heading, new Vector3(0.8f, 0.1f, -0.55f) * shot.Value("speed", 0f), shot.On("cloak"));
                if (all == 1 || shot.On("shield")) Fire(world, shot, (short)(FirstShip + i), own.SectorId, middle + place, hull.Length * 0.5f, from, shot.On("absorbed") || (shot.On("shield") && i == 1));
            }
            if (count > 1 && !shot.On("shield")) Battle(world, shot, own.SectorId, i => (short)(FirstShip + i), count, hull.Length * 0.5f, from);
            foreach (var id in _extras.Where(id => id >= FirstShip + all).ToArray()) { ships.Remove(id); _extras.Remove(id); }
        }
        var follow = _clip > 0f && shot.Value("speed", 0f) > 0f ? moved * shot.Value("follow", 0.75f) : moved;
        var eye = Centre + follow + toCamera * shot.Value("d", 40f);
        var ahead = Vector3.Normalize(Centre + follow - eye);
        Pose(own, S(Centre + new Vector3(0f, 1500f, 0f)), -ahead, Vector3.Zero, false);
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye; camera.Yaw = MathF.Atan2(ahead.X, ahead.Z); camera.Pitch = MathF.Asin(ahead.Y); camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
    }

    private static void Bursts(FlightEffectPools pools, string method)
    {
        var bursts = typeof(FlightEffectPools).GetProperty("HullBursts")?.GetValue(pools);   // absent in a build from before HH1
        bursts?.GetType().GetMethod(method, Type.EmptyTypes)!.Invoke(bursts, null);
    }

    private int Shutter(Shot shot) => Settle + (shot.Count("hits", 1) - 1) * shot.Count("every", 6) + Math.Max(1, (int)MathF.Round(shot.Value("age", 0.1f) * 60f)) + 2;

    private void Fire(ClientWorld world, Shot shot, short id, short sector, Vector3 middle, float radius, Vector3 from, bool shield)
    {
        if (shot.On("rate")) { Battle(world, shot, sector, _ => id, 1, radius, from); return; }
        if (_tick == 1) Ready(world, id, sector, middle, radius, from);
        int every = (int)(shot.Count("every", 6) * _slow), hits = shot.Count("hits", 1), since = _tick - Settle;
        if (_clip > 0f) hits = int.MaxValue;
        if (since < 0 || since % every != 0 || since / every >= hits || _applied == _tick * 2 + (shield ? 1 : 0)) return;
        _applied = _tick * 2 + (shield ? 1 : 0);
        int n = since / every;
        // A film: bursts with pauses.
        if (_clip > 0f && n % 12 >= shot.Count("burst", 12)) return;
        float walk = shot.Value("walk", 0f);
        var way = Vector3.Normalize(from + 0.0175f * walk * new Vector3(MathF.Sin(n * 2.4f), MathF.Cos(n * 1.7f), MathF.Sin(n * 4.1f)));
        Hit(world, shot, id, sector, middle, radius, way, shield);
    }

    /// <summary>The shield takes one first: nothing shows, but the client sorts the model.</summary>
    private static void Ready(ClientWorld world, short id, short sector, Vector3 middle, float radius, Vector3 way)
        => world.Apply(new ProjectileHullHit { TargetId = id, ClusterId = sector, Radius = radius, Position = S(middle + way * radius * 0.6f), Normal = S(way), AbsorbedByShield = true, SourceId = Gunner });

    private void Battle(ClientWorld world, Shot shot, short sector, Func<int, short> id, int count, float radius, Vector3 from)
    {
        if (_applied == _tick) return;
        _applied = _tick;
        _owed += shot.Value("rate", 20f) / (60f * _slow);
        for (; _owed >= 1f; _owed -= 1f)
        {
            int n = _tick * 31 + (int)(_owed * 7);
            short target = id(n % count);
            var way = Vector3.Normalize(from + 0.8f * new Vector3(MathF.Sin(n * 2.4f), MathF.Cos(n * 1.7f), MathF.Sin(n * 4.1f)));
            var at = world.Ships.TryGetValue(target, out var ship) ? new Vector3(ship.Latest!.Position.X, ship.Latest.Position.Y, ship.Latest.Position.Z) : Centre;
            Hit(world, shot, target, sector, at, radius, way, false);
        }
    }

    private void Hit(ClientWorld world, Shot shot, short id, short sector, Vector3 middle, float radius, Vector3 way, bool shield)
    {
        // The round itself: out of the picture, but near enough to be taken for the one that hit.
        world.Apply(new ProjectileInstance { ProjectileTypeId = (short)shot.Count("round", 10), Forward = new SimVec(0f, 1f, 0f), Velocity = SimVec.Zero, Lifespan = 60f, Position = S(middle - Turned(shot.Value("side", 0f), shot.Value("height", 12f)) * -(shot.Value("d", 40f) + 60f)), LauncherId = Gunner });
        world.Apply(new ProjectileHullHit { TargetId = id, ClusterId = sector, Radius = radius, Position = S(middle + way * radius * 0.6f), Normal = S(way), AbsorbedByShield = shield, SourceId = Gunner });
        if (shield) world.Apply(new ShieldFlare { ShipId = id, ClusterId = sector, Offset = S(way * radius) });
    }

    private static void Pose(ShipEntity ship, SimVec at, Vector3 heading, Vector3 velocity, bool cloaked)
    {
        var facing = new Orientation(); facing.Set(S(heading));
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, ServerShipUpdate.FromValues(ship.ShipId, cloaked ? ShipControlState.CloakActive : 0, default, ship.Latest!.Time, at, facing, S(velocity), [0f, 0f, 0f], 1f, 1f, 1f, 1f, 1f, cloaked ? 1f : 0f, 1f));
    }

    private void Extra(ClientWorld world, ShipEntity own, short id, DataHullTypeIGC hull, Vector3 at, Vector3 heading, Vector3 velocity, bool cloaked)
    {
        if (world.Ships.TryGetValue(id, out var there) && there.HullId != hull.HullId) { ((Dictionary<short, ShipEntity>)world.Ships).Remove(id); _extras.Remove(id); }
        if (!world.Ships.ContainsKey(id))
        {
            world.Apply(new ExportShip { ShipId = id, HullId = hull.HullId, SideId = own.SideId, CharacterName = "Wing" });
            void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[id], value);
            With("SectorId", own.SectorId); With("PoseSectorId", own.SectorId); With("StationId", (short)-1);
            With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false); With("Latest", own.Latest!);
            _extras.Add(id);
        }
        Pose(world.Ships[id], S(at), heading, velocity, cloaked);
    }

    // ── pictures ───────────────────────────────────────────────────────

    public override void Draw(GameTime gameTime)
    {
        if (!_frozen || Done) return;
        if (++_warm < (option("hash", "off") == "on" ? 160 : 40) || !(option("sky", "red") == "black" || Get<Allegiance.ClientCore.MonoGame.Rendering.Sky.ProceduralSkyRenderer>("_proceduralSky").Settled)) { _tick = 0; return; }
        if (_perf) { Measure(); return; }
        _tick++;
        if (_clip > 0f) { Film(); return; }
        if (_tick < Shutter(_shots[_shot])) return;
        var (w, h, pixels) = Read();
        string name = $"{_looks[_look]}-{_shots[_shot].Text.Replace(':', '_').Replace("=", "")}";
        if (_looks[_look] == "a") Console.WriteLine($"[hh1] alive {name}: {Alive()}");
        if (option("hash", "off") == "on") Console.WriteLine($"[hh1] hash {name} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))[..16]}");
        if (option("crop", "") is { Length: > 0 } crop)
        {
            var c = crop.Split('x').Select(int.Parse).ToArray();
            var cut = new Color[c[0] * c[1]];
            for (int y = 0; y < c[1]; y++) Array.Copy(pixels, ((h - c[1]) / 2 + y) * w + (w - c[0]) / 2, cut, y * c[0], c[0]);
            (w, h, pixels) = (c[0], c[1], cut);
        }
        if (option("single", "off") == "on") Save(name, w, h, pixels);
        _tiles.Add((_looks[_look], _shots[_shot].Text, w, h, pixels));
        Next();
    }

    private string Alive()
    {
        var bursts = Get<FlightEffectPools>("_flightEffects").HullBursts;
        return Get<HullHitLookRenderer?>("_hullHitLookRenderer") is { } r ? $"{bursts.SparkCount} sparks, {bursts.SpotCount} spots, {r.LastArcs} arcs, {r.LastQuads} quads" : "nothing";
    }

    private void Next()
    {
        _tick = 0;
        if (++_look < _looks.Length) return;
        _look = 0;
        if (++_shot < _shots.Length) return;
        _shot--;
        if (option("sheet", "") is { Length: > 0 } sheet) Sheet(sheet);
        Done = true;
        Console.WriteLine($"HH1_DONE {_watch.Elapsed.TotalSeconds:0} s");
        game.Exit();
    }

    private (int, int, Color[]) Read()
    {
        var gd = game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h]; gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return (w, h, pixels);
    }

    private void Save(string name, int w, int h, Color[] pixels)
    {
        using var texture = new Texture2D(game.GraphicsDevice, w, h); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + ".png"));
        texture.SaveAsPng(file, w, h);
    }

    private void Sheet(string name)
    {
        var tile = option("tile", "640x360").Split('x').Select(int.Parse).ToArray();
        int tw = tile[0], th = tile[1], perRow = int.Parse(option("columns", _looks.Length.ToString()));
        int rows = (_tiles.Count + perRow - 1) / perRow, w = tw * perRow, h = th * rows;
        var all = new Color[w * h];
        for (int i = 0; i < _tiles.Count; i++)
        {
            var t = _tiles[i];
            int left = i % perRow * tw, top = i / perRow * th;
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                {
                    int x0 = x * t.W / tw, x1 = Math.Max(x0 + 1, (x + 1) * t.W / tw), y0 = y * t.H / th, y1 = Math.Max(y0 + 1, (y + 1) * t.H / th), r = 0, g = 0, b = 0, n = 0;
                    for (int j = y0; j < y1; j++) for (int k = x0; k < x1; k++) { var c = t.Pixels[j * t.W + k]; r += c.R; g += c.G; b += c.B; n++; }
                    all[(top + y) * w + left + x] = new Color(r / n, g / n, b / n);
                }
        }
        Save(name, w, h, all);
    }

    private void Film()
    {
        if (_tick <= Settle || _tick % 2 != 0) return;
        var (w, h, pixels) = Read();
        if (_film is null)
        {
            var start = new ProcessStartInfo("ffmpeg") { RedirectStandardInput = true };
            foreach (string a in new[] { "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgba", "-s", $"{w}x{h}", "-r", "30", "-i", "-",
                "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "17", "-movflags", "+faststart", Path.Combine(output, $"{option("name", "clip")}-{_looks[_look]}-{_shot}.mp4") }) start.ArgumentList.Add(a);
            _film = Process.Start(start)!;
        }
        _film.StandardInput.BaseStream.Write(MemoryMarshal.AsBytes(pixels.AsSpan()));
        if (_tick < Settle + _clip * 60f) return;
        _film.StandardInput.Close(); _film.WaitForExit(); _film.Dispose(); _film = null;
        Next();
    }

    // ── cost ───────────────────────────────────────────────────────────

    private delegate void Look(short me, Vector3 eye, in Matrix view, in Matrix projection);

    /// <summary>After 1.2 s of hits, draws the frame's effect alone again and again over the finished frame.</summary>
    private void Measure()
    {
        if (++_tick < Settle + 72) return;
        var gd = game.GraphicsDevice;
        var (view, projection, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        bool a = _looks[_look] == "a";
        var look = typeof(Game1).GetMethod("DrawHullHitLook", Hidden)!.CreateDelegate<Look>(game);
        var classic = Get<HullHitSparkRenderer>("_hullHitSparkRenderer");
        var bits = Get<List<HullHitSparkView>>("_drawHullHitViews"); var flashes = Get<List<HullHitFlashView>>("_drawHullHitFlashes");
        void Once() { if (a) look(-1, eye, view, projection); else classic.Draw(bits, flashes, eye, view, projection); }
        var one = new Color[1];
        void Wait() => gd.GetBackBufferData(new Rectangle(0, 0, 1, 1), one, 0, 1);
        for (int i = 0; i < 20; i++) Once();
        Wait();
        const int Draws = 10, Rounds = 15;
        var processor = new List<double>(); var whole = new List<double>();
        var clock = new Stopwatch();
        long bytes = 0, calls = gd.Metrics.DrawCount;
        Once(); calls = gd.Metrics.DrawCount - calls;
        for (int r = 0; r < Rounds; r++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            for (int i = 0; i < Draws; i++) Once();
            processor.Add(clock.Elapsed.TotalMilliseconds / Draws);
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            Wait();
            whole.Add(clock.Elapsed.TotalMilliseconds / Draws);
        }
        processor.Sort(); whole.Sort();
        string alive = a ? Alive() : $"{bits.Count} bits, {flashes.Count} flashes";
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[hh1] cost {_shots[_shot].Text} | {_looks[_look]} | {alive} | {calls} calls | processor {processor[Rounds / 2]:0.000} ms | whole {whole[Rounds / 2]:0.00} ms | {bytes / (Rounds * Draws)} bytes a draw"));
        Next();
    }
}
