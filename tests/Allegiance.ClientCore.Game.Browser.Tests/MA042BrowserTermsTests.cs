using System.Text.Json;
using Allegiance.ClientCore.Browser.Pages;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Game.Browser.Tests;

/// <summary>MA-042 — the browser's server list says which rules and content a game needs, and why it cannot be joined.</summary>
public sealed class MA042BrowserTermsTests
{
    private static readonly Uri Page = new("https://game.invalid/play/");
    private static BrowserServer Server(string[]? rules, ListedContent[]? content = null) => new("s", "server", 6073, "mission",
        content is null ? "PCore001.igc" : "PCrys001.igc", true, "issuer", "wss://game.invalid/game", AcceptsGuests: true, MaxPlayers: 64,
        Missions: [new(1, "running", Game: new(true, 32, rules))], Content: content);

    [Fact]
    public void Known_rules_can_be_joined_and_unknown_ones_say_so()
    {
        var known = Server(["zombie-1"]);
        Assert.Null(BrowserJoinPolicy.Refusal(Page, known, true));
        Assert.Null(BrowserJoinPolicy.Lacks(known, known.Missions![0]));
        Assert.Equal("zombie-1", known.Terms(known.Missions[0])!.Summary);
        Assert.NotNull(BrowserQuickPlay.First(Page, [known], "2.0.0", false));

        var other = Server(["other-1"]);
        Assert.Equal("Reload this page to join: it does not know this server's other-1 rules.", BrowserJoinPolicy.Lacks(other, other.Missions![0]));
        Assert.Null(BrowserQuickPlay.First(Page, [other], "2.0.0", false));
        Assert.Null(Server(null).Terms(null));
    }

    [Fact]
    public void Content_beyond_the_starter_pack_is_named()
    {
        var server = Server(null, [new(1, "PCrys001.igc", new('A', 64)), new(2, "PCrys001", new('A', 64))]);
        Assert.Equal("This server needs PCrys001.igc and the PCrys001 models, which the browser game does not have. Use the desktop game to join.",
            BrowserJoinPolicy.Refusal(Page, server, true));
        Assert.Empty(BrowserJoinPolicy.Installed(server.Terms(null)!).Content);
        // the lobby's JSON binds, and hostile names do not get through
        var read = JsonSerializer.Deserialize<BrowserServer>("""{"id":"s","name":"n","port":1,"missionName":"m","coreFile":"c","game":{"rulesets":["zombie-1","<i>-1"]},"content":[{"kind":1,"name":"<b>","sha256":"x"}]}""", JsonSerializerOptions.Web)!;
        Assert.Equal("zombie-1", read.Terms(null)!.Summary);
    }
}
