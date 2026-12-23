using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Srv = Allegiance.Server.Server;

/// <summary>
/// The real client window: buy the lab fighter (hull 515, civilization 150), hold and release the real fire key,
/// and count the Lance rounds the server sends. ALLEGIANCE_ARTWORK_PATH must be an artwork folder that also holds
/// the prototype core (PCoreX.igc) and hull.
/// </summary>
static partial class Fire
{
    public static int Run(string output, (int W, int H) size, bool stock = false)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
        string local = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(new Allegiance.Server.ServerConfig
        {
            ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = stock ? "PCore001.igc" : "PCoreX.igc", Port = 0,
            Games = [new() { Name = "P1164 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [stock ? (short)1 : (short)150, 1], SideNames = ["Alpha", "Bravo"] }],
        });
        server.Missions[0].Stage = MissionStage.Started;
        using var game = new Game1(new Game1.LaunchOptions
        {
            DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "P1164 proof",
            WindowWidth = size.W, WindowHeight = size.H,
            AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = stock ? "" : "515" },
        });
        game.Content.RootDirectory = content;
        using var stop = new CancellationTokenSource();
        // Tick at real speed. A bare Sleep(50) falls behind, each ping then sets the client's clock back, and the
        // server ignores the ship updates until that time has passed.
        var ticker = new Thread(() =>
        {
            var clock = Stopwatch.StartNew();
            for (long tick = 1; !stop.IsCancellationRequested; tick++)
            {
                server.TickSim();
                Thread.Sleep((int)Math.Max(0, tick * 50 - clock.ElapsedMilliseconds));
            }
        });
        ticker.Start();
        IProof script = stock ? new Stock(game, output) : new Script(game, output);
        game.Components.Add((DrawableGameComponent)script);
        try { game.Run(); } finally { stop.Cancel(); ticker.Join(); }
        return script.Failed ? 1 : 0;
    }

    private interface IProof { bool Failed { get; } }

    /// <summary>One hold of the fire key, and how many rounds a ship with two Lances may send during it.</summary>
    private sealed record Step(string Name, bool Lance, string Skin, CameraMode Camera, int Least, int Most, int Clicks = 0);

    private sealed class Script(Game1 game, string output) : DrawableGameComponent(game), IProof
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const double Hold = 2.2, Step0 = 1.0;
        private static readonly Step[] Steps =
        [
            new("modern-chase", true, HudSkinIds.Modern, CameraMode.Chase, 2, 2),
            new("classic-chase", true, HudSkinIds.Classic, CameraMode.Chase, 2, 2),
            new("modern-cockpit", true, HudSkinIds.Modern, CameraMode.Cockpit, 2, 2),
            new("classic-cockpit", true, HudSkinIds.Classic, CameraMode.Cockpit, 2, 2),
            new("quick-clicks", true, HudSkinIds.Modern, CameraMode.Chase, 8, 8, Clicks: 4),
            new("flag-off", false, HudSkinIds.Modern, CameraMode.Chase, 6, 10),
        ];
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly HashSet<ProjectileEntity> _rounds = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<string> _saved = [];
        private int _step = -1, _mostBeams;
        private long _receivedBefore;
        private bool _firing;
        private int _clicked;
        private double _clickedAt;
        private double _begin;
        private double? _firstRound;
        public bool Failed { get; private set; }

        private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
        private void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
        private double Now => _watch.Elapsed.TotalSeconds;

