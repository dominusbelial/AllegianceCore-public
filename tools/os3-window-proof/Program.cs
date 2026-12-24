// OS3 — the real game in a real window on a real server in this process, watching one missile fly straight at a station that
// the server tests as a plain sphere. The start is one whose touch falls between two steps: before OS3 that missile flew on.
// Prints where the client last had it and takes pictures: on its way, at the touch and a second later.
//
//   os3-window-proof --out DIR [--start 0..399] [--size 1920x1080] [--hud Classic|Modern]
//
// Run it from the repository root, with a display (Xvfb is enough). Uses only what the commit before OS3 has too.
using System.Globalization;
using System.Reflection;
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
using OS3MissileLab;
using Vec = Allegiance.Core.Collision.Vector3;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
var size = Arg("--size", "1920x1080").Split('x').Select(int.Parse).ToArray();
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("os3-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(profile, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(profile, "hud.json"));
new HudSettings { Style = Enum.Parse<HudStyle>(Arg("--hud", "Classic")), ControlHintSeen = true }.Save(Path.Combine(profile, "hud.json"));
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
    Games = [new Allegiance.Server.GameConfig { Name = "OS3", MapGen = new() { Type = "Brawl", Seed = 43 }, Teams = 2, CivIds = [1, 3],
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
        DirectHost = "127.0.0.1", DirectPort = (ushort)server.BoundPort, PlayerName = "OS3 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = size[0], WindowHeight = size[1],
        AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" },
    });
    game.Content.RootDirectory = content;
    game.Components.Add(new Watcher(game, server, work, action => everyTick = action, Arg("--out", "."),
        $"{Arg("--label", "now")}-{size[0]}x{size[1]}-{Arg("--hud", "Classic")}", int.Parse(Arg("--start", "-1"))));
    game.Run();
}
finally
{
    stop.Cancel();
    ticker.Join();
    Directory.Delete(profile, true);
}
return 0;

