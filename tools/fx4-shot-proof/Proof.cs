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
using Allegiance.Core.Visual;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>Puts ships, shots and the camera in place before every frame and takes the pictures. Every frame shows a chosen
/// moment, whatever the wall clock says, so a film runs at its own speed on a slow machine.</summary>
sealed class Proof(Game1 game, StaticCore core, string output, Func<string, string, string> option, Action freeze) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] Names = ["classic", "a", "b"];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string[] _looks = option("looks", "classic,a,b").Split(',');
    private readonly string[] _shots = option("shots", "66:60:side").Split(',');
    private readonly string _clip = option("clip", ""), _hud = option("hud", "off");
    private readonly bool _measure = option("measure", "off") == "on", _still = option("still", "off") == "on", _strip = option("strip", "off") == "on";
    private readonly float _fps = F(option("fps", "30")), _seconds = F(option("seconds", "6")), _slow = F(option("slow", "1"));
    private readonly double _limit = double.Parse(option("limit", "100"));
    private readonly List<(string Look, string Shot, int W, int H, Color[] Pixels)> _tiles = [];
    private readonly List<ProjectileEntity> _fired = [];
    private bool _frozen;

    private int _look, _shot, _frames, _lag, _warmup, _again;
    private long _posedAt;
    private Color[]? _empty;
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
    private float Moment => _clip != "" ? _frames / _fps / _slow : F(option("time", "0.31"));

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > _limit) throw new TimeoutException($"FX4 proof timed out at look {_look} shot {_shot} frame {_frames}");
        if (Get<object>("_state").ToString() != "Flying" || Done) return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen)
            {
                freeze(); _frozen = true;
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
        else Get<HudSettings>("_hudSettings").Style = _hud == "modern" ? HudStyle.Modern : HudStyle.Classic;
        Set("_gameSeconds", 40.0 + Moment);
        var visuals = Get<VisualOptions>("_visuals");
        // today, cannon-a and cannon-b (FX5): every shot in look A, the laser cannons as named; classic is all native.
        string look = _looks[_look];
        visuals.SetChoice("shots.look", Math.Max(Array.IndexOf(Names, look), look is "today" or "cannon-a" or "cannon-b" ? 1 : 0));
        visuals.SetChoice("laserCannon.look", look switch { "cannon-a" => 1, "cannon-b" => 2, _ => 0 });
        visuals.SetToggle(VisualFlags.SubtleDustKey, false);
        ((Dictionary<short, DataWarpIGC>)world.Warps).Clear();
        ((Dictionary<short, DataAsteroidIGC>)world.Asteroids).Clear();
        ((Dictionary<short, DataStationIGC>)world.Stations).Clear();
        var ships = (Dictionary<short, ShipEntity>)world.Ships;
        foreach (var id in ships.Keys.Where(k => k != own.ShipId && k is < 901 or > 960).ToArray()) ships.Remove(id);
        // The shots' clock starts now plus the time the last frame took from here to its own reading of the clock.
        _posedAt = Environment.TickCount64;
        // The dust between the ships is random: without it two runs give the same picture to the last pixel.
        if (_still) Get<DebrisGeo>("_debrisGeo").Clear();
        if (option("hit", "") is { Length: > 0 } hit) HoldHit(F(hit));
        _fired.Clear();
        ((List<ChaffEntity>)world.Chaff).Clear();
        Pose(own, Middle + Up * 5000f, Ahead, default);
        string[] parts = _shots[_shot].Split(':');
        if (_clip == "pass") PassBy(world, own);
        else if (_clip == "duel") Duel(world, own);
        else if (_clip == "capital" || parts[0] == "capital") Capital(world, own, _clip != "" ? Moment : F(parts.Length > 1 ? parts[1] : "1"));
        else if (parts[0] == "gallery") Gallery();
        else if (parts[0] == "chaff") Chaff(world, own, parts);
        else if (parts[0] == "fight") Fight(world, own, parts.Length > 1 ? int.Parse(parts[1]) : 40);
        else if (parts[0] is "gun" or "cockpit") Gun(own, parts[0] == "cockpit");
        else Single(parts);
        var live = (List<ProjectileEntity>)typeof(ClientWorld).GetField("_projectiles", Hidden)!.GetValue(world)!;
        live.Clear();
        // A measured shot is drawn twice: first without the shot, then with it.
        if (!_measure || _empty is not null) live.AddRange(_fired);
    }

    // ---- the scenes ----
    private void Single(string[] parts)
    {
        short type = short.Parse(parts[0]);
        float distance = F(parts[1]);
        string angle = parts.Length > 2 ? parts[2] : "side";
        // A fourth part moves the picture along the bolt: 125 puts the middle of a laser cannon's model there, 250 its point.
        float ahead = parts.Length > 3 ? F(parts[3]) : 0f;
        float turn = angle switch { "side" => 90f, "end" => 180f, "away" => 0f, _ => F(angle) };
        float a = MathHelper.ToRadians(turn);
        // The camera looks along Ahead; the shot flies at this angle to it, a little upwards when it is not end on.
        var flight = Vector3.Normalize(Ahead * MathF.Cos(a) + Right * MathF.Sin(a) + Up * (turn is 0f or 180f ? 0f : 0.12f));
        Look(Middle - Ahead * distance, Ahead);
        float age = MathF.Min(Moment, core.ProjectileTypes[type].Lifespan * 0.5f);
        Shoot(type, Middle - flight * core.ProjectileTypes[type].Speed * age - flight * ahead, flight, default, age, 901);
    }

    /// <summary>CS1 — a chaff at a distance and an age; with "ship" the fighter that dropped it flies beside it.</summary>
    private void Chaff(ClientWorld world, ShipEntity own, string[] parts)
    {
        float distance = F(parts[1]), age = parts.Length > 2 ? F(parts[2]) : 1f;
        ((List<ChaffEntity>)world.Chaff).Add(new ChaffEntity
        {
            Etid = core.ChaffTypes.Keys.Min(), P0 = S(Middle), V0 = default,
            ReceivedLocalMs = _posedAt + _lag - (long)MathF.Round(age * 1000f),
        });
        if (parts.Length <= 3) ((Dictionary<short, ShipEntity>)world.Ships).Remove(901);
        else Extra(world, own, 901, short.Parse(option("hull", "123")), Middle + Right * 17f + Up * 2f, Vector3.Normalize(Right + Ahead * 0.5f), default);
        Look(Middle + (parts.Length > 3 ? Right * 7f : default) - Ahead * distance, Ahead);
    }

    private void Gallery()
    {
        var types = core.ProjectileTypes.Keys.Where(id => core.ProjectileTypes[id].Radius < 1000f).Order().ToArray();
        const int Columns = 14;
        for (int i = 0; i < types.Length; i++)
        {
            var p = core.ProjectileTypes[types[i]];
            // Every shot at the distance at which it fills its cell; the laser beams keep a distance that shows their ends.
            var visual = ProjectileVisual.Resolve(p);
            float reach = visual.Kind == ProjectileVisualKind.Billboard ? p.Radius * 2.1f : MathF.Min(p.Radius, 100f) * 1.1f;
            float distance = MathF.Max(reach * 14.5f, 40f), cell = distance * 0.115f;
            int c = i % Columns, r = i / Columns;
            var at = Ahead * distance + Right * (c - (Columns - 1) / 2f) * cell + Up * (2.5f - r) * cell * 1.08f;
            Shoot(types[i], Middle + at - Vector3.Normalize(Right + Ahead * 0.5f) * p.Speed * 0.12f, Vector3.Normalize(Right + Ahead * 0.5f), default, 0.12f, -1);
        }
        Look(Middle, Ahead);
    }

    /// <summary>A gun that fires on its beat: every round it has in the air at this moment.</summary>
    private void Burst(short type, float interval, Func<float, (Vector3 At, Vector3 Heading, Vector3 Velocity)> ship, Vector3[] muzzles, short launcher, float now, float until = 99f)
    {
        var p = core.ProjectileTypes[type];
        for (int i = Math.Max(0, (int)((now - p.Lifespan) / interval)); i * interval <= MathF.Min(now, until); i++)
        {
            float age = now - i * interval;
            if (age >= p.Lifespan) continue;
            var (at, heading, velocity) = ship(i * interval);
            var side = Vector3.Normalize(Vector3.Cross(heading, Vector3.Up)); var top = Vector3.Cross(side, heading);
            foreach (var m in muzzles) Shoot(type, at + side * m.X + top * m.Y + heading * m.Z, heading, velocity, age, launcher);
        }
    }

    private static readonly Vector3[] Pair = [new(-4.6f, -0.6f, 5f), new(4.6f, -0.6f, 5f)];
    private short Weapon => short.Parse(option("weapon", "66"));
    private float Interval => core.PartTypes.Values.Select(t => t.Type).OfType<DataPartTypeIGC.Weapon>().First(w => w.ProjectileTypeId == Weapon).DtimeBurst;

    /// <summary>A fighter comes towards the camera, fires past it and flies by.</summary>
    private void PassBy(ClientWorld world, ShipEntity own)
    {
        float t = Moment;
        var heading = Vector3.Normalize(-Ahead + Right * 0.10f);
        (Vector3, Vector3, Vector3) Ship(float s) => (Middle + Ahead * (330f - s * 62f) - Right * (20f - s * 1f) - Up * 7f, heading, heading * 62f);
        var (at, _, velocity) = Ship(t);
        Extra(world, own, 901, short.Parse(option("hull", "123")), at, heading, velocity);
        Burst(Weapon, Interval, Ship, Pair, 901, t);
        var target = Vector3.Lerp(at, Middle + Ahead * 60f, 0.25f);
        Look(Middle, Vector3.Normalize(target - Middle));
    }

    /// <summary>Two ships circle each other and shoot, seen from the side.</summary>
    private void Duel(ClientWorld world, ShipEntity own)
    {
        float t = Moment;
        (Vector3 At, Vector3 Heading, Vector3 Velocity) Ship(float s, float phase)
        {
            Vector3 Place(float q) { float w = q * 0.42f + phase; return Middle + Ahead * (150f + 55f * MathF.Sin(w)) + Right * 105f * MathF.Cos(w) + Up * 16f * MathF.Sin(w * 1.7f); }
            var here = Place(s); var velocity = (Place(s + 0.02f) - here) / 0.02f;
            return (here, Vector3.Normalize(Vector3.Normalize(Place(s) - here + (Middle + Ahead * 150f - here)) + velocity / 900f), velocity);
        }
        short other = short.Parse(option("weapon2", "39"));
        float beat = core.PartTypes.Values.Select(p => p.Type).OfType<DataPartTypeIGC.Weapon>().First(w => w.ProjectileTypeId == other).DtimeBurst;
        var a = Ship(t, 0f); var b = Ship(t, MathHelper.Pi);
        Extra(world, own, 901, short.Parse(option("hull", "123")), a.At, a.Heading, a.Velocity);
        Extra(world, own, 902, own.HullId, b.At, b.Heading, b.Velocity);
        Burst(Weapon, Interval, s => Ship(s, 0f), Pair, 901, t);
        Burst(other, beat, s => Ship(s, MathHelper.Pi), Pair, 902, t);
        Look(Middle, Ahead);
    }

    /// <summary>FX5 — a cruiser and its turrets. For three seconds it fires past the camera, then at a station, seen from behind
    /// and above. Every turret fires bursts of five on the weapon's own beat.</summary>
    private void Capital(ClientWorld world, ShipEntity own, float t)
    {
        const float Cut = 3f, Cycle = 0.95f;
        short hull = short.Parse(option("hull", "142"));
        bool first = t < Cut;
        if (_clip == "" || t < Cut + 0.1f) ((ShipMotionTrailRibbons)typeof(Game1).GetProperty("_motionTrail", Hidden)!.GetValue(game)!).Reset();
        var heading = first ? Vector3.Normalize(-Ahead + Right * 0.16f) : Vector3.Normalize(Ahead * 0.95f + Right * 0.32f - Up * 0.02f);
        var velocity = heading * 60f;
        var start = first ? Middle + Ahead * 640f - Right * 150f - Up * 62f : Middle + Ahead * 290f - Right * 190f - Up * 75f - heading * 60f * Cut;
        Extra(world, own, 901, hull, start + velocity * t, heading, velocity);
        var station = Middle + Ahead * 1350f + Right * 190f - Up * 60f;
        float reach = 99999f;
        if (!first)
        {
            var model = core.StationTypes[short.Parse(option("station", "3"))];
            ((Dictionary<short, DataStationIGC>)world.Stations)[950] = new DataStationIGC([station.X, station.Y, station.Z], [0, 1, 0], [-Ahead.X, 0, -Ahead.Z], [0, 1, 0, 0],
                own.SectorId, (short)(1 - own.SideId), 950, model.StationTypeId, 255, 255, "Station");
            reach = 1f;
        }
        var guns = (SimVec[])typeof(Game1).GetMethod("MuzzleOffsetsFor", Hidden)!.Invoke(game, [core.HullTypes[hull]])!;
        var side = Vector3.Normalize(Vector3.Cross(heading, Vector3.Up)); var top = Vector3.Cross(side, heading);
        var p = core.ProjectileTypes[Weapon];
        for (int g = 0; g < guns.Length; g++)
            for (int burst = 0; burst * Cycle < 6f; burst++)
                for (int shot = 0; shot < 5; shot++)
                {
                    float fired = (first ? 0.1f : Cut) + burst * Cycle + g * 0.21f + shot * Interval, age = t - fired;
                    if (age < 0f || age >= p.Lifespan || (first && fired >= Cut)) continue;
                    var at = start + velocity * fired - side * guns[g].X + top * guns[g].Y - heading * guns[g].Z;
                    // Past the camera first, then at a place on the station of its own for every gun.
                    var aim = first ? Middle - Ahead * 60f + Right * (34f - g * 7f) + Up * (-20f + g * 8f) : station + Right * (g * 45f - 80f) + Up * (g % 2 * 60f - 20f);
                    var along = Vector3.Normalize(aim - at);
                    // The server ends a round at what it hits.
                    if (reach < 99999f && (aim - at).Length() < p.Speed * age + 170f) continue;
                    Shoot(Weapon, at, along, velocity, age, 901);
                }
        Look(Middle, first ? Vector3.Normalize(start + velocity * t * 0.6f + Up * 40f - Middle) : Vector3.Normalize(Ahead + Right * 0.02f - Up * 0.05f));
    }

    private void Fight(ClientWorld world, ShipEntity own, int guns)
    {
        var random = new Random(11);
        float N() => (float)random.NextDouble() * 2f - 1f;
        var types = option("cannons", "off") == "on" ? new short[] { 75, 39, 76, 66, 79, 42, 80, 48 } : new short[] { 66, 39, 73, 42, 58, 1, 34, 13, 81, 10, 45, 48, 87, 21 };
        for (int i = 0; i < guns; i++)
        {
            var at = Middle + Ahead * (90f + 60f * i * 20f / guns) + Right * N() * (60f + i * 260f / guns) + Up * N() * (30f + i * 130f / guns);
            var heading = Vector3.Normalize(Ahead * N() + Right * N() + Up * N() * 0.4f);
            if (i < 24) Extra(world, own, (short)(901 + i), i % 3 == 0 ? (short)123 : own.HullId, at, heading, heading * 90f, (short)(i % 2));
            short type = types[i % types.Length];
            var p = core.ProjectileTypes[type];
            Burst(type, MathF.Max(0.12f, p.Lifespan / 9f), _ => (at, heading, heading * 90f), i % 2 == 0 ? Pair : [new(0, 0, 5)], (short)(901 + i), p.Lifespan * 0.9f);
        }
        Look(Middle, Ahead);
        if (_hud != "off") { Pose(own, Middle, Ahead, default); Set("_freeCamActive", false); Set("_cameraMode", CameraMode.Cockpit); }
    }

    /// <summary>The pilot's own guns, from the chase camera or the cockpit.</summary>
    private void Gun(ShipEntity own, bool cockpit)
    {
        if (option("own", "") is { Length: > 0 } hull) typeof(ShipEntity).GetProperty("HullId")!.SetValue(own, short.Parse(hull));
        Pose(own, Middle, Ahead, Ahead * 100f);
        Burst(Weapon, Interval, s => (Middle + Ahead * 100f * (s - Moment), Ahead, Ahead * 100f), Pair, own.ShipId, Moment);
        Set("_freeCamActive", false); Set("_cameraMode", cockpit ? CameraMode.Cockpit : CameraMode.Chase);
    }

    // ---- the pieces ----
    /// <summary>DF1: the own ship was hit just now, and the screen's answer to it stays at this strength.</summary>
    private void HoldHit(float strength)
    {
        var tracker = Get<object>("_flashTracker");
        float now = (float)Get<double>("_nowSeconds");
        void Put(string field, float value) => tracker.GetType().GetField(field, Hidden)!.SetValue(tracker, value);
        Put("_timeLastDamage", now); Put("_glowPeak", strength); Put("_glowFrom", strength); Put("_glowAt", now);
    }

    private void Shoot(short type, Vector3 from, Vector3 heading, Vector3 carried, float age, short launcher)
    {
        var p = core.ProjectileTypes[type];
        _fired.Add(new ProjectileEntity
        {
            ProjectileTypeId = type, LauncherId = launcher, LauncherType = IgcObjectType.Ship, Forward = S(heading), Lifespan = p.Lifespan,
            Position = S(_still ? from + heading * p.Speed * age : from), Velocity = S(heading * p.Speed + carried),
            // Not yet fired: such a round stands at its first place with no spin.
            ReceivedLocalMs = _still ? _posedAt + 60000 : _posedAt + _lag - (long)MathF.Round(age * 1000f),
        });
    }

    private void Look(Vector3 eye, Vector3 along)
    {
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        camera.Yaw = MathF.Atan2(along.X, along.Z); camera.Pitch = MathF.Asin(along.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        // Shots are drawn around the own ship, so it stays near, out of sight behind the camera.
        var world = Get<ConnectionSession>("_session").World;
        Pose(world.Ships[world.MyShipId!.Value], eye - along * 300f, along, default);
    }

    private void Pose(ShipEntity ship, Vector3 at, Vector3 heading, Vector3 velocity)
    {
        var facing = new Orientation(); facing.Set(S(heading));
        var model = new Ship(ship.ShipId, core.HullTypes[ship.HullId], S(at), S(velocity), facing);
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, ServerShipUpdate.FromModel(ship.ShipId, model, ship.Latest!.Time));
    }

    private void Extra(ClientWorld world, ShipEntity own, short id, short hull, Vector3 at, Vector3 heading, Vector3 velocity, short side = 1)
    {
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
        if (!_frozen || Done) return;
        // The game read its clock a little after the shots were placed. A frame whose delay was not the expected one is drawn again.
        int lag = (int)Math.Clamp(Get<long>("_frameTimeMs") - _posedAt, 0, 1000);
        bool exact = lag == _lag;
        _lag = lag;
        if (!_skyReady || (!exact && _again++ < 30)) return;
        _again = 0;
        _frames++;
        if (_clip != "") { Film(); return; }
        if (_frames < int.Parse(option("settle", "8"))) return;
        var (w, h, pixels) = Read();
        if (_measure && _empty is null) { _empty = pixels; _frames = 0; return; }
        string look = _looks[_look], shot = _shots[_shot], name = $"{look}-{shot.Replace(':', '-')}";
        if (_still) Console.WriteLine($"[fx4] hash {name} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan())))[..16]}");
        if (_measure) Measure(name, w, h, pixels);
        if (option("single", "off") == "on") Save(name, w, h, pixels);
        // Pictures an earlier run saved with single=on, in front of this one.
        foreach (string pair in option("beside", "").Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            using var saved = Texture2D.FromFile(game.GraphicsDevice, Path.Combine(pair.Split('=')[1], name + ".png"));
            var old = new Color[saved.Width * saved.Height]; saved.GetData(old);
            _tiles.Add((pair.Split('=')[0], shot, saved.Width, saved.Height, old));
        }
        _tiles.Add((option("label", look), shot, w, h, pixels));
        _empty = null;
        Next();
    }

    private void Next()
    {
        _frames = 0;
        if (++_shot < _shots.Length) return;
        _shot = 0;
        if (++_look < _looks.Length) return;
        _look--; _shot = _shots.Length - 1;
        if (option("sheet", "") is { Length: > 0 } sheet) Sheet(sheet);
        Done = true;
        Console.WriteLine($"FX4_PROOF_DONE {_watch.Elapsed.TotalSeconds:0} s, clock lag {_lag} ms");
        game.Exit();
    }

    private void Film()
    {
        // The first frames only let the ships and the pictures arrive.
        // The ships jumped to their first place, so what their engines left behind goes.
        if (_warmup < 14) { _warmup++; _frames = 0; ((ShipMotionTrailRibbons)typeof(Game1).GetProperty("_motionTrail", Hidden)!.GetValue(game)!).Reset(); return; }
        var (w, h, pixels) = Read();
        int total = (int)(_fps * _seconds);
        if (_strip)
        {
            if (_frames % (total / 8) == 0) _tiles.Add((_looks[_look], $"{_frames / _fps:0.0} s", w, h, pixels));
        }
        else
        {
            if (_film is null)
            {
                string tool = Environment.GetEnvironmentVariable("FX4_FFMPEG") ?? throw new InvalidOperationException("films need FX4_FFMPEG");
                string file = Path.Combine(output, $"{_clip}-{_looks[_look]}{(_slow > 1f ? "-slow" : "")}.mp4");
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

    private void Measure(string name, int w, int h, Color[] p)
    {
        double sum = 0; int lit = 0, peak = 0;
        for (int i = 0; i < p.Length; i++)
        {
            var c = p[i]; var o = _empty![i];
            int v = Math.Max(c.R - o.R, Math.Max(c.G - o.G, c.B - o.B));
            sum += (c.R + c.G + c.B - o.R - o.G - o.B) / 3.0; peak = Math.Max(peak, v);
            if (v >= 24) lit++;
        }
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[fx4] measure {name}: light={sum / 255:0.0} lit={lit} peak={peak}"));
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
        int tw = tile[0], th = tile[1], crop = int.Parse(option("crop", "0"));
        bool byLook = option("rows", "shot") == "look" || _strip;
        int perRow = _strip ? 8 : byLook ? _shots.Length : _looks.Length;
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
            var small = new Texture2D(gd, tw, th); small.SetData(Shrink(t.W, t.H, t.Pixels, tw, th, crop)); drawn.Add(small);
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

    private string Label(string shot)
    {
        var parts = shot.Split(':');
        if (!short.TryParse(parts[0], out short type)) return shot;
        string weapon = core.PartTypes.Values.Where(p => p.Type is DataPartTypeIGC.Weapon g && g.ProjectileTypeId == type).Select(p => p.Name).FirstOrDefault() ?? "type " + type;
        return weapon + "  " + string.Join(' ', parts.Skip(1));
    }
}
