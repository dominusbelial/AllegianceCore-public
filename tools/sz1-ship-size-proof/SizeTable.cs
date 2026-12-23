using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>Sizes are the drawn model's reach: its farthest vertex from the origin, levels of detail included, in world units.
/// Native puts it at half the hull's length (effect/thinggeo.cpp:1053,1185-1187; engine/geometry.cpp:408-418,1748-1758;
/// Igc/shipIGC.cpp:1419).</summary>
static class SizeTable
{
    private sealed class Window : Game
    {
        public int Result = 1;
        private readonly string? _csv;
        public Window(string? csv) { _csv = csv; _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 }; }
        protected override void Initialize() { base.Initialize(); Result = Measure(GraphicsDevice, _csv); }
        protected override void Update(GameTime time) => Exit();
        protected override void Draw(GameTime time) { }
    }

    public static int Run(string? csv) { using var window = new Window(csv); window.Run(); return window.Result; }

    private static int Measure(Microsoft.Xna.Framework.Graphics.GraphicsDevice gd, string? csv)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        using var ships = new NativeShipRenderer(gd, new DirectoryAssetSource(art));
        List<string> rows = ["hull,name,model,length,old_size,new_size,native_size,new_over_native,old_over_native,collision_over_mesh,guns,gun_gap_old_pct,gun_gap_new_pct,gun_gap_native_pct"];
        List<double> was = [], now = [], remainder = [], gapOld = [], gapNew = [];
        int wrong = 0, same = 0; var byDetail = new HashSet<string>();
        foreach (var hull in core.HullTypes.Values.OrderBy(h => h.Length).ThenBy(h => h.HullId))
        {
            string stem = hull.ModelName.Trim();
            if (ships.MeshFor(stem) is not { } drawn) { Console.WriteLine($"no model: {hull.HullId} {hull.Name} ({stem})"); wrong++; continue; }
            var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, stem + ".mdl")));
            float reach = Reach(mdl), native = .5f * hull.Length;
            if (NativeShipResolver.MaxVertexRadius(mdl.Meshes) < reach * .9995f) byDetail.Add(stem);
            float oldScale = native / NativeShipResolver.MergedRadius(mdl.Meshes);
            float newScale = drawn.ScaleForLength(hull.Length);
            float nativeScale = native / reach;
            double ratio = newScale * reach / native;
            if (stem == "utl19") Console.WriteLine($"{hull.HullId} {hull.Name} ({stem}): {ratio:0.000} of native's size on purpose, see RZ1");
            else if (Math.Abs(ratio - 1) > .0005) wrong++;
            was.Add(oldScale / nativeScale); now.Add(ratio);

            // A gun: a hardpoint named in both files. The game fires from the .cvh point; the model carries the drawn one.
            var cvh = File.Exists(Path.Combine(art, stem + ".cvh")) ? CvhReader.Parse(File.ReadAllText(Path.Combine(art, stem + ".cvh"))) : null;
            var fired = HullWeaponPositions.Compute(hull, cvh);
            double before = 0, after = 0, left = 0; int guns = 0;
            for (int i = 0; i < hull.Hardpoints.Length && i < hull.MaxWeapons; i++)
            {
                string name = hull.Hardpoints[i].FrameName;
                if (cvh is null || string.IsNullOrWhiteSpace(name) || cvh.Frames.All(f => f.Name != name)) continue;
                var frame = mdl.Frames.FirstOrDefault(f => f.Name == name);
                if (frame is null) continue;
                guns++;
                double Gap(float scale) => 100 * (NativeFrameAnchors.WorldOffset(new SimVec(frame.Position[0], frame.Position[1], frame.Position[2]), scale, Orientation.Identity) - fired[i]).Length() / native;
                before = Math.Max(before, Gap(oldScale)); after = Math.Max(after, Gap(newScale)); left = Math.Max(left, Gap(nativeScale));
            }
            if (guns > 0) { gapOld.Add(before); gapNew.Add(after); if (Math.Abs(after - left) < .001) same++; }
            double rest = cvh is null ? 0 : cvh.Radius / reach;
            if (cvh is not null) remainder.Add(rest);
            rows.Add(string.Join(',', hull.HullId, $"\"{hull.Name.Trim()}\"", stem, hull.Length.ToString("0.##"), (oldScale * reach).ToString("0.000"),
                (newScale * reach).ToString("0.000"), native.ToString("0.000"), ratio.ToString("0.000"), (oldScale / nativeScale).ToString("0.000"),
                cvh is null ? "" : rest.ToString("0.000"), guns, guns > 0 ? before.ToString("0.0") : "", guns > 0 ? after.ToString("0.0") : "", guns > 0 ? left.ToString("0.0") : ""));
        }
        if (csv is null) rows.ForEach(Console.WriteLine); else File.WriteAllLines(csv, rows);
        Print("old size / native", was); Print("new size / native", now);
        Print("collision radius / mesh radius", remainder);
        Print("worst gun gap before, % of radius", gapOld); Print("worst gun gap now, % of radius", gapNew);
        Console.WriteLine($"hulls {was.Count}, not at native size {wrong}; armed hulls {gapNew.Count}, gap now equal to native's {same}; models whose farthest vertex is in a level of detail: {(byDetail.Count == 0 ? "none" : string.Join(' ', byDetail))}");
        // The other things drawn at radius / mesh radius: probes follow since SZ1, asteroids since RZ1 (rz1-rock-size-proof table).
        List<double> probesWere = [], probesAre = [], rocks = [];
        foreach (string stem in core.ProbeTypes.Values.Select(p => p.ModelName.Trim()).Where(s => s != "").Distinct())
        {
            var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, stem + ".mdl")));
            using var probe = new ProbeRenderer(gd, mdl.Meshes, lods: mdl.LodLevels);
            probesWere.Add(Reach(mdl) / NativeShipResolver.MergedRadius(mdl.Meshes)); probesAre.Add(Reach(mdl) / probe.MeshRadius);
        }
        foreach (string cvh in Directory.EnumerateFiles(art, "*.cvh").Where(p => Path.GetFileName(p) is var n && (n.StartsWith("bgrnd") || n is "drgrock.cvh" or "tacrock.cvh")).Order())
        {
            var mdl = MdlFile.Parse(File.ReadAllBytes(Path.ChangeExtension(cvh, ".mdl")));
            rocks.Add(Reach(mdl) / NativeShipResolver.MergedRadius(mdl.Meshes));
        }
        Print("probe size before / native", probesWere); Print("probe size now / native", probesAre);
        Print("asteroid size before RZ1 / native", rocks);
        wrong += probesAre.Count(v => Math.Abs(v - 1) > .0005);
        Console.WriteLine(wrong == 0 ? "SZ1_TABLE_PASS" : "SZ1_TABLE_FAIL");
        return wrong == 0 ? 0 : 1;
    }

    /// <summary>Written out here rather than taken from the client, so the table also checks the client's own function.</summary>
    private static float Reach(MdlFile mdl)
    {
        double most = 0;
        foreach (var mesh in mdl.Meshes.Concat(mdl.LodLevels.SelectMany(l => l.Meshes)))
            for (int i = 0; i + 2 < mesh.Positions.Length; i += 3)
                most = Math.Max(most, Math.Sqrt((double)mesh.Positions[i] * mesh.Positions[i] + (double)mesh.Positions[i + 1] * mesh.Positions[i + 1] + (double)mesh.Positions[i + 2] * mesh.Positions[i + 2]));
        return (float)most;
    }

    private static void Print(string name, List<double> values)
    {
        if (values.Count == 0) return;
        values.Sort();
        Console.WriteLine($"{name}: n={values.Count} min={values[0]:0.000} median={values[values.Count / 2]:0.000} max={values[^1]:0.000}{(name.Contains('/') ? $" off by more than 2%: {values.Count(v => Math.Abs(v - 1) > .02)}" : "")}");
    }
}
