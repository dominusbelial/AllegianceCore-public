using Allegiance.Core.Wire;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port addition, off by default (<c>bot_voice_lines</c>). Bots tell their own team what happens to them with the voice
/// lines of the native quick chat (<c>quickchat.mdl</c>): a kill, a lost ship, heavy damage, the start of an attack.
/// All bot programs of a match share one limit, so that a large battle does not become noise.</summary>
internal sealed partial class BotManager
{
    internal enum VoiceEvent { PicksUp, NeedsPickup, PickupMissed, NovaBomb, Opening, Launched, Reply, Banter, Kill, Podded, Hurt, WingLeaves, NewCommander, Mutineer, Won, Lost,
        Rescued, Backup, BomberSeen, Praise }

    // Numbers of the native sonic chat table.
    private static readonly Dictionary<VoiceEvent, short[]> VoiceLines = new()
    {
        [VoiceEvent.PicksUp] = [77, 214],                                  // On my way., I gotcha.  Hold still (come to me).
        [VoiceEvent.NeedsPickup] = [21, 65],                               // I need a pick up... Help, I need rescue. Help!
        [VoiceEvent.PickupMissed] = [236],                                 // Read the chat!
        [VoiceEvent.NovaBomb] = [229],                                     // That's the bomb, baby.
        // Both sides are full of it when the match begins: Yee-haaaaaw!, Go Go Go!, Ahhh Yeah!, Gimme something to shoot at, Taking it to them...,
        // Yessssss!, Hell yeah!, Everybody ready?, Oh yeah! Yeah!, Ooooaaaah!, Attack!, It's gametime., Let's go people ..., Ready., Rush'em!,
        // Stop your grinnin' and drop your linen.
        [VoiceEvent.Opening] = [YeeHaw, 26, 56, 64, 68, 115, 180, 191, 210, 230, 239, 328, 334, 356, 358, 364],
        [VoiceEvent.Launched] = [YeeHaw, YeeHaw, YeeHaw, 26, 68, 328, 334], // Yee-haaaaaw!, Go Go Go!, Taking it to them..., It's gametime., Let's go people, ...
        [VoiceEvent.Reply] = [15, 18, 76, 77, 237],                        // Affirmative!, Acknowledged!, I'm on it, On my way., Roger.
        // Any other line gets one of these from a teammate, whether it fits or not: Thanks, Cool., Fiesty!, You're mad, Surely you're joking.,
        // You're crazy!, Steady tiger., Hold your horses...., Heh, heh, heh..., Scuse me?, What?!, I dont think so!, Did IQs just drop sharply ...,
        // I said no, and I mean it!, Look, I don't have time for this.
        [VoiceEvent.Banter] = [19, 72, 73, 75, 178, 181, 187, 194, 218, 232, 233, 321, 332, 347, 349],
        [VoiceEvent.Kill] = [53, 56, 105, 106, 110, 115, 182, 219, 227],   // Sweet!, Ahhh Yeah!, Death becomes you., Easier than shooting fish in a barrel., ...
        [VoiceEvent.Podded] = [46, 50, 231, 318, 336],                     // Dang!, Nooooo!, Aaaaaaahhh!, Ow, that's gonna leave a mark!, Damn! I got podded.
        [VoiceEvent.Hurt] = [11, 22, 43, 215, 241],                        // I need help!, Cover me, Get them off me!, Need fighter support., I can't hold 'em!
        [VoiceEvent.Rescued] = [216, 216, 19],                             // Thanks for the lift!, Thanks
        [VoiceEvent.Backup] = [215, 63, 82, 86, 11, 43],                   // Need fighter support., Need fighters., Found enemy ships, Inbound enemy fighters, I need help!, ...
        [VoiceEvent.BomberSeen] = [211],                                   // Inbound enemy bomber!
        [VoiceEvent.Praise] = [54, 53, 44],                                // Nice work., Sweet!, Awesome!
        [VoiceEvent.WingLeaves] = [26, 68, 143, 239],                      // Go Go Go!, Taking it to them..., Defend bombers., Attack!
        [VoiceEvent.NewCommander] = [15, 18, 44, 53, 214, 237],            // Affirmative!, Acknowledged!, Awesome!, Sweet!, I gotcha. ..., Roger.
        // The same from a side that is losing: Someone shoot the commander., You're crazy!, Make me commander., Did IQs just drop sharply ..., ... mutiny!
        [VoiceEvent.Mutineer] = [181, 186, 189, 332, 335],
        // Objective Complete., Awesome!, Yee-haaaaaw!, Sweet!, Nice work., Ahhh Yeah!, Payload delivered!, You died with dignity., Yessssss!, Hell yeah!, Oh yeah! Yeah!,
        // I'm the King of the Hill!, How ya like me now?, Ya'll come back now, ya hear?
        [VoiceEvent.Won] = [17, 44, YeeHaw, 53, 54, 56, 111, 114, 115, 180, 210, 212, 227, 228],
        // Dang!, Doah., Nooooo!, Ain't no thang., Someone shoot the commander., Great game.  How about a rematch?, I quit., It's all good., Aaaaaaahhh!, ... we just got our asses kicked pal!, Let's just bug out ...,
        // That's it man...Game over man, game over!, ... harsh language?, ... clueless commander...mutiny!, They ain't paying us enough ...
        [VoiceEvent.Lost] = [46, 48, 50, 179, 186, 203, 221, 225, 231, 301, 307, 327, 329, 335, 348],
    };
    private const short YeeHaw = 47;
    private static readonly string[] VoiceBotNames = Allegiance.Core.Identity.BotNameRules.Defaults();
    // Calls that a teammate answers: help, cover me, go, regroup, retreat, attack, defend, need support, stay together.
    private static readonly HashSet<short> VoiceCalls = [6, 9, 10, 11, 12, 14, 21, 22, 26, 29, 36, 43, 63, 82, 86, 143, 166, 211, 215, 239, 240, 241];
    internal const double VoiceRepeatSeconds = 60, VoiceCheerRepeatSeconds = 8, VoiceReplyDelay = 1.5, VoiceReplyPause = 4, VoiceBanterPause = 3, VoiceBanterRepeatSeconds = 20,
        VoiceUrgentPause = 7, VoiceBackupAgain = 45, VoiceBomberAgain = 40;
    private const float VoiceHurtHull = 0.35f;
    /// <summary>The match begins with a noisy minute, and ends with one side happy and the other sad.</summary>
    internal const double VoiceOpeningSeconds = 75, VoiceEndSeconds = 25, VoiceOpeningRate = 2.5, VoiceEndRate = 1.5;
    // Said to everyone, so that a pilot hears the other side too: Gimme something to shoot at, It's gametime., Rush'em!, Stop your grinnin' ...
    private static readonly HashSet<short> VoiceBoasts = [64, 328, 358, 364];

