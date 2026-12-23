// HS1 — is a turned station, or a spinning rock, solid where the player sees it? The real game in a real
// window on a real server in this process. The picture is the window's own; on a grid over it, a dot marks
// each line of sight that the server's hit shape stops: green in the attitude the server uses, and in a
// second picture red as it was before HS1, unturned. Dots on the object only: they agree.
//
//   hs1-window-proof --kind station|rock --out DIR [--size 1920x1080] [--hud Classic|Modern] [--wait 5]
//
// Run it from the repository root, with a display (Xvfb is enough).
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
using Vec = Allegiance.Core.Collision.Vector3;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
var size = Arg("--size", "1920x1080").Split('x').Select(int.Parse).ToArray();
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("hs1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(profile, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(profile, "hud.json"));
new HudSettings { Style = Enum.Parse<HudStyle>(Arg("--hud", "Classic")), ControlHintSeen = true }.Save(Path.Combine(profile, "hud.json"));
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = art, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
    Games = [new Allegiance.Server.GameConfig { Name = "HS1", MapGen = new() { Type = "Brawl", Seed = 43 }, Teams = 2, CivIds = [1, 3],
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
        DirectHost = "127.0.0.1", DirectPort = (ushort)server.BoundPort, PlayerName = "HS1 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = size[0], WindowHeight = size[1],
        AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" },
    });
    game.Content.RootDirectory = content;
    game.Components.Add(new Looker(game, server, work, action => everyTick = action, Arg("--kind", "station"), Arg("--out", "."),
        $"{Arg("--kind", "station")}-{size[0]}x{size[1]}", double.Parse(Arg("--wait", "5"))));
    game.Run();
}
finally
{
    stop.Cancel();
    ticker.Join();
    Directory.Delete(profile, true);
}
return 0;

sealed class Looker(Game1 game, Srv server, System.Collections.Concurrent.ConcurrentQueue<Action> work, Action<Action> everyTick,
    string kind, string folder, string name, double wait) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    private double _shootAt = double.PositiveInfinity;
    private bool _asked;
    private Vec _centre;
    private float _radius;
    private CvhFile? _hull;
    private Func<Orientation>? _facing;

    private T Get<T>(string member) => (T)(typeof(Game1).GetProperty(member, Hidden) is { } property
        ? property.GetValue(game) : typeof(Game1).GetField(member, Hidden)!.GetValue(game))!;

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 90) throw new TimeoutException("HS1 proof did not finish");
        if (_asked || Get<object>("_state").ToString() != "Flying" || Get<bool>("_dockedActive")
            || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull) return;
        _asked = true;
        typeof(Game1).GetMethod("DismissBriefing", Hidden)!.Invoke(game, null);
        typeof(Game1).GetField("_throttle", Hidden)!.SetValue(game, 0f);
        short me = Get<ConnectionSession>("_session").World.MyShipId!.Value;
        work.Enqueue(() =>
        {
            var ship = server.Missions[0].Sectors.SelectMany(s => s.Models).OfType<Ship>().First(s => s.Id == me);
            var sector = ship.Sector!;
            if (kind == "station")
            {
                var station = sector.StationRuntimes[0];
                // The most uneven station there is: a Garrison looks nearly the same after a quarter turn.
                station.SetBaseStationType(ship.Mission!.Core.StationTypes.Values.First(t => t.ModelName == "ss301"));
                (_centre, _radius, _facing) = (station.Center, station.Radius, () => new(station.Orientation));
                _hull = sector.CollisionHulls!.Resolve(station.Type.ModelName);
                Console.WriteLine($"[hs1] station {station.Type.Name} ({station.Type.ModelName}) forward={station.Orientation.GetForward()} up={station.Orientation.GetUp()}");
            }
            else
            {
                // The most uneven rock the client knows already.
                var rock = sector.Mineable.Where(r => r.SeenBySide(ship.SideId!.Value)).OrderByDescending(r => r.Data.ModelName is "bgrnd03" or "bgrnd05").ThenBy(r => r.Radius).First();
                (_centre, _radius, _facing) = (new(rock.Data.Position[0], rock.Data.Position[1], rock.Data.Position[2]), rock.Radius, () => new(rock.Orientation));
                _hull = sector.CollisionHulls!.Resolve(rock.Data.ModelName);
                Console.WriteLine($"[hs1] rock {rock.Data.ModelName} radius={rock.Radius} rate={rock.Data.Rotation[3]} rad/s turned for {sector.RockSeconds:F1} s");
            }
            // Beside it, clear of the axes, nose on it; held there.
            var from = _centre + new Vec(.45f, .35f, 1f).Normalize() * (_radius * 2.6f);
            var facing = new Orientation();
            facing.Set((_centre - from).Normalize());
            everyTick(() => { ship.Position = from; ship.Velocity = Vec.Zero; ship.Orientation.Set(facing.GetForward(), facing.GetUp()); });
            Volatile.Write(ref _shootAt, _watch.Elapsed.TotalSeconds + wait);
        });
    }

    public override void Draw(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds < Volatile.Read(ref _shootAt)) return;
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        var (view, projection, eye) = Get<(Matrix, Matrix, Microsoft.Xna.Framework.Vector3)>("_frameCamera");
        var facing = _facing!();
        Directory.CreateDirectory(folder);
        Save("window", pixels, []);
        Save("now", pixels, Dots(facing), new(60, 255, 90));
        Save("before", pixels, Dots(new Orientation()), new(255, 60, 60));
        game.Exit();
        _shootAt = double.PositiveInfinity;

        List<Point> Dots(Orientation attitude, float size = 1f)
        {
            var body = new Collider(null, _centre, Vec.Zero, attitude, _hull, _radius * size, true);
            body.SetStep(0f, 1f);
            int step = Math.Max(8, pp.BackBufferHeight / 60);
            var dots = new List<Point>();
            var viewport = new Viewport(0, 0, pp.BackBufferWidth, pp.BackBufferHeight);
            float reach = 8 * _radius;
            for (int y = step / 2; y < viewport.Height; y += step)
                for (int x = step / 2; x < viewport.Width; x += step)
                {
                    var far = viewport.Unproject(new(x, y, .9f), projection, view, Matrix.Identity);      // the camera is the origin
                    far.Normalize();
                    var round = new Collider(null, new(eye.X, eye.Y, eye.Z), new Vec(far.X, far.Y, far.Z) * reach, Orientation.Identity, null, .1f, false);
                    round.SetStep(0f, 1f);
                    if (NarrowPhase.TestPair(round, body, 1f).Found) dots.Add(new(x, y));
                }
            Console.WriteLine($"[hs1] {name}: {dots.Count} lines of sight stopped");
            return dots;
        }

        void Save(string what, Color[] source, List<Point> dots, Color colour = default)
        {
            var image = (Color[])source.Clone();
            foreach (var dot in dots)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (dot.X + dx is >= 0 and var x && x < pp.BackBufferWidth && dot.Y + dy is >= 0 and var y && y < pp.BackBufferHeight) image[y * pp.BackBufferWidth + x] = colour;
            using var picture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
            picture.SetData(image);
            using var stream = File.Create(Path.Combine(folder, $"{name}-{what}.jpg"));
            picture.SaveAsJpeg(stream, picture.Width, picture.Height);
        }
    }
}
