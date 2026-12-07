using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using RsUdpOracle;
namespace RsUdpOracle {
internal static partial class Program {
    internal sealed class BenchSite : ITransportSite {
        internal long Bytes;
        public void OnPeerJoined(ConnectionId id,string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnReceive(ConnectionId id,ReadOnlySpan<byte> bytes) { Bytes+=bytes.Length; }
        public void OnSessionLost() { }
    }
    static void BenchmarkRun(int count)
    {
        string mode=Environment.GetCommandLineArgs()[3];
        OracleHooks.Now=10000;OracleHooks.UnixSeconds=1700000000;OracleHooks.Send=(_,_)=>true;
        var site=new BenchSite();var t=new OracleUdpTransport(site,true,new JsonObject());
        t.ProofBenchmark(mode,count,site);t.ProofClose();
    }
}
}
namespace Allegiance.Core.Transport {
public sealed partial class OracleUdpTransport {
    internal void ProofBenchmark(string mode,int count,Program.BenchSite site)
    {
        var ep=IPEndPoint.Parse("[::ffff:127.0.0.1]:41000");var token=new Guid(Enumerable.Range(0,16).Select(i=>(byte)i).ToArray());
        var peer=new Peer(new ConnectionId(1),ep,token) {Published=true,Budget=Mtu,Cwnd=256*Mtu};_peers.Add(peer.Id,peer);_endpoints.Add(ep,peer);
        var packets=new List<byte[]>();
        var packed=new Sent(1,Enumerable.Range(0,8).Select(i=>new Fragment(new Frame(Enumerable.Repeat((byte)3,20).ToArray(),i+1,1,true,true,false),0)).ToList(),0,OracleHooks.Now);
        if(mode!="pack8") {
            OracleHooks.Send=(bytes,_)=>{packets.Add(bytes.ToArray());return true;};
            for(int i=0;i<count+1000;i++) {
                if(mode=="unpack8") {
                    var parts=Enumerable.Range(0,8).Select(k=>new Fragment(new Frame(Enumerable.Repeat((byte)3,20).ToArray(),k+1,(ulong)i+1,true,true,false),0)).ToList();
                    Transmit(peer,new Sent(1,parts,0,OracleHooks.Now),false);
                } else {
                    var f=new Frame(Enumerable.Range(0,2500).Select(j=>(byte)(j*17+3)).ToArray(),1,(ulong)i+1,true,true,false);
                    foreach(int index in new[]{2,2,0,1})Transmit(peer,new Sent(1,[new Fragment(f,index)],0,OracleHooks.Now),false);
                }
            }
        }
        using var inputHasher=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var packet in packets)inputHasher.AppendData(packet);
        string inputDigest=Program.Hex(inputHasher.GetHashAndReset());
        OracleHooks.Send=(_,_)=>true;
        int per=mode=="reassembly4" ? 4 : 1;
        void Operation(int iteration) {
            if(mode=="pack8")Transmit(peer,packed,false);
            else for(int j=0;j<per;j++) {
                var data=packets[iteration*per+j];int offset=Header;
                for(int r=0;r<data[6];r++) {
                    if(!ReadRecord(data,ref offset,out var record))throw new InvalidDataException("benchmark record");
                    int length=Math.Min(Payload,record.Size-record.Index*Payload);
                    ReceiveData(peer,record,data.AsSpan(offset,length),OracleHooks.Now);offset+=length;
                }
                DrainCallbacks();
            }
        }
        for(int i=0;i<1000;i++)Operation(i);
        long before=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();
        for(int i=1000;i<count+1000;i++)Operation(i);
        var elapsed=Stopwatch.GetElapsedTime(start);long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.Write(Program.Canonical(new JsonObject {["inputSha256"]=inputDigest,["packedSha256"]=mode=="pack8" ? Program.Hex(SHA256.HashData(_send.AsSpan(0,packed.LastWireLength))) : null,["mode"]=mode,["iterations"]=count,["datagrams"]=count*per,["nsPerDatagram"]=elapsed.TotalNanoseconds/(count*per),["allocatedBytes"]=allocated,["bytesPerDatagram"]=(double)allocated/(count*per),["deliveredBytes"]=site.Bytes,["reservedBytes"]=peer.ReceiveBytes}));
    }
}
}
