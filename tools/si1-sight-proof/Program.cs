// SI1 real-client proof: the actual Game1 against a real local server, an enemy fighter flying straight at the
// player. Frames are taken at fixed distances, as shares of the player's real reach to that enemy, so the same
// source shows the same moments before and after SI1.
//   si1-sight-proof <output> [--style Classic|Modern] [--width N --height N] [--met] [--astern] [--fade]
// --met: the enemy was seen once and lost before the approach (nearly every later meeting).
// --astern: the enemy comes from behind instead.   --fade: the marker fade setting on.
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Microsoft.Xna.Framework;
using Srv = Allegiance.Server.Server;
using SimVec = Allegiance.Core.Collision.Vector3;
using FltBot = Allegiance.Bot.Bot;

string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--"))
    ?? ".scratch/si1-capture");
Directory.CreateDirectory(output);
string style = Arg("--style", "Classic");
string settingsPath = Path.Combine(output, "hud.json");
File.WriteAllText(settingsPath, $"{{\"Style\":\"{style}\",\"Size\":1,\"ColorBlindSafe\":false,\"RoundRadar\":false,\"DamageWash\":true,\"ChatLines\":7}}");
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", settingsPath);
string content = Path.GetFullPath(Arg("--content", "src/Allegiance.ClientCore.MonoGame/bin/Release/net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork),
    StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
    Games = [new GameConfig
    {
        Name = "SI1 sight proof", Map = "XXV_simple.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800,
        MaxTeamImbalance = 0x7fff,   // seat the pilot + teammate on one side
    }]
});
var mission = server.Missions[0];
mission.Stage = MissionStage.Started;
foreach (var empty in mission.Sectors.Where(s => s.Stations.Count == 0))
    foreach (var rock in empty.Mineable.ToArray()) empty.RemoveAsteroid(rock);
using var stop = new CancellationTokenSource();
var gate = new SimGate();
var ticker = new Thread(() =>
{
    // Twenty ticks a second on the wall clock: the frames below are about time.
    var clock = Stopwatch.StartNew();
    long done = 0;
    while (!stop.IsCancellationRequested)
    {
        if (clock.Elapsed.TotalSeconds * 20 <= done) { Thread.Sleep(2); continue; }
        done++;
        if (!gate.Paused) server.TickSim();
    }
});

// Two passive bot peers: a teammate, parked in another sector so that only the player's own scanner can have
// the enemy, and the enemy.
using var teammateBot = new FltBot();
using var enemyBot = new FltBot();
var teammateServerShip = SeatAndLaunch(teammateBot, "si1_teammate", 99100000000000101ul);
short pilotSide = teammateServerShip.SideId ?? 0;
var enemyServerShip = SeatAndLaunch(enemyBot, "si1_enemy", 99100000000000102ul);
if (enemyServerShip.SideId == pilotSide)
    throw new InvalidOperationException("the enemy bot must seat on the other side");
ticker.Start();   // only after the bot setup, so no two threads drive TickSim at once

Ship SeatAndLaunch(FltBot bot, string name, ulong steam)
{
    bot.Connect(server.BoundPort, name);
    bot.SendLogonRequest(Logon(name, steam));
    var seatWatch = Stopwatch.StartNew();
    while (bot.ShipAssignment is null && seatWatch.Elapsed.TotalSeconds < 20)
    {
        server.TickSim();
        Thread.Sleep(5);
    }
    if (bot.ShipAssignment is null) throw new TimeoutException(name + " never seated");
    short id = bot.ShipAssignment!.Ship.ShipId;
    var ship = mission.Sectors.SelectMany(s => s.Models).OfType<Ship>().First(s => s.Id == id);
    bot.SendBuyLoadout(ship.HullType.HullId, fLaunch: true);
    var launchWatch = Stopwatch.StartNew();
    while (ship.StationId is not null && launchWatch.Elapsed.TotalSeconds < 20)
    {
        server.TickSim();
        Thread.Sleep(5);
    }
    Console.WriteLine($"[si1] bot ship {id} '{name}' side {ship.SideId} launched");
    return ship;
}

