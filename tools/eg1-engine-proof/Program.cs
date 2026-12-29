using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.ClientCore.State;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Srv = Allegiance.Server.Server;

// EG1 — the lit half spheres in the real Game1 flight window, on a frozen skirmish server (the bp1-booster-proof harness).
//
//   eg1-engine-proof <out-dir> [WxH] [key=value ...]      one .png for each look and scene, <look>-<scene>.png
//     looks=star,half           star = native's star with the side colour, half = the half sphere
//     scenes=model:view:distance:power,...     view behind|side|slant|above|straight|chase; a star after it (side*) aims at the first engine
//                                    distance in ship radii; when it aims at an engine: half the picture's height in opening radii
//                                    power 0..100 percent of throttle, f / b = forward / backward held at full throttle, x = booster
//     rule=best|new                  best: engine.glowFromThrust and glowFade; new: native's throttle rule
//     clip=<model>                   W pressed, released, S pressed, released, booster: one .mp4 for each look (EG1_FFMPEG)
//     meter=on                       prints the brightness of the half sphere's middle and edge (use straight*)
//     sky=black|native|procedural globe=1..9   side=0..5   visuals=key=value+...   bloom=on|off   still=on: a hash of each picture
//     original=on                    the look Original and classic ships
//
//   eg1-engine-proof sheet <file.jpg> <columns> <WxH> [crop=W] <label=file.png>...
//   eg1-engine-proof table [pack]    every engine of every hull: the frame against the opening, old and new measure
//   eg1-engine-proof perf [ships]    what 400 ships cost: see Perf.cs
//   eg1-engine-proof same            a hash of the glows without the half sphere, to compare two commits: see Same.cs
//
// Run from the repository root, with SDL_VIDEODRIVER=offscreen or under xvfb-run.
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) try { Directory.CreateSymbolicLink(localContent, content); } catch (IOException) when (Directory.Exists(localContent)) { }
if (args is ["table", ..]) return Table.Run(args);
if (args is ["sheet", ..]) return Sheet.Run(args);
if (args is ["same"]) return Same.Hashes();
if (args is ["perf", ..]) return Perf.Run(args);
string Option(string key, string otherwise) =>
    args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
string output = Path.GetFullPath(args[0]);
var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x') && !a.Contains('=')) ?? "1280x720").Split('x').Select(int.Parse).ToArray();
Directory.CreateDirectory(output);
string work = Directory.CreateTempSubdirectory("eg1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(work, "graphics.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
Environment.SetEnvironmentVariable("ALLEGIANCE_SECTOR_PREWARM", "0");   // only the ships that are photographed
WindowSize.Set(size[0], size[1]);
bool original = Option("original", "off") == "on";
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "EG1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [3, 18], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "EG1 proof",
    WindowWidth = size[0], WindowHeight = size[1], OwnShipPrediction = false, SkyTier = Option("sky", "black"), SkyTierGiven = true,
    EffectsDetail = EffectsDetail.Medium, Bloom = Option("bloom", "off") == "on", BloomOverride = Option("bloom", "off") == "on",
    EffectsRequested = original ? EffectsQuality.Native : EffectsQuality.Volumetric,
    VisualsOverride = original ? WholeLooks.OriginalVisuals : Option("visuals", "booster.look=a+modelLights.look=a").Replace('+', ','),
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var proof = new Proof(game, server.Missions[0].Core, output, Option, original, () => { stop.Cancel(); ticker.Join(); });
game.Components.Add(proof);
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }
return proof.Done ? 0 : 1;

/// <summary>SDL's offscreen driver keeps the size a window is made with, and MonoGame makes every window 800x480 first.</summary>
static class WindowSize
{
    public static void Set(int width, int height)
    {
        foreach (var (name, pixels) in new[] { ("DefaultBackBufferWidth", width), ("DefaultBackBufferHeight", height) })
        {
            var field = typeof(Microsoft.Xna.Framework.GraphicsDeviceManager).GetField(name)!;
            var write = new System.Reflection.Emit.DynamicMethod("Set" + name, null, null, field.DeclaringType!.Module, skipVisibility: true);
            var il = write.GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ldsflda, field);
            il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4, pixels);
            il.Emit(System.Reflection.Emit.OpCodes.Stind_I4);
            il.Emit(System.Reflection.Emit.OpCodes.Ret);
            write.Invoke(null, null);
        }
    }
}
