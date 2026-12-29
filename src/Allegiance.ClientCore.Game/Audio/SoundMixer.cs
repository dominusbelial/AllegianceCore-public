using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Audio;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>SD1 — which sounds step back together inside the new mix.</summary>
public enum MixBus { Voices, Important, Effects, Crowd, OwnShip, Music }

/// <summary>SD1 — one sound in the <see cref="SoundMixer"/>. The game thread sets what it should be, the mixer glides there.
/// It stands in for a device voice behind <see cref="AudioVoice"/>, with the same meaning of volume, pitch (octaves) and pan.</summary>
internal sealed partial class MixVoice : IAsrAudioVoice
{
    private readonly SoundMixer _mixer;
    internal readonly SoundPcm Pcm;
    private readonly AsrRegion _region;
    private readonly bool _tail;          // a released loop plays on to the end of its wave (native ASR)
    private double _position;
    private float _left, _right, _fade = 1, _fadeStep;
    private float _l1, _l2, _r1, _r2;
    private bool _fresh = true;
    private volatile bool _playing;

    public float Volume { get; set; } = 1;
    public float Pitch { get; set; }
    public float Pan { get; set; }
    public bool IsLooped { get; set; }
    public bool Releasing { get; private set; }
    /// <summary>Level of this kind of sound in the new mix, as a factor.</summary>
    public float Trim { get; set; } = 1;
    public MixBus Bus { get; set; } = MixBus.Effects;
    /// <summary>Highs above this are taken away; 0 leaves the sound alone.</summary>
    public float LowPassHz { get; set; }
    public SoundState State => _playing ? SoundState.Playing : SoundState.Stopped;

    public MixVoice(SoundMixer mixer, SoundPcm pcm, AsrRegion region, bool looped, bool tail)
    {
        (_mixer, Pcm, _region, IsLooped, _tail) = (mixer, pcm, region, looped, tail);
    }

    public void Play() => Play(0, 0);

    /// <param name="fadeIn">Seconds; 0 keeps the wave's own attack.</param>
    /// <param name="phase">Where in the wave to begin, 0 to 1.</param>
    public void Play(float fadeIn, float phase)
    {
        lock (_mixer.Gate)
        {
            if (_playing && _fadeStep >= 0 && !Releasing) return;
            if (!_playing)
            {
                _position = phase * Pcm.Frames;
                Serial++;
                _fresh = true;
                _l1 = _l2 = _r1 = _r2 = 0;
                _fade = fadeIn > 0 ? 0 : 1;
            }
            _fadeStep = fadeIn > 0 || _fade < 1 ? 1f / (_mixer.Rate * MathF.Max(fadeIn, 0.005f)) : 0;
            FadeSerial++;
            Releasing = false;
            _playing = true;
            _mixer.Add(this);
        }
    }

    /// <summary>Never a hard cut: that would click.</summary>
    public void Stop(bool immediate)
    {
        if (!immediate && _tail) { Releasing = true; return; }
        FadeOut(SoundMixer.DeclickSeconds);
    }

    public void FadeOut(float seconds)
    {
        lock (_mixer.Gate) if (_playing) { Releasing = true; _fadeStep = -1f / (_mixer.Rate * seconds); FadeSerial++; }
    }

    public void Pump() { }
    public void Dispose() => FadeOut(SoundMixer.DeclickSeconds);

    /// <summary>Add this voice to the block. Called under the mixer's gate. False: it is over.</summary>
    internal bool Render(Span<float> stereo, float bus, float rate)
    {
        float level = Volume * Trim * bus;
        float pan = Math.Clamp(Pan, -1f, 1f), leftTo, rightTo;
        bool wide = Pcm.Channels == 2;
        if (wide) (leftTo, rightTo) = (level * MathF.Min(1, 1 - pan), level * MathF.Min(1, 1 + pan));
        else
        {
            float angle = (pan + 1) * (MathF.PI / 4);
            (leftTo, rightTo) = (level * MathF.Cos(angle), level * MathF.Sin(angle));
        }
        if (_fresh) { (_left, _right) = (leftTo, rightTo); _fresh = false; }
        int frames = stereo.Length / 2;
        if (level <= 1e-6f && _left <= 1e-6f && _right <= 1e-6f)
        {
            // A silenced loop waits where it is; a sound that ends must still end.
            if (IsLooped && !Releasing) return true;
            _position += frames * Math.Pow(2, Pitch) * Pcm.SampleRate / rate;
            if (_fadeStep < 0) _fade += _fadeStep * frames;
            return _playing = _fade > 0 && _position < Pcm.Frames;
        }
        float leftStep = (leftTo - _left) / frames, rightStep = (rightTo - _right) / frames;
        double step = Math.Pow(2, Pitch) * Pcm.SampleRate / rate;
        float keep = LowPassHz > 0 && LowPassHz < rate * 0.45f ? 1f - MathF.Exp(-2 * MathF.PI * LowPassHz / rate) : 1f;
        var wave = MemoryMarshal.Cast<byte, short>(Pcm.Data);
        bool looping = IsLooped && !(_tail && Releasing);
        int end = looping ? _region.Start + _region.Length : Pcm.Frames;
        for (int i = 0; i < frames; i++)
        {
            if (_position >= end)
            {
                if (!looping) { _left = leftTo; _right = rightTo; return _playing = false; }
                _position = _region.Start + (_position - end) % _region.Length;
            }
            int at = (int)_position;
            float t = (float)(_position - at);
            _position += step;
            float l, r;
            if (wide)
            {
                l = Cubic(wave, at, t, end, looping, 2, 0);
                r = Cubic(wave, at, t, end, looping, 2, 1);
            }
            else l = r = Cubic(wave, at, t, end, looping, 1, 0);
            if (keep < 1)
            {
                _l1 += keep * (l - _l1); _l2 += keep * (_l1 - _l2); l = _l2;
                if (wide) { _r1 += keep * (r - _r1); _r2 += keep * (_r1 - _r2); r = _r2; } else r = l;
            }
            if (_fadeStep != 0)
            {
                _fade += _fadeStep;
                if (_fade <= 0) return _playing = false;
                if (_fade >= 1) { _fade = 1; _fadeStep = 0; }
            }
            _left += leftStep; _right += rightStep;
            stereo[i * 2] += l * _left * _fade;
            stereo[i * 2 + 1] += r * _right * _fade;
        }
        (_left, _right) = (leftTo, rightTo);
        return true;
    }

