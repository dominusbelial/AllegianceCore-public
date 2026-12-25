using System.Globalization;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.State;

// LV1 — a real launch in the real Game1 window: docked in the hangar, the doors open, the ship leaves, the launch view runs, the
// cockpit comes back. The server is in this process and stands still once the ship is out; the client flies its own ship as always.
//
//   lv1-launch-proof <out-dir> [WxH] look=off|classic|a|b [key=value ...]
//     station=<type id> hull=<hull id> civ=<id>     what to leave, with what
//     film=on             <name>.mp4, from the opening doors to 2 s after the player's view is back. Needs LV1_FFMPEG (with libx264)
//     at=0.2,1.5,...      <name>-<seconds>.png, seconds after the launch
//     path=on             <name>.csv: the camera in the frame of the launch, for a scene made elsewhere
//     fps=30 name=... home=cockpit|chase hud=modern|classic|off sky=native|procedural|black detail=Medium after=2 keys=Left:0.5-6+Space:1-2
//   lv1-launch-proof list                                          civilisations, stations with openings, hulls
//   lv1-launch-proof sheet <file.jpg> <columns> <WxH> <label=file.png>...
//
// Run from the repository root under xvfb-run. No bot plays; no profile is read or written.
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) try { Directory.CreateSymbolicLink(localContent, content); } catch (IOException) when (Directory.Exists(localContent)) { }
if (args is ["sheet", ..]) return Sheet.Run(args);
string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
if (args is ["list", ..])
{
    var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
    foreach (var c in core.Civilizations.OrderBy(c => c.Key)) Console.WriteLine($"civ {c.Key} {c.Value.Name}");
    foreach (var s in core.StationTypes.OrderBy(s => s.Key)) Console.WriteLine($"station {s.Key} {s.Value.Name} {s.Value.ModelName} radius {s.Value.Radius}");
    foreach (var h in core.HullTypes.OrderBy(h => h.Key)) Console.WriteLine($"hull {h.Key} {h.Value.Name} {h.Value.ModelName} length {h.Value.Length} speed {h.Value.Speed}");
    return 0;
}
string Option(string key, string otherwise) =>
    args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
string output = Path.GetFullPath(args[0]);
var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x')) ?? "1280x720").Split('x').Select(int.Parse).ToArray();
Directory.CreateDirectory(output);
string work = Directory.CreateTempSubdirectory("lv1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
using var server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = art, StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "LV1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [short.Parse(Option("civ", "3")), 1], SideNames = ["Alpha", "Bravo"] }],
});
var mission = server.Missions[0];
if (Option("station", "") is { Length: > 0 } station)
    foreach (var s in mission.Sectors.SelectMany(s => s.StationRuntimes)) s.SetBaseStationType(mission.Core.StationTypes[short.Parse(station)]);
mission.Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "Pilot",
    WindowWidth = size[0], WindowHeight = size[1], SkyTier = Option("sky", "native"), SkyTierGiven = true,
    EffectsDetail = Enum.Parse<EffectsDetail>(Option("detail", "Medium"), true),
    VisualsOverride = VisualFlags.LaunchViewKey + "=" + Option("look", "classic"),
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var proof = new Proof(game, server, output, Option, () => { stop.Cancel(); ticker.Join(); });
game.Components.Add(proof);
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }
return proof.Done ? 0 : 1;
