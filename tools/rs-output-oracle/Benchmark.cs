using System.Diagnostics;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsOutputOracle;
internal static class Benchmark
{
    internal static int Run(string[] args)
    {
        int count=int.Parse(args[1]),iterations=int.Parse(args[2]);bool pool=args[3]=="pool",batch=args[4]=="true";
        var peers=new Program.Peer[count];var drains=new Func<int>[count];var site=new Program.Site();var mux=new ServerTransportMux(site);
        var listener=mux.Add(s=>new Program.Listener(s,0,[]) { RecordCalls=false });mux.Host();
        long calls=0,accepted=0;
        for(int i=0;i<count;i++) {
            var p=peers[i]=new Program.Peer(pool,batch);listener.Peers[(uint)i+1]=p;listener.Site.OnPeerJoined(new((uint)i+1),"proof");
            var method=p.Sender.GetType().GetMethod("TryWriteHead",Program.F)!;
            drains[i]=Expression.Lambda<Func<int>>(Expression.Convert(Expression.Call(Expression.Constant(p.Sender),method),typeof(int))).Compile();
            if(pool && batch)Program.Set(p.Sender,"BatchSendOverride",(Func<IList<ArraySegment<byte>>,TcpTransport.SendOutcome>)(segments=>{int n=0;foreach(var s in segments)n+=s.Count;calls++;accepted+=n;return TcpTransport.SendOutcome.Sent(n);}));
            else Program.Set(p.Sender,"SendOverride",(Func<byte[],int,int,TcpTransport.SendOutcome>)((_,_,n)=>{calls++;accepted+=n;return TcpTransport.SendOutcome.Sent(n);}));
        }
        byte[] body=new byte[20];Array.Fill(body,(byte)17);
        void Tick() {
            for(int frame=0;frame<8;frame++)for(int peer=1;peer<=count;peer++)mux.Send(new((uint)peer),body,true);
            foreach(var drain in drains)while(drain()==1){}
        }
        for(int i=0;i<1000;i++)Tick();calls=0;accepted=0;
        long before=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();
        for(int i=0;i<iterations;i++)Tick();double elapsed=(Stopwatch.GetTimestamp()-start)*1e9/Stopwatch.Frequency;long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        double frames=(double)count*iterations*8;
        var row=new JsonObject {["connections"]=count,["iterations"]=iterations,["mode"]=pool ? "pool" : "legacy",["batch"]=batch,["nsPerFrame"]=elapsed/frames,["allocatedBytes"]=allocated,["bytesPerFrame"]=allocated/frames,["sinkCalls"]=calls,["callsPerEightFrameBatch"]=(double)calls/(count*iterations),["writtenBytes"]=accepted};
        // Separate real socket probe. The measured fake sink above excludes IO.
        // Count actual successful Socket.Send/NetworkStream.Write invocations;
        // the peer reader synchronizes after each call to avoid buffer pressure.
        long socketCalls=0,socketFrames=0;
        foreach(var p in peers) {
            Program.Set(p.Sender,"SendOverride",null);Program.Set(p.Sender,"BatchSendOverride",null);
            for(int i=0;i<8;i++)p.Enqueue(body,true,0);
            while(true) {
                long prior=(long)Program.Get(p.Sender,"_writtenBytes")!;
                string result=Program.Call(p.Sender,"TryWriteHead")!.ToString()!;
                long written=(long)Program.Get(p.Sender,"_writtenBytes")!-prior;
                if(result=="Idle")break;
                if(result!="Wrote" || written<=0)throw new InvalidDataException("real socket probe");
                socketCalls++;byte[] received=new byte[written];p.Client.GetStream().ReadExactly(received);
                if(written%25!=0)throw new InvalidDataException("probe partial frame");socketFrames+=written/25;
            }
        }
        row["realSocketCalls"]=socketCalls;row["realSocketFrames"]=socketFrames;row["realCallsPerEightFrameBatch"]=(double)socketCalls/count;
        Console.Write(Program.Canonical(row));foreach(var p in peers)p.Dispose();mux.Shutdown();return 0;
    }
}
