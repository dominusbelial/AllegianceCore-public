using System.Numerics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Tools.MdlToGlb;

/// <summary>SK2 — the views and numbers for the sky's light on hulls, with SK1's client, views and limits.</summary>
internal static class SkyLit
{
    private static readonly float[] Distances = [250f, 800f, 2000f];
    private const int Ships = 5;

    public static SkyLight LightOf(SectorLook look) => ProceduralSky.Create(look, ProceduralSkyRenderer.PreviewSize, 1)!.Light;

    /// <summary>A fighter, a bomber, a station and an asteroid around the middle of a view.</summary>
    private static IReadOnlyList<Body> Company(Vector3 forward) =>
    [
        new(BodyKind.Ship, "fig30", SunProof.Beside(forward, -11, -11) * 48f, Vector3.Normalize(SunProof.Beside(forward, 60, 10)), 0),
        new(BodyKind.Ship, "bom05b", SunProof.Beside(forward, 14, -9) * 110f, Vector3.Normalize(-SunProof.Beside(forward, 50, 0)), 0),
        new(BodyKind.Station, "ss24a", SunProof.Beside(forward, -20, 9) * 1500f, SunProof.Beside(forward, 120, 0)),
        new(BodyKind.Rock, "bgrnd05", SunProof.Beside(forward, 23, 10) * 420f, Vector3.Normalize(new(0.3f, 0.5f, 1f)), 48),
        new(BodyKind.Rock, "bgrnd03", SunProof.Beside(forward, 3, 13) * 900f, Vector3.Normalize(new(0.6f, 0.2f, 1f)), 40),
    ];

    /// <summary>Five fighters, each turned another way, near the brightest part of the sky and beside it.</summary>
    private static IReadOnlyList<Body> Pack(Vector3 forward, float distance) => [.. Enumerable.Range(0, Ships).Select(i =>
    {
        var (right, up) = Place(i);
        var at = SunProof.Beside(forward, right, up);
        float turn = (20f + 72f * i) * MathF.PI / 180f;
        return new Body(BodyKind.Ship, "fig30", at * distance, at * MathF.Cos(turn) + Vector3.Normalize(Vector3.Cross(at, Vector3.UnitZ)) * MathF.Sin(turn));
    })];
    private static (float Right, float Up) Place(int i) => i == 0 ? (0f, 0f) : (12f * MathF.Cos(i * MathF.PI / 2 + 0.5f), 12f * MathF.Sin(i * MathF.PI / 2 + 0.5f));