    /// <summary>Four-point interpolation, as smooth as the device's own.</summary>
    private float Cubic(ReadOnlySpan<short> wave, int at, float t, int end, bool looping, int channels, int channel)
    {
        float a, b, c, d;
        if (at >= 1 && at + 2 < end)
        {
            int i = at * channels + channel;
            a = wave[i - channels]; b = wave[i]; c = wave[i + channels]; d = wave[i + 2 * channels];
        }
        else (a, b, c, d) = (Get(wave, at - 1), Get(wave, at), Get(wave, at + 1), Get(wave, at + 2));
        float c1 = 0.5f * (c - a), c2 = a - 2.5f * b + 2 * c - 0.5f * d, c3 = 0.5f * (d - a) + 1.5f * (b - c);
        return (((c3 * t + c2) * t + c1) * t + b) * (1f / 32768f);

        float Get(ReadOnlySpan<short> w, int frame)
        {
            if (frame >= end) { if (!looping) return 0; frame = _region.Start + (frame - end) % _region.Length; }
            return frame < 0 ? 0 : w[frame * channels + channel];
        }
    }
}

/// <summary>SD1 — the new mix's own mixer: every voice, the gains of the buses, and two limiters. It knows no device, so a
/// test can run it. <see cref="Render"/> allocates nothing.</summary>
internal sealed partial class SoundMixer
{
    public const float DeclickSeconds = 0.008f;
    /// <summary>-1 dBFS: no sample of the whole mix goes above it.</summary>
    public static readonly float Ceiling = MathF.Pow(10, -1f / 20);
    /// <summary>-6 dBFS for everything but voices and warnings, so that a battle leaves them room.</summary>
    public static readonly float BattleCeiling = MathF.Pow(10, -6f / 20);

    internal readonly object Gate = new();
    private readonly List<MixVoice> _voices = new(128);
    private readonly PeakLimiter _battle, _all;
    private readonly float[] _bus = new float[Enum.GetValues<MixBus>().Length];
    private readonly float[] _rest;

    public int Rate { get; }
    public int MaxFrames { get; }
    public int Playing { get { lock (Gate) return _voices.Count; } }
    /// <summary>How far the last limiter had to turn everything down, voices included (1 = never).</summary>
    public float LowestGain => _all.LowestGain;
    public float LowestBattleGain => _battle.LowestGain;
    /// <summary>Stopwatch ticks spent in <see cref="Render"/>.</summary>
    public long RenderTicks { get; private set; }

    public SoundMixer(int rate, int maxFrames = 2048)
    {
        (Rate, MaxFrames) = (rate, maxFrames);
        _battle = new(rate, BattleCeiling);
        _all = new(rate, Ceiling);
        _rest = new float[maxFrames * 2];
        Array.Fill(_bus, 1f);
    }

    public MixVoice Create(AsrSoundTemplate wave, bool looped, bool tail) => new(this, wave.Pcm, wave.Region, looped, tail);
    public void SetBus(MixBus bus, float gain) => _bus[(int)bus] = gain;
    public float Bus(MixBus bus) => _bus[(int)bus];
    public void ResetMeters() { _all.ResetMeter(); _battle.ResetMeter(); }

    internal void Add(MixVoice voice) { if (!_voices.Contains(voice)) _voices.Add(voice); }

    /// <summary>Fill an interleaved stereo block of at most <see cref="MaxFrames"/> frames.</summary>
    public void Render(Span<float> stereo)
    {
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        stereo.Clear();
        var rest = _rest.AsSpan(0, stereo.Length);
        rest.Clear();
        lock (Gate)
            for (int i = _voices.Count - 1; i >= 0; i--)
            {
                var voice = _voices[i];
                if (voice.Render(voice.Bus == MixBus.Voices ? stereo : rest, _bus[(int)voice.Bus], Rate)) continue;
                _voices[i] = _voices[^1];
                _voices.RemoveAt(_voices.Count - 1);
            }
        _battle.Process(rest);
        for (int i = 0; i < stereo.Length; i++) stereo[i] += rest[i];
        _all.Process(stereo);
        RenderTicks += System.Diagnostics.Stopwatch.GetTimestamp() - from;
    }
}

