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
// Usage: ng2-shield-flares-proof <output-directory> [shape-fighter | shape-capital | pixels | survey]
// Without a mode: the NG2 scenes. The NG2B shape modes fly one missile in from the left, one from
// the right (as seen on screen) and one from the side facing away from the camera (NG2C) at a
// fighter or at a capital ship. The NG2C modes pixels and survey need no server (Pixels.cs).
// FX3: "looks <output-directory> ..." films the looks of visuals.shieldHits.look (LookStage.cs).
if (args.Length > 1 && args[0] == "looks") return LookStage.Run("shield", args[1..]);
// "looks-check" checks both new looks on a graphics device (LooksCheck.cs); FX3EffectLookTests runs it.
if (args.Length > 0 && args[0] == "looks-check") { using var check = new LooksCheck(); check.Run(); return check.Passed ? 0 : 1; }
string output = Path.GetFullPath(args.Length > 0 ? args[0] : ".scratch/ng2");
Directory.CreateDirectory(output);
string mode = args.Length > 1 ? args[1] : "";
if (mode is "pixels" or "survey")
{
    using var pixels = new FlarePixels(mode, output);
    pixels.Run();
    return pixels.Passed ? 0 : 1;
}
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
if (mode is not ("" or "shape-fighter" or "shape-capital")) throw new ArgumentException($"Unknown mode '{mode}'.");
using var enemy = new Allegiance.Bot.Bot();
var proof = new Proof(game, server, enemy, simGate, output, mode);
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

sealed class Proof(Game1 game, Srv server, Allegiance.Bot.Bot enemy, object simGate, string output, string mode) : DrawableGameComponent(game)
{
    private const string CapitalHull = "Destroyer";
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    // name, flares expected on screen, sparks expected
    private readonly (string Name, bool Flare, bool Spark)[] Scenes = mode.StartsWith("shape")
        ? [("left", true, false), ("right", true, false), ("far", true, false)]
        : [("missile", true, false), ("leak", true, true), ("own-chase", true, false), ("own-cockpit", false, false), ("station", false, false)];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<object> _receipts = [];
    private int _scene, _phase, _maxFlares, _maxSparks;
    private double _phaseAt, _hitAt;
    private Ship? _pilot, _victim;
    private Station? _station;
    private SimVec _hitPoint;
    private float _travel, _stationShield = 1f;
    private bool _ok = true, _saved, _before, _onShip = true;
    private Color[]? _beforePixels;
    private object? _light;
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
                    var hull = mode == "shape-capital"
                        ? core.HullTypes.Values.First(h => h.Name.Trim() == CapitalHull) : _pilot.HullType;
                    var ship = new Ship(shipId, hull, _pilot.Position + new SimVec(-250f, 60f, -250f), SimVec.Zero, Orientation.Identity)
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
            lock (simGate) Fire();
            _hitAt = Now;
            Next(3);
        }
        Aim();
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
        // From the camera's side of the ship, or from the left or right of the screen (the camera
        // looks roughly along -Z), with the ship's own velocity added.
        var from = Scene switch
        {
            "left" => new SimVec(-1f, 0f, 0f),
            "right" => new SimVec(1f, 0f, 0f),
            "far" => new SimVec(-0.35f, -0.3f, -1f).Normalize(),
            _ => new SimVec(0.35f, 0.3f, 1f).Normalize(),
        };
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
        if (!_before && wantFlare && flares.Count == 0) { _beforePixels = Save($"{name}-before"); _before = true; }
        bool moment = wantFlare ? flares.Count > 0 && flares[0].RemainingFrac < 0.95f : Now - _hitAt > 0.5;
        if (!_saved && moment) { _light = Added(Save(name), flares); _saved = true; }
        if (Now - _hitAt < 2.5) return;
        float shield = name == "station" ? _stationShield : (name.StartsWith("own") ? _pilot! : _victim!).ShieldFraction;
        bool ok = _saved && _onShip && _maxFlares == (wantFlare ? 1 : 0) && (_maxSparks > 0) == wantSpark && shield < 1f;
        _ok &= ok;
        _receipts.Add(new { scene = name, ok, hull = _victim!.HullType.ModelName.Trim(), flares = _maxFlares, sparkBits = _maxSparks, onShip = _onShip,
            carriedUnits = wantFlare ? _travel : 0f, shieldAfter = shield, light = _light });
        Console.WriteLine($"NG2_{name.ToUpperInvariant()} {JsonSerializer.Serialize(_receipts[^1])}");
        if (++_scene < Scenes.Length) { Next(2); return; }
        _scene--;
        Passed = _ok;
        File.WriteAllText(Path.Combine(output, "proof.json"),
            JsonSerializer.Serialize(new { passed = Passed, receipts = _receipts }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"NG2_PROOF_{(Passed ? "PASS" : "FAIL")}");
        game.Exit();
    }

    /// <summary>Light added around the ship since the picture taken just before the hit (0-255, mean of
    /// red, green and blue; the mean is over the pixels at least 4 brighter).</summary>
    private object? Added(Color[] after, List<ShieldFlareView> flares)
    {
        if (_beforePixels is not { } before || flares.Count == 0) return null;
        int width = GraphicsDevice.PresentationParameters.BackBufferWidth, height = after.Length / width;
        int peak = 0, count = 0; long sum = 0;
        for (int y = (height - 240) / 2; y < (height + 240) / 2; y++)
            for (int x = (width - 400) / 2; x < (width + 400) / 2; x++)
            {
                Color a = after[y * width + x], b = before[y * width + x];
                int added = (a.R + a.G + a.B - b.R - b.G - b.B) / 3;
                if (added < 4) continue;
                peak = Math.Max(peak, added); sum += added; count++;
            }
        return new { remaining = flares[0].RemainingFrac, peak, mean = count == 0 ? 0 : (double)sum / count, pixels = count };
    }

    private Color[] Save(string scene)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height]; gd.GetBackBufferData(pixels);
        Write(scene, pixels, width, height);
        if (scene.StartsWith("own") || scene == "station") return pixels;
        // The flare is small: also keep the middle of the picture, enlarged without smoothing.
        // The shape scenes keep the whole ship in the crop.
        bool shape = mode.StartsWith("shape");
        int cropWidth = shape ? 400 : 200, cropHeight = shape ? 240 : 120, zoom = shape ? 2 : 4;
        var crop = new Color[cropWidth * cropHeight * zoom * zoom];
        for (int i = 0; i < crop.Length; i++)
            crop[i] = pixels[((height - cropHeight) / 2 + i / (cropWidth * zoom) / zoom) * width
                + (width - cropWidth) / 2 + i % (cropWidth * zoom) / zoom];
        Write(scene + "-zoom", crop, cropWidth * zoom, cropHeight * zoom);
        return pixels;
    }

    private void Write(string name, Color[] pixels, int width, int height)
    {
        using var texture = new Texture2D(game.GraphicsDevice, width, height); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, $"{name}.png"));
        texture.SaveAsPng(file, width, height);
    }
}
