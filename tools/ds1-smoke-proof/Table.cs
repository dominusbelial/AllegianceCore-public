using System.Globalization;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;

/// <summary><c>table [core.igc]</c> — every missile type: the frames native's exhaust reads and the size it gives the smoke.</summary>
static class Table
{
    public static int Run(string[] args)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        string file = args.FirstOrDefault(a => a.EndsWith(".igc", StringComparison.OrdinalIgnoreCase)) ?? "PCore001.igc";
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, file)));
        int rocket = 0, smoke = 0, none = 0, decal = 0, missing = 0;
        var without = new List<string>();
        Console.WriteLine("id   name                      model      data r  mesh r   cvh r  size   ready  accel speed  frames");
        foreach (var (id, m) in core.MissileTypes.OrderBy(p => p.Key))
        {
            string name = m.LauncherName.Trim(), model = m.ModelName.Trim();
            if (model.Length == 0 || !char.IsLetter(model[0])) { decal++; Console.WriteLine($"{id,-4} {name,-25} flat picture {m.TextureName}"); continue; }
            string path = Path.Combine(art, model + ".mdl"), hull = Path.Combine(art, model + ".cvh");
            if (!File.Exists(path)) { missing++; Console.WriteLine($"{id,-4} {name,-25} {model} no model file"); continue; }
            var mdl = MdlFile.Parse(File.ReadAllBytes(path));
            float cvh = File.Exists(hull) ? CvhReader.Parse(File.ReadAllText(hull)).Radius : 0f;
            var kinds = mdl.Frames.Select(f => ShipExhaust.KindOf(f.Name)).ToArray();
            if (kinds.Contains(ExhaustFrameKind.Rocket)) rocket++;
            else if (kinds.Contains(ExhaustFrameKind.Smoke)) smoke++;
            else { none++; without.Add($"{name} ({model})"); }
            string frames = string.Join("  ", mdl.Frames.Select(f => string.Create(CultureInfo.InvariantCulture, $"{f.Name}({f.Position[0]:0.00},{f.Position[1]:0.00},{f.Position[2]:0.00})")));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{id,-4} {name,-25} {model,-10} {m.Radius,6:0.00} {NativeShipResolver.MaxVertexRadius(mdl.Meshes),7:0.00} {cvh,7:0.00} {0.25f + 0.1f * cvh,5:0.00}  {m.ReadyTime,5:0.00} {m.Acceleration,6:0} {m.InitialSpeed,5:0}  {frames}"));
        }
        Console.WriteLine($"[ds1] {file}: {rocket + smoke + none + decal + missing} missile types: {rocket} with \"rocket\", {smoke} with \"smoke\" only, {none} with neither, {decal} flat pictures, {missing} without a model file");
        Console.WriteLine("[ds1] no smoke in native: " + string.Join(", ", without));
        return 0;
    }
}
