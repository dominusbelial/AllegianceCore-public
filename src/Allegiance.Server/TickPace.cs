namespace Allegiance.Server;

/// <summary>
/// When the next tick is due. The simulation clock advances by one period a tick, so ticks have to come at one period of
/// real time on average: native's server clock is the wall clock, and clients run their own between two pings
/// (<c>clintlib/appmsg.cpp:393-441</c>).
/// </summary>
/// <remarks>
/// Every tick has its place in a timetable. Waiting "the rest of the period" instead let each error add up: a sleep loses
/// the fraction of its millisecond (the clock ran 0.7 % fast, 40 ms between two pings), and a tick that took longer than
/// its period was never made up. Seconds of any steady clock.
/// </remarks>
internal sealed class TickPace
{
    /// <summary>A server that is further behind (a pause, a sleeping computer) starts a new timetable instead of racing.</summary>
    internal const double MaxBehindSeconds = 0.25;

    private double _due = double.NaN;

    /// <summary>A tick that began <paramref name="cost"/> seconds ago is done. Seconds to wait; zero when the next is due.</summary>
    internal double Wait(double now, double cost, double period)
    {
        _due = double.IsNaN(_due) ? now - cost + period : _due + period;
        if (now - _due > MaxBehindSeconds) _due = now;
        return Math.Max(0, _due - now);
    }
}
