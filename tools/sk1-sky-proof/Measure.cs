using System.Numerics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Core.Model;


/// <summary>The readability budget (shared rule 5), measured on finished skies. Luminance and contrast as in WCAG 2: sRGB decoded,
/// contrast = (brighter + 0.05) / (darker + 0.05).</summary>
internal static class Measure
{
    public sealed record Reading(short Id, string Name, SectorLook Look, float Bright, float BusyPercent, float Red, float Hull, float Marker, string Worst, Vector3[] Print)
    {
        public bool Good => Bright <= SkyLimits.MaxLuminance && BusyPercent <= SkyLimits.MaxBrightPercent && Red <= SkyLimits.MaxRedLead
            && Hull >= SkyLimits.MinHullContrast && Marker >= SkyLimits.MinMarkerDistance;
    }

    /// <summary>What the pilot must be able to read. Gold and blue are the two sides of a normal game; both styles use them, and the
    /// colour-blind setting replaces them by the safe pair in both. The rest are selection brackets, relations and HUD text.</summary>
    private static readonly (string Name, Vector3 Colour)[] Markers = [.. Sides(), .. new (string, Vector3)[]
    {
        ("enemy selected", C(TargetSelectionStyle.EnemySelected)), ("friend selected", C(TargetSelectionStyle.FriendSelected)), ("selected", C(TargetSelectionStyle.Selected)),
        ("enemy", C(HudPalette.Relationship(true))), ("friend", C(HudPalette.Relationship(false))), ("neutral", C(HudPalette.Relationship(null))),
        ("text", new(0.88f, 0.96f, 0.95f)),
    }];

    private static IEnumerable<(string, Vector3)> Sides()
    {
        for (short side = 0; side < 2; side++)
        {
            var (r, g, b) = SidePalette.ColorFor(side);
            yield return ($"side {side}", new(r, g, b));
            yield return ($"side {side}, colour-blind setting", C(HudPalette.Side(new Microsoft.Xna.Framework.Color(r, g, b))));
        }
    }

