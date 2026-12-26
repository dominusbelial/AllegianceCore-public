using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Replay;

/// <summary>FS2 — finds the moment that ended the match in its recording. The server names the event with the result (<see cref="FinalEvent"/>);
/// the moment is that of the message the event itself caused, because the recording runs in the player's time and not in the server's.</summary>
public sealed partial class MatchReplay
{
    /// <summary>A server from before FS2 does not name the event. Then a base that fell this soon before the end counts, as in FS1.</summary>
    private const long EndsWithin = 15_000_000;
    // The result waits at most 30 seconds of the match; a slow server stretches them.
    private const long LookBack = 120_000_000;

    private readonly Queue<(long At, ushort Id, short Subject, short By)> _lately = new();
    private (long At, FinalEvent What)? _named;

    private void NoteEnding(ushort id, ReadOnlySpan<byte> message)
    {
        try
        {
            switch (id)
            {
                case StationDestroyed.Fmid:
                    var fell = StationDestroyed.Decode(message);
                    Note(fell.StationId, fell.Launcher);
                    break;
                case StationCapture.Fmid:
                    var taken = StationCapture.Decode(message);
                    Note(taken.StationId, taken.ShipIdCredit);
                    break;
                case KillShip.Fmid:
                    Note(KillShip.Decode(message).ShipId, -1);
                    break;
                case GainFlag.Fmid when GainFlag.Decode(message) is { SideidFlag: GainFlag.NA } home:
                    Note(home.ShipidRecipient, -1);
                    break;
                case FinalEvent.Fmid:
                    _named = (_nextTime, FinalEvent.Decode(message));
                    break;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException) { }   // the session contains it too

        void Note(short subject, short by)
        {
            _lately.Enqueue((_nextTime, id, subject, by));
            while (_lately.Peek().At < _nextTime - LookBack) _lately.Dequeue();
        }
    }

    private void FindEnding()
    {
        if (_named is { } named)
        {
            var what = named.What;
            long about = Math.Max(0, named.At - (long)(what.Ago * 1e6));
            var (id, subject) = what.Kind switch
            {
                FinalEventKind.BaseDestroyed => (StationDestroyed.Fmid, what.Subject),
                FinalEventKind.BaseCaptured => (StationCapture.Fmid, what.Subject),
                FinalEventKind.ShipDestroyed => (KillShip.Fmid, what.Subject),
                FinalEventKind.FlagHome or FinalEventKind.ArtifactHome => (GainFlag.Fmid, what.Actor),
                _ => ((ushort)0, (short)-1),
            };
            var same = _lately.Where(m => m.Id == id && m.Subject == subject && m.At <= named.At).ToArray();
            Decided = (same.Length > 0 ? same.MinBy(m => Math.Abs(m.At - about)).At : about, what);
        }
        else if (_lately.LastOrDefault(m => m.Id == StationDestroyed.Fmid) is { Id: StationDestroyed.Fmid } fallen && DurationMicroseconds - fallen.At <= EndsWithin)
            Decided = (fallen.At, new() { Kind = FinalEventKind.BaseDestroyed, Subject = fallen.Subject, Actor = fallen.By });
        _lately.Clear();
    }
}
