using System.Diagnostics;
using System.Numerics;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Tools.MdlToGlb;

string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
// The real player profile is never touched.
string work = Path.Combine(Path.GetTempPath(), "sk1-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
AppDomain.CurrentDomain.ProcessExit += (_, _) =>
{
    try { Directory.Delete(work, recursive: true); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
};
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
if (Environment.GetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS") is null) Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(work, "hud.json"));
if (Environment.GetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS") is null) Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(work, "graphics.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
IReadOnlyList<DataClusterIGC> Sectors(string map) => [.. MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, map + ".igc"))).Clusters];
switch (args[0])
{
    // sheet <map> <out.png> [around]: the clouds of every sector (no client, no hull).
    case "sheet":
    {
        var clusters = Sectors(args[1]);
        const int w = 560, h = 315, columns = 4;
        int rows = (clusters.Count + columns - 1) / columns;
        var sheet = new byte[w * columns * h * rows * 4];
        for (int i = 3; i < sheet.Length; i += 4) sheet[i] = 255;
        var clock = Stopwatch.StartNew();
        int n = 0;
        foreach (var cluster in clusters)
        {
            var look = SectorLook.From(cluster);
            var sky = ProceduralSky.Create(look, 512, 8)!;
            Console.WriteLine($"{n,2} {cluster.Name,-12} {cluster.PosterName,-8} {look.Family,-9} main {look.CloudColour:0.00}  {clock.ElapsedMilliseconds} ms");
            clock.Restart();
            Flat.View(sky, look.CloudDirection, 75f, w, h, sheet, w * columns, n % columns * w, n / columns * h);
            n++;
        }
        File.WriteAllBytes(args[2], PngCodec.Encode(w * columns, h * rows, sheet));
        break;
    }
    // views <map> <out dir> <WxH> [sector]...: the real client looking at the cloud of every sector, a fighter in front.
    case "views":
    {
        int[] size = [.. args[3].Split('x').Select(int.Parse)];
        var only = args.Skip(4).Select(short.Parse).ToArray();
        var shots = Sectors(args[1]).Where(c => only.Length == 0 || only.Contains(c.ClusterId))
            .Select(c => new Shot($"{args[1]}-{c.ClusterId}", c.ClusterId, SectorLook.From(c).CloudDirection)).ToArray();
        return Views.Run(art, args[1], args[2], size[0], size[1], shots);
    }
    // eclipse <out dir> <WxH> <seconds, 0 = a still> <clock speed> <sector> <form>:<miss, in halves of the sun>...: films or stills of a rock passing the sun.
    case "eclipse":
    {
        int[] size = [.. args[2].Split('x').Select(int.Parse)];
        int frames = (int)(30 * float.Parse(args[3])), speed = int.Parse(args[4]);
        var c = Sectors(Agreed.Map).First(s => s.ClusterId == short.Parse(args[5]));
        var look = SectorLook.From(c);
        float core = look.Sun.CoreDegrees * MathF.PI / 180f;
        var shots = args.Skip(6).Select(spec =>
        {
            var part = spec.Split(':');
            var form = Enum.Parse<SkyBodyForm>(part[0]);
            float miss = float.Parse(part[1]) * core;
            var along = Vector3.Normalize(Vector3.Cross(look.SunDirection, new Vector3(0.25f, -0.1f, 1f)));
            // Passes the sun's middle at second 2000, always at this distance from it.
            var body = new SkyBody(form, 4711 + (int)form, look.SunDirection, along, core * 1.8f, miss, 500, 1e12, 0f, 0.25f, Vector3.Normalize(new Vector3(0.3f, 0.5f, 1f)));
            var view = Vector3.Normalize(look.SunDirection - along * 0.10f - Vector3.UnitZ * 0.05f);
            if (part.Length > 3) view = -look.SunDirection;   // the side of the ship the sun lights
            return new Shot("eclipse-" + string.Join('-', part), c.ClusterId, view) { Sun = true, SkyLight = true, Eclipse = (body, 2000 - frames / 60.0 * speed + (part.Length > 2 ? float.Parse(part[2]) : 0)),
                Offset = new(-0.55f, -0.35f), Fill = 0.24f, Turn = 60f, ClockSpeed = speed, Frames = frames, Film = frames > 0 ? _ => (view, []) : null };
        }).ToArray();
        return Views.Run(art, Agreed.Map, args[1], size[0], size[1], shots);
    }
    // events <WxH>: frame times looking at the sun and at a storm, without and with the eclipse and the lightning, twice. Alone on the machine.
    case "events":
    {
        int[] size = [.. args[1].Split('x').Select(int.Parse)];
        var c = Sectors(Agreed.Map).First(s => s.ClusterId == 1050);
        var look = SectorLook.From(c);
        float core = look.Sun.CoreDegrees * MathF.PI / 180f;
        var along = Vector3.Normalize(Vector3.Cross(look.SunDirection, new Vector3(0.25f, -0.1f, 1f)));
        SkyBody Rock(SkyBodyForm form) => new(form, 4711, look.SunDirection, along, core * 1.8f, 0.3f * core, 500, 1e12, 0f, 0.25f, Vector3.UnitZ);
        var cloud = SkyStorm.PlacesOf(ProceduralSky.Create(look, 256, 8)!)[0];
        // The switches stay on once set, so the views without them come first; "far" has the rock behind the pilot.
        Shot[] shots = [new("sun-off", 1050, look.SunDirection) { Sun = true }, new("cloud-off", 1050, cloud) { Sun = true }, new("sun-off2", 1050, look.SunDirection) { Sun = true }, new("cloud-off2", 1050, cloud) { Sun = true },
            .. new[] { "", "2" }.SelectMany(n => new Shot[] { new("eclipse" + n, 1050, look.SunDirection) { Sun = true, Eclipse = (Rock(SkyBodyForm.Boulder), 2000) },
                new("swarm" + n, 1050, look.SunDirection) { Sun = true, Eclipse = (Rock(SkyBodyForm.Swarm), 2000) }, new("storm" + n, 1050, cloud) { Sun = true, Storm = 5 }, new("sprites" + n, 1050, cloud) { Sun = true, Storm = 6 } })];
        return Views.Run(art, Agreed.Map, work, size[0], size[1], shots, timing: true);
    }
    // storm <map> <out dir> <WxH> <seconds> <seed> [sector]...: a film of the lightning, looking at each storm of the sectors. Without a sector: only the list.
    // groups <map> <out dir> <WxH> <sector> <seconds, 0 = stills> <clock speed> <clock>...: the rocks around the planet from these seconds of the match on.
    case "groups":
    {
        int[] size = [.. args[3].Split('x').Select(int.Parse)];
        int frames = (int)(30 * float.Parse(args[5]));
        var c = Sectors(args[1]).First(s => s.ClusterId == short.Parse(args[4]));
        var planet = SectorLook.From(c).Planet!.Value.Direction;
        var view = Vector3.Normalize(planet + Vector3.Normalize(Vector3.Cross(planet, Vector3.UnitZ)) * -0.10f);
        return Views.Run(art, args[1], args[2], size[0], size[1], [.. args.Skip(7).Select(t => new Shot("groups-" + t, c.ClusterId, view)
        { Sun = true, SkyLight = true, Planet = true, Groups = double.Parse(t), ClockSpeed = double.Parse(args[6]), Frames = frames, Film = frames > 0 ? _ => (view, []) : null, Turn = 25f, Fill = 0.20f, Offset = new(-0.62f, -0.30f) })]);
    }
    // planets <map>: the planet of each sector, its size, and how far it stands from the sun and the cloud.
    case "planets":
        foreach (var c in Sectors(args[1]))
        {
            var look = SectorLook.From(c);
            float Degrees(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f)) * 180f / MathF.PI;
            Console.WriteLine(look.Planet is not { } p ? $"{c.ClusterId} {c.Name,-11} none"
                : $"{c.ClusterId} {c.Name,-11} {p.World,-8} {2 * p.HalfAngle * 180f / MathF.PI:0} deg wide, sun {Degrees(p.Direction, look.SunDirection):0} deg away, height {MathF.Asin(p.Direction.Z) * 180f / MathF.PI:0}, cloud {Degrees(p.Direction, look.CloudDirection):0}, {look.Family}");
        }
        return 0;
    // eclipses <map>: when, in the first hour of a match, a rock covers at least a twentieth of each sector's sun, and how much at most.
    case "eclipses":
        foreach (var c in Sectors(args[1]))
        {
            var look = SectorLook.From(c);
            var bodies = SkyBody.Of(look);
            float core = look.Sun.CoreDegrees * MathF.PI / 180f;
            var found = new List<string>();
            (int From, float Most)? open = null;
            for (int s = 0; s <= 3600; s++)
            {
                float covered = bodies.Length == 0 ? 0f : bodies.Max(b => b.Covered(s, core));
                if (covered >= 0.05f) open = (open?.From ?? s, Math.Max(open?.Most ?? 0f, covered));
                else if (open is { } o) { found.Add($"{o.From / 60}:{o.From % 60:00}-{s / 60}:{s % 60:00} {o.Most:P0}"); open = null; }
            }
            Console.WriteLine($"{c.ClusterId} {c.Name,-11} sun {look.HasSun} {look.Sun.CoreDegrees:0.00} deg, {string.Join('+', bodies.Select(b => $"{b.Form}/{b.Period:0}s"))}: {string.Join("  ", found)}");
        }
        return 0;
    // stormlight: how bright the clouds are where the storms stand.
    case "stormlight":
        foreach (var c in Sectors(args[1]))
        {
            var sky = ProceduralSky.Create(SectorLook.From(c), 256, 8)!;
            var random = new Random(1);
            float all = 0f; for (int i = 0; i < 3000; i++) all += SkyStorm.Brightness(sky, Vector3.Normalize(new(random.NextSingle() - .5f, random.NextSingle() - .5f, random.NextSingle() - .5f))) / 3000f;
            Console.WriteLine($"{c.ClusterId} {c.Name,-11} sky {all:0.000} storms " + string.Join("  ", SkyStorm.PlacesOf(sky).Select(p => {
                var v = Enumerable.Range(0, 400).Select(_ => SkyStorm.Brightness(sky, Vector3.Normalize(p + 0.22f * new Vector3(2 * random.NextSingle() - 1, 2 * random.NextSingle() - 1, 2 * random.NextSingle() - 1)))).Order().ToArray();
                return $"at {SkyStorm.Brightness(sky, p):0.00} around {v[40]:0.00}/{v[200]:0.00}/{v[360]:0.00}"; })));
        }
        return 0;
    // sprites: the same with a sprite after every stroke.
    case "storm" or "sprites":
    {
        int[] size = [.. args[3].Split('x').Select(int.Parse)];
        var only = args.Skip(6).Select(short.Parse).ToArray();
        var shots = new List<Shot>();
        foreach (var c in Sectors(args[1]))
        {
            var look = SectorLook.From(c);
            var places = SkyStorm.PlacesOf(ProceduralSky.Create(look, 256, 8)!);
            Console.WriteLine($"{c.ClusterId} {c.Name,-12} {look.Family,-9} {places.Length} storm(s)");
            // Sprites stand above the storm.
            if (args[0] == "sprites" && places.Length > 0) places[0] = Vector3.Normalize(places[0] + Vector3.UnitZ * 0.24f);
            if (Environment.GetEnvironmentVariable("STORM_PLACE") is { } which && places.Length > int.Parse(which)) places[0] = places[int.Parse(which)];
            if (only.Contains(c.ClusterId) && places.Length > 0)
                shots.Add(new Shot($"{args[0]}-{c.ClusterId}", c.ClusterId, places[0]) { Storm = int.Parse(args[5]), Frames = 30 * int.Parse(args[4]), Film = _ => (places[0], []) });
        }
        return shots.Count == 0 ? 0 : Views.Run(art, args[1], args[2], size[0], size[1], shots);
    }
    // measure [corpus | <map>...]: the readability budget for every sector. Without a name: every map we ship.
    case "measure":
    {
        string[] shipped = ["m2xspiderw", "XXV_simple", "training_1", "training_3", "training_5", "training_6", "training_nan"];
        bool corpus = args is [_, "corpus"];
        return Measure.Run(art, corpus ? [.. Directory.GetFiles(art, "*.igc").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(m => IgcReader.ParseFile(Path.Combine(art, m + ".igc")) is { Wrapper: IgcWrapper.DataSize } file && MissionMap.Load(file).Clusters.Count > 0)
            .Order(StringComparer.Ordinal)] : args.Length > 1 ? args[1..] : shipped, !corpus);
    }
    // four <out dir> <WxH> [tier]: the four agreed views (SK1, SU1 and SK2 use the same ones). Tier: procedural or black.
    case "four":
    {
        int[] size = [.. args[2].Split('x').Select(int.Parse)];
        string tier = args.Length > 3 ? args[3] : "procedural";
        return Views.Run(art, Agreed.Map, args[1], size[0], size[1], [.. Agreed.Four(Sectors(Agreed.Map)).Select(s => s with { Name = $"{s.Name}-{tier}", Tier = tier })]);
    }
    // bright <out dir> <WxH> <name>: one agreed view and the one with the sun, for combinations of graphics settings
    // (ALLEGIANCE_GRAPHICS_SETTINGS, SK1_VISUALS, SK1_BLOOM).
    case "bright":
    {
        int[] size = [.. args[2].Split('x').Select(int.Parse)];
        return Views.Run(art, Agreed.Map, args[1], size[0], size[1], [.. Agreed.Four(Sectors(Agreed.Map)).Where(s => s.Name is "bright" or "sun").Select(s => s with { Name = $"{args[3]}-{s.Name}" })]);
    }
    // switch <out dir> <WxH>: SK5, the look switch: one agreed view, original sky and new sky in turn.
    case "switch":
    {
        int[] size = [.. args[2].Split('x').Select(int.Parse)];
        var view = Agreed.Four(Sectors(Agreed.Map)).First(s => s.Name == "sun");
        return Views.Run(art, Agreed.Map, args[1], size[0], size[1], [.. new[] { "procedural", "native", "procedural", "native", "procedural" }
            .Select((tier, i) => view with { Planet = true, Name = $"switch-{i}-{tier}", Tier = tier })]);
    }
    // turn <map> <sector> <out dir> <WxH>: all the way round, then straight up and straight down.
    case "turn":
    {
        int[] size = [.. args[4].Split('x').Select(int.Parse)];
        var shots = Enumerable.Range(0, 6).Select(i => (Name: $"{i * 60:000}", D: new Vector3(MathF.Cos(i * MathF.PI / 3), MathF.Sin(i * MathF.PI / 3), 0)))
            .Append(("up", Vector3.UnitZ)).Append(("down", -Vector3.UnitZ))
            .Select(v => new Shot($"turn-{v.Item1}", short.Parse(args[2]), v.Item2) { Model = null }).ToArray();
        return Views.Run(art, args[1], args[3], size[0], size[1], shots);
    }
    // six <map> <out dir> <WxH> <sector>...: SK4, the sky in six directions: the cloud, away from it, left, right, up, down.
    case "six":
    {
        int[] size = [.. args[3].Split('x').Select(int.Parse)];
        var shots = args.Skip(4).SelectMany(id => Agreed.Six(Sectors(args[1]).First(c => c.ClusterId == short.Parse(id)))).ToArray();
        return Views.Run(art, args[1], args[2], size[0], size[1], shots);
    }
    // away <map> <sector> <out dir> <WxH> <classic|modern>: SK4, ships at 1000 and 3000 units with the HUD, looking away from the cloud.
    case "away":
    {
        int[] size = [.. args[4].Split('x').Select(int.Parse)];
        File.WriteAllText(Environment.GetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS")!, $"{{\"Style\":\"{args[5]}\"}}");
        var away = Agreed.Six(Sectors(args[1]).First(c => c.ClusterId == short.Parse(args[2])))[1];
        Vector3 f = away.Forward, right = Vector3.Normalize(Vector3.Cross(f, Vector3.UnitZ)), up = Vector3.Cross(right, f);
        Body Ship(string model, float distance, float x, float y, byte side) => new(BodyKind.Ship, model, (f + right * x + up * y) * distance, Vector3.Normalize(right - f * 0.6f), Side: side);
        Body[] ships = [Ship("fig30", 1000, -0.16f, 0.10f, 1), Ship("fig05", 1000, 0.14f, 0.06f, 1), Ship("bom05b", 1000, 0.30f, 0.20f, 0),
            Ship("fig30", 3000, -0.05f, 0.20f, 1), Ship("bom05b", 3000, 0.05f, 0.13f, 1), Ship("fig05", 3000, -0.30f, 0.16f, 0)];
        return Views.Run(art, args[1], args[3], size[0], size[1], [away with { Name = $"away-{args[2]}-{args[5]}", Hud = true, Bodies = ships, Target = 0 }]);
    }
    // dark <picture.png>...: SK4, how dark finished pictures are. Brightness = the brightest channel.
    case "dark":
        Console.WriteLine("| picture | near-black (all 6 or less) | brightness p10 | middle | p90 | p99 | middle colour |\n|---|---|---|---|---|---|---|");
        foreach (string file in args[1..])
        {
            var png = PngCodec.Decode(File.ReadAllBytes(file));
            var channels = new int[3][] { new int[256], new int[256], new int[256] }; var most = new int[256];
            for (int i = 0; i < png.Rgba.Length; i += 4)
            {
                for (int c = 0; c < 3; c++) channels[c][png.Rgba[i + c]]++;
                most[Math.Max(png.Rgba[i], Math.Max(png.Rgba[i + 1], png.Rgba[i + 2]))]++;
            }
            int count = png.Rgba.Length / 4;
            int At(int[] histogram, float share) { long sum = 0; for (int v = 0; v < 256; v++) if ((sum += histogram[v]) > share * count) return v; return 255; }
            Console.WriteLine($"| {Path.GetFileNameWithoutExtension(file)} | {100f * most[..7].Sum() / count:0.0} % | {At(most, 0.1f)} | {At(most, 0.5f)} | {At(most, 0.9f)} | {At(most, 0.99f)} | {At(channels[0], 0.5f)},{At(channels[1], 0.5f)},{At(channels[2], 0.5f)} |");
        }
        break;
    // battle <out dir> <WxH> <classic|modern>: ships of both sides with the HUD over the bright view.
    case "battle":
    {
        int[] size = [.. args[2].Split('x').Select(int.Parse)];
        File.WriteAllText(Environment.GetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS")!, $"{{\"Style\":\"{args[3]}\"}}");
        var view = Agreed.Four(Sectors(Agreed.Map)).First(s => s.Name == "bright");
        return Views.Run(art, Agreed.Map, args[1], size[0], size[1], [view with { Name = "battle-" + args[3], Hud = true, Fight = true, Fill = 0.12f, Offset = new(-0.2f, 0.15f) }]);
    }
    // check [out dir]: the tier switch, in the real client. The test suite runs this.
    case "check":
        return Check.Run(art, Sectors(Agreed.Map), args.Length > 1 ? args[1] : Path.Combine(work, "check"));
    // cost <WxH> <tier>: enter eight sectors; frame times on entering and after. Alone on the machine, once per tier.
    case "cost":
    {
        int[] size = [.. args[1].Split('x').Select(int.Parse)];
        var shots = Sectors(Agreed.Map).Take(8).Select(c => new Shot($"cost-{c.ClusterId}", c.ClusterId, SectorLook.From(c).CloudDirection) { Tier = args[2] }).ToArray();
        return Views.Run(art, Agreed.Map, work, size[0], size[1], shots, timing: true);
    }
    // glimpse <out dir> <WxH>: in front of an aleph with the look through it switched on (SK1_VISUALS=aleph.glimpse=on).
    case "glimpse":
    {
        int[] size = [.. args[2].Split('x').Select(int.Parse)];
        var map = MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, Agreed.Map + ".igc")));
        var shots = map.Warps.Where(w => w.ClusterId is 1050 or 1058).Select(w =>
        {
            var at = new Vector3(w.Position[0], w.Position[1], w.Position[2]);
            var out_ = Vector3.Normalize(new(w.Forward[0], w.Forward[1], w.Forward[2]));
            return new Shot($"glimpse-{w.ClusterId}-{w.WarpId}", w.ClusterId, -out_) { Model = null, At = at + out_ * 450f };
        }).ToArray();
        return Views.Run(art, Agreed.Map, args[1], size[0], size[1], shots);
    }
    // old-tiers <out dir> <prefix>: the same view in the three old tiers (part of check).
    case "old-tiers": return Check.OldTiers(art, Sectors(Agreed.Map), args[1], args[2]);
    // hulls <out dir>: how bright a sunlit hull is on the screen, for Measure.LitHull. White sun behind the pilot, black sky.
    case "hulls":
    {
        const string map = "XXV_simple";
        var sector = Sectors(map)[0];
        string[] models = ["fig30", "fig05", "bom05b", "utl19", "cap503"];
        var shots = models.Select(m => new Shot("hull-" + m, sector.ClusterId, -SectorLook.From(sector).SunDirection) { Model = m, Tier = "black", Fill = 0.6f, Offset = default }).ToArray();
        int done = Views.Run(art, map, args[1], 1280, 720, shots);
        foreach (string m in models)
        {
            var png = PngCodec.Decode(File.ReadAllBytes(Path.Combine(args[1], $"hull-{m}.png")));
            var light = new List<float>();
            for (int y = 180; y < 540; y++)
                for (int x = 320; x < 960; x++)
                {
                    int at = (y * png.Width + x) * 4;
                    float l = Measure.Luminance(new Vector3(png.Rgba[at], png.Rgba[at + 1], png.Rgba[at + 2]) / 255f);
                    if (l > 0.003f) light.Add(l);
                }
            light.Sort();
            Console.WriteLine($"[sk1] {m}: {light.Count} pixels, luminance p25 {light[light.Count / 4]:0.000}, median {light[light.Count / 2]:0.000}, p75 {light[light.Count * 3 / 4]:0.000}, p90 {light[light.Count * 9 / 10]:0.000}");
        }
        return done;
    }
    // bands <picture.png>...: runs of equal pixels along a line of cloud, in the upper half of the picture. Long runs are bands.
    case "bands":
        foreach (string file in args[1..])
        {
            var png = PngCodec.Decode(File.ReadAllBytes(file));
            var runs = new List<int>();
            for (int y = 0; y < png.Height / 2; y++)
                for (int x = 0, run = 1; x < png.Width - 1; x++, run++)
                {
                    int a = (y * png.Width + x) * 4;
                    if (png.Rgba.AsSpan(a, 3).SequenceEqual(png.Rgba.AsSpan(a + 4, 3))) continue;
                    if (png.Rgba[a] + png.Rgba[a + 1] + png.Rgba[a + 2] > 12) for (int i = 0; i < run; i++) runs.Add(run);
                    run = 0;
                }
            runs.Sort();
            Console.WriteLine($"{Path.GetFileName(file)}: half of the cloud lies in runs of {runs[runs.Count / 2]} pixels or more, a tenth in {runs[runs.Count * 9 / 10]} or more, longest {runs[^1]}");
        }
        break;
    // compare <a.png> <b.png>: how many pixels differ.
    case "compare":
        Console.WriteLine($"{Path.GetFileName(args[1])} - {Path.GetFileName(args[2])}: {Check.Compare(args[1], args[2])}");
        break;
    // sun <view> <out dir> <WxH> [...]: SU1's views and numbers (Sun.cs).
    case "sun": return SunProof.Run(art, args[1..], Sectors);
    // light <view> [...]: SK2's views and numbers (SkyLit.cs).
    case "light": return SkyLit.Run(art, args[1..], Sectors);
    // planet <view> [...]: SK3B's views and numbers (Planet.cs).
    case "planet": return PlanetProof.Run(art, args[1..], Sectors);
    // looks <map>: the description of every sector.
    case "looks":
        foreach (var c in Sectors(args[1]))
        {
            var look = SectorLook.From(c);
            Console.WriteLine($"{c.ClusterId} {c.Name,-12} {c.PosterName,-8} {look.Family,-8} sun {look.SunDirection:0.00} {look.HasSun} {look.SunColour:0.00} cloud {look.CloudColour:0.00} at {look.CloudDirection.X},{look.CloudDirection.Y},{look.CloudDirection.Z}; {look.Sun.Kind} glow {look.Sun.Glow:0.00} core {look.Sun.CoreDegrees:0.0} halo {look.Sun.Halo:0.00} wide {look.Sun.Wide:0.00}");
        }
        break;
    // grid <out.jpg> <cell width> <columns> picture.png[@x,y,w,h]...
    case "grid":
        using (var grid = new Grid(args[1], int.Parse(args[2]), int.Parse(args[3]), args[4..])) grid.Run();
        break;
}
return 0;

/// <summary>The views everybody compares (shared rule 8).</summary>
internal static class Agreed
{
    public const string Map = "m2xspiderw";

    /// <summary>SK4: the whole sky in six pictures. The cloud lies near the map's plane, so up and down are away from it too.</summary>
    public static Shot[] Six(DataClusterIGC sector)
    {
        var cloud = SectorLook.From(sector).CloudDirection;
        var right = Vector3.Normalize(Vector3.Cross(cloud, Vector3.UnitZ));
        return [.. new[] { ("1-cloud", cloud), ("2-away", -cloud), ("3-left", -right), ("4-right", right), ("5-up", Vector3.UnitZ), ("6-down", -Vector3.UnitZ) }
            .Select(v => new Shot($"{sector.ClusterId}-{v.Item1}", sector.ClusterId, v.Item2) { Model = null })];
    }

    public static IReadOnlyList<Shot> Four(IReadOnlyList<DataClusterIGC> sectors)
    {
        SectorLook Of(short id) => SectorLook.From(sectors.First(c => c.ClusterId == id));
        Vector3 sun = Of(1050).SunDirection;
        // The sun stands right of the middle and above it, clear of the ship.
        var beside = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, sun));
        return
        [
            new("dark", 1053, Of(1053).CloudDirection),
            new("bright", 1058, Of(1058).CloudDirection),
            new("coloured", 1059, Of(1059).CloudDirection),
            new("sun", 1050, Vector3.Normalize(sun + beside * 0.28f - Vector3.UnitZ * 0.18f)),
        ];
    }
}