    private double _voiceLinesPerMinute;   // for one side, over all bot programs; 0 = silent
    private readonly object _voiceGate = new();
    private readonly Dictionary<short, long> _voiceTurnUsed = [];          // by side
    private readonly Dictionary<(short Side, short Line), double> _voiceSaid = [];

    /// <summary>What happened to the pilot; spoken at the next tick.</summary>
    private sealed partial class ActiveBot { public bool VoiceHurt; public bool VoiceCalledForLift; public VoiceEvent? VoiceWish; public bool VoiceFlying; public long? VoiceHeard; public double VoiceReplyAt; public VoiceEvent VoiceAnswer;
        public GameOver? VoiceEnd; public double VoiceEndAt = double.NegativeInfinity; public bool VoiceWon;
        public short? VoiceLeader; public long? VoiceKills; public double VoiceBackupAt = double.NegativeInfinity, VoiceLookAt; }

    private readonly Dictionary<(short Side, VoiceEvent What), double> _voiceUrgent = [];

    /// <summary>These come at the moment they happen and not when the program has its turn: thanks for a rescue, a call for help, an enemy
    /// bomber, praise for a person. Each kind has its own pause on each side.</summary>
    internal static bool VoiceUrgent(VoiceEvent what) => what is VoiceEvent.Rescued or VoiceEvent.Backup or VoiceEvent.BomberSeen or VoiceEvent.Praise;

    /// <summary>Alone against two or more, or against one with a hull that is nearly gone.</summary>
    internal static bool NeedsBackup(int attackers, float hull) => attackers >= 2 || attackers == 1 && hull < 0.5f;

