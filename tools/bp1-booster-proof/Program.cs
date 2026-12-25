using System.Globalization;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Srv = Allegiance.Server.Server;

// BP1 — the booster looks in the real Game1 flight window, on a frozen skirmish server (the fx4-shot-proof harness).
//
//   bp1-booster-proof <out-dir> [WxH] [key=value ...]      one .png for each look and scene, <look>-<scene>.png
//     looks=standard,classic,a,b      which looks; none = the booster burns but its exhaust is not drawn
//     scenes=123:behind,123:side      hull id : view (behind, side, front, above, quarter, close) [: distance in ship radii]
//                                     turn-<view>: the same in a hard turn;  kick:<hull>:<seconds> after lighting;  end:<hull>:<seconds> after the button
//                                     chase:<hull>, cockpit:<hull>: the own ship boosts;  fight:<ships>;  cloak:<hull>
//     clip=hero hull=123 seconds=6    a film: the fighter lights its booster, turns hard, passes the camera and stops boosting
//     strip=on                        twelve pictures of the film instead       slow=4: a quarter of normal speed
//     fps=60 settle=1.7 speed=110     pictures per game second, seconds flown before a picture, speed of the ships
//     sky=black|native|procedural globe=1..9 (5 dark red, 6 blue)   hud=off|classic|modern   fx=native|enhanced|volumetric
//     still=on: a fixed seed, and a hash of each picture, to compare two builds
//     detail=Low|Medium|High   bloom=on|off   measure=on: the light the exhaust adds to each picture (start looks= with none)
//
//   bp1-booster-proof sheet <file.jpg> <columns> <WxH> [crop=W] <label=file.png>...
//   bp1-booster-proof table [frames]    every hull model: exhaust frames, nozzles, and the ports of looks A and B
//   bp1-booster-proof perf              the cost with 10, 100 and 200 boosting ships: see Perf.cs
//   bp1-booster-proof check             the rules of the looks on a graphics device: see Check.cs
//
// Films need BP1_FFMPEG=<path of an ffmpeg with libx264>. Run from the repository root under xvfb-run.
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) try { Directory.CreateSymbolicLink(localContent, content); } catch (IOException) when (Directory.Exists(localContent)) { }
if (args is ["table", ..]) return Table.Run(args);
if (args is ["sheet", ..]) return Sheet.Run(args);
if (args is ["perf", ..]) return Perf.Run(args);
if (args is ["check", ..]) return Check.RunAll();
string Option(string key, string otherwise) =>
    args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
string output = Path.GetFullPath(args[0]);
var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x')) ?? "1280x720").Split('x').Select(int.Parse).ToArray();
Directory.CreateDirectory(output);
string work = Directory.CreateTempSubdirectory("bp1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "BP1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "BP1 proof",
    WindowWidth = size[0], WindowHeight = size[1], OwnShipPrediction = false, SkyTier = Option("sky", "black"), SkyTierGiven = true,
    EffectsDetail = Enum.Parse<EffectsDetail>(Option("detail", "Medium"), true), Bloom = Option("bloom", "off") == "on",
    BloomOverride = Option("bloom", "off") == "on", EffectsRequested = Enum.Parse<EffectsQuality>(Option("fx", "volumetric"), true),
    VisualsOverride = Option("visuals", "").Replace('+', ','),
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var proof = new Proof(game, server.Missions[0].Core, output, Option, () => { stop.Cancel(); ticker.Join(); });
game.Components.Add(proof);
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }
return proof.Done ? 0 : 1;