/// <summary>A software view of a finished sky, for fast looks at the shapes. The proof pictures come from the real client.</summary>
internal static class Flat
{
    public static Vector3 Sample(ProceduralSky sky, Vector3 d)
    {
        for (int f = 0; f < 6; f++)
        {
            var (m, r, dn) = ProceduralSky.Sides[f];
            float k = Vector3.Dot(d, m);
            if (k <= 0) continue;
            float u = Vector3.Dot(d, r) / k, v = Vector3.Dot(d, dn) / k;
            if (Math.Abs(u) > 1.00001f || Math.Abs(v) > 1.00001f) continue;
            float x = (u + 1) * 0.5f * sky.Size - 0.5f + ProceduralSky.Border, y = (v + 1) * 0.5f * sky.Size - 0.5f + ProceduralSky.Border;
            int ix = (int)x, iy = (int)y; float fx = x - ix, fy = y - iy;
            Vector3 T(int a, int b) => ProceduralSky.Unpack(sky.Faces[f][b * sky.Stride + a]);
            return Vector3.Lerp(Vector3.Lerp(T(ix, iy), T(ix + 1, iy), fx), Vector3.Lerp(T(ix, iy + 1), T(ix + 1, iy + 1), fx), fy);
        }
        return default;
    }

    public static void View(ProceduralSky sky, Vector3 forward, float degrees, int w, int h, byte[] image, int stride, int ox, int oy)
    {
        var right = Vector3.Normalize(Vector3.Cross(forward, Math.Abs(forward.Z) > 0.95f ? Vector3.UnitX : Vector3.UnitZ));
        var up = Vector3.Cross(right, forward);
        float half = MathF.Tan(degrees * MathF.PI / 360f);
        var pixels = new Vector3[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
                pixels[y * w + x] = Sample(sky, Vector3.Normalize(forward + right * ((2f * x + 1 - w) / w * half) + up * ((h - 2f * y - 1) / w * half)));
        });
        foreach (var star in sky.Stars)
        {
            float k = Vector3.Dot(star.Direction, forward);
            if (k <= 0.05f) continue;
            float px = Vector3.Dot(star.Direction, right) / k / half * w / 2 + w / 2f, py = h / 2f - Vector3.Dot(star.Direction, up) / k / half * w / 2;
            float radius = star.Size * 0.8f;
            for (int y = (int)py - 2; y <= (int)py + 2; y++)
                for (int x = (int)px - 2; x <= (int)px + 2; x++)
                {
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    float d2 = (x + 0.5f - px) * (x + 0.5f - px) + (y + 0.5f - py) * (y + 0.5f - py);
                    pixels[y * w + x] += star.Colour * MathF.Exp(-d2 / (radius * radius)) * 0.8f;
                }
        }
        for (int i = 0; i < pixels.Length; i++)
        {
            int at = ((oy + i / w) * stride + ox + i % w) * 4;
            var c = Vector3.Clamp(pixels[i], Vector3.Zero, Vector3.One) * 255f;
            (image[at], image[at + 1], image[at + 2]) = ((byte)(c.X + 0.5f), (byte)(c.Y + 0.5f), (byte)(c.Z + 0.5f));
        }
    }
}
