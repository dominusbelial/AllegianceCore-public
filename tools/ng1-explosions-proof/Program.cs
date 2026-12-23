using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using Srv = Allegiance.Server.Server;

// NG1 — real Game1 window + loopback TCP server. The server destroys a real probe, burns
// out a real blast-power round and sets off a real aleph bomb at the OTHER mouth; nothing is
// injected into the client. Usage: ng1-explosions-proof <output-directory> [native|enhanced|volumetric]
string output = Path.GetFullPath(args.Length > 0 ? args[0] : ".scratch/ng1");
var quality = Enum.Parse<EffectsQuality>(args.Length > 1 ? args[1] : "native", ignoreCase: true);
Directory.CreateDirectory(output);
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    SideSelectAutoSeatSeconds = 30,
    LiveSettings = new() { TestUnlock = new() { Enabled = true, Money = 1_000_000 } },
    Games = [new() { Name = "NG1 proof", Map = "XXV_simple.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "NG1 proof pilot",
    WindowWidth = 1280, WindowHeight = 800, EffectsRequested = quality, EffectsDetail = EffectsDetail.High,
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true,
        LaunchHull = "Adv Fighter", Camera = "chase" },
});
game.Content.RootDirectory = content;
object simGate = new();
using var stop = new CancellationTokenSource();
var ticker = new Thread(() =>
{
    while (!stop.IsCancellationRequested) { lock (simGate) server.TickSim(); Thread.Sleep(40); }
}) { IsBackground = true };
ticker.Start();
var proof = new Proof(game, server, simGate, output, quality.ToString().ToLowerInvariant());
game.Components.Add(proof);
try { game.Run(); }
finally { stop.Cancel(); ticker.Join(); }
return proof.Passed ? 0 : 1;

