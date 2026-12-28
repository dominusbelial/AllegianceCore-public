using System.Numerics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Tools.MdlToGlb;

/// <summary>SK3B — the views and numbers for the planets, with SK1's client and limits. Needs the private pack
/// (ALLEGIANCE_REMODEL_PACK_PATH with a folder <c>planets</c>).</summary>
internal static class PlanetProof
{
    /// <summary>Sun angles of the approved stills: 0 = behind the camera.</summary>
    public static readonly (string Name, float Phase)[] Phases = [("full", 24), ("half", 88), ("crescent", 138), ("night", 163)];
    private static readonly (string World, string Picture)[] Worlds = [("ember", "nebplnt45bmp"), ("tempest", "nebplnt33bmp"), ("haven", "nebplnt09bmp"), ("rust", "nebplnt36bmp"), ("shatter", "nebplnt55bmp")];
    private const short Sector = 1053;

    /// <summary>The sector with this planet in the middle of the view and the sun where the still has it.</summary>
    public static (DataClusterIGC Cluster, Vector3 Forward) Posed(DataClusterIGC c, string picture, float phase, byte radius = 125, float elevation = 12f)
    {
        c = c with { PlanetName = picture, PlanetRadius = radius, PlanetSinLatitude = 120, LightColor = 0x00FFFFFF };
        var forward = SectorLook.From(c with { PlanetName = "nebplnt09bmp" }).Planet!.Value.Direction;
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        float p = phase * MathF.PI / 180f, e = elevation * MathF.PI / 180f;
        var sun = right * (-MathF.Sin(p) * MathF.Cos(e)) - forward * (MathF.Cos(p) * MathF.Cos(e)) + Vector3.UnitZ * (MathF.Sin(e) * (phase < 150 ? 1f : 0.3f));
        return (c with { LightDirection = [sun.X, sun.Y, sun.Z] }, forward);
    }

