using Allegiance.Server;

namespace Allegiance.Core.Tests;

/// <summary>The server's simulation clock keeps real time, whatever a tick costs and however short a sleep is.</summary>
public sealed class TickPaceTests
{
    private const double Period = 0.05;

    /// <summary>Real seconds that a number of ticks take when a sleep loses the fraction of its millisecond.</summary>
    private static double Run(int ticks, Func<int, double> cost, double late = 0)
    {
        var pace = new TickPace();
        double now = 1000;
        for (int i = 0; i < ticks; i++)
        {
            now += cost(i);
            double wait = pace.Wait(now, cost(i), Period);
            if (wait > 0) now += Math.Floor(wait * 1000) / 1000 + late;
        }
        return now - 1000;
    }

    [Theory]
    [InlineData(0.0005, 0)]
    [InlineData(0.0074, 0)]
    [InlineData(0.0123, 0.0003)]
    public void A_sleep_without_its_fraction_does_not_add_up(double cost, double late)
        => Assert.InRange(Run(12000, _ => cost, late), 600 - 0.01, 600 + 0.01);

    [Fact]
    public void A_long_tick_is_made_up_by_the_next_ones()
        => Assert.InRange(Run(12000, i => i % 100 == 7 ? 0.12 : 0.004), 600 - 0.01, 600 + 0.01);

    [Fact]
    public void After_a_long_stop_the_server_does_not_race()
    {
        var pace = new TickPace();
        pace.Wait(1, 0.01, Period);
        Assert.Equal(0, pace.Wait(60, 0.01, Period));
        Assert.Equal(Period - 0.01, pace.Wait(60.01, 0.01, Period), 6);
    }
}