        public override void Update(GameTime time)
        {
            if (Now > 110) { Console.WriteLine($"[p1164] FAIL timed out in step {_step}, state {Get<object>("_state")}"); Failed = true; game.Exit(); return; }
            if (Get<object>("_state").ToString() != "Flying") return;
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate)
            {
                var world = session.World;
                if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
                if (_step < 0)
                {
                    if (_begin == 0) { _begin = Now; Console.WriteLine($"[p1164] flying hull {own.HullId}, parts {string.Join(',', own.Loadout?.Select(p => p.PartId) ?? [])}"); }
                    if (Now - _begin < 4) return;
                    Next(world);
                }
                var step = Steps[_step];
                double t = Now - _begin;
                Set("_throttle", -1f);   // stay clear of the rocks
                object sim = Get<object>("_ownSim");
                bool firing = ((int)sim.GetType().GetProperty("StateM")!.GetValue(sim)! & ShipControlState.WeaponsMask) != 0;
                if (firing != _firing) Console.WriteLine($"[p1164]   fire button {(firing ? "sent" : "off")} at {t:0.00}s");
                _firing = firing;
                double click = t - Step0;
                if (step.Clicks == 0) Press(click >= 0 && click < Hold);
                else
                {
                    // Each click lasts 50 ms and starts at another point of the 0.15 s update cycle.
                    if (_clicked < step.Clicks && click >= _clicked * .837) (_clicked, _clickedAt) = (_clicked + 1, Now);
                    Press(_clicked > 0 && Now - _clickedAt < .05);
                }
                foreach (var round in world.Projectiles)
                    if (round.ProjectileTypeId == 1010 && round.LauncherId == me && _rounds.Add(round))
                    {
                        _firstRound ??= Now;
                        Console.WriteLine($"[p1164]   round at {t:0.00}s, frame {time.ElapsedGameTime.TotalMilliseconds:0} ms");
                    }
                if (t < (step.Clicks > 0 ? 6 : Hold + 2.6)) return;
                // With the flag off the client draws its own echo and drops the server's copy, so count what arrived.
                int count = step.Lance ? _rounds.Count : (int)(world.Diag.TotalReceived - _receivedBefore);
                bool good = count >= step.Least && count <= step.Most;
                Console.WriteLine($"[p1164] {step.Name}: {(step.Clicks > 0 ? $"{step.Clicks} clicks of 50 ms" : $"key held {Hold}s")}, {count} Lance rounds from the server (expected {step.Least} to {step.Most}), most beams at once {_mostBeams}: {(good ? "ok" : "FAIL")}");
                Failed |= !good;
                if (_step + 1 == Steps.Length) { Console.WriteLine(Failed ? "P1164_FIRE_FAIL" : "P1164_FIRE_PASS"); game.Exit(); return; }
                Next(world);
            }
        }

        private void Next(ClientWorld world)
        {
            _receivedBefore = world.Diag.TotalReceived;
            var step = Steps[++_step];
            (_begin, _firstRound, _mostBeams) = (Now, null, 0);
            _rounds.Clear();
            Get<VisualOptions>("_visuals").SetToggle(VisualFlags.CrystalLanceKey, step.Lance);
            Get<HudSettings>("_hudSettings").Skin = step.Skin;
            Set("_cameraMode", step.Camera);
            Set("_briefingDismissed", true);
        }

        /// <summary>Hold the real fire binding: the same key list the window's own key events fill.</summary>
        public static void Press(bool down)
        {
            var keys = (List<Keys>)typeof(Keyboard).GetField("_keys", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var fire = KeyBindingStore.Instance.Map.BindingOf("FireWeapon").Key;
            keys.Remove(fire);
            if (down) keys.Add(fire);
        }

        public override void Draw(GameTime gameTime)
        {
            if (_step < 0) return;
            _mostBeams = Math.Max(_mostBeams, Get<FlightEffectPools>("_flightEffects").CrystalLance.Beams.Count);
            if (_firstRound is not { } first) return;
            double age = Now - first;
            foreach (var (name, from) in new[] { ("early", .05), ("late", .45), ("end", 1.03) })
                if (age >= from && age < from + .3 && _saved.Add($"{_step}-{name}")) Save($"{Steps[_step].Name}-{name}");
        }

        private void Save(string name)
        {
            var gd = game.GraphicsDevice;
            int width = gd.PresentationParameters.BackBufferWidth, height = gd.PresentationParameters.BackBufferHeight;
            var pixels = new Color[width * height];
            gd.GetBackBufferData(pixels);
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            using var texture = new Texture2D(gd, width, height);
            texture.SetData(pixels);
            using var file = File.Create(Path.Combine(output, $"{name}-{width}x{height}.png"));
            texture.SaveAsPng(file, width, height);
        }
    }
}
