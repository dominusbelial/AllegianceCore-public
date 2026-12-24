namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>SD1 — a stereo look-ahead peak limiter. No output sample can exceed <see cref="Ceiling"/>, whatever comes in.
/// <para>Why that holds: for a sample at time t the needed gain is n(t) = min(1, ceiling / |x(t)|). <c>m</c> is the smallest n
/// of the last W samples, <c>r</c> follows m but may rise only slowly (so r is never above m), and the gain used is the mean
/// of the last W values of r. The sample leaves W-1 samples late; each of the W values of r in that mean was taken while n(t)
/// was inside its window, so each is at most n(t), and so is their mean.</para></summary>
public sealed class PeakLimiter
{
    private readonly int _window;
    private readonly float[] _delay, _smooth;
    // The running minimum: a queue of rising values with the time each one leaves the window.
    private readonly float[] _low;
    private readonly long[] _until;
    private int _head, _count, _at, _sinceSum;
    private long _time;
    private float _release = 1;
    private readonly float _rise;
    private double _sum;

    public float Ceiling { get; }
    /// <summary>The smallest gain used since <see cref="ResetMeter"/>.</summary>
    public float LowestGain { get; private set; } = 1;
    public int DelayFrames => _window - 1;

    public PeakLimiter(int rate, float ceiling, float lookaheadSeconds = 0.005f, float releaseSeconds = 0.25f)
    {
        Ceiling = ceiling;
        _window = Math.Max(1, (int)(rate * lookaheadSeconds));
        _delay = new float[_window * 2];
        _smooth = new float[_window];
        Array.Fill(_smooth, 1f);
        _sum = _window;
        _low = new float[_window];
        _until = new long[_window];
        _rise = 1f - MathF.Exp(-1f / (rate * releaseSeconds));
    }

    public void ResetMeter() => LowestGain = 1;

    /// <summary>Interleaved stereo, in place.</summary>
    public void Process(Span<float> stereo)
    {
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            float left = stereo[i], right = stereo[i + 1];
            if (!float.IsFinite(left)) left = 0;
            if (!float.IsFinite(right)) right = 0;
            float peak = MathF.Max(MathF.Abs(left), MathF.Abs(right));
            float need = peak > Ceiling ? Ceiling / peak : 1f;

            if (_count > 0 && _until[_head] <= _time) { _head = (_head + 1) % _window; _count--; }
            while (_count > 0 && _low[(_head + _count - 1) % _window] >= need) _count--;
            int tail = (_head + _count++) % _window;
            _low[tail] = need;
            _until[tail] = _time++ + _window;

            float lowest = _low[_head];
            _release = MathF.Min(lowest, _release + (1f - _release) * _rise);
            _sum += _release - _smooth[_at];
            _smooth[_at] = _release;
            if (++_sinceSum >= 48_000)   // keep rounding from adding up
            {
                _sinceSum = 0;
                _sum = 0;
                foreach (float g in _smooth) _sum += g;
            }
            float gain = (float)(_sum / _window);

            int slot = _at * 2;
            _delay[slot] = left;
            _delay[slot + 1] = right;
            _at = (_at + 1) % _window;
            int oldest = _at * 2;   // written W-1 samples ago
            // The clamp only takes up float rounding of the mean (about one part in a million).
            stereo[i] = Math.Clamp(_delay[oldest] * gain, -Ceiling, Ceiling);
            stereo[i + 1] = Math.Clamp(_delay[oldest + 1] * gain, -Ceiling, Ceiling);
            if (gain < LowestGain) LowestGain = gain;
        }
    }
}
