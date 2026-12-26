using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Session;

public sealed partial class ConnectionSession
{
    /// <summary>FS1 — asks the server for the last seconds around the base whose fall ended the match. The answer comes as
    /// <see cref="State.ClientWorld.FinalTapeAnswer"/>; a server without tapes says so or, an older one, says nothing.</summary>
    public void AskFinalTape(short station)
    {
        lock (_gate)
        {
            _world.ForgetFinalTape();
            Send(FedPacket.Pack([new FinalTapePart { StationId = station }.Encode()]));
        }
    }
}
