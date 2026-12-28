using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>HH1 — the look of a hit that reaches the hull (<c>visuals.hullHits.look</c>): the setting and its row, sparks and arcs at the
/// place, arcs that stay on the ship, limits, cloak and cockpit. No window, no artwork: the hull is a box. That a hit the shield took shows
/// nothing is proven in the real window by <c>tools/hh1-hull-hits-proof</c>. Profiles are temporary files.</summary>
public sealed class HH1HullHitLookTests
{
    private const string Key = VisualFlags.HullHitsLookKey;
    private static readonly Vector3 Half = new(3f, 1f, 8f);
    private static readonly RayMesh Box = RayMesh.From([BoxMesh(Half)]);
    private static readonly Matrix Same = Matrix.Identity;

    private static MdlMesh BoxMesh(Vector3 half)
    {
        var positions = new List<float>(); var indices = new List<ushort>();
        for (int i = 0; i < 8; i++) positions.AddRange([(i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y, (i & 4) == 0 ? -half.Z : half.Z]);
        foreach (var (a, b, c, d) in new[] { (0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3) })
            indices.AddRange([(ushort)a, (ushort)b, (ushort)c, (ushort)a, (ushort)c, (ushort)d]);
        return new MdlMesh { Positions = [.. positions], TexCoords = new float[16], Normals = [.. positions], Indices = [.. indices] };
    }

    /// <summary>A hit from above on a ship at <paramref name="ship"/>.</summary>
    private static HullImpact Above(Vector3 ship, float strength = 0.5f, short id = 5, float pixels = 20f)
        => new(HullKind.Ship, id, ship + new Vector3(0f, 6f, 0f), Vector3.UnitY, 8f, strength, pixels);

    private static HullHitQuads Built(HullHitBursts bursts, HullFrame frame, List<Vector3>? joints = null, bool simple = false, bool inside = false, Vector3? eye = null)
    {
        var from = eye ?? frame.Centre + new Vector3(0f, 30f, 30f);
        var quads = new HullHitQuads();
        if (joints is not null) quads.OnJoint = j => joints.Add(j + from);
        quads.Build(bursts, (HullKind _, short _, out HullFrame f) => { f = frame; return true; }, from,
            Matrix.CreateLookAt(Vector3.Zero, frame.Centre - from, Vector3.UnitY), Matrix.CreatePerspectiveFieldOfView(1f, 16f / 9f, 1f, 5000f), 1080, simple, inside);
        return quads;
    }

    /// <summary>Joints of all arcs over the next frames; an arc is dark now and then.</summary>
    private static List<Vector3> Joints(HullHitBursts bursts, HullFrame frame)
    {
        var joints = new List<Vector3>();
        for (int i = 0; i < 12; i++) { Built(bursts, frame, joints); bursts.Update(1f / 60f); }
        return joints;
    }

    // ── the setting ─────────────────────────────────────────────────────

    [Fact]
    public void Classic_is_the_default_and_every_unknown_value_falls_back_to_it()
    {
        Assert.Equal(["classic", "a"], VisualFlags.Find(Key)!.Choices!);
        Assert.Equal(HullHitLook.Classic, HullHitShape.Of(null));
        Assert.Equal(HullHitLook.Classic, HullHitShape.Of(new VisualOptions()));
        foreach (string bad in new[] { "\"b\"", "7", "true", "null" })
            Assert.Equal(HullHitLook.Classic, HullHitShape.Of(JsonSerializer.Deserialize<VisualOptions>($$"""{"{{Key}}":{{bad}}}""")));
        Assert.Equal(HullHitLook.Arcs, HullHitShape.Of(JsonSerializer.Deserialize<VisualOptions>($$"""{"{{Key}}":"a"}""")));
        Assert.Equal(HullHitLook.Arcs, HullHitShape.Of(VisualOptions.Resolve(null, Key + "=a", out var warnings)));
        Assert.Empty(warnings);
    }

    [Fact]
    public void A_profile_keeps_the_choice_and_never_writes_one_nobody_made()
    {
        string folder = Directory.CreateTempSubdirectory("hh1-").FullName, path = Path.Combine(folder, "player.json");
        try
        {
            File.WriteAllText(path, """{"visuals":{"viewRange":12000}}""");
            var untouched = IntroPreferences.Load(path);
            untouched.Visuals!.SetToggle(VisualFlags.AlephGlimpseKey, false);
            untouched.Save(path);
            Assert.DoesNotContain(Key, File.ReadAllText(path));
            foreach (int look in new[] { 1, 0 })
            {
                var profile = IntroPreferences.Load(path);
                (profile.Visuals ??= new VisualOptions()).SetChoice(Key, look);
                profile.Save(path);
                Assert.Equal((HullHitLook)look, HullHitShape.Of(IntroPreferences.Load(path).Visuals));
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_options_page_has_the_row()
    {
        var options = new VisualOptions();
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, .1f, Visuals: options);
        var menu = new OptionsMenuModel();
        menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(state);
        foreach (var (look, word) in new[] { (0, "Original - "), (1, "New - ") })
        {
            options.SetChoice(Key, look);
            Assert.Contains(menu.Rows(state), r => r.Label.StartsWith("Hull hits: " + word));
        }
    }

    // ── the hit ─────────────────────────────────────────────────────────

    [Fact]
    public void A_hit_throws_sparks_outwards_from_the_plating_and_starts_arcs_there()
    {
        var bursts = new HullHitBursts();
        var ship = new HullFrame(new Vector3(500f, -80f, 900f), Same, Vector3.Zero);
        var at = bursts.Add(Above(ship.Centre), ship, Box, Same, 1f);
        Assert.Equal(0f, Vector3.Distance(at, ship.Centre + new Vector3(0f, Half.Y, 0f)), 0.01f);   // on the box, not at the server's place
        Assert.InRange(bursts.SparkCount, 8, 40);
        for (int i = 0; i < bursts.SparkCount; i++)
        {
            ref readonly var spark = ref bursts.SparkAt(i);
            Assert.True(spark.Flash || spark.Speed.Y > 0f);
            Assert.True(spark.After(0.2f).Y >= at.Y);
        }
        var joints = Joints(bursts, ship);
        Assert.True(joints.Count > 10);
        float reach = HullHitShape.Reach(HullHitShape.Unit(8f), 0.5f);
        Assert.All(joints, j =>
        {
            Assert.InRange(Vector3.Distance(j, at), 0f, reach * 1.6f);
            // On the hull: over the box's upper side, or at its edge.
            Assert.InRange(j.Y - ship.Centre.Y, -Half.Y - 0.1f, Half.Y + 1f);
        });
    }

    [Fact]
    public void Arcs_move_and_turn_with_the_ship_and_sparks_keep_its_speed()
    {
        var bursts = new HullHitBursts();
        var speed = new Vector3(120f, 0f, 0f);
        bursts.Add(Above(Vector3.Zero), new HullFrame(Vector3.Zero, Same, speed), Box, Same, 1f);
        for (int i = 0; i < bursts.SparkCount; i++) Assert.Equal(speed, bursts.SparkAt(i).Carry);
        // The ship is elsewhere now, and on its back: the arcs are on the side that was hit.
        var later = new HullFrame(new Vector3(300f, 40f, -70f), Matrix.CreateRotationZ(MathF.PI), speed);
        var joints = Joints(bursts, later);
        Assert.NotEmpty(joints);
        Assert.InRange(joints.Average(j => j.Y) - later.Centre.Y, -Half.Y - 1f, -Half.Y * 0.4f);
        Assert.All(joints, j => Assert.True(Vector3.Distance(j, later.Centre) < 9f));
    }

    [Fact]
    public void Everything_is_over_within_a_moment()
    {
        var bursts = new HullHitBursts();
        bursts.Add(Above(Vector3.Zero, 1f), new HullFrame(Vector3.Zero, Same, Vector3.Zero), Box, Same, 1f);
        for (float t = 0f; t < 0.29f; t += 0.01f) bursts.Update(0.01f);
        Assert.Equal(1, bursts.SpotCount);   // arcs live 0.3 s at least
        for (float t = 0f; t < 0.95f; t += 0.01f) bursts.Update(0.01f);
        Assert.True(bursts.Empty);
        foreach (float strength in new[] { 0f, 1f })
            foreach (float chance in new[] { 0f, 1f }) Assert.InRange(HullHitShape.ArcSeconds(strength, chance), 0.3f, 0.8001f);
    }

    // ── size and limits ─────────────────────────────────────────────────

    [Fact]
    public void Strength_follows_the_round_and_size_the_ship_within_limits()
    {
        var powers = new[] { 4f, 15f, 40f, 125f }.Select(HullHitShape.Strength).ToArray();
        Assert.Equal(powers.Order(), powers);
        Assert.InRange(powers[0], 0f, 0.15f);
        Assert.Equal(1f, HullHitShape.Strength(5000f));
        Assert.Equal(HullHitShape.UnknownStrength, HullHitShape.Strength(0f));
        Assert.True(HullHitShape.Sparks(1f) > HullHitShape.Sparks(0f) && HullHitShape.Arcs(1f) > HullHitShape.Arcs(0f));
        Assert.Equal((1, 3), (HullHitShape.Arcs(0f), HullHitShape.Arcs(1f)));
        Assert.True(HullHitShape.Unit(8f) < HullHitShape.Unit(20f));
        Assert.Equal(HullHitShape.Unit(5000f), HullHitShape.Unit(50000f));
    }

    [Fact]
    public void Many_hits_add_up_to_a_limit()
    {
        var bursts = new HullHitBursts();
        var ship = new HullFrame(Vector3.Zero, Same, Vector3.Zero);
        for (int i = 0; i < 400; i++)
        {
            bursts.Add(Above(Vector3.Zero, 1f), ship, Box, Same, 1f);
            if (i % 7 == 0) bursts.Update(1f / 60f);
            Assert.InRange(bursts.SparkCount, 1, HullHitBursts.MostSparks);
        }
        Assert.Equal(1, bursts.SpotCount);   // one place stays one spot, and one spot is never hotter than 1
        Assert.InRange(bursts.HeatOf(bursts.SpotAt(0)), 0.5f, 1f);
        Assert.InRange(Built(bursts, ship).Arcs, 0, 3);

        // All over many ships.
        bursts.Reset();
        var random = new Random(4);
        for (int i = 0; i < 3000; i++)
        {
            var way = Vector3.Normalize(new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
            bursts.Add(new HullImpact(HullKind.Ship, (short)(i % 40), way * 8f, way, 8f, 1f, 20f), ship, Box, Same, 1f);
            if (i % 5 == 0) bursts.Update(1f / 60f);
        }
        Assert.InRange(bursts.SpotCount, 10, HullHitBursts.MostSpots);
        Assert.InRange(Enumerable.Range(0, bursts.SpotCount).GroupBy(i => bursts.SpotAt(i).Id).Max(g => g.Count()), 1, HullHitBursts.SpotsAHull);
        var quads = Built(bursts, ship);
        Assert.InRange(quads.Arcs, 1, HullHitQuads.MostArcs);
        Assert.True(quads.Count <= HullHitQuads.MostQuads);
    }

    [Fact]
    public void Fewer_sparks_and_no_arcs_far_away()
    {
        int Sparks(float pixels) { var b = new HullHitBursts(); b.Add(Above(Vector3.Zero, 0.5f, 5, pixels), new HullFrame(Vector3.Zero, Same, Vector3.Zero), Box, Same, 1f); return b.SparkCount; }
        Assert.True(Sparks(0.5f) < Sparks(20f));
        var bursts = new HullHitBursts();
        var ship = new HullFrame(Vector3.Zero, Same, Vector3.Zero);
        bursts.Add(Above(Vector3.Zero), ship, Box, Same, 1f);
        Assert.Equal(0, Built(bursts, ship, eye: new Vector3(0f, 900f, 900f)).Arcs);
        var none = Built(bursts, ship, eye: new Vector3(0f, 2500f, 2500f));
        Assert.Equal(0, none.Count + none.OnHullCount);
    }

    // ── who sees what ───────────────────────────────────────────────────

    [Fact]
    public void A_cloaked_hull_a_hull_without_a_model_and_low_effects_have_sparks_alone()
    {
        foreach (bool cloaked in new[] { true, false })
        {
            var bursts = new HullHitBursts();
            bursts.Add(Above(Vector3.Zero), new HullFrame(Vector3.Zero, Same, new Vector3(50f, 0f, 0f), cloaked), cloaked ? Box : null, Same, 1f);
            Assert.Equal(0, bursts.SpotCount);
            Assert.True(bursts.SparkCount > 0);
            if (cloaked) for (int i = 0; i < bursts.SparkCount; i++) Assert.Equal(Vector3.Zero, bursts.SparkAt(i).Carry);   // its speed is not told
        }
        var low = new HullHitBursts();
        var ship = new HullFrame(Vector3.Zero, Same, Vector3.Zero);
        low.Add(Above(Vector3.Zero), ship, Box, Same, 1f);
        Assert.Equal(0, Built(low, ship, simple: true).OnHullCount + Built(low, ship, simple: true).Arcs);
        // A ship that cloaks loses the arcs it has.
        low.Keep((_, _) => false);
        Assert.Equal(0, low.SpotCount);
    }

    [Fact]
    public void In_the_cockpit_the_middle_of_the_view_stays_clear()
    {
        var random = new Random(9);
        var forward = -Vector3.UnitZ;
        var bursts = new HullHitBursts();
        for (int i = 0; i < 60; i++)
        {
            var way = Vector3.Normalize(new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, -random.NextSingle()));
            bursts.AddInside(new HullImpact(HullKind.Ship, 1, way * 8f, way, 8f, 1f, 50f, true), Vector3.Zero, forward, Vector3.Zero);
        }
        Assert.Equal(0, bursts.SpotCount);
        bursts.Update(0.05f);
        var quads = Built(bursts, new HullFrame(forward * 10f, Same, Vector3.Zero), inside: true, eye: Vector3.Zero);
        Assert.True(quads.Count > 0);
        for (int i = 0; i < quads.Count; i++)
        {
            var middle = (quads.Corners[i * 4].Position + quads.Corners[i * 4 + 3].Position) / 2f;
            Assert.True(Vector3.Dot(Vector3.Normalize(middle), forward) < MathF.Cos(MathHelper.ToRadians(22f)));
        }
        // From behind: nothing.
        var behind = new HullHitBursts();
        behind.AddInside(new HullImpact(HullKind.Ship, 1, Vector3.UnitZ, Vector3.UnitZ, 8f, 1f, 50f, true), Vector3.Zero, forward, Vector3.Zero);
        Assert.True(behind.Empty);
    }

    [Fact]
    public void A_frame_allocates_nothing()
    {
        var bursts = new HullHitBursts();
        var ship = new HullFrame(Vector3.Zero, Same, Vector3.Zero);
        var quads = new HullHitQuads();
        HullHitQuads.Frames frames = (HullKind _, short _, out HullFrame f) => { f = ship; return true; };
        var view = Matrix.CreateLookAt(Vector3.Zero, new Vector3(0f, -30f, -30f), Vector3.UnitY); var projection = Matrix.CreatePerspectiveFieldOfView(1f, 1.7f, 1f, 5000f);
        void Frame(int i)
        {
            bursts.Add(Above(Vector3.Zero, 1f, (short)(i % 9)), ship, Box, Same, 1f);
            bursts.Update(1f / 60f);
            quads.Build(bursts, frames, new Vector3(0f, 30f, 30f), view, projection, 1080, false, false);
        }
        for (int i = 0; i < 60; i++) Frame(i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Frame(i);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 256);
    }
}
