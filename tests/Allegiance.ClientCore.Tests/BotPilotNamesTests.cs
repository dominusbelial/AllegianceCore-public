using Allegiance.ClientCore.Session;
using Allegiance.Core.Identity;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Xunit;

namespace Allegiance.ClientCore.Tests;

public sealed class BotPilotNamesTests
{
    [Fact]
    public void Four_hundred_bots_have_four_hundred_names_that_fit()
    {
        var names = (from program in Enumerable.Range(1, 8) from bot in Enumerable.Range(1, 60)
            select BotPilotNames.Shown($"mcp-w{program}-b{bot:D3}-{1000 + bot}")).ToArray();
        Assert.Equal(480, names.Distinct().Count());
        Assert.All(names, n => Assert.True(n.EndsWith("_bot") && n.Length <= 24, n));   // 24: the longest native name
        Assert.Equal("Viper_bot", BotPilotNames.Shown("mcp-w1-b001-4523"));
        Assert.Equal("Viper_bot", BotPilotNames.Shown("mcp-b001-9999"));
    }

    [Fact]
    public void People_keep_their_names_and_the_two_leaders_differ()
    {
        foreach (var name in new[] { "", "Domino", "mcpherson", "b001" }) Assert.Equal(name, BotPilotNames.Shown(name));
        Assert.Equal("Admiral_bot", BotPilotNames.Shown("mcp-cmd0-1-4321"));
        Assert.Equal("Commander_bot", BotPilotNames.Shown("research-cmd1-2-1234"));
        Assert.Equal("Viper_bot of Rix has secured your flag.", BotPilotNames.ShownIn("mcp-w1-b001-4523 of Rix has secured your flag."));
        Assert.EndsWith("_bot", BotPilotNames.Shown("mcp-something-else"));
    }

    [Theory]
    [InlineData(true, "Viper_bot")]
    [InlineData(false, "mcp-w1-b001-4523")]   // the programs that drive bots
    public void The_client_shows_them_and_still_knows_a_bot(bool shown, string expected)
    {
        using var session = new ConnectionSession();
        var world = session.World;
        world.ShowBotPilotNames = shown;
        P718InterfaceMessageTests.Seed(session);
        P718InterfaceMessageTests.Feed(session, new PlayerInfo { ShipId = 13, ISide = 0, CharacterName = "mcp-w1-b001-4523" });
        Assert.Equal(expected, world.Ships[13].CharacterName);
        Assert.Equal("Scout", world.Ships[11].CharacterName);
        world.BotChatterOff = true;
        int before = world.Events.Chats.Count;
        ChatMessage Said(short from) => new() { MessageIsAbsent = true, SidSender = from, ChatTarget = (int)ChatTarget.Everyone, OidRecipient = -1, VoiceOver = 47, CommandID = -1 };
        P718InterfaceMessageTests.Feed(session, Said(13), Said(11));
        Assert.Equal(before + 1, world.Events.Chats.Count);
    }
}
