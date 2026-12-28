using Allegiance.TestInfra;
using System.Text.Json;
using Allegiance.Tools.McpSpawner;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Tests;

/// <summary>A bomber with its own escorts and nanite pilots (<c>hero_teams</c>).</summary>
public sealed class HeroBomberTests
{
    private static BotManager.HeroTeams Read(string json) => BotManager.ReadHeroTeams(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!);

    [Fact]
    public void It_is_off_unless_asked_for()
    {
        Assert.Equal(new(0, 6, 3), Read("{}"));
        Assert.Equal(new(4, 8, 2), Read("""{"hero_teams":4,"hero_escorts":8,"hero_nanites":2}"""));
        Assert.Throws<ArgumentException>(() => Read("""{"hero_teams":21}"""));
        Assert.Equal(new(1, 6, 3, 8), Read("""{"hero_teams":1,"hero_wing":8}"""));
        Assert.Throws<ArgumentException>(() => Read("""{"hero_wing":8}"""));
        Assert.Throws<ArgumentException>(() => Read("""{"hero_teams":1,"hero_wing":41}"""));
        Assert.Throws<ArgumentException>(() => Read("""{"hero_escorts":-1}"""));
        Assert.Throws<ArgumentException>(() => Read("""{"hero_nanites":"3"}"""));
    }

