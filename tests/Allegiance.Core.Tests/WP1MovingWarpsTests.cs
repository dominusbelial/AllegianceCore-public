using Allegiance.Core.Collision;
using Allegiance.Core.MapGen;
using Allegiance.Core.Model;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>WP1 — the warps move at the start of every game, as in native
/// (<c>Igc/missionigc.cpp:3913-3971</c>, <c>Igc/mapmakerigc.cpp:362-424</c>).</summary>
public sealed class WP1MovingWarpsTests
{
    private sealed class Site : Allegiance.Core.Sim.IIgcSite { }

    private const float Universe = 5000f;
    private const int Seeds = 1000;

    // ── The native formula, copied line by line, with the C runtime's rand() passed in. ──
    private sealed class Native(Func<int> rand, int randMax)
    {
        private float Random(float min, float max) => rand() / (float)randMax * (max * (1f - 1.1920929e-7f) - min) + min;  // zmath.h:114
        private int RandomInt(int min, int max) => min + rand() % (1 + max - min);                                       // zmath.h:125

        private Vector3 RandomPosition(float radius)   // vector.cpp:37-57
        {
            float rnd = Random(0, 1);
            if (rnd == 0) return Vector3.Zero;
            float sinPitch = Random(-1, 1);
            float cosPitch = (float)Math.Sqrt(1 - sinPitch * sinPitch);
            float yaw = Random(0, 2 * MathF.PI);
            return new Vector3((float)Math.Cos(yaw) * cosPitch, (float)Math.Sin(yaw) * cosPitch, sinPitch)
                * (radius * (float)Math.Pow(rnd, 1.0f / 3.0f));
        }

        internal (Vector3 Position, float Slot, float Bias)?[] Place(float[] radii, bool[] fixedPlace)
        {
            int count = radii.Length;
            float nWarps = count;
            var offset = Enumerable.Range(0, count).Select(i => (float)i).ToArray();
            float displacement;
            if (count > 1)
            {
                displacement = (float)Math.Sin(MathF.PI / nWarps) * 2f / 3f;
                for (int index = 0; index < count; index++)
                {
                    int swap = RandomInt(0, count - 1);
                    if (swap != index) { float t = offset[index]; offset[index] = offset[swap]; offset[swap] = t; }
                }
            }
            else displacement = 2f / 3f;
            float bias = Random(0, 2 * MathF.PI);
            var result = new (Vector3, float, float)?[count];
            for (int index = 0; index < count; index++)
            {
                float r = radii[index], angle = bias + offset[index] * (2 * MathF.PI) / nWarps;
                if (fixedPlace[index]) continue;
                var p = RandomPosition(r * displacement);
                result[index] = (new Vector3(p.X + (float)Math.Cos(angle) * r, p.Y + (float)Math.Sin(angle) * r, p.Z * 1.2f), offset[index], bias);
            }
            return result;
        }
    }

    /// <summary>Hands the port the same raw draws the native copy gets.</summary>
    private sealed class SameDraws(int seed) : IMapRandom
    {
        private readonly Random _raw = new(seed);
        internal const int Max = 1 << 24;
        internal int Rand() => _raw.Next(Max);
        public int Next() => Rand();
        public int Next(int min, int max) => min + Rand() % (max - min);
        public double NextDouble() => Rand() / (double)Max;
    }

    private static DataClusterIGC Cluster(short id) => DataClusterIGC.Decode(new byte[DataClusterIGC.Size]) with { ClusterId = id, Name = "S" + id };

    private static DataWarpIGC Warp(int id, float z = 0.6f, string name = "Gate") =>
        new((short)id, (short)id, 100, "", "", name, [7f, 8f, z], [0f, 0f, 1f], [0f, 1f, 0f, 3f], 1f, 0);

