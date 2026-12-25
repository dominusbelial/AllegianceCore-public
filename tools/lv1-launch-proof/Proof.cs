using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary>One launch, one step of 1/fps second for each picture whatever the wall clock says.</summary>
sealed class Proof : DrawableGameComponent
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Game1 _game;
    private readonly Allegiance.Server.Server _server;
    private readonly string _output, _name;
    private readonly Func<string, string, string> _option;
    private readonly Action _freeze;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly float _fps, _until;
    private readonly List<float> _at;
    private readonly List<string> _path = ["seconds;eye_x;eye_y;eye_z;forward_x;forward_y;forward_z;up_x;up_y;up_z;fov;ship_x;ship_y;ship_z;ship_radius;ship_turned;ship_speed;throttle;part"];
    private int _hangar, _doors = -1, _frames = -1;
    private bool _asked, _hullDone;
    private Matrix _launch; private Vector3 _origin;
    private Process? _film;
    public bool Done { get; private set; }

    public Proof(Game1 game, Allegiance.Server.Server server, string output, Func<string, string, string> option, Action freeze) : base(game)
    {
        (_game, _server, _output, _option, _freeze) = (game, server, output, option, freeze);
        _name = option("name", option("look", "classic")); _fps = F(option("fps", "30"));
        _at = [.. option("at", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(F)];
        _until = option("film", "off") == "on" ? 4f + F(option("after", "2")) + (option("home", "") == "chase" ? 1f : 0f) : _at.Count > 0 ? _at.Max() : 4f;
        game.IsFixedTimeStep = true;
        game.TargetElapsedTime = TimeSpan.FromSeconds(1.0 / _fps);
        game.MaxElapsedTime = game.TargetElapsedTime;
    }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(_game)!;
    private void Set(string name, object? value) => Info(name).SetValue(_game, value);
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    private float Seconds => _frames / _fps;

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > double.Parse(_option("limit", "150"))) throw new TimeoutException($"LV1 proof timed out: hangar {_hangar} doors {_doors} frame {_frames}");
        if (Done || Get<object>("_state").ToString() != "Flying") return;
        Set("_briefingDismissed", true);
        var session = Get<ConnectionSession>("_session");
        bool docked = Get<bool>("_dockedActive");
        lock (session.Gate)
        {
            if (session.World.MyShipId is not { } me || !session.World.Ships.TryGetValue(me, out var own)) return;
            if (docked && !_asked) Hangar(session, own);
            else if (_asked && !docked && _frames < 0 && !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").Frozen)
            {
                _freeze();
                _frames = 0;
            }
            if (_frames >= 0) Press();
            if (_frames >= 0) Set("_disconnectTransitioned", true);   // the server stands still
        }
    }

    /// <summary>keys=Left:0.5-6+Space:1-2: held from ... to, in seconds after the launch.</summary>
    private void Press() => Set("_introProofKeys", _option("keys", "").Split('+', StringSplitOptions.RemoveEmptyEntries).Select(k => k.Split(':', '-'))
        .Where(k => Seconds >= F(k[1]) && Seconds < F(k[2])).Select(k => Enum.Parse<Microsoft.Xna.Framework.Input.Keys>(k[0])).ToArray());

    private void Hangar(ConnectionSession session, ShipEntity own)
    {
        if (!_hullDone)
        {
            _hullDone = true;
            Set("_autoPlan", new AutoProofPlan());          // from here on it is a player's game
            Set("_mouseFlightEnabled", false);
            Set("_controlHint", new ControlHint(""));                       // the line for a new player
            Get<HudSettings>("_hudSettings").Style = _option("hud", "modern") == "classic" ? HudStyle.Classic : HudStyle.Modern;
            Set("_hideHud", _option("hud", "modern") == "off");
            if (_option("hud", "modern") == "off") typeof(ClientWorld).GetProperty("Graph")!.SetValue(session.World, null);
            if (_option("home", "cockpit") == "chase") Set("_cameraMode", CameraMode.Chase);
            if (_option("hull", "") is { Length: > 0 } id)
            {
                var ships = (System.Collections.IEnumerable)typeof(Allegiance.Server.Server).GetProperty("Ships", Hidden)!.GetValue(_server)!;
                foreach (var live in ships)
                    if (live.GetType().GetProperty("Ship", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(live) is Ship ship && ship.Id == own.ShipId)
                        ship.ChangeHull(_server.Missions[0].Core.HullTypes[short.Parse(id)]);
                typeof(ShipEntity).GetProperty("HullId")!.SetValue(own, short.Parse(id));
            }
        }
        if (++_hangar < 25) return;                          // the art is loaded
        _doors++;
        // hangar.mdl:12: 0.7 s, while the pointer is on the launch door. The animation reads the wall clock, the film does not.
        var doors = Get<HangarLaunchAnimation>("_hangarLaunchAnimation");
        void Door(string field, object value) => typeof(HangarLaunchAnimation).GetField(field, Hidden)!.SetValue(doors, value);
        Door("_started", true); Door("_inside", false); Door("_valueStart", MathF.Min(1f, _doors / _fps / HangarLaunchAnimation.Duration)); Door("_timeStart", (float)(Environment.TickCount64 / 1000.0));
        Door("_value", MathF.Min(1f, _doors / _fps / HangarLaunchAnimation.Duration));
        if (_doors / _fps < 0.9f) return;
        _asked = true;
        session.SendDocked();
        Set("_launchSent", true); Set("_throttle", 1f);
    }

    public override void Draw(GameTime gameTime)
    {
        if (Done) return;
        if (_doors >= 0 && !_asked) { Film(); return; }
        if (_frames < 0) return;
        Note();
        Film();
        if (_at.Count > 0 && Seconds >= _at[0] - 1e-3f)
        {
            Save(string.Create(CultureInfo.InvariantCulture, $"{_name}-{_at[0]:0.00}"));
            _at.RemoveAt(0);
        }
        if (Seconds < _until - 1e-3f) { _frames++; return; }
        if (_film is not null) { _film.StandardInput.Close(); _film.WaitForExit(); if (_film.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed"); }
        if (_option("path", "off") == "on") File.WriteAllLines(Path.Combine(_output, _name + ".csv"), _path);
        Done = true;
        Console.WriteLine($"LV1_PROOF_DONE {_name} {_watch.Elapsed.TotalSeconds:0} s");
        _game.Exit();
    }

    /// <summary>The camera of this picture, in the frame of the launch: x to starboard, y up, z astern, the origin where the ship began.</summary>
    private void Note()
    {
        var (view, projection, eye) = Get<(Matrix View, Matrix Proj, Vector3 Eye)>("_frameCamera");
        var sim = Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim");
        var ship = PoseConverter.ToXna(sim.Position);
        if (_frames == 0) { _launch = Matrix.Transpose(PoseConverter.ToXnaRotation(sim.Orientation)); _origin = ship; }
        var camera = CameraPose.FromViewProjection(view, projection, eye);
        Vector3 Local(Vector3 v) => Vector3.TransformNormal(v, _launch);
        var (e, f, u, s) = (Local(eye - _origin), Local(camera.Forward), Local(Vector3.Transform(Vector3.Up, camera.Orient)), Local(ship - _origin));
        _path.Add(string.Create(CultureInfo.InvariantCulture,
            $"{Seconds:0.000};{e.X:0.00};{e.Y:0.00};{e.Z:0.00};{f.X:0.0000};{f.Y:0.0000};{f.Z:0.0000};{u.X:0.0000};{u.Y:0.0000};{u.Z:0.0000};{camera.FovDeg:0.0};{s.X:0.00};{s.Y:0.00};{s.Z:0.00};{Get<float>("_myRenderRadius"):0.00};{MathHelper.ToDegrees(MathF.Acos(Math.Clamp(-Local(Vector3.TransformNormal(Vector3.Forward, PoseConverter.ToXnaRotation(sim.Orientation))).Z, -1f, 1f))):0.0};{sim.Velocity.Length():0.0};{Get<float>("_throttle"):0.00};{(typeof(Game1).GetField("_launchView", Hidden)!.GetValue(_game) as LaunchView)?.Now}"));
    }

    private void Film()
    {
        if (_option("film", "off") != "on") return;
        var (w, h, pixels) = Read();
        if (_film is null)
        {
            string tool = Environment.GetEnvironmentVariable("LV1_FFMPEG") ?? throw new InvalidOperationException("films need LV1_FFMPEG");
            _film = Process.Start(new ProcessStartInfo(tool, string.Create(CultureInfo.InvariantCulture,
                $"-loglevel error -y -f rawvideo -pix_fmt rgba -s {w}x{h} -r {_fps} -i - -c:v libx264 -preset slow -crf {_option("crf", "20")} -pix_fmt yuv420p -movflags +faststart \"{Path.Combine(_output, _name + ".mp4")}\""))
                { RedirectStandardInput = true })!;
        }
        _film.StandardInput.BaseStream.Write(MemoryMarshal.AsBytes(pixels.AsSpan()));
    }

    private (int, int, Color[]) Read()
    {
        var gd = _game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h]; gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return (w, h, pixels);
    }

    private void Save(string name)
    {
        var (w, h, pixels) = Read();
        using var texture = new Texture2D(_game.GraphicsDevice, w, h); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(_output, name + ".png"));
        texture.SaveAsPng(file, w, h);
    }
}
