namespace Allegiance.ClientCore.Flight;

/// <summary>
/// The one server clock of a session: own ship, turret, other ships, rocks, treasures, probes, mines and chaff all read it.
/// It is native's (<c>clintlib/appmsg.cpp:393-441</c>, <c>clintlib/clintlib.h:860-869</c>): the offset is the server's stamp
/// plus half the round trip, a sample with a longer round trip than usual counts one eighth and a better one counts half.
/// </summary>
/// <remarks>
/// Four things native does not need, because its server clock is the wall clock and never stops:
/// <list type="bullet">
/// <item>The client side is simulation time: it runs at the advertised <c>TimescaleUpdate</c> rate and never steps.</item>
/// <item>An offset the newest echo proves impossible is moved to the nearest possible one. The server read its clock
/// somewhere inside the round trip, so the true offset is at most half the round trip away from the sample. Native's
/// weights alone would need a minute to follow a server that fell behind.</item>
/// <item>A stamp without a round trip (the countdown broadcast, old recordings) sets the clock only until the first
/// real echo.</item>
/// <item>A first echo slower than native's limit of one second one way sets the clock the same rough way. Native has no
/// clock then, and this client could not report its ship.</item>
/// </list>
/// Written by the receive thread and read by the game thread, hence the lock.
/// </remarks>
public sealed class OwnShipServerClock : Allegiance.Core.Sim.IIgcSite
{
    /// <summary>Native ignores an echo that took longer than this one way (appmsg.cpp:402).</summary>
    public const double MaxLagMs = 1000;
    /// <summary>The server answers once a tick, and its stamp may be that much off.</summary>
    private const double StampSlackMs = 50;

    private readonly Lock _gate = new();
    private bool _started;          // the client side has an anchor
    private bool _ready;            // some server stamp was seen
    private bool _measured;         // a real round trip was seen
    private double _clientMs;
    private long _localMs;
    private double _offsetMs;       // server minus client simulation time
    private double _lagMs;          // smoothed, one way (native m_serverLag)
    private uint _lastSample;
    private double _timeScale = 1;

    public bool Ready { get { lock (_gate) return _ready; } }

    /// <summary>True once an echo with a known round trip has set the clock.</summary>
    public bool Measured { get { lock (_gate) return _measured; } }

    /// <summary>The smoothed one-way delay in milliseconds (native <c>m_serverLag</c>).</summary>
    public double LagMs { get { lock (_gate) return _lagMs; } }

    /// <summary>Clear the old server epoch on reconnect (native clintlib.cpp:1443), never on mission rotation:
    /// the port preserves SimNow across missions on the same connection.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _started = _ready = _measured = false;
            _clientMs = _offsetMs = _lagMs = 0;
            _localMs = 0;
            _lastSample = 0;
            _timeScale = 1;
        }
    }

    /// <summary>Integrate the previous rate up to the change before adopting the new server simulation rate.</summary>
    public void SetTimeScale(double timeScale, long localMs)
    {
        if (!double.IsFinite(timeScale) || timeScale is < 0 or > 1 || (timeScale > 0 && timeScale < .1)) return;
        lock (_gate)
        {
            if (timeScale == _timeScale) return;
            Anchor(localMs);
            _timeScale = timeScale;
        }
    }

    /// <summary>A server stamp whose round trip nobody measured. The delay is not in it, so the clock runs late by it.</summary>
    public void AddSample(uint serverSimMs, long localRecvMs)
    {
        lock (_gate)
            if (!_measured && Fresh(serverSimMs, localRecvMs)) Rough(serverSimMs, localRecvMs);
    }

    /// <summary>The server's answer to our own ping (native FM_CS_PING, appmsg.cpp:393-441).</summary>
    /// <param name="roundTripMs">Local milliseconds between sending the ping and receiving the answer.</param>
    public void AddEcho(uint serverSimMs, long localRecvMs, double roundTripMs)
    {
        lock (_gate)
        {
            if (!Fresh(serverSimMs, localRecvMs)) return;
            double lag = roundTripMs / 2;                                   // "Assume lag evenly split"
            if (!(lag >= 0 && lag < MaxLagMs)) { if (!_ready) Rough(serverSimMs, localRecvMs); return; }
            Anchor(localRecvMs);
            double simLag = lag * _timeScale;                               // the server's clock ran slower meanwhile
            double sample = serverSimMs + simLag - _clientMs;
            if (!_measured)
            {
                _offsetMs = sample;
                _lagMs = lag;
            }
            else if (lag > _lagMs)
            {
                _offsetMs += (sample - _offsetMs) / 8;
                _lagMs = (_lagMs * 7 + lag) / 8;
            }
            else
            {
                _offsetMs += (sample - _offsetMs) / 2;
                _lagMs = (_lagMs + lag) / 2;
            }
            _offsetMs = Math.Clamp(_offsetMs, sample - simLag - StampSlackMs, sample + simLag + StampSlackMs);
            _lastSample = serverSimMs;
            _ready = _measured = true;
        }
    }

    // Duplicate or reordered echoes cannot move the clock backwards.
    private bool Fresh(uint serverSimMs, long localRecvMs) =>
        !_ready || (serverSimMs > _lastSample && localRecvMs >= _localMs);

    private void Rough(uint serverSimMs, long localRecvMs)
    {
        Anchor(localRecvMs);
        _offsetMs = serverSimMs - _clientMs;
        _lastSample = serverSimMs;
        _ready = true;
    }

    private void Anchor(long localMs)
    {
        if (_started && localMs < _localMs) return;
        _clientMs = ClientMs(localMs);
        _localMs = localMs;
        _started = true;
    }

    private double ClientMs(double localMs) => !_started ? localMs
        : _clientMs + Math.Max(0, localMs - _localMs) * _timeScale;

    /// <summary>Server sim-ms at the given local monotonic instant; zero until a stamp establishes the server epoch.</summary>
    public uint ServerTimeMs(long localMs)
    {
        lock (_gate)
        {
            if (!_ready) return 0;
            double estimate = ClientMs(localMs) + _offsetMs;
            // A whole number of milliseconds must not lose one to the last bit of the sum.
            return estimate <= 0 ? 0u : (uint)(estimate + 1e-6);
        }
    }

    /// <summary>Local simulation time at a monotonic wall instant, before and after the first stamp. Rate changes
    /// integrate before reanchoring, including pause; no inverse division by rate.</summary>
    public double ClientTimeSeconds(long localMs) { lock (_gate) return ClientMs(localMs) / 1000.0; }

    /// <summary>The same for an instant that is not a whole millisecond.</summary>
    public double ClientTimeAt(double localSeconds) { lock (_gate) return ClientMs(localSeconds * 1000) / 1000.0; }

    // Native clintlib/clintlib.h:860-869: add/subtract the same session offset.
    // Inputs are simulation seconds; wire factories perform the ms encoding.
    public double ServerTimeFromClientTime(double timeClient) { lock (_gate) return !_ready ? timeClient : timeClient + _offsetMs / 1000.0; }

    public double ClientTimeFromServerTime(double timeServer) { lock (_gate) return !_ready ? timeServer : timeServer - _offsetMs / 1000.0; }
}
