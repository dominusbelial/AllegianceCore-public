using System.Diagnostics;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>What carries the <see cref="SoundMixer"/> to the ears.</summary>
internal interface IMixOutput : IDisposable
{
    bool Failed { get; }
    int Underruns { get; }
    /// <summary>Once a frame.</summary>
    void Step();
}

/// <summary>The browser's side of <see cref="PageMixOutput"/>.</summary>
public interface IPageMixPort
{
    int Rate { get; }
    /// <summary>False until the player has touched the page: a browser plays nothing before that.</summary>
    bool Running { get; }
    void Wave(int id, byte[] samples, int rate, int channels);
    void Frame(Span<double> state);
}

/// <summary>BR1 — a page has one thread, and a slow frame would tear holes into a sound that is mixed there. So the browser's
/// audio thread runs the same mixer (<c>wwwroot/sound-mixer.js</c>), and the game only tells it once a frame what plays and
/// how. Here every voice is followed by the clock alone, for <see cref="MixVoice.State"/>.</summary>
internal sealed class PageMixOutput(SoundMixer mixer, IPageMixPort port) : IMixOutput
{
    /// <summary>A page sets it before the game starts; null everywhere else.</summary>
    public static IPageMixPort? Port { get; set; }

    internal static readonly int Head = Enum.GetValues<MixBus>().Length;
    internal const int Row = 14;
    private readonly Dictionary<SoundPcm, int> _waves = new(ReferenceEqualityComparer.Instance);
    private double[] _state = new double[Head + 64 * Row];
    private long _last = Stopwatch.GetTimestamp();

    public bool Failed => false;
    public int Underruns => 0;

    public void Step()
    {
        long now = Stopwatch.GetTimestamp();
        Step(Stopwatch.GetElapsedTime(_last, now).TotalSeconds);
        _last = now;
    }

    internal void Step(double seconds)
    {
        var voices = mixer.Voices;
        if (port.Running)
        {
            if (_state.Length < Head + voices.Count * Row) _state = new double[Head + 2 * voices.Count * Row];
            for (int i = 0; i < Head; i++) _state[i] = mixer.Bus((MixBus)i);
            for (int i = 0; i < voices.Count; i++)
            {
                var pcm = voices[i].Pcm;
                if (!_waves.TryGetValue(pcm, out int wave))
                {
                    _waves.Add(pcm, wave = _waves.Count);
                    port.Wave(wave, pcm.Data, pcm.SampleRate, pcm.Channels);
                }
                voices[i].Write(_state.AsSpan(Head + i * Row, Row), wave);
            }
            port.Frame(_state.AsSpan(0, Head + voices.Count * Row));
        }
        for (int i = voices.Count - 1; i >= 0; i--) if (!voices[i].Advance(seconds * mixer.Rate)) voices.RemoveAt(i);
    }

    public void Dispose()
    {
        mixer.Voices.Clear();
        if (port.Running) port.Frame(new double[Head]);
    }
}

internal sealed partial class SoundMixer { internal List<MixVoice> Voices => _voices; }

internal sealed partial class MixVoice
{
    private static int _ids;
    internal readonly int Id = Interlocked.Increment(ref _ids);
    /// <summary>One more for every start, and for every fade.</summary>
    internal int Serial, FadeSerial;

    internal void Write(Span<double> row, int wave)
    {
        row[0] = Id; row[1] = Serial; row[2] = wave;
        row[3] = (IsLooped ? 1 : 0) + (_tail ? 2 : 0) + (Releasing ? 4 : 0);
        row[4] = (int)Bus; row[5] = Volume * Trim; row[6] = Pan; row[7] = Pitch; row[8] = LowPassHz;
        row[9] = FadeSerial; row[10] = _fadeStep; row[11] = _position;
        row[12] = _region.Start; row[13] = _region.Length;
    }

    /// <summary>The time passes without a sample being made. False: it is over.</summary>
    internal bool Advance(double frames)
    {
        _position += frames * Math.Pow(2, Pitch) * Pcm.SampleRate / _mixer.Rate;
        if (IsLooped && !(_tail && Releasing))
        {
            int end = _region.Start + _region.Length;
            if (_position >= end) _position = _region.Start + (_position - end) % _region.Length;
        }
        else if (_position >= Pcm.Frames) return _playing = false;
        if (_fadeStep == 0) return true;
        _fade += (float)(_fadeStep * frames);
        if (_fade <= 0) return _playing = false;
        if (_fade >= 1) (_fade, _fadeStep) = (1, 0);
        return true;
    }
}