sealed class Proof(Game1 game, Srv server, object simGate, string output, string quality) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly (string Name, int Type, float Distance, float Age)[] Scenes =
        [("probe", ExplosionType.SmallShip, 130f, .45f), ("round", ExplosionType.Missile, 16f, .45f), ("aleph", ExplosionType.BigShip, 700f, .8f)];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<object> _receipts = [];
    private readonly HashSet<ExplosionEntity> _seen = [];
    private int _scene, _phase;
    private double _phaseAt;
    private SimVec _at;
    private Probe? _probe;
    private bool _ok = true;
    public bool Passed { get; private set; }
    private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
    private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
    private void Next(int phase) { _phase = phase; _phaseAt = _watch.Elapsed.TotalSeconds; }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 170) throw new TimeoutException($"NG1 proof timed out in scene {_scene}, phase {_phase}.");
        Set("_briefingDismissed", true);
        var session = Get<ConnectionSession>("_session");
        if (_phase == 0)
        {
            if (!Get<bool>("_launchSent") || Get<bool>("_dockedActive")) return;
            short id;
            lock (session.Gate)
            {
                if (session.World.MyShipId is not { } me || !session.World.Ships.TryGetValue(me, out var own) || own.Latest is null) return;
                id = me;
            }
            lock (simGate) Start(server.Missions[0].GetShip(id)!);
            Next(1);
        }
        var eye = new Vector3(_at.X, _at.Y, _at.Z) + Vector3.Normalize(new Vector3(.25f, .3f, 1f)) * Scenes[_scene].Distance;
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        var forward = Vector3.Normalize(new Vector3(_at.X, _at.Y, _at.Z) - eye);
        camera.Yaw = MathF.Atan2(forward.X, forward.Z); camera.Pitch = MathF.Asin(forward.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        if (_phase == 1 && _probe is { } probe)     // destroy it once the client has shown it standing there
        {
            bool known; lock (session.Gate) known = session.World.Probes.ContainsKey(probe.Id);
            if (!known || _watch.Elapsed.TotalSeconds - _phaseAt < 1.5) return;
            lock (simGate) probe.ReceiveDamage(0, 1e9f, probe.OwnerSector.LastUpdate, probe.Position, SimVec.Zero, null);
            _probe = null;
        }
    }

    private void Start(Ship pilot)
    {
        var mission = pilot.Mission!; var sector = pilot.Sector!; var core = mission.Core;
        double now = sector.LastUpdate;
        _at = pilot.Position + new SimVec(2500f * _scene, 900f, 0f);  // clear of the previous scene's fireball
        switch (Scenes[_scene].Name)
        {
            case "probe":
                var type = core.ProbeTypes.Values.First(p => p.ModelName == "utl02" && p.Radius > 0) with { Lifespan = 600f };
                _probe = new Probe(mission.NextObjectId(), sector, type, _at, now, pilot.SideId, pilot);
                sector.Add(_probe); mission.Site.ProbeCreatedEvent(_probe);
                break;
            case "round":
                var round = core.ProjectileTypes.Values.First(p => p.BlastPower != 0f) with { Lifespan = 1f };
                var shot = new Projectile(mission.NextObjectId(), sector, round, _at - new SimVec(0f, 200f, 0f),
                    new SimVec(0f, 200f, 0f), new SimVec(0f, 1f, 0f), now, pilot);
                sector.Add(shot); mission.Site.ProjectileCreatedEvent(shot);
                break;
            case "aleph":
                var here = sector.Warps.First(w => w.Partner() is not null);
                var bombed = here.Partner()!;
                foreach (var mouth in new[] { here, bombed }) mouth.SideVisibility.RevealToSide(pilot.SideId!.Value);
                var far = here.Destination!;
                // A single-ended bomb on the far aleph goes off at this mouth (warpIGC.h:70-87). No power: the picture, not the damage.
                var bomb = core.MissileTypes.Values.First(m => m.HasWarpBombCapability) with { EabmCapabilities = 0x04, Power = 0f };
                far.Add(new Missile(mission.NextObjectId(), far, bomb, bombed.Position, SimVec.Zero, new SimVec(0f, 0f, -1f), far.LastUpdate, pilot));
                _at = here.Position;
                break;
        }
    }

    public override void Draw(GameTime gameTime)
    {
        var (name, type, _, age) = Scenes[_scene];
        if (_phase == 1)
        {
            var drawn = Get<List<ExplosionEntity>>("_drawExplosions").Where(b => !_seen.Contains(b)).ToArray();
            if (drawn.Length == 0 || (Environment.TickCount64 - drawn[0].ReceivedLocalMs) / 1000f < age) return;
            var blast = drawn[0];
            float off = (blast.Position - _at).Length();
            bool ok = drawn.Length == 1 && blast.Type == type && off < 1f;
            _ok &= ok;
            _receipts.Add(new { scene = name, ok, count = drawn.Length, type = blast.Type, blast.ClusterId, offFromExpected = off,
                position = new[] { blast.Position.X, blast.Position.Y, blast.Position.Z } });
            Console.WriteLine($"NG1_{name.ToUpperInvariant()} {JsonSerializer.Serialize(_receipts[^1])}");
            Save(name);
            _seen.Add(blast);
            Next(2);
        }
        // Hold until it has burnt out, so that a second explosion of the same event would be caught.
        if (_phase != 2 || _watch.Elapsed.TotalSeconds - _phaseAt < 1.5) return;
        lock (Get<ConnectionSession>("_session").Gate)
            _ok &= Get<ConnectionSession>("_session").World.Explosions.All(_seen.Contains);
        if (++_scene < Scenes.Length) { Next(0); return; }
        _scene--;
        Passed = _ok;
        File.WriteAllText(Path.Combine(output, $"proof-{quality}.json"),
            JsonSerializer.Serialize(new { passed = Passed, quality, receipts = _receipts }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"NG1_PROOF_{(Passed ? "PASS" : "FAIL")} {quality}");
        game.Exit();
    }

    private void Save(string scene)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height]; gd.GetBackBufferData(pixels);
        using var texture = new Texture2D(gd, width, height); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, $"{scene}-{quality}.png"));
        texture.SaveAsPng(file, width, height);
    }
}
