using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port addition, off by default (<c>bot_voice_lines</c>). Bots tell their own team what happens to them with the voice
/// lines of the native quick chat (<c>quickchat.mdl</c>): a kill, a lost ship, heavy damage, the start of an attack.
/// All bot programs of a match share one limit, so that a large battle does not become noise.</summary>
internal sealed partial class BotManager
{
    internal enum VoiceEvent { PicksUp, NeedsPickup, PickupMissed, NovaBomb, Launched, Reply, Kill, Podded, Hurt, WingLeaves, Won, Lost }

    // Numbers of the native sonic chat table.
    private static readonly Dictionary<VoiceEvent, short[]> VoiceLines = new()
    {
        [VoiceEvent.PicksUp] = [77, 214],                                  // On my way., I gotcha.  Hold still (come to me).
        [VoiceEvent.NeedsPickup] = [21, 65],                               // I need a pick up... Help, I need rescue. Help!
        [VoiceEvent.PickupMissed] = [236],                                 // Read the chat!
        [VoiceEvent.NovaBomb] = [229],                                     // That's the bomb, baby.
        [VoiceEvent.Launched] = [YeeHaw, YeeHaw, YeeHaw, 26, 68, 328, 334], // Yee-haaaaaw!, Go Go Go!, Taking it to them..., It's gametime., Let's go people, ...
        [VoiceEvent.Reply] = [15, 18, 76, 77, 237],                        // Affirmative!, Acknowledged!, I'm on it, On my way., Roger.
        [VoiceEvent.Kill] = [53, 56, 105, 106, 110, 115, 182, 219, 227],   // Sweet!, Ahhh Yeah!, Death becomes you., Easier than shooting fish in a barrel., ...
        [VoiceEvent.Podded] = [46, 50, 231, 318, 336],                     // Dang!, Nooooo!, Aaaaaaahhh!, Ow, that's gonna leave a mark!, Damn! I got podded.
        [VoiceEvent.Hurt] = [11, 22, 43, 215, 241],                        // I need help!, Cover me, Get them off me!, Need fighter support., I can't hold 'em!
        [VoiceEvent.WingLeaves] = [26, 68, 143, 239],                      // Go Go Go!, Taking it to them..., Defend bombers., Attack!
        [VoiceEvent.Won] = [17, 111, 180, 210, 212],                       // Objective Complete., Payload delivered!, Hell yeah!, Oh yeah! Yeah!, I'm the King of the Hill!
        [VoiceEvent.Lost] = [301, 307, 329, 348],                          // ... we just got our asses kicked pal!, Let's just bug out ..., ... harsh language?, They ain't paying us enough ...
    };
    private const short YeeHaw = 47;
    // Calls that a teammate answers: help, cover me, go, regroup, retreat, attack, defend, need support, stay together.
    private static readonly HashSet<short> VoiceCalls = [6, 9, 10, 11, 12, 14, 21, 22, 26, 29, 36, 43, 63, 143, 166, 211, 215, 239, 240, 241];
    internal const double VoiceRepeatSeconds = 60, VoiceCheerRepeatSeconds = 8, VoiceReplyDelay = 1.5, VoiceReplyPause = 4;
    private const float VoiceHurtHull = 0.35f;

    private double _voiceLinesPerMinute;   // for one side, over all bot programs; 0 = silent
    private readonly object _voiceGate = new();
    private readonly Dictionary<short, long> _voiceTurnUsed = [];          // by side
    private readonly Dictionary<(short Side, short Line), double> _voiceSaid = [];

    /// <summary>What happened to the pilot; spoken at the next tick.</summary>
    private sealed partial class ActiveBot { public bool VoiceHurt; public bool VoiceCalledForLift; public VoiceEvent? VoiceWish; public bool VoiceFlying; public long? VoiceHeard; public double VoiceReplyAt; }

    internal static short[] VoiceLinesOf(VoiceEvent what) => VoiceLines[what];

    internal void SetVoiceLines(double perMinute)
    {
        Volatile.Write(ref _voiceLinesPerMinute, perMinute);
        if (perMinute > 0) Console.WriteLine(FormattableString.Invariant($"[voice] bots speak to their team, at most {perMinute:0.#} lines a minute on each side"));
    }

    /// <summary>The bots of a side run in several programs that do not know each other. Time is cut into turns by the clock of
    /// the computer, and each turn belongs to one program.</summary>
    internal static long? VoiceTurn(double clockSeconds, double perMinute, int program, int programs)
    {
        if (perMinute <= 0) return null;
        long turn = (long)(clockSeconds * perMinute / 60);
        return turn % Math.Max(1, programs) == program ? turn : null;
    }

    /// <summary>The program whose bot answers a call, so that one pilot answers and not one of each program.</summary>
    internal static int VoiceAnswerer(short caller, short line, int programs) => (Math.Abs((int)caller) * 31 + line) % Math.Max(1, programs);

