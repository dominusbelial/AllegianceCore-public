// P1123: real desktop Game1, local skirmish AI bots and actual server aleph
// collisions. Only placement is controlled: an NPC is staged outside/inside
// the native cone, then a loaded-core warp-bomb missile is placed in it.
// No client transit signal or WARP_BOMB is fabricated.
// Usage: dotnet run --project tools/p1123-aleph-proof -- <output> <classic|modern>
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
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using Srv = Allegiance.Server.Server;

string output = Path.GetFullPath(args[0]);
string style = args.Length > 1 ? args[1] : "classic";
if (style is not ("classic" or "modern")) throw new ArgumentException("Choose classic or modern");
Directory.CreateDirectory(output);
using var host = await SkirmishHost.StartAsync(new SkirmishOptions
{
    Seed = 1123, Size = SkirmishSize.Duo, InProcessBots = true, BotCounts = [2, 2],
    StartCountdownSeconds = 1, TechMode = "unlocked", StartAsSpectator = false,
});
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = "127.0.0.1", DirectPort = host.Port, PlayerName = "Aleph proof pilot",
    WindowWidth = 1280, WindowHeight = 800, EffectsRequested = EffectsQuality.Native,
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, Camera = "chase" },
    VisualsOverride = "aleph.look=classic,aleph.glimpse=off,aleph.transitSwell=off,aleph.bombPulse=off",
});
game.Content.RootDirectory = content;
var proof = new Proof(game, host, output, style);
game.Components.Add(proof);
game.Run();
return proof.Passed ? 0 : 1;

