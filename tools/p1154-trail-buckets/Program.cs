// P1154 — hull frame census for the motion-trail work. Reads the shipped static
// core + the native .mdl corpus and reports, per hull that has a native model:
//
//   * the frames named exactly "trail" (native builds the TrailGeo ribbon only
//     for a frame whose ZString equals "trail", thinggeo.cpp:929-950) and how far
//     off the hull centre that authored point sits laterally;
//   * the distinct frames whose name contains "thrust" (native RenderGlow draws
//     one glow per such frame, thinggeo.cpp:1430-1433), after collapsing frames
//     closer than 1% of the hull radius — the P1154 trail.perEngine bucket rule.
//
// Usage: p1154-trail-buckets [artwork-root]   (default: ALLEGIANCE_ARTWORK_PATH)

using Allegiance.Core;
using Allegiance.Core.Model;

string root = args.Length > 0 ? args[0]
    : Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH")
      ?? throw new InvalidOperationException("pass the artwork root or set ALLEGIANCE_ARTWORK_PATH");

// Frame dump mode: `p1154-trail-buckets <root> --frames <model>` — every
// FrameData record of one .mdl, for inspecting the authored anchors by hand.
if (args.Length >= 3 && args[1] == "--frames")
{
    var dump = MdlFile.Parse(Path.Combine(root, args[2] + ".mdl"));
    Console.WriteLine($"{args[2]}: {dump.Frames.Count} frames");
    foreach (var f in dump.Frames)
        Console.WriteLine($"  {f.Name,-28} pos=({f.Position[0],8:0.000},{f.Position[1],8:0.000},{f.Position[2],8:0.000})");
    return;
}

var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(root, "PCore001.igc")));

int bucket01 = 0, bucket24 = 0, bucketGt4 = 0, noModel = 0, noTrail = 0;
var rows = new List<(short HullId, string Name, string Model, int Thrust, int Trail,
    float TrailX, float TrailY, float TrailZ, float Radius)>();

foreach (var hull in core.HullTypes.Values.OrderBy(h => h.HullId))
{
    string model = hull.ModelName?.Trim() ?? "";
    if (model.Length == 0) { noModel++; continue; }
    string path = Path.Combine(root, model + ".mdl");
    if (!File.Exists(path)) { noModel++; continue; }

    MdlFile mdl = MdlFile.Parse(path);
    float radius = hull.Length * 0.5f;

    // Native trail anchor: the FIRST frame whose name equals "trail" exactly
    // (ZString ==, case-sensitive; thinggeo.cpp:934 and the `break` at :949).
    var trailFrames = mdl.Frames.Where(f => string.Equals(f.Name, "trail", StringComparison.Ordinal)).ToList();
    float tx = 0f, ty = 0f, tz = 0f;
    if (trailFrames.Count > 0)
    {
        var p = trailFrames[0].Position;
        tx = p[0]; ty = p[1]; tz = p[2];
    }
    else noTrail++;

    // Distinct "thrust" frames, deduped below 1% of the radius (P1154 rule).
    var thrust = new List<float[]>();
    foreach (var f in mdl.Frames)
    {
        if (!f.Name.Contains("thrust", StringComparison.Ordinal)) continue;
        bool close = false;
        foreach (var q in thrust)
        {
            float dx = f.Position[0] - q[0], dy = f.Position[1] - q[1], dz = f.Position[2] - q[2];
            if (MathF.Sqrt(dx * dx + dy * dy + dz * dz) < radius * 0.01f) { close = true; break; }
        }
        if (!close) thrust.Add(f.Position);
    }

    int n = thrust.Count;
    if (n < 2) bucket01++; else if (n <= 4) bucket24++; else bucketGt4++;
    rows.Add((hull.HullId, hull.Name, model, n, trailFrames.Count, tx, ty, tz, radius));
}

Console.WriteLine($"hulls={rows.Count} noModelOrMissing={noModel} noTrailFrame={noTrail}");
Console.WriteLine($"buckets: 0/1 thrust frame={bucket01}  2-4={bucket24}  >4={bucketGt4}");
Console.WriteLine();
Console.WriteLine("hull  name                          model   thrust trail   trailPos(x,y,z)          lateral   radius");
foreach (var r in rows.OrderByDescending(r => MathF.Sqrt(r.TrailX * r.TrailX + r.TrailY * r.TrailY) / MathF.Max(r.Radius, 1e-3f)))
{
    float lateral = MathF.Sqrt(r.TrailX * r.TrailX + r.TrailY * r.TrailY);
    Console.WriteLine($"{r.HullId,5} {r.Name,-29} {r.Model,-7} {r.Thrust,6} {r.Trail,5}  " +
        $"({r.TrailX,6:0.00},{r.TrailY,6:0.00},{r.TrailZ,6:0.00}) {lateral,7:0.000} / {r.Radius,7:0.00} = {lateral / MathF.Max(r.Radius, 1e-3f),6:P0}");
}