    private static Vector3 C(Microsoft.Xna.Framework.Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);
    private static float Decode(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
    private static Vector3 Decode(Vector3 v) => new(Decode(v.X), Decode(v.Y), Decode(v.Z));
    public static float Luminance(Vector3 display) => 0.2126f * Decode(display.X) + 0.7152f * Decode(display.Y) + 0.0722f * Decode(display.Z);
    public static float Contrast(float a, float b) => (Math.Max(a, b) + 0.05f) / (Math.Min(a, b) + 0.05f);

    /// <summary>OKLab: equal distances look equally different.</summary>
    public static Vector3 Lab(Vector3 display)
    {
        var c = Decode(display);
        float l = MathF.Cbrt(0.4122214708f * c.X + 0.5363325363f * c.Y + 0.0514459929f * c.Z);
        float m = MathF.Cbrt(0.2119034982f * c.X + 0.6806995451f * c.Y + 0.1073969566f * c.Z);
        float s = MathF.Cbrt(0.0883024619f * c.X + 0.2817188376f * c.Y + 0.6299787005f * c.Z);
        return new(0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
            1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s, 0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    /// <summary>The sunlit part of a hull: the upper quarter of its pixels in the client is at least this bright with a white sun
    /// (<c>hulls</c> measures it: fighter, scout, bomber, miner 0.13 to 0.28), here in the sector's own light over native's
    /// ambient of 0.25.</summary>
    private static float LitHull(SectorLook look)
    {
        var light = new Vector3(MathF.Sqrt(look.SunColour.X), MathF.Sqrt(look.SunColour.Y), MathF.Sqrt(look.SunColour.Z));
        return Luminance(Vector3.Min(light * 0.75f + new Vector3(0.25f), Vector3.One) * MathF.Sqrt(SkyLimits.LitHull) * 1.103f);   // 0.13 of luminance is 0.398 displayed
    }

    public static Reading Read(DataClusterIGC cluster, int size, int workers)
    {
        var look = SectorLook.From(cluster);
        var sky = ProceduralSky.Create(look, size, workers, cloudsOnly: true)!;
        var lums = new List<float>(size * size * 6);
        var broad = new List<float>(size * size * 6);
        var field = new SkyField(look);
        float usual = field.ShoulderAt(-look.CloudDirection);
        float red = 0; int bright = 0;
        var seen = new HashSet<uint>(); var print = new Vector3[6 * 16]; var hits = new int[6 * 16];
        for (int f = 0; f < 6; f++)
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    uint raw = sky.Faces[f][(y + ProceduralSky.Border) * sky.Stride + x + ProceduralSky.Border];
                    var c = ProceduralSky.Unpack(raw);
                    float l = Luminance(c);
                    lums.Add(l);
                    var (m, r, d) = ProceduralSky.Sides[f];
                    if (field.ShoulderAt(Vector3.Normalize(m + r * ((2 * x + 1f) / size - 1) + d * ((2 * y + 1f) / size - 1))) <= usual) broad.Add(l);
                    if (l > SkyLimits.BrightLuminance) bright++;
                    red = Math.Max(red, c.X - Math.Max(c.Y, c.Z));
                    if (l > 0.004f) seen.Add(raw & 0xFFFCFCFC);
                    int cell = f * 16 + y * 4 / size * 4 + x * 4 / size; print[cell] += c; hits[cell]++;
                }
        lums.Sort(); broad.Sort();
        float top = lums[(int)(lums.Count * 0.9999f)];
        // A circle ten degrees wide is 0.2 % of the sky: the brightest place that can be the background of a ship.
        float patch = broad[(int)(broad.Count * 0.998f)];
        var labs = seen.Select(raw => Lab(ProceduralSky.Unpack(raw))).ToArray();
        float nearest = float.MaxValue; string worst = "";
        foreach (var (name, colour) in Markers)
        {
            var lab = Lab(colour);
            foreach (var other in labs)
                if (Vector3.Distance(lab, other) < nearest) (nearest, worst) = (Vector3.Distance(lab, other), name);
        }
        for (int i = 0; i < print.Length; i++) print[i] = Lab(print[i] / hits[i]);
        return new(cluster.ClusterId, cluster.Name ?? "", look, top, 100f * bright / lums.Count, red, Contrast(LitHull(look), patch), nearest, worst, print);
    }

    /// <summary>SU1 — sky, sun and the light over the scene together, from <see cref="SunLimits.ClearDegrees"/> on: the same limits as for the sky alone
    /// (shared rule 5). Every place of the sky counts, so the cloud next to the sun is in it.</summary>
    public static (float Bright, float Red, float Hull, float Marker, string Worst) WithSun(DataClusterIGC cluster, SunGlare glare, int size = 64)
        => WithSun(ProceduralSky.Create(SectorLook.From(cluster), size, 1, cloudsOnly: true)!, glare);

    /// <summary>The same measurement over a sky that is already computed (TF9: the tests share one small sky
    /// per sector). The faces do not depend on the star field or the thread count, so this gives the numbers
    /// <see cref="WithSun(DataClusterIGC, SunGlare, int)"/> gives for the same sector.</summary>
    public static (float Bright, float Red, float Hull, float Marker, string Worst) WithSun(ProceduralSky sky, SunGlare glare)
    {
        var look = sky.Look;
        int size = sky.Size;
        var lums = new List<float>(); var broad = new List<float>(); var seen = new HashSet<int>(); float red = 0;
        var field = new SkyField(look);
        float usual = field.ShoulderAt(-look.CloudDirection);
        for (int f = 0; f < 6; f++)
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var (m, r, d) = ProceduralSky.Sides[f];
                    var toward = Vector3.Normalize(m + r * ((2 * x + 1f) / size - 1) + d * ((2 * y + 1f) / size - 1));
                    float degrees = MathF.Acos(Math.Clamp(Vector3.Dot(toward, look.SunDirection), -1f, 1f)) * 180f / MathF.PI;
                    if (look.HasSun && degrees < SunLimits.ClearDegrees) continue;
                    var c = ProceduralSky.Unpack(sky.Faces[f][(y + ProceduralSky.Border) * sky.Stride + x + ProceduralSky.Border]);
                    if (look.HasSun)
                    {
                        c += look.Sun.Shown(degrees, glare);
                        c += (Vector3.One - Vector3.Min(c, Vector3.One)) * look.Sun.Glow * (SunLimits.Veil(look.Sun) * SunLimits.GlowShare(glare) * SunProfile.Veil(degrees));
                    }
                    c = Vector3.Min(c, Vector3.One);
                    lums.Add(Luminance(c));
                    if (field.ShoulderAt(toward) <= usual) broad.Add(lums[^1]);
                    red = Math.Max(red, c.X - Math.Max(c.Y, c.Z));
                    seen.Add((int)(c.X * 63) << 12 | (int)(c.Y * 63) << 6 | (int)(c.Z * 63));
                }
        lums.Sort(); broad.Sort();
        var labs = seen.Select(k => Lab(new Vector3(k >> 12, k >> 6 & 63, k & 63) / 63f)).ToArray();
        var worst = Markers.Select(m => (Distance: labs.Min(l => Vector3.Distance(l, Lab(m.Colour))), m.Name)).Min();
        return (lums[(int)(lums.Count * 0.9999f)], red, Contrast(LitHull(look), broad[(int)(broad.Count * 0.998f)]), worst.Distance, worst.Name);
    }

    /// <summary>SK3B — distance from the nearest marker colour to any of these pixels.</summary>
    public static float Nearest(IEnumerable<Vector3> pixels, float dim)
    {
        var labs = pixels.Select(c => { c = Vector3.Min(c * dim, Vector3.One) * 63f; return (int)c.X << 12 | (int)c.Y << 6 | (int)c.Z; }).Distinct()
            .Select(k => Lab(new Vector3(k >> 12, k >> 6 & 63, k & 63) / 63f)).ToArray();
        return Markers.Min(m => labs.Min(l => Vector3.Distance(l, Lab(m.Colour))));
    }

    /// <summary>How different two skies look: the mean colour distance over 96 parts of the sphere, against the light both have.</summary>
    public static float Apart(Reading a, Reading b)
    {
        float apart = 0, light = 0;
        for (int i = 0; i < a.Print.Length; i++) { apart += Vector3.Distance(a.Print[i], b.Print[i]); light += (a.Print[i].Length() + b.Print[i].Length()) / 2; }
        return apart / light;
    }

    public static int Run(string art, string[] maps, bool rows, int size = 128)
    {
        bool good = true; int sectors = 0;
        var all = new List<Reading>(); var links = new List<(float Apart, string Text)>();
        foreach (string map in maps)
        {
            var data = MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, map + ".igc")));
            var readings = data.Clusters.AsParallel().AsOrdered().WithDegreeOfParallelism(8).Select(c => Read(c, size, 1)).ToArray();
            sectors += readings.Length; all.AddRange(readings);
            if (rows)
            {
                Console.WriteLine($"\n{map}\n| sector | family | brightest | bright part | red lead | hull contrast | nearest marker | ok |\n|---|---|---|---|---|---|---|---|");
                foreach (var r in readings)
                    Console.WriteLine($"| {r.Id} {r.Name} | {r.Look.Family} | {r.Bright:0.000} | {r.BusyPercent:0.0} % | {r.Red:0.00} | {r.Hull:0.0} | {r.Marker:0.00} {r.Worst} | {(r.Good ? "yes" : "NO")} |");
            }
            else foreach (var r in readings.Where(r => !r.Good)) Console.WriteLine($"over the limit: {map} {r.Id} {r.Name}: {r.Bright:0.000} {r.BusyPercent:0.0} % red {r.Red:0.00} hull {r.Hull:0.0} marker {r.Marker:0.00} {r.Worst}");
            good &= readings.All(r => r.Good);
            var sectorOf = data.Warps.ToDictionary(w => w.WarpId, w => w.ClusterId);
            foreach (var pair in data.Warps.Where(w => sectorOf.ContainsKey(w.DestinationId)).Select(w => (A: Math.Min(w.ClusterId, sectorOf[w.DestinationId]), B: Math.Max(w.ClusterId, sectorOf[w.DestinationId]))).Where(p => p.A != p.B).Distinct())
            {
                Reading a = readings.First(r => r.Id == pair.A), b = readings.First(r => r.Id == pair.B);
                links.Add((Apart(a, b), $"{map}: {a.Name} ({a.Look.Family}, {a.Look.CloudColour:0.00}) - {b.Name} ({b.Look.Family}, {b.Look.CloudColour:0.00})"));
            }
        }
        links.Sort();
        Console.WriteLine($"\n{maps.Length} maps, {sectors} sectors. Worst: brightest {all.Max(r => r.Bright):0.000} (limit {SkyLimits.MaxLuminance}), bright part {all.Max(r => r.BusyPercent):0.0} % ({SkyLimits.MaxBrightPercent}), "
            + $"red lead {all.Max(r => r.Red):0.00} ({SkyLimits.MaxRedLead}), hull contrast {all.Min(r => r.Hull):0.0} ({SkyLimits.MinHullContrast}), marker distance {all.Min(r => r.Marker):0.00} ({SkyLimits.MinMarkerDistance}), "
            + $"darkest sky's brightest cloud {all.Min(r => r.Bright):0.000}");
        Console.WriteLine($"{links.Count} pairs of linked sectors. Least different (0 = same, {SkyLimits.MinNeighbourDifference} is the limit):");
        foreach (var (apart, text) in links.Take(8)) Console.WriteLine($"  {apart:0.00} {text}");
        good &= links.Count == 0 || links[0].Apart >= SkyLimits.MinNeighbourDifference;
        Console.WriteLine(good ? "SK1_MEASURE_OK" : "SK1_MEASURE_FAILED");
        return good ? 0 : 1;
    }
}
