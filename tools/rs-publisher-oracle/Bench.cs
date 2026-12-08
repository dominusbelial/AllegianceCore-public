using System.Diagnostics;
using Allegiance.Core.Transport;

namespace RsPublisherOracle;

/// <summary>
/// RS-H60 item 5 (report only): the publication cost of the production
/// <c>BroadcastPublisher</c> at 1 and 200 recipients. Each tick builds one
/// snapshot with N frozen deliveries (a 24-byte payload, alternating lanes),
/// then the measured window is submit+flush — the production path minus the
/// projection build, which RS-H61+ owns. The container counter must stay at
/// its high-water (pool reuse); the submit-side allocation delta uses the
/// GC's thread counter (the publisher thread's own allocations are not
/// observable from here — the Rust arm proves zero there with a counting
/// allocator).
/// </summary>
internal static class Bench
{
    private static Action<object, ReadOnlyMemory<byte>> _handler = null!;
    private static long _offers;

    internal static int Run(string[] args, TextWriter stdout)
    {
        var ticks = args.Length > 0 ? int.Parse(args[0]) : 500;
        foreach (var recipients in new[] { 1, 200 })
        {
            var (mean_ns, containers, submit_alloc, offers) = Measure(recipients, ticks);
            stdout.WriteLine(
                $"recipients={recipients} mean_us_per_tick={mean_ns / 1000d:F1} " +
                $"mean_ns_per_delivery={mean_ns / recipients:F0} " +
                $"containers_created_during_run={containers} " +
                $"caller_alloc_bytes_per_tick={submit_alloc / ticks} offers={offers}");
        }
        return 0;
    }

    private static (double, long, long, long) Measure(int recipients, int ticks)
    {
        _offers = 0;
        _handler = (_, _) => Interlocked.Increment(ref _offers);
        var publisher = BuildPublisher();
        var payload = new byte[24];
        for (var i = 0; i < payload.Length; i++) payload[i] = (byte)(i + recipients);

        // Warm-up: pools, the stream index and the transport queues reach
        // their high-water.
        for (var tick = 0; tick < 100; tick++)
            OneTick(publisher, recipients, payload, tick);

        var containersBefore = ReadLong(publisher, "SnapshotContainersCreated");
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        // The whole tick (build + submit + flush) is the measured window, so
        // the numbers match the Rust bench's shape; the caller-side allocation
        // delta includes the builder's per-delivery byte[] (C# production
        // allocates those too — the publisher-side zero is proven by the
        // container counter and the Rust counting allocator).
        for (var tick = 100; tick < 100 + ticks; tick++)
            OneTick(publisher, recipients, payload, tick);
        watch.Stop();
        allocTotal += GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        var mean_ns = (double)watch.Elapsed.Ticks * 100 / ticks; // 100 ns per tick
        var containers = ReadLong(publisher, "SnapshotContainersCreated") - containersBefore;
        var result = (mean_ns, containers, allocTotal, _offers);
        allocTotal = 0;
        return result;
    }

    private static long allocTotal;

    private static object Build(object publisher, int recipients, byte[] payload, int tick)
    {
        var snapshot = Live.Call(publisher, "Rent", 1000L + tick);
        var deliveries = (System.Collections.IList)Program
            .SnapshotType.GetField("Deliveries", Program.F)!
            .GetValue(snapshot)!;
        for (var i = 0; i < recipients; i++)
        {
            var packet = Activator.CreateInstance(Program.PacketType, Program.F, null,
                new object[] { (byte[])payload.Clone() }, null)!;
            var delivery = Activator.CreateInstance(Program.DeliveryType, Program.F, null,
                new object[]
                {
                    new ConnectionId((uint)(i + 1)), packet, i == 0 ? 0 : (i % 7) + 1,
                    i % 2 == 0, Enum.ToObject(Program.CategoryType, (byte)(i % 5)), 0,
                }, null)!;
            deliveries.Add(delivery);
        }
        return snapshot;
    }

    private static void OneTick(object publisher, int recipients, byte[] payload, int tick)
    {
        var snapshot = Build(publisher, recipients, payload, tick);
        Live.Call(publisher, "Submit", snapshot);
        Live.Call(publisher, "Flush");
    }

    private static long ReadLong(object target, string name) =>
        (long)Live.Get(target, name)!;

    private static void InvokeHandler(object delivery, ReadOnlyMemory<byte> memory) =>
        _handler(delivery, memory);

    private static object BuildPublisher()
    {
        var actionType = typeof(Action<,>).MakeGenericType(Program.DeliveryType,
            typeof(ReadOnlyMemory<byte>));
        var handlerMethod = typeof(Bench).GetMethod(nameof(InvokeHandler),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var paramDelivery = System.Linq.Expressions.Expression.Parameter(Program.DeliveryType, "d");
        var paramMemory = System.Linq.Expressions.Expression.Parameter(typeof(ReadOnlyMemory<byte>), "m");
        var body = System.Linq.Expressions.Expression.Call(handlerMethod,
            System.Linq.Expressions.Expression.Convert(paramDelivery, typeof(object)), paramMemory);
        var compiled = System.Linq.Expressions.Expression
            .Lambda(actionType, body, paramDelivery, paramMemory).Compile();
        var ctor = Program.PublisherType.GetConstructors(Program.F)
            .Single(c => c.GetParameters().Length == 4
                && c.GetParameters()[0].ParameterType == actionType);
        return ctor.Invoke(new object[] { compiled, 4, true, true });
    }
}