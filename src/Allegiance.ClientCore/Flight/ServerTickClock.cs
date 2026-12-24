namespace Allegiance.ClientCore.Flight;

/// <summary>
/// The server's simulation time at a loop tick. Native stamps a ship update with the server's clock
/// (<c>FedSrv/FedSrv.CPP:3996</c>); this port stamps it with the number of the server's tick
/// (<c>Server.Broadcast.cs</c>), and only PING carries the clock. One tick is one period of simulation time at the
/// current time scale, so one pair of both is enough for all later ticks.
/// </summary>
/// <remarks>
/// The pair comes from the order in which the server works: it answers a ping while it reads its input, then advances its
/// clock by one period, then sends the poses of that tick. So the first tick newer than all ticks before the echo is one
/// period after the echo's stamp. On UDP an echo that had to be sent again arrives after the poses of later ticks, and the
/// pair is wrong by up to its round trip. So a pair counts by its round trip: of the last three quick ones the middle one
/// counts, and a slow one only moves the result to the nearest value it allows. Not thread safe: the world calls it
/// under its gate. No allocation.
/// </remarks>
public sealed class ServerTickClock
{
    /// <summary>What <c>ServerConfig.UpdatesPerSecond</c> is unless a server sets it: 20 a second, as native.</summary>
    public const double DefaultPeriod = 1.0 / 20.0;

    private double _baseSeconds;
    private uint _baseTick, _newest;
    private double _scale = 1;
    private double _echoSeconds = double.NaN, _echoLocal, _echoTrip;
    private double _trip;           // what a round trip usually takes, by the quick ones
    private readonly double[] _off = new double[3];
    private int _pairs;
    private double _pairSeconds;
    private uint _pairTick;
    private bool _pairSameScale;

    public double Period { get; private set; } = DefaultPeriod;
    /// <summary>True once one pair is known.</summary>
    public bool Ready => _pairs > 0;
    /// <summary>True once a second pair has confirmed the tick rate.</summary>
    public bool Confirmed { get; private set; }

    public void Reset()
    {
        _baseSeconds = 0; _baseTick = _newest = 0; _scale = 1; _echoSeconds = double.NaN; _trip = 0;
        _pairs = 0; _pairSameScale = false; Period = DefaultPeriod; Confirmed = false;
    }

    /// <summary>The server's simulation time, in seconds, when it stamped <paramref name="tick"/>.</summary>
    public double Seconds(uint tick) => _baseSeconds + ((double)tick - _baseTick) * Period * _scale;

    public void SetTimeScale(double scale)
    {
        if (scale == _scale) return;
        _baseSeconds = Seconds(_newest);
        _baseTick = _newest;
        _scale = scale;
        _pairSameScale = false;
    }

    /// <summary>An echo of our ping arrived, stamped with the clock before this tick's advance.</summary>
    /// <param name="roundTrip">Seconds since we sent it.</param>
    public void Echo(double serverSeconds, double local, double roundTrip) =>
        (_echoSeconds, _echoLocal, _echoTrip) = (serverSeconds, local, roundTrip);

    /// <summary>A pose of this tick arrived.</summary>
    public void Tick(uint tick, double local)
    {
        if (tick <= _newest) return;
        _newest = tick;
        if (double.IsNaN(_echoSeconds)) return;
        // Without a steady stream some ticks went by unseen between the echo and this pose.
        double unseen = Math.Max(0, Math.Round((local - _echoLocal) / Period));
        double seconds = _echoSeconds + (1 + unseen) * Period * _scale;
        _echoSeconds = double.NaN;

        bool quick = _pairs == 0 || _echoTrip <= _trip + Period;
        if (_pairs > 0 && quick && _echoTrip < _trip - Period) _pairs = 0;      // the pairs so far were slow ones
        _trip = _pairs == 0 || _echoTrip < _trip ? _echoTrip : _trip + (_echoTrip - _trip) / 8;
        if (!quick)
        {
            double error = seconds - Seconds(tick);
            _baseSeconds += Math.Max(0, error - Period * _scale) + Math.Min(0, error + (_echoTrip + Period) * _scale);
            return;
        }
        if (_pairSameScale && _scale > 0 && unseen == 0 && seconds - _pairSeconds >= 2)
        {
            double period = (seconds - _pairSeconds) / ((double)tick - _pairTick) / _scale;
            if (Math.Abs(period / Period - 1) > 0.05)
            {
                Period = 1 / Math.Max(1, Math.Round(1 / period));
                _pairs = 0;
            }
            Confirmed = true;
        }
        double off = seconds - Seconds(tick);
        if (_pairs == 0 || Math.Abs(off) > (_echoTrip + 2 * Period) * _scale)
        {
            (_baseSeconds, _baseTick, _pairs, off) = (seconds, tick, 0, 0);
        }
        _off[_pairs % 3] = off;
        if (_pairs >= 2)
        {
            double middle = Math.Max(Math.Min(_off[0], _off[1]), Math.Min(Math.Max(_off[0], _off[1]), _off[2]));
            _baseSeconds += middle;
            for (int i = 0; i < 3; i++) _off[i] -= middle;
        }
        _pairs = _pairs == int.MaxValue ? 3 : _pairs + 1;
        (_pairSeconds, _pairTick, _pairSameScale) = (seconds, tick, unseen == 0);
    }
}