    private double _voiceReplied = double.NegativeInfinity;

    /// <summary>Once a tick, for a pilot in the match: cheers after a launch, says what just happened, answers a teammate.</summary>
    private void Speak(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (Volatile.Read(ref _voiceLinesPerMinute) <= 0) return;
        if (bot.IsPod) bot.VoiceFlying = false;
        else bot.VoiceCalledForLift = false;
        if (!bot.IsPod && !bot.VoiceFlying && CsSector(cs) >= 0) { bot.VoiceFlying = true; bot.VoiceWish ??= VoiceEvent.Launched; }
        if (bot.VoiceWish is { } wish) { bot.VoiceWish = null; Say(bot, wish); }

        lock (cs.Gate)
        {
            if (bot.VoiceHeard is { } heard)
                foreach (var chat in cs.World.Events.ChatsAfter(heard))
                {
                    if (chat.ChatTarget != (short)ChatTarget.Team || chat.SidSender <= 0 || chat.SidSender == bot.ShipId || bot.IsPod
                        || !VoiceCalls.Contains(chat.VoiceOver) || VoiceAnswerer(chat.SidSender, chat.VoiceOver, Partition?.Count ?? 1) != (Partition?.Index ?? 0)) continue;
                    lock (_voiceGate)
                    {
                        if (now - _voiceReplied < VoiceReplyPause) continue;
                        _voiceReplied = now;
                    }
                    bot.VoiceReplyAt = now + VoiceReplyDelay;
                }
            bot.VoiceHeard = cs.World.Events.ChatSequence;
        }
        if (bot.VoiceReplyAt > 0 && now >= bot.VoiceReplyAt) { bot.VoiceReplyAt = 0; Say(bot, VoiceEvent.Reply); }
    }

    /// <summary>A pilot who gets an order says "Affirmative!" or the like. Of a group only one answers, and where several programs
    /// share the match only the one whose turn it is, because its commander gives orders all the time.</summary>
    private void AnswerOrder(ActiveBot bot, double now)
    {
        double rate = Volatile.Read(ref _voiceLinesPerMinute);
        if (rate <= 0 || bot.IsPod || Partition is { Count: > 1 } p
            && VoiceTurn((DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds, rate, p.Index, p.Count) is null) return;
        lock (_voiceGate)
        {
            if (now - _voiceReplied < VoiceReplyPause) return;
            _voiceReplied = now;
        }
        bot.VoiceReplyAt = now + 0.5;
    }

    private void Say(ActiveBot bot, VoiceEvent what)
    {
        double rate = Volatile.Read(ref _voiceLinesPerMinute);
        if (rate <= 0 || bot.Cs is not { } cs) return;
        double clock = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
        long turn = -1;
        // An answer comes when it is asked for; its own pause limits it. A Nova Bomb is rare enough.
        if (what is not (VoiceEvent.Reply or VoiceEvent.NovaBomb))
        {
            if (VoiceTurn(clock, rate, Partition?.Index ?? 0, Partition?.Count ?? 1) is not { } mine) return;
            turn = mine;
        }
        short line;
        lock (_voiceGate)
        {
            if (turn >= 0 && _voiceTurnUsed.TryGetValue(bot.Side, out long used) && used == turn) return;
            // Many pilots may cheer or say "Affirmative!"; the other lines wear out quickly.
            var fresh = VoiceLines[what].Where(l => !_voiceSaid.TryGetValue((bot.Side, l), out double at)
                || clock - at >= (l == YeeHaw || what is VoiceEvent.Reply or VoiceEvent.NovaBomb ? VoiceCheerRepeatSeconds : VoiceRepeatSeconds)).ToArray();
            if (fresh.Length == 0) return;
            line = fresh[Random.Shared.Next(fresh.Length)];
            if (turn >= 0) _voiceTurnUsed[bot.Side] = turn;
            _voiceSaid[(bot.Side, line)] = clock;
        }
        cs.SendChat("", ChatTarget.Team, bot.Side, voiceOver: line);
        if (what is VoiceEvent.NeedsPickup or VoiceEvent.PickupMissed) bot.VoiceCalledForLift = what == VoiceEvent.NeedsPickup;
        Console.WriteLine($"[voice] side={bot.Side} ship={bot.ShipId} event={what} line={line}");
    }

    /// <summary>Speaks once when the hull becomes low, and again only after a repair.</summary>
    private static void SayWhenHurt(ActiveBot bot, float hull)
    {
        if (hull > 0.7f) bot.VoiceHurt = false;
        else if (hull is > 0 and < VoiceHurtHull && !bot.VoiceHurt && !bot.IsPod) { bot.VoiceHurt = true; bot.VoiceWish = VoiceEvent.Hurt; }
    }
}
