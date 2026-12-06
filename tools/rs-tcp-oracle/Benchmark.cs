using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Diagnostics.Tracing;
using System.Collections.Concurrent;
using System.Text.Json;
using Allegiance.Core.Transport;

namespace RsTcpOracle;
internal static class Benchmark
{
    // Runtime socket telemetry supplies the production synchronous AcceptStop
    // instant without editing TcpTransport. Only admission events are enabled.
    private sealed class AcceptObserver : EventListener
    {
        public readonly ConcurrentQueue<long> Accepted = new();
        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name=="System.Net.Sockets") EnableEvents(source,EventLevel.Informational);
        }
        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventName=="AcceptStop") Accepted.Enqueue(Stopwatch.GetTimestamp());
        }
    }

    private sealed class CounterSite : ITransportSite
    {
        public long Received;
        public int Joined;
        public volatile bool AdmissionTiming=true;
        public long FirstFrameStamp;
        public void OnPeerJoined(ConnectionId id,string name) => Interlocked.Increment(ref Joined);
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId from,ReadOnlySpan<byte> data)
        {
            if (AdmissionTiming) Volatile.Write(ref FirstFrameStamp,Stopwatch.GetTimestamp());
            Interlocked.Increment(ref Received);
        }
    }
    public static int Run(string[] args)
    {
        int count = int.Parse(args[1]), rounds = int.Parse(args[2]);
        TcpTransport.MaxConnections = 1024; TcpTransport.MaxConnectionsPerIp = 1024;
        var output = Console.Out; Console.SetOut(TextWriter.Null);
        using var acceptObserver=new AcceptObserver();
        var site = new CounterSite();
        var host = new TcpTransport(site,TransportMode.Pool,1);
        host.Host(0,IPAddress.Loopback);
        var clients = new List<TcpClient>();
        byte[] greet = [1,1,0,0,0,65];
        byte[] frame = [2,4,0,0,0,255,255,255,255];
        var latencies = new List<double>();
        foreach (int i in Enumerable.Range(0,count))
        {

            var c = new TcpClient { NoDelay = true };
            c.Connect(IPAddress.Loopback,host.BoundPort); clients.Add(c);
            c.GetStream().Write(greet); c.GetStream().Write(frame);
            while (Volatile.Read(ref site.Received) != i+1) Thread.Yield();
            if (!acceptObserver.Accepted.TryDequeue(out var acceptedAt)) throw new Exception("missing runtime AcceptStop event");
            latencies.Add(Stopwatch.GetElapsedTime(acceptedAt,Volatile.Read(ref site.FirstFrameStamp)).TotalMicroseconds);
        }
        site.AdmissionTiming=false;
        // Warm both ends and frame scratch before measuring process allocations.
        for (int r=0;r<10;r++)
        {
            foreach (var c in clients) c.GetStream().Write(frame);
            long target = count * (r+2L);
            while (Volatile.Read(ref site.Received) != target) Thread.Yield();
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long before = GC.GetTotalAllocatedBytes(true), start = Stopwatch.GetTimestamp();
        long baseline = Volatile.Read(ref site.Received);
        for (int r=0;r<rounds;r++) foreach (var c in clients) c.GetStream().Write(frame);
        // Spin rather than allocating a capturing lambda per frame or sleeping
        // inside the measured region. Production readers park in Poll.
        while (Volatile.Read(ref site.Received) < baseline + (long)rounds*count) Thread.Yield();
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
        long allocated = GC.GetTotalAllocatedBytes(true)-before;
        foreach (var c in clients) c.Dispose();
        host.Shutdown();
        var readOnly = ReadOnly(count,rounds);
        Console.SetOut(output);
        output.WriteLine(JsonSerializer.Serialize(new { connections=count, rounds, firstFrameUs=latencies, nsPerFrame=ns/(rounds*count), allocatedBytes=allocated, bytesPerFrame=(double)allocated/(rounds*count), readOnly },Program.JsonOptions));
        return 0;
    }
    // A second, matched kernel-ready microbenchmark excludes connect, accept,
    // producer writes and callback/scheduler cost. Bind a delegate once to the
    // unchanged private ReadFrame; no reflection is timed and no seam is added.
    private delegate (byte Type,byte[] Body) ReadFrameDelegate(NetworkStream s,uint cap,long idle,long frame,long absolute);
    private static object ReadOnly(int count,int rounds)
    {
        var read = typeof(TcpTransport).GetMethod("ReadFrame",BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<ReadFrameDelegate>();
        var listener = new TcpListener(IPAddress.Loopback,0); listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        var clients=new List<TcpClient>(); var servers=new List<TcpClient>();
        byte[] frame=[2,4,0,0,0,255,255,255,255];
        foreach (int _ in Enumerable.Range(0,count))
        {
            var c=new TcpClient { NoDelay=true }; c.Connect(IPAddress.Loopback,port);
            var server=listener.AcceptTcpClient(); server.NoDelay=true;
            clients.Add(c); servers.Add(server);
        }
        for (int r=0;r<10;r++) foreach (int i in Enumerable.Range(0,count))
        {
            clients[i].GetStream().Write(frame);
            var result=read(servers[i].GetStream(),65536,0,30000,0);
            if (result.Type!=2 || result.Body.Length!=4) throw new Exception("read warmup mismatch");
        }
        // At most 90 KiB per socket; fits the loopback socket buffers. Do not
        // raise rounds without also bounding or concurrently driving writes.
        for (int r=0;r<rounds;r++) foreach (var c in clients) c.GetStream().Write(frame);
        var streams=servers.Select(c=>c.GetStream()).ToArray();
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        long before=GC.GetAllocatedBytesForCurrentThread(),stamp=Stopwatch.GetTimestamp();
        for (int r=0;r<rounds;r++) for (int i=0;i<count;i++)
        {
            var result=read(streams[i],65536,0,30000,0);
            if (result.Type!=2 || result.Body.Length!=4) throw new Exception("read mismatch");
        }
        double ns=Stopwatch.GetElapsedTime(stamp).TotalNanoseconds;
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        foreach (var c in clients) c.Dispose();foreach (var c in servers) c.Dispose();listener.Stop();
        return new { nsPerFrame=ns/(count*rounds),allocatedBytes=allocated,bytesPerFrame=(double)allocated/(count*rounds) };
    }

}
