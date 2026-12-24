using System.Text.Encodings.Web;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Tools.MapView;

return MapViewCli.Run(args, Console.Out, Console.Error);

namespace Allegiance.Tools.MapView
{
    /// <summary>
    ///   mapview &lt;map.igc&gt; [--out page.html] [--json] [--core core.igc] [--teams n]
    /// Draws a map as one page and prints what is in it. Guide: docs/MAP_VIEWER.md (MA-052).
    /// </summary>
    public static class MapViewCli
    {
        public const int Ok = 0, CannotRead = 1, Usage = 2;
        /// <summary>The core a server uses when nothing else is set (ServerConfig.StaticCore).</summary>
        public const string DefaultCore = "PCore001.igc";
        private const string Help = "Use: mapview <map.igc> [--out <page.html>] [--json] [--core <core.igc>] [--teams <number>]";
        private static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            string? map = null, page = null, core = null;
            int? teams = null;
            bool json = false;
            for (int i = 0; i < args.Length; i++)
            {
                string? value = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "--json": json = true; break;
                    case "--out" when value is not null: page = value; i++; break;
                    case "--core" when value is not null: core = value; i++; break;
                    case "--teams" when int.TryParse(value, out int n) && n is >= 1 and <= 6: teams = n; i++; break;
                    case var a when map is null && !a.StartsWith("--"): map = a; break;
                    default: error.WriteLine(Help); return Usage;
                }
            }
            if (map is null) { error.WriteLine(Help); return Usage; }
            page ??= Path.GetFileNameWithoutExtension(map) + ".html";
            // Also keeps a mistyped --out from overwriting a map.
            if (!page.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) { error.WriteLine("The page needs a name that ends in .html."); return Usage; }

            try
            {
                var report = Open(map, core, teams);
                File.WriteAllText(page, MapPage.Write(report));
                if (json) output.WriteLine(ToJson(report));
                else WriteText(report, page, output);
                return Ok;
            }
            catch (InvalidDataException e) { error.WriteLine(e.Message); return CannotRead; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"The page '{page}' cannot be written: {e.Message}");
                return CannotRead;
            }
        }

        /// <exception cref="InvalidDataException">One plain sentence about what is wrong with the file.</exception>
        public static MapReport Open(string path, string? corePath = null, int? teams = null)
        {
            string name = Path.GetFileName(path);
            var file = Read(path, $"{name} is not a map the game can read: the file is cut off or damaged.");
            if (file.Wrapper != IgcWrapper.DataSize) throw new InvalidDataException($"{name} is a core, not a map.");
            MissionMap map;
            try { map = MissionMap.Load(file); }
            catch (InvalidDataException) { throw new InvalidDataException($"{name} is not a map the game can read: it holds something that does not belong in a map, or the file is damaged."); }
            if (map.Clusters.Count == 0) throw new InvalidDataException($"{name} has no sectors, so there is nothing to show.");

            string beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, DefaultCore);
            corePath ??= File.Exists(beside) ? beside : null;
            StaticCore? core = null;
            if (corePath is not null)
            {
                string coreName = Path.GetFileName(corePath);
                var coreFile = Read(corePath, $"{coreName} is not a core the game can read.");
                if (coreFile.Wrapper != IgcWrapper.VersionAndDataSize) throw new InvalidDataException($"{coreName} is a map, not a core.");
                try { core = StaticCore.Load(coreFile); }
                catch (InvalidDataException) { throw new InvalidDataException($"{coreName} is not a core the game can read."); }
            }
            return MapReport.Build(name, map, file.BodyLength - file.BytesConsumed, core, Path.GetFileName(corePath), teams);
        }

        private static IgcFile Read(string path, string damaged)
        {
            if (!File.Exists(path)) throw new InvalidDataException($"There is no file called '{path}'.");
            try { return IgcReader.ParseFile(path); }
            catch (InvalidDataException) { throw new InvalidDataException(damaged); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} cannot be opened: {e.Message}");
            }
        }

        public static string ToJson(MapReport r) => JsonSerializer.Serialize(new
        {
            Map = r.FileName,
            Core = r.CoreName,
            Totals = new
            {
                Sectors = r.Map.Clusters.Count, Warps = r.Map.Warps.Count, Bases = r.Map.Stations.Count, Asteroids = r.Map.Asteroids.Count,
                AsteroidsByKind = Kinds(r.Map.Asteroids), Links = r.Links.Count, SectorsWithoutAsteroids = r.SectorsFilledByServer,
            },
            Sides = r.Sides.Select(s => new { Side = s.Id + 1, s.Bases, StartBases = r.CoreName is null ? (int?)null : s.StartBases }),
            Sectors = r.Sectors.Select(s => new
            {
                s.Id, s.Name, Warps = s.Warps.Count, Bases = s.Bases.Count, Asteroids = s.Asteroids.Count, AsteroidsByKind = Kinds(s.Asteroids),
                StartOfSides = r.CoreName is null ? null : s.Bases.Where(b => b.IsStart).Select(b => b.Data.SideId + 1).Distinct().Order(),
            }),
            Links = r.Links.Select(l => new { l.From, l.To, l.BothWays }),
            Warnings = r.Warnings.Select(w => new { w.Kind, w.Sector, w.Text }),
        }, Json);

        private static Dictionary<string, int> Kinds(IEnumerable<DataAsteroidIGC> asteroids) => MapReport.CountKinds(asteroids).ToDictionary(k => k.Kind, k => k.Count);

        private static void WriteText(MapReport r, string page, TextWriter output)
        {
            output.WriteLine($"{r.FileName}: {MapPage.Totals(r)}.");
            foreach (var (kind, n) in MapReport.CountKinds(r.Map.Asteroids)) output.WriteLine($"  {kind}: {n}");
            foreach (string note in MapPage.Notes(r)) output.WriteLine(note);
            output.WriteLine();
            int width = Math.Max(6, r.Sectors.Max(s => s.Name.Length));
            output.WriteLine($"  {"Sector".PadRight(width)}  Warps  Bases  Asteroids  Start of");
            foreach (var s in r.Sectors)
                output.WriteLine($"  {s.Name.PadRight(width)}  {s.Warps.Count,5}  {s.Bases.Count,5}  {s.Asteroids.Count,9}  {MapPage.StartOf(r, s)}".TrimEnd());
            output.WriteLine();
            if (r.Warnings.Count > 0)
            {
                output.WriteLine("Look at these:");
                foreach (var w in r.Warnings) output.WriteLine($"  - {w.Text}");
                output.WriteLine();
            }
            output.WriteLine($"{MapText.Count(r.Warnings.Count, "warning")}. The picture is in {page}.");
        }
    }
}
