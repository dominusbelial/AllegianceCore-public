using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Allegiance.Tools.HullParts;

namespace Allegiance.Core.Tests;

/// <summary>MA044B — the rule that names collision parts, and the list for three ships
/// (<c>data/hull-parts/ma044-parts.json</c>) against the stock core.</summary>
public sealed class MA044BHullPartTests
{
    // ── the rule, on made-up ships of radius 100 ─────────────────────────────

    private static PartMeasure Part(int index, double share, double[] engines, double[] weapons)
        => new(index, default, default, share, engines, weapons);

    private static PartName[] Names(params PartMeasure[] parts) => HullPartRule.Name(parts, 100);

    [Fact]
    public void A_part_is_named_by_the_only_kind_of_point_it_holds()
        => Assert.Equal([PartName.Engine, PartName.Weapon, PartName.Body],
            Names(Part(0, .4, [-3], [80]), Part(1, .2, [90], [4]), Part(2, .4, [50], [40])));

    [Fact]
    public void Both_kinds_in_one_part_are_unknown()
        => Assert.Equal([PartName.Unknown, PartName.Body], Names(Part(0, .4, [-3], [-3]), Part(1, .4, [50], [50])));

    [Theory]
    [InlineData(5, PartName.Engine)]        // within 5 %
    [InlineData(5.1, PartName.Unknown)]     // near, but not near enough to be sure
    [InlineData(10, PartName.Unknown)]
    [InlineData(10.1, PartName.Body)]       // too far to mean anything
    public void Distance_decides_between_clear_doubtful_and_none(double distance, PartName expected)
        => Assert.Equal(expected, Names(Part(0, .4, [distance], []), Part(1, .4, [60], []))[0]);

    [Theory]
    [InlineData(1, PartName.Unknown, PartName.Unknown)]     // as close to one part as to the other
    [InlineData(2, PartName.Engine, PartName.Body)]
    public void A_point_between_two_parts_is_clear_only_with_a_margin(double other, PartName first, PartName second)
        => Assert.Equal([first, second], Names(Part(0, .4, [0], []), Part(1, .4, [other], [])));

    [Fact]
    public void One_clear_point_is_enough_beside_a_doubtful_one()
        => Assert.Equal([PartName.Engine, PartName.Unknown], Names(Part(0, .4, [-9, 1], []), Part(1, .4, [50, 1], [])));

    [Theory]
    [InlineData(.5, PartName.Engine)]
    [InlineData(.51, PartName.Unknown)]
    public void The_main_hull_is_never_an_engine_or_weapon(double share, PartName expected)
    {
        Assert.Equal(expected, Names(Part(0, share, [0], [70]), Part(1, 1 - share, [60], [70]))[0]);
        Assert.Equal(PartName.Body, Names(Part(0, .9, [60], []), Part(1, .1, [0], []))[0]);
    }

    [Fact]
    public void A_ship_of_one_part_or_without_engine_points_stays_unknown()
    {
        Assert.Equal([PartName.Unknown], Names(Part(0, 1, [0], [])));
        Assert.Equal([PartName.Unknown], Names(Part(0, 1, [80], [])));
        Assert.Equal([PartName.Weapon, PartName.Unknown], Names(Part(0, .3, [], [0]), Part(1, .3, [], [70])));
    }

    [Fact]
    public void Distance_to_a_convex_part_is_negative_inside_and_measured_to_faces_edges_and_corners()
    {
        var box = new ConvexPart([.. from x in new[] { -1f, 1f } from y in new[] { -2f, 2f } from z in new[] { -3f, 3f } select new Vector3(x, y, z)]);
        Assert.Equal(-1, box.Distance(Vector3.Zero), 5);
        Assert.Equal(0, box.Distance(new(1, 0, 0)), 5);
        Assert.Equal(4, box.Distance(new(5, 0, 0)), 5);
        Assert.Equal(5, box.Distance(new(4, 6, 0)), 5);
        Assert.Equal(3, box.Distance(new(2, 4, 5)), 5);
        Assert.Equal(48, box.Volume, 3);
    }

    // ── the list for three ships ─────────────────────────────────────────────

    private sealed record ListFile(string About, string Core, ListHull[] Hulls);
    private sealed record ListHull(short HullId, string Name, string Model, float Length, float[][] EnginePoints, ListMount[] WeaponMounts, int MountsWithoutFrame, ListPart[] Parts);
    private sealed record ListMount(int Mount, string Frame, bool Turret, float[] At);
    private sealed record ListPart(int Part, string Name, string Place, double HitShare, float[] Min, float[] Max, int[] EnginePointsNear, int[] MountsNear, string ByNumbers, string ByEye, string? Reason);

