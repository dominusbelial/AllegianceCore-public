using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Session;

public sealed partial class ConnectionSession
{
    /// <summary>FS1/FS2 — asks the server for the last seconds around the event that ended the match. The answer comes as
    /// <see cref="State.ClientWorld.FinalTapeAnswer"/>; a server without tapes says so or, an older one, says nothing.</summary>
    /// <param name="subject">The base or ship of the event. A server from before FS2 knows only bases that fell.</param>
    public void AskFinalTape(short subject)
    {
        lock (_gate)
        {
            _world.ForgetFinalTape();
            Send(FedPacket.Pack([new FinalTapePart { Subject = subject, Version = FinalTape.Version }.Encode()]));
        }
    }
}
