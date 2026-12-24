// OS2 — the real game in a real window on a real server in this process, flown straight at its own station or a rock.
// Counts what the player gets: bounces the client worked out, the server's, noises shown, corrections, and how deep the
// drawn ship went. Takes a picture before the wall, at the bounce and half a second after.
//
//   os2-window-proof --kind station|rock --out DIR [--gap 250] [--size 1920x1080] [--hud Classic|Modern] [--camera Chase|Cockpit]
//                   [--throttle 1]   (-1 is stop; a scout survives a rock at about -0.25)
//
// OS4: also keeps the last picture before the bounce and the first eight after it, and prints for each how far the ship
// and its picture moved.
//
// Run it from the repository root, with a display (Xvfb is enough).
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Srv = Allegiance.Server.Server;
using Vec = Allegiance.Core.Collision.Vector3;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
var size = Arg("--size", "1920x1080").Split('x').Select(int.Parse).ToArray();
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("os2-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(profile, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(profile, "hud.json"));
new HudSettings { Style = Enum.Parse<HudStyle>(Arg("--hud", "Classic")), ControlHintSeen = true }.Save(Path.Combine(profile, "hud.json"));
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
    Games = [new Allegiance.Server.GameConfig { Name = "OS2", MapGen = new() { Type = "Brawl", Seed = 43 }, Teams = 2, CivIds = [1, 3],
        SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }],
});
server.Missions[0].Stage = MissionStage.Started;
var work = new System.Collections.Concurrent.ConcurrentQueue<Action>();
Action? everyTick = null;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() =>
{
    var clock = System.Diagnostics.Stopwatch.StartNew();
    for (long tick = 1; !stop.IsCancellationRequested; tick++)
    {
        while (work.TryDequeue(out var item)) item();
        everyTick?.Invoke();
        server.TickSim();
        if (tick * 50 - clock.ElapsedMilliseconds is > 0 and var wait) Thread.Sleep((int)wait);
    }
});
ticker.Start();
try
{
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = (ushort)server.BoundPort, PlayerName = "OS2 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = size[0], WindowHeight = size[1],
        AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" },
    });
    game.Content.RootDirectory = content;
    game.Components.Add(new Rammer(game, server, work, action => everyTick = action, Arg("--kind", "station"), Arg("--out", "."),
        $"{Arg("--kind", "station")}-{size[0]}x{size[1]}-{Arg("--hud", "Classic")}-{Arg("--camera", "Chase")}", float.Parse(Arg("--gap", "250")),
        Enum.Parse<CameraMode>(Arg("--camera", "Chase")), float.Parse(Arg("--throttle", "1"))));
    game.Run();
}
finally
{
    stop.Cancel();
    ticker.Join();
    Directory.Delete(profile, true);
}
return 0;

