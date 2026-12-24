namespace Allegiance.ClientCore.State;

/// <summary>
/// HS1 — how long each rock has turned since the attitude in its export. The server collides with a rock
/// in the attitude it has at that moment, so the drawn one must follow the same clock from the same start.
/// Native has both halves: the export carries the current attitude (<c>Igc/asteroidigc.cpp:91-97</c>) and
/// the client's own model turns on from there (<c>Igc/modelIGC.cpp:76-99</c>) in every sector, seen or not
/// (<c>Igc/clusterIGC.cpp:233-252</c>). Seconds are server simulation seconds: time dilation, a pause, a
/// stalled frame and a stay in another sector all count right. What is left is the message's own travel time.
/// </summary>
public sealed partial class ClientWorld
{
    private readonly Dictionary<short, double> _asteroidExportSeconds = new();
    private (double Seconds, double Local, double Rate)? _observedRocks;

    /// <summary>Changes with every rock export: a cached copy of the records is then out of date.</summary>
    public long AsteroidExports { get; private set; }

    // Server seconds once a PING has set that clock, local seconds before it.
    private double RockClockSeconds() => _importClock.ServerTimeFromClientTime(ClientSimulationTimeSeconds);

    private void StampAsteroid(short id)
    {
        _asteroidExportSeconds[id] = RockClockSeconds();
        AsteroidExports++;
    }

    // The first PING moves the clock from local to server seconds; the stamps move with it.
    private void RebaseAsteroidStamps()
    {
        foreach (short id in _asteroidExportSeconds.Keys.ToArray())
            _asteroidExportSeconds[id] = _importClock.ServerTimeFromClientTime(_asteroidExportSeconds[id]);
        AsteroidExports++;   // OS2 keeps the stamps with its copy of the records
    }

    private void ForgetAsteroidSpin()
    {
        _asteroidExportSeconds.Clear();
        _observedRocks = null;
    }

    /// <summary>The embedded spectator reads the simulation itself: its rocks come as authored, with the
    /// seconds they have turned since (<see cref="Allegiance.Core.Model.Sector.RockSeconds"/>). Samples are 0.1 s apart,
    /// so the pace between the last two carries the picture to the next.</summary>
    public void ObserveRockSeconds(double seconds)
    {
        double now = NowSeconds(), rate = 0;
        if (_observedRocks is { } last)
        {
            if (now <= last.Local) return;
            rate = Math.Max(0, (seconds - last.Seconds) / (now - last.Local));
        }
        _observedRocks = (seconds, now, rate);
    }

    /// <summary>Simulation seconds the rock has turned past the attitude in <see cref="Asteroids"/>.</summary>
    public double AsteroidSpinSeconds(short id)
    {
        if (_observedRocks is { } seen) return seen.Seconds + Math.Clamp(NowSeconds() - seen.Local, 0, .25) * seen.Rate;
        return _asteroidExportSeconds.TryGetValue(id, out double since) ? Math.Max(0, RockClockSeconds() - since) : 0;
    }
}