    private static readonly Lazy<ListFile> List = new(() =>
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "AllegianceCore.slnx"))) folder = folder.Parent;
        string json = File.ReadAllText(Path.Combine(folder!.FullName, "data", "hull-parts", "ma044-parts.json"));
        return JsonSerializer.Deserialize<ListFile>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    });

    [Fact]
    public void Every_part_has_an_allowed_name_and_every_difference_a_reason()
    {
        Assert.Equal([162, 124, 144], List.Value.Hulls.Select(h => (int)h.HullId));
        string[] allowed = [.. Enum.GetNames<PartName>().Select(n => n.ToLowerInvariant())];
        foreach (var hull in List.Value.Hulls)
        {
            Assert.Equal(Enumerable.Range(0, hull.Parts.Length), hull.Parts.Select(p => p.Part));
            Assert.InRange(hull.Parts.Sum(p => p.HitShare), 99.5, 100.5);
            foreach (var part in hull.Parts)
            {
                Assert.All([part.Name, part.ByNumbers, part.ByEye], n => Assert.Contains(n, allowed));
                Assert.NotEmpty(part.Place);
                if (part.ByNumbers == part.ByEye) { Assert.Equal(part.ByEye, part.Name); Assert.Null(part.Reason); }
                else Assert.False(string.IsNullOrWhiteSpace(part.Reason), $"{hull.Name} part {part.Part}: the mappings differ without a reason");
            }
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_list_matches_the_hulls_of_the_stock_core()
    {
        Require.Artwork();
        var core = HullReport.LoadCore(TestArtRoot.Value);
        foreach (var hull in List.Value.Hulls)
        {
            var real = HullReport.Read(TestArtRoot.Value, core.HullTypes[hull.HullId])!;
            Assert.Equal((hull.Name, hull.Model, hull.Length), (real.Hull.Name, real.Hull.ModelName, real.Hull.Length));
            Assert.Equal(hull.MountsWithoutFrame, real.MountsWithoutFrame);
            Assert.Equal(hull.EnginePoints.Length, real.Engines.Length);
            for (int i = 0; i < real.Engines.Length; i++) Same(hull.EnginePoints[i], real.Engines[i] * real.Scale);
            Assert.Equal(hull.WeaponMounts.Select(m => (m.Mount, m.Frame, m.Turret)), real.Weapons.Select(w => (w.Index, w.Frame, !w.Fixed)));
            var muzzles = HullWeaponPositions.Compute(real.Hull, real.Cvh);             // where the server fires from
            foreach (var mount in hull.WeaponMounts) Same(mount.At, muzzles[mount.Mount]);

            // The boxes come from the shape the server tests, not from the tool's own reading of the file.
            var body = new Collider(null, Vector3.Zero, Vector3.Zero, Orientation.Identity, real.Cvh, 0.5f * real.Hull.Length, false);
            Assert.Equal(hull.Parts.Length, real.Cvh.Hulls.Count);
            foreach (var part in hull.Parts)
            {
                float Reach(float x, float y, float z) => body.GetHullExtreme(part.Part, new(x, y, z)) * new Vector3(x, y, z);
                Same(part.Max, new(Reach(1, 0, 0), Reach(0, 1, 0), Reach(0, 0, 1)));
                Same(part.Min, new(-Reach(-1, 0, 0), -Reach(0, -1, 0), -Reach(0, 0, -1)));
                var measured = real.Parts[part.Part];
                double near = HullPartRule.Limits.Near * real.Cvh.Radius;
                Assert.Equal(part.EnginePointsNear, Enumerable.Range(0, real.Engines.Length).Where(i => measured.EngineDistances[i] <= near));
                Assert.Equal(part.MountsNear, Enumerable.Range(0, real.Weapons.Length).Where(i => measured.WeaponDistances[i] <= near).Select(i => real.Weapons[i].Index));
                Assert.Equal(part.ByNumbers, real.Names[part.Part].ToString().ToLowerInvariant());
            }
        }

        static void Same(float[] listed, Vector3 real)
        {
            Assert.Equal(3, listed.Length);
            Assert.InRange((new Vector3(listed[0], listed[1], listed[2]) - real).Length(), 0, 0.1);     // listed to one decimal
        }
    }

    /// <summary>The reason given for the Bomber's side pod: it is the cockpit (native <c>Igc/hullTypeIGC.cpp:80-81</c>).</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_bombers_side_pod_holds_the_cockpit_point()
    {
        Require.Artwork();
        var bomber = HullReport.Read(TestArtRoot.Value, HullReport.LoadCore(TestArtRoot.Value).HullTypes[124])!;
        var frame = bomber.Cvh.Frames.Single(f => f.Name == "cockpt").Position;
        var cockpit = HullPartFacts.Measure(bomber.Cvh, [new(-frame.X, frame.Y, frame.Z)], []);
        Assert.Equal([false, false, true], cockpit.Select(p => p.EngineDistances[0] <= 0));
    }
}