sealed class Proof(Game1 game, SkirmishHost host, string output, string style) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<object> _receipts = [];
    private readonly Srv _server = Field<Srv>(host, "_server");
    private readonly object _simGate = Field<object>(host, "_simGate");
    private ResolvedWarp? _warp;
    private Sector? _sector;
    private Ship? _actor;
    private SimVec _center, _backward;
    private int _stage, _frames;
    private double _triggerAt;
    private bool _transitSeen;
    public bool Passed { get; private set; }
    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Hidden)!.GetValue(owner)!;
    private T Get<T>(string name) => Field<T>(game, name);
    private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
    private VisualOptions Visuals => Get<VisualOptions>("_visuals");

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 150) throw new TimeoutException($"Aleph proof timed out at stage {_stage}");
        Get<HudSettings>("_hudSettings").Style = style == "classic" ? HudStyle.Classic : HudStyle.Modern;
        Set("_briefingDismissed", true);
        if (_stage == 0)
        {
            if (!Get<bool>("_launchSent") || Get<bool>("_dockedActive")) return;
            var session = Get<ConnectionSession>("_session");
            short sectorId;
            lock (session.Gate)
            {
                if (session.World.MyShipId is not { } id || !session.World.Ships.TryGetValue(id, out var own) || own.Latest is null) return;
                sectorId = own.SectorId;
            }
            lock (_simGate)
            {
                var mission = _server.Missions[0];
                _sector = mission.Sectors.First(s => s.Id == sectorId);
                _warp = _sector.Warps.First(w => w.Partner() is not null);
                var w = _warp.Warp;
                _center = new(w.Position[0], w.Position[1], w.Position[2]);
                _backward = -new SimVec(w.Forward[0], w.Forward[1], w.Forward[2]).Normalize();
                _actor = SpawnActor();
            }
            var camera = Get<FreeCam>("_freeCam");
            camera.Position = new(_center.X, _center.Y, _center.Z);
            camera.Position += new Vector3(_backward.X, _backward.Y, _backward.Z) * 2800;
            var forward = Vector3.Normalize(new Vector3(_center.X, _center.Y, _center.Z) - camera.Position);
            camera.Yaw = MathF.Atan2(forward.X, forward.Z); camera.Pitch = MathF.Asin(forward.Y); camera.ResetVelocity();
            Console.WriteLine($"[p1123] skirmish botsAlive={host.BotsAlive} warp={_warp.Warp.WarpId} sector={sectorId} actor={_actor.Id}");
            _stage = 1;
        }
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        if (_stage is 2 or 4)
        {
            if (_actor!.Sector != _sector)
            {
                foreach (var signal in Get<List<AlephTransitSignal>>("_frameTransitSignals"))
                    if (signal.ShipId == _actor.Id && signal.WarpId == _warp!.Warp.WarpId) _transitSeen = true;
            }
        }
    }

    private Ship SpawnActor()
    {
        // Existing server NPC fixture, also used by NpcCrossClusterLiveTests.
        var actor = (Ship)typeof(Srv).GetMethod("SpawnNpcShip", Hidden)!.Invoke(_server,
            [_server.Missions[0], _sector!, (short)0, _center + _backward * (_warp!.Warp.Radius * 1.8f), null])!;
        actor.Autopilot = false;
        actor.Velocity = SimVec.Zero;
        return actor;
    }

    private void Cross()
    {
        lock (_simGate)
        {
            _actor!.Position = _center + _backward * (_warp!.Warp.Radius * .9f);
            _actor.Velocity = -_backward * 20;
        }
        _transitSeen = false; _triggerAt = _watch.Elapsed.TotalSeconds; _frames = 0;
    }

    public override void Draw(GameTime gameTime)
    {
        if (_stage == 0) return;
        // Draw runs after Game1 has captured/dispatched the current frame.
        foreach (var signal in Get<List<AlephTransitSignal>>("_frameTransitSignals"))
            if (signal.ShipId == _actor!.Id && signal.WarpId == _warp!.Warp.WarpId) _transitSeen = true;
        var renderer = Get<WarpRenderer>("_warpRenderer");
        var swells = Field<Dictionary<short, float>>(renderer, "_swellTrigger");
        if (_stage == 1 && ++_frames >= 40)
        {
            Save("rest", WarpVortex.StarBaseScaleFraction);
            Cross(); _stage = 2; return;
        }
        if (_stage == 2 && _transitSeen && _actor!.Sector != _sector)
        {
            if (swells.ContainsKey(_warp!.Warp.WarpId)) throw new InvalidOperationException("Disabled transit swelled");
            Save("transit-off", WarpVortex.StarBaseScaleFraction);
            Visuals.SetToggle(VisualFlags.AlephTransitSwellKey, true);
            Console.WriteLine(AlephVisuals.StartupDescription(Visuals));
            lock (_simGate) _actor = SpawnActor();
            _frames = 0; _stage = 3; return;
        }
        if (_stage == 3 && ++_frames >= 40) { Cross(); _stage = 4; return; }
        if (_stage == 4 && _transitSeen && swells.TryGetValue(_warp!.Warp.WarpId, out float trigger))
        {
            float scale = WarpVortex.StarScale(Field<float>(renderer, "_time"), trigger, WarpRenderer.TransitSwellDurationSeconds);
            if (scale < 2) return; // clear visible swell, not the initial baseline frame
            Save("transit-on", scale);
            Visuals.SetToggle(VisualFlags.AlephTransitSwellKey, false);
            Console.WriteLine(AlephVisuals.StartupDescription(Visuals));
            lock (_simGate)
            {
                // A real loaded-core warp bomb triggers the unchanged collision,
                // deadline/broadcast and explosion paths, as in WarpBombTests.
                var mission = _server.Missions[0];
                var type = mission.Core.MissileTypes.Values.First(m => m.HasWarpBombCapability && m.Power > 0);
                _sector!.Add(new Missile(31000, _sector, type,
                    _center + _backward * 1, SimVec.Zero, -_backward, mission.LastUpdate, _actor));
                Console.WriteLine($"[p1123] bomb fixture missileType={type.ExpendableTypeId} delay={_sector.EffectiveWarpBombDelay}");
            }
            _stage = 5; return;
        }
        if (_stage == 5)
        {
            var bombs = Get<Dictionary<short, WarpBombVisual.Countdown>>("_warpBombCountdowns");
            if (!bombs.TryGetValue(_warp!.Warp.WarpId, out var bomb) || bomb.StarScale < 2) return;
            Save("bomb-native", bomb.StarScale);
            Passed = _receipts.Count == 4 && host.BotsAlive;
            File.WriteAllText(Path.Combine(output, $"proof-{style}.json"), JsonSerializer.Serialize(new
            { passed = Passed, seed = 1123, botsAlive = host.BotsAlive, receipts = _receipts }, new JsonSerializerOptions { WriteIndented = true }));
            game.Exit();
        }
        if (_stage is 2 or 4 && _watch.Elapsed.TotalSeconds - _triggerAt > 12)
            throw new InvalidOperationException($"Actual NPC transit was not received/dispatched: stage={_stage} sector={_actor!.Sector?.Id} seen={_transitSeen}");
    }

    private void Save(string phase, float scale)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height]; gd.GetBackBufferData(pixels);
        using var texture = new Texture2D(gd, width, height); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, $"aleph-{style}-{phase}.png"));
        texture.SaveAsPng(file, width, height);
        var receipt = new { phase, style, warp = _warp!.Warp.WarpId, actor = _actor!.Id,
            actorSector = _actor.Sector?.Id, sourceSector = _sector!.Id, transitSignalSeen = _transitSeen,
            starScale = scale, flags = Visuals.Describe(), seconds = _watch.Elapsed.TotalSeconds };
        _receipts.Add(receipt);
        Console.WriteLine("[p1123] " + JsonSerializer.Serialize(receipt));
    }
}
