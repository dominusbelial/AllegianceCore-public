// P1162 — when does the player's own shot appear? The real game in a real window, on a
// real server in this process (with an optional delay in between), fires one gun with the
// real fire key. Every round the client draws and every round the server fires is timed.
//
//   p1162-own-shot-proof --list                 every gun in the installed core and its first-shot delay
//   p1162-own-shot-proof --gun <part> [--delay <ms each way>] [--out <csv>]
//                        [--shots <directory> --name <prefix>] [--size 1920x1080] [--hud Classic|Modern]
//
// Run it from the repository root, with a display (Xvfb is enough).
using System.Collections;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TransportProof;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Srv = Allegiance.Server.Server;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
if (args.Contains("--list"))
{
    var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
    foreach (var p in core.PartTypes.Values.OrderBy(p => p.PartId))
        if (p.Type is DataPartTypeIGC.Weapon w)
            Console.WriteLine($"{p.PartId,5}  {p.Name,-28} {w.DtimeBurst * 1000,6:0} ms");
    return 0;
}

var gun = short.Parse(Arg("--gun", "-1"));
int delay = int.Parse(Arg("--delay", "0"));
var size = Arg("--size", "1920x1080").Split('x').Select(int.Parse).ToArray();
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("p1162-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(profile, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(profile, "hud.json"));
new HudSettings { Style = Enum.Parse<HudStyle>(Arg("--hud", "Classic")), ControlHintSeen = true }.Save(Path.Combine(profile, "hud.json"));
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = art, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
    Games = [new Allegiance.Server.GameConfig { Name = "P1162", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3],
        SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }],
});
server.Missions[0].Stage = MissionStage.Started;
var log = new ShotLog();
object host = typeof(Srv).GetField("_host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
var created = host.GetType().GetField("ProjectileCreated")!;
var broadcast = (Action<Projectile>?)created.GetValue(host);
created.SetValue(host, (Action<Projectile>)(p => { log.Add("server", 1); broadcast?.Invoke(p); }));
using var stop = new CancellationTokenSource();
var ticker = new Thread(() =>
{
    // One TickSim is one 50 ms step, so keep it on real time.
    var clock = System.Diagnostics.Stopwatch.StartNew();
    for (long tick = 1; !stop.IsCancellationRequested; tick++)
    {
        while (log.OnServer.TryDequeue(out var work)) work();
        log.EveryTick?.Invoke();
        server.TickSim();
        if (tick * 50 - clock.ElapsedMilliseconds is > 0 and var wait) Thread.Sleep((int)wait);
    }
});
ticker.Start();
using var link = delay > 0 ? new ImpairedTcpProxy((ushort)server.BoundPort, 0, delay, 0, 1162) : null;
try
{
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = link?.Port ?? (ushort)server.BoundPort, PlayerName = "P1162 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = size[0], WindowHeight = size[1],
        AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" },
    });
    game.Content.RootDirectory = content;
    game.Components.Add(new Shooter(game, server, log, gun, Arg("--shots", ""), Arg("--name", "shot")));
    game.Run();
}
finally
{
    stop.Cancel();
    ticker.Join();
    Directory.Delete(profile, true);
}
log.Write(Arg("--out", ""));
return 0;

sealed class ShotLog
{
    private readonly List<(long Ms, string Kind, int Count)> _rows = [];
    public readonly System.Collections.Concurrent.ConcurrentQueue<Action> OnServer = new();
    public volatile Action? EveryTick;
    public volatile bool Recording;
    public void Add(string kind, int count)
    {
        if (!Recording || count == 0) return;
        lock (_rows) _rows.Add((Environment.TickCount64, kind, count));
    }
    public void Write(string path)
    {
        long zero = _rows.First(r => r.Kind == "press").Ms;
        var lines = _rows.OrderBy(r => r.Ms).Select(r => $"{r.Ms - zero},{r.Kind},{r.Count}").Prepend("ms,kind,count").ToArray();
        if (path.Length > 0) File.WriteAllLines(path, lines);
        int Total(string kind) => _rows.Where(r => r.Kind == kind).Sum(r => r.Count);
        Console.WriteLine($"P1162 server={Total("server")} predicted={Total("predicted")} server-copy={Total("copy")} frames={Total("frame")}");
        foreach (var press in _rows.Where(r => r.Kind == "press"))
        {
            long Next(params string[] kinds) => _rows.Where(r => kinds.Contains(r.Kind) && r.Ms >= press.Ms).Select(r => r.Ms - press.Ms).DefaultIfEmpty(-1).First();
            Console.WriteLine($"P1162 press at {press.Ms - zero} ms: first drawn {Next("predicted", "copy")} ms, first server shot {Next("server")} ms");
        }
    }
}

