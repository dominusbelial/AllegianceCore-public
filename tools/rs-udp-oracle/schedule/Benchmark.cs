using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsScheduleOracle {
internal static partial class Program {
    static void Bench(int peers,int count){
        Hooks.Reset();var all=Enumerable.Range(0,peers).Select(_=>new ScheduleUdpTransport(new Site("bench",new JsonArray()),new JsonObject())).ToArray();byte[] last=new byte[1200];int length=0;long due=0;
        Hooks.Send=(d,_)=>{d.CopyTo(last);length=d.Length;return d.Length;};
        void Operation(int i){Hooks.Now=10000+(i/peers)*40;due+=all[i%peers].ProofBenchOperation();}
        int warm=1000*peers;for(int i=0;i<warm;i++)Operation(i);
        long before=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();for(int i=warm;i<warm+count;i++)Operation(i);var elapsed=Stopwatch.GetElapsedTime(start);long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.Write(Canonical(new JsonObject{["peers"]=peers,["iterations"]=count,["datagrams"]=count,["nsPerDatagram"]=elapsed.TotalNanoseconds/count,["dueSum"]=due,["sent"]=all.Sum(t=>t.SampleStatistics().PacketCounts[5]),["inFlight"]=all.Sum(t=>t.ProofFlight()),["lastWireSha256"]=Hex(System.Security.Cryptography.SHA256.HashData(last.AsSpan(0,length))),["allocatedBytes"]=allocated,["bytesPerDatagram"]=(double)allocated/count}));
        foreach(var t in all)t.ProofDispose();
    }
}
}
namespace Allegiance.Core.Transport {
public sealed partial class ScheduleUdpTransport {
    readonly byte[] benchBody=Enumerable.Repeat((byte)3,20).ToArray(),benchAck=new byte[64];
    internal long ProofBenchOperation(){
        var p=proofPeer;Enqueue(p,benchBody,true,0);Tick(p,Hooks.Now);long due=PeerNextDue(p,Hooks.Now);
        benchAck.AsSpan().Clear();WriteMagic(benchAck,Kind.Ack);benchAck[5]=1;p.Token.TryWriteBytes(benchAck.AsSpan(8));int offset=Header;WriteVar(benchAck,ref offset,p.NextPacket);
        Hooks.Now+=20;_received+=offset;Receive(benchAck.AsSpan(0,offset),p.Endpoint,Hooks.Now);return due;
    }
    internal long ProofFlight()=>proofPeer.InFlight;
}
}
