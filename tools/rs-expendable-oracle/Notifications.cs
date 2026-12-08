using Allegiance.Core.Model;
using Allegiance.Core.Sim;
namespace Allegiance.Server;
// The original Server.ProbeNotifications.cs is compiled unchanged. These are
// host plumbing only: preserve peer insertion order and capture SendPeer bytes.
public sealed partial class Server
{
    private sealed record Peer(Ship Ship);
    private readonly Dictionary<int,Peer> _peerShips=new();
    private readonly Action<int,byte[]> _capture;
    public Server(IEnumerable<Ship> peers,Action<int,byte[]> capture){_capture=capture;foreach(var p in peers)_peerShips[p.Id]=new(p);}
    private void SendPeer(int connection,byte[] packet)=>_capture(connection,packet);
    public void Notice(Probe probe,bool active)=>BroadcastTeleportProbeNotice(probe,active);
}
