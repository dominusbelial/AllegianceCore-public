using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;

/// <summary>NG4B — each hull model's glow half-extent at full thrust in world units: native's
/// (<c>m_scale = radius / m_radiusMesh</c>, thinggeo.cpp:1053,:1187), at the port's drawn hull scale, and NG4's.</summary>
static class Sizes
{
    public static void Print()
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        List<float> perRadius = [], drawnOverNative = [], oldOverNative = [];
        foreach (var hull in core.HullTypes.Values.DistinctBy(h => (h.ModelName.Trim(), h.Length)).OrderBy(h => h.Length))
        {
            string path = Path.Combine(art, hull.ModelName.Trim() + ".mdl");
            if (!File.Exists(path)) continue;
            var mdl = MdlFile.Parse(File.ReadAllBytes(path));
            int engines = mdl.Frames.Count(NativeFrameAnchors.IsThrust);
            if (engines == 0) continue;
            float radius = hull.Length * .5f;
            float native = radius / NativeShipResolver.MaxVertexRadius(mdl.Meshes, mdl.LodLevels);
            float drawn = NativeShipResolver.NativeScaleForLength(hull.Length, NativeShipResolver.MaxVertexRadius(mdl.Meshes, mdl.LodLevels));
            float old = radius * .45f;
            perRadius.Add(native / radius); drawnOverNative.Add(drawn / native); oldOverNative.Add(old / native);
            Console.WriteLine($"{hull.ModelName.Trim(),-10} engines={engines,2} radius={radius,6:0.0} native={native,6:0.00} drawn={drawn,6:0.00} ng4={old,6:0.00} ng4/native={old / native:0.00}");
        }
        foreach (var (name, values) in new[] { ("native/radius", perRadius), ("drawn/native", drawnOverNative), ("ng4/native", oldOverNative) })
        {
            values.Sort();
            Console.WriteLine($"{name}: n={values.Count} min={values[0]:0.000} median={values[values.Count / 2]:0.000} max={values[^1]:0.000}");
        }
    }
}
