using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

// RD1 — the radar with an attacker, a flag carrier and an order target, in the real Game1 window. A server in this process
// launches the ship and then stands still; the other ships are the messages a server would send, put in by hand. It reads the
// client by name, so the same file also builds against an older tree for the "before" pictures.
//
//   rd1-radar-proof <out-dir> [WxH]      <classic|modern>-<target|none>-<ahead|behind>.png
//   RD1_BOMB=1 adds an enemy Nova Bomb, ahead or behind (NB1).
//   RD1_RESONATOR=1 instead: a flying Aleph Resonator near and far, an anti-base missile and a Nova Bomb, classic and a (RS1):
//   resonator-<look>-<near|far>.png
//
// Run from the repository root under xvfb-run. No bot plays; no profile is read or written.
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) try { Directory.CreateSymbolicLink(localContent, content); } catch (IOException) when (Directory.Exists(localContent)) { }
string output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(output);
var size = (args.Length > 1 ? args[1] : "1280x720").Split('x').Select(int.Parse).ToArray();
string work = Directory.CreateTempSubdirectory("rd1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
using var server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "RD1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [3, 1], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "Pilot",
    WindowWidth = size[0], WindowHeight = size[1], SkyTier = "black", SkyTierGiven = true,
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var proof = new Proof(game, output, () => { stop.Cancel(); ticker.Join(); });
game.Components.Add(proof);
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }
return proof.Done ? 0 : 1;

