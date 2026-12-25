using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Srv = Allegiance.Server.Server;

// FX4 — the shot looks in the real Game1 flight window, on a frozen skirmish server (the al1-aleph-proof harness).
//
//   fx4-shot-proof <out-dir> [WxH] [key=value ...]
//     looks=classic,a,b       which looks, in this order; today, cannon-a, cannon-b = shot look a with each look of the laser cannons (FX5)
//     shots=66:60:side,...    projectile type : distance : angle (side, 45, end = towards the camera, away, or degrees)
//                             : units along the shot to look at (a cannon's model reaches from 0 to 250), or a named scene:
//                             gallery (every type of the core), fight (a busy fight), gun (the pilot's own guns, chase view), cockpit,
//                             chaff:distance:age[:ship] (CS1: a chaff alone, or with the fighter that dropped it)
//     clip=pass|duel          a film of each look: pass = a fighter fires past the camera, duel = two ships shoot at each other,
//                             capital = a cruiser's laser cannons (weapon=76), past the camera and at a station; also as a scene capital:seconds
//     seconds=6 fps=30 slow=1 slow=4 is a quarter of normal speed     strip=on: eight pictures instead of a film
//     sheet=name tile=480x270 crop=W (cut W pixels wide around the middle first)     rows=shot|look
//     beside=old=<dir>+new=<dir>   put pictures an earlier run saved with single=on into the sheet too (with columns=N); label=text names this run's
//     sky=black|native|hd|procedural   globe=1..9 (a procedural sky's colour: 5 is dark red, 6 blue)   hud=off|classic|modern   detail=Low|Medium|High   bloom=on|off   visuals=key=value+...
//     hit=0.35..1             the own ship was just hit: the light or red view of visuals.damageFlash.look (DF1), with hud=classic|modern
//     measure=on              the light a shot adds to the picture, its widest line and its brightest pixel
//     still=on                shots stand still in their first moment; prints a hash of each picture, to compare two builds
//
//   fx4-shot-proof table [core.igc]     every projectile type: kind, picture, size, speed, weapons, and the look it gets
//   fx4-shot-proof art <file.ppm>       every native shot picture on one sheet
//   fx4-shot-proof perf                 classic against each look with 50, 400 and 1,500 shots: see Perf.cs
//   fx4-shot-proof perf cannons         the laser cannons: classic, standard, a and b with 20 and 200 bolts (FX5)
//   fx4-shot-proof table models         the list, and the measured shape and skin of the laser cannon models (FX5)
//   fx4-shot-proof same                  a hash of every type in every look, to compare two builds: see Same.cs
//   fx4-shot-proof check                the rules of the looks on a graphics device (FX4ShotLookTests runs it): see Check.cs
//
// Films need FX4_FFMPEG=<path of an ffmpeg with libx264>. Run from the repository root under xvfb-run.
if (args is ["table", ..]) return Table.Run(args);
if (args is ["art", ..]) return Art.Run(args);
if (args is ["perf", ..]) return Perf.Run(args);
if (args is ["check", ..]) return Check.RunAll();
if (args is ["same", ..]) return Same.RunAll();
string Option(string key, string otherwise) =>
    args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
string output = Path.GetFullPath(args[0]);
var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x')) ?? "1920x1080").Split('x').Select(int.Parse).ToArray();
Directory.CreateDirectory(output);
string work = Directory.CreateTempSubdirectory("fx4-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "FX4 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "FX4 proof",
    WindowWidth = size[0], WindowHeight = size[1], OwnShipPrediction = false, SkyTier = Option("sky", "black"), SkyTierGiven = true,
    EffectsDetail = Enum.Parse<EffectsDetail>(Option("detail", "Medium"), true), Bloom = Option("bloom", "off") == "on",
    BloomOverride = Option("bloom", "off") == "on",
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
