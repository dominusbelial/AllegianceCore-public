using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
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

/// <summary>Flies ships along set paths, one step of 1/fps second for each picture whatever the wall clock says, and takes the
/// pictures. The game itself decides who has an exhaust, from the afterburner bit of the ships' updates.</summary>
sealed class Proof : DrawableGameComponent
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] Names = ["standard", "classic", "a", "b"];
    private readonly Game1 _game;
    private readonly StaticCore _core;
    private readonly string _output;
    private readonly Func<string, string, string> _option;
    private readonly Action _freeze;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string[] _looks, _scenes;
    private readonly string _clip, _hud;
    private readonly float _fps, _slow, _settle, _speed;
    private readonly Dictionary<string, Color[]> _empty = [];
    private readonly Dictionary<short, float> _roll = [];
    private bool _frozen, _skyReady, _posed;
    private int _look, _scene, _frames;
    private float _t, _drawn = -1f;
    private Process? _film;
    public bool Done { get; private set; }

    public Proof(Game1 game, StaticCore core, string output, Func<string, string, string> option, Action freeze) : base(game)
    {
        (_game, _core, _output, _option, _freeze) = (game, core, output, option, freeze);
        _looks = option("looks", "standard,classic,a,b").Split(',');
        _scenes = option("scenes", "123:behind").Split(',');
        _clip = option("clip", ""); _hud = option("hud", "off");
        _fps = F(option("fps", _clip != "" ? "30" : "60")); _slow = F(option("slow", "1")); _settle = F(option("settle", "1.7")); _speed = F(option("speed", "110"));
        _skyReady = option("sky", "black") != "procedural";
        // The game's own clock runs at the same step, so the thrust power and the smoke do too.
        game.IsFixedTimeStep = true;
        game.TargetElapsedTime = TimeSpan.FromSeconds(1.0 / _fps / _slow);
        game.MaxElapsedTime = game.TargetElapsedTime;
    }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(_game)!;
    private T T_<T>(string name) => (T)(typeof(Game1).GetProperty(name, Hidden)?.GetValue(_game) ?? Info(name).GetValue(_game))!;
    private void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    private static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }
    private static readonly Vector3 Middle = new(0f, 3000f, 0f);
    private Vector3 _ahead = Vector3.Normalize(new Vector3(0.35f, 0.12f, 0.93f));
    private Vector3 Right => Vector3.Normalize(Vector3.Cross(_ahead, Vector3.Up));
    private Vector3 Up => Vector3.Cross(Right, _ahead);
    private float Radius(short hull) => _core.HullTypes[hull].Length / 2f;

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > double.Parse(_option("limit", "110"))) throw new TimeoutException($"BP1 proof timed out at look {_look} scene {_scene} frame {_frames}");
        if (Get<object>("_state").ToString() != "Flying" || Done) return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen)
            {
                _freeze(); _frozen = true;
                Set("_remoteShipDeadReckoning", false);
                if (!_skyReady)
                {
                    // One environment for the sector, always with the same seed, and the camera towards its cloud.
                    var clusters = (Dictionary<short, DataClusterIGC>)world.Clusters;
                    var cluster = clusters[own.SectorId] with { PosterName = "globe" + _option("globe", "5"), StarSeed = 5 };
                    clusters[own.SectorId] = cluster;
                    var cloud = Allegiance.ClientCore.MonoGame.Rendering.Sky.SectorLook.From(cluster).CloudDirection;
                    _ahead = Vector3.Normalize(new Vector3(cloud.X, cloud.Y * 0.5f, cloud.Z));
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
        string look = _looks[_look];
        var visuals = Get<VisualOptions>("_visuals");
        visuals.SetChoice(VisualFlags.BoosterLookKey, Math.Max(Array.IndexOf(Names, look), look == "none" ? 2 : 0));
        if (typeof(Game1).GetField("_boosterPlumeRenderer", Hidden)!.GetValue(_game) is BoosterPlumeRenderer plumes) plumes.NoFlames = plumes.NoSmoke = look == "none";
        visuals.SetToggle(VisualFlags.SubtleDustKey, false);
        ((Dictionary<short, DataWarpIGC>)world.Warps).Clear();
        ((Dictionary<short, DataAsteroidIGC>)world.Asteroids).Clear();
        ((Dictionary<short, DataStationIGC>)world.Stations).Clear();
        // Two runs, with and without the exhaust, must differ in nothing else.
        Get<DebrisGeo>("_debrisGeo").Clear();
        // One step for each picture, not for each update.
        if (_drawn == _t && _skyReady) _t += 1f / _fps / _slow;
        string[] parts = _clip != "" ? [_clip] : _scenes[_scene].Split(':');
        short keep = own.ShipId;
        var ships = (Dictionary<short, ShipEntity>)world.Ships;
        string group = Group(_scene);
        foreach (var id in ships.Keys.Where(k => k != keep && (k is < 901 or > 1200 || !_posed)).ToArray()) ships.Remove(id);
        switch (parts[0])
        {
            case "hero": Hero(world, own); break;
            case "chase" or "cockpit": Own(own, short.Parse(parts[1]), parts[0] == "cockpit"); break;
            case "fight": Fight(world, own, parts.Length > 1 ? int.Parse(parts[1]) : 40); break;
            case "kick" or "end": Moment(world, own, parts[0] == "end", short.Parse(parts[1]), F(parts[2])); break;
            case "cloak": Single(world, own, short.Parse(parts[1]), "quarter", 0f, ShipControlState.CloakActive); break;
            default: Single(world, own, short.Parse(parts[0]), parts[1], parts.Length > 2 ? F(parts[2]) : 0f, 0); break;
        }
        if (_option("still", "off") == "on")
        {
            // Everything that follows the wall clock or chance goes: the dust, the blinking lights, the target's marker.
            if (!_posed) { Set("_trailRandom", new RandomTrailSource(3)); }
            Set("_debrisGeo", new DebrisGeo(1, new RandomTrailSource(4)));
            ((System.Collections.IDictionary)Info("_navStrobeEmitters").GetValue(_game)!).Clear();
        }
        _posed = true;
        Set("_gameSeconds", 40.0 + _t);
    }

    /// <summary>Scenes with the same ship on the same path need only one flight.</summary>
    private string Group(int scene)
    {
        var parts = _scenes[scene].Split(':');
        return short.TryParse(parts[0], out _) ? parts[0] + (parts[1].StartsWith("turn-") ? "turn" : "") : _scenes[scene];
    }

    // ---- the scenes ----
    private void Single(ClientWorld world, ShipEntity own, short hull, string view, float distance, int extra)
    {
        bool turning = view.StartsWith("turn-");
        if (turning) view = view[5..];
        float r = Radius(hull);
        // The time each picture is taken: the ship then flies along the same heading, so only the camera differs.
        var (at, heading, up, velocity) = turning ? Turn(_t, r) : (Middle + _ahead * _speed * _t, _ahead, Up, _ahead * _speed);
        Extra(world, own, 901, hull, at, heading, up, velocity, ShipControlState.AfterburnerButton | extra);
        View(at, heading, up, r, view, distance);
    }

    private void View(Vector3 at, Vector3 heading, Vector3 up, float r, string view, float distance)
    {
        var right = Vector3.Normalize(Vector3.Cross(heading, up));
        var (eye, aim, normal) = view switch
        {
            "behind" => (new Vector3(0.12f, 0.26f, -1f), 0f, 5.2f),
            "side" => (new Vector3(1f, 0.10f, -0.22f), -1.5f, 5.2f),
            "front" => (new Vector3(0.42f, 0.20f, 1f), -0.6f, 4.8f),
            "above" => (new Vector3(0.05f, 1f, -0.35f), -1.5f, 5.2f),
            "quarter" => (new Vector3(0.75f, 0.32f, -0.85f), -1.2f, 4.2f),
            "close" => (new Vector3(0.80f, 0.35f, -0.75f), -1.25f, 2.6f),
            _ => throw new ArgumentException("view " + view),
        };
        float far = MathF.Max((distance > 0f ? distance : normal) * r, 14f);
        var dir = Vector3.Normalize(right * eye.X + up * eye.Y + heading * eye.Z);
        var target = at + heading * (aim * r);
        Look(target + dir * far, -dir);
    }

    private (Vector3 At, Vector3 Heading, Vector3 Up, Vector3 Velocity) Turn(float t, float r)
    {
        // 70 degrees a second for a fighter, slower for a large ship, banked into the turn.
        float w = MathHelper.ToRadians(r < 30f ? 70f : 14f), a = w * t, circle = _speed / w;
        var heading = _ahead * MathF.Cos(a) + Right * MathF.Sin(a);
        var inward = -_ahead * MathF.Sin(a) + Right * MathF.Cos(a);
        return (Middle + Right * circle - inward * circle, heading, Vector3.Normalize(Up + inward * 0.9f), heading * _speed);
    }

    private void Moment(ClientWorld world, ShipEntity own, bool end, short hull, float seconds)
    {
        const float Switch = 1.2f;
        bool on = end ? _t < Switch : _t >= Switch;
        var at = Middle + _ahead * _speed * _t;
        Extra(world, own, 901, hull, at, _ahead, Up, _ahead * _speed, on ? ShipControlState.AfterburnerButton : 0);
        View(at, _ahead, Up, Radius(hull), "quarter", 0f);
    }

    /// <summary>The pilot's own ship from the chase camera or the cockpit, with an enemy straight ahead.</summary>
    private void Own(ShipEntity own, short hull, bool cockpit)
    {
        typeof(ShipEntity).GetProperty("HullId")!.SetValue(own, hull);
        var booster = _core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Afterburner);
        typeof(ShipEntity).GetProperty("Loadout")!.SetValue(own, new List<ExpandedPartData> { new(booster.PartId, 0, 0, 255) });
        var at = Middle + _ahead * _speed * _t;
        Pose(own, at, _ahead, Up, _ahead * _speed, ShipControlState.AfterburnerButton);
        var world = Get<ConnectionSession>("_session").World;
        Extra(world, own, 902, 123, at + _ahead * 420f + Up * 4f, Vector3.Normalize(_ahead + Right * 0.6f), Up, _ahead * _speed, 0);
        Set("_freeCamActive", false); Set("_cameraMode", cockpit ? CameraMode.Cockpit : CameraMode.Chase);
    }

    private void Fight(ClientWorld world, ShipEntity own, int ships)
    {
        var random = new Random(11);
        float N() => (float)random.NextDouble() * 2f - 1f;
        short[] hulls = [123, 288, 210, 304, 123, 414, 288, 120];
        for (int i = 0; i < ships; i++)
        {
            var centre = Middle + _ahead * (130f + 620f * i / ships) + Right * N() * (60f + i * 260f / ships) + Up * N() * (30f + i * 130f / ships);
            var a = Vector3.Normalize(_ahead * N() + Right * N() + Up * N() * 0.5f); var b = Vector3.Normalize(Vector3.Cross(a, Vector3.Normalize(new Vector3(N(), N(), N()))));
            float circle = 60f + 60f * MathF.Abs(N()), w = _speed / circle, p = w * (_t + 5f * N());
            var heading = a * MathF.Cos(p) + b * MathF.Sin(p); var inward = b * MathF.Cos(p) - a * MathF.Sin(p);
            bool capital = i == ships - 1;
            Extra(world, own, (short)(901 + i), capital ? (short)591 : hulls[i % hulls.Length], centre - inward * circle, heading, Vector3.Normalize(Up * 0.4f + inward), heading * _speed,
                i % 4 != 3 ? ShipControlState.AfterburnerButton : 0, (short)(i % 2));
        }
        if (_hud == "off") { Look(Middle, _ahead); return; }
        Pose(own, Middle, _ahead, Up, default, 0);
        Set("_freeCamActive", false); Set("_cameraMode", CameraMode.Cockpit);
    }

    // ---- the film ----
    private readonly List<(Vector3 At, Vector3 Heading, Vector3 Up, float Speed)> _path = [];
    private const float Step = 1f / 240f, Early = 1.5f;
    private const float LightsAt = 0.8f, EndsAt = 4.75f;

    /// <summary>It cruises, lights its booster at 0.8 s, turns hard, passes the camera and lets go at 4.75 s.</summary>
    private void Hero(ClientWorld world, ShipEntity own)
    {
        if (_path.Count == 0)
        {
            var at = Middle; float yaw = 0f;
            for (float s = -Early; s < 12f; s += Step)
            {
                float speed = 62f + 58f * Smooth(LightsAt, 2.2f, s) - 22f * Smooth(EndsAt, 6.2f, s);
                float rate = MathHelper.ToRadians(112f) * Smooth(1.5f, 2.0f, s) * (1f - Smooth(3.0f, 3.6f, s)) - MathHelper.ToRadians(12f) * Smooth(3.6f, 4.4f, s);
                yaw += rate * Step;
                var heading = _ahead * MathF.Cos(yaw) + Right * MathF.Sin(yaw); var inward = Right * MathF.Cos(yaw) - _ahead * MathF.Sin(yaw);
                at += heading * speed * Step;
                _path.Add((at, heading, Vector3.Normalize(Up + inward * 1.5f * rate / MathHelper.ToRadians(112f)), speed));
            }
        }
        (Vector3 At, Vector3 Heading, Vector3 Up, float Speed) On(float s) => _path[Math.Clamp((int)((s + Early) / Step), 0, _path.Count - 1)];
        float t = _t - 0.7f;   // the first part of the flight is not filmed
        var ship = On(t);
        Extra(world, own, 901, short.Parse(_option("hull", "123")), ship.At, ship.Heading, ship.Up, ship.Heading * ship.Speed, t >= LightsAt && t < EndsAt ? ShipControlState.AfterburnerButton : 0);
        float r = Radius(123);
        // First it flies along beside the ship, which turns under it; then it waits beside the way the ship comes.
        var pass = On(4.25f);
        var side = Vector3.Normalize(Vector3.Cross(pass.Heading, Up));
        var follow = ship.At - _ahead * 3.6f * r + Right * (2.4f - 1.0f * Smooth(1.5f, 3f, t)) * r + Up * 1.5f * r;
        var post = pass.At + side * 2.6f * r + Up * 0.55f * r;
        var eye = Vector3.Lerp(follow, post, Smooth(3.0f, 4.3f, t));
        var aim = Vector3.Zero; const int Average = 12;
        for (int i = 0; i < Average; i++) aim += On(t + (i - 7) * 0.02f).At / Average;
        // After it passed the camera looks at the trail more than at the ship.
        Look(eye, Vector3.Normalize(aim - eye));
        _filmTime = t;
    }
    private float _filmTime;

    // ---- the pieces ----
    private void Look(Vector3 eye, Vector3 along)
    {
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        camera.Yaw = MathF.Atan2(along.X, along.Z); camera.Pitch = MathF.Asin(along.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        // Other ships are drawn around the own ship, so it stays near, out of sight behind the camera.
        var world = Get<ConnectionSession>("_session").World;
        Pose(world.Ships[world.MyShipId!.Value], eye - along * 400f, along, Vector3.Up, default, 0);
    }

    private void Pose(ShipEntity ship, Vector3 at, Vector3 heading, Vector3 up, Vector3 velocity, int state)
    {
        var facing = new Orientation(); facing.Set(S(heading), S(up));
        var model = new Ship(ship.ShipId, _core.HullTypes[ship.HullId], S(at), S(velocity), facing);
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, ServerShipUpdate.FromModel(ship.ShipId, model, ship.Latest!.Time, state));
    }

    private void Extra(ClientWorld world, ShipEntity own, short id, short hull, Vector3 at, Vector3 heading, Vector3 up, Vector3 velocity, int state, short side = 1)
    {
        if (!world.Ships.ContainsKey(id))
        {
            world.Apply(new ExportShip { ShipId = id, HullId = hull, SideId = side == 1 ? (short)(1 - own.SideId) : own.SideId, CharacterName = "Pilot" + id });
            void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[id], value);
            With("SectorId", own.SectorId); With("PoseSectorId", own.SectorId); With("StationId", (short)-1);
            With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false); With("Latest", own.Latest!);
        }
        Pose(world.Ships[id], at, heading, up, velocity, state);
    }

    // ---- the pictures ----
    public override void Draw(GameTime gameTime)
    {
        if (!_frozen || Done || !_posed || !_skyReady || _drawn == _t) return;
        _drawn = _t; _frames++;
        if (_clip != "") { Film(); return; }
        var parts = _scenes[_scene].Split(':');
        float until = parts[0] is "kick" or "end" ? 1.2f + F(parts[2]) : _settle;
        if (_t < until || _frames < 3) return;
        var (w, h, pixels) = Read();
        string look = _looks[_look], scene = _scenes[_scene], name = $"{look}-{scene.Replace(':', '-')}";
        if (look == "none") _empty[scene] = pixels;
        else if (_empty.TryGetValue(scene, out var empty)) Measure(name, w, h, pixels, empty);
        if (_option("still", "off") == "on") Console.WriteLine($"[bp1] hash {name} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))[..24]}");
        Save(name, w, h, pixels);
        Next();
    }

    private void Next()
    {
        string group = Group(_scene);
        _frames = 0;
        if (++_scene >= _scenes.Length || _clip != "")
        {
            _scene = 0; group = "";
            if (++_look >= _looks.Length)
            {
                _look--; Done = true;
                Console.WriteLine($"BP1_PROOF_DONE {_watch.Elapsed.TotalSeconds:0} s");
                _game.Exit();
                return;
            }
        }
        if (Group(_scene) == group) return;
        // A new flight: nothing of the last one stays.
        _t = 0f; _drawn = -1f; _posed = false;
        Get<Dictionary<short, float>>("_shipThrustPower").Clear();
        var pools = Get<FlightEffectPools>("_flightEffects");
        pools.BoosterClassic.Reset(); pools.BoosterPlumes.Reset();
        T_<ShipEngineTrailParticles>("_engineTrail").Reset(); T_<ShipMotionTrailRibbons>("_motionTrail").Reset();
    }

    private int _filmed;
    private void Film()
    {
        if (_filmTime < 0f) return;
        var (w, h, pixels) = Read();
        int total = (int)(_fps * _slow * F(_option("seconds", "6")));
        if (_option("strip", "off") == "on")
        {
            if (_filmed % (total / 12) == 0) Save($"{_clip}-{_looks[_look]}-{_filmed * 12 / total:00}", w, h, pixels);
        }
        else
        {
            if (_film is null)
            {
                string tool = Environment.GetEnvironmentVariable("BP1_FFMPEG") ?? throw new InvalidOperationException("films need BP1_FFMPEG");
                string file = Path.Combine(_output, $"{_clip}-{_looks[_look]}{(_slow > 1f ? "-slow" : "")}.mp4");
                _film = Process.Start(new ProcessStartInfo(tool, string.Create(CultureInfo.InvariantCulture,
                    $"-loglevel error -y -f rawvideo -pix_fmt rgba -s {w}x{h} -r {_fps} -i - -c:v libx264 -preset slow -crf {_option("crf", "20")} -pix_fmt yuv420p -movflags +faststart \"{file}\""))
                    { RedirectStandardInput = true })!;
            }
            _film.StandardInput.BaseStream.Write(MemoryMarshal.AsBytes(pixels.AsSpan()));
        }
        if (++_filmed < total) return;
        if (_film is not null) { _film.StandardInput.Close(); _film.WaitForExit(); if (_film.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed"); _film = null; }
        _filmed = 0;
        Next();
    }

    private (int, int, Color[]) Read()
    {
        var gd = _game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h]; gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return (w, h, pixels);
    }

    private void Save(string name, int w, int h, Color[] pixels)
    {
        using var texture = new Texture2D(_game.GraphicsDevice, w, h); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(_output, name + ".png"));
        texture.SaveAsPng(file, w, h);
    }

    private static void Measure(string name, int w, int h, Color[] p, Color[] empty)
    {
        double sum = 0; int lit = 0, peak = 0;
        for (int i = 0; i < p.Length; i++)
        {
            var c = p[i]; var o = empty[i];
            int v = Math.Max(c.R - o.R, Math.Max(c.G - o.G, c.B - o.B));
            sum += (c.R + c.G + c.B - o.R - o.G - o.B) / 3.0; peak = Math.Max(peak, v);
            if (v >= 24) lit++;
        }
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[bp1] measure {name}: light={sum / 255:0.0} lit={lit} peak={peak}"));
    }
}