sealed class Shooter(Game1 game, Srv server, ShotLog log, short gun, string shots, string name) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    private readonly HashSet<LocalRound> _seenLocal = [];
    private readonly HashSet<ProjectileEntity> _seenCopies = new(ReferenceEqualityComparer.Instance);
    private IEnumerator? _script;
    private string? _shot;

    private T Get<T>(string member) => (T)(typeof(Game1).GetProperty(member, Hidden) is { } property
        ? property.GetValue(game) : typeof(Game1).GetField(member, Hidden)!.GetValue(game))!;

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 100) throw new TimeoutException("P1162 proof did not finish");
        if (Get<object>("_state").ToString() != "Flying") return;
        Record();
        _script ??= Script();
        if (_shot is null && !_script.MoveNext()) game.Exit();
    }

    // Runs after the game's own update, so a round is seen on the frame that first draws it.
    private void Record()
    {
        log.Add("frame", 1);
        long now = Environment.TickCount64;
        log.Add("predicted", Get<OwnShotEcho>("_ownShotEcho").GetActiveRounds(now).Count(_seenLocal.Add));
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
            log.Add("copy", session.World.Projectiles.Count(p => p.LauncherId == session.World.MyShipId && _seenCopies.Add(p)));
    }

    private void Trigger(bool down)
    {
        log.Add(down ? "press" : "release", 1);
        typeof(Game1).GetField("_introProofKeys", Hidden)!.SetValue(game, down ? new[] { Keys.Space } : []);
    }

    private IEnumerable Wait(double seconds)
    {
        double until = _watch.Elapsed.TotalSeconds + seconds;
        while (_watch.Elapsed.TotalSeconds < until) yield return null;
    }

    private IEnumerator Script()
    {
        typeof(Game1).GetMethod("DismissBriefing", Hidden)!.Invoke(game, null);
        while (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull) yield return null;
        typeof(Game1).GetField("_throttle", Hidden)!.SetValue(game, 0f);
        foreach (var _ in Wait(2)) yield return null;

        // One ready gun on mount 0 and nothing else, on the server and in the client's loadout.
        var session = Get<ConnectionSession>("_session");
        short me = session.World.MyShipId!.Value;
        var ship = server.Missions[0].Sectors.SelectMany(s => s.Models).OfType<Ship>().First(s => s.Id == me);
        bool mounted = false;
        log.OnServer.Enqueue(() =>
        {
            foreach (var part in ship.Parts.Where(p => p.EquipmentType == EquipmentType.Weapon).ToArray())
                ship.TryRemovePart(EquipmentType.Weapon, part.MountId, out _);
            ship.MountPart(ship.Mission!.Core.PartTypes[gun], 0, 0, 240);
            // Timing only: the gun never runs dry and the ship stays where it is.
            log.EveryTick = () =>
            {
                ship.Ammo = short.MaxValue;
                ship.Energy = ship.EffectiveMaxEnergy();
            };
            mounted = true;
        });
        while (!Volatile.Read(ref mounted)) yield return null;
        foreach (var _ in Wait(1)) yield return null;
        lock (session.Gate)
        {
            var guns = session.World.Ships[me].Loadout!.Where(p => p.PartId == gun).ToArray();
            if (guns.Length != 1) throw new InvalidOperationException($"client loadout has {guns.Length} of part {gun}");
        }

        log.Recording = true;
        Trigger(true);                                   // hold
        foreach (var _ in Wait(2)) yield return null;
        Trigger(false);
        foreach (var _ in Wait(3)) yield return null;    // pause
        Trigger(true);                                   // press again after the pause
        foreach (var _ in Wait(1.5)) yield return null;
        Trigger(false);
        foreach (var _ in Wait(2)) yield return null;
        Trigger(true);                                   // tap, long enough that the 150 ms update reports it
        foreach (var _ in Wait(0.2)) yield return null;
        Trigger(false);
        foreach (var _ in Wait(2)) yield return null;
        log.Recording = false;
        if (shots.Length == 0) yield break;

        Directory.CreateDirectory(shots);
        foreach (var _ in Wait(3)) yield return null;    // the tap's shot has left the screen
        var type = (DataPartTypeIGC.Weapon)ship.Mission!.Core.PartTypes[gun].Type;
        Trigger(true);
        foreach (var _ in Wait(0.05)) yield return null;
        yield return Shoot("050ms");
        foreach (var _ in Wait(Math.Max(0, type.DtimeBurst - 0.02))) yield return null;
        yield return Shoot("burst");
        Trigger(false);
    }

    private object? Shoot(string moment) { _shot = $"{name}-{moment}"; return null; }

    public override void Draw(GameTime gameTime)
    {
        if (_shot is not { } file) return;
        _shot = null;
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var picture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        picture.SetData(pixels);
        using var stream = File.Create(Path.Combine(shots, file + ".jpg"));
        picture.SaveAsJpeg(stream, picture.Width, picture.Height);
        Console.WriteLine($"P1162 {file}: {Get<OwnShotEcho>("_ownShotEcho").GetActiveRounds(Environment.TickCount64).Count} predicted rounds in flight");
    }
}