    public static int Run(string art, string[] a, Func<string, IReadOnlyList<DataClusterIGC>> sectorsOf)
    {
        string what = a[0];
        if (what == "check") { using var gl = new SkyLitGlCheck(); return gl.Check(); }
        // numbers <map>...: the light of every sector.
        if (what == "numbers")
        {
            foreach (string map in a[1..])
                foreach (string line in sectorsOf(map).AsParallel().AsOrdered().WithDegreeOfParallelism(6).Select(c =>
                {
                    var look = SectorLook.From(c); var sky = LightOf(look); var native = NativeScene.Light(c); var l = HullLight.For(native, sky);
                    var d = HullLight.Brightest(sky);
                    static string S(Allegiance.Core.Collision.Vector3 v) => $"{v.X:0.00},{v.Y:0.00},{v.Z:0.00}";
                    return $"{map} {c.ClusterId,5} {look.Family,-8} cloud {look.CloudColour:0.00} most {SkyMath.Luminance(sky.Toward(d)):0.0000} least {SkyMath.Luminance(sky.Toward(-d)):0.0000} to cloud {MathF.Acos(Math.Clamp(Vector3.Dot(d, look.CloudDirection), -1, 1)) * 57.3f:0}° | key {S(l.KeyColor)} ambient {S(l.Ambient)} raised {S(l.Sky!.Value.RaisedAmbient)} back {S(l.AltColor)} sky {S(l.Sky!.Value.Colour)}";
                })) Console.WriteLine(line);
            return 0;
        }
        string output = a[1];
        int[] size = [.. a[2].Split('x').Select(int.Parse)];
        var spider = sectorsOf(Agreed.Map);
        int Go(params Shot[] shots) => Views.Run(art, Agreed.Map, output, size[0], size[1], shots);
        var views = Agreed.Four(spider).Where(s => a.Length < 4 || a[3].Split(',').Contains(s.Name)).ToArray();
        switch (what)
        {
            // four <dir> <WxH> [names]: all four kinds of object in SK1's views: sun off and on, light off and on.
            case "four":
                return Go([.. views.SelectMany(s => new[] { false, true }.SelectMany(sun => new[] { false, true }.Select(lit =>
                    s with { Name = $"{s.Name}-sun{(sun ? 1 : 0)}-light{(lit ? 1 : 0)}", Model = null, Bodies = Company(s.Forward), Sun = sun, SkyLight = lit })))]);
            // across <dir> <WxH> [names]: the cloud stands to the left and behind the pilot, so the sides it lights are in view.
            case "across":
                return Go([.. views.SelectMany(s =>
                {
                    var cloud = SectorLook.From(spider.First(c => c.ClusterId == s.Sector)).CloudDirection;
                    var forward = SunProof.Beside(-cloud, -50, 8);
                    return new[] { false, true }.Select(lit => s with { Name = $"across-{s.Name}-{(lit ? 1 : 0)}", Forward = forward, Model = null, Bodies = Company(forward), Sun = true, SkyLight = lit });
                })]);
            // close <dir> <WxH> [names]: one object after the other, large, with the new sun.
            case "close":
                return Go([.. views.SelectMany(s => new (string Name, Body Body)[]
                {
                    ("fighter", new(BodyKind.Ship, "fig30", s.Forward * 32f, Vector3.Normalize(SunProof.Beside(s.Forward, 70, 10)))),
                    ("bomber", new(BodyKind.Ship, "bom05b", s.Forward * 62f, Vector3.Normalize(-SunProof.Beside(s.Forward, 50, 0)))),
                    ("station", new(BodyKind.Station, "ss24a", s.Forward * 900f, SunProof.Beside(s.Forward, 120, 0))),
                    ("rock", new(BodyKind.Rock, "bgrnd05", s.Forward * 150f, Vector3.Normalize(new(0.3f, 0.5f, 1f)), 48)),
                }.SelectMany(o => new[] { false, true }.Select(lit => s with { Name = $"close-{s.Name}-{o.Name}-{(lit ? 1 : 0)}", Model = null, Bodies = [o.Body], Sun = true, SkyLight = lit })))]);
            // target <dir> <WxH>: SU1's view like the target.
            case "target":
                return Go([.. new[] { "warm", "0", "1" }.Select(name => SunProof.Target("target-" + name, 1050, SectorLook.From(spider.First(c => c.ClusterId == 1050)).SunDirection) with { SkyLight = name == "1" })]);   // the first loads the models
            // reads <dir> <WxH> [names]: a fighter with its engine running, a cloaked one and a bomber of the other side.
            case "reads":
                return Go([.. views.SelectMany(s => new[] { "warm", "0", "1" }.Select(name => s with { Name = $"reads-{s.Name}-{name}", Model = null, Sun = true, SkyLight = name == "1", Bodies =
                [
                    new(BodyKind.Ship, "fig30", SunProof.Beside(s.Forward, -14, -4) * 45f, SunProof.Beside(s.Forward, 25, 8), Throttle: 1f),
                    new(BodyKind.Ship, "fig30", SunProof.Beside(s.Forward, 2, 4) * 60f, SunProof.Beside(s.Forward, 70, 0), Cloaked: true),
                    new(BodyKind.Ship, "bom05b", SunProof.Beside(s.Forward, 20, -4) * 110f, SunProof.Beside(s.Forward, 130, 0), Side: 0, Throttle: 1f),
                ] }))]);
            // contrast <dir> <WxH> <view>
            case "contrast": return Contrast(art, output, size, views);
            // cost <dir> <WxH>: 200 ships.
            case "cost":
            {
                var bright = Agreed.Four(spider).First(s => s.Name == "bright");
                var many = Enumerable.Range(0, 200).Select(i =>
                {
                    var at = SunProof.Beside(bright.Forward, -30 + 60 * (i % 20) / 19f, -18 + 36 * (i / 20) / 9f);
                    return new Body(BodyKind.Ship, i % 3 == 0 ? "fig05" : "fig30", at * (500 + 10 * i), SunProof.Beside(at, 40, 0));
                }).ToArray();
                return Views.Run(art, Agreed.Map, output, size[0], size[1], [.. new[] { false, true, false, true }.Select((lit, i) =>
                    bright with { Name = $"cost-200-{(lit ? "on" : "off")}-{i}", Model = null, Sun = true, SkyLight = lit, Bodies = many })], timing: true);
            }
        }
        Console.WriteLine($"unknown light view {what}");
        return 1;
    }