    public static int Run(string art, string[] a, Func<string, IReadOnlyList<DataClusterIGC>> sectorsOf)
    {
        string what = a[0];
        if (what == "table") { foreach (string map in a[1..]) Table(map, sectorsOf(map)); return 0; }
        // links <map>...: which sectors are neighbours, with their worlds.
        if (what == "links")
        {
            foreach (string map in a[1..])
            {
                var graph = MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, map + ".igc")));
                var sectorOf = graph.Warps.ToDictionary(w => w.WarpId, w => w.ClusterId);
                string Name(short id) { var c = graph.Clusters.First(x => x.ClusterId == id); return $"{c.Name.Trim()} ({SectorLook.From(c).Planet?.World.ToString() ?? "none"})"; }
                foreach (var c in graph.Clusters)
                    Console.WriteLine($"| {map} | {Name(c.ClusterId)} | {string.Join(", ", graph.Warps.Where(w => w.ClusterId == c.ClusterId && sectorOf.ContainsKey(w.DestinationId)).Select(w => Name(sectorOf[w.DestinationId])).Distinct())} |");
            }
            return 0;
        }
        // pictures <dir>: the original planet pictures, to choose the worlds by. Original art: never into the repository.
        if (what == "pictures")
        {
            Directory.CreateDirectory(a[1]);
            foreach (string file in Directory.GetFiles(art, "nebplnt*bmp.mdl"))
            {
                byte[] data = File.ReadAllBytes(file);
                if (data.Length < 4 || BitConverter.ToUInt32(data) != MdlTextureDecoder.MdlMagic) continue;   // the others name a PNG that lies beside them
                var picture = MdlTextureDecoder.Decode(data, flipVertical: false);
                for (int i = 3; i < picture.Rgba.Length; i += 4) picture.Rgba[i] = 255;
                File.WriteAllBytes(Path.Combine(a[1], Path.GetFileNameWithoutExtension(file) + ".png"), PngCodec.Encode(picture.Width, picture.Height, picture.Rgba));
            }
            return 0;
        }
        // check gl | check client: what the test suite runs, with a pack of plain colours.
        if (what == "check")
        {
            string work = Directory.CreateTempSubdirectory("sk3b-").FullName;
            try
            {
                if (a[1] == "client") return Client(art, sectorsOf, work);
                string[] shipped = ["m2xspiderw", "XXV_simple", "training_1", "training_3", "training_5", "training_6", "training_nan"];
                using var gl = new PlanetGlCheck();
                return gl.Check(work, shipped.SelectMany(m => sectorsOf(m).Select(c => (m, c))).ToArray());
            }
            finally { Directory.Delete(work, recursive: true); }
        }
        // same: checksums of the three worlds of SK3B, to compare two builds.
        // speed <world>...: the time of the planet alone.
        // cut <world> <dir>: cut-outs of a 4K picture.
        if (what is "same" or "speed" or "cut")
        {
            using var gl = new PlanetSame();
            string from = PlanetPack.Find(Environment.GetEnvironmentVariable("ALLEGIANCE_REMODEL_PACK_PATH"))!;
            var sector = sectorsOf(Agreed.Map).First(c => c.ClusterId == Sector);
            return what == "same" ? gl.Print(from, sector) : what == "cut" ? gl.Cut(from, sector, a[1], a[2]) : gl.Speed(from, sector, a[1..]);
        }
        string output = a[1];
        int[] size = [.. a[2].Split('x').Select(int.Parse)];
        string[] only = a.Length > 3 ? a[3].Split(',') : [.. Worlds.Select(w => w.World)];
        var home = sectorsOf(Agreed.Map).First(c => c.ClusterId == Sector);
        var worlds = Worlds.Where(w => only.Contains(w.World)).ToArray();
        bool fast = Environment.GetEnvironmentVariable("SK3B_FAST") == "1";
        int Go(params Shot[] shots) => Views.Run(art, Agreed.Map, output, size[0], size[1], shots);
        Shot View(string name, string picture, float phase, byte radius = 125)
        {
            var (cluster, forward) = Posed(home, picture, phase, radius);
            return new Shot(name, Sector, forward) { Model = null, Sun = true, SkyLight = true, Planet = true, Cluster = cluster, Turned = 0, Clock = 50, Dim = Environment.GetEnvironmentVariable("SK3B_DIM") is { } dim ? float.Parse(dim) : null, SmallSkyIsEnough = fast };
        }
        switch (what)
        {
            // stills <dir> <WxH> [worlds]: the four approved angles.
            case "stills": return Go([.. worlds.SelectMany(w => Phases.Select(p => View($"{w.World}-{p.Name}", w.Picture, p.Phase)))]);
            // same-size <dir> <WxH> [worlds]: the four angles with the globe as large as in the stills, and their close view (its middle: the stills' lens is longer).
            case "same-size":
                return Go([.. worlds.SelectMany(w => Phases.Select(p => View($"{w.World}-{p.Name}", w.Picture, p.Phase, 167)).Append(View($"{w.World}-close", w.Picture, 74, 238) is var near ? near with { Forward = SunProof.Beside(near.Forward, -12, 20) } : null!))]);
            // scenes <dir> <WxH> [worlds]: each world behind a station and from the cockpit with the HUD, in the brightness of the game.
            // ALLEGIANCE_HUD_SETTINGS chooses Classic or Modern.
            case "scenes":
                return Go([.. worlds.SelectMany(w =>
                {
                    var v = View(w.World, w.Picture, 62);
                    var aside = SunProof.Beside(v.Forward, 6, -4);
                    return new[]
                    {
                        v with { Name = w.World + "-station", Forward = aside, Bodies =
                        [
                            new(BodyKind.Station, "ss24a", SunProof.Beside(aside, 8, -5) * 1000f, SunProof.Beside(v.Forward, 120, 0)),
                            new(BodyKind.Ship, "fig30", SunProof.Beside(aside, -10, 2) * 70f, Vector3.Normalize(SunProof.Beside(v.Forward, 60, 10)), 0),
                        ] },
                        v with { Name = w.World + "-cockpit", Forward = aside, Hud = true, Inside = true, Bodies =
                        [
                            new(BodyKind.Ship, "fig30", SunProof.Beside(v.Forward, -9, 3) * 180f, SunProof.Beside(v.Forward, 70, 5)),
                            new(BodyKind.Ship, "fig05", SunProof.Beside(v.Forward, 5, 5) * 500f, SunProof.Beside(v.Forward, -60, 5)),
                            new(BodyKind.Ship, "bom05b", SunProof.Beside(v.Forward, 1, -7) * 900f, SunProof.Beside(v.Forward, 120, 0)),
                        ], Target = 0 },
                    };
                })]);
            // sizes <dir> <WxH>: three sectors of the map as they are, with the planet at native's size and larger.
            case "sizes":
                return Go([.. new (short Id, byte Radius)[] { (1050, 125), (1050, 200), (1050, 255), (1052, 125), (1052, 200), (1052, 255), (1057, 125), (1057, 200), (1057, 255) }.Select(n =>
                {
                    var c = sectorsOf(Agreed.Map).First(s => s.ClusterId == n.Id) with { PlanetRadius = n.Radius };
                    var planet = SectorLook.From(c).Planet!.Value;
                    return new Shot($"size-{n.Id}-{n.Radius}", n.Id, SunProof.Beside(planet.Direction, 9, -5)) { Sun = true, SkyLight = true, Planet = true, Cluster = c, SmallSkyIsEnough = fast, Fill = 0.14f };
                })]);
            // sectors <dir> <WxH> <map's sector names, by comma>: SK3D, sectors of the map just as a player finds them.
            case "sectors":
                return Go([.. a[3].Split(',').Select(n =>
                {
                    var c = sectorsOf(Agreed.Map).First(s => s.Name.Trim().Equals(n, StringComparison.OrdinalIgnoreCase));
                    return new Shot("sector-" + n.ToLowerInvariant(), c.ClusterId, SunProof.Beside(SectorLook.From(c).Planet!.Value.Direction, 7, -4)) { Sun = true, SkyLight = true, Planet = true, SmallSkyIsEnough = fast, Fill = 0.14f };
                })]);
            // clip <dir> <WxH> <world>: seven seconds; the turn runs 24 times and the clouds and lightning 3 times as fast as in the game.
            case "clip":
            {
                var v = View(a[3], worlds[0].Picture, a[3] == "ember" ? 100 : 84);
                return Go(v with { Name = "f", Frames = 168, Turned = -12, TurnPerFrame = 24 / 167.0, ClockSpeed = 30 / 24.0 * 3, Film = _ => (v.Forward, []) });
            }
            // cost <dir> <WxH> <world>: frame times without and with the planet, one third of the view, twice each; then the cheap form.
            case "cost":
            {
                var v = View("cost", worlds[0].Picture, 60, 168) with { SmallSkyIsEnough = false };
                return Views.Run(art, Agreed.Map, output, size[0], size[1], [.. new[] { ("warm", true, false), ("off", false, false), ("on", true, false), ("off2", false, false), ("on2", true, false), ("off-low", false, true), ("on-low", true, true) }
                    .Select(n => v with { Name = "cost-" + n.Item1, Planet = n.Item2, Effects = n.Item3 ? EffectsDetail.Low : EffectsDetail.High })], timing: true);
            }
            // close <dir> <WxH> <world> <phase> <radius> <turned>: one large globe, to look at the maps themselves.
            case "close": return Go(View($"{a[3]}-close", worlds[0].Picture, float.Parse(a[4]), byte.Parse(a[5])) with { Turned = double.Parse(a[6]) });
            // limits <dir with stills> <WxH> [worlds]: SK1's limits on the planet's own pixels, at several brightnesses.
            case "limits":
                foreach (var (world, _) in worlds) foreach (var (phase, _) in Phases) Limits(output, world, phase);
                return 0;
            // contrast <dir> <WxH> [worlds]: fighters in front of day side, line and night side; the map's picture, the approved look and the game's.
            case "contrast":
            {
                var shots = new List<Shot>();
                foreach (var (world, picture) in worlds)
                    foreach (string kind in Kinds)
                    {
                        var pose = View($"c-{world}-{kind}-empty", picture, 88) with { PlanetPicture = kind == "picture", Dim = kind == "approved" ? 1f : null };
                        shots.Add(pose);
                        for (int d = 0; d < Distances.Length; d++)
                            shots.Add(pose with { Name = $"c-{world}-{kind}-{d}", Bodies = Pack(pose.Forward, Distances[d], kind == "picture" ? 0.33f : 1f) });
                    }
                int done = Go([.. shots]);
                if (done == 0) foreach (var (world, _) in worlds) Contrast(output, world, Kinds, Place);
                return done;
            }
            // ring <dir> <WxH>: SK3D, fighters in front of Shatter's ring and at the same places in an empty sky; and how bright its rocks are.
            case "ring":
            {
                var shots = new List<Shot>();
                foreach (string kind in RingKinds)
                {
                    var pose = View($"c-ring-{kind}-empty", "nebplnt55bmp", 88) with { Dim = kind == "approved" ? 1f : null };
                    if (kind == "nothing") pose = pose with { Cluster = pose.Cluster!.Value with { PlanetRadius = 0 } };
                    shots.Add(pose);
                    for (int d = 0; d < Distances.Length; d++) shots.Add(pose with { Name = $"c-ring-{kind}-{d}", Bodies = Pack(pose.Forward, Distances[d], 1f, OnRing) });
                }
                int done = Go([.. shots]);
                if (done != 0) return done;
                Contrast(output, "ring", RingKinds, OnRing);
                RingLight(output);
                return 0;
            }
            // flashes <dir> <WxH>: SK3D, sixteen seconds of Rust's night, the brightest flash of them and how large it is.
            case "flashes":
            {
                var v = View("f", "nebplnt36bmp", 150);
                int done = Go(v with { Frames = 64, ClockSpeed = 7.5, Dim = null, Film = _ => (v.Forward, []) });
                if (done == 0) Flashes(output);
                return done;
            }
        }
        Console.WriteLine($"unknown planet view {what}");
        return 1;
    }

    /// <summary>The flag in the real client: off gives the picture of a client that never had it on, and without a usable pack the map's own
    /// planet picture is there.</summary>
    private static int Client(string art, Func<string, IReadOnlyList<DataClusterIGC>> sectorsOf, string work)
    {
        int bad = 0;
        void Must(bool good, string text) { Console.WriteLine($"[check] {(good ? "ok  " : "FAIL")} {text}"); if (!good) bad++; }
        string pack = PlainPack.Write(work, _ => 200);
        File.WriteAllText(Path.Combine(pack, "haven/cloud.dds"), "damaged");
        Environment.SetEnvironmentVariable("ALLEGIANCE_REMODEL_PACK_PATH", work);
        var home = sectorsOf(Agreed.Map).First(c => c.ClusterId == Sector);
        Shot At(string name, string picture, bool? flag)
        {
            var (cluster, forward) = Posed(home, picture, 88);
            return new Shot(name, Sector, forward) { Model = null, Sun = true, Planet = flag, Cluster = cluster, Turned = 0, SmallSkyIsEnough = true };
        }
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Field(Game1 game, string name) => (typeof(Game1).GetField(name, hidden) ?? throw new MissingFieldException(name)).GetValue(game);
        string shots = Path.Combine(work, "shots");
        int done = Views.Run(art, Agreed.Map, shots, 640, 360,
        [
            // The two that must be equal wait for the full sky: beside a busy desktop the first was taken over the small one.
            At("never", "nebplnt45bmp", null) with { SmallSkyIsEnough = false }, At("on", "nebplnt45bmp", true), At("off", "nebplnt45bmp", false) with { SmallSkyIsEnough = false },
            At("damaged", "nebplnt09bmp", true), At("off-2", "nebplnt45bmp", false), At("missing", "nebplnt45bmp", true),
        ], after: (game, shot) =>
        {
            var planets = (PlanetRenderer?)Field(game, "_planets"); var picture = (PlanetPoster?)Field(game, "_planetPicture");
            switch (shot.Name)
            {
                case "never" or "off" or "off-2": Must(planets is null && picture is null && Field(game, "_planetsTried") is false, $"{shot.Name}: nothing of it exists"); break;
                case "on": Must(planets is { Loaded: PlanetWorld.Ember, Settled: true } && picture is null, "on: the globe"); break;
                case "damaged": Must(planets is { Loaded: null, TextureBytes: 0 } && picture is { HasPlanet: true }, "damaged pack: the map's own picture"); break;
                case "missing": Must(planets is null && picture is { HasPlanet: true }, "no pack: the map's own picture"); break;
            }
            if (shot.Name == "off-2") Directory.Move(pack, pack + "-away");
        });
        Must(done == 0, "six views of the client");
        var (different, most) = Check.Compare(Path.Combine(shots, "never.png"), Path.Combine(shots, "off.png"));
        // The space dust near the ship is random in every run: a mote or two.
        Must(different <= 12, $"off again: the same picture as never on ({different} pixels differ, by {most} at most)");
        foreach (string name in new[] { "on", "damaged", "missing" })
            Must(Check.Compare(Path.Combine(shots, "never.png"), Path.Combine(shots, name + ".png")).Different > 2000, $"{name}: a planet is in the picture");
        Console.WriteLine(bad == 0 ? "SK3B_CLIENT_PASS" : "SK3B_CLIENT_FAIL");
        return bad == 0 ? 0 : 1;
    }

    private static readonly string[] Kinds = ["picture", "approved", "game"];
    private static readonly string[] Places = ["day side", "day/night line", "night side"];
    private static readonly float[] Distances = [250f, 800f, 2000f];

    /// <summary>Two fighters in front of each part of the half-lit globe, each turned another way.</summary>
    private static (float Right, float Up) Place(int i) => ((i / 2 - 1) * 9f + (i % 2) * 1.5f, i % 2 * 8f - 4f);
    /// <summary>SK3D — the same six in front of the ring: its left bend, before the dark side, its right bend.</summary>
    private static (float Right, float Up) OnRing(int i) => i switch { 0 => (-24.2f, -12.7f), 1 => (-12.7f, -15.8f), 2 => (9.3f, -9.1f), 3 => (15.9f, -5.4f), 4 => (26.2f, 3f), _ => (22.5f, -1.5f) };
    private static readonly string[] RingKinds = ["nothing", "approved", "game"];
    private static IReadOnlyList<Body> Pack(Vector3 forward, float distance, float spread, Func<int, (float Right, float Up)>? place = null) => [.. Enumerable.Range(0, 6).Select(i =>
    {
        var (right, up) = (place ?? Place)(i);
        var at = SunProof.Beside(forward, right * spread, up * spread);
        float turn = (20f + 72f * i) * MathF.PI / 180f;
        return new Body(BodyKind.Ship, "fig30", at * distance, at * MathF.Cos(turn) + Vector3.Normalize(Vector3.Cross(at, Vector3.UnitZ)) * MathF.Sin(turn));
    })];

    private static Vector3 Pixel(byte[] p, int at) => new Vector3(p[at], p[at + 1], p[at + 2]) / 255f;

    private static void Contrast(string folder, string world, string[] kinds, Func<int, (float Right, float Up)> spot)
    {
        PngImage Load(string name) => PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, $"c-{world}-{name}.png")));
        foreach (string kind in kinds)
        {
            var empty = Load(kind + "-empty");
            for (int d = 0; d < Distances.Length; d++)
            {
                var with = Load($"{kind}-{d}");
                int w = with.Width, h = with.Height;
                float focal = h / 2f / MathF.Tan(Views.FieldOfView / 2f), reach = Math.Max(6f, focal * 14f / Distances[d]), spread = kind == "picture" ? 0.33f : 1f;
                var cells = new List<string>();
                for (int place = 0; place < 3; place++)
                {
                    List<float> strong = [], median = [], colour = [];
                    for (int i = place * 2; i < place * 2 + 2; i++)
                    {
                        var (right, up) = spot(i);
                        float cx = w / 2f + focal * MathF.Tan(right * spread * MathF.PI / 180f), cy = h / 2f - focal * MathF.Tan(up * spread * MathF.PI / 180f);
                        List<float> c = [], k = [];
                        for (int y = (int)(cy - reach); y <= cy + reach; y++)
                            for (int x = (int)(cx - reach); x <= cx + reach; x++)
                            {
                                int at = (y * w + x) * 4;
                                if (Enumerable.Range(0, 3).All(p => Math.Abs(with.Rgba[at + p] - empty.Rgba[at + p]) < 6)) continue;
                                Vector3 ship = Pixel(with.Rgba, at), sky = Pixel(empty.Rgba, at);
                                c.Add(Measure.Contrast(Measure.Luminance(ship), Measure.Luminance(sky)));
                                k.Add(Vector3.Distance(Measure.Lab(ship), Measure.Lab(sky)));
                            }
                        c.Sort(); k.Sort();
                        strong.Add(c.Count == 0 ? 1 : c[c.Count * 9 / 10]); median.Add(c.Count == 0 ? 1 : c[c.Count / 2]); colour.Add(k.Count == 0 ? 0 : k[k.Count / 2]);
                    }
                    cells.Add($"{strong.Min():0.0} / {median.Min():0.00} / {colour.Min():0.00}");
                }
                Console.WriteLine($"| {world} | {kind} | {Distances[d]:0} m | {string.Join(" | ", cells)} |");
            }
        }
    }

    /// <summary>The ring's own pixels: where the picture with it differs from the one without, outside the globe.</summary>
    private static void RingLight(string folder)
    {
        PngImage Load(string name) => PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, $"c-ring-{name}-empty.png")));
        var none = Load("nothing");
        float focal = none.Height / 2f / MathF.Tan(Views.FieldOfView / 2f), globe = focal * MathF.Tan(MathF.Atan(125f / 400f) * 1.05f);
        foreach (string kind in new[] { "approved", "game" })
        {
            var with = Load(kind);
            List<float> ring = [], sky = [];
            for (int y = 0; y < with.Height; y++)
                for (int x = 0; x < with.Width; x++)
                {
                    if (Vector2.Distance(new(x, y), new(with.Width / 2f, with.Height / 2f)) < globe) continue;
                    int at = (y * with.Width + x) * 4;
                    float a = Measure.Luminance(Pixel(with.Rgba, at)), b = Measure.Luminance(Pixel(none.Rgba, at));
                    sky.Add(b);
                    if (a > b + 0.01f) ring.Add(a);
                }
            ring.Sort(); sky.Sort();
            Console.WriteLine($"| ring | {kind} | {ring.Count} pixels brighter than the sky | brightest {ring[^1]:0.000}, one in a thousand {ring[(int)(ring.Count * 0.999)]:0.000}, middle {ring[ring.Count / 2]:0.000} | brightest star beside it {sky[^1]:0.000} |");
        }
    }

    private static void Flashes(string folder)
    {
        var frames = Directory.GetFiles(folder, "f*.png").Order().Select(f => PngCodec.Decode(File.ReadAllBytes(f))).ToArray();
        int w = frames[0].Width, h = frames[0].Height, lit = 0, most = 0;
        float radius = h / 2f * 125f / 400f * 0.9f / MathF.Tan(Views.FieldOfView / 2f), top = 0, over = 0;
        var light = frames.Select(_ => new float[w * h]).ToArray();
        for (int i = 0; i < frames.Length; i++)
            for (int at = 0; at < w * h; at++) light[i][at] = Measure.Luminance(Pixel(frames[i].Rgba, at * 4));
        for (int i = 0; i < frames.Length; i++)
        {
            int n = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (Vector2.Distance(new(x, y), new(w / 2f, h / 2f)) >= radius || x < w * 0.42f) continue;
                    float dark = light.Min(l => l[y * w + x]), now = light[i][y * w + x];
                    if (now - dark > over) (over, top) = (now - dark, now);
                    if (now - dark > 0.004f) n++;
                }
            if (n > 0) lit++;
            most = Math.Max(most, n);
        }
        Console.WriteLine($"| flashes | {frames.Length} pictures | in {lit} of them something flashes | brightest {top:0.000}, that is {over:0.000} more than the dark ground | at most {most} pixels lit at once |");
    }

    /// <summary>The same readings as <see cref="Measure.Read"/>, on what the client shows of the globe.</summary>
    private static void Limits(string folder, string world, string phase)
    {
        var png = PngCodec.Decode(File.ReadAllBytes(Path.Combine(folder, $"{world}-{phase}.png")));
        // Inside the smallest of the globes: at the rim stars and sky colours would count as the planet's.
        float radius = png.Height / 2f * 125f / 400f * 0.94f / MathF.Tan(Views.FieldOfView / 2f);
        var pixels = new List<Vector3>();
        for (int y = 0; y < png.Height; y++)
            for (int x = 0; x < png.Width; x++)
                if (Vector2.Distance(new(x, y), new(png.Width / 2f, png.Height / 2f)) < radius) pixels.Add(Pixel(png.Rgba, (y * png.Width + x) * 4));
        var line = new List<string>();
        foreach (float dim in new[] { 1f, 0.7f, 0.6f, 0.5f, 0.45f, 0.42f, 0.4f })
        {
            var light = pixels.Select(p => Measure.Luminance(p * dim)).Order().ToArray();
            // As for the clouds: the brightest place ten degrees wide, 0.2 % of the sky. This globe is 2.1 % of it.
            float top = light[(int)(light.Length * 0.9999f)], patch = light[(int)(light.Length * 0.905f)];
            float red = pixels.Max(p => p.X - Math.Max(p.Y, p.Z)) * dim;
            line.Add($"{dim:0.00}: {top:0.000} {Measure.Contrast(SkyLimits.LitHull, patch):0.00} {red:0.00} {Measure.Nearest(pixels, dim):0.00}");
        }
        Console.WriteLine($"{world}-{phase} (brightest, hull contrast, red lead, marker): {string.Join(" | ", line)}");
    }

    private static void Table(string map, IReadOnlyList<DataClusterIGC> sectors)
    {
        foreach (var c in sectors)
        {
            var look = SectorLook.From(c);
            string planet = look.Planet is { } p
                ? $"{p.World} | {p.HalfAngle * 360f / MathF.PI:0.0} | {180f - MathF.Acos(Math.Clamp(Vector3.Dot(p.Direction, look.SunDirection), -1, 1)) * 180f / MathF.PI:0}"
                : "none | |";
            Console.WriteLine($"| {map} | {c.ClusterId} {c.Name} | {c.PlanetName} | {c.PlanetRadius} | {planet} |");
        }
    }
}
