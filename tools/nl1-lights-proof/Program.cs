using System.Globalization;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Srv = Allegiance.Server.Server;

// NL1 — the lights of ships, probes and stations in the real Game1 flight window, on a frozen skirmish server (the
// fx4-shot-proof harness).
//
//   nl1-lights-proof <out-dir> [WxH] [key=value ...]
//     looks=classic,a,b       which looks, in this order
//     shots=ship:123:6:35,... ship, probe or station : type : distance in radii : turn in degrees (0 = nose to the camera) : pitch,
//                             or a named scene: close (the 4K close-up), fight (a busy fight, with hud=), smoke:0.4 (a probe with
//                             this much hull), yard:3 (eight stations at 3 radii), missiles:30:0 and pickups:30:0 (16 kinds at 30 m,
//                             from the first on), crowd:300 (that many ships in view), cockpit,
//                             tour:3:1.5:3:18 (three laps past all ships and stations of factions 3 and 18, 1.5 s a group;
//                             ALLEGIANCE_HD_TEXTURE_MIB sets the texture memory)
//     time=0.1                seconds since the lights began to rise; native's peak is at 0.1
//     clip=pass               a film of each look: a slow pass along the ships       seconds=6 fps=30
//                             @0.3 at the end of a shot is its own time
//     looks=today,...  today=DIR   the pictures an older build of this tool saved with single=on
//     from=DIR                     every other picture from DIR as well: only puts the sheet together
//     sheet=name tile=480x270 crop=W|auto columns=N        single=on: every picture as a PNG
//     sky=black|native|hd|procedural   globe=1..9 (5 is dark red, 6 blue)   hud=off|classic|modern|own (own: what the look key makes of it)   ships=classic|remodelled (needs ALLEGIANCE_REMODEL_PACK_PATH)   detail=Low|Medium|High   bloom=on|off
//     panel=2                 the settings page (Ctrl+F6) at the texture memory row, two steps from automatic
//     switch=on               press the look key (Alt+L) between two looks: looks=a,b,a shows new, original, new
//     resources=on            what is on the graphics card at the end
//     times=on                frame times of each shot, over 240 frames
//     measure=on              the light the lamps add to the picture, summed over a period
//
//   nl1-lights-proof table [dir of remodels as .mdl]   every type's lights, and how far each is from the hull
//   nl1-lights-proof perf                              classic, A and B with 50, 400 and 1,500 lights: see Perf.cs
//   nl1-lights-proof check                             the rules of the looks on a graphics device: see Check.cs
//
// Films need NL1_FFMPEG=<path of an ffmpeg with libx264>. Run from the repository root under xvfb-run.
if (args is ["table", ..]) return Table.Run(args);
#if !BASE
if (args is ["perf", ..]) return Perf.RunAll();
if (args is ["check", ..]) return Check.RunAll();
#endif
string Option(string key, string otherwise) =>
    args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
string output = Path.GetFullPath(args[0]);
var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x')) ?? "1920x1080").Split('x').Select(int.Parse).ToArray();
Directory.CreateDirectory(output);
string work = Directory.CreateTempSubdirectory("nl1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
if (Option("ships", "classic") == "remodelled") File.WriteAllText(Path.Combine(work, "player.json"), """{"ShipLook":"remodelled"}""");
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "NL1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
// SDL's offscreen driver keeps the size a window was made with, and MonoGame first makes every window at its default size (as sk1-sky-proof).
if (Environment.GetEnvironmentVariable("SDL_VIDEODRIVER") == "offscreen") (FirstSize.Width(null!), FirstSize.Height(null!)) = (size[0], size[1]);
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "NL1 proof",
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
