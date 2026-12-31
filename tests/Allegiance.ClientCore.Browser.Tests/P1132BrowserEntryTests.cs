using Allegiance.ClientCore.Browser.Pages;

namespace Allegiance.ClientCore.Browser.Tests;

public sealed class P1132BrowserEntryTests
{
    [Theory]
    [InlineData("?play=1", true, null)]
    [InlineData("play=1&server=abc-123", true, "abc-123")]
    [InlineData("?online=0&play=1", true, null)]
    [InlineData("?play=1&online=0", true, null)]
    [InlineData("?play=0", false, null)]
    [InlineData("?play=true", false, null)]
    [InlineData("?Play=1", false, null)]
    [InlineData("?play", false, null)]
    [InlineData("?play=%31", false, null)]
    [InlineData("?%70lay=1", false, null)]
    [InlineData("?play=1&play=0", false, null)]
    [InlineData("?play=1&server=https://other.invalid&side=0&hull=1&password=secret", true, null)]
    [InlineData("?play=1&server=%61bc", true, null)]
    [InlineData("?play=1&server=../api", true, null)]
    public void Closed_quick_play_contract(string query, bool play, string? server)
    {
        var entry = BrowserEntry.Parse(query);
        Assert.Equal(play, entry.Play);
        Assert.Equal(play, entry.Online);
        Assert.Equal(server, entry.Server);
    }

    [Theory]
    [InlineData("/menu.html?side=0", null, "/menu.html?play=1")]
    [InlineData("/play/menu.html?dev=1", "abc-123", "/play/menu.html?play=1&server=abc-123")]
    [InlineData("https://other.invalid", null, "/?play=1")]
    public void Quick_play_link_carries_only_the_closed_flags(string path, string? server, string expected) =>
        Assert.Equal(expected, BrowserEntry.ReturnTarget(path, server, play: true));

    /// <summary>BR1 — the watch link starts quick play too; only the exact flag counts.</summary>
    [Theory]
    [InlineData("?watch=1", true)]
    [InlineData("?play=1&watch=1", true)]
    [InlineData("?play=1", false)]
    [InlineData("?watch=yes", false)]
    public void The_watch_link(string query, bool watch) => Assert.Equal(watch, BrowserEntry.Parse(query).Watch);
}
