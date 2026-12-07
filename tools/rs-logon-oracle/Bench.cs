using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsLogonOracle;

/// <summary>Logon and ping cost of the unchanged server (report only, item 5).
/// Debug-build oracle, `GC.GetAllocatedBytesForCurrentThread`; each logon uses a
/// fresh peer id so it is a genuinely fresh admission.</summary>
internal static class Bench
{
    public static int Run(int iterations, TextWriter stdout)
    {
        JsonNode configNode = new JsonObject
        {
            ["maps"] = new JsonArray(),
            ["missions"] = new JsonArray(new JsonObject
            {
                ["cookie"] = 1,
                ["over"] = false,
                ["password"] = "",
                ["sides"] = new JsonArray(
                    new JsonObject { ["id"] = 0, ["civId"] = 1, ["name"] = "Alpha",
                        ["rgba"] = new JsonArray(1060945085, 1059102881, 0, 1065353216) },
                    new JsonObject { ["id"] = 1, ["civId"] = 3, ["name"] = "Bravo",
                        ["rgba"] = new JsonArray(0, 1057655435, 1062853082, 1065353216) }),
            }),
            ["reservedShipIds"] = new JsonArray(8096, 8097),
        };
        using var server = Program.Boot(configNode);
        var capture = new Program.Capture();
        capture.Attach(server);
        var process = typeof(Srv).GetMethod("TestProcessDatagram", Program.F)!;
        var pingInterval = typeof(Srv).Assembly.GetType("Allegiance.Server.ServerHost")!
            .GetProperty("MinPingReplyIntervalMs", Program.F)!;
        pingInterval.SetValue(null, 0L);

        static byte[] Logon(string name, uint time) => new LogonRequest
        {
            CharacterName = name,
            FedsrvVer = LogonRequest.MsgVer,
            Time = time,
            DwCookie = uint.MaxValue,
            CrcFileList = -1,
        }.Encode();

        // Warm up both paths (JIT, first-touch allocations).
        for (uint i = 0; i < 8; i++)
            process.Invoke(server, [new ConnectionId(9000 + i), FedPacket.Pack(new[] { Logon("Warm", i) })]);
        var pingBytes = new Ping { TimeClient = 1, TimeServer = 0, Fmg = 0 }.Encode();
        process.Invoke(server, [new ConnectionId(9999), FedPacket.Pack(new[] { pingBytes })]);

        long before = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
            process.Invoke(server, [new ConnectionId((uint)(100 + i)),
                FedPacket.Pack(new[] { Logon("BenchPilot", (uint)i) })]);
        clock.Stop();
        long logonBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        double logonMicroseconds = clock.Elapsed.TotalMicroseconds / iterations;

        var pingPacket = FedPacket.Pack(new[] { pingBytes });
        before = GC.GetAllocatedBytesForCurrentThread();
        clock.Restart();
        for (int i = 0; i < iterations; i++)
            process.Invoke(server, [new ConnectionId(9999), pingPacket]);
        clock.Stop();
        long pingBytesAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
        double pingMicroseconds = clock.Elapsed.TotalMicroseconds / iterations;

        stdout.Write(Program.Print(new JsonObject
        {
            ["iterations"] = iterations,
            ["logon"] = new JsonObject
            {
                ["bytesPerCall"] = (double)logonBytes / iterations,
                ["microsecondsPerCall"] = logonMicroseconds,
            },
            ["ping"] = new JsonObject
            {
                ["bytesPerCall"] = (double)pingBytesAllocated / iterations,
                ["microsecondsPerCall"] = pingMicroseconds,
            },
        }));
        return 0;
    }
}
