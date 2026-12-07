using System.Diagnostics;
using System.Security.Cryptography;
using Allegiance.Core.Identity;

namespace RsIdentityOracle;

/// <summary>
/// RS-H33 item 6 (report only): the C# side of the join-token verification
/// cost — <see cref="JoinTokens.Verify"/> over a throwaway token on a
/// throwaway key, timed and allocation-counted on the Debug runtime.
/// </summary>
internal static class Bench
{
    public static int Run(string[] args)
    {
        int iterations = args.Length > 1 ? int.Parse(args[1]) : 2000;
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_780_000_000_000);
        string token = JoinTokens.Issue(key, "https://lobby.invalid", "server-bench",
            Guid.NewGuid().ToString("N"), "Bench Pilot", now);
        // Warm up.
        for (int i = 0; i < 50; i++)
        {
            JoinTokens.Verify(token, key, "https://lobby.invalid", "server-bench", now);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        var stopwatch = Stopwatch.StartNew();
        int accepted = 0;
        for (int i = 0; i < iterations; i++)
        {
            if (JoinTokens.Verify(token, key, "https://lobby.invalid", "server-bench", now) is not null)
            {
                accepted++;
            }
        }
        stopwatch.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
        {
            accepted,
            iterations,
            avgNs = stopwatch.Elapsed.TotalNanoseconds / iterations,
            allocatedBytesPerOp = (double)allocated / iterations,
        }));
        return 0;
    }
}