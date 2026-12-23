// MA031 — VR comfort and the fallback, without a headset: the real Game1 and a loopback
// server, with a fake IVrFrameSink. The world is stopped, so the same prepared frame can be
// drawn again with one thing changed.
//
//   ma031-vr-comfort-proof <output dir> [--size 1280x720] [--eye 480x534] [--still] [--shots]
//
// --still writes both eyes' raw pixels and stops. Program.cs and Harness.cs use nothing MA031
// added, so with an empty Checks() they build on the commit before it, and the two builds'
// pixels can be compared. --shots writes captures. Run it from the repository root.
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Srv = Allegiance.Server.Server;

string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/ma031");
Point Option(string name, Point otherwise) => Array.IndexOf(args, name) is >= 0 and var at
    && args[at + 1].Split('x') is [var x, var y] ? new Point(int.Parse(x), int.Parse(y)) : otherwise;
var size = Option("--size", new Point(1280, 720));
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
// Nothing here reads or writes the player's own files.
File.Delete(Path.Combine(output, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(output, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(output, "graphics.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Directory.CreateDirectory(Path.Combine(output, "config")).FullName);
string settings = Path.Combine(output, "hud.json");
new HudSettings { Skin = HudSkinIds.Classic, ControlHintSeen = true }.Save(settings);
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", settings);
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "MA031 VR comfort proof", Map = "m2scatter.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }]
});
server.Missions[0].Stage = MissionStage.Started;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() =>
{
    while (!stop.IsCancellationRequested) { if (!ComfortProof.WorldStopped) server.TickSim(); Thread.Sleep(20); }
});
ticker.Start();
int failures;
try
{
    var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" };
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "MA031 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = size.X, WindowHeight = size.Y, AutoProof = plan
    });
    game.Content.RootDirectory = content;
    var sink = new FakeHeadset(Option("--eye", new Point(480, 534)));
    game.AttachVrFrameSink(sink);
    var proof = new ComfortProof(game, sink, output, args);
    game.Components.Add(proof);
    game.Run();
    failures = proof.Failures;
}
finally { stop.Cancel(); ticker.Join(); }
Console.WriteLine(failures == 0 ? "MA031_PASS" : $"MA031_FAIL {failures}");
return failures == 0 ? 0 : 1;
