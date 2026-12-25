using System.Text.Json;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

public sealed class BotBaseTruceTests
{
    [Theory]
    [InlineData(100, 240, false, true)]
    [InlineData(240, 240, false, false)]   // the truce is over
    [InlineData(100, 240, true, false)]    // the final attack is never held back
    [InlineData(0, double.NegativeInfinity, false, false)] // off by default
    public void The_truce_holds_ordinary_bombers_until_its_end(double now, double until, bool finale, bool holds)
        => Assert.Equal(holds, BotManager.BaseTruceHolds(now, until, finale));

    [Theory]
    [InlineData("{}", 0, 0, 0)] [InlineData("""{"base_truce_minutes":10}""", 10, 10, 10)]
    [InlineData("""{"base_truce_minutes":[10,25]}""", 10, 25, 25)] [InlineData("""{"base_truce_minutes":[0,5,9]}""", 0, 5, 9)]
    public void The_option_is_read_by_side_and_off_when_absent(string json, double side0, double side1, double side2)
    {
        var minutes = BotManager.ReadBaseTruceMinutes(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!);
        Assert.Equal([side0, side1, side2], Enumerable.Range(0, 3).Select(side => BotManager.BaseTruceOf(minutes, side, 0)));
    }

    [Theory]
    [InlineData("""{"base_truce_minutes":-1}""")] [InlineData("""{"base_truce_minutes":"10"}""")] [InlineData("""{"base_truce_minutes":241}""")]
    [InlineData("""{"base_truce_minutes":[]}""")] [InlineData("""{"base_truce_minutes":[10,"25"]}""")] [InlineData("""{"base_truce_minutes":[1,2,3,4,5,6,7]}""")]
    public void A_wrong_value_is_refused(string json)
        => Assert.Throws<ArgumentException>(() => BotManager.ReadBaseTruceMinutes(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!));

    [Fact]
    public void Every_later_match_has_its_own_truce()
    {
        Assert.True(BotManager.BaseTruceHolds(5000, BotManager.LaterTruce(8, null), false));      // between two matches
        Assert.True(BotManager.BaseTruceHolds(5000 + 479, BotManager.LaterTruce(8, 5000), false));
        Assert.False(BotManager.BaseTruceHolds(5000 + 481, BotManager.LaterTruce(8, 5000), false));
        Assert.False(BotManager.BaseTruceHolds(5000, BotManager.LaterTruce(0, null), false));     // no truce asked for
    }

    [Fact]
    public void A_skirmish_has_one_but_not_with_early_strikes_or_in_a_challenge()
    {
        Assert.Equal([8d], BotManager.ReadBaseTruceMinutes(SkirmishBotsHost.SpawnArguments([5, 5], false, null)));
        Assert.Empty(BotManager.ReadBaseTruceMinutes(SkirmishBotsHost.SpawnArguments([5, 5], false, 300)));
        Assert.Empty(BotManager.ReadBaseTruceMinutes(SkirmishBotsHost.SpawnArguments([5, 5], false, null, 7)));
    }
}
