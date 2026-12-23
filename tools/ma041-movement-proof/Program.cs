using System.Diagnostics;
using System.Globalization;
using Allegiance.Core.Collision;
using MA041MovementProof;

// ma041-movement-proof scenarios          print the report for one match with every kind of pilot
// ma041-movement-proof cost [players] [s]  server tick cost with the report off and on, in turns
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var stdout = Console.Out;
string mode = args.ElementAtOrDefault(0) ?? "scenarios";
if (mode == "scenarios")
{
    Console.SetOut(TextWriter.Null);
    using var lab = new MovementLab(report: true);
    LabPilot Pilot(string name, int slot, LabLink? up = null, LabLink? down = null, Cheat cheat = Cheat.None)
    {
        var p = lab.Add(name, new(0, 400 * slot - 1800, 3000));
        p.Controls = t => MovementLab.Weave(t, slot);
        if (up is not null) p.Up = up;
        if (down is not null) p.Down = down;
        p.Cheat = cheat;
        return p;
    }
    Pilot("Good line", 0);
    Pilot("Far away", 1, new(0.3, 0.05, 0, 11), new(0.3, 0.05, 0, 12));
    Pilot("Some loss", 2, new(0.05, 0.02, 0.05, 13), new(0.05, 0.02, 0.05, 14));
    Pilot("Heavy loss", 3, new(0.1, 0.05, 0.3, 15), new(0.1, 0.05, 0.3, 16));
    Pilot("Stalling line", 8, new(0.1, 0.05, 0.02, 17, 8, 2), new(0.1, 0.05, 0.02, 18, 8, 2));
    Pilot("Too fast", 4, cheat: Cheat.FasterThanTheHull).Controls = MovementLab.FullThrottle;
    Pilot("Hidden distance", 5, cheat: Cheat.HiddenExtraDistance).Controls = MovementLab.FullThrottle;
    Pilot("Too fast, weaving", 9, cheat: Cheat.FasterThanTheHull);
    Pilot("Jumps", 6, cheat: Cheat.Jumps);
    var brief = Pilot("Brief cheat", 7, cheat: Cheat.FasterThanTheHull);
    (brief.CheatFrom, brief.CheatUntil, brief.Controls) = (20, 30, MovementLab.FullThrottle);
    lab.Seat();
    lab.Run(180);
    var players = lab.Server.TestMovementReport!.Players(lab.Mission).ToArray();
    var names = players.Select(p => (p.Name, p.Judged, p.Corrections, p.LargestBurst, Causes: string.Join('/', p.Causes), p.Unusual)).ToArray();
    var lines = lab.EndMatch();
    Console.SetOut(stdout);
    Console.WriteLine("pilot                updates corrections largest-burst launch/warp/collision/connection/none unusual");
    foreach (var p in names) Console.WriteLine($"{p.Name,-20} {p.Judged,7} {p.Corrections,11} {p.LargestBurst,13} {p.Causes,38} {p.Unusual}");
    Console.WriteLine();
    foreach (string line in lines) Console.WriteLine(line);
    return 0;
}
if (mode == "cost")
{
    int players = int.Parse(args.ElementAtOrDefault(1) ?? "200"), seconds = int.Parse(args.ElementAtOrDefault(2) ?? "50");
    Console.SetOut(TextWriter.Null);
    MovementLab Build(bool report)
    {
        var lab = new MovementLab(report);
        // Spread out: the game itself damages ships in a crowded sector.
        var sectors = lab.EmptySectors.ToArray();
        for (int i = 0; i < players; i++)
        {
            int slot = i;
            var p = lab.Add($"Pilot {i}", new(i / sectors.Length * 300 - 3000, 0, 3000), side: (short)(i % 2), sector: sectors[i % sectors.Length]);
            p.Controls = t => MovementLab.Weave(t, slot);
            p.Up = new(0.05, 0.02, 0.02, 100 + i);
            p.Down = new(0.05, 0.02, 0.02, 900 + i);
            if (i % 20 == 0) (p.Cheat, p.Controls) = (Cheat.FasterThanTheHull, MovementLab.FullThrottle);
        }
        lab.Seat();
        for (int i = 0; i < 100; i++) lab.Step();                      // warm up both before timing
        return lab;
    }
    var ms = new List<double>[] { [], [] };
    var bytes = new long[2];
    int corrections = 0, updates = 0, rounds = 0, flying = 0;
    var clock = Stopwatch.StartNew();
    // Rounds of three simulated minutes: later the wide circles leave the sector and pilots drop out.
    while (clock.Elapsed.TotalSeconds < seconds)
    {
        using var off = Build(false);
        using var on = Build(true);
        for (int tick = 0; tick < 3600 && clock.Elapsed.TotalSeconds < seconds; tick++)
        {
            // The two servers fly the same match in turns, so machine noise falls on both.
            for (int k = 0; k < 2; k++)
            {
                int arm = (tick + k) % 2;
                var lab = arm == 0 ? off : on;
                lab.PilotsAct();
                long allocated = GC.GetTotalAllocatedBytes(), start = Stopwatch.GetTimestamp();
                lab.ServerTick();
                ms[arm].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                bytes[arm] += GC.GetTotalAllocatedBytes() - allocated;
            }
        }
        rounds++;
        flying = on.Pilots.Count(p => p.Ship.StationId is null);
        corrections += on.Server.TestMovementReport!.Players(on.Mission).Sum(p => p.Corrections);
        updates += on.Server.TestMovementReport!.Players(on.Mission).Sum(p => p.Judged);
    }
    Console.SetOut(stdout);
    Console.WriteLine($"players={players} still flying at the end={flying} rounds={rounds} ticks per arm={ms[0].Count} updates judged={updates} corrections={corrections}");
    for (int arm = 0; arm < 2; arm++)
    {
        var sorted = ms[arm].Order().ToArray();
        Console.WriteLine($"{(arm == 0 ? "off" : "on "),-4} mean={sorted.Average():0.000}ms median={sorted[sorted.Length / 2]:0.000}ms p95={sorted[(int)(sorted.Length * .95)]:0.000}ms bytes/tick={bytes[arm] / sorted.Length}");
    }
    var paired = ms[1].Zip(ms[0], (a, b) => a - b).Order().ToArray();
    Console.WriteLine($"on minus off, paired per tick: median={1000 * paired[paired.Length / 2]:0.0}us mean={1000 * paired.Average():0.0}us");

    // The recorder alone, without the tick around it.
    var report = new Allegiance.Server.MovementReport();
    Console.SetOut(TextWriter.Null);
    using var solo = Build(true);
    Console.SetOut(stdout);
    var record = report.For(null, solo.Mission, solo.Pilots[0].Ship, "solo");
    const int calls = 5_000_000;
    long t0 = Stopwatch.GetTimestamp(), a0 = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < calls; i++)
    {
        double now = i * 0.15;
        record = report.For(record, solo.Mission, solo.Pilots[0].Ship, "solo");
        Allegiance.Server.MovementReport.Heard(record, now, true);
        Allegiance.Server.MovementReport.Accepted(record, now, 0.1f);
    }
    double ns = Stopwatch.GetElapsedTime(t0).TotalNanoseconds / calls;
    Console.WriteLine($"recorder alone: {ns:0.0} ns and {(GC.GetAllocatedBytesForCurrentThread() - a0) / calls} bytes per update; "
        + $"{players} players at 6.7 updates/s and 20 ticks/s = {ns * players * 6.67 / 20 / 1000:0.00} us per tick");
    return 0;
}
Console.Error.WriteLine("use: scenarios | cost [players] [seconds]");
return 2;
