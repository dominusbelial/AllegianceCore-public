using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Session;

public sealed partial class ConnectionSession
{
    private ushort _aiPilotNumber;

    /// <summary>AP1D — tells the server that the AI flies our ship from now on, or that we fly it again. Returns the number of the
    /// request: an answer with an older number is about an earlier one.</summary>
    public ushort SendAiPilot(bool flying)
    {
        lock (_gate)
        {
            Send(FedPacket.Pack([new AiPilots { Flying = flying, Number = ++_aiPilotNumber }.Encode()]));
            return _aiPilotNumber;
        }
    }
}
