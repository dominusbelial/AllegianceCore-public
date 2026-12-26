using Allegiance.Core.Wire;
using Allegiance.Server;

namespace Allegiance.SinglePlayer;

public sealed partial class SkirmishHost
{
    private FinalTapeKeeper? _finalTape;

    /// <summary>FS1 — from now on keep the seconds around the fall of a last base.</summary>
    public void KeepFinalTape(bool keep)
    {
        lock (_simGate)
        {
            if (keep == _finalTape is not null) return;
            _finalTape = keep ? new() : null;
            _server.ExplosionSent = _finalTape is { } tape ? tape.Exploded : null;
        }
    }

    public FinalTape? FinalTapeOf(short station) { lock (_simGate) return _finalTape?.Of(station); }
}