    [Theory]
    [InlineData(24, 8, 4)] [InlineData(12, 8, 4)] [InlineData(6, 8, 1)] [InlineData(9, 1, 3)]
    public void Programs_that_do_not_know_each_other_make_equal_teams(int total, int programs, int bombers)
    {
        var members = new int[bombers];
        for (int i = 0; i < programs; i++)
            for (int n = 0; n < BotManager.HeroShare(total, i, programs); n++) members[BotManager.HeroTeamOf(total, i, programs, n, bombers)]++;
        Assert.All(members, m => Assert.Equal(total / bombers, m));
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(4, 4)] [InlineData(200, 27)]
    public void The_bomber_seats_above_the_limit_go_to_fighters(int limit, int bombers)
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        var before = Showcase.ComposeShowcaseFleetCount(core, 195);
        var after = Showcase.LimitBombers(core, before, limit);
        int Of(IEnumerable<Showcase.FleetEntry> fleet, Showcase.HullRole role) => fleet.Where(e => Showcase.ClassifyHull(core.HullTypes[e.HullId]) == role).Sum(e => e.Count);
        Assert.Equal(195, after.Sum(e => e.Count));
        Assert.Equal(bombers, Of(after, Showcase.HullRole.Bomber));
        Assert.Equal(Of(before, Showcase.HullRole.Fighter) + 27 - bombers, Of(after, Showcase.HullRole.Fighter));
        Assert.Equal(Of(before, Showcase.HullRole.Scout), Of(after, Showcase.HullRole.Scout));
    }

    [Theory]
    [InlineData(4, 4, 0, true)] [InlineData(3, 4, 0, true)] [InlineData(2, 4, 0, false)] [InlineData(2, 4, 240, true)] [InlineData(0, 1, 0, false)] [InlineData(1, 1, 0, true)]
    public void Few_bombers_leave_together_and_do_not_wait_for_ever(int here, int most, double waited, bool go) =>
        Assert.Equal(go, BotManager.GatherComplete(here, most, waited));

    /// <summary>In the skirmish of 2026-12-26 the replacements came from three sectors away, after the bomber was dead.</summary>
    [Theory]
    [InlineData(true, 5, true)] [InlineData(false, 1, true)] [InlineData(false, 2, true)] [InlineData(false, 3, false)] [InlineData(true, null, false)] [InlineData(false, null, false)]
    public void A_team_in_flight_takes_only_pilots_from_near_by(bool docked, int? sectors, bool joins) =>
        Assert.Equal(joins, BotManager.HeroInReach(docked, sectors));

    [Theory]
    [InlineData(200, 8, 4)] [InlineData(195, 8, 4)] [InlineData(100, 4, 2)] [InlineData(60, 3, 2)] [InlineData(50, 2, 1)] [InlineData(5, 2, 1)]
    public void A_smaller_side_has_the_same_share_of_bombers(int side, int bombers, int teams) =>
        Assert.Equal((bombers, teams), (SkirmishBotsHost.ShareOfSide(side, 8, 2), SkirmishBotsHost.ShareOfSide(side, 4, 1)));

    [Theory]
    [InlineData(75f, 0f, 75f)] [InlineData(75f, 200f, 59f)] [InlineData(75f, 3000f, 22.5f)] [InlineData(75f, -200f, 75f)] [InlineData(40f, -100f, 60f)] [InlineData(0f, 500f, 0f)]
    public void A_bomber_ahead_of_its_place_waits_in_flight_and_one_behind_hurries(float leader, float ahead, float speed) =>
        Assert.Equal(speed, BotManager.HeroWingSpeed(leader, ahead, 75f), 1);

    [Theory]
    [InlineData(0f, -75f, 1000f, true)] [InlineData(0f, -75f, 1500f, false)] [InlineData(75f, 0f, 1000f, false)] [InlineData(0f, 75f, 1000f, false)] [InlineData(0f, 0f, 500f, false)]
    public void Only_a_leader_close_to_an_aleph_and_flying_at_it_is_about_to_enter(float x, float z, float distance, bool enters) =>
        Assert.Equal(enters, BotManager.HeadsInto(default, new(x, 0, z), new(0, 0, -distance)));

    [Theory]
    [InlineData(0f, 5000f, true)] [InlineData(10f, 5000f, false)] [InlineData(0f, 7000f, false)] [InlineData(15f, 1000f, true)]
    public void A_wing_sees_early_which_aleph_its_leader_flies_at_when_the_course_is_straight(float sideways, float distance, bool enters) =>
        Assert.Equal(enters, BotManager.HeadsInto(default, new(sideways, 0, -75), new(0, 0, -distance), 6000f));

    /// <summary>The camera flies 350 behind and 90 above the first bomber.</summary>
    [Theory]
    [InlineData(20f)] [InlineData(60f)]
    public void The_bombers_of_a_wing_keep_clear_of_each_other_and_of_the_camera(float radius)
    {
        var places = Enumerable.Range(0, 7).Select(slot => BotManager.HeroWingPlace(slot, radius)).Append(default).ToArray();
        var camera = new Allegiance.Core.Collision.Vector3(0, 90, 350);
        for (int i = 0; i < places.Length; i++)
        {
            if (i < 7) Assert.True((places[i] - camera).Length() > 2 * radius + 60, $"{i} is at the camera");
            for (int k = 0; k < i; k++) Assert.True((places[i] - places[k]).Length() > 2 * radius + 60, $"{i} and {k} are too close");
        }
    }

    /// <summary>The camera flies 350 behind and 90 above the ship.</summary>
    [Fact]
    public void Nobody_flies_into_the_bomber_or_the_camera()
    {
        foreach (bool nanite in new[] { true, false })
            for (short id = 8000; id < 8400; id++)
            {
                var place = BotManager.HeroPlace(id, nanite, 30f);
                Assert.InRange(place.Length(), 100f, 700f);
                Assert.True(place.Z < 150f, "beside or ahead of the camera's ship, never at the camera");
                Assert.Equal(nanite, place.Z > 0f);
            }
    }

    [Fact]
    public void The_team_flies_round_the_enemys_minefields()
    {
        var random = new Random(26);
        Vector3 Any(float r) => new((random.NextSingle() - 0.5f) * r, (random.NextSingle() - 0.5f) * r, (random.NextSingle() - 0.5f) * r);
        for (int run = 0; run < 500; run++)
        {
            var field = (At: Any(400), Radius: 75f + random.NextSingle() * 175f);
            Vector3 from = new(-2000, 0, 0), to = run % 5 == 0 ? field.At + Any(20) : new(2000, 0, 0);
            float nearest = float.MaxValue;
            var end = to;
            for (int step = 0; step < 900; step++)
            {
                end = BotManager.AroundFields(from, to, [field]);
                var way = end - from;
                if (way.Length() < 10f) break;
                from += way.Normalize() * 10f;
                nearest = MathF.Min(nearest, (from - field.At).Length());
            }
            Assert.True(nearest >= field.Radius, $"run {run}: {nearest} of {field.Radius}");
            Assert.True(run % 5 == 0 ? (from - field.At).Length() < field.Radius + 200f : (from - to).Length() < 20f, $"run {run}: ended at {from}");
        }
        Assert.Equal(new Vector3(1, 2, 3), BotManager.AroundFields(default, new(1, 2, 3), []));
        Assert.True((BotManager.AroundFields(new(10, 0, 0), new(900, 0, 0), [(default, 200f)]) - new Vector3(10, 0, 0)).X > 100f);   // inside one: straight out
    }

    [Theory]
    [InlineData(false, 10, false, false, false)] [InlineData(false, 45, false, false, true)] [InlineData(false, 90, true, false, false)]
    [InlineData(true, 5, false, false, true)] [InlineData(true, 120, true, false, true)] [InlineData(true, 200, true, true, false)]
    public void The_wing_speaks_again_only_when_the_rest_has_come(bool most, double waited, bool few, bool all, bool speaks) =>
        Assert.Equal(speaks, BotManager.HeroWingSpeaks(most, waited, few, all));
}
