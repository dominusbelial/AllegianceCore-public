using System.Globalization;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework;

/// <summary>Lists the authored lights of every ship, probe and station type of a core, and how far each lies from the hull's surface.</summary>
static class Table
{
    public static int Run(string[] args)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        string? remodels = args.Length > 1 ? args[1] : null;
        foreach (var h in core.HullTypes.Values.OrderBy(h => h.HullId)) Row("ship", h.HullId, h.Name, h.ModelName, 0.5f * h.Length);
        foreach (var (id, p) in core.ProbeTypes.OrderBy(p => p.Key)) Row("probe", id, "probe", p.ModelName, p.Radius);
        foreach (var (id, s) in core.StationTypes.OrderBy(s => s.Key)) Row("station", id, s.Name, s.ModelName, s.Radius);
        return 0;

        void Row(string kind, short id, string name, string model, float radius)
        {
            string path = Path.Combine(art, model + ".mdl");
            if (!File.Exists(path)) { Console.WriteLine($"{kind}|{id}|{name}|{model}|no model"); return; }
            var mdl = MdlFile.Parse(File.ReadAllBytes(path));
            float scale = radius / NativeShipResolver.MaxVertexRadius(mdl.Meshes, NativeShipResolver.LevelsForRadius(model, mdl));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{kind}|{id}|{name}|{model}|r={radius:0.#}|scale={scale:0.###}|lights={mdl.Lights.Count}"));
            string other = remodels is null ? "" : Path.Combine(remodels, model + ".mdl");
            var remodel = File.Exists(other) ? MdlFile.Parse(File.ReadAllBytes(other)) : null;
            foreach (var l in mdl.Lights)
            {
                var at = new Vector3(l.Position[0], l.Position[1], l.Position[2]);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"   at {at.X:0.00} {at.Y:0.00} {at.Z:0.00}  colour {l.Color[0]:0.00} {l.Color[1]:0.00} {l.Color[2]:0.00} {l.Color[3]:0.00}  period {l.Period:0.###} phase {l.Phase:0.###} up {l.RampUp:0.###} hold {l.Hold:0.###} down {l.RampDown:0.###}  off hull {Surface.Distance(mdl.Meshes, at) * scale:0.00}")
                    + (remodel is null ? "" : string.Create(CultureInfo.InvariantCulture, $"  remodel {Surface.Distance(remodel.Meshes, at) * scale:0.00}")));
            }
        }
    }
}

/// <summary>How far a point is from a mesh.</summary>
static class Surface
{
    public static float Distance(IReadOnlyList<MdlMesh> meshes, Vector3 p)
    {
        float best = float.MaxValue;
        foreach (var m in meshes)
            for (int i = 0; i + 2 < m.Indices.Length; i += 3)
            {
                float d = (Closest(p, V(m, m.Indices[i]), V(m, m.Indices[i + 1]), V(m, m.Indices[i + 2])) - p).LengthSquared();
                if (d < best) best = d;   // a triangle without area gives no number and is left out
            }
        return MathF.Sqrt(best);
    }

    private static Vector3 V(MdlMesh m, int i) => new(m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2]);

    // Ericson, Real-Time Collision Detection, 5.1.5.
    private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + d5 - d6));
        float k = va + vb + vc;
        return k == 0 ? a : a + ab * (vb / k) + ac * (vc / k);
    }
}
