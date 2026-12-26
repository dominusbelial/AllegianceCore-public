using System.Text.Json;
using Allegiance.Tools.McpSpawner;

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

    [Theory]
    [InlineData(4, 4)] [InlineData(200, 27)]
    public void The_bomber_seats_above_the_limit_go_to_fighters(int limit, int bombers)
    {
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
}
