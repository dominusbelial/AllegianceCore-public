// Opt-in measurement methods included only by the scratch publish in the report.
using System.Diagnostics;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.JSInterop;

public static class ReviewDiagnostics
{
    [JSInvokable("ReviewCallstack")]
    public static string Callstack() => Environment.StackTrace;

    [JSInvokable("ReviewCounters")]
    public static double[] Counters()
    {
        // Unsupported Mono counters get a distinct sentinel.
        static double Read(Func<double> f)
        {
            try { return f(); }
            catch (Exception ex) when (ex is NotSupportedException or NotImplementedException) { return -1; }
        }
        return [Read(() => GC.GetTotalAllocatedBytes(true)), Read(() => GC.GetTotalPauseDuration().TotalMilliseconds),
            GC.CollectionCount(0), GC.CollectionCount(GC.MaxGeneration), GC.GetTotalMemory(false)];
    }

    [JSInvokable("ReviewMicro")]
    public static double[][] Micro(byte[] coreBytes, byte[] mapBytes)
    {
        var core = StaticCore.Load(IgcReader.Parse(coreBytes));
        var map = MissionMap.Load(IgcReader.Parse(mapBytes));
        var rows = new List<double[]>();
        foreach (int perSide in new[] { 1, 5, 10 })
        {
            var mission = Mission.Assemble(core, map, [new SideSpec(0,"Alpha",1),new SideSpec(1,"Bravo",3)], new NullIgcSite());
            mission.Stage = MissionStage.Started;
            var sector = mission.Sectors.First(s => s.Stations.Count == 0);
            var ships = new List<Ship>();
            for (short i = 0; i < 2 * perSide; i++)
            {
                var ship = new Ship((short)(30000+i), core.HullTypes[444], new Vector3(i*160,700,1000), Vector3.Zero, Orientation.Identity) { SideId=(short)(i%2) };
                mission.PlaceShip(ship,sector);
                ships.Add(ship);
            }
            int tick = 0;
            var message = HeavyShipsUpdate.FromShips(0, Vector3.Zero, ships);
            var packet = FedPacket.Pack(message.Encode());
            double[] Measure(Action step, int batch, int samples)
            {
                for (int i=0; i<100; i++) step();
                var timings = new double[samples];
                long startBytes = GC.GetAllocatedBytesForCurrentThread();
                for (int i=0; i<samples; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    for (int j=0; j<batch; j++) step();
                    timings[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / batch;
                }
                long bytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
                Array.Sort(timings);
                return [timings.Average(),timings[(int)Math.Ceiling(samples*.95)-1],(double)bytes/(samples*batch)];
            }
            rows.Add([perSide, mission.Sectors.Count, packet.Length,
                ..Measure(() => mission.Update(++tick * .05),4,100),
                ..Measure(() => GC.KeepAlive(FedPacket.Pack(message.Encode())),50,100),
                ..Measure(() => GC.KeepAlive(HeavyShipsUpdate.Decode(FedPacket.Unpack(packet)[0])),50,100)]);
            if (sector.UpdateCount < tick) throw new InvalidOperationException("Sector did not advance on every mission tick");
        }
        return rows.ToArray();
    }
}
