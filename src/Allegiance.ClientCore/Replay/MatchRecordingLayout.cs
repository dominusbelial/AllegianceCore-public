using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Replay;

/// <summary>
/// MA-039b — which recorded messages have changed their bytes since the first recordings. A file keeps the layout number
/// of every message it holds, and a game plays the file only when it reads all of them with the same number. So a new
/// message, or a change to a message a match never used, costs nobody a recording.
/// <para><c>LogonRequest.MsgVer</c> cannot do this: it is native's number (<c>Allegiance/src/Inc/MessageVersion.h:21</c>)
/// and stays 216 when the port changes a message.</para>
/// <para><c>MA039BRecordedLayoutTests</c> fails when a recorded message is read or written differently, and says what to
/// enter here.</para>
/// </summary>
public static class MatchRecordingLayout
{
    /// <summary>The layout number of each message that changed. A message that is not here has number 1, the layout it
    /// had when it was first recorded. Raise a number by one with every change and never take an entry out, also not
    /// when the message itself is retired: a retired message gets a new number too.</summary>
    public static readonly IReadOnlyDictionary<ushort, byte> Changed = new Dictionary<ushort, byte>
    {
        // [SomeMessage.Fmid] = 2,   // task: what changed
        [InfectionUpdate.Fmid] = 2,   // P1189: a flag says the meter is a cure's; an older game would show an infection
    };

    /// <summary>What the head of a file has room for.</summary>
    public const int MaxMessageId = 1023, MaxChanged = 57;

    public static byte Of(ushort fmid, IReadOnlyDictionary<ushort, byte>? changed = null)
        => (changed ?? Changed).GetValueOrDefault(fmid, (byte)1);

    /// <summary>The sentence for a file whose messages this game would read wrongly; null when it can be played.
    /// Messages this game does not know do not count, they are skipped.</summary>
    internal static string? Problem(MatchRecordingHeader head, IEnumerable<ushort> held, IReadOnlyDictionary<ushort, byte>? changed)
    {
        changed ??= Changed;
        bool older = false;
        foreach (ushort id in held)
        {
            if (!MatchRecordingPrivacy.Recorded.Contains(id) && !changed.ContainsKey(id)) continue;
            int file = Of(id, head.Layouts), game = Of(id, changed);
            if (file > game)
                return $"Update the game to watch this recording from version {head.GameVersion}.";
            older |= file < game;
        }
        return older ? $"This recording is from version {head.GameVersion}, too old for this game to play." : null;
    }
}