    private void SayWhatPressures(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (now < bot.VoiceLookAt) return;
        bot.VoiceLookAt = now + 1;
        bool backup = false, bomber = false;
        short? praise = null;
        lock (cs.Gate)
        {
            var world = cs.World;
            if (world.TakeRescuer() is not null) { Say(bot, VoiceEvent.Rescued); return; }
            bool first = bot.VoiceKills is null;
            if (bot.VoiceKills is { } seen && world.GameOverResult is null)
                foreach (var kill in world.Events.KillsAfter(seen))
                    if (kill.TypeCredit == (short)IgcObjectType.Ship && kill.IdCredit != bot.ShipId && world.Ships.TryGetValue(kill.IdCredit, out var by)
                        && by.SideId == bot.Side && IsPerson(by) && !(world.Ships.TryGetValue(kill.ShipId, out var victim) && victim.SideId == bot.Side)
                        && VoiceAnswerer(kill.IdCredit, kill.ShipId, Partition?.Count ?? 1) == (Partition?.Index ?? 0)) praise = kill.IdCredit;
            bot.VoiceKills = world.Events.KillSequence;
            if (first || bot.IsPod || !world.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return;
            if (now - bot.VoiceBackupAt > VoiceBackupAgain)
                backup = NeedsBackup(bot.RecentAttackers.Count(a => now - a.Value < ThreatWindowSeconds && world.Ships.TryGetValue(a.Key, out var enemy)
                    && enemy.SideId != bot.Side && enemy.SectorId == me.SectorId), pose.HullFraction);
            bomber = !backup && bot.TargetId is { } target && world.Ships.TryGetValue(target, out var seenShip) && seenShip.SideId != bot.Side
                && !seenShip.IsNotVisible && HullCan(seenShip.HullId, DataHullTypeIGC.HabmThreatToStation);
        }
        if (backup) { bot.VoiceBackupAt = now; Say(bot, VoiceEvent.Backup); }
        else if (bomber) Say(bot, VoiceEvent.BomberSeen);
        else if (praise is not null) Say(bot, VoiceEvent.Praise);
    }

    private static bool IsPerson(ShipEntity ship) => ship.CharacterName is { Length: > 0 } name && !Allegiance.Core.Identity.BotNameRules.IsBot(VoiceBotNames, name);

    internal static double VoiceRate(VoiceEvent what, double sinceOpening) => what is VoiceEvent.Won or VoiceEvent.Lost ? VoiceEndRate
        : sinceOpening is >= 0 and < VoiceOpeningSeconds ? VoiceOpeningRate : 1;

    /// <summary>The side has another commander: welcome, or grumbling when it is clearly losing.</summary>
    internal static VoiceEvent VoiceOnCommand(int ourKills, int theirKills) =>
        theirKills >= 10 && ourKills < theirKills * 0.7 ? VoiceEvent.Mutineer : VoiceEvent.NewCommander;

    /// <summary>At the end everyone hears both sides, so they take turns: a cheer, a moan, a cheer.</summary>
    internal static double VoiceDelay(VoiceEvent what, double perMinute) => what == VoiceEvent.Lost ? 30 / perMinute : 0;

    internal static ChatTarget VoiceAudience(VoiceEvent what, short line) =>
        what is VoiceEvent.Won or VoiceEvent.Lost || what == VoiceEvent.Opening && VoiceBoasts.Contains(line) ? ChatTarget.Everyone : ChatTarget.Team;

    // Clock seconds of this match's first launch; unset between matches.
    private double _voiceOpenedAt = double.NaN;
    private double SinceVoiceOpening(double clock) => clock - Volatile.Read(ref _voiceOpenedAt);

    /// <summary>The match is over: for a while the pilots of both sides tell everyone how they feel. The bots are back in the lobby by
    /// then, so this does not depend on their flying.</summary>
    private void SpeakAfterTheEnd(IReadOnlyList<ActiveBot> bots, double now)
    {
        if (Volatile.Read(ref _voiceLinesPerMinute) <= 0 || bots.Count == 0) return;
        int first = Random.Shared.Next(bots.Count);
        for (int i = 0; i < bots.Count; i++)
        {
            var bot = bots[(first + i) % bots.Count];
            if (bot.Cs is not { } cs) continue;
            GameOver? over;
            lock (cs.Gate) over = cs.World.GameOverResult;
            if (over is null) { bot.VoiceEnd = null; continue; }
            if (!ReferenceEquals(bot.VoiceEnd, over))
            {
                bot.VoiceEnd = over;
                bot.VoiceEndAt = now;
                bot.VoiceWon = over.SideWinner == bot.Side;
                Volatile.Write(ref _voiceOpenedAt, double.NaN);
            }
            if (over.SideWinner >= 0 && now - bot.VoiceEndAt < VoiceEndSeconds) Say(bot, bot.VoiceWon ? VoiceEvent.Won : VoiceEvent.Lost);
        }
    }

    /// <summary>What a teammate says to a line: "Affirmative!" to a call, anything at all to the rest, nothing to an answer of another bot.
    /// A person is always answered.</summary>
    internal static VoiceEvent? VoiceAnswerTo(short line, bool fromBot) => VoiceCalls.Contains(line) ? VoiceEvent.Reply
        : fromBot && (VoiceLines[VoiceEvent.Reply].Contains(line) || VoiceLines[VoiceEvent.Banter].Contains(line) || VoiceLines[VoiceEvent.PicksUp].Contains(line)
            || VoiceLines[VoiceEvent.Rescued].Contains(line) || line == 54) ? null
        : VoiceEvent.Banter;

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

    private readonly Dictionary<short, double> _voiceReplied = [];   // by side

    /// <summary>Once a tick, for a pilot in the match: cheers after a launch, says what just happened, answers a teammate.</summary>
    private void Speak(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (Volatile.Read(ref _voiceLinesPerMinute) <= 0) return;
        if (bot.IsPod) bot.VoiceFlying = false;
        else bot.VoiceCalledForLift = false;
        if (!bot.IsPod && !bot.VoiceFlying && CsSector(cs) >= 0) 
        {
            bot.VoiceFlying = true;
            bot.VoiceWish ??= VoiceEvent.Launched;
            if (now - bot.VoiceEndAt > VoiceEndSeconds && double.IsNaN(Volatile.Read(ref _voiceOpenedAt))) Volatile.Write(ref _voiceOpenedAt, (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds);
        }
        if (bot.VoiceFlying && bot.VoiceWish is null && Random.Shared.Next(20) == 0
            && SinceVoiceOpening((DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds) < VoiceOpeningSeconds) bot.VoiceWish = VoiceEvent.Opening;
        if (bot.VoiceWish is { } wish) { bot.VoiceWish = null; Say(bot, wish); }
        SayWhatPressures(bot, cs, now);

        lock (cs.Gate)
        {
            if (cs.World.TeamLeaderShipIdFor(bot.Side) is { } leader and >= 0)
            {
                if (bot.VoiceLeader is { } former && former != leader && leader != bot.ShipId && cs.World.GameOverResult is null)
                {
                    int ours = 0, theirs = 0;
                    foreach (var pilot in cs.World.ScoreRoster)
                        if (pilot.SideId == bot.Side) ours += pilot.Kills; else if (pilot.SideId >= 0) theirs += pilot.Kills;
                    bot.VoiceWish = VoiceOnCommand(ours, theirs);
                }
                bot.VoiceLeader = leader;
            }
            if (bot.VoiceHeard is { } heard)
                foreach (var chat in cs.World.Events.ChatsAfter(heard))
                {
                    if (chat.VoiceOver < 0 || chat.CommandID != OrderChange.CidNone || chat.SidSender <= 0 || chat.SidSender == bot.ShipId || bot.IsPod
                        || chat.ChatTarget is not ((short)ChatTarget.Team or (short)ChatTarget.Everyone) || cs.World.GameOverResult is not null
                        || !cs.World.Ships.TryGetValue(chat.SidSender, out var speaker) || speaker.SideId != bot.Side
                        || VoiceAnswerer(chat.SidSender, chat.VoiceOver, Partition?.Count ?? 1) != (Partition?.Index ?? 0)) continue;
                    bool fromBot = Allegiance.Core.Identity.BotNameRules.IsBot(VoiceBotNames, speaker.CharacterName ?? "");
                    if (VoiceAnswerTo(chat.VoiceOver, fromBot) is not { } answer) continue;
                    lock (_voiceGate)
                    {
                        if (now - _voiceReplied.GetValueOrDefault(bot.Side, double.NegativeInfinity) < (answer == VoiceEvent.Reply && fromBot ? VoiceReplyPause : VoiceBanterPause)) continue;
                        _voiceReplied[bot.Side] = now;
                    }
                    bot.VoiceAnswer = answer;
                    bot.VoiceReplyAt = now + VoiceReplyDelay;
                }
            bot.VoiceHeard = cs.World.Events.ChatSequence;
        }
        if (bot.VoiceReplyAt > 0 && now >= bot.VoiceReplyAt) { bot.VoiceReplyAt = 0; Say(bot, bot.VoiceAnswer); }
    }

    /// <summary>A pilot who gets an order says "Affirmative!" or the like. Of a group only one answers, and where several programs
    /// share the match only the one whose turn it is, because its commander gives orders all the time.</summary>
    private void AnswerOrder(ActiveBot bot, double now, short sender)
    {
        double rate = Volatile.Read(ref _voiceLinesPerMinute);
        bool person = false;
        if (bot.Cs is { } cs) lock (cs.Gate) person = cs.World.Ships.TryGetValue(sender, out var from) && IsPerson(from);
        // A person always hears that the order is taken.
        if (rate <= 0 || bot.IsPod || !person && Partition is { Count: > 1 } p
            && VoiceTurn((DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds, rate, p.Index, p.Count) is null) return;
        lock (_voiceGate)
        {
            if (now - _voiceReplied.GetValueOrDefault(bot.Side, double.NegativeInfinity) < (person ? 1 : VoiceReplyPause)) return;
            _voiceReplied[bot.Side] = now;
        }
        bot.VoiceAnswer = VoiceEvent.Reply;
        bot.VoiceReplyAt = now + 0.5;
    }

    private void Say(ActiveBot bot, VoiceEvent what)
    {
        double rate = Volatile.Read(ref _voiceLinesPerMinute);
        if (rate <= 0 || bot.Cs is not { } cs) return;
        double clock = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
        rate *= VoiceRate(what, SinceVoiceOpening(clock));
        long turn = -1;
        // An answer comes when it is asked for; its own pause limits it. A Nova Bomb is rare enough.
        if (what is not (VoiceEvent.Reply or VoiceEvent.Banter or VoiceEvent.NovaBomb) && !VoiceUrgent(what))
        {
            if (VoiceTurn(clock - VoiceDelay(what, rate), rate, Partition?.Index ?? 0, Partition?.Count ?? 1) is not { } mine) return;
            turn = mine;
        }
        short line;
        lock (_voiceGate)
        {
            if (turn >= 0 && _voiceTurnUsed.TryGetValue(bot.Side, out long used) && used == turn) return;
            if (VoiceUrgent(what))
            {
                // The programs of a match do not know of each other, so each waits for its share.
                double pause = (what == VoiceEvent.BomberSeen ? VoiceBomberAgain : VoiceUrgentPause) * Math.Max(1, Partition?.Count ?? 1);
                if (clock - _voiceUrgent.GetValueOrDefault((bot.Side, what), double.NegativeInfinity) < pause) return;
                _voiceUrgent[(bot.Side, what)] = clock;
            }
            // Many pilots may cheer or say "Affirmative!"; the other lines wear out quickly.
            var fresh = VoiceLines[what].Where(l => !_voiceSaid.TryGetValue((bot.Side, l), out double at)
                || clock - at >= (l == YeeHaw || what is VoiceEvent.Reply or VoiceEvent.NovaBomb || VoiceUrgent(what) ? VoiceCheerRepeatSeconds
                    : what == VoiceEvent.Banter ? VoiceBanterRepeatSeconds : VoiceRepeatSeconds)).ToArray();
            if (fresh.Length == 0) return;
            line = fresh[Random.Shared.Next(fresh.Length)];
            if (turn >= 0) _voiceTurnUsed[bot.Side] = turn;
            _voiceSaid[(bot.Side, line)] = clock;
        }
        var audience = VoiceAudience(what, line);
        cs.SendChat("", audience, audience == ChatTarget.Team ? bot.Side : (short)-1, voiceOver: line, absentMessage: true);   // with a text, even an empty one, the clients play nothing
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
