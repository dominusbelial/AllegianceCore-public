// MA027 — the cockpit interior in the real Game1 against a loopback server.
//
// The proof stops the world, draws the same frame with the interior off and on, and compares the two
// pixel by pixel. What belongs to a contact or the HUD is not guessed: it is the difference between the
// frame with it and the frame without it, both with the interior off.
//
//   ma027-cockpit-proof <output dir> [--sizes 800x480,1920x1080] [--skin classic|modern] [--shots] [--displays|--only-display]
//                       [--cost|--only-cost|--frame|--window|--visibility]
//
// --shots writes captures, --cost measures CPU time and allocation (--only-cost: nothing else), --frame writes
// one still frame per size and skin with the flag off and stops (see Frame.cs), --window
// lets the game run by itself in a real window of the first size and reads that back, --skin classic|modern limits the
// checks to one skin. --displays puts the MA028 display in every cabin the checks draw, --only-display runs the checks of the display itself (Display.cs);
// --visibility says how much of it can be seen in 200 views of the sector, with 20 ships about when --fight is given. --frame also takes --flags key=on,... Run it from the repository root.
using System.Collections;
using System.Diagnostics;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Srv = Allegiance.Server.Server;

string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/ma027");
int sizesAt = Array.IndexOf(args, "--sizes");
var sizes = (sizesAt >= 0 ? args[sizesAt + 1] : "800x480,1920x1080")
    .Split(',').Select(s => s.Split('x')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
// Nothing here reads or writes the player's own files.
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(output, "ma027-player.json"));
string settings = Path.Combine(output, "hud.json");
new HudSettings { Skin = HudSkinIds.Classic, ControlHintSeen = true }.Save(settings);
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", settings);
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "MA027 cockpit proof", Map = "m2scatter.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }]
});
server.Missions[0].Stage = MissionStage.Started;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() =>
{
    while (!stop.IsCancellationRequested) { if (!CockpitProof.WorldStopped) server.TickSim(); Thread.Sleep(20); }
});
ticker.Start();
int failures;
try
{
    var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" };
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "MA027 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = sizes[0].X, WindowHeight = sizes[0].Y, AutoProof = plan
    });
    game.Content.RootDirectory = content;
    var proof = new CockpitProof(game, output, sizes, args);
    game.Components.Add(proof);
    game.Run();
    failures = proof.Failures;
}
finally { stop.Cancel(); ticker.Join(); }
Console.WriteLine(failures == 0 ? "MA027_PASS" : $"MA027_FAIL {failures}");
return failures == 0 ? 0 : 1;
