// Proof-only observation/stub hooks, compiled into scratch Core. No production seam.
using System.Buffers.Binary;
using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

public static class StageProbe
{
    public static Action<string,Sector?,int,double,double>? Handler;
    public static readonly HashSet<Ship> StoppedShips = [];
    public static void Emit(string stage, Sector? sector, int id, double time, double delta)
        => Handler?.Invoke(stage, sector, id, time, delta);
    public static bool Stopped(Ship ship) => StoppedShips.Contains(ship);
    public static bool Plot(Sector sector, Ship ship, double now)
    {
        Emit("plot", sector, ship.Id, now, now-ship.LastUpdate);
        return Stopped(ship) || ship.PlotMove(now);
    }
    public static void Schedule(Sector sector, double deadline, short token)
    {
        byte[] bytes = new byte[DataMissileTypeIGC.Size];
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(446), token);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(448), 2); // dual: source detonation, no partner
        var missile = DataMissileTypeIGC.Decode(bytes);
        byte[] warp = new byte[DataWarpIGC.Size];
        var resolved = new ResolvedWarp(DataWarpIGC.Decode(warp), null);
        typeof(Sector).GetMethod("ScheduleWarpBomb", BindingFlags.Instance|BindingFlags.NonPublic)!
            .Invoke(sector, [deadline, resolved, missile]);
    }
}
