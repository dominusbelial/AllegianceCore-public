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

// NG2 — real Game1 window + loopback TCP server. The server flies real missiles and gun
// rounds into shielded ships and a station; nothing is injected into the client.
// Usage: ng2-shield-flares-proof <output-directory> [native-shape-preview]
// native-shape-preview overrides the flare's size and side in this process only, to show what
// thinggeo.cpp:1187,1482-1484 (scale) and xfile.cpp:448 (mirrored mesh) would give. The client is unchanged.
string output = Path.GetFullPath(args.Length > 0 ? args[0] : ".scratch/ng2");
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
    Games = [new() { Name = "NG2 proof", Map = "XXV_simple.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "NG2 proof pilot",
    WindowWidth = 1280, WindowHeight = 800, EffectsRequested = EffectsQuality.Native, EffectsDetail = EffectsDetail.High,
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true,
        LaunchHull = "Adv Fighter", Camera = "chase", HideHud = true },
});
game.Content.RootDirectory = content;
object simGate = new();
using var enemy = new Allegiance.Bot.Bot();
var proof = new Proof(game, server, enemy, simGate, output, args.Contains("native-shape-preview"));
using var stop = new CancellationTokenSource();
var ticker = new Thread(() =>
{
    while (!stop.IsCancellationRequested) { lock (simGate) { proof.BeforeTick(); server.TickSim(); } Thread.Sleep(40); }
}) { IsBackground = true };
ticker.Start();
game.Components.Add(proof);
try { game.Run(); }
finally { stop.Cancel(); ticker.Join(); }
return proof.Passed ? 0 : 1;

