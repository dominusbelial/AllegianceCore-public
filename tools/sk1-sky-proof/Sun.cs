using System.Numerics;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Tools.MdlToGlb;

/// <summary>SU1 — the views and numbers for the new sun, with SK1's client, sky and limits.</summary>
internal static class SunProof
{
    private const string White = "XXV_simple";

    /// <summary>A direction <paramref name="right"/> and <paramref name="up"/> degrees beside another one, as the pilot sees it.</summary>
    public static Vector3 Beside(Vector3 of, float right, float up)
    {
        var side = Vector3.Normalize(Vector3.Cross(of, Math.Abs(of.Z) > 0.98f ? Vector3.UnitY : Vector3.UnitZ));
        var top = Vector3.Cross(side, of);
        return Vector3.Normalize(of + side * MathF.Tan(right * MathF.PI / 180f) + top * MathF.Tan(up * MathF.PI / 180f));
    }

    private static Body Rock(Vector3 toward, float right, float up, float distance, float radius, string model)
        => new(BodyKind.Rock, model, Beside(toward, right, up) * distance, Vector3.Normalize(new(right, up + 0.3f, 1f)), radius);
    private static Body Ship(Vector3 toward, float right, float up, float distance, string model, float turn = 150f, byte side = 1)
    {
        var at = Beside(toward, right, up);
        return new(BodyKind.Ship, model, at * distance, Beside(at, 0, 0) * MathF.Cos(turn * MathF.PI / 180f) + Vector3.Normalize(Vector3.Cross(at, Vector3.UnitZ)) * MathF.Sin(turn * MathF.PI / 180f), 0, side);
    }

    /// <summary>The view like the target: sun in the upper right corner, rocks against it, a station and a fighter lit from its side.</summary>
    private static Shot Target(string name, short sector, Vector3 sun)
    {
        var bodies = new List<Body>
        {
            // Rocks around the sun and out to the dark side, then the station, then the fighter.
            Rock(sun, -9, -6, 900, 26, "bgrnd03"), Rock(sun, -16, -2, 1500, 30, "bgrnd05"), Rock(sun, -13, -13, 1800, 34, "bgrnd52"), Rock(sun, -22, -9, 1300, 20, "bgrnd53"),
            Rock(sun, 6, -12, 1100, 24, "bgrnd05"), Rock(sun, -3, -10, 2300, 30, "bgrnd56"), Rock(sun, 9, -19, 1500, 26, "bgrnd52"), Rock(sun, -27, 1, 1700, 34, "bgrnd55"),
            Rock(sun, -58, -1, 900, 34, "bgrnd03"), Rock(sun, -63, -8, 1500, 40, "bgrnd05"), Rock(sun, -50, 3, 1900, 40, "bgrnd52"), Rock(sun, -5, -4, 2600, 24, "bgrnd05"),
            new(BodyKind.Station, "ss24a", Beside(sun, -48, -14) * 1700f, Beside(sun, 120, 0)),
            Ship(sun, -30, -25, 42, "fig30", 25),
        };
        return new(name, sector, Beside(sun, -33, -16)) { Model = null, Bodies = bodies, Sun = true };
    }

    private static Vector3 SunOf(IReadOnlyList<DataClusterIGC> sectors, short id) => SectorLook.From(sectors.First(c => c.ClusterId == id)).SunDirection;

