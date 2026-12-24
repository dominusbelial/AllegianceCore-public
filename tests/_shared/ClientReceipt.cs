using System.Collections;
using System.Reflection;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.TestInfra;

/// <summary>TF1 — "the client has read everything the server has sent so far".
/// <para>The server's own state changes before the message about it has crossed the wire, and a tick's messages
/// leave on the publisher's own thread. A fixed number of ticks therefore proves nothing about the client. This
/// sends one marker behind everything already sent and waits until the client has read it.</para>
/// <para>The marker rides the STREAM lane under a key of its own: a peer's sender empties the ordered lane first and
/// the stream lane in order (<c>TcpTransport.PeerSender</c>), so it leaves behind both. No tick runs meanwhile.</para></summary>
internal static class ClientReceipt
{
    private const int MarkerKey = 1_000_001;   // no game stream uses it (Server.Broadcast.cs Coalesce*)
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly MethodInfo Flush = typeof(Srv).GetMethod("FlushBroadcastSnapshots", Hidden)!;
    private static readonly PropertyInfo Host = typeof(Srv).GetProperty("Host", Hidden)!;
    private static readonly MethodInfo SendMarker = Host.PropertyType.GetMethod("SendGuaranteedCoalescing")!;
    private static readonly FieldInfo PeerShips = typeof(Srv).GetField("_peerShips", Hidden)!;

    private delegate void Sender(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey);

    /// <summary>Wait until every seated client has read all that was sent. <paramref name="read"/> says whether
    /// a client has seen the marker's server time.</summary>
    public static void Drain(Srv server, params Func<uint, bool>[] read)
    {
        // Seven milliseconds past the tick: a real ping answer always carries a whole tick's time.
        uint marker = (uint)(server.SimNow * 1000.0) + 7;
        Flush.Invoke(server, null);
        var send = SendMarker.CreateDelegate<Sender>(Host.GetValue(server));
        byte[] packet = FedPacket.Pack(new Ping { TimeServer = marker }.Encode());
        foreach (ConnectionId peer in ((IDictionary)PeerShips.GetValue(server)!).Keys) send(peer, packet, MarkerKey);
        // Ask each client only until it says yes: reading a session's ping answers also removes them.
        var waiting = read.ToList();
        if (!SpinWait.SpinUntil(() => { waiting.RemoveAll(r => r(marker)); return waiting.Count == 0; }, TimeSpan.FromSeconds(30)))
            throw new TimeoutException("a client never read the marker behind the server's last message");
    }

    /// <summary>For tests that do not use the session's ping answers themselves: this takes them.</summary>
    public static void Drain(Srv server, params ConnectionSession[] sessions)
    {
        foreach (var session in sessions) session.TakePingEchoes();
        Drain(server, sessions.Select(s => (Func<uint, bool>)(m => s.TakePingEchoes().Any(e => e.ServerMs == m))).ToArray());
    }
}