sealed class Watcher(Game1 game, Srv server, System.Collections.Concurrent.ConcurrentQueue<Action> work, Action<Action?> everyTick,
    string folder, string name, int start) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const float Run = 60;
    private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    private bool _asked, _done, _shotWay, _shotTouch, _shotLater, _blast;
    private double _touchedAt = double.NaN;
    private Vec _centre, _out, _last;
    private float _reach;
    private Missile? _missile;

    private T Get<T>(string member) => (T)(typeof(Game1).GetProperty(member, Hidden) is { } property
        ? property.GetValue(game) : typeof(Game1).GetField(member, Hidden)!.GetValue(game))!;
    private double Now => _watch.Elapsed.TotalSeconds;

    public override void Update(GameTime gameTime)
    {
        if (Now > 110) throw new TimeoutException("OS3 proof did not finish");
        if (!_asked)
        {
            if (Get<object>("_state").ToString() != "Flying" || Get<bool>("_dockedActive")) return;
            _asked = true;
            typeof(Game1).GetMethod("DismissBriefing", Hidden)!.Invoke(game, null);
            typeof(Game1).GetField("_throttle", Hidden)!.SetValue(game, 0f);
            short me = Get<ConnectionSession>("_session").World.MyShipId!.Value;
            work.Enqueue(() => Place(me));
            return;
        }
        if (Volatile.Read(ref _missile) is not { } missile) return;
        var world = Get<ConnectionSession>("_session").World;
        bool known = world.Missiles.TryGetValue(missile.Id, out var seen);
        if (known) _last = seen!.Position;
        _blast |= world.Explosions.Count > 0;
        if (_last == default) return;
        float ahead = (_last - _centre) * _out - _reach;
        if (double.IsNaN(_touchedAt) && (!known || ahead <= -6)) _touchedAt = Now;
        if (!_done && Now > _touchedAt + 1.4)
        {
            _done = true;
            Console.WriteLine($"[os3] {name}: the client {(known ? "still draws the missile" : "drew it last")} {ahead:0.00} m before the surface; blast shown: {_blast}; "
                + $"server: {(missile.OwnerSector.Models.Contains(missile) ? "still flying" : missile.EndReason)} {(missile.Position - _centre) * _out - _reach:0.00} m before the surface");
            game.Exit();
        }
    }

    private void Place(short me)
    {
        var ship = server.Missions[0].Sectors.SelectMany(s => s.Models).OfType<Ship>().First(s => s.Id == me);
        var sector = ship.Sector!;
        var station = sector.StationRuntimes.First(s => s.SideId == ship.SideId);
        var core = ship.Mission!.Core;
        var type = core.MissileTypes.Values.First(m => m.ExpendableTypeId == 42);     // slow enough for software drawing
        // The axis on which the drawn station comes nearest to its sphere.
        var shape = new Collider(null, Vec.Zero, Vec.Zero, station.Orientation, sector.CollisionHulls!.Resolve(station.Type.ModelName), station.Radius, true);
        Vec[] axes = [new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)];
        _out = axes.MaxBy(d => Enumerable.Range(0, shape.Shape).Max(h => shape.GetHullExtreme(h, station.Orientation.TimesInverse(d)) * station.Orientation * d));
        sector.CollisionHulls = new(_ => null);
        (_centre, _reach) = (station.Center, station.Radius + type.Radius);
        float step = MathF.Sqrt(type.InitialSpeed * type.InitialSpeed + 2 * type.Acceleration * Run) * .05f;
        float From(int i) => _reach + Run + step * i / 400;
        if (start < 0)
        {
            // The middle of the first run of starts that end past the touch: those were lost.
            var lab = new ShotLab(core, _ => null, TargetKind.Station, station.Radius);
            var late = Enumerable.Range(0, 400).Where(i => lab.Fire(type, new Vec(0, 0, From(i)), new Vec(0, 0, -1)).Late > 0).ToArray();
            int n = 1; while (n < late.Length && late[n] == late[0] + n) n++;
            start = late[n / 2];
        }
        Console.WriteLine($"[os3] {name}: start {start} of 400, station {station.Type.Name} radius {station.Radius}");
        var aside = Math.Abs(_out.Y) > .5f ? new Vec(1, 0, 0) : new Vec(0, 1, 0);
        var at = _centre + _out * (_reach + 20) + aside * 55;
        var facing = new Orientation();
        facing.Set((_centre + _out * (_reach - 8) - at).Normalize());
        double fire = Now + 5;
        everyTick(() =>
        {
            ship.Position = at; ship.Velocity = Vec.Zero; ship.Orientation.Set(facing.GetForward(), facing.GetUp());
            if (Now < fire || _missile is not null) return;
            var round = new Missile(ship.Mission.NextObjectId(), sector, type, _centre + _out * From(start), _out * -type.InitialSpeed, _out * -1f, sector.LastUpdate, ship);
            sector.Add(round);
            ship.Mission.Site.MissileCreatedEvent(round);
            Volatile.Write(ref _missile, round);
        });
    }

    public override void Draw(GameTime gameTime)
    {
        if (_missile is null || _last == default) return;
        float ahead = (_last - _centre) * _out - _reach;
        if (!_shotWay && ahead < 25) { _shotWay = true; Save("1-on-its-way"); }
        if (_shotWay && !_shotTouch && Now > _touchedAt + .05) { _shotTouch = true; Save("2-touch"); }
        if (_shotTouch && !_shotLater && Now > _touchedAt + .3) { _shotLater = true; Save("3-later"); }
    }

    private void Save(string what)
    {
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var picture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        picture.SetData(pixels);
        Directory.CreateDirectory(folder);
        using var stream = File.Create(Path.Combine(folder, $"{name}-{what}.jpg"));
        picture.SaveAsJpeg(stream, picture.Width, picture.Height);
    }
}
