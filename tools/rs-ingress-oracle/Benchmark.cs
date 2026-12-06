using System.Diagnostics;
using Allegiance.Core.Transport;

internal static class Benchmark {
    internal static int Run(string[] args) {
        int peers=int.Parse(args[1]),iterations=int.Parse(args[2]);bool predecode=bool.Parse(args[3]);
        var output=Console.Out;Console.SetOut(TextWriter.Null);
        using var h=new Program.Harness(new System.Text.Json.Nodes.JsonObject { ["predecode"]=predecode },journal:false);
        var site=h.Site;for(uint peer=1;peer<=peers;peer++)site.OnPeerJoined(new(peer),"p");
        var eventType=typeof(Allegiance.Server.Server).Assembly.GetType("Allegiance.Server.ITransportEvent")!;
        var parameter=System.Linq.Expressions.Expression.Parameter(eventType);
        var action=System.Linq.Expressions.Expression.Lambda(typeof(Action<>).MakeGenericType(eventType),System.Linq.Expressions.Expression.Empty(),parameter).Compile();
        var drain=Program.HostType.GetMethod("Drain")!;
        // Bind once through a compiled expression, avoiding reflection/arrays in timing.
        var pump=System.Linq.Expressions.Expression.Lambda<Action>(System.Linq.Expressions.Expression.Block(System.Linq.Expressions.Expression.Call(System.Linq.Expressions.Expression.Constant(h.Host),drain,System.Linq.Expressions.Expression.Constant(action,action.GetType())),System.Linq.Expressions.Expression.Empty())).Compile();
        Program.Setting("DrainBudgetEvents",8192L);Program.Setting("DrainFairShareEvents",256);
        byte[] body=Convert.FromHexString("10002300010000000000000000000000589BC3DF");
        void Tick() {for(uint peer=1;peer<=peers;peer++)site.OnReceive(new(peer),body);pump();}
        pump();for(int i=0;i<1000;i++)Tick();
        long allocated=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();
        for(int i=0;i<iterations;i++)Tick();
        double ns=Stopwatch.GetElapsedTime(start).TotalNanoseconds/(peers*iterations);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
        output.WriteLine(Program.Canonical(Program.Node(new { peers,iterations,predecode,nsPerEvent=ns,allocatedBytes=bytes,bytesPerEvent=(double)bytes/(peers*iterations),scope="borrowed admission+optional predecode+drain; warmed; no handlers/journal/IO" })).TrimEnd());return 0;
    }
}
