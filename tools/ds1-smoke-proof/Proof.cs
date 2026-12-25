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

/// <summary>Flies ships and missiles along set paths, one step of 1/fps second for each picture whatever the wall clock says, and
/// takes the pictures. The game itself decides who smokes, from the hull in the ships' updates and the models of the missiles.</summary>
sealed class Proof : DrawableGameComponent
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const short Fighter = 123;   // Ga'Taraan Adv Fighter
    private readonly Game1 _game;
    private readonly StaticCore _core;
    private readonly string _output, _fx, _clip;
    private readonly Func<string, string, string> _option;
    private readonly Action _freeze;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string[] _scenes;
    private readonly float _fps, _speed;
    private readonly bool _clean;
    private bool _frozen, _posed, _noSmoke;
    private int _scene, _frames;
    private float _t, _drawn = -1f;
    private Color[]? _with;
    private Process? _film;
    private int _filmed;
    public bool Done { get; private set; }

    public Proof(Game1 game, StaticCore core, string output, string fx, Func<string, string, string> option, Action freeze) : base(game)
    {
        (_game, _core, _output, _fx, _option, _freeze) = (game, core, output, fx, option, freeze);
        _clip = option("clip", "");
        _scenes = _clip != "" ? [_clip] : option("scenes", "ship:50:near").Split(',');
        _fps = F(option("fps", _clip != "" ? "30" : "60")); _speed = F(option("speed", "110"));
        _clean = option("clean", "off") == "on";
        game.IsFixedTimeStep = true;
        game.TargetElapsedTime = TimeSpan.FromSeconds(1.0 / _fps); game.MaxElapsedTime = game.TargetElapsedTime;
        typeof(Game1).GetField("_missileSeconds", Hidden)?.SetValue(game, (Func<double>)(() => 100.0 + _t));
        Set("_trailRandom", new RandomTrailSource(3));
    }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(_game)!;
    private void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    private static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }
    private static readonly Vector3 Middle = new(0f, 3000f, 0f);
    private static readonly Vector3 Ahead = Vector3.Normalize(new Vector3(0.35f, 0.12f, 0.93f));
    private static readonly Vector3 Right = Vector3.Normalize(Vector3.Cross(Ahead, Vector3.Up));
    private static readonly Vector3 Up = Vector3.Cross(Right, Ahead);
    private float Radius(short hull) => _core.HullTypes[hull].Length / 2f;

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > double.Parse(_option("limit", "170"))) throw new TimeoutException($"DS1 proof timed out at {_scenes[_scene]} frame {_frames}");
        if (Get<object>("_state").ToString() != "Flying" || Done) return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen) { _freeze(); _frozen = true; Set("_remoteShipDeadReckoning", false); }
            Stage(world, own);
        }
    }

    private void Stage(ClientWorld world, ShipEntity own)
    {
        Set("_disconnectTransitioned", true);   // the server stands still
        Set("_briefingDismissed", true); Set("_hideHud", true);
        typeof(ClientWorld).GetProperty("Graph")!.SetValue(world, null);
        Get<VisualOptions>("_visuals").SetToggle(VisualFlags.SubtleDustKey, false);
        ((Dictionary<short, DataWarpIGC>)world.Warps).Clear();
        ((Dictionary<short, DataAsteroidIGC>)world.Asteroids).Clear();
        if (!_posed) ((Dictionary<short, DataStationIGC>)world.Stations).Clear();
        Get<DebrisGeo>("_debrisGeo").Clear();
        if (_drawn == _t) _t += 1f / _fps;
        foreach (var id in world.Ships.Keys.Where(k => k != own.ShipId && !_posed).ToArray()) ((Dictionary<short, ShipEntity>)world.Ships).Remove(id);
        ((Dictionary<short, MissileEntity>)world.Missiles).Clear();
        string[] p = _scenes[_scene].Split(':');
        switch (p[0])
        {
            case "ship": Damaged(world, own, F(p[1]) / 100f, p[2]); break;
            case "station": Station(world, own, F(p[1]) / 100f, p[2]); break;
            case "missile": Missiles(world, own, p[1].Split('+').Select(short.Parse).ToArray(), p[2]); break;
            case "incoming": Incoming(world, own, short.Parse(p[1]), F(p[2])); break;
            case "cockpit" or "chase" when _clip == "": Own(world, own, F(p[1]) / 100f, p[0] == "cockpit"); break;
            case "chase": Film(world, own); break;
            default: throw new ArgumentException("scene " + p[0]);
        }
        ((System.Collections.IDictionary)Info("_navStrobeEmitters").GetValue(_game)!).Clear();
        _posed = true;
        Set("_gameSeconds", 40.0 + _t);
        if (_noSmoke) Drop();
    }

    private void Drop() { var pools = Get<FlightEffectPools>("_flightEffects"); pools.Damage.Reset(); pools.Missiles.Reset(); }

    // ---- the scenes ----
    private void Damaged(ClientWorld world, ShipEntity own, float hull, string distance)
    {
        var at = Middle + Ahead * _speed * _t;
        Extra(world, own, 901, Fighter, at, Ahead, Up, Ahead * _speed, hull);
        float r = Radius(Fighter);
        View(at, distance switch { "near" => 5.2f * r, "far" => 26f * r, _ => F(distance) * r }, 0f);
    }

    private void Station(ClientWorld world, ShipEntity own, float hull, string distance)
    {
        const short id = 700;
        short type = short.Parse(_option("station", "10"));
        float r = _core.StationTypes[type].Radius;
        if (!world.Stations.ContainsKey(id))
            world.Apply(new ExportStation
            {
                ObjectType = ExportStation.OtStation,
                Station = new DataStationIGC([Middle.X, Middle.Y, Middle.Z], [0f, 1f, 0f], [0f, 0f, 1f], [0f, 0f, 0f, 1f], own.SectorId, (short)(1 - own.SideId), id, type, 0, 0, "DS1"),
            });
        byte bp = (byte)Math.Clamp((int)MathF.Round(hull * 240f), 0, 240);
        world.Apply(new StationsUpdate { Entries = [new StationsUpdateEntry(id, bp, bp)] });
        View(Middle, distance == "near" ? 2.3f * r : 7f * r, 0f);
    }

    /// <summary>They have flown for a second and a half and pass by at 150 units a second.</summary>
    private void Missiles(ClientWorld world, ShipEntity own, short[] types, string distance)
    {
        const float Speed = 150f;
        var at = Middle + Ahead * Speed * _t;
        for (int i = 0; i < types.Length; i++)
            Missile(world, own, (short)(i + 1), types[i], at - Up * (i - (types.Length - 1) / 2f) * (distance == "far" ? 36f : 15f), Ahead, _t);
        View(at - Ahead * (distance == "far" ? 45f : 13f), distance switch { "near" => 46f, "far" => 210f, _ => F(distance) }, 0f);
    }

    private void Incoming(ClientWorld world, ShipEntity own, short type, float distance)
    {
        // It comes at 150 units a second; the picture is taken when it is that far away.
        var eye = Middle; var from = eye + Ahead * (distance + 150f * (Settle - _t)) + Right * 3f - Up * 2f;
        Missile(world, own, 1, type, from, -Ahead, _t);
        Look(eye, Ahead);
    }

    private void Own(ClientWorld world, ShipEntity own, float hull, bool cockpit)
    {
        typeof(ShipEntity).GetProperty("HullId")!.SetValue(own, Fighter);
        var at = Middle + Ahead * _speed * _t;
        Pose(own, at, Ahead, Up, Ahead * _speed, hull);
        Extra(world, own, 902, Fighter, at + Ahead * 160f + Up * 4f, Vector3.Normalize(Ahead + Right * 0.6f), Up, Ahead * _speed, hull);
        Set("_freeCamActive", false); Set("_cameraMode", cockpit ? CameraMode.Cockpit : CameraMode.Chase);
    }

    private readonly List<(Vector3 At, Vector3 Heading, Vector3 Up)> _path = [];
    private const float Fine = 1f / 240f, Early = 3f;

    /// <summary>The fighter weaves at 45 % hull, 28 % after 3 s; the missile follows its path from 100 units behind and closes in to 37.</summary>
    private void Film(ClientWorld world, ShipEntity own)
    {
        if (_path.Count == 0)
        {
            var at = Middle; float yaw = 0f, pitch = 0f;
            for (float s = -Early; s < 9f; s += Fine)
            {
                float rate = MathHelper.ToRadians(24f) * MathF.Sin(1.35f * s + 0.4f) * Smooth(-1f, 0.5f, s);
                yaw += rate * Fine; pitch = 0.22f * MathF.Sin(0.9f * s);
                var flat = Ahead * MathF.Cos(yaw) + Right * MathF.Sin(yaw); var inward = Right * MathF.Cos(yaw) - Ahead * MathF.Sin(yaw);
                var heading = Vector3.Normalize(flat + Up * pitch);
                at += heading * 115f * Fine;
                _path.Add((at, heading, Vector3.Normalize(Up + inward * 1.1f * rate)));
            }
        }
        (Vector3 At, Vector3 Heading, Vector3 Up) On(float s)
        {
            float at = Math.Clamp((s + Early) / Fine, 0f, _path.Count - 2f); int i = (int)at;
            var (a, b) = (_path[i], _path[i + 1]);
            return (Vector3.Lerp(a.At, b.At, at - i), a.Heading, a.Up);
        }
        float t = _t - 0.7f;
        var ship = On(t);
        Extra(world, own, 901, Fighter, ship.At, ship.Heading, ship.Up, ship.Heading * 115f, t < 3f ? 0.45f : 0.28f);
        var tail = On(t - MathHelper.Lerp(0.85f, 0.32f, Smooth(0f, 6f, t)));
        Missile(world, own, 1, 36, tail.At, tail.Heading, _t);
        var middle = Vector3.Lerp(ship.At, tail.At, 0.72f);
        float turn = 0.35f + 0.05f * t;
        var dir = Vector3.Normalize(Right * MathF.Cos(turn) - Ahead * MathF.Sin(turn) + Up * 0.3f);
        var eye = middle + dir * MathHelper.Lerp(98f, 58f, Smooth(0.3f, 5f, t));
        Look(eye, Vector3.Normalize(middle - eye));
    }

    // ---- the pieces ----
    private void View(Vector3 at, float far, float aim)
    {
        var dir = Vector3.Normalize(Right * 0.80f + Up * 0.32f - Ahead * 0.62f);
        Look(at + Ahead * aim + dir * far, -dir);
    }

    private void Look(Vector3 eye, Vector3 along)
    {
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        camera.Yaw = MathF.Atan2(along.X, along.Z); camera.Pitch = MathF.Asin(along.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        var world = Get<ConnectionSession>("_session").World;
        Pose(world.Ships[world.MyShipId!.Value], eye - along * 400f, along, Vector3.Up, default, 1f);   // near, but out of sight
    }

    private void Missile(ClientWorld world, ShipEntity own, short id, short type, Vector3 at, Vector3 heading, float age) =>
        ((Dictionary<short, MissileEntity>)world.Missiles)[id] = new MissileEntity
        {
            MissileId = id, TypeId = type, ClusterId = own.SectorId, Position = S(at), Forward = S(heading), LauncherId = own.ShipId,
            LastUpdatedLocalMs = Environment.TickCount64, SampledAgeSeconds = age,
        };

    private void Pose(ShipEntity ship, Vector3 at, Vector3 heading, Vector3 up, Vector3 velocity, float hull)
    {
        var facing = new Orientation(); facing.Set(S(heading), S(up));
        var model = new Ship(ship.ShipId, _core.HullTypes[ship.HullId], S(at), S(velocity), facing);
        typeof(Ship).GetField("_fraction", Hidden)!.SetValue(model, hull);
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, ServerShipUpdate.FromModel(ship.ShipId, model, ship.Latest!.Time, 0));
    }

    private void Extra(ClientWorld world, ShipEntity own, short id, short hullId, Vector3 at, Vector3 heading, Vector3 up, Vector3 velocity, float hull)
    {
        if (!world.Ships.ContainsKey(id))
        {
            world.Apply(new ExportShip { ShipId = id, HullId = hullId, SideId = (short)(1 - own.SideId), CharacterName = "Pilot" + id });
            void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[id], value);
            With("SectorId", own.SectorId); With("PoseSectorId", own.SectorId); With("StationId", (short)-1);
            With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false); With("Latest", own.Latest!);
        }
        Pose(world.Ships[id], at, heading, up, velocity, hull);
    }

    // ---- the pictures ----
    private float Settle => _scenes[_scene].StartsWith("missile") || _scenes[_scene].StartsWith("incoming") ? 2.6f : 1f;

    public override void Draw(GameTime gameTime)
    {
        if (!_frozen || Done || !_posed || _drawn == _t) return;
        _drawn = _t; _frames++;
        if (_clip != "") { Record(); return; }
        if (_t < Settle - 1e-3f || _frames < 20) return;
        var pixels = Read(out int w, out int h);
        string name = $"{_fx}-{_scenes[_scene].Replace(':', '-')}";
        if (_noSmoke) Compare(name, w, pixels, _with!); else Save(name, w, h, pixels);
        var pools = Get<FlightEffectPools>("_flightEffects");
        if (!_noSmoke) Console.WriteLine($"[ds1] {name}: {pools.Damage.ActiveCount} damage puffs, {pools.Missiles.ActiveCount} missile particles");
        if (_clean && !_noSmoke) { _with = pixels; _noSmoke = true; Again(); return; }
        _noSmoke = false;
        if (++_scene >= _scenes.Length) { _scene--; End(); return; }
        Again();
    }

    private void Again() { _t = 0f; _drawn = -1f; _posed = false; _frames = 0; Drop(); Set("_trailRandom", new RandomTrailSource(3)); }
    private void End() { Done = true; Console.WriteLine($"DS1_PROOF_DONE {_watch.Elapsed.TotalSeconds:0} s"); _game.Exit(); }

    private void Record()
    {
        if (_t < 0.7f) return;
        var pixels = Read(out int w, out int h);
        int total = (int)(_fps * F(_option("seconds", "6")));
        if (_option("strip", "off") == "on") { if (_filmed % (total / 9) == 0) Save($"{_fx}-{_clip}-{_filmed * 9 / total:00}", w, h, pixels); }
        else
        {
            _film ??= Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("DS1_FFMPEG") ?? throw new InvalidOperationException("films need DS1_FFMPEG"),
                string.Create(CultureInfo.InvariantCulture, $"-loglevel error -y -f rawvideo -pix_fmt rgba -s {w}x{h} -r {_fps} -i - -c:v libx264 -preset slow -crf {_option("crf", "20")} -pix_fmt yuv420p -movflags +faststart \"{Path.Combine(_output, _option("name", _fx + "-" + _clip) + ".mp4")}\""))
                { RedirectStandardInput = true })!;
            _film.StandardInput.BaseStream.Write(MemoryMarshal.AsBytes(pixels.AsSpan()));
        }
        if (++_filmed < total) return;
        if (_film is not null) { _film.StandardInput.Close(); _film.WaitForExit(); if (_film.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed"); }
        End();
    }

    private Color[] Read(out int w, out int h)
    {
        var gd = _game.GraphicsDevice;
        w = gd.PresentationParameters.BackBufferWidth; h = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h]; gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    private void Save(string name, int w, int h, Color[] pixels)
    {
        using var texture = new Texture2D(_game.GraphicsDevice, w, h); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(_output, name + ".png"));
        texture.SaveAsPng(file, w, h);
    }

    /// <summary>What the smoke does: the brightness it adds, how many pixels it changes, and how much of the hull's own contrast is
    /// left where it lies over it (the spread of brightness of small neighbourhoods, with against without).</summary>
    private static void Compare(string name, int w, Color[] clean, Color[] smoke)
    {
        static float L(Color c) => (c.R + c.G + c.B) / 765f;
        double light = 0; int changed = 0; double before = 0, after = 0;
        for (int i = 0; i < clean.Length; i++)
        {
            float a = L(clean[i]), b = L(smoke[i]);
            light += b - a; if (Math.Abs(b - a) > 0.03f) changed++;
            if (a < 0.06f || i % w == w - 1 || i + w >= clean.Length) continue;   // the hull, not the sky
            before += Math.Abs(a - L(clean[i + 1])) + Math.Abs(a - L(clean[i + w]));
            after += Math.Abs(b - L(smoke[i + 1])) + Math.Abs(b - L(smoke[i + w]));
        }
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[ds1] effect {name}: light={light:0} changed={changed} contrast left={100 * after / Math.Max(before, 1e-6):0} %"));
    }
}