    public static int Run(string art, string[] a, Func<string, IReadOnlyList<DataClusterIGC>> sectorsOf)
    {
        string what = a[0];
        if (what == "check") { using var gl = new SunGlCheck(); return gl.Check(); }
        // limits <map>...: sky and sun together, from twelve degrees on.
        if (what == "limits")
        {
            bool all = true;
            Console.WriteLine("| sector | sun | brightest (0.13) | red lead (0.30) | hull contrast (1.35) | nearest marker (0.15) |\n|---|---|---|---|---|---|");
            foreach (string map in a[1..])
                foreach (var (c, r) in sectorsOf(map).AsParallel().AsOrdered().WithDegreeOfParallelism(6).Select(c => (c, Measure.WithSun(c, SunGlare.Normal))))
                {
                    bool good = r.Bright <= SkyLimits.MaxLuminance && r.Red <= SkyLimits.MaxRedLead && r.Hull >= SkyLimits.MinHullContrast && r.Marker >= SkyLimits.MinMarkerDistance;
                    all &= good;
                    var sunOf = SectorLook.From(c).Sun;
                    Console.WriteLine($"| {map} {c.ClusterId} | {sunOf.Kind} {sunOf.CoreDegrees:0.0}° | {r.Bright:0.000} | {r.Red:0.00} | {r.Hull:0.00} | {r.Marker:0.00} {r.Worst} |{(good ? "" : " OVER")}");
                }
            Console.WriteLine(all ? "SU1_LIMITS_OK" : "SU1_LIMITS_FAILED");
            return all ? 0 : 1;
        }
        string output = a[1];
        int[] size = [.. a[2].Split('x').Select(int.Parse)];
        var spider = sectorsOf(Agreed.Map);
        var sun = SunOf(spider, 1050);
        int Go(string map, params Shot[] shots) => Views.Run(art, map, output, size[0], size[1], shots);
        switch (what)
        {
            // The view like the target, in one sector or the given ones.
            case "target":
                return Go(Agreed.Map, [.. (a.Length > 3 ? a[3..].Select(short.Parse) : [1050]).Select(id => Target($"target-{id}", id, SunOf(spider, id)))]);
            // SK1's four views, flag off and on.
            case "four":
                return Go(Agreed.Map, [.. Agreed.Four(spider).SelectMany(s => new[] { s with { Name = s.Name + "-off", Sun = false }, s with { Name = s.Name + "-on", Sun = true } })]);
            // One sun of every kind of a map.
            case "kinds":
            {
                string map = a.Length > 3 ? a[3] : Agreed.Map;
                var picks = sectorsOf(map).Select(c => (Id: c.ClusterId, Look: SectorLook.From(c))).Where(c => c.Look.HasSun).GroupBy(c => c.Look.Sun.Kind).Select(g => g.First());
                return Go(map, [.. picks.Select(p => new Shot($"kind-{p.Look.Sun.Kind}", p.Id, Beside(p.Look.SunDirection, 8, -8)) { Sun = true, Offset = new(0.25f, -0.2f) })]);
            }
            // Outside the picture, at its edge, in the middle; and the three strengths.
            case "places":
                return Go(Agreed.Map, [.. new[] { ("outside", 58f, 0f), ("edge", 40f, 0f), ("middle", 0f, 0f) }.Select(p => new Shot("place-" + p.Item1, 1050, Beside(sun, p.Item2, p.Item3)) { Sun = true }),
                    .. new[] { SunGlare.Off, SunGlare.Low, SunGlare.Normal }.Select(g => new Shot("glare-" + g, 1050, Beside(sun, 8, -8)) { Sun = true, Glare = g }),
                    new Shot("glare-flag-off", 1050, Beside(sun, 8, -8)) { Sun = false }]);
            // A station covers the sun in four steps.
            case "station":
                return Go(Agreed.Map, [.. new[] { 14f, 5.5f, 3f, 0f }.Select((right, i) => new Shot($"station-{i + 1}", 1050, Beside(sun, 6, -3))
                    { Model = null, Sun = true, Bodies = [new(BodyKind.Station, "ss24a", Beside(sun, right, 0) * 1600f, Beside(sun, 120, 0))] })]);
            // Rocks against the light, close by.
            case "rocks":
                return Go(Agreed.Map, new Shot("rocks", 1050, Beside(sun, 3, -4)) { Model = null, Sun = true, Bodies = [.. Enumerable.Range(0, 14).Select(i =>
                    Rock(sun, 16 * MathF.Cos(i * 2.4f) * MathF.Sqrt((i + 1) / 14f), 11 * MathF.Sin(i * 2.4f) * MathF.Sqrt((i + 1) / 14f), 700 + 130 * i, 25 + 9 * (i % 4), new[] { "bgrnd03", "bgrnd05", "bgrnd52", "bgrnd53" }[i % 4]))] });
            // The same fighter, station and rock near and far; and a cloaked ship. All at the same angle from the sun.
            case "rims":
                return Go(Agreed.Map, new Shot("rims", 1050, Beside(sun, 0, -2)) { Model = null, Sun = true, Bodies = [
                    Ship(sun, -9, 0, 55, "fig30"), Ship(sun, -5, 5, 160, "fig30"), Ship(sun, 0, 6, 400, "fig30"), Rock(sun, 7, 3, 500, 30, "bgrnd05"), Rock(sun, 6, -5, 2000, 60, "bgrnd05"),
                    Ship(sun, 0, -7, 90, "fig30") with { Cloaked = true }] });
            // A cloaked fighter at several angles from the sun, and the same view without it, flag off and on.
            case "cloak":
            {
                IReadOnlyList<Body> hidden = [.. new[] { 0f, 4f, 9f, 18f }.Select((g, i) => Ship(sun, g * (i % 2 == 0 ? 1 : -1), i == 0 ? 0 : 3, 200, "fig30") with { Cloaked = true })];
                return Go(Agreed.Map, [.. new[] { false, true }.SelectMany(on => new[] { false, true }.Select(there => new Shot($"cloak-{(on ? "on" : "off")}-{(there ? "ship" : "none")}", 1050, sun)
                    { Model = null, Sun = on, Bodies = there ? hidden : [] }))]);
            }
            // The HUD over the sun; the style comes with the settings file.
            case "hud":
            {
                string style = a[3];
                File.WriteAllText(Environment.GetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS")!, $"{{\"Style\":\"{style}\"}}");
                int done = Go(Agreed.Map, [.. new[] { false, true }.SelectMany(on => new[] { false, true }.Select(marks => new Shot($"hud-{style}-{(on ? "on" : "off")}{(marks ? "" : "-bare")}", 1050, sun)
                    { Model = null, Hud = true, NoMarks = !marks, Sun = on, Target = 0, Bodies = Pack(sun) }))]);
                return done != 0 ? done : Marks(output, style);
            }
            // A slow turn past the sun with a rock passing in front: 210 pictures at 30 per second.
            case "film":
            {
                const int frames = 210;
                IReadOnlyList<Body> Things(int i)
                {
                    float t = i / (float)(frames - 1);
                    return [Rock(sun, 11 - 22 * t, 1.5f - 3 * t, 700, 40, "bgrnd05"), Rock(sun, -15, -9, 1500, 70, "bgrnd03"), Rock(sun, 21, 7, 1800, 80, "bgrnd52"),
                        Ship(sun, 9, -8, 110, "fig30", 60), new(BodyKind.Station, "ss24a", Beside(sun, -30, 4) * 1800f, Beside(sun, 120, 0))];
                }
                return Go(Agreed.Map, new Shot("film", 1050, sun) { Model = null, Sun = true, Bodies = Things(0), Frames = frames,
                    Film = i => (Beside(sun, 26 - 46 * i / (float)(frames - 1), -4), Things(i)) });
            }
            case "contrast": return Contrast(art, output, size, sun, a[3]);
            // cost: the sun fills the view; and 200 ships.
            case "cost":
            {
                var many = Enumerable.Range(0, 200).Select(i => Ship(sun, -30 + 60 * (i % 20) / 19f, -18 + 36 * (i / 20) / 9f, 500 + 10 * i, i % 3 == 0 ? "fig05" : "fig30")).ToArray();
                return Views.Run(art, Agreed.Map, output, size[0], size[1], [.. new[] { false, true, false, true }.SelectMany((on, i) => new Shot[]
                {
                    new($"cost-sky-{(on ? "on" : "off")}-{i}", 1050, sun) { Model = null, Sun = on }, new($"cost-200-{(on ? "on" : "off")}-{i}", 1050, sun) { Model = null, Sun = on, Bodies = many },
                })], timing: true);
            }
        }
        Console.WriteLine($"unknown sun view {what}");
        return 1;
    }

    // Around the sun, so that the ships do not stand in each other's way; the outermost at its side.
    private static float Around(int i) => (180f + (i - 4) * 72f) * MathF.PI / 180f;
    // The one that covers the sun gets a picture of its own: the glow of the whole picture is weaker there.
    private const int Parts = 3;
    private static int Part(int i) => i == 0 ? 0 : 1 + i % 2;
    private static readonly float[] Angles = [0f, 3f, 6f, 12f, 25f], Distances = [250f, 800f, 2000f];

    private static IReadOnlyList<Body> Pack(Vector3 sun) =>
    [
        Ship(sun, 0, 3, 700, "fig30"), Ship(sun, -6, -2, 350, "fig05"), Ship(sun, 5, -5, 1200, "bom05b"), Ship(sun, 12, 6, 900, "fig30", 30, 0), Ship(sun, -14, 7, 600, "fig05", 30, 0),
        Rock(sun, 18, -9, 1500, 60, "bgrnd05"),
        new(BodyKind.Missile, "", Beside(sun, 2.2f, 1) * 300f, -sun), new(BodyKind.Missile, "", Beside(sun, 8, 2) * 300f, -sun),
    ];

    /// <summary>The HUD's own pixels within ten degrees of the sun against the picture right around them.</summary>
    private static int Marks(string folder, string style)
    {
        PngImage Load(string name) => PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, $"hud-{style}-{name}.png")));
        PngImage with = Load("off"), bare = Load("off-bare"), lit = Load("on");
        int w = with.Width, h = with.Height, reach = (int)(h / 2f / MathF.Tan(Views.FieldOfView / 2f) * MathF.Tan(10f * MathF.PI / 180f));
        // Chase: the sun stands above the middle of the picture. Its middle is the brightest place without the HUD.
        var at = Enumerable.Range(0, w * h).Where(i => bare.Rgba[i * 4] + bare.Rgba[i * 4 + 1] + bare.Rgba[i * 4 + 2] > 700 && Math.Abs(i % w - w / 2) < reach).ToArray();
        int cx = (int)at.Average(i => i % w), cy = (int)at.Average(i => i / w);
        bool Mark(int i) => Enumerable.Range(0, 3).Any(k => Math.Abs(with.Rgba[i * 4 + k] - bare.Rgba[i * 4 + k]) >= 40);
        var before = new List<float>(); var after = new List<float>();
        for (int y = Math.Max(4, cy - reach); y < Math.Min(h - 4, cy + reach); y++)
            for (int x = cx - reach; x < cx + reach; x++)
            {
                if (!Mark(y * w + x)) continue;
                Vector3 a = default, b = default; int n = 0;
                for (int dy = -4; dy <= 4; dy++)
                    for (int dx = -4; dx <= 4; dx++)
                        if (!Mark((y + dy) * w + x + dx)) { a += Pixel(with, x + dx, y + dy); b += Pixel(lit, x + dx, y + dy); n++; }
                if (n < 8) continue;
                before.Add(Vector3.Distance(Measure.Lab(Pixel(with, x, y)), Measure.Lab(a / n)));
                after.Add(Vector3.Distance(Measure.Lab(Pixel(lit, x, y)), Measure.Lab(b / n)));
            }
        before.Sort(); after.Sort();
        string Text(List<float> v) => string.Join(" / ", new[] { 0.1f, 0.25f, 0.5f }.Select(q => $"{v[(int)(v.Count * q)]:0.00}"));
        Console.WriteLine($"[marks] {style}: {before.Count} pixels of HUD marks within 10° of the sun, colour distance to what is around them, weakest tenth / quarter / median: old sun {Text(before)}, new sun {Text(after)}");
        return 0;
        static Vector3 Pixel(PngImage p, int x, int y) { int i = (y * p.Width + x) * 4; return new Vector3(p.Rgba[i], p.Rgba[i + 1], p.Rgba[i + 2]) / 255f; }
    }

    /// <summary>One fighter at a time at five angles from the sun and three distances, with and without the flag. The ship's pixels
    /// are those that change when it is there; its background is the same pixels without it.</summary>
    private static int Contrast(string art, string output, int[] size, Vector3 sun, string tag)
    {
        var shots = new List<Shot>();
        foreach (bool on in new[] { false, true })
        {
            shots.Add(new Shot($"c-{on}-empty", 1050, sun) { Model = null, Sun = on });
            for (int d = 0; d < Distances.Length; d++)
                for (int part = 0; part < Parts; part++)
                    shots.Add(new Shot($"c-{on}-{d}-{part}", 1050, sun) { Model = null, Sun = on, Bodies = [.. Enumerable.Range(0, Angles.Length).Where(i => Part(i) == part).Select(i =>
                        Ship(sun, Angles[i] * MathF.Cos(Around(i)), Angles[i] * MathF.Sin(Around(i)), Distances[d], "fig30"))] });
        }
        int done = Views.Run(art, Agreed.Map, output, size[0], size[1], shots);
        if (done != 0) return done;
        Console.WriteLine($"\n{tag}: contrast of a fighter against what is behind it (luminance contrast of its strongest tenth, 1 = none / median colour distance in OKLab, 0 = none), old sun -> new sun");
        Console.WriteLine("| from the sun | " + string.Join(" | ", Distances.Select(d => $"{d:0} m")) + " |\n|---|---|---|---|");
        var before = Read(output, false); var after = Read(output, true);
        for (int i = 0; i < Angles.Length; i++)
            Console.WriteLine($"| {Angles[i]:0}° | " + string.Join(" | ", Enumerable.Range(0, Distances.Length).Select(d => $"{before[d, i].Contrast:0.0} / {before[d, i].Colour:0.00} -> {after[d, i].Contrast:0.0} / {after[d, i].Colour:0.00}")) + " |");
        return 0;

        (float Contrast, float Colour)[,] Read(string folder, bool on)
        {
            var empty = PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, $"c-{on}-empty.png")));
            var result = new (float, float)[Distances.Length, Angles.Length];
            var plain = PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, "c-False-empty.png")));
            float focal = 0;
            for (int d = 0; d < Distances.Length; d++)
            {
                PngImage[] parts = [.. Enumerable.Range(0, Parts).Select(h => PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, $"c-{on}-{d}-{h}.png"))))];
                var with = parts[0];
                focal = with.Height / 2f / MathF.Tan(Views.FieldOfView / 2f);
                for (int i = 0; i < Angles.Length; i++)
                {
                    with = parts[Part(i)];
                    // Where the ship is comes from the pictures without the glow: nothing else changes there.
                    var mask = PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, $"c-False-{d}-{Part(i)}.png")));
                    float around = Around(i), g = Angles[i];
                    float cx = with.Width / 2f + focal * MathF.Tan(g * MathF.Cos(around) * MathF.PI / 180f), cy = with.Height / 2f - focal * MathF.Tan(g * MathF.Sin(around) * MathF.PI / 180f);
                    float reach = Math.Max(5f, focal * 14f / Distances[d]);
                    // Each pixel of the ship against the same place without it. The eye finds the strongest part first.
                    var contrasts = new List<float>(); var colours = new List<float>();
                    for (int y = (int)(cy - reach); y <= cy + reach; y++)
                        for (int x = (int)(cx - reach); x <= cx + reach; x++)
                        {
                            if (x < 0 || y < 0 || x >= with.Width || y >= with.Height) continue;
                            int at = (y * with.Width + x) * 4;
                            int change = 0;
                            for (int k = 0; k < 3; k++) change = Math.Max(change, Math.Abs(mask.Rgba[at + k] - plain.Rgba[at + k]));
                            if (change < 6) continue;
                            contrasts.Add(Measure.Contrast(Of(with.Rgba, at), Of(empty.Rgba, at)));
                            colours.Add(Vector3.Distance(Measure.Lab(Pixel(with.Rgba, at)), Measure.Lab(Pixel(empty.Rgba, at))));
                        }
                    contrasts.Sort(); colours.Sort();
                    result[d, i] = contrasts.Count == 0 ? (1f, 0f) : (contrasts[contrasts.Count * 9 / 10], colours[colours.Count / 2]);
                }
            }
            return result;
            static Vector3 Pixel(byte[] p, int at) => new Vector3(p[at], p[at + 1], p[at + 2]) / 255f;
            static float Of(byte[] p, int at) => Measure.Luminance(Pixel(p, at));
        }
    }
}