    private static Vector3 At(DataWarpIGC w) => new(w.Position[0], w.Position[1], w.Position[2]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Same_draws_give_the_native_places_and_facing(bool mapFile)
    {
        for (int n = 1; n <= 12; n++)
            for (int seed = 0; seed < 50; seed++)
            {
                // Two warps that lead to an enemy home (z 0.85) and, in a file, one fixed warp in the middle.
                var warps = Enumerable.Range(0, n).Select(i => Warp(i, i % 3 == 1 ? 0.85f : 0.6f, i == n / 2 && n > 2 ? "*Gate" : "Gate")).ToArray();
                var before = warps.ToArray();
                WarpPlacement.Place([Cluster(0)], warps, Universe, mapFile, new SameDraws(seed));
                var native = new Native(new SameDraws(seed).Rand, SameDraws.Max).Place(
                    before.Select(w => (mapFile ? 0.6f : w.Position[2]) * Universe).ToArray(),
                    before.Select(w => mapFile && w.Name[0] == '*').ToArray());
                for (int i = 0; i < n; i++)
                {
                    if (native[i] is not { } expected) { Assert.Same(before[i].Position, warps[i].Position); Assert.Equal(before[i], warps[i]); continue; }
                    Assert.True((At(warps[i]) - expected.Position).Length() < 0.05f, $"n={n} seed={seed} warp={i}: {At(warps[i])} is not {expected.Position}");
                    var forward = new Vector3(warps[i].Forward[0], warps[i].Forward[1], warps[i].Forward[2]);
                    Assert.True((forward - (-expected.Position).Normalize()).Length() < 1e-4f, "a warp faces the centre");
                    // Files lose their spin (missionigc.cpp:3968); a generated warp keeps the one it was made with.
                    Assert.Equal(mapFile ? [0f, 0f, 1f, 0f] : before[i].Rotation, warps[i].Rotation);
                }
            }
    }

    [Theory]
    [InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(8)][InlineData(12)]
    public void Thousand_seeds_spread_like_native(int n)
    {
        float r = 0.6f * Universe, step = 2 * MathF.PI / n;
        var port = new Dictionary<string, List<double>>(); var native = new Dictionary<string, List<double>>();
        var portOrder = new int[n, n]; var nativeOrder = new int[n, n];
        void Add(Dictionary<string, List<double>> to, string key, double value) =>
            (to.TryGetValue(key, out var list) ? list : to[key] = []).Add(value);
        void Measure(Dictionary<string, List<double>> to, Vector3[] p)
        {
            // One warp per seed for the shape: warps of the same sector are not independent of each other.
            Add(to, "ring", Math.Sqrt(p[0].X * p[0].X + p[0].Y * p[0].Y));
            Add(to, "height", p[0].Z);
            Add(to, "direction", Math.Atan2(p[0].Y, p[0].X));
            if (n > 1) Add(to, "spacing", (p[0] - p[1]).Length());
        }
        uint state = 1;
        for (int seed = 0; seed < Seeds; seed++)
        {
            var warps = Enumerable.Range(0, n).Select(i => Warp(i)).ToArray();
            WarpPlacement.Place([Cluster(0)], warps, Universe, true, new SeededMapRandom(seed));
            Measure(port, warps.Select(At).ToArray());
            // The port's own draws tell its order: n swaps come first, from the same seed.
            var order = Enumerable.Range(0, n).ToArray(); var again = new SeededMapRandom(seed);
            if (n > 1) for (int i = 0; i < n; i++) { int s = again.Next(0, n); (order[i], order[s]) = (order[s], order[i]); }
            float bias = (float)(again.NextDouble() * 2 * Math.PI);
            for (int i = 0; i < n; i++)
            {
                portOrder[i, order[i]]++;
                float a = bias + order[i] * step;
                var moved = At(warps[i]) - new Vector3(MathF.Cos(a) * r, MathF.Sin(a) * r, 0);
                float limit = r * (n == 1 ? 1 : MathF.Sin(MathF.PI / n)) * 2 / 3;
                double part = new Vector3(moved.X, moved.Y, moved.Z / 1.2f).Length() / limit;
                Assert.InRange(part, 0, 1.0001);
                if (i == 0) Add(port, "displacement", part);
            }

            // Microsoft's rand(), which the native server draws from.
            var fromNative = new Native(() => (int)((state = state * 214013 + 2531011) >> 16 & 0x7fff), 0x7fff)
                .Place(Enumerable.Repeat(r, n).ToArray(), new bool[n]);
            Measure(native, fromNative.Select(w => w!.Value.Position).ToArray());
            for (int i = 0; i < n; i++) nativeOrder[i, (int)fromNative[i]!.Value.Slot]++;
            var (at, slot, start) = fromNative[0]!.Value;
            var off = at - new Vector3(MathF.Cos(start + slot * step) * r, MathF.Sin(start + slot * step) * r, 0);
            Add(native, "displacement", new Vector3(off.X, off.Y, off.Z / 1.2f).Length() / (r * (n == 1 ? 1 : MathF.Sin(MathF.PI / n)) * 2 / 3));
        }
        foreach (var (key, values) in port)
        {
            double d = Distance(values, native[key]);
            Assert.True(d < 1.95 * Math.Sqrt(2.0 / Seeds), $"{key}, {n} warps: the two distributions differ by {d:0.000}");   // two-sample KS, 0.1 %
        }
        // The shuffle favours some orders, so compare it with native's counts, not with even ones.
        double chi = 0;
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
            if (portOrder[i, j] + nativeOrder[i, j] is > 0 and var sum) chi += Math.Pow(portOrder[i, j] - nativeOrder[i, j], 2) / sum;
        double df = Math.Max(1, (n - 1) * (n - 1));
        Assert.True(chi < df + 4 * Math.Sqrt(2 * df), $"order, {n} warps: chi-square {chi:0.0} for {df} degrees of freedom");
    }

    private static double Distance(List<double> a, List<double> b)
    {
        a.Sort(); b.Sort();
        double worst = 0;
        for (int i = 0, j = 0; i < a.Count && j < b.Count;)
        {
            if (a[i] <= b[j]) i++; else j++;
            worst = Math.Max(worst, Math.Abs(i / (double)a.Count - j / (double)b.Count));
        }
        return worst;
    }

    // ── Names (warpIGC.cpp:59-107) ──
    [Theory]
    [InlineData("Alderan", "Alderan", false, -1)]
    [InlineData("*Alderan", "Alderan", true, -1)]
    [InlineData("**Alderan", "*Alderan", true, -1)]
    [InlineData("*", "", true, -1)]
    [InlineData("", "", false, -1)]
    [InlineData("+Scouts:50", "Scouts(50)", false, 50)]
    [InlineData("+Scouts: 50", "Scouts( 50)", false, 50)]
    [InlineData("+Scouts", "Scouts)", false, 0)]
    [InlineData("+Scouts:-1", "Scouts(-1)", false, -1)]
    [InlineData("*+Scouts:50", "Scouts(50)", true, 0)]     // native skips the first digit here
    [InlineData("*+Scouts: 50", "Scouts( 50)", true, 50)]
    [InlineData("07:short, but tight", "07:short, but tight", false, -1)]
    public void Name_marks_read_as_native(string name, string shown, bool isFixed, float limit) =>
        Assert.Equal(new WarpName(shown, isFixed, limit), WarpName.Parse(name));

    // ── The shipped maps ──
    private static IEnumerable<(string File, MissionMap Map)> ShippedMaps()
    {
        foreach (var path in Corpus.Files)
        {
            var file = IgcReader.ParseFile(path);
            if (file.Wrapper == IgcWrapper.DataSize) yield return (Path.GetFileName(path), MissionMap.Load(file));
        }
    }

    /// <summary>AL3 — a warp inside a rock of the map file is a closed door (a port addition).</summary>
    [SkippableFact, Trait("Requires", "Artwork")]
    public void No_rock_covers_a_moved_warp_and_every_free_one_keeps_the_native_place()
    {
        Require.Artwork();
        var core = MapGenTestCore.LoadRepresentative();
        int slid = 0;
        foreach (var (file, map) in ShippedMaps())
            foreach (int seed in Enumerable.Range(1, 10))
            {
                var native = map.Warps.ToArray();
                WarpPlacement.Place(map.Clusters, native, core.Constants.FloatConstants[1], mapFile: true, new SeededMapRandom(seed));
                var ours = WarpPlacement.MoveFileWarps(map, core, new SeededMapRandom(seed)).Warps;
                for (int i = 0; i < native.Length; i++)
                {
                    bool Covered(DataWarpIGC w) => map.Asteroids.Any(r => r.ClusterId == w.ClusterId
                        && (At(r.Position) - At(w.Position)).Length() < r.Radius + w.Radius * WarpPlacement.OpenMouth - .1f);
                    if (native[i].Name.StartsWith('*') || !Covered(native[i])) { Assert.Equal(native[i].Position, ours[i].Position); continue; }
                    slid++;
                    Assert.False(Covered(ours[i]), $"{file} seed {seed} warp {ours[i].WarpId} is still covered");
                    // Same line through the middle, so its facing still holds.
                    Assert.InRange((At(native[i].Position).Normalize() - At(ours[i].Position).Normalize()).Length(), 0f, .001f);
                    Assert.Equal(native[i].Forward, ours[i].Forward);
                }
            }
        Assert.True(slid > 0, "no seed covered a warp: the test shows nothing");
        static Vector3 At(float[] p) => new(p[0], p[1], p[2]);
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Shipped_maps_move_every_warp_but_the_fixed_ones()
    {
        Require.Artwork();
        var core = MapGenTestCore.LoadRepresentative();
        var withFixed = new SortedSet<string>(StringComparer.OrdinalIgnoreCase); var crowded = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, map) in ShippedMaps())
        {
            if (map.Warps.GroupBy(w => w.ClusterId).Any(g => g.Count() > 10)) crowded.Add(file);
            foreach (int seed in new[] { 1, 2 })
            {
                var moved = WarpPlacement.MoveFileWarps(map, core, new SeededMapRandom(seed));
                Assert.Same(map.Asteroids, moved.Asteroids);
                for (int i = 0; i < map.Warps.Count; i++)
                {
                    var (was, now) = (map.Warps[i], moved.Warps[i]);
                    Assert.DoesNotContain('+', was.Name[..Math.Min(2, was.Name.Length)]);   // no shipped map limits a warp's mass
                    if (was.Name.StartsWith('*')) { withFixed.Add(file); Assert.Equal(was, now); continue; }
                    Assert.NotEqual(was.Position, now.Position);
                    Assert.Equal((was.WarpId, was.DestinationId, was.ClusterId, was.Name), (now.WarpId, now.DestinationId, now.ClusterId, now.Name));
                }
            }
        }
        Assert.Equal(["m2xhighway.igc", "XXV_simple.igc", "xxv_special.igc"], withFixed);
        Assert.Equal(["m2xibawe.igc", "map25.igc", "map25_v2.igc"], crowded);
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Mission_shows_the_name_without_its_mark()
    {
        Require.Artwork();
        var core = MapGenTestCore.LoadRepresentative();
        var map = ShippedMaps().First(m => m.File == "XXV_simple.igc").Map;
        using var mission = Mission.Assemble(core, map, [new SideSpec(0, "A", 1), new SideSpec(1, "B", 3)], new Site());
        Assert.Equal(map.Warps.Select(w => w.Name.TrimStart('*')), mission.Warps.Select(w => w.Warp.Name));
        Assert.All(mission.Warps, w => Assert.Equal(-1f, w.Warp.MassLimit));
        Assert.Contains(map.Warps, w => w.Name.StartsWith('*'));
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(MapGenType.HiLo)][InlineData(MapGenType.Star)][InlineData(MapGenType.EastWest)]
    public void Generated_maps_put_rocks_clear_of_the_moved_warps(MapGenType type)
    {
        Require.Artwork();
        var core = MapGenTestCore.LoadRepresentative();
        for (int seed = 0; seed < 5; seed++)
        {
            MissionMap Make() => MissionMapGenerator.Generate(new MapGenParams { Type = type, Teams = 2, CivIds = [1, 3], Seed = seed }, core, 0);
            var map = Make();
            Assert.Equal(map.Warps.SelectMany(w => w.Encode()), Make().Warps.SelectMany(w => w.Encode()));
            Assert.Contains(map.Warps, w => Math.Abs(w.Position[2]) > 1);
            MapGenAsteroidClearanceTests.AssertNativeClearance(core, map, $"{type} seed {seed}");
        }
    }
}