/// <summary>SD1 — carries the <see cref="SoundMixer"/> to the sound card: one OpenAL source, fed by its own thread, so a
/// slow frame does not break the sound. Desktop only (<see cref="Supported"/>); a page has <see cref="PageMixOutput"/>.</summary>
internal sealed class SoundMixerOutput : IMixOutput
{
    // 4 x 10 ms wait on the device: the price of the look-ahead, and enough to outlast a short garbage collection.
    private const int Blocks = 4, BlocksPerSecond = 100;
    private readonly SoundMixer _mixer;
    private readonly DynamicSoundEffectInstance _lease;
    private readonly uint _source;
    private readonly uint[] _buffers = new uint[Blocks];
    private readonly float[] _mixed;
    private readonly byte[] _bytes;
    private readonly Thread _thread;
    private volatile bool _stop;

    public static bool Supported => !OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS() && !OperatingSystem.IsBrowser();
    public void Step() { }
    /// <summary>The device went away; the caller goes back to the old mix.</summary>
    public bool Failed { get; private set; }
    public int Underruns { get; private set; }

    public static int DeviceRate() => OpenAlAsrVoice.Al.DeviceRate() is >= 8000 and <= 192_000 and var rate ? rate : 48_000;

    public SoundMixerOutput(SoundMixer mixer)
    {
        _mixer = mixer;
        int frames = mixer.Rate / BlocksPerSecond;
        _mixed = new float[frames * 2];
        _bytes = new byte[frames * 4];
        // MonoGame owns the sources; borrow one like OpenAlAsrVoice does.
        _lease = new DynamicSoundEffectInstance(Math.Min(mixer.Rate, 48_000), AudioChannels.Stereo);
        _source = (uint)OpenAlAsrVoice.SourceId(_lease);
        for (int i = 0; i < Blocks; i++) OpenAlAsrVoice.Al.GenBuffers(1, out _buffers[i]);
        OpenAlAsrVoice.Al.Integer(_source, 0x202, 1);   // source-relative
        OpenAlAsrVoice.Al.Float(_source, 0x1021, 0);    // no distance rolloff
        OpenAlAsrVoice.Al.Float(_source, OpenAlAsrVoice.Al.Gain, 1);
        OpenAlAsrVoice.Al.Float(_source, OpenAlAsrVoice.Al.Pitch, 1);
        // AL_DIRECT_CHANNELS_SOFT = AL_REMIX_UNMATCHED_SOFT: left is left and right is right, with no panning on top that
        // could lift a sample over the ceiling.
        OpenAlAsrVoice.Al.Integer(_source, 0x1033, 2);
        OpenAlAsrVoice.Al.Check();
        _thread = new Thread(Run) { IsBackground = true, Name = "sound mixer", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Submit(uint id)
    {
        uint buffer = id;
        _mixer.Render(_mixed);
        var samples = MemoryMarshal.Cast<byte, short>(_bytes.AsSpan());
        for (int i = 0; i < _mixed.Length; i++) samples[i] = (short)(_mixed[i] * 32767f);
        OpenAlAsrVoice.Al.Data(buffer, 0x1103, _bytes, _bytes.Length, _mixer.Rate);
        OpenAlAsrVoice.Al.Queue(_source, 1, ref buffer);
    }

    private void Run()
    {
        try
        {
            foreach (uint buffer in _buffers) Submit(buffer);
            OpenAlAsrVoice.Al.Play(_source);
            while (!_stop)
            {
                OpenAlAsrVoice.Al.Get(_source, 0x1016, out int processed);
                for (; processed > 0; processed--)
                {
                    OpenAlAsrVoice.Al.Unqueue(_source, 1, out uint buffer);
                    Submit(buffer);
                }
                OpenAlAsrVoice.Al.Get(_source, OpenAlAsrVoice.Al.SourceState, out int state);
                if (state != OpenAlAsrVoice.Al.Playing) { Underruns++; OpenAlAsrVoice.Al.Play(_source); }
                Thread.Sleep(3);
            }
        }
        catch (Exception) { Failed = true; }
    }

    public void Dispose()
    {
        _stop = true;
        if (Thread.CurrentThread != _thread) _thread.Join(1000);
        try
        {
            OpenAlAsrVoice.Al.Stop(_source);
            OpenAlAsrVoice.Al.Integer(_source, 0x1009, 0);
            OpenAlAsrVoice.Al.Integer(_source, 0x1033, 0);   // the source goes back to MonoGame's pool
            for (int i = 0; i < Blocks; i++) OpenAlAsrVoice.Al.DeleteBuffers(1, ref _buffers[i]);
        }
        catch (Exception) { /* the device is gone */ }
        _lease.Dispose();
    }
}
