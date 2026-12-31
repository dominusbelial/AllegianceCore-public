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
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using Srv = Allegiance.Server.Server;

// BB2 — the shock ring in the real Game1 flight window: a level fighter and a base, drawn, then destroyed by the server's
// own message run, seen from above, from the side and from 45 degrees. Same frozen-server harness as bb1-facing-proof.
// This file uses only types that predate BB2, so it also builds against an older tree for the "before" pictures.
// Usage: bb2-shock-ring-proof <output-directory> native|enhanced [width height]
//          Prints, per picture, how many pixels are lit and the box they fill.
//        bb2-shock-ring-proof match [seconds] [bots per side] [economy]
//          Plays a bot match and counts where the ring axes of every blast each client saw came from.
if (args[0] == "match")
{
    MatchCount.Run(args.Length > 1 ? int.Parse(args[1]) : 120, args.Length > 2 ? int.Parse(args[2]) : 10, args.Contains("economy"));
    return;
}
string output = Path.GetFullPath(args[0]);
bool native = args[1] == "native";
int width = args.Length > 2 ? int.Parse(args[2]) : 1920, height = args.Length > 3 ? int.Parse(args[3]) : 1080;
Directory.CreateDirectory(output);
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "BB2 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "BB2 proof",
    WindowWidth = width, WindowHeight = height, OwnShipPrediction = false,
    EffectsRequested = native ? EffectsQuality.Native : EffectsQuality.Enhanced, EffectsDetail = EffectsDetail.Medium,
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var scenes = new[] { "fighter", "station" }.SelectMany(o => new[] { (o, "above"), (o, "side"), (o, "45") }).ToArray();
game.Components.Add(new Proof(game, server.Missions[0].Core, output, native ? "native" : "enhanced", scenes,
    () => { stop.Cancel(); ticker.Join(); }));
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); }

sealed class Proof(Game1 game, StaticCore core, string output, string tier, (string Object, string From)[] scenes, Action freeze)
    : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const short Victim = 21000, Base = 22000;
    private static readonly Vector3 Origin = new(0, 6000, 0);
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private bool _frozen, _drawn, _dead;
    private int _scene, _frames;
    private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
    private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
    /// <summary>The game's own switch: it also loads what the sky needs.</summary>
    private void Sky(string tier) => typeof(Game1).GetMethod("SelectSkyTier", Hidden)!.Invoke(game, [tier]);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>A level body turned 30 degrees: its plane is the horizontal one.</summary>
    private static Orientation Attitude()
    {
        var o = new Orientation();
        o.Set(new SimVec(-0.5f, 0, -0.8660254f), new SimVec(0, 1, 0));
        return o;
    }

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > 100) throw new TimeoutException($"BB2 proof timed out at scene {_scene}");
        if (Get<object>("_state").ToString() != "Flying") return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            if (!_frozen) { freeze(); _frozen = true; }
            var (what, from) = scenes[_scene];
            Aim(own, what, from);
            if (!_drawn) { Place(world, own, what); if (_frames >= 6) { Destroy(world, own, what); _drawn = _dead = true; _frames = 0; } }
            // The same instant of every blast: the ring is 0.7 of its full size and half as bright.
            long now = Environment.TickCount64;
            foreach (var e in world.Explosions) e.ReceivedLocalMs = now - 700;
        }
    }

    private void Place(ClientWorld world, ShipEntity own, string what)
    {
        if (what == "station")
        {
            short type = core.StationTypes.Keys.Min();
            world.Apply(new ExportStation { Station = new DataStationIGC([Origin.X, Origin.Y, Origin.Z], [0, 1, 0], [-0.5f, 0, -0.8660254f],
                new float[4], own.SectorId, 1, Base, type, 240, 240, "BB2 base") });
            return;
        }
        var hull = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter) && !h.HasCapability(DataHullTypeIGC.HabmLifepod));
        world.Apply(new ExportShip { ShipId = Victim, HullId = hull.HullId, SideId = 1 });
        world.Apply(new HeavyShipsUpdate { TimeReference = own.Latest!.Time, PositionReference = S(Origin),
            HeavyShipEntries = [HeavyShipUpdateEntry.From(own.Latest.Time, S(Origin), new Ship(Victim, hull, S(Origin), SimVec.Zero, Attitude()), own.Latest.Time)] });
    }

    private static void Destroy(ClientWorld world, ShipEntity own, string what)
    {
        var blast = new ExplosionEvent { Type = what == "station" ? ExplosionType.SmallStation : ExplosionType.SmallShip,
            ClusterId = own.SectorId, Position = S(Origin), Velocity = SimVec.Zero, Scale = 35 };
        if (what == "station") world.Apply(new StationDestroyed { StationId = Base, Launcher = -1 });
        else world.Apply(new KillShip { ShipId = Victim, BDeathCredit = true, IdCredit = -1 });
        world.Apply(blast);
        if (what != "station") world.Apply(new ShipDelete { ShipId = Victim, Sdr = ShipDelete.SdrKilled });
    }

    private void Aim(ShipEntity own, string what, string from)
    {
        Set("_briefingDismissed", true); Set("_hideHud", true); Sky("black");
        Get<VisualOptions>("_visuals").SetToggle(VisualFlags.SubtleDustKey, false);
        float pitch = from switch { "above" => -MathHelper.PiOver2 + 0.02f, "side" => 0f, _ => -MathHelper.PiOver4 };
        float distance = what == "station" ? 1500 : 130;
        var forward = new Vector3(0, MathF.Sin(pitch), -MathF.Cos(pitch));
        var eye = Origin - forward * distance;
        // The pilot's own ship waits behind the camera.
        var hidden = new Ship(own.ShipId, core.HullTypes[own.HullId], S(eye - forward * 2000), SimVec.Zero, Orientation.Identity);
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(own, ServerShipUpdate.FromModel(own.ShipId, hidden, own.Latest!.Time));
        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye; camera.Yaw = MathF.PI; camera.Pitch = pitch;
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
    }

    public override void Draw(GameTime gameTime)
    {
        if (!_frozen) return;
        ++_frames;
        if (!_dead || _frames < 8) return;
        var (what, from) = scenes[_scene];
        Save($"{tier}-{what}-{from}");
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate) session.World.PruneExpiredExplosions(Environment.TickCount64 + 600_000);
        _drawn = _dead = false; _frames = 0;
        if (++_scene == scenes.Length) { _scene--; Console.WriteLine("BB2_PROOF_DONE"); game.Exit(); }
    }

    private void Save(string name)
    {
        var gd = game.GraphicsDevice;
        int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height]; gd.GetBackBufferData(pixels);
        int lit = 0, x0 = width, x1 = -1, y0 = height, y1 = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i].A = 255;
            if (pixels[i].R + pixels[i].G + pixels[i].B <= 45) continue;
            lit++; int x = i % width, y = i / width;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        }
        Console.WriteLine($"[bb2] {name} {width}x{height}: lit={lit} box={x1 - x0 + 1}x{y1 - y0 + 1}");
        using var texture = new Texture2D(gd, width, height); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, $"{name}-{width}.png"));
        texture.SaveAsPng(file, width, height);
    }
}
