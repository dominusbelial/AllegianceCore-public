using System.Net;
namespace Allegiance.Core.Transport;
internal static class OracleHooks
{
    internal delegate bool SendSpan(ReadOnlySpan<byte> bytes, IPEndPoint endpoint);
    internal static long Now = 10000, UnixSeconds = 1700000000;
    internal static SendSpan? Send;
    internal static Action<ConnectionId,string>? Drop;
    internal static byte[] Secret() => Enumerable.Range(0,32).Select(i=>(byte)i).ToArray();
    internal static void Nonce(Span<byte> bytes) { for(int i=0;i<bytes.Length;i++)bytes[i]=(byte)(160+i); }
}

internal interface IOracleUdpReceiveDiagnostics { OracleUdpReceiveDelayWindow DrainReceiveDelay(); }
// Forward the one internal accounting call across the proof-assembly boundary.
// Egress is null in these scripts, but the copied source still type-checks.
internal static class OracleEgressAccess {
    private delegate void RecordSpan(ReadOnlySpan<byte> frame,bool harness,bool stream,EgressEvent ev,int offset,int count,string protocol);
    internal static void Record(this EgressAccounting value,ReadOnlySpan<byte> frame,bool harness,bool stream,EgressEvent ev,int offset=0,int count=-1,string protocol="tcp")
        => typeof(EgressAccounting).GetMethod("Record",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.CreateDelegate<RecordSpan>(value)(frame,harness,stream,ev,offset,count,protocol);
}
