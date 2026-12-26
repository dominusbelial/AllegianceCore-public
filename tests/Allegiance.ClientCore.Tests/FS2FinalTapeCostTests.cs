using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Xunit;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>FS2 — what the last seconds cost the server with 400 ships, measured. The memory does not hang on the speed of the machine.</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class FS2FinalTapeCostTests(ITestOutputHelper output)
{
    private static (FinalTapeKeeper Keeper, long Real, double WorstMs, double MeanMs, long Packed) Run(int sectors, double seconds)
    {
        Require.Artwork();
        var mission = P1099ObservationTests.MissionFixture();
        mission.Stage = MissionStage.Started;
        mission.Update(mission.LastUpdate + 0.05);
        for (short i = 0; i < 400; i++)
            FS2FinalEventTests.Put(mission, (short)(300 + i), (short)(i % 2), new(i % 20 * 200, i / 20 * 200, 3000), sectors == 1 || i % 2 == 0 ? (short)10 : (short)20);
        // Every ship shoots all the time: one missile and four rounds of each are on their way.
        var where = sectors == 1 ? new short[] { 10 } : [10, 20];
        foreach (var sector in mission.Sectors)
            foreach (var ship in sector.Models.OfType<Ship>().ToArray())
            {
                sector.Add(new Missile((short)(ship.Id + 1000), sector, mission.Core.MissileTypes.Values.First(), ship.Position, default, new(0, 0, 1), mission.LastUpdate, ship));
                for (short n = 0; n < 4; n++)
                    sector.Add(new Projectile((short)(ship.Id * 4 + n + 3000), sector, mission.Core.ProjectileTypes.Values.First(), ship.Position, default, new(0, 0, 1), 1000, ship));
            }

        // The moments are taken from a standing world: only the keeper's own cost is wanted.
        var keeper = new FinalTapeKeeper();
        var stage = new List<double>();
        long before = GC.GetTotalMemory(forceFullCollection: true);
        for (double t = 0; t < seconds; t += 0.05)
        {
            typeof(Mission).GetProperty(nameof(Mission.LastUpdate))!.SetValue(mission, mission.LastUpdate + 0.05);
            long at = Stopwatch.GetTimestamp();
            keeper.Sample(mission, (_, _) => where);
            stage.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
        }
        long real = GC.GetTotalMemory(forceFullCollection: true) - before;
        keeper.Decided(mission, FS2FinalEventTests.Kill(), null, last: true);
        long packed = keeper.Of()!.Pack(2).Length;
        GC.KeepAlive(keeper);
        return (keeper, real, stage.Skip(20).Max(), stage.Skip(20).Average(), packed);
    }

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void Four_hundred_ships_need_a_known_amount_of_memory(int sectors)
    {
        var (_, atTwelve, worst, mean, packed) = Run(sectors, 13);
        var (_, atThirty, _, _, _) = Run(sectors, 30);
        output.WriteLine(FormattableString.Invariant($"{sectors} sector(s), 400 ships, 400 missiles, 1600 rounds: {atTwelve / 1048576.0:0.0} MB after 13 s, {atThirty / 1048576.0:0.0} MB after 30 s; ") +
            FormattableString.Invariant($"a moment takes {mean:0.00} ms, worst {worst:0.00}; packed for the network {packed / 1024} KB"));
        Assert.InRange(atTwelve, 1 << 20, FinalTapeKeeper.MostBytes);
        Assert.InRange(atThirty, 0, atTwelve * 1.15 + (1 << 20));       // it does not grow with the match
        Assert.InRange(packed, 1, FinalTape.MostPacked);
    }

    /// <summary>The keeper's own count is what stops it, so it must not be less than the truth.</summary>
    [SkippableFact]
    public void The_keeper_counts_what_it_really_takes()
    {
        Require.Artwork();
        var mission = P1099ObservationTests.MissionFixture();
        mission.Stage = MissionStage.Started;
        mission.Update(mission.LastUpdate + 0.05);
        for (short i = 0; i < 400; i++) FS2FinalEventTests.Put(mission, (short)(300 + i), (short)(i % 2), new(i % 20 * 200, i / 20 * 200, 3000));
        var keeper = new FinalTapeKeeper();
        long before = GC.GetTotalMemory(forceFullCollection: true);
        for (int n = 0; n < 200; n++)
        {
            typeof(Mission).GetProperty(nameof(Mission.LastUpdate))!.SetValue(mission, mission.LastUpdate + 0.05);
            keeper.Sample(mission, (_, _) => [(short)10]);
        }
        long real = GC.GetTotalMemory(forceFullCollection: true) - before;
        output.WriteLine($"counted {keeper.Bytes}, real {real}, {(double)real / keeper.Bytes:0.00} of it; per ship and moment {real / 200.0 / 400:0}");
        Assert.InRange(real, keeper.Bytes * 0.6, keeper.Bytes * 1.1);
        GC.KeepAlive(keeper);
    }
}