sealed class Proof(Game1 game, string output, Action freeze) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<(HudStyle Style, RadarMode Mode, bool Behind)> _shots =
        [.. from style in new[] { HudStyle.Classic, HudStyle.Modern } from mode in new[] { RadarMode.Target, RadarMode.Minimal }
            from behind in new[] { false, true } select (style, mode, behind)];
    private static readonly bool Resonator = Environment.GetEnvironmentVariable("RD1_RESONATOR") == "1";
    private readonly List<(string Look, bool Far)> _flights = Resonator ? [("classic", false), ("a", false), ("classic", true), ("a", true), ("base-classic", false), ("base-a", false), ("nova-classic", false), ("nova-a", false)] : [];
    private int _flying, _frame;
    public bool Done { get; private set; }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private void Set(string name, object? value) => Info(name).SetValue(game, value);

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > 100) throw new TimeoutException($"RD1 proof timed out: flying {_flying}, {_shots.Count} pictures left");
        if (Done || Get<object>("_state").ToString() != "Flying" || Get<bool>("_dockedActive")) return;
        Set("_briefingDismissed", true);
        if (++_flying < 60) return;                               // launched, clear of the base, art loaded
        if (_flying == 60) { freeze(); Set("_autoPlan", new AutoProofPlan()); Set("_controlHint", new ControlHint("")); Set("_mouseFlightEnabled", false); }
        Set("_disconnectTransitioned", true);                     // the server stands still
        Set("_throttle", 0f);
        if (Resonator) { FlyResonator(); _frame++; return; }
        var (style, mode, behind) = _shots[0];
        Get<HudSettings>("_hudSettings").Style = style;
        Set("_radarMode", mode);
        Set("_cameraMode", CameraMode.Cockpit);
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return;
            var sim = Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim");
            short enemy = (short)(own.SideId == 0 ? 1 : 0);
            // right, up, forward in metres from the own ship
            void Ship(short id, string name, short side, float right, float up, float forward)
            {
                var o = sim.Orientation;
                var at = sim.Position + o.GetRight() * right + o.GetUp() * up + o.GetForward() * forward;
                world.Apply(new SingleShipUpdate { OidTarget = id, Ship = ServerShipUpdate.FromValues(id, 0, new ControlData(0, 0, 0, 0),
                    (uint)Environment.TickCount64, at, o, default, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1) });
                world.Apply(new ShipStatusMessage { ShipId = id, HullId = own.HullId, SectorId = own.SectorId, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
                world.Apply(new ExportShip { ShipId = id, HullId = own.HullId, SideId = side, CharacterName = name });
            }
            Ship(9001, "Attacker", enemy, -190, 90, 700);
            Ship(9002, "Flag carrier", own.SideId, 190, 100, 700);
            if (behind) Ship(9003, "Order target", own.SideId, -260, -120, -700); else Ship(9003, "Order target", own.SideId, 200, -90, 700);
            Ship(9004, "Friend", own.SideId, -200, -90, 700);
            Ship(9005, "Enemy", enemy, 20, 150, 700);
            if (Environment.GetEnvironmentVariable("RD1_BOMB") == "1" && _frame == 0)
                world.Apply(new ExportProbe { Probe = new DataProbeExport(
                    P0: sim.Position + sim.Orientation.GetForward() * (behind ? -1400f : 1400f) + sim.Orientation.GetRight() * -420f + sim.Orientation.GetUp() * 40f,
                    Time0: 12u, ProbeId: 700, ExportF: true, ProbetypeId: 94, SideId: enemy, ClusterId: own.SectorId, ShipId: 9001,
                    OtTarget: -1, OidTarget: -1, CreateNow: true) });
            world.Apply(new GainFlag { ShipidRecipient = 9002, SideidFlag = enemy });
            world.Apply(new OrderChange { ShipID = me, Command = OrderChange.CmdAccepted, CommandId = OrderChange.CidDefend, ObjectType = IgcObjectType.Ship, ObjectID = 9003 });
            if (_frame == 20) world.Apply(new VictimDamaged { AttackerId = 9001, Damage = 10 });
        }
        _frame++;
    }

    /// <summary>The real flight: 20 m/s at first, then 30 m/s more each second, across the view.</summary>
    private void FlyResonator()
    {
        var (look, far) = _flights[0];
        Get<HudSettings>("_hudSettings").Style = HudStyle.Modern;
        Set("_radarMode", RadarMode.Minimal);
        Set("_cameraMode", CameraMode.Cockpit);
        Get<VisualOptions>("_visuals").SetChoice(VisualFlags.HeavyWeaponsLookKey, look.EndsWith("a") ? 1 : 0);
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return;
            var sim = Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim");
            var o = sim.Orientation;
            float t = 1.5f + _frame / 60f, ahead = far ? 1100 : 170;
            var way = (o.GetRight() * .75f + o.GetForward() * .65f + o.GetUp() * .08f).Normalize();
            var start = sim.Position + o.GetForward() * ahead + o.GetRight() * (far ? -420 : -190) + o.GetUp() * (far ? 90 : 25);
            var at = start + way * (20 * t + 15 * t * t);
            const short id = 800, type = 5;
            if (look.StartsWith("nova"))
            {
                if (_frame == 0) { Get<HeavyWeaponsGlow>("_heavyGlow").Clear(); world.Apply(new MissileDestroyed { MissileId = id }); }
                if (_frame == 0) world.Apply(new ExportProbe { Probe = new DataProbeExport(
                    P0: sim.Position + o.GetForward() * 600 + o.GetUp() * 90 - o.GetRight() * 90, Time0: 12u, ProbeId: 700, ExportF: true, ProbetypeId: 94,
                    SideId: (short)(own.SideId == 0 ? 1 : 0), ClusterId: own.SectorId, ShipId: 9001, OtTarget: -1, OidTarget: -1, CreateNow: true) });
                return;
            }
            if (_frame == 0) Get<HeavyWeaponsGlow>("_heavyGlow").Clear();
            if (_frame == 0) world.Apply(new FireMissile { MissileTypeId = world.MissionCore is { } core ? core.MissileTypes.Values.First(m => look.StartsWith("base") ? m.ExpendableTypeId == 601 : m.HasWarpBombCapability).ExpendableTypeId : type,
                LauncherId = 9001, ClusterId = own.SectorId, TargetType = -1, TargetId = -1, Entries = [new MissileLaunchData(at, way, way * (20 + 30 * t), id)] });
            else if (world.Missiles.TryGetValue(id, out var flying))
                world.Apply(new MissileUpdate { Records = [new MissileStateRecord(id, flying.TypeId, own.SectorId, at, way)] });
        }
    }

    public override void Draw(GameTime gameTime)
    {
        if (Done || _frame < (Resonator ? 130 : 45)) return;      // past the red flash: the lasting state
        var (style, mode, behind) = _shots[0];
        var gd = game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h]; gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using (var texture = new Texture2D(gd, w, h))
        {
            texture.SetData(pixels);
            using var file = File.Create(Resonator ? Path.Combine(output, $"resonator-{_flights[0].Look}-{(_flights[0].Far ? "far" : "near")}.png") : Path.Combine(output, $"{style}-{(mode == RadarMode.Minimal ? "none" : "target")}-{(behind ? "behind" : "ahead")}.png".ToLowerInvariant()));
            texture.SaveAsPng(file, w, h);
        }
        _frame = 0;
        if (Resonator) { _flights.RemoveAt(0); if (_flights.Count > 0) return; }
        else { _shots.RemoveAt(0); if (_shots.Count > 0) return; }
        Done = true;
        if (Get<object?>("_sound") is { } sound)
            Console.WriteLine($"red alert voice loaded: {sound.GetType().GetField("_bombVoice", Hidden)?.GetValue(sound) is not null}");
        Console.WriteLine($"RD1_PROOF_DONE {_watch.Elapsed.TotalSeconds:0} s");
        game.Exit();
    }
}
