using Allegiance.Core.Wire;
using Allegiance.Server;

namespace Allegiance.SinglePlayer;

public sealed partial class SkirmishHost
{
    private FinalTapeKeeper? _finalTape;

    /// <summary>FS1/FS2 — from now on keep the last seconds wherever the match can end.</summary>
    public void KeepFinalTape(bool keep)
    {
        lock (_simGate)
        {
            if (keep == _finalTape is not null) return;
            _finalTape = keep ? new() : null;
            _server.ExplosionSent = _finalTape is { } tape ? tape.Exploded : null;
            _server.MatchDecidedBy = _finalTape is { } keeper ? keeper.Decided : null;
        }
    }

    /// <summary>The seconds around the event that decided the last match.</summary>
    public FinalTape? DecidedTape() { lock (_simGate) return _finalTape?.Of(); }
}
