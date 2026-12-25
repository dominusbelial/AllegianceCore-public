using System.Globalization;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;

/// <summary><c>table</c> — every hull model of the core: its exhaust frames, its engine nozzles and what each look draws there.</summary>
static class Table
{
    public static int Run(string[] args)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, args.Length > 1 && args[1] != "frames" ? args[1] : "PCore001.igc")));
        int smoke = 0, rocket = 0, thrustOnly = 0, neither = 0, missing = 0, models = 0;
        Console.WriteLine("model          radius  scale rocket smoke thrust  nozzle radius (world)      hulls");
        foreach (var group in core.HullTypes.Values.GroupBy(h => h.ModelName.Trim().ToLowerInvariant()).OrderBy(g => g.Key))
        {
            models++;
            string path = Path.Combine(art, group.Key + ".mdl");
            if (!File.Exists(path)) { missing++; Console.WriteLine($"{group.Key,-14} no model"); continue; }
            var mdl = MdlFile.Parse(File.ReadAllBytes(path));
            var hull = group.First();
            float scale = NativeShipResolver.NativeScaleForLength(hull.Length, NativeShipResolver.MaxVertexRadius(mdl.Meshes, NativeShipResolver.LevelsForRadius(group.Key, mdl)));
            int r = mdl.Frames.Count(f => f.Name.Contains("rocket", StringComparison.Ordinal));
            int s = mdl.Frames.Count(f => !f.Name.Contains("rocket", StringComparison.Ordinal) && f.Name.Contains("smoke", StringComparison.Ordinal));
            var nozzles = EngineNozzles.Measure(mdl);
            if (r > 0) rocket++; if (s > 0) smoke++;
            if (r + s == 0) { if (nozzles.Count > 0) thrustOnly++; else neither++; }
            string sizes = string.Join(' ', nozzles.Select(n => (n.Radius * scale).ToString("0.00", CultureInfo.InvariantCulture)).Distinct().Take(5));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{group.Key,-14} {hull.Length / 2,6:0.0} {scale,6:0.00} {r,6} {s,5} {nozzles.Count,6}  {sizes,-26} {string.Join(", ", group.Select(h => h.HullId + " " + h.Name).Take(3))}"));
            if (args.Contains("frames"))
                foreach (var f in mdl.Frames.Where(f => f.Name.Contains("smoke") || f.Name.Contains("thrust") || f.Name.Contains("rocket")))
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      {f.Name,-20} {f.Position[0],7:0.00} {f.Position[1],7:0.00} {f.Position[2],7:0.00}"));
        }
        Console.WriteLine($"[bp1] {models} models: {rocket} with rocket, {smoke} with smoke, {thrustOnly} with neither but thrust, {neither} with none of the three, {missing} without a file");
        return 0;
    }
}
