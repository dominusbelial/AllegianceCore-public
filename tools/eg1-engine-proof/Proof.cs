using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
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

/// <summary>Puts one ship in front of a camera with a given throttle and buttons, one step of 1/60 second for each picture whatever the
/// wall clock says, and takes the pictures. The game itself works out the glow from the ship's update.</summary>
sealed class Proof : DrawableGameComponent
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const float Step = 1f / 60f, Settle = 1.1f, Speed = 90f;
    private readonly Game1 _game;
    private readonly StaticCore _core;
    private readonly string _output, _clip;
    private readonly Func<string, string, string> _option;
    private readonly bool _original;
    private readonly Action _freeze;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string[] _looks, _scenes;
    private bool _frozen, _skyReady, _posed;
    private int _look, _scene, _frames, _filmed;
    private float _t, _drawn = -1f;
    private double _shipAsked = -1;
    private Process? _film;
    public bool Done { get; private set; }

    public Proof(Game1 game, StaticCore core, string output, Func<string, string, string> option, bool original, Action freeze) : base(game)
    {
        (_game, _core, _output, _option, _original, _freeze) = (game, core, output, option, original, freeze);
        _looks = option("looks", "star,half").Split(',');
        _clip = option("clip", "");
        _scenes = _clip != "" ? [_clip + ":chase:0:100"] : option("scenes", "wc_gtfig:slant:3:100").Split(',');
        _skyReady = option("sky", "black") != "procedural";
        game.IsFixedTimeStep = true;
        game.TargetElapsedTime = TimeSpan.FromSeconds(Step);
        game.MaxElapsedTime = game.TargetElapsedTime;
    }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(_game)!;
    private void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    private static readonly Vector3 Middle = new(0f, 3000f, 0f);
    private Vector3 _ahead = Vector3.Normalize(new Vector3(0.35f, 0.12f, 0.93f));
    private Vector3 Right => Vector3.Normalize(Vector3.Cross(_ahead, Vector3.Up));
    private Vector3 Up => Vector3.Cross(Right, _ahead);

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > double.Parse(_option("limit", "500"))) throw new TimeoutException($"EG1 proof timed out at look {_look} scene {_scene} frame {_frames}");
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
                    var clusters = (Dictionary<short, DataClusterIGC>)world.Clusters;
                    var cluster = clusters[own.SectorId] with { PosterName = "globe" + _option("globe", "6"), StarSeed = 5 };
                    clusters[own.SectorId] = cluster;
                    var cloud = Allegiance.ClientCore.MonoGame.Rendering.Sky.SectorLook.From(cluster).CloudDirection;
                    _ahead = Vector3.Normalize(new Vector3(cloud.X, cloud.Y * 0.5f, cloud.Z));
                    if (_option("ahead", "") == "planet") _ahead = Planet(clusters, own.SectorId);
                }
            }
            if (!_skyReady) _skyReady = Get<Allegiance.ClientCore.MonoGame.Rendering.Sky.ProceduralSkyRenderer?>("_proceduralSky") is { Settled: true };
            Stage(world, own);
        }
    }

    /// <summary>Puts a large lit planet in front of the ship, for the glow against something bright.</summary>
    private static Vector3 Planet(Dictionary<short, DataClusterIGC> clusters, short sector)
    {
        var ahead = Vector3.UnitZ; float best = 2f;
        for (int turn = 0; turn < 256; turn += 8)   // the place that the sun behind the camera lights most
        {
            var cluster = clusters[sector] with { PlanetName = "nebplnt01", PlanetRadius = 200, PlanetSinLatitude = 20, PlanetLongitude = (byte)turn };
            var look = Allegiance.ClientCore.MonoGame.Rendering.Sky.SectorLook.From(cluster);
            if (look.Planet is not { } planet || Vector3.Dot(look.SunDirection, planet.Direction) is var light && light >= best) continue;
            (clusters[sector], ahead, best) = (cluster, planet.Direction, light);
        }
        return Vector3.Normalize(ahead);
    }

    private DataHullTypeIGC Hull(string model) => _core.HullTypes.Values.First(h => h.ModelName.Trim().Equals(model, StringComparison.OrdinalIgnoreCase));

    private void Stage(ClientWorld world, ShipEntity own)
    {
        Set("_disconnectTransitioned", true); Set("_briefingDismissed", true); Set("_hideHud", true);
        typeof(ClientWorld).GetProperty("Graph")!.SetValue(world, null);
        string look = _looks[_look];
        var visuals = Get<VisualOptions>("_visuals");
        bool best = _option("rule", "best") == "best" && !_original;
        visuals.SetToggle(VisualFlags.EngineGlowFromThrustKey, best); visuals.SetToggle(VisualFlags.EngineGlowFadeKey, best);
        visuals.SetToggle(VisualFlags.EngineHalfSphereKey, look == "half" && !_original);
        visuals.SetToggle(VisualFlags.SubtleDustKey, false);
        ((Dictionary<short, DataWarpIGC>)world.Warps).Clear();
        ((Dictionary<short, DataAsteroidIGC>)world.Asteroids).Clear();
        ((Dictionary<short, DataStationIGC>)world.Stations).Clear();
        Get<DebrisGeo>("_debrisGeo").Clear();

        string[] parts = _scenes[_scene].Split(':');
        var hull = Hull(parts[0]);
        var renderer = Get<NativeShipRenderer>("_nativeShipRenderer");
        renderer.Look = _original || !renderer.HasRemodel ? ShipLook.Classic : ShipLook.Remodelled;
        string stem = hull.ModelName.Trim().ToLowerInvariant();
        bool ready = renderer.Look == ShipLook.Classic || renderer.LookFor(stem, ShipLook.Remodelled) == ShipLook.Classic || renderer.ShownLook(stem) == ShipLook.Remodelled;
        if (_shipAsked < 0) _shipAsked = _watch.Elapsed.TotalSeconds;
        if (!ready && _watch.Elapsed.TotalSeconds - _shipAsked > 60) throw new TimeoutException(stem + ": its remodel did not get ready");
        if (_drawn == _t && _skyReady && ready) _t += Step;

        var ships = (Dictionary<short, ShipEntity>)world.Ships;
        foreach (var id in ships.Keys.Where(k => k != own.ShipId && (k != 901 || !_posed)).ToArray()) ships.Remove(id);
        var (throttle, state) = Power(parts[3]);
        if (_clip != "") (throttle, state) = Keys(_t - 0.8f);
        bool chase = parts[1] == "chase";
        var at = Middle + _ahead * Speed * _t;
        if (chase)
        {
            if (own.HullId != hull.HullId)
            {
                typeof(ShipEntity).GetProperty("HullId")!.SetValue(own, hull.HullId);
                var booster = _core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Afterburner);
                typeof(ShipEntity).GetProperty("Loadout")!.SetValue(own, new List<ExpandedPartData> { new(booster.PartId, 0, 0, 255) });
            }
            Pose(own, at, _ahead, Up, _ahead * Speed, state, throttle);
            Set("_freeCamActive", false); Set("_cameraMode", CameraMode.Chase);
        }
        else
        {
            if (!ships.ContainsKey(901))
            {
                world.Apply(new ExportShip { ShipId = 901, HullId = hull.HullId, SideId = short.Parse(_option("side", "0")), CharacterName = "Pilot" });
                void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[901], value);
                With("SectorId", own.SectorId); With("PoseSectorId", own.SectorId); With("StationId", (short)-1);
                With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false); With("Latest", own.Latest!);
            }
            Pose(ships[901], at, _ahead, Up, _ahead * Speed, state, throttle);
            View(own, renderer, hull, stem, at, parts[1], F(parts[2]));
        }
        ((System.Collections.IDictionary)Info("_navStrobeEmitters").GetValue(_game)!).Clear();
        _posed = ready;
        Set("_gameSeconds", 40.0 + _t);
    }

    private static (float Throttle, int State) Power(string power) => power switch
    {
        "f" => (1f, ShipControlState.ForwardButton), "b" => (1f, ShipControlState.BackwardButton), "x" => (1f, ShipControlState.AfterburnerButton),
        _ => (F(power) / 100f, 0),
    };

    /// <summary>The film: half throttle, W, half, S, half, full throttle, booster, full.</summary>
    private static (float Throttle, int State) Keys(float t) => t switch
    {
        < 0.7f => (0.5f, 0), < 1.9f => (0.5f, ShipControlState.ForwardButton), < 3.0f => (0.5f, 0), < 4.2f => (0.5f, ShipControlState.BackwardButton),
        < 5.3f => (0.5f, 0), < 6.5f => (1f, 0), < 7.7f => (1f, ShipControlState.AfterburnerButton), _ => (1f, 0),
    };
    private const float FilmSeconds = 8.8f;

    private float _edgePixels;
    private void View(ShipEntity own, NativeShipRenderer renderer, DataHullTypeIGC hull, string stem, Vector3 at, string view, float distance)
    {
        bool near = view.EndsWith('*'); if (near) view = view[..^1];
        var right = Vector3.Normalize(Vector3.Cross(_ahead, Up));
        var dir = view switch
        {
            "behind" => new Vector3(0.15f, 0.22f, -1f), "straight" => new Vector3(0f, 0f, -1f), "side" => new Vector3(1f, 0.04f, -0.06f),
            "slant" => new Vector3(0.75f, 0.35f, -0.85f), "above" => new Vector3(0.05f, 1f, -0.5f), _ => throw new ArgumentException("view " + view),
        };
        dir = Vector3.Normalize(right * dir.X + Up * dir.Y + _ahead * dir.Z);
        float radius = hull.Length / 2f, unit = radius;
        var target = at - _ahead * radius * (view is "side" or "slant" ? 0.55f : 0f);
        if (near && renderer.SocketsFor(stem, renderer.ShownLook(stem)) is { Count: > 0 } sockets)
        {
            var facing = new Orientation(); facing.Set(S(_ahead), S(Up));
            float scale = NativeShipResolver.NativeScaleForLength(hull.Length, renderer.MeshRadius(stem));
            // The engine farthest out on the camera's side: nothing stands in front of it.
            var seat = sockets.MaxBy(s => { var o = NativeFrameAnchors.WorldOffset(s.Centre, scale, facing); return Vector3.Dot(new Vector3(o.X, o.Y, o.Z), right); });
            var offset = NativeFrameAnchors.WorldOffset(seat.Centre, scale, facing);
            unit = seat.Radius * scale; target = at + new Vector3(offset.X, offset.Y, offset.Z);
        }
        target -= _ahead * Speed * Step;   // a ship is drawn where it was one step ago
        // The game's near plane is 10 units away, so a small engine is seen from farther with a longer lens.
        // Distances in ship radii are as with the game's own lens of 60 degrees.
        float half = near ? distance * unit : distance * unit * 0.577f, far = MathF.Max(MathF.Max(near ? 14f * unit : distance * unit, 5f * radius), 40f);
        Set("_flightFovDeg", MathHelper.ToDegrees(2f * MathF.Atan(half / far)));
        var eye = target + dir * far;
        _edgePixels = near ? 0.5f / distance : 0f;
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        camera.Yaw = MathF.Atan2(-dir.X, -dir.Z); camera.Pitch = MathF.Asin(-dir.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        // Other ships are drawn around the own ship, so it stays near, out of sight behind the camera.
        Pose(own, eye + dir * 400f, -dir, Vector3.Up, default, 0, 0f);
    }

    private void Pose(ShipEntity ship, Vector3 at, Vector3 heading, Vector3 up, Vector3 velocity, int state, float throttle)
    {
        var facing = new Orientation(); facing.Set(S(heading), S(up));
        var model = new Ship(ship.ShipId, _core.HullTypes[ship.HullId], S(at), S(velocity), facing) { Controls = new ControlData(0, 0, 0, throttle * 2f - 1f) };
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, ServerShipUpdate.FromModel(ship.ShipId, model, ship.Latest!.Time, state));
    }

    public override void Draw(GameTime gameTime)
    {
        if (!_frozen || Done || !_posed || !_skyReady || _drawn == _t) return;
        if (_frames == 0) Console.WriteLine($"[eg1] {_looks[_look]} {_scenes[_scene]} at {_watch.Elapsed.TotalSeconds:0} s");
        _drawn = _t; _frames++;
        if (_clip != "") { Film(); return; }
        if (_t < Settle || _frames < 3) return;
        var (w, h, pixels) = Read();
        string name = $"{_looks[_look]}-{_scenes[_scene].Replace(':', '-').Replace("*", "")}";
        if (_option("meter", "off") == "on") Meter(name, w, h, pixels);
        if (_option("still", "off") == "on") Console.WriteLine($"[eg1] hash {name} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))[..24]}");
        Save(name, w, h, pixels);
        Next();
    }

    private void Meter(string name, int w, int h, Color[] p)
    {
        float edge = _edgePixels * h;   // the seat is in the middle of the picture
        (float R, float G, float B, float L) At(float r)
        {
            float a = 0, b = 0, c = 0; int n = 0;
            for (int k = 0; k < 24; k++)
                for (int j = -1; j <= 1; j++)
                {
                    int x = (int)(w / 2f + (r + j) * MathF.Cos(k * MathF.Tau / 24)), y = (int)(h / 2f + (r + j) * MathF.Sin(k * MathF.Tau / 24));
                    var q = p[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)]; a += q.R; b += q.G; c += q.B; n++;
                }
            (a, b, c) = (a / n, b / n, c / n);
            return (a, b, c, (0.2126f * a + 0.7152f * b + 0.0722f * c) / 2.55f);
        }
        string Show((float R, float G, float B, float L) q) => string.Create(CultureInfo.InvariantCulture, $"{q.L,3:0}% ({q.R:0},{q.G:0},{q.B:0})");
        Console.WriteLine($"[eg1] light {name}: middle {Show(At(0))}  half way {Show(At(0.45f * edge))}  edge {Show(At(0.8f * edge))}  halo {Show(At(1.9f * edge))}  opening {edge:0} px");
    }

    private void Next()
    {
        _frames = 0;
        if (++_scene >= _scenes.Length)
        {
            _scene = 0;
            if (++_look >= _looks.Length)
            {
                _look--; Done = true;
                Console.WriteLine($"EG1_PROOF_DONE {_watch.Elapsed.TotalSeconds:0} s");
                _game.Exit();
                return;
            }
        }
        _t = 0f; _drawn = -1f; _posed = false; _shipAsked = -1;
        Get<Dictionary<short, float>>("_shipThrustPower").Clear();
        var pools = Get<FlightEffectPools>("_flightEffects");
        pools.BoosterClassic.Reset(); pools.BoosterPlumes.Reset(); pools.Engines.Reset();
    }

    private void Film()
    {
        if (_t < 0.8f) return;
        var (w, h, pixels) = Read();
        if (_film is null)
        {
            string tool = Environment.GetEnvironmentVariable("EG1_FFMPEG") ?? "ffmpeg";
            _film = Process.Start(new ProcessStartInfo(tool, string.Create(CultureInfo.InvariantCulture,
                $"-loglevel error -y -f rawvideo -pix_fmt rgba -s {w}x{h} -r 60 -i - -c:v libx264 -preset slow -crf 17 -pix_fmt yuv420p -movflags +faststart \"{Path.Combine(_output, $"clip-{_clip}-{_looks[_look]}.mp4")}\""))
                { RedirectStandardInput = true })!;
        }
        _film.StandardInput.BaseStream.Write(MemoryMarshal.AsBytes(pixels.AsSpan()));
        if (++_filmed < FilmSeconds * 60) return;
        _film.StandardInput.Close(); _film.WaitForExit();
        if (_film.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed");
        _film = null; _filmed = 0;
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
}
