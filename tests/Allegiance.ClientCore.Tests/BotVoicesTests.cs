using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;
using Allegiance.Core.Sim;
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
    public void A_match_begins_noisily_and_ends_for_everyone_to_hear()
    {
        Assert.Equal(2.5, BotManager.VoiceRate(BotManager.VoiceEvent.Kill, 10));
        Assert.Equal(1, BotManager.VoiceRate(BotManager.VoiceEvent.Kill, 80));
        Assert.Equal(1, BotManager.VoiceRate(BotManager.VoiceEvent.Kill, double.NaN));
        Assert.Equal(1.5, BotManager.VoiceRate(BotManager.VoiceEvent.Lost, double.NaN));
        // A cheer, a moan, a cheer: half a turn (2.5 s at 12 lines a minute) apart.
        Assert.Equal((0, 2.5), (BotManager.VoiceDelay(BotManager.VoiceEvent.Won, 12), BotManager.VoiceDelay(BotManager.VoiceEvent.Lost, 12)));
        Assert.All(BotManager.VoiceLinesOf(BotManager.VoiceEvent.Lost), l => Assert.Equal(ChatTarget.Everyone, BotManager.VoiceAudience(BotManager.VoiceEvent.Lost, l)));
        Assert.Equal(ChatTarget.Team, BotManager.VoiceAudience(BotManager.VoiceEvent.Kill, 53));
        Assert.Empty(BotManager.VoiceLinesOf(BotManager.VoiceEvent.Lost).Intersect(BotManager.VoiceLinesOf(BotManager.VoiceEvent.Won)));
    }

    [Fact]
    public void Every_line_is_heard_and_read_unless_the_player_turned_the_chatter_off()
    {
        using var session = new ConnectionSession();
        P718InterfaceMessageTests.Seed(session);
        P718InterfaceMessageTests.Feed(session, new PlayerInfo { ShipId = 13, ISide = 0, CharacterName = "mcp-w1-b001-1000" });
        var world = session.World;
        ChatMessage Said(short from, short line) => new() { MessageIsAbsent = true, SidSender = from, ChatTarget = (int)ChatTarget.Everyone, OidRecipient = -1, VoiceOver = line, CommandID = -1 };
        int Heard(params ChatMessage[] said)
        {
            world.TakeSoundEvents();
            P718InterfaceMessageTests.Feed(session, said);
            return world.TakeSoundEvents().Count(e => e.Kind == ClientSoundEventKind.ChatVoiceOver && e.Voice is not null);
        }
        foreach (var what in Enum.GetValues<BotManager.VoiceEvent>())
            foreach (short line in BotManager.VoiceLinesOf(what)) Assert.Equal(1, Heard(Said(13, line)));
        Assert.All(world.Events.Chats, c => Assert.NotEqual("", c.Message));

        int before = world.Events.Chats.Count;
        world.BotChatterOff = true;
        Assert.Equal(0, Heard(Said(13, 47)));
        Assert.Equal(before, world.Events.Chats.Count);
        Assert.Equal(1, Heard(Said(12, 47)));   // a person
    }

    [Fact]
    public void Someone_always_answers_and_nobody_answers_an_answer()
    {
        Assert.Equal(BotManager.VoiceEvent.Reply, BotManager.VoiceAnswerTo(21, true));      // I need a pick up... Help
        Assert.Equal(BotManager.VoiceEvent.Banter, BotManager.VoiceAnswerTo(336, true));    // Damn! I got podded.
        foreach (var answer in new[] { BotManager.VoiceEvent.Reply, BotManager.VoiceEvent.Banter })
            foreach (short line in BotManager.VoiceLinesOf(answer))
            {
                Assert.Null(BotManager.VoiceAnswerTo(line, true));
                Assert.NotNull(BotManager.VoiceAnswerTo(line, false));   // a person is always answered
            }
    }

    [Fact]
    public void A_new_commander_is_welcome_unless_the_side_is_losing()
    {
        Assert.Equal(BotManager.VoiceEvent.NewCommander, BotManager.VoiceOnCommand(0, 3));     // too early to tell
        Assert.Equal(BotManager.VoiceEvent.NewCommander, BotManager.VoiceOnCommand(40, 50));
        Assert.Equal(BotManager.VoiceEvent.Mutineer, BotManager.VoiceOnCommand(20, 50));
    }

    [Fact]
    public void The_bomb_and_the_missed_pickup_have_their_own_native_line()
    {
        string Text(BotManager.VoiceEvent what) => Allegiance.Core.Audio.NativeVoiceCatalog.Caption(Assert.Single(BotManager.VoiceLinesOf(what)));
        Assert.Equal("That's the bomb, baby.", Text(BotManager.VoiceEvent.NovaBomb));
        Assert.Equal("Read the chat!", Text(BotManager.VoiceEvent.PickupMissed));
    }

    /// <summary>Thanks after a rescue, calls for help, a warning, praise for a person (Domingo 2026-12-29).</summary>
    [Fact]
    public void Pilots_say_what_matters_at_once()
    {
        string Caption(short line) => Allegiance.Core.Audio.NativeVoiceCatalog.Caption(line);
        Assert.Contains(BotManager.VoiceLinesOf(BotManager.VoiceEvent.Rescued), l => Caption(l) == "Thanks for the lift!");
        Assert.Equal("Inbound enemy bomber!", Caption(Assert.Single(BotManager.VoiceLinesOf(BotManager.VoiceEvent.BomberSeen))));
        Assert.Contains(BotManager.VoiceLinesOf(BotManager.VoiceEvent.Praise), l => Caption(l) == "Nice work.");
        foreach (short call in BotManager.VoiceLinesOf(BotManager.VoiceEvent.Backup)) Assert.Equal(BotManager.VoiceEvent.Reply, BotManager.VoiceAnswerTo(call, true));
        foreach (short thanks in BotManager.VoiceLinesOf(BotManager.VoiceEvent.Rescued)) Assert.Null(BotManager.VoiceAnswerTo(thanks, true));
        Assert.True(BotManager.VoiceUrgent(BotManager.VoiceEvent.Rescued));
        Assert.False(BotManager.VoiceUrgent(BotManager.VoiceEvent.Kill));
        Assert.True(BotManager.NeedsBackup(2, 1f));
        Assert.True(BotManager.NeedsBackup(1, 0.4f));
        Assert.False(BotManager.NeedsBackup(1, 0.9f));
        Assert.False(BotManager.NeedsBackup(0, 0.1f));
    }

    /// <summary>The picked-up pilot learns who it was, once.</summary>
    [Fact]
    public void The_rescued_pilot_knows_the_rescuer_once()
    {
        using var session = new ConnectionSession();
        P718InterfaceMessageTests.Seed(session);
        short me = session.World.MyShipId!.Value;
        P718InterfaceMessageTests.Feed(session, new PlayerRescued { ShipIdRescuer = 13, ShipIdRescuee = me });
        Assert.Equal((short)13, session.World.TakeRescuer());
        Assert.Null(session.World.TakeRescuer());
        P718InterfaceMessageTests.Feed(session, new PlayerRescued { ShipIdRescuer = me, ShipIdRescuee = 13 });
        Assert.Null(session.World.TakeRescuer());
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
