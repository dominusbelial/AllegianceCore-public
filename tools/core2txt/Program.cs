using Allegiance.Core.StaticCoreText;
using Allegiance.Core;

namespace Allegiance.Tools.Core2Txt;

/// <summary>
/// P870 dev tool: native-compatible static-core text round trip.
///
///   core2txt Core2Text &lt;core.igc&gt; [outDir]   .igc → text folder
///   core2txt Text2Core &lt;textDir&gt; [out.igc]   text folder → .igc
///   core2txt SelfTest  &lt;core.igc&gt;...         per-core byte-identity check
///   core2txt SelfTest --all [artworkDir]    every static core in the corpus
///   core2txt Expand &lt;folder&gt; &lt;stock.igc&gt; &lt;outDir&gt; [--overlay [--art &lt;dir&gt;]]
///                                           stock core + new rows → expansion core (P1157)
///   core2txt Pack &lt;core.igc&gt; &lt;modelsDir&gt; &lt;artworkDir&gt; &lt;outDir&gt;
///                                           core + models → the pack a player installs (P1191)
///
/// Mirrors native AllSrv -Core2Text / -Text2Core (FedSrv/FedSrv.CPP:10385-10480).
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        StaticCoreRoundtrip.RegisterCodecs();

        if (args.Length == 0)
        {
            Console.Error.WriteLine(
                "usage: core2txt Core2Text <core.igc> [outDir] | Text2Core <textDir> [out.igc] | " +
                "SelfTest <core.igc>... | SelfTest --all [artworkDir]");
            return 2;
        }

        switch (args[0].ToLowerInvariant())
        {
            case "core2text":
            {
                if (args.Length < 2) return Usage();
                var igc = Path.GetFullPath(args[1]);
                var dir = args.Length > 2
                    ? Path.GetFullPath(args[2])
                    : Path.Combine(Path.GetDirectoryName(igc)!, Path.GetFileNameWithoutExtension(igc) + ".txt");
                var file = IgcReader.ParseFile(igc);
                if (file.Wrapper != IgcWrapper.VersionAndDataSize)
                {
                    Console.Error.WriteLine($"{igc} is not a static core (wrapper {file.Wrapper})");
                    return 1;
                }
                StaticCoreRoundtrip.Export(file, dir);
                Console.WriteLine($"wrote text to {dir}");
                return 0;
            }
            case "text2core":
            {
                if (args.Length < 2) return Usage();
                var dir = Path.GetFullPath(args[1]);
                var outPath = args.Length > 2 ? Path.GetFullPath(args[2]) : dir.TrimEnd('\\', '/') + ".igc";
                // TC1: look at every cell before anything is written, so a damaged table gives a message and not a
                // core the game reads as nonsense (commas instead of tabs, quotes, a decimal comma).
                var faults = CoreTextCheck.Run(dir);
                if (faults.Count > 0)
                {
                    foreach (string line in CoreTextCheck.Lines(faults)) Console.Error.WriteLine("error: " + line);
                    Console.Error.WriteLine($"core not written: {faults.Count} fault{(faults.Count == 1 ? "" : "s")} in the tables of {dir}.");
                    return 1;
                }
                var bytes = StaticCoreRoundtrip.BuildIgc(dir);
                File.WriteAllBytes(outPath, bytes);
                Console.WriteLine($"wrote {outPath}");
                return 0;
            }
            case "selftest":
            {
                if (args.Length < 2) return Usage();
                IEnumerable<string> cores;
                if (args[1] == "--all")
                {
                    string root = args.Length > 2
                        ? Path.GetFullPath(args[2])
                        : ExternalPaths.Require(ExternalResourceKind.Artwork);
                    cores = StaticCoreVerify.StaticCoresIn(root);
                }
                else
                {
                    cores = args.Skip(1).Select(Path.GetFullPath);
                }

                int bad = 0, total = 0;
                foreach (string p in cores)
                {
                    var r = StaticCoreVerify.VerifyFile(p);
                    total++;
                    if (!r.Ok) bad++;
                    Console.WriteLine($"{Path.GetFileName(p)}: {(r.Ok ? "PASS" : "FAIL")} — {r.Detail}");
                }
                Console.WriteLine($"{total - bad}/{total} static cores byte-identical");
                return bad == 0 ? 0 : 1;
            }
            case "expand":
                return Expand(args[1..]);
            case "pack":
                return Pack(args[1..]);
            default:
                Console.Error.WriteLine($"unknown command '{args[0]}'");
                return Usage();
        }
    }

    /// <summary>P1157: build an expansion core, or a playable artwork overlay around it.</summary>
    private static int Expand(string[] args)
    {
        bool overlay = args.Length > 3 && args[3] == "--overlay";
        string? ownArt = args.Length == 6 && overlay && args[4] == "--art" ? args[5] : null;
        if (args.Length != (ownArt is not null ? 6 : overlay ? 4 : 3)) return Usage();
        var (folder, stock, outDir) = (args[0], args[1], args[2]);
        try
        {
            List<string> standIns = overlay ? ExpansionBuilder.WriteOverlay(stock, folder, outDir, ownArt) : [];
            // An overlay already holds the core. Building it once more proves the build repeats.
            string? first = overlay
                ? ExpansionBuilder.Hex(File.ReadAllBytes(Path.Combine(outDir, ExpansionBuilder.ReadManifest(folder).Output)))
                : null;
            var (build, path) = ExpansionBuilder.BuildTo(stock, folder, outDir);
            if (first is not null && first != build.Sha256)
                throw new ExpansionException(["two builds gave different files"]);
            foreach (var (type, id) in build.Added) Console.WriteLine($"added {type} {id}");
            foreach (string standIn in standIns) Console.WriteLine($"PLACEHOLDER ART: {standIn}");
            Console.WriteLine($"wrote {path} version {build.Version} sha256 {build.Sha256}");
            return 0;
        }
        catch (ExpansionException e)
        {
            foreach (string p in e.Problems) Console.Error.WriteLine($"error: {p}");
            Console.Error.WriteLine($"expansion not built: {e.Problems.Count} problem(s)");
            return 1;
        }
        catch (IOException e)
        {
            Console.Error.WriteLine($"error: {e.Message}");
            return 1;
        }
    }

    /// <summary>P1191: build the crystal pack.</summary>
    private static int Pack(string[] args)
    {
        if (args.Length != 4) return Usage();
        try
        {
            var (pack, skipped) = PackBuilder.Build(args[0], args[1], args[2], args[3]);
            foreach (string name in skipped) Console.WriteLine($"left out: {name}");
            Console.WriteLine($"wrote {Path.GetFullPath(args[3])}: {pack.Label}, {pack.Names.Count} files");
            return 0;
        }
        catch (Exception e) when (e is ExpansionException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: pack not built: {e.Message}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine(
            "usage: core2txt Core2Text <core.igc> [outDir] | Text2Core <textDir> [out.igc] | " +
            "SelfTest <core.igc>... | SelfTest --all [artworkDir] | " +
            "Expand <folder> <stock.igc> <outDir> [--overlay [--art <dir>]] | " +
            "Pack <core.igc> <modelsDir> <artworkDir> <outDir>");
        return 2;
    }
}