try
{
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "SI1 pilot",
        WindowWidth = int.Parse(Arg("--width", "1920")), WindowHeight = int.Parse(Arg("--height", "1080")),
        AutoProof = new AutoProofPlan
        {
            AutoSide = pilotSide, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "",
        }
    });
    game.Content.RootDirectory = content;
    game.Components.Add(new SightProof(game, server, teammateServerShip, enemyServerShip, output, gate,
        args.Contains("--met"), args.Contains("--astern"), args.Contains("--fade")));
    game.Run();
}
finally { stop.Cancel(); ticker.Join(); }

string Arg(string name, string fallback)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

static LogonRequest Logon(string name, ulong steam) => new()
{
    CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
    CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
    FedsrvVer = LogonRequest.MsgVer, Time = 955u, DwCookie = uint.MaxValue,
    CrcFileList = -1, SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0,
    SteamID = steam, DrmHash = "si1proof",
};

sealed class SimGate { public volatile bool Paused; }

sealed class SightProof(Game1 game, Srv server, Ship teammate, Ship enemy, string output, SimGate gate,
    bool met, bool astern, bool fade) : GameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly MethodInfo Move = typeof(Srv).GetMethod("MoveShipToSector", Hidden)!;
    private static readonly double[] Shares = [1.5, 1.05, 0.97, 0.8];
    private const float Closing = 100f;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private Ship? _own;
    private SimVec _base, _forward;
    private float _reach;
    private double _distance, _approachAt = -1, _next;
    private int _step, _shot;
    private bool _shownLast;
    private double _shownAt = -1;
    private int _fadeShot;
    private static readonly double[] FadeTimes = [0, 0.15, 0.4];

    private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
    private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
    private void Call(string name) => typeof(Game1).GetMethod(name, Any)!.Invoke(game, []);
    private ConnectionSession Session => Get<ConnectionSession>("_session");

    private void Shot(string name)
    {
        Set("_autoshotDir", output);
        Set("_autoShotName", name);
        Set("_autoShotScheduled", true);
    }

    private bool Shown()
    {
        lock (Session.Gate)
            return _own?.Sector is { } sector && Session.World.Ships.TryGetValue(enemy.Id, out var e) && e.CanDrawInSector(sector.Id);
    }

    private void Place(double distance, float speed)
    {
        // The client flies its own ship: follow it, or its picture and the server's would differ.
        _base = _own!.Position; _forward = _own.Orientation.GetForward();
        var way = astern ? _forward * -1f : _forward;
        enemy.Position = _base + way * (float)distance;
        enemy.Velocity = way * -speed;
        enemy.Controls = ControlData.Neutral;
        enemy.Orientation.Set(way * -1f, MathF.Abs(way.Y) > 0.9f ? new SimVec(1, 0, 0) : new SimVec(0, 1, 0));
    }

    private void ToSector(Ship ship, Sector sector)
    {
        if (ReferenceEquals(ship.Sector, sector)) return;
        gate.Paused = true;
        Thread.Sleep(20);
        Move.Invoke(server, [ship, sector, false]);
        gate.Paused = false;
    }

    public override void Update(GameTime gameTime)
    {
        double now = _watch.Elapsed.TotalSeconds;
        if (now > 420) throw new TimeoutException("SI1 proof did not finish");
        if (Get<object>("_state").ToString() != "Flying" || Get<bool>("_dockedActive")) return;
        Set("_throttle", -1f);
        Set("_cameraMode", CameraMode.Cockpit);
        if (_approachAt >= 0) { Approach(now); return; }
        if (_own is not null) Place(_distance, 0);
        if (now < _next) return;
        switch (_step++)
        {
            case 0:
                short? id;
                lock (Session.Gate) id = Session.World.MyShipId;
                _own = enemy.Mission!.Sectors.SelectMany(s => s.Models).OfType<Ship>().FirstOrDefault(s => s.Id == id);
                if (_own?.Sector is null || _own.StationId is not null) { _own = null; _step = 0; _next = now + 2; return; }   // until the launch is done
                // An empty sector: no base of ours that could see the enemy, no rock in the way.
                var here = enemy.Mission.Sectors.First(s => s.Stations.Count == 0);
                gate.Paused = true;
                Thread.Sleep(80);
                _own.Position = SimVec.Zero; _own.Velocity = SimVec.Zero;
                _own.Orientation.Set(new SimVec(1, 0, 0), new SimVec(0, 0, 1));
                // The warp an aleph makes, with its SET_CLUSTER: the client moves too.
                typeof(Srv).GetMethod("OnShipWarped", Hidden)!.Invoke(server, [_own, _own.Sector, here]);
                gate.Paused = false;
                _reach = 0.5f * (_own.HullType.Length + enemy.HullType.Length) + _own.EffectiveScannerRange() * enemy.EffectiveSignature;
                Call("DismissBriefing");
                if (fade) Get<VisualOptions>("_visuals").SetToggle("contacts.markerFade", true);
                ToSector(teammate, enemy.Mission.Sectors.First(s => !ReferenceEquals(s, here)));
                _distance = 8 * _reach;
                ToSector(enemy, here);
                Console.WriteLine($"[si1] reach {_reach:0}, hull {_own.HullType.Name} against {enemy.HullType.Name}");
                _next = now + 6;
                return;
            case 1:
                if (met) _distance = 0.4 * _reach * (astern ? 0.25 : 1);
                _next = now + (met ? 4 : 0);
                return;
            case 2:
                _distance = 8 * _reach;
                _next = now + 6;
                return;
            case 3:
                _shownLast = Shown();
                _approachAt = now;
                return;
        }
    }

    private void Approach(double now)
    {
        double from = 1.7 * _reach, distance = from - Closing * (now - _approachAt);
        if (_shot >= Shares.Length) { Place(distance, Closing); if (distance < 0.7 * _reach) game.Exit(); return; }
        Place(distance, Closing);
        bool shown = Shown();
        if (shown != _shownLast) { Console.WriteLine($"[si1] {(shown ? "shown" : "hidden")} at {distance / _reach:0.000} of the reach, side sees={enemy.SeenBySide(_own!.SideId ?? -1)}"); _shownLast = shown; if (shown && _shownAt < 0) _shownAt = now; }
        if (fade && _shownAt >= 0 && _fadeShot < FadeTimes.Length)
        {
            if (now - _shownAt < FadeTimes[_fadeShot]) return;
            Console.WriteLine($"[si1] SHOT fade-{_fadeShot} {now - _shownAt:0.000} s after coming into sight");
            Shot($"fade-{_fadeShot++}");
            return;
        }
        if (distance > Shares[_shot] * _reach) return;
        string name = $"{(astern ? "astern" : "ahead")}-{(met ? "met" : "first")}-{Shares[_shot] * 100:000}";
        Console.WriteLine($"[si1] SHOT {name} distance {distance:0} ({distance / _reach:0.000}) shown={shown}");
        lock (Session.Gate)
        {
            var world = Session.World;
            world.Ships.TryGetValue(world.MyShipId ?? -1, out var mine);
            world.Ships.TryGetValue(enemy.Id, out var foe);
            Console.WriteLine($"[si1]   server: me in {_own!.Sector?.Id} at {_own.Position}, enemy in {enemy.Sector?.Id} at {enemy.Position}, side sees={enemy.SeenBySide(_own.SideId ?? -1)}");
            Console.WriteLine($"[si1]   client: me in {mine?.SectorId} at {mine?.Latest?.Position}, enemy in {foe?.PoseSectorId}/{foe?.SectorId} at {foe?.Latest?.Position}, unknown={foe?.Unknown} gone={foe?.IsGone} dead={foe?.IsDead} state={foe?.State}");
        }
        Shot(name);
        _shot++;
    }
}