sealed class Proof(Game1 game, Srv server, Allegiance.Bot.Bot enemy, object simGate, string output, bool nativeShape) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    // name, flares expected on screen, sparks expected
    private static readonly (string Name, bool Flare, bool Spark)[] Scenes =
        [("missile", true, false), ("leak", true, true), ("own-chase", true, false), ("own-cockpit", false, false), ("station", false, false)];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<object> _receipts = [];
    private int _scene, _phase, _maxFlares, _maxSparks;
    private double _phaseAt, _hitAt;
    private Ship? _pilot, _victim;
    private Station? _station;
    private SimVec _hitPoint;
    private float _travel, _stationShield = 1f;
    private bool _ok = true, _saved, _before, _onShip = true;
    public bool Passed { get; private set; }
    private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
    private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
    private double Now => _watch.Elapsed.TotalSeconds;
    private string Scene => Scenes[_scene].Name;
    private void Next(int phase) { _phase = phase; _phaseAt = Now; }

    /// <summary>Keep the target flying steadily, so that a flare left behind would show.</summary>
    public void BeforeTick() { if (_victim is { Dead: false } v) v.Velocity = new SimVec(90f, 0f, 0f); }

    public override void Update(GameTime gameTime)
    {
        if (Now > 100) throw new TimeoutException($"NG2 proof timed out in scene {Scene}, phase {_phase}.");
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
            lock (simGate)
            {
                _pilot = server.Missions[0].GetShip(id)!;
                server.ShipSpawner = (core, mission, shipId) =>
                {
                    var ship = new Ship(shipId, _pilot.HullType, _pilot.Position + new SimVec(-250f, 60f, -250f), SimVec.Zero, Orientation.Identity)
                        { SideId = mission.Sides[1].Id };
                    mission.PlaceShip(ship, _pilot.Sector!);
                    return (ship, _pilot.Sector!);
                };
            }
            enemy.Connect(server.BoundPort, "ng2_enemy");
            enemy.SendLogonRequest(new Allegiance.Core.Wire.LogonRequest
            {
                CharacterName = "ng2_enemy", ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
                FedsrvVer = Allegiance.Core.Wire.LogonRequest.MsgVer, Time = 1u, DwCookie = uint.MaxValue, CrcFileList = -1,
                SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0, SteamID = 99500000000000000ul, DrmHash = "ng2",
            });
            Next(1);
        }
        if (_phase == 1)
        {
            if (enemy.ShipAssignment is not { } seat) return;
            lock (simGate) _victim = server.Missions[0].GetShip(seat.Ship.ShipId);
            if (_victim is null || !Get<Dictionary<short, Allegiance.ClientCore.MonoGame.Flight.PredictedPose>>("_poses").ContainsKey(_victim.Id)) return;
            Next(2);
        }
        if (_phase == 2 && Now - _phaseAt > 1.5)      // the scene is on screen and the last one has faded
        {
            _maxFlares = _maxSparks = 0; _saved = _before = false; _onShip = true;
            if (nativeShape && _scene == 0) PreviewNativeShape();
            lock (simGate) Fire();
            _hitAt = Now;
            Next(3);
        }
        Aim();
    }

    private void PreviewNativeShape()
    {
        var hull = _victim!.HullType;
        short hullId = Get<ConnectionSession>("_session").World.Ships[_victim.Id].HullId;
        var (ellipse, mesh) = ((SimVec, float))typeof(Game1).GetMethod("ResolveShieldEllipse", Hidden)!
            .Invoke(game, [hullId, 0.5f * hull.Length])!;
        float radius = 0.5f * hull.Length;
        Get<Dictionary<short, (SimVec, float)>>("_shieldEllipseById")[hullId] = (ellipse * (radius / mesh), radius);
        var renderer = Get<ShieldFlareRenderer>("_shieldFlareRenderer");
        var cap = (float[])typeof(ShieldFlareRenderer).GetField("_capPositions", Hidden)!.GetValue(renderer)!;
        for (int z = 2; z < cap.Length; z += 3) cap[z] = -cap[z];
    }

    private void Aim()
    {
        var poses = Get<Dictionary<short, Allegiance.ClientCore.MonoGame.Flight.PredictedPose>>("_poses");
        if (Scene is "own-chase" or "own-cockpit")
        {
            Set("_freeCamActive", false);
            Set("_cameraMode", Scene == "own-cockpit" ? CameraMode.Cockpit : CameraMode.Chase);
            return;
        }
        SimVec at; float distance;
        if (Scene == "station")
        {
            _station ??= _pilot!.Sector!.StationRuntimes.First();
            (at, distance) = (_station.Center, _station.Radius * 3f);
        }
        else if (_victim is not null && poses.TryGetValue(_victim.Id, out var pose)) (at, distance) = (pose.Position, 1.6f * _victim.HullType.Length);
        else return;
        var target = new Vector3(at.X, at.Y, at.Z);
        var eye = target + Vector3.Normalize(new Vector3(.35f, .3f, 1f)) * distance;
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        var forward = Vector3.Normalize(target - eye);
        camera.Yaw = MathF.Atan2(forward.X, forward.Z); camera.Pitch = MathF.Asin(forward.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
    }

    private void Fire()
    {
        var core = _pilot!.Mission!.Core; var sector = _pilot.Sector!;
        if (Scene == "station")
        {
            _station!.ReceiveDamage(core.ProjectileTypes.Values.First(p => p.Power > 0f && core.Constants.DamageConstants[p.DamageType & 0x1f][_station!.Type.DefenseTypeShield] > 0f).DamageType, 20f, sector.LastUpdate,
                _station.Center, _station.Center + new SimVec(0f, 0f, _station.Radius), _victim);
            _stationShield = _station.ShieldFraction;   // read now: a station shield soon recharges
            return;
        }
        var struck = Scene.StartsWith("own") ? _pilot : _victim!;
        var shooter = Scene.StartsWith("own") ? _victim! : _pilot;
        var shield = core.PartTypes.Values.First(p => p.EquipmentType == EquipmentType.Shield && ((DataPartTypeIGC.Shield)p.Type).MaxStrength > 0f);
        var shieldType = (DataPartTypeIGC.Shield)shield.Type;
        if (struck.ShieldFraction == 0f) struck.MountPart(shield, 1, 0, 255);
        float Raw(byte type, float fraction) => fraction * shieldType.MaxStrength / core.Constants.DamageConstants[type & 0x1f][shieldType.DefenseType];
        bool Hurts(byte type) => core.Constants.DamageConstants[type & 0x1f][shieldType.DefenseType] > 0f;
        // Both come from the camera's side of the ship, with the ship's own velocity added.
        var from = SimVec.Zero + new SimVec(0.35f, 0.3f, 1f).Normalize();
        float reach = 0.5f * struck.HullType.Length + 25f;
        struck.SetShieldFraction(Scene == "leak" ? 0.3f : 1f);
        _hitPoint = struck.Position;
        if (Scene == "leak")
        {
            var gun = core.ProjectileTypes.Values.First(p => p.BlastPower == 0f && p.Power > 0f && Hurts(p.DamageType));
            var shot = new Projectile(9101, sector, gun with { Power = Raw(gun.DamageType, 0.4f), Lifespan = 5f },
                struck.Position + from * reach, struck.Velocity - from * 200f, -from, sector.LastUpdate, shooter);
            sector.Add(shot); struck.Mission!.Site.ProjectileCreatedEvent(shot);
            return;
        }
        var type = core.MissileTypes.Values.First(m => m.Power > 0f && !m.HasWarpBombCapability && Hurts(m.DamageType));
        var missile = new Missile((short)(9200 + _scene), sector, type with { Power = Raw(type.DamageType, 0.2f), BlastPower = 0f, Lifespan = 5f, ReadyTime = 0f },
            struck.Position + from * reach, struck.Velocity - from * 200f, -from, sector.LastUpdate, shooter);
        sector.Add(missile); struck.Mission!.Site.MissileCreatedEvent(missile);
    }

    public override void Draw(GameTime gameTime)
    {
        if (_phase != 3) return;
        var flares = Get<List<ShieldFlareView>>("_drawShieldFlares");
        var (name, wantFlare, wantSpark) = Scenes[_scene];
        _maxFlares = Math.Max(_maxFlares, flares.Count);
        _maxSparks = Math.Max(_maxSparks, Get<List<HullHitSparkView>>("_drawHullHitViews").Count);
        foreach (var flare in flares)
        {
            var poses = Get<Dictionary<short, Allegiance.ClientCore.MonoGame.Flight.PredictedPose>>("_poses");
            var pose = poses[name.StartsWith("own") ? _pilot!.Id : _victim!.Id];
            _onShip &= (flare.Center - pose.Position).Length() < 0.01f;
            _travel = (flare.Center - _hitPoint).Length();
        }
        if (!_before && wantFlare && flares.Count == 0) { Save($"{name}-before"); _before = true; }
        bool moment = wantFlare ? flares.Count > 0 && flares[0].RemainingFrac < 0.95f : Now - _hitAt > 0.5;
        if (!_saved && moment) { Save(name); _saved = true; }
        if (Now - _hitAt < 2.5) return;
        float shield = name == "station" ? _stationShield : (name.StartsWith("own") ? _pilot! : _victim!).ShieldFraction;
        bool ok = _saved && _onShip && _maxFlares == (wantFlare ? 1 : 0) && (_maxSparks > 0) == wantSpark && shield < 1f;
        _ok &= ok;
        _receipts.Add(new { scene = name, ok, flares = _maxFlares, sparkBits = _maxSparks, onShip = _onShip,
            carriedUnits = wantFlare ? _travel : 0f, shieldAfter = shield });
        Console.WriteLine($"NG2_{name.ToUpperInvariant()} {JsonSerializer.Serialize(_receipts[^1])}");
        if (++_scene < Scenes.Length) { Next(2); return; }
        _scene--;
        Passed = _ok;
        File.WriteAllText(Path.Combine(output, "proof.json"),
            JsonSerializer.Serialize(new { passed = Passed, receipts = _receipts }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"NG2_PROOF_{(Passed ? "PASS" : "FAIL")}");
        game.Exit();
    }

    private void Save(string scene)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height]; gd.GetBackBufferData(pixels);
        Write(scene, pixels, width, height);
        if (scene.StartsWith("own") || scene == "station") return;
        // The flare is small: also keep the middle of the picture, enlarged without smoothing.
        const int cropWidth = 200, cropHeight = 120, zoom = 4;
        var crop = new Color[cropWidth * cropHeight * zoom * zoom];
        for (int i = 0; i < crop.Length; i++)
            crop[i] = pixels[((height - cropHeight) / 2 + i / (cropWidth * zoom) / zoom) * width
                + (width - cropWidth) / 2 + i % (cropWidth * zoom) / zoom];
        Write(scene + "-zoom", crop, cropWidth * zoom, cropHeight * zoom);
    }

    private void Write(string name, Color[] pixels, int width, int height)
    {
        using var texture = new Texture2D(game.GraphicsDevice, width, height); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, $"{name}.png"));
        texture.SaveAsPng(file, width, height);
    }
}
