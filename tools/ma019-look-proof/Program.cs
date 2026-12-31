// MA-019 — two looks for a ship.
//
//   ma019-look-proof check
//       The look rules on a real GL context with a made-up pack in a temporary folder. Needs no artwork.
//       Also run by MA019ShipLookTests.
//   ma019-look-proof inspect OUT_DIR WIDTHxHEIGHT HULL[,HULL] [pbr|classic|off]
//       The real client in the Hull Inspector. Presses M and S and saves a picture of each step, then
//       measures the first swap and 100 later ones.
//   ma019-look-proof live
//       MA-020: the live switch on a real GL context, with a made-up pack. Needs no artwork. Run by MA020LiveLookTests.
//   ma019-look-proof pack OUT_DIR
//       MA-020: a stand-in remodel pack (OUT_DIR/remodel) and HD pack (OUT_DIR/hd) made from the classic art, for a
//       machine without remodel bakes. The result contains game art: never point OUT_DIR into the repository.
//   ma019-look-proof battle RECORDING OUT_FILE FRAMES [PACKS]
//       MA-020: plays a recorded battle and writes one line per frame with the world, drawn poses, target and hits.
//       Switches the look every FRAMES frames; 0 never switches. With PACKS (MA-047, a folder from ma047-pack-proof packs)
//       it switches the first look pack instead. The files of two runs must be equal.
//   ma019-look-proof fleet OUT_DIR WIDTHxHEIGHT [pbr|classic|off] [classic-hud|modern-hud] [SHIPS] [far] [cost [single|upscale]]
//       MA-020: times the first and later switches with that many ships in view (36), with pictures.
//       cost (LA1): instead, what each quality preset, with single each setting behind them, costs against Best; with upscale Medium at a lower resolution against itself. Needs SDL_VIDEODRIVER=offscreen.
//   ma019-look-proof hangar OUT_DIR WIDTHxHEIGHT classic|modern
//       MA-020: joins a real server, switches the look in the hangar and saves both pictures.
//   ma019-look-proof still OUT_DIR WIDTHxHEIGHT classic|modern
//       MA-022: the loadout screen with the comparison closed, with a fixed ship angle: picture hash and frame times.
//   ma019-look-proof shapes OUT_DIR
//       MA-022: a remodel pack of generated shapes (boxes and wedges in the size of each ship). No game art in it.
//   ma019-look-proof compare OUT_DIR WIDTHxHEIGHT classic|modern MODEL[,MODEL] [pbr|classic|off]
//       MA-022: joins a real server, opens the comparison for each ship, and saves pictures and frame times.
//   ma019-look-proof compare-check
//       MA-022: the comparison in the real client with a made-up pack in a temporary folder. Run by MA022LookComparisonTests.
//   ma019-look-proof memory CIV,CIV [HULL...]
//       Memory and load time of each named ship, then of every ship those civilizations can own, in both looks.
//
// The last two read ALLEGIANCE_ARTWORK_PATH and ALLEGIANCE_REMODEL_PACK_PATH (see make_pack.py). Run from the
// repository root, on a display: xvfb-run -a -s "-screen 0 1920x1080x24", ALSOFT_DRIVERS=null.
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