    private static int Contrast(string art, string output, int[] size, Shot[] views)
    {
        int done = Views.Run(art, Agreed.Map, output, size[0], size[1], [.. views.SelectMany(s => new[] { false, true }.SelectMany(lit =>
            Distances.Select((d, i) => s with { Name = $"c-{s.Name}-{(lit ? 1 : 0)}-{i}", Model = null, Sun = true, SkyLight = lit, Bodies = Pack(s.Forward, d) })
                .Prepend(s with { Name = $"c-{s.Name}-{(lit ? 1 : 0)}-empty", Model = null, Sun = true, SkyLight = lit })))]);
        if (done != 0) return done;
        foreach (var s in views) Table(output, s.Name);
        return 0;
    }

    /// <summary>Each pixel of a ship against the same pixel without it. The ship's pixels are those that differ with the light off or on.</summary>
    public static void Table(string folder, string view)
    {
        PngImage Load(string name) => PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, $"c-{view}-{name}.png")));
        PngImage[] empty = [Load("0-empty"), Load("1-empty")];
        for (int d = 0; d < Distances.Length; d++)
        {
            PngImage[] with = [Load($"0-{d}"), Load($"1-{d}")];
            int w = with[0].Width, h = with[0].Height;
            float focal = h / 2f / MathF.Tan(Views.FieldOfView / 2f), reach = Math.Max(6f, focal * 14f / Distances[d]);
            var rows = new List<string>[] { [], [] };
            var strong = new float[2, Ships]; var median = new float[2, Ships]; var colour = new float[2, Ships]; var light = new float[2, Ships];
            for (int i = 0; i < Ships; i++)
            {
                var (right, up) = Place(i);
                float cx = w / 2f + focal * MathF.Tan(right * MathF.PI / 180f), cy = h / 2f - focal * MathF.Tan(up * MathF.PI / 180f);
                List<float>[] c = [[], []], k = [[], []], l = [[], []];
                for (int y = (int)(cy - reach); y <= cy + reach; y++)
                    for (int x = (int)(cx - reach); x <= cx + reach; x++)
                    {
                        int at = (y * w + x) * 4;
                        if (Enumerable.Range(0, 2).All(n => Enumerable.Range(0, 3).All(p => Math.Abs(with[n].Rgba[at + p] - empty[n].Rgba[at + p]) < 6))) continue;
                        for (int n = 0; n < 2; n++)
                        {
                            Vector3 ship = Pixel(with[n].Rgba, at), sky = Pixel(empty[n].Rgba, at);
                            c[n].Add(Measure.Contrast(Measure.Luminance(ship), Measure.Luminance(sky)));
                            k[n].Add(Vector3.Distance(Measure.Lab(ship), Measure.Lab(sky)));
                            l[n].Add(Measure.Luminance(ship));
                        }
                    }
                for (int n = 0; n < 2; n++)
                {
                    c[n].Sort(); k[n].Sort();
                    if (c[n].Count == 0) continue;
                    (strong[n, i], median[n, i], colour[n, i], light[n, i]) = (c[n][c[n].Count * 9 / 10], c[n][c[n].Count / 2], k[n][k[n].Count / 2], l[n].Average());
                }
            }
            string Cell(float[,] v, string f) => $"{Enumerable.Range(0, Ships).Average(i => v[0, i]).ToString(f)} → {Enumerable.Range(0, Ships).Average(i => v[1, i]).ToString(f)} (worst ship {Enumerable.Range(0, Ships).Min(i => v[0, i]).ToString(f)} → {Enumerable.Range(0, Ships).Min(i => v[1, i]).ToString(f)})";
            Console.WriteLine($"| {view} | {Distances[d]:0} m | {Cell(strong, "0.00")} | {Cell(median, "0.00")} | {Cell(colour, "0.000")} | {Cell(light, "0.0000")} |");
        }
        static Vector3 Pixel(byte[] p, int at) => new Vector3(p[at], p[at + 1], p[at + 2]) / 255f;
    }
}