sealed class Rammer(Game1 game, Srv server, System.Collections.Concurrent.ConcurrentQueue<Action> work, Action<Action?> everyTick,
    string kind, string folder, string name, float gap, CameraMode camera, float throttle) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    private bool _asked, _shotBefore, _shotAfter;
    private double _releaseAt = double.PositiveInfinity, _bouncedAt = double.NaN, _lastNoise;
    private int _noises, _bounces, _resets;
    private float _lastClosing, _nearest = float.MaxValue;
    private Vec _centre, _was, _speed;
    private Ship? _ship;
    private Orientation _facing = new();
    private long _correctionsBefore;

    private T Get<T>(string member) => (T)(typeof(Game1).GetProperty(member, Hidden) is { } property
        ? property.GetValue(game) : typeof(Game1).GetField(member, Hidden)!.GetValue(game))!;
    private OwnShipSimulator Sim => Get<OwnShipSimulator>("_ownSim");
    private double Now => _watch.Elapsed.TotalSeconds;

    private long Corrections()
    {
        var all = (System.Collections.IDictionary)typeof(Srv).GetField("_peerShipUpdate", Hidden)!.GetValue(server)!;
        long n = 0;
        foreach (var pu in all.Values) n += (long)pu.GetType().GetField("TotalCorrections")!.GetValue(pu)!;
        return n;
    }

    public override void Update(GameTime gameTime)
    {
        if (Now > 90) throw new TimeoutException("OS2 proof did not finish");
        if (!_asked)
        {
            if (Get<object>("_state").ToString() != "Flying" || Get<bool>("_dockedActive") || !Sim.HaveHull) return;
            _asked = true;
            typeof(Game1).GetMethod("DismissBriefing", Hidden)!.Invoke(game, null);
            typeof(Game1).GetField("_throttle", Hidden)!.SetValue(game, 0f);
            typeof(Game1).GetField("_cameraMode", Hidden)!.SetValue(game, camera);
            short me = Get<ConnectionSession>("_session").World.MyShipId!.Value;
            work.Enqueue(() => Place(me));
            return;
        }
        if (Now < Volatile.Read(ref _releaseAt)) return;
        if (_ship is not null && _was == default)
        {
            everyTick(null);
            // The client owns its heading; the server's placing alone lost to it in about half of the flights.
            Sim.Seed(_ship.Position, Vec.Zero, _facing, new float[3]);
            _correctionsBefore = Corrections();
            typeof(Game1).GetField("_throttle", Hidden)!.SetValue(game, throttle);
            Console.WriteLine($"[os2] {name}: can bounce off {Get<OwnShipContacts>("_ownContacts").Count} bodies");
        }
        var at = Sim.Position;
        float closing = Sim.Velocity * (_centre - at).Normalize();
        _nearest = Math.Min(_nearest, (at - _centre).Length());
        // No thrust changes the speed by this much in one frame.
        if (_was != default && (Sim.Velocity - _speed).Length() > 5)
        {
            _bounces++;
            if (double.IsNaN(_bouncedAt)) _bouncedAt = Now;
            Console.WriteLine($"[os2] {name}: bounced {(at - _centre).Length():0.0} m from the centre, {_lastClosing:0} m/s towards it -> {closing:0} m/s, server ship {(_ship!.Position - at).Length():0.0} m away");
        }
        _speed = Sim.Velocity;
        if (_was != default && (at - _was).Length() > 40) { _resets++; Console.WriteLine($"[os2] {name}: jumped {(at - _was).Length():0} m"); }
        (_was, _lastClosing) = (at, closing);
        var noise = (double)typeof(BounceFeedback).GetField("_lastShown", Hidden)!.GetValue(Get<BounceFeedback>("_bounceFeedback"))!;
        if (noise != _lastNoise && noise > 0) _noises++;
        _lastNoise = noise;
        if (Now > _bouncedAt + 0.4) typeof(Game1).GetField("_throttle", Hidden)!.SetValue(game, 0f);
        if (Now > _bouncedAt + 2.5 || Now > _releaseAt + 40)
        {
            Console.WriteLine($"[os2] {name}: bounced {_bounces} time(s), noises {_noises}, jumps {_resets}, corrections by the server {Corrections() - _correctionsBefore}, "
                + $"nearest {_nearest:0.0} m, hull {_ship!.Fraction:0.000}, client and server now {(_ship.Position - at).Length():0.0} m apart");
            for (int i = 0; i < _row.Count; i++) Write($"{i}", _row[i]);
            game.Exit();
        }
    }

    private void Place(short me)
    {
        var ship = server.Missions[0].Sectors.SelectMany(s => s.Models).OfType<Ship>().First(s => s.Id == me);
        var sector = ship.Sector!;
        float radius;
        Vec from;
        if (kind == "station")
        {
            var station = sector.StationRuntimes.First(s => s.SideId == ship.SideId);
            (_centre, radius) = (station.Center, station.Radius);
            var doors = sector.StationLandingBays!.Bay(station.Type)!.LandSlots.Select(s => s.Planes[0].Direction * station.Orientation).ToArray();
            int[] r = [-1, 0, 1];
            from = (from x in r from y in r from z in r where x != 0 || y != 0 || z != 0 select new Vec(x, y, z).Normalize()).MinBy(d => doors.Max(o => d * o));
        }
        else
        {
            var rock = sector.Mineable.Where(r => r.SeenBySide(ship.SideId!.Value)).OrderByDescending(r => r.Radius).First();
            (_centre, radius, from) = (new(rock.Data.Position[0], rock.Data.Position[1], rock.Data.Position[2]), rock.Radius, new Vec(.2f, .3f, 1f).Normalize());
        }
        var at = _centre + from * (radius + gap);
        var facing = new Orientation();
        facing.Set(from * -1f);
        _facing = facing;
        everyTick(() => { ship.Position = at; ship.Velocity = Vec.Zero; ship.Orientation.Set(facing.GetForward(), facing.GetUp()); });
        _ship = ship;
        Volatile.Write(ref _releaseAt, Now + 4);
    }

    public override void Draw(GameTime gameTime)
    {
        if (!_shotBefore && Now > Volatile.Read(ref _releaseAt) && _nearest < float.MaxValue && _lastClosing > 15) { _shotBefore = true; Save("before"); }
        if (_shotBefore && !_shotAfter && Now > _bouncedAt + .05) { _shotAfter = true; Save("bounce"); }
        if (!_shotBefore || _row.Count > 8) return;
        // Kept in memory: writing a file would use up the glide.
        var ship = Sim.Position;
        var behind = Get<Vec>("_ownDrawnBehind");
        var eye = Get<(Matrix View, Matrix Proj, Microsoft.Xna.Framework.Vector3 Eye)>("_frameCamera").Eye;
        bool after = !double.IsNaN(_bouncedAt);
        if (after) Console.WriteLine($"[os4] {name}: picture {_row.Count}, {gameTime.ElapsedGameTime.TotalMilliseconds:0} ms: ship moved {(ship - _shipWas).Length():0.0} m, drawn {(ship - behind - _drawnWas).Length():0.0} m, camera {(eye - _eyeWas).Length():0.0} m, still behind {behind.Length():0.0} m, flying a {_ship!.HullType.Name}");
        (_shipWas, _drawnWas, _eyeWas) = (ship, ship - behind, eye);
        if (!after) _row.Clear();
        _row.Add(Grab());
    }

    private readonly List<Color[]> _row = [];
    private Vec _shipWas, _drawnWas;
    private Microsoft.Xna.Framework.Vector3 _eyeWas;

    private void Save(string what) => Write(what, Grab());

    private Color[] Grab()
    {
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        return pixels;
    }

    private void Write(string what, Color[] pixels)
    {
        var pp = GraphicsDevice.PresentationParameters;
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var picture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        picture.SetData(pixels);
        Directory.CreateDirectory(folder);
        using var stream = File.Create(Path.Combine(folder, $"{name}-{what}.jpg"));
        picture.SaveAsJpeg(stream, picture.Width, picture.Height);
    }
}
