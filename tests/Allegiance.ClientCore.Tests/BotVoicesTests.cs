using Allegiance.Tools.McpSpawner;
using Xunit;

namespace Allegiance.ClientCore.Tests;

/// <summary>The voice lines of the bots (<c>bot_voice_lines</c>).</summary>
public sealed class BotVoicesTests
{
    [Fact]
    public void Eight_programs_share_one_limit()
    {
        var turns = new List<long>();
        for (double clock = 1_800_000_000; clock < 1_800_000_060; clock += 0.25)
            turns.AddRange(Enumerable.Range(0, 8).Select(p => BotManager.VoiceTurn(clock, 6, p, 8)).OfType<long>());
        Assert.Equal(6, turns.Distinct().Count());   // six lines a minute
        Assert.Equal(240, turns.Count);              // at any moment one program has the turn
    }

    [Fact]
    public void One_program_answers_a_call()
    {
        foreach (short caller in new short[] { 8001, 8002, 8450 })
            Assert.Single(Enumerable.Range(0, 8), p => BotManager.VoiceAnswerer(caller, 11, 8) == p);
        Assert.Equal(0, BotManager.VoiceAnswerer(8001, 11, 1));
    }

    [Fact]
    public void Silent_by_default() => Assert.Null(BotManager.VoiceTurn(100, 0, 0, 1));

    [Fact]
    public void The_bomb_and_the_missed_pickup_have_their_own_native_line()
    {
        string Text(BotManager.VoiceEvent what) => Allegiance.Core.Audio.NativeVoiceCatalog.Caption(Assert.Single(BotManager.VoiceLinesOf(what)));
        Assert.Equal("That's the bomb, baby.", Text(BotManager.VoiceEvent.NovaBomb));
        Assert.Equal("Read the chat!", Text(BotManager.VoiceEvent.PickupMissed));
    }

    [Fact]
    public void Every_event_has_lines_of_the_native_table()
    {
        foreach (var what in Enum.GetValues<BotManager.VoiceEvent>())
        {
            Assert.NotEmpty(BotManager.VoiceLinesOf(what));
            Assert.All(BotManager.VoiceLinesOf(what), line => Assert.InRange(line, (short)0, (short)400));
        }
    }
}
