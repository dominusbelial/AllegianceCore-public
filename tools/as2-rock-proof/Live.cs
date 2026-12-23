// AS2 — the "live" mode: a match on a loopback server, where the art streams in through the sector warm-up.
using System.Diagnostics;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Srv = Allegiance.Server.Server;

internal static partial class Program
{
    private static void Live(string work, string[] args)
    {
        Directory.CreateDirectory(args[1]);
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(new Allegiance.Server.ServerConfig
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
            Games = [new Allegiance.Server.GameConfig { Name = "AS2 rock proof", Map = "m2scatter.igc", Teams = 2,
                CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }]
        });
        server.Missions[0].Stage = MissionStage.Started;
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(20); } });
        ticker.Start();
        try
        {
            string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
            _game = new Game1(new Game1.LaunchOptions
            {
                DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "AS2 pilot",
                LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = 1024, WindowHeight = 600,
                VisualsOverride = "asteroids.remodel=" + (args[2] == "on" ? "on" : "off"),
                AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" }
            });
            _game.Content.RootDirectory = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
            var clock = Stopwatch.StartNew();
            var pumps = new List<double>(); var frames = new List<double>();
            string last = ""; double flyingAt = 0, doneAt = 0;
            while (clock.Elapsed.TotalSeconds < 60 && (flyingAt == 0 || clock.Elapsed.TotalSeconds < flyingAt + 15))
            {
                long start = Stopwatch.GetTimestamp();
                _game.RunOneFrame();
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (Info("_nativeAsteroidRenderer").GetValue(_game) is not NativeAsteroidRenderer { Remodel: { } rocks }) continue;
                typeof(Game1).GetMethod("DismissBriefing", Hidden)!.Invoke(_game, null);
                bool flying = Get<object>("_state").ToString() == "Flying" && !Get<bool>("_dockedActive");
                if (flying && flyingAt == 0) flyingAt = clock.Elapsed.TotalSeconds;
                if (args[2] == "flight" && flying && clock.Elapsed.TotalSeconds > flyingAt + 3) Turn(true);
                if (rocks.Loading > 0)
                {
                    frames.Add(ms);
                    pumps.Add(((HdUploadScheduler)typeof(HdMaterialRenderer).GetField("_uploads", Hidden)!.GetValue(Get<HdMaterialRenderer>("_hdMaterials"))!).LastFrameMs);
                }
                else if (doneAt == 0 && rocks.Loaded.Rocks > 0) doneAt = clock.Elapsed.TotalSeconds;
                string now = $"{(flying ? "flying" : "before launch")}: {rocks.Loaded.Rocks} rocks ready, {rocks.Loading} loading";
                if (now != last) Console.WriteLine($"AS2_LIVE {clock.Elapsed.TotalSeconds:0.0} s {last = now}");
            }
            Save(Path.Combine(args[1], $"live-{args[2]}.png"), Grab(), Size.X);
            pumps.Sort(); frames.Sort();
            string Worst(List<double> list) => list.Count == 0 ? "-" : $"median {list[list.Count / 2]:0.0}, p95 {list[list.Count * 95 / 100]:0.0}, worst {list[^1]:0.0} ms";
            Console.WriteLine($"AS2_LIVE_DONE flag={args[2]} flying at {flyingAt:0.0} s, rocks complete at {doneAt:0.0} s; {pumps.Count} frames while loading: upload work {Worst(pumps)}; whole frame {Worst(frames)}; "
                + $"meshes {Meshes()}; models in sector: {string.Join(' ', Get<System.Collections.IEnumerable>("_drawRookDepth").Cast<System.Runtime.CompilerServices.ITuple>().Select(r => r[4]).Distinct().Order())}");
        }
        finally { stop.Cancel(); ticker.Join(); }
    }
}
