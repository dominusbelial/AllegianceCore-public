using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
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

/// <summary>Puts ships, probes, stations and the camera in place before every frame and takes the pictures. Every frame shows a
/// chosen moment, whatever the wall clock says, so a film runs at its own speed on a slow machine.</summary>
sealed class Proof(Game1 game, StaticCore core, string output, Func<string, string, string> option, Action freeze) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] Names = ["classic", "a", "b"];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string[] _looks = option("looks", "classic,a,b").Split(',');
    private readonly string[] _shots = option("shots", "ship:123:6:35").Split(',');
    private readonly string _clip = option("clip", ""), _hud = option("hud", "off");
    private readonly bool _measure = option("measure", "off") == "on";
    private readonly float _fps = F(option("fps", "30")), _seconds = F(option("seconds", "6"));
    private readonly double _limit = double.Parse(option("limit", "100"));
    private readonly List<(string Look, string Shot, int W, int H, Color[] Pixels)> _tiles = [];
    private bool _frozen;
    private int _switched;
    private int _look, _shot, _frames, _warmup, _step;
    private double _light;
    private readonly bool _remodelled = option("ships", "classic") == "remodelled";
    private Color[]? _dark;
    private Process? _film;
    public bool Done { get; private set; }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private void Set(string name, object? value) => Info(name).SetValue(game, value);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    private static readonly Vector3 Middle = new(0f, 9000f, 0f);
    private Vector3 Ahead = Vector3.Normalize(new Vector3(0.35f, 0.12f, 0.93f));
    private Vector3 Right => Vector3.Normalize(Vector3.Cross(Ahead, Vector3.Up));
    private Vector3 Up => Vector3.Cross(Right, Ahead);
    private bool _skyReady = option("sky", "black") != "procedural";
    private const int Steps = 25;
    private float Moment => _clip != "" ? _frames / _fps : _measure ? _dark is null ? 1.24f : _step * 1.25f / Steps : _shots[_shot].Contains('@') ? F(_shots[_shot].Split('@')[1]) : F(option("time", "0.1"));

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > _limit) throw new TimeoutException($"NL1 proof timed out at look {_look} shot {_shot} frame {_frames}");
        if (Get<object>("_state").ToString() != "Flying" || Done) return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen)
            {
                freeze(); _frozen = true;
                if (_hud == "own") Get<HudSettings>("_hudSettings").Skin = "modern";   // the profile above counts as an old one, which starts classic
                if (!_skyReady)
                {
                    // One environment for the sector, always with the same seed, and the camera towards its cloud.
                    var clusters = (Dictionary<short, DataClusterIGC>)world.Clusters;
                    var cluster = clusters[own.SectorId] with { PosterName = "globe" + option("globe", "5"), StarSeed = 5 };
                    clusters[own.SectorId] = cluster;
                    var cloud = Allegiance.ClientCore.MonoGame.Rendering.Sky.SectorLook.From(cluster).CloudDirection;
                    Ahead = Vector3.Normalize(new Vector3(cloud.X, cloud.Y, cloud.Z));
                }
            }
            if (!_skyReady) _skyReady = Get<Allegiance.ClientCore.MonoGame.Rendering.Sky.ProceduralSkyRenderer?>("_proceduralSky") is { Settled: true };
            Stage(world, own);
        }
    }

    private void Stage(ClientWorld world, ShipEntity own)
    {
        // The server stands still, so the client would show "connection lost" after 20 seconds.
        Set("_disconnectTransitioned", true);
        Set("_briefingDismissed", true); Set("_hideHud", _hud == "off");
        if (_hud == "off") typeof(ClientWorld).GetProperty("Graph")!.SetValue(world, null);
        else if (_hud != "own") Get<HudSettings>("_hudSettings").Style = _hud == "modern" ? HudStyle.Modern : HudStyle.Classic;
        Set("_gameSeconds", 40.0 + Moment); Set("_nowSeconds", 50.0 + Moment);   // 50 = forty periods of the lights
        if (_remodelled)
        {
            var hd = Get<Allegiance.ClientCore.MonoGame.Rendering.HdMaterialRenderer>("_hdMaterials");
            hd.Mode = Allegiance.ClientCore.MonoGame.Rendering.HdDrawMode.Pbr;
            var hulls = Get<Allegiance.ClientCore.MonoGame.Rendering.NativeShipRenderer>("_nativeShipRenderer");
            hulls.HdTexturesEnabled = hulls.HdPbrEnabled = true;
        }
        if (option("panel", "off") != "off")
        {
            // TM2 — the settings page at the texture memory row, after as many steps to the right.
            Set("_graphicsSettingsVisible", true); Set("_graphicsRow", 25);
            for (; _panelSteps < int.Parse(option("panel", "0")) && _frames > 400; _panelSteps++)
                typeof(Game1).GetMethod("StepTextureMemory", Hidden)!.Invoke(game, [1]);
        }
        if (option("switch", "off") == "on" && _look != _switched)   // WL1 — the look key between two looks of the sheet
        {
            typeof(Game1).GetMethod("SwitchWholeLook", Hidden)!.Invoke(game, null);
            _switched = _look;
        }
        var visuals = Get<VisualOptions>("_visuals");
        if (VisualFlags.Find("modelLights.look") is not null) visuals.SetChoice("modelLights.look", Math.Max(Array.IndexOf(Names, _looks[_look]), 0));
        visuals.SetToggle(VisualFlags.SubtleDustKey, false);
        Get<DebrisGeo>("_debrisGeo").Clear();
        ((Dictionary<short, DataWarpIGC>)world.Warps).Clear();
        ((Dictionary<short, DataAsteroidIGC>)world.Asteroids).Clear();
        ((Dictionary<short, DataStationIGC>)world.Stations).Clear();
        ((Dictionary<short, ProbeEntity>)world.Probes).Clear();
        ((Dictionary<short, MissileEntity>)world.Missiles).Clear();
        ((Dictionary<short, TreasureEntity>)world.Treasures).Clear();
        var ships = (Dictionary<short, ShipEntity>)world.Ships;
        _used.Clear(); _used.Add(own.ShipId);
        // The ships jump to their places, so what their engines left behind goes.
        if (_clip == "") ((ShipMotionTrailRibbons)typeof(Game1).GetProperty("_motionTrail", Hidden)!.GetValue(game)!).Reset();
        string[] parts = _shots[_shot].Split('@')[0].Split(':');
        if (_clip != "") Pass(world, own, Moment, Moment);
        else switch (parts[0])
        {
            case "ship": case "probe": case "station": Single(world, own, parts); break;
            case "close": Close(world, own); break;
            case "fight": Fight(world, own); break;
            case "crowd": Crowd(world, own, int.Parse(parts[1])); break;
            case "pass": Pass(world, own, F(parts[1]), F(parts[1])); break;
            case "smoke": Smoke(world, own, F(parts[1])); break;
            case "yard": Yard(world, own, F(parts[1])); break;
            case "tour": Tour(world, own, parts); break;
            case "missiles": case "pickups": Row(world, own, parts[0], F(parts[1]), int.Parse(parts[2])); break;
            case "cockpit": Look(Middle, Ahead); Pose(own, Middle, Ahead, default); Set("_freeCamActive", false); Set("_cameraMode", CameraMode.Cockpit); break;
            default: throw new ArgumentException(_shots[_shot]);
        }
        foreach (var id in ships.Keys.Where(k => !_used.Contains(k)).ToArray()) ships.Remove(id);
    }

    private readonly HashSet<short> _used = [];

    // ---- the scenes ----
    private float Size(string kind, short type) => kind switch
        { "ship" => core.HullTypes[type].Length * 0.5f, "probe" => core.ProbeTypes[type].Radius, _ => core.StationTypes[type].Radius };

    private Vector3 Turned(float degrees, float pitch = 0f)
    {
        float a = MathHelper.ToRadians(degrees), b = MathHelper.ToRadians(pitch);
        return Vector3.Normalize((-Ahead * MathF.Cos(a) + Right * MathF.Sin(a)) * MathF.Cos(b) + Up * MathF.Sin(b));
    }

    private void Single(ClientWorld world, ShipEntity own, string[] parts)
    {
        short type = short.Parse(parts[1]);
        float distance = F(parts[2]) * Size(parts[0], type), turn = parts.Length > 3 ? F(parts[3]) : 35f, pitch = parts.Length > 4 ? F(parts[4]) : -12f;
        if (parts[0] == "ship") Extra(world, own, 901, type, Middle, Turned(turn, pitch), default);
        else if (parts[0] == "station") Station(world, own, 950, type, Middle, Turned(turn, pitch));
        else Probe(world, own, 970, type, Middle, 1f);
        Look(Middle - Ahead * distance, Ahead);
    }

    /// <summary>RM1 — eight different stations in view, as many as a home sector has.</summary>
    private void Yard(ClientWorld world, ShipEntity own, float radii)
    {
        var types = core.StationTypes.Values.GroupBy(t => t.ModelName).Select(g => g.First()).OrderBy(t => t.StationTypeId).Where((_, i) => i % 10 == 3).Take(8).ToArray();
        for (int i = 0; i < types.Length; i++)
        {
            float r = types[i].Radius;
            Station(world, own, (short)(950 + i), types[i].StationTypeId, Middle + Ahead * radii * r + Right * (i % 4 - 1.5f) * 2.2f * r + Up * (i / 4 - .5f) * 2.4f * r, Turned(40f * i));
        }
        Look(Middle, Ahead);
    }

    private readonly Stopwatch _tourClock = new();
    private readonly List<double> _tourMs = [];
    private double _tourFrame;
    private bool _tourOver;
    private int _panelSteps;

    /// <summary>TM1 — a flight past every ship and station of the given factions, one group after the other, close enough for
    /// full detail: what a texture memory limit costs. tour:laps:seconds a group:civ:civ...</summary>
    private void Tour(ClientWorld world, ShipEntity own, string[] parts)
    {
        const int Each = 6;
        int laps = int.Parse(parts[1]); float seconds = F(parts[2]);
        var stems = HdPrewarm.ModelsFor(core, parts.Skip(3).Select(short.Parse)).Select(m => m.Stem).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hulls = core.HullTypes.Values.Where(h => stems.Contains(h.ModelName)).GroupBy(h => h.ModelName.ToLowerInvariant()).Select(g => g.First()).OrderBy(h => h.HullId).ToArray();
        var bases = core.StationTypes.Values.Where(t => stems.Contains(t.ModelName)).GroupBy(t => t.ModelName.ToLowerInvariant()).Select(g => g.First()).OrderBy(t => t.StationTypeId).ToArray();
        int groups = (hulls.Length + Each - 1) / Each;
        // The clock starts when every new model is loaded, as in a match that has begun.
        var looks = Get<NativeShipRenderer>("_nativeShipRenderer");
        if (!_tourClock.IsRunning && !stems.All(looks.LookDecided)) { looks.PreloadLooks(stems.ToArray()); game.IsFixedTimeStep = false; Look(Middle, Ahead); return; }
        if (!_tourClock.IsRunning) { _tourClock.Start(); game.IsFixedTimeStep = false; Console.WriteLine($"[nl1] tour: {hulls.Length} ships and {bases.Length} stations in {groups} groups"); }
        double now = _tourClock.Elapsed.TotalSeconds;
        int step = (int)(now / seconds);
        if (step >= groups * laps) { _tourOver = true; step = groups * laps - 1; }
        int group = step % groups;
        for (int i = 0; i < Each && group * Each + i < hulls.Length; i++)
        {
            var hull = hulls[group * Each + i];
            float r = hull.Length * .5f, far = 2.2f * r;
            Extra(world, own, (short)(1000 + group * Each + i), hull.HullId, Middle + Ahead * far + Right * (i % 3 - 1f) * r * 1.5f + Up * (i / 3 - .5f) * r * 1.5f, Turned(40f * i), default);
        }
        if (bases.Length > 0)
        {
            var type = bases[group % bases.Length];
            Station(world, own, 950, type.StationTypeId, Middle + Ahead * type.Radius * 3f, Turned(30f));
        }
        Look(Middle, Ahead);
    }

    /// <summary>RM1 — sixteen different missiles or pickups side by side, from the given one on.</summary>
    private void Row(ClientWorld world, ShipEntity own, string kind, float distance, int first)
    {
        Vector3 At(int i) => Middle + Ahead * distance + Right * (i % 4 - 1.5f) * .3f * distance + Up * (1.5f - i / 4) * .2f * distance;
        if (kind == "missiles")
        {
            var types = core.MissileTypes.Keys.GroupBy(t => MissileModelSource.ResolveModelName(t, core.MissileTypes)).Select(g => g.First()).Skip(first).Take(16).ToArray();
            for (int i = 0; i < types.Length; i++)
                ((Dictionary<short, MissileEntity>)world.Missiles)[(short)(980 + i)] = new() { MissileId = (short)(980 + i), LauncherId = own.ShipId, TypeId = types[i],
                    ClusterId = own.SectorId, Position = S(At(i)), Forward = S(Turned(70f, 20f)), LastUpdatedLocalMs = Environment.TickCount64 };
            if (_frames == 0) Console.WriteLine($"[nl1] missiles {string.Join(' ', types.Select(t => MissileModelSource.ResolveModelName(t, core.MissileTypes)))}");
        }
        else
        {
            var types = core.PartTypes.Values.Where(p => p.PartId > 0).GroupBy(p => p.ModelName).Select(g => g.First()).Skip(first).Take(16).ToArray();
            for (int i = 0; i < types.Length; i++)
                ((Dictionary<short, TreasureEntity>)world.Treasures)[(short)(980 + i)] = new() { TreasureId = (short)(980 + i), ClusterId = own.SectorId, PayloadId = types[i].PartId,
                    Amount = 1, Code = TreasureCode.Part, Position = S(At(i)) };
            if (_frames == 0) Console.WriteLine($"[nl1] pickups {string.Join(' ', types.Select(t => t.ModelName))}");
        }
        Look(Middle, Ahead);
    }

    /// <summary>The 4K close-up: a Ga'Taraan fighter in front of a Ga'Taraan capital ship.</summary>
    private void Close(ClientWorld world, ShipEntity own)
    {
        Extra(world, own, 901, 123, Middle + Ahead * 21f - Right * 6.5f - Up * 1.6f, Turned(38f, 6f), default);
        Extra(world, own, 902, 288, Middle + Ahead * 44f + Right * 17f + Up * 7f, Turned(30f, 4f), default);
        Extra(world, own, 903, 144, Middle + Ahead * 330f + Right * 60f - Up * 34f, Turned(48f, 3f), default);
        Look(Middle, Ahead);
    }

    /// <summary>A slow pass along all the ships of the sheet, a probe and a station.</summary>
    private void Pass(ClientWorld world, ShipEntity own, float t, float moment)
    {
        var eye = Middle + Right * (-34f + 11f * t) + Ahead * (5f * t);
        void Fly(short id, short hull, float x, float y, float z, float turn, float speed)
        {
            var heading = Turned(turn, 2f);
            Extra(world, own, id, hull, Middle + Right * x + Up * y + Ahead * z + heading * speed * t, heading, heading * speed);
        }
        Fly(901, 123, -46f, -9f, 62f, 62f, 9f);
        Fly(902, 288, 6f, 8f, 88f, 40f, 9f);
        Fly(903, 1, 62f, -20f, 150f, 28f, 6f);
        Fly(904, 291, 60f, 34f, 470f, 48f, 9f);
        Fly(905, 144, -300f, 46f, 640f, 56f, 9f);
        Fly(906, 225, 330f, -90f, 1050f, 38f, 9f);
        Probe(world, own, 970, 101, Middle + Right * 27f - Up * 9f + Ahead * 58f, 1f);
        Station(world, own, 950, 15, Middle - Right * 40f + Up * 640f + Ahead * 2500f, Turned(30f, 0f));
        Look(eye, Ahead);
    }

    private void Fight(ClientWorld world, ShipEntity own)
    {
        var random = new Random(11);
        float N() => (float)random.NextDouble() * 2f - 1f;
        short[] hulls = [123, 288, 1, 123, 188, 288, 122, 49];
        for (int i = 0; i < 44; i++)
        {
            var at = Middle + Ahead * (60f + 22f * i) + Right * N() * (40f + i * 13f) + Up * N() * (22f + i * 7f);
            var heading = Vector3.Normalize(Ahead * N() + Right * N() + Up * N() * 0.4f);
            Extra(world, own, (short)(901 + i), hulls[i % 8], at, heading, heading * 90f, (short)(i % 2));
        }
        Extra(world, own, 946, 144, Middle + Ahead * 900f - Right * 210f + Up * 50f, Turned(50f), default);
        Extra(world, own, 947, 291, Middle + Ahead * 820f + Right * 290f + Up * 90f, Turned(-40f), default, 0);
        Probe(world, own, 970, 101, Middle + Right * 16f + Up * 7f + Ahead * 70f, 1f);
        Station(world, own, 950, 15, Middle + Right * 300f - Up * 100f + Ahead * 2600f, Turned(30f, 0f));
        Look(Middle, Ahead);
        if (_hud != "off") { Pose(own, Middle, Ahead, default); Set("_freeCamActive", false); Set("_cameraMode", CameraMode.Cockpit); }
    }

    /// <summary>Many ships at every distance: how calm the picture stays.</summary>
    private void Crowd(ClientWorld world, ShipEntity own, int count)
    {
        var random = new Random(5);
        float N() => (float)random.NextDouble() * 2f - 1f;
        short[] hulls = [123, 288, 1, 188, 49, 122, 291, 144];
        for (int i = 0; i < count; i++)
        {
            float far = 70f + 1500f * MathF.Pow((float)random.NextDouble(), 0.8f);
            Extra(world, own, (short)(1000 + i), hulls[i % 40 == 0 ? 6 + i / 40 % 2 : i % 6], Middle + Ahead * far + Right * N() * far * 0.95f + Up * N() * far * 0.5f, Turned(N() * 180f, N() * 30f), default, (short)(i % 2));
        }
        Look(Middle, Ahead);
    }

    private void Smoke(ClientWorld world, ShipEntity own, float hull)
    {
        Probe(world, own, 970, 101, Middle - Right * 13f, 1f);
        Probe(world, own, 971, 101, Middle, hull);
        Extra(world, own, 901, 123, Middle + Right * 16f, Turned(60f), default);
        Look(Middle - Ahead * 42f, Ahead);
    }

    // ---- the pieces ----
    private void Look(Vector3 eye, Vector3 along)
    {
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        camera.Yaw = MathF.Atan2(along.X, along.Z); camera.Pitch = MathF.Asin(along.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        var world = Get<ConnectionSession>("_session").World;
        Pose(world.Ships[world.MyShipId!.Value], eye - along * 300f, along, default);
    }

    private void Probe(ClientWorld world, ShipEntity own, short id, short type, Vector3 at, float hull)
    {
        var probe = new ProbeEntity { ProbeId = id, ProbetypeId = type, SideId = own.SideId, ClusterId = own.SectorId, Position = S(at) };
        typeof(ProbeEntity).GetProperty("Fraction")!.SetValue(probe, hull);
        ((Dictionary<short, ProbeEntity>)world.Probes)[id] = probe;
    }

    private void Station(ClientWorld world, ShipEntity own, short id, short type, Vector3 at, Vector3 heading)
        => ((Dictionary<short, DataStationIGC>)world.Stations)[id] = new DataStationIGC([at.X, at.Y, at.Z], [0, 1, 0], [heading.X, heading.Y, heading.Z], [0, 1, 0, 0],
            own.SectorId, own.SideId, id, type, 255, 255, "Station");

    private void Pose(ShipEntity ship, Vector3 at, Vector3 heading, Vector3 velocity)
    {
        var facing = new Orientation(); facing.Set(S(heading));
        var model = new Ship(ship.ShipId, core.HullTypes[ship.HullId], S(at), S(velocity), facing);
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, ServerShipUpdate.FromModel(ship.ShipId, model, ship.Latest!.Time));
    }

    private void Extra(ClientWorld world, ShipEntity own, short id, short hull, Vector3 at, Vector3 heading, Vector3 velocity, short side = 1)
    {
        _used.Add(id);
        if (world.Ships.TryGetValue(id, out var there) && there.HullId != hull) ((Dictionary<short, ShipEntity>)world.Ships).Remove(id);
        if (!world.Ships.ContainsKey(id))
        {
            world.Apply(new ExportShip { ShipId = id, HullId = hull, SideId = side == 1 ? (short)(1 - own.SideId) : own.SideId, CharacterName = "Pilot" + id });
            void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[id], value);
            With("SectorId", own.SectorId); With("PoseSectorId", own.SectorId); With("StationId", (short)-1);
            With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false); With("Latest", own.Latest!);
        }
        Pose(world.Ships[id], at, heading, velocity);
    }

    // ---- the pictures ----
    public override void Draw(GameTime gameTime)
    {
        if (!_frozen || Done || !_skyReady) return;
        _frames++;
        if (_clip != "") { Film(); return; }
        if (_shots[_shot].StartsWith("tour:", StringComparison.Ordinal))
        {
            if (!_tourClock.IsRunning) return;
            double at = _tourClock.Elapsed.TotalMilliseconds;
            if (_tourMs.Count > 0 || _tourFrame > 0) _tourMs.Add(at - _tourFrame);
            _tourFrame = at;
            if (!_tourOver) return;
            var hd = Get<HdMaterialRenderer>("_hdMaterials");
            Console.WriteLine($"[nl1] tour textures: streaming {hd.Streaming}, {hd.Mode}, {hd.ResidentMaterials} sets, {hd.ResidentBytes >> 20} MiB");
            var ordered = _tourMs.Order().ToArray();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[nl1] tour with {hd.BudgetBytes >> 20} MiB: {ordered.Length} frames, median {ordered[ordered.Length / 2]:0.00} ms, "
                + $"99 % {ordered[ordered.Length * 99 / 100]:0.00} ms, worst {ordered[^1]:0.0} ms, {ordered.Count(ms => ms > 8.3)} over 8.3 ms, {ordered.Count(ms => ms > 16.7)} over 16.7 ms; {hd.Uploads}; peak {hd.Uploads.PeakResidentBytes >> 20} MiB"));
        }
        if (_looks[_look] == "today" || option("from", "") != "")
        {
            // Pictures taken before with single=on: "today" by a build before NL1.
            using var file = File.OpenRead(Path.Combine(_looks[_look] == "today" ? option("today", ".") : option("from", "."), $"{(_looks[_look] == "today" ? "classic" : _looks[_look])}-{_shots[_shot].Replace(':', '-')}.png"));
            using var picture = Texture2D.FromStream(game.GraphicsDevice, file);
            var before = new Color[picture.Width * picture.Height]; picture.GetData(before);
            _tiles.Add((_looks[_look], _shots[_shot], picture.Width, picture.Height, before));
            Next();
            return;
        }
        // The same scene in the next look needs less time to arrive.
        if (_frames < (_measure && _dark is not null ? 2 : int.Parse(option("settle", "7")))) return;
        if (option("times", "off") == "on")
        {
            // Frames as fast as they go; reading the picture back makes each wait for the graphics card.
            game.IsFixedTimeStep = false; Read();
            if (_ms.Count == 0) { _ms.Add(0); _lap.Restart(); return; }
            _ms.Add(_lap.Elapsed.TotalMilliseconds); _lap.Restart();
            if (_ms.Count < 300) return;
            var sorted = _ms.Skip(60).Order().ToArray(); _ms.Clear();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[nl1] times {_shots[_shot]}: median {sorted[sorted.Length / 2]:0.00} ms, 95 % {sorted[sorted.Length * 95 / 100]:0.00} ms"));
        }
        var (w, h, pixels) = Read();
        string look = _looks[_look], shot = _shots[_shot], name = $"{look}-{shot.Replace(':', '-')}";
        if (_measure)
        {
            if (_dark is null) { _dark = pixels; _step = 0; _light = 0; _frames = 0; return; }
            double sum = 0; int peak = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                var (c, o) = (pixels[i], _dark[i]);
                sum += Math.Abs(c.R - o.R) + Math.Abs(c.G - o.G) + Math.Abs(c.B - o.B); peak = Math.Max(peak, Math.Max(c.R - o.R, Math.Max(c.G - o.G, c.B - o.B)));
            }
            _light += sum / 765; _peak = Math.Max(_peak, sum / 765);
            if (++_step < Steps) { _frames = 0; return; }
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[nl1] measure {name}: average light={_light / Steps:0.0} at the peak={_peak:0.0}"));
            _dark = null; _peak = 0;
        }
        if (option("single", "off") == "on") Save(name, w, h, pixels);
        _tiles.Add((look, shot, w, h, pixels));
        Next();
    }

    private double _peak;
    private readonly List<double> _ms = [];
    private readonly Stopwatch _lap = new();

    private void Next()
    {
        _frames = 0;
        if (++_look < _looks.Length && _clip == "") return;
        if (_clip != "" ? _look < _looks.Length : ++_shot < _shots.Length) { if (_clip == "") _look = 0; return; }
        _look = _looks.Length - 1; _shot = Math.Min(_shot, _shots.Length - 1);
        if (option("sheet", "") is { Length: > 0 } sheet) Sheet(sheet);
        Done = true;
        if (option("resources", "off") == "on") OnTheCard.Print(GraphicsDevice);
        Console.WriteLine($"NL1_PROOF_DONE {_watch.Elapsed.TotalSeconds:0} s");
        game.Exit();
    }

    private void Film()
    {
        // The first frames only let the ships and the pictures arrive.
        // The ships jumped to their first place, so what their engines left behind goes.
        if (_warmup < 14) { _warmup++; _frames = 0; ((ShipMotionTrailRibbons)typeof(Game1).GetProperty("_motionTrail", Hidden)!.GetValue(game)!).Reset(); return; }
        var (w, h, pixels) = Read();
        int total = (int)(_fps * _seconds);
        {
            if (_film is null)
            {
                string tool = Environment.GetEnvironmentVariable("NL1_FFMPEG") ?? throw new InvalidOperationException("films need NL1_FFMPEG");
                string file = Path.Combine(output, $"{_clip}-{_looks[_look]}.mp4");
                _film = Process.Start(new ProcessStartInfo(tool, string.Create(CultureInfo.InvariantCulture,
                    $"-loglevel error -y -f rawvideo -pix_fmt rgba -s {w}x{h} -r {_fps} -i - -c:v libx264 -preset medium -crf {option("crf", "20")} -pix_fmt yuv420p -movflags +faststart \"{file}\""))
                    { RedirectStandardInput = true })!;
            }
            _film.StandardInput.BaseStream.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()));
        }
        if (_frames < total) return;
        if (_film is not null) { _film.StandardInput.Close(); _film.WaitForExit(); if (_film.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed"); _film = null; }
        _warmup = 0;
        Next();
    }

    private (int, int, Color[]) Read()
    {
        var gd = game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        // The game draws this page after everything else, so also after this tool.
        if (option("panel", "off") != "off") typeof(Game1).GetMethod("DrawGpuBudgetOverlay", Hidden)!.Invoke(game, null);
        var pixels = new Color[w * h]; gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return (w, h, pixels);
    }

    private void Save(string name, int w, int h, Color[] pixels, bool jpeg = false)
    {
        using var texture = new Texture2D(game.GraphicsDevice, w, h); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + (jpeg ? ".jpg" : ".png")));
        if (jpeg) texture.SaveAsJpeg(file, w, h); else texture.SaveAsPng(file, w, h);
    }

    private static Color[] Shrink(int w, int h, Color[] p, int tw, int th, int crop)
    {
        // Cut around the middle first, with the tile's shape.
        int cw = crop > 0 ? Math.Min(crop, w) : w, ch = crop > 0 ? Math.Min(h, cw * th / tw) : h, cx = (w - cw) / 2, cy = (h - ch) / 2;
        var o = new Color[tw * th];
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                int x0 = cx + x * cw / tw, x1 = Math.Max(x0 + 1, cx + (x + 1) * cw / tw), y0 = cy + y * ch / th, y1 = Math.Max(y0 + 1, cy + (y + 1) * ch / th);
                int r = 0, g = 0, b = 0, n = 0;
                for (int j = y0; j < y1; j++) for (int i = x0; i < x1; i++) { var c = p[j * w + i]; r += c.R; g += c.G; b += c.B; n++; }
                o[y * tw + x] = new Color(r / n, g / n, b / n);
            }
        return o;
    }

    private void Sheet(string name)
    {
        var tile = option("tile", "480x270").Split('x').Select(int.Parse).ToArray();
        int tw = tile[0], th = tile[1], crop = option("crop", "0") is "auto" ? -1 : int.Parse(option("crop", "0"));
        bool byLook = option("rows", "shot") == "look";
        int perRow = byLook ? _shots.Length : _looks.Length;
        if (option("columns", "") is { Length: > 0 } columns) perRow = int.Parse(columns);
        var order = byLook ? _tiles : _tiles.OrderBy(t => Array.IndexOf(_shots, t.Shot)).ToList();
        int w = tw * perRow, h = th * ((order.Count + perRow - 1) / perRow);
        var gd = game.GraphicsDevice;
        using var target = new RenderTarget2D(gd, w, h);
        using var batch = new SpriteBatch(gd);
        var font = Get<SpriteFont>("_hudSmall");
        var drawn = new List<Texture2D>();
        gd.SetRenderTarget(target); gd.Clear(Color.Black);
        batch.Begin(blendState: BlendState.AlphaBlend);
        for (int i = 0; i < order.Count; i++)
        {
            var t = order[i];
            var small = new Texture2D(gd, tw, th); small.SetData(Shrink(t.W, t.H, t.Pixels, tw, th, crop >= 0 ? crop : Reach(t.Shot, t.W))); drawn.Add(small);
            var at = new Vector2(i % perRow * tw, i / perRow * th);
            batch.Draw(small, at, Color.White);
            batch.DrawString(font, t.Look + "  " + Label(t.Shot), at + new Vector2(8, 5), Color.White, 0f, Vector2.Zero, 0.7f, SpriteEffects.None, 0f);
        }
        batch.End(); gd.SetRenderTarget(null);
        var pixels = new Color[w * h]; target.GetData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        Save(name, w, h, pixels, jpeg: option("png", "off") != "on");
        foreach (var t in drawn) t.Dispose();
    }

    /// <summary>A cut that shows the whole model, whatever its distance.</summary>
    private static int Reach(string shot, int width) => (int)(width * 1.9f / MathF.Max(F(shot.Split('@')[0].Split(':')[2]), 1.9f));

    private string Label(string shot)
    {
        var p = shot.Split('@')[0].Split(':');
        return (shot.Contains('@') ? shot.Split('@')[1] + " s  " : "") + (p[0] switch
        {
            "ship" => core.HullTypes[short.Parse(p[1])].Name + "  " + p[2] + " r", "station" => core.StationTypes[short.Parse(p[1])].Name + "  " + p[2] + " r",
            "probe" => "Probe " + p[1] + "  " + p[2] + " r", _ => shot,
        });
    }
}
