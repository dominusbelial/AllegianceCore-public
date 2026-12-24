// MA-047 — local look packs.
//
//   ma047-pack-proof check
//       The rules on a real GL context and the real sound manager, with made-up art. Needs no artwork.
//       Also run by MA047LookPackTests.
//   ma047-pack-proof packs OUT_DIR
//       Packs for the real game: shapes and pictures made from numbers, sized to the originals. Holds no game art.
//   ma047-pack-proof game OUT_DIR [1920x1080,800x600]
//       The real client in a match on a loopback server. Turns packs on and off through the Ctrl+F6 panel while the match
//       runs, in the Classic and the Modern HUD, and saves a picture of each step.
//
// `game` and `packs` read ALLEGIANCE_ARTWORK_PATH. Run from the repository root, on a display:
// xvfb-run -a -s "-screen 0 1920x1080x24", ALSOFT_DRIVERS=null. For "a pack changes nothing but the picture" in a recorded
// battle, see the `battle` mode of tools/ma019-look-proof.
using System.Globalization;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string work = Directory.CreateTempSubdirectory("ma047-").FullName;   // never the real profile
foreach (string name in new[] { "PLAYER", "HUD", "GRAPHICS" }) Environment.SetEnvironmentVariable($"ALLEGIANCE_{name}_SETTINGS", Path.Combine(work, name.ToLowerInvariant() + ".json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_KEYMAP", Path.Combine(work, "keymap.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
try
{
    switch (args)
    {
        case ["check"]: using (var check = new GlCheck(work)) check.Run(); return 0;
        case ["packs", var output]: GamePacks.Write(Path.GetFullPath(output)); return 0;
        case ["game", var output, .. var rest]: return GameProof.Run(work, Path.GetFullPath(output), rest.FirstOrDefault() ?? "1920x1080,800x600");
        default: throw new ArgumentException("see the header of Program.cs");
    }
}
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
finally { Directory.Delete(work, true); }

internal static class ClientContent
{
    /// <summary>The client's built content.</summary>
    public static string Path => System.IO.Path.GetFullPath(System.IO.Path.Combine("src/Allegiance.ClientCore.MonoGame/bin",
        new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
}