internal static class Program
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string work = Path.Combine(Path.GetTempPath(), "ma019-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        try
        {
            switch (args)
            {
                case ["live"]: using (var check = new LookCheck(work)) check.CheckLive(); break;
                case ["pack", var output]: TestPack.Build(Path.GetFullPath(output)); break;
                case ["battle", var replay, var output, var every, .. var packs]: new Battle(work).Parity(replay, output, int.Parse(every), packs.FirstOrDefault()); break;
                case ["fleet", var output, var size, .. var rest]: new Battle(work).Fleet(Path.GetFullPath(output), size, rest); break;
                case ["hangar", var output, var size, var hud]: new Battle(work).Hangar(Path.GetFullPath(output), size, hud); break;
                case ["still", var output, var size, var hud]: Still.Run(work, Path.GetFullPath(output), size, hud); break;
                case ["shapes", var output]: ShapePack.Build(Path.GetFullPath(output)); break;
                case ["compare", var output, var size, var hud, var models, .. var rest]: new Compare(work).Pictures(Path.GetFullPath(output), size, hud, models.Split(','), rest.FirstOrDefault() ?? "off"); break;
                case ["compare-check"]: new Compare(work).Check(); break;
                case ["check"]: using (var check = new LookCheck(work)) check.Check(); break;
                case ["inspect", var output, var size, var hull, .. var rest]: Inspect(Path.GetFullPath(output), size, hull, rest.FirstOrDefault() ?? "pbr", work); break;
                case ["memory", var civs, .. var hulls]: using (var memory = new MemoryReport()) memory.Run(civs, hulls); break;
                default: throw new ArgumentException("see the header of Program.cs");
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(work, true); }
    }

    private static T Field<T>(Game1 game, string name)
        => (T)(typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).GetValue(game)!;
    private static void Set(Game1 game, string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);

    private static void Inspect(string output, string size, string hull, string mode, string work)
    {
        Directory.CreateDirectory(output);
        int[] window = size.Split('x').Select(int.Parse).ToArray();
        string content = Path.Combine(work, "Content");
        CopyContent(content);
        using var game = new Game1(new Game1.LaunchOptions
        {
            Inspect = true, InspectYaw = 40, WindowWidth = window[0], WindowHeight = window[1],
            EffectsRequested = EffectsQuality.Enhanced, EffectsDetail = EffectsDetail.Medium,
        });
        game.Content.RootDirectory = content;
        game.RunOneFrame();
        game.IsFixedTimeStep = false;
        var ships = Field<NativeShipRenderer>(game, "_nativeShipRenderer");
        var materials = Field<HdMaterialRenderer>(game, "_hdMaterials");
        var upscaling = Field<UpscalingSettings>(game, "_upscaling");
        upscaling.HdTextures = mode != "off"; upscaling.HdPbr = mode == "pbr";
        ships.HdTexturesEnabled = upscaling.HdTextures; ships.HdPbrEnabled = upscaling.HdPbr;
        typeof(Game1).GetMethod("SyncHdMaterialMode", Hidden)!.Invoke(game, null);

        var update = typeof(Game1).GetMethod("UpdateInspector", Hidden)!;
        void Press(Keys key) => update.Invoke(game, [new GameTime(), new KeyboardState(key)]);   // the next frame releases it
        double Frame(Action? before = null)
        {
            long start = Stopwatch.GetTimestamp();
            before?.Invoke();
            game.RunOneFrame();
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        double[] Frames(int count, Action<int>? before = null) => Enumerable.Range(0, count).Select(i => Frame(before is null ? null : () => before(i))).ToArray();
        void Settle() { long start = Stopwatch.GetTimestamp(); while (Stopwatch.GetElapsedTime(start).TotalSeconds < 1) Frame(); }
        string Save(string name)
        {
            var gd = game.GraphicsDevice;
            var pixels = new Color[window[0] * window[1]];
            gd.GetBackBufferData(pixels);
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            File.WriteAllBytes(Path.Combine(output, name + ".png"), CapturePngSaver.Encode(pixels, window[0], window[1]));
            string hash = Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))[..16];
            Console.WriteLine($"MA019_CAPTURE {name} {hash} hd={materials.ResidentMaterials}/{materials.ResidentBytes / 1048576.0:F1} MiB");
            return hash;
        }

        // Everything the process does for the first time (shaders, code) lands on the first ship: compare the second.
        foreach (string name in hull.Split(','))
        {
            var all = Field<List<InspectorHullCatalog.InspectorHull>>(game, "_inspectHulls").Where(h => !h.IsDrone).ToList();
            Set(game, "_inspectIndex", all.FindIndex(h => string.Equals(h.ModelName, name, StringComparison.OrdinalIgnoreCase)));
            typeof(Game1).GetMethod("SelectInspectHull", Hidden)!.Invoke(game, [true]);
            var orbit = Field<InspectorOrbitCamera>(game, "_inspectOrbit");
            orbit.Distance *= 1.1f;   // was .55 while the inspector doubled it (SZ1)
            orbit.Yaw = .75f; orbit.Pitch = .3f;
            string prefix = $"{name}-{size}-{mode}-";
            Settle();
            string classic = Save(prefix + "1-classic");
            Print(name + " classic, no swap", Frames(40));
            // First swap: the load, the first picture, and the frames in which the HD maps arrive.
            Print(name + " first swap", [Frame(() => Press(Keys.M))]);
            Save(prefix + "2-remodelled-first-frame");
            Print(name + " next 60 frames", Frames(60));
            Settle();
            Save(prefix + "3-remodelled");
            Print(name + " remodelled, no swap", Frames(40));
            Frame(() => Press(Keys.M));
            Settle();
            Console.WriteLine($"MA019_SWAP_BACK {name} {(Save(prefix + "4-classic-again") == classic ? "identical" : "different")}");
            (object, object, long) Memory() => (ships.LoadedFor(ShipLook.Classic), ships.LoadedFor(ShipLook.Remodelled), materials.ResidentBytes);
            var before = Memory();
            // A key is one press and one release, so a swap is every second frame.
            var swaps = Frames(200, i => { if (i % 2 == 0) Press(Keys.M); });
            Print(name + " 100 later swaps, to remodelled", swaps.Where((_, i) => i % 4 == 0).ToArray());
            Print(name + " 100 later swaps, to classic", swaps.Where((_, i) => i % 4 == 2).ToArray());
            Console.WriteLine($"MA019_AFTER_100 {name} {(before.Equals(Memory()) ? "same memory" : "MEMORY CHANGED")} {Memory()}");

            Field<VisualOptions>(game, "_visuals").SetToggle(VisualFlags.ShipDamageWearKey, true);
            Set(game, "_inspectHullFraction", 0.1f); Set(game, "_inspectSmoke", true); Set(game, "_inspectEngine", true);
            Settle(); Save(prefix + "5-classic-engine-smoke");
            Frame(() => Press(Keys.M));
            Settle(); Save(prefix + "6-remodelled-engine-smoke-wear");
            Set(game, "_inspectSmoke", false); Set(game, "_inspectEngine", false);
            orbit.Distance *= 2.2f;
            Frame(() => Press(Keys.S)); Settle(); Save(prefix + "7-both"); Frame(() => Press(Keys.S));
            Frame(() => Press(Keys.M));
        }
    }

    private static void Print(string what, double[] ms)
        => Console.WriteLine($"MA019_TIME {what}: median {ms.Order().ElementAt(ms.Length / 2):F1} ms, worst {ms.Max():F1} ms (frame {Array.IndexOf(ms, ms.Max()) + 1})");

    /// <summary>The client's built content. Its HUD fonts are used as they are.</summary>
    internal static void CopyContent(string to)
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string from = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", config, "net10.0/Content"));
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.CreateSymbolicLink(target, file);
        }
    }
}
