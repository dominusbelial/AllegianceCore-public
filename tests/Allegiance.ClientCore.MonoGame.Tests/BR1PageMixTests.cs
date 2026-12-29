using System.Buffers.Binary;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Audio;
using Microsoft.Xna.Framework.Audio;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BR1 — the mixer of a web page: the game only says what plays, the browser's audio thread mixes. That the page mixes
/// like the desktop is checked by <c>tools/br1-mix-check.cjs</c> with the file that the last test here writes.</summary>
public sealed class BR1PageMixTests
{
    private const int Rate = 48_000, Block = Rate / 100;

    private sealed class Port : IPageMixPort
    {
        public int Rate => BR1PageMixTests.Rate;
        public bool Running { get; set; } = true;
        public readonly List<(int Id, byte[] Data, int Rate, int Channels)> Waves = [];
        public readonly List<double[]> Frames = [];
        public void Wave(int id, byte[] samples, int rate, int channels) => Waves.Add((id, samples, rate, channels));
        public void Frame(Span<double> state) => Frames.Add(state.ToArray());
        public int Told => (Frames[^1].Length - PageMixOutput.Head) / PageMixOutput.Row;
    }

    private static AsrSoundTemplate Tone(double hz, double seconds, int rate = Rate, int channels = 1, AsrRegion? region = null)
    {
        var data = new byte[(int)(seconds * rate) * 2 * channels];
        for (int i = 0; i < data.Length / 2; i++)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), (short)(30_000 * Math.Sin(2 * Math.PI * hz * (i / channels) / rate + i % channels)));
        var pcm = new SoundPcm(data, rate, channels);
        return new(pcm, region ?? AsrRegion.Whole(pcm));
    }

    [Fact]
    public void A_wave_goes_over_once_and_a_sound_ends_by_the_clock()
    {
        var (mixer, port) = (new SoundMixer(Rate), new Port());
        var output = new PageMixOutput(mixer, port);
        var wave = Tone(440, 0.5);
        MixVoice once = mixer.Create(wave, looped: false, tail: false), loop = mixer.Create(wave, looped: true, tail: false);
        once.Play(); loop.Play();
        output.Step(0.4);
        Assert.Single(port.Waves);
        Assert.Equal((2, SoundState.Playing), (port.Told, once.State));
        output.Step(0.2);
        Assert.Equal((SoundState.Stopped, SoundState.Playing), (once.State, loop.State));
        output.Step(0.1);
        Assert.Equal(1, port.Told);
        loop.Stop(true);
        output.Step(0.05);
        Assert.Equal(SoundState.Stopped, loop.State);
        once.Play();
        output.Step(0.1);
        Assert.Equal(SoundState.Playing, once.State);
        Assert.Single(port.Waves);
    }

    [Fact]
    public void Before_the_first_key_nothing_goes_over_and_later_a_loop_is_told_where_it_would_be()
    {
        var (mixer, port) = (new SoundMixer(Rate), new Port { Running = false });
        var output = new PageMixOutput(mixer, port);
        MixVoice once = mixer.Create(Tone(300, 1), looped: false, tail: false), loop = mixer.Create(Tone(200, 1), looped: true, tail: false);
        once.Play(); loop.Play();
        output.Step(1.25);
        Assert.Empty(port.Frames);
        port.Running = true;
        output.Step(0.1);
        Assert.Equal(1, port.Told);
        Assert.Equal(Rate / 4, port.Frames[^1][PageMixOutput.Head + 11], 1.0);
    }

    /// <summary>A small battle: both ways through one script, so that every rule of the mixer is used once.</summary>
    [Fact]
    public void The_same_script_for_both_mixers()
    {
        AsrSoundTemplate engine = Tone(90, 0.7, 22_050), stereo = Tone(330, 1.1, 44_100, 2), shot = Tone(900, 0.12), asr = Tone(150, 0.6, 22_050, 1, new(3000, 6000));
        var (desktop, page, port) = (new SoundMixer(Rate), new SoundMixer(Rate), new Port());
        var output = new PageMixOutput(page, port);
        var mixed = new List<float>();
        var pair = new List<MixVoice[]>();
        MixVoice[] both(AsrSoundTemplate wave, bool looped, bool tail)
        { MixVoice[] v = [desktop.Create(wave, looped, tail), page.Create(wave, looped, tail)]; pair.Add(v); return v; }
        var random = new Random(3);
        var (bed, music, fire) = (both(engine, true, false), both(stereo, true, false), both(asr, true, true));
        void all(MixVoice[] v, Action<MixVoice> set) { set(v[0]); set(v[1]); }
        all(bed, v => { v.Bus = MixBus.OwnShip; v.Volume = 0.5f; v.Play(0.1f, 0.3f); });
        all(music, v => { v.Bus = MixBus.Music; v.Volume = 0.4f; v.Play(); });
        var block = new float[Block * 2];
        for (int n = 0; n < 200; n++)
        {
            float pan = (float)random.NextDouble() * 2 - 1, pitch = (float)random.NextDouble() - 0.5f;
            if (n % 7 == 0) all(both(shot, false, false), v => { v.Volume = 0.9f; v.Pan = pan; v.Pitch = pitch; v.LowPassHz = n % 2 * 2500; v.Bus = n % 21 == 0 ? MixBus.Voices : MixBus.Effects; v.Play(); });
            if (n % 10 == 0) all(bed, v => { v.Pitch = pitch; v.Pan = pan; });
            if (n == 30) all(fire, v => v.Play());
            if (n == 90) all(fire, v => v.Stop(false));     // plays its tail
            if (n == 120) all(music, v => v.FadeOut(0.2f));
            if (n == 128) all(music, v => v.Play());        // comes back out of its fade
            foreach (var mixer in new[] { desktop, page }) mixer.SetBus(MixBus.Music, n is > 50 and < 80 ? 0.3f : 1);
            output.Step(0.01);
            desktop.Render(block);
            mixed.AddRange(block);
        }
        Assert.All(mixed, v => Assert.InRange(v, -SoundMixer.Ceiling, SoundMixer.Ceiling));
        Assert.True(desktop.LowestBattleGain < 0.9f);       // the limiters had something to do
        Assert.Equal(200, port.Frames.Count);
        if (Environment.GetEnvironmentVariable("BR1_MIX_OUT") is not { Length: > 0 } file) return;
        File.WriteAllText(file, JsonSerializer.Serialize(new { rate = Rate, block = Block, frames = port.Frames,
            waves = port.Waves.Select(w => new { id = w.Id, data = Convert.ToBase64String(w.Data), rate = w.Rate, channels = w.Channels }), mixed }));
    }
}
