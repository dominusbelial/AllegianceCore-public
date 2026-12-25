using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

// DS1 — damage and missile smoke in the real Game1 flight window, on a frozen skirmish server (the bp1-booster-proof harness).
//
//   ds1-smoke-proof <out-dir> [WxH] [key=value ...]      one .png for each scene, <fx>-<scene>.png
//     scenes=ship:50:near          a Ga'Taraan fighter at that percentage of hull; near, far, or a distance in ship radii
//            station:40:near       a damaged garrison
//            missile:36+32+42:far  missiles of these types side by side
//            incoming:36:120       a missile that comes at the camera, that many units away
//            cockpit:20, chase:20  the own damaged ship, an enemy ahead
//     clip=chase seconds=6         a film: a damaged fighter, chased by a missile
//     fx=native|enhanced|volumetric   sky=black|native|procedural   speed=110   fps=60
//     clean=on                     every scene also without smoke, and what the smoke does to the picture
//
//   ds1-smoke-proof sheet <file.jpg> <columns> <WxH> [crop=W] <label=file.png>...
//   ds1-smoke-proof table [core.igc]   every missile type: exhaust frames and size
//   ds1-smoke-proof density            native's and our number of puffs at 30, 60 and 144 frames a second, and how full the pools get
//   ds1-smoke-proof perf               the cost on this machine's card: see Perf.cs
//
// Films need DS1_FFMPEG=<path of an ffmpeg with libx264>. Run from the repository root under xvfb-run.
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) try { Directory.CreateSymbolicLink(localContent, content); } catch (IOException) when (Directory.Exists(localContent)) { }
if (args is ["table", ..]) return Table.Run(args);
if (args is ["sheet", ..]) return Sheet.Run(args);
#if !DS1_BEFORE   // the same pictures from the code before DS1, which has none of this
if (args is ["density", ..]) return Density.Run();
if (args is ["perf", ..]) return Perf.Run(args);
#endif
string Option(string key, string otherwise) =>
    args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
string output = Path.GetFullPath(args[0]);
var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x')) ?? "1280x720").Split('x').Select(int.Parse).ToArray();
Directory.CreateDirectory(output);
string work = Directory.CreateTempSubdirectory("ds1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "DS1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
string fx = Option("fx", "volumetric");
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "DS1 proof",
    WindowWidth = size[0], WindowHeight = size[1], OwnShipPrediction = false, SkyTier = Option("sky", "native"), SkyTierGiven = true,
    EffectsDetail = EffectsDetail.Medium, EffectsRequested = Enum.Parse<EffectsQuality>(fx, true),
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var proof = new Proof(game, server.Missions[0].Core, output, fx.ToLowerInvariant(), Option, () => { stop.Cancel(); ticker.Join(); });
game.Components.Add(proof);
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }
return proof.Done ? 0 : 1;
