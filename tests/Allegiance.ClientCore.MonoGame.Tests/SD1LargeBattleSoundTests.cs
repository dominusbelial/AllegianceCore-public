using System.Buffers.Binary;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>SD1 — the sound of a large battle, without a sound card: the limiter, the mixer, what joins the distant battle,
/// the volumes and their menu. What a real battle measures is in <c>SOUND_LARGE_BATTLES_SD1.md</c>
/// (<c>tools/sd1-sound-lab</c>).</summary>
public sealed class SD1LargeBattleSoundTests
{
    private const int Rate = 48_000;

    private static SoundPcm Wave(int frames, Func<int, double> at, int rate = Rate, int channels = 1)
    {
        var data = new byte[frames * 2 * channels];
        for (int i = 0; i < frames; i++)
            for (int c = 0; c < channels; c++)
                BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan((i * channels + c) * 2), (short)(Math.Clamp(at(i), -1, 1) * 32767));
        return new(data, rate, channels);
    }
    private static SoundPcm Tone(double hz, int frames = Rate, double level = 1) => Wave(frames, i => level * Math.Sin(2 * Math.PI * hz * i / Rate));
    private static AsrSoundTemplate Whole(SoundPcm pcm) => new(pcm, AsrRegion.Whole(pcm));
    private static float Peak(ReadOnlySpan<float> x) { float p = 0; foreach (float v in x) p = MathF.Max(p, MathF.Abs(v)); return p; }

    // ── nothing clips ───────────────────────────────────────────────────────

    [Fact]
    public void The_limiter_never_lets_a_sample_over_its_ceiling()
    {
        var random = new Random(1);
        foreach (float ceiling in new[] { 0.5f, SoundMixer.Ceiling })
        {
            var limiter = new PeakLimiter(Rate, ceiling);
            var block = new float[960];
            for (int n = 0; n < 1500; n++)
            {
                for (int i = 0; i < block.Length; i++)
                    block[i] = (n % 5) switch
                    {
                        0 => 0,
                        1 => random.Next(400) == 0 ? 60 : 0.001f,                       // single spikes out of silence
                        2 => (i / 2 % 2 == 0 ? 1 : -1) * 20,                            // the highest frequency there is
                        3 => (float)(random.NextDouble() * 2 - 1) * MathF.Pow(10, random.Next(-3, 3)),
                        _ => i % 97 == 0 ? float.NaN : i % 89 == 0 ? float.PositiveInfinity : 3 * MathF.Sin(i * 0.01f),
                    };
                limiter.Process(block);
                foreach (float v in block) Assert.True(MathF.Abs(v) <= ceiling, $"{v} is over {ceiling}");
            }
            Assert.True(limiter.LowestGain < 0.05f);
        }
    }

    [Fact]
    public void The_limiter_leaves_quiet_sound_alone_and_recovers()
    {
        var limiter = new PeakLimiter(Rate, 0.5f);
        var x = new float[Rate * 4];
        for (int i = 0; i < x.Length; i++) x[i] = 0.3f * MathF.Sin(i / 2 * 0.05f);
        x[2000] = 8;
        var y = x.ToArray();
        limiter.Process(y);
        int late = limiter.DelayFrames * 2;
        for (int i = 0; i < 1000; i++) Assert.Equal(x[i], y[i + late], 5);
        for (int i = x.Length - 9600; i < x.Length - late; i++) Assert.Equal(x[i], y[i + late], 0.002f);   // two seconds after the spike
    }

    [Fact]
    public void Three_hundred_full_scale_voices_stay_below_minus_one_dBFS_and_nothing_is_allocated()
    {
        var mixer = new SoundMixer(Rate);
        var tones = Enumerable.Range(0, 8).Select(i => Tone(90 * (i + 1))).ToArray();
        var buses = Enum.GetValues<MixBus>();
        for (int i = 0; i < 300; i++)
        {
            var voice = mixer.Create(Whole(tones[i % 8]), looped: true, tail: false);
            (voice.Bus, voice.Pitch, voice.Pan, voice.LowPassHz) = (buses[i % buses.Length], i % 7 * 0.05f, i % 3 - 1, i % 2 * 3000);
            voice.Play(0, i / 300f);
        }
        var block = new float[960];
        for (int i = 0; i < 20; i++) { mixer.Render(block); Assert.True(Peak(block) <= SoundMixer.Ceiling); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) mixer.Render(block);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(Peak(block) > 0.3f);
        Assert.Equal(300, mixer.Playing);
    }

    [Fact]
    public void A_battle_at_its_limit_does_not_turn_a_voice_down()
    {
        // The voice alone, and the same voice over 100 loud effects: its own frequency keeps its level.
        double Level(bool battle)
        {
            var mixer = new SoundMixer(Rate);
            var warning = mixer.Create(Whole(Tone(3000, level: 0.4)), looped: true, tail: false);
            warning.Bus = MixBus.Voices;
            warning.Play();
            var low = Whole(Tone(100));
            for (int i = 0; battle && i < 100; i++) { var v = mixer.Create(low, true, false); v.Bus = MixBus.Effects; v.Play(0, i / 100f * 0.3f); }
            var all = new float[Rate * 2];
            for (int at = 0; at < all.Length; at += 960) mixer.Render(all.AsSpan(at, 960));
            double s = 0, c = 0;
            for (int i = Rate / 2; i < Rate; i++) { double a = 2 * Math.PI * 3000 * i / Rate; s += all[i * 2] * Math.Sin(a); c += all[i * 2] * Math.Cos(a); }
            return Math.Sqrt(s * s + c * c) / (Rate / 4);
        }
        Assert.InRange(20 * Math.Log10(Level(true) / Level(false)), -0.5, 0.5);
    }

    // ── voices end softly ───────────────────────────────────────────────────

    [Fact]
    public void A_voice_that_loses_its_place_fades_and_does_not_click()
    {
        var mixer = new SoundMixer(Rate);
        var voice = mixer.Create(Whole(Tone(100, level: 0.5)), looped: true, tail: false);
        voice.Play();
        var warm = new float[960];
        for (int i = 0; i < 10; i++) mixer.Render(warm);
        voice.FadeOut(BattleMixRules.StealFade);
        float last = warm[^2], step = 0;
        int blocks = 0;
        for (; mixer.Playing > 0; blocks++)
        {
            mixer.Render(warm);
            for (int i = 0; i < warm.Length; i += 2) { step = MathF.Max(step, MathF.Abs(warm[i] - last)); last = warm[i]; }
        }
        Assert.InRange(blocks, 11, 14);             // about 120 ms
        Assert.True(step < 0.01f, $"jump of {step}"); // a 100 Hz tone of this level moves 0.005 a sample
        Assert.Equal(Microsoft.Xna.Framework.Audio.SoundState.Stopped, voice.State);
    }

    // ── a crowd is not a sum ────────────────────────────────────────────────

    [Fact]
    public void The_distant_battle_follows_how_much_goes_on_and_never_grows_past_one_voice()
    {
        float Level(int bolts, float metres)
        {
            var battle = new DistantBattle();
            float gain = Sound3DModel.DbToLinear(Sound3DModel.DistanceGainDb(200, metres));
            for (int frame = 0; frame < 300; frame++)
            {
                for (int i = 0; i < bolts; i++)
                    battle.Add(DistantBattle.Fire, metres * Vector3.Normalize(new(MathF.Sin(i * 2.4f), MathF.Cos(i * 1.7f), MathF.Sin(i * 0.9f + 1))), gain, steady: true);
                battle.Update(1 / 60f);
            }
            return MathF.Sqrt(Enumerable.Range(0, DistantBattle.Cells).Sum(c => battle.Level(c) * battle.Level(c)));
        }
        Assert.Equal(0, Level(0, 1000));
        Assert.True(Level(10, 3000) < Level(100, 3000));
        Assert.True(Level(100, 3000) < Level(100, 1000));
        Assert.InRange(Level(5000, 100), 0.9f, 1.0001f);
        // Ten times the shots are far less than ten times the level.
        Assert.InRange(Level(100, 3000) / Level(10, 3000), 1.5f, 3.2f);
    }

    [Fact]
    public void The_distant_battle_keeps_its_direction_and_dies_away()
    {
        var battle = new DistantBattle();
        for (int i = 0; i < 60; i++) { battle.Add(DistantBattle.Blasts, new(800, 100, 50), 0.5f); battle.Update(1 / 60f); }
        int cell = DistantBattle.Blasts * DistantBattle.Directions + DistantBattle.Direction(new(800, 100, 50));
        Assert.True(battle.Level(cell) > 0.1f);
        Assert.True(Vector3.Dot(battle.Toward(cell), Vector3.UnitX) > 0.95f);
        Assert.InRange(battle.Distance(cell), 700, 900);
        for (int i = 0; i < DistantBattle.Cells; i++) if (i != cell) Assert.Equal(0, battle.Level(i));
        for (int i = 0; i < 60 * 20; i++) battle.Update(1 / 60f);
        Assert.True(battle.Level(cell) < 0.01f);
    }

    [Fact]
    public void The_distant_battle_allocates_nothing_per_frame()
    {
        var battle = new DistantBattle();
        battle.Add(0, Vector3.One, 1);
        battle.Update(0.1f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { battle.Add(i & 1, new(i, 5, -i), 0.2f, (i & 2) == 0); battle.Update(1 / 60f); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void A_texture_has_the_asked_level_no_silence_and_no_seam()
    {
        var pcm = DistantBattle.Texture([Tone(400, Rate), Tone(700, Rate / 2)], seed: 3);
        var x = Enumerable.Range(0, pcm.Frames).Select(i => BitConverter.ToInt16(pcm.Data, i * 2) / 32768d).ToArray();
        double Rms(IEnumerable<double> part) => 20 * Math.Log10(Math.Sqrt(part.Average(v => v * v)));
        Assert.InRange(Rms(x), -20.3, -19.7);
        // Every tenth of a second is near the whole: a carpet, not a row of starts.
        for (int i = 0; i + 2205 < x.Length; i += 2205) Assert.InRange(Rms(x.Skip(i).Take(2205)), -31, -13);
        Assert.True(Math.Abs(x[0] - x[^1]) < 0.1);
    }

    [Fact]
    public void In_a_small_fight_every_sound_stays_its_own_and_in_a_large_one_only_near_ones_do()
    {
        Assert.Equal(6000, BattleMixRules.NearRadius(0));
        Assert.Equal(6000, BattleMixRules.NearRadius(10));
        Assert.InRange(BattleMixRules.NearRadius(25), 1500, 3500);
        Assert.Equal(900, BattleMixRules.NearRadius(300), 1);
        Assert.Equal(0, BattleMixRules.LowPassHz(100));
        Assert.True(BattleMixRules.LowPassHz(600) > BattleMixRules.LowPassHz(3000));
        Assert.InRange(BattleMixRules.LowPassHz(6000), 1000, 2000);
    }

    [Theory]
    [InlineData(1000, 0, 0, -900, 0, 0, true)]      // straight at me
    [InlineData(1000, 0, 0, 900, 0, 0, false)]      // away from me
    [InlineData(1000, 300, 0, -900, 0, 0, false)]   // passes 300 m beside
    [InlineData(1000, 40, 0, -900, 0, 0, true)]
    [InlineData(5000, 0, 0, -900, 0, 0, false)]     // too far away to matter yet
    public void A_shot_at_the_pilot_is_told_from_the_others(float x, float y, float z, float vx, float vy, float vz, bool threat)
        => Assert.Equal(threat, SoundManager.ComesClose(new(x, y, z), new(vx, vy, vz)));

    [Fact]
    public void A_new_contact_sounds_at_once_but_a_stream_of_them_only_now_and_then()
    {
        var gate = new ContactCueGate();
        int heard = 0;
        for (double t = 0; t < 60; t += 0.2) if (gate.Allow(t)) heard++;
        Assert.InRange(heard, 5, 7);            // was 300 two-second tones, one over the other
        Assert.False(gate.Allow(60.1));
        Assert.True(gate.Allow(100));           // after some quiet at once again
        Assert.False(gate.Allow(102));
        Assert.True(gate.Allow(103.1));
    }

    [Fact]
    public void Forty_friends_in_sight_at_once_are_one_signal_in_the_classic_mix()
    {
        var cues = new CuesOfAFrame();
        object friend = new(), enemy = new();
        Assert.Equal(1, Enumerable.Range(0, 40).Count(_ => cues.First(friend)));
        Assert.True(cues.First(enemy));      // another signal is not held back
        cues.NextFrame();
        Assert.True(cues.First(friend));     // and the next ship is heard again
    }

    // ── volumes and settings ────────────────────────────────────────────────

    [Fact]
    public void Nobody_gets_louder_and_the_present_mix_stays_until_the_player_changes_it()
    {
        foreach (var group in Enum.GetValues<SoundGroup>()) Assert.Equal(1f, SoundVolumes.Default.Gain(group));
        foreach (int p in new[] { 0, 10, 50, 90, 100, 400 }) Assert.InRange(SoundVolumes.Curve(p), 0, 1);
        Assert.Equal(-12, 20 * Math.Log10(SoundVolumes.Curve(50)), 1);
        var volumes = SoundVolumes.Default.With(0, 50).With(2, 0);
        Assert.Equal(0f, volumes.Gain(SoundGroup.OwnShip));
        Assert.Equal(0.25f, volumes.Gain(SoundGroup.Voices));
        string folder = Directory.CreateTempSubdirectory("sd1").FullName, path = Path.Combine(folder, "player.json");
        try
        {
            File.WriteAllText(path, "{\"Pilot\":\"old\"}");
            var prefs = IntroPreferences.Load(path);
            Assert.Equal((SoundVolumes.Default, true), (prefs.Volumes, prefs.NewSoundMix));
            (prefs.Volumes, prefs.NewSoundMix) = (volumes, false);
            prefs.Save(path);
            prefs = IntroPreferences.Load(path);
            Assert.Equal((volumes, false, "old"), (prefs.Volumes, prefs.NewSoundMix, prefs.Pilot));
            File.WriteAllText(path, "{\"Volumes\":{\"Effects\":300,\"Music\":-5}}");
            Assert.Equal(new SoundVolumes(100, 100, 100, 100, 0), IntroPreferences.Load(path).Volumes);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static readonly OptionsMenuModel.OptionsState Menu = new(true, true, false, false, true, .1f,
        VoiceCaptionsOn: false, Volumes: SoundVolumes.Default, NewSoundMix: false);

    [Fact]
    public void The_sound_menu_has_the_volumes_page_and_the_mix_only_where_they_work()
    {
        var menu = new OptionsMenuModel { Row0 = 1 };
        menu.Activate(Menu);
        var rows = menu.Rows(Menu);
        Assert.Equal(("Volumes >", "Sound mix: classic"), (rows[^2].Label, rows[^1].Label));
        Assert.Equal(rows.Count, rows.Select(r => r.Hotkey).Distinct().Count());
        Assert.Equal(OptionsMenuModel.OptionsCommand.ToggleSoundMix, menu.CommandForHotkey('X', Menu));
        Assert.StartsWith("Sound mix: new", menu.Rows(Menu with { NewSoundMix = true })[^1].Label);
        Assert.Equal(6, menu.Rows(Menu with { Volumes = null, NewSoundMix = null }).Count);   // browser: none of it
        Assert.Equal(OptionsMenuModel.OptionsCommand.OpenVolumesMenu, menu.CommandForHotkey('V', Menu));
        Assert.Equal(rows.Count - 2, menu.Row0);   // the key opens the page through its row
        Assert.Null(menu.Activate(Menu));
        Assert.Equal(OptionsMenuModel.Page.Volumes, menu.Current);
        Assert.Equal(["All sounds: 100 %", "Effects: 100 %", "Own ship: 100 %", "Voices and warnings: 100 %", "Music: 100 %"], menu.Rows(Menu).Select(r => r.Label));
        menu.Row0 = 2;
        Assert.Null(menu.Activate(Menu));
        Assert.True(menu.Back());
        Assert.Equal((OptionsMenuModel.Page.Sound, rows.Count - 2), (menu.Current, menu.Row0));
    }

    [Theory]
    [InlineData(960f, 540f)] [InlineData(800f, 480f)] [InlineData(1920f, 1080f)]
    public void Rows_and_bars_fit_the_window_and_the_pointer_finds_them(float width, float height)
    {
        var menu = new OptionsMenuModel { Row0 = 1 };
        menu.Activate(Menu);                                      // Sound
        menu.Row0 = menu.Rows(Menu).Count - 2;                    // Volumes
        foreach (bool volumes in new[] { false, true })
        {
            if (volumes) menu.Activate(Menu);
            int count = menu.Rows(Menu).Count;
            var page = menu.Scroll(Menu, height, extraLine: false);
            Assert.Equal((0, count, false), (page.First, page.Count, page.Scrolls));
            for (int i = 0; i < count; i++)
                Assert.Equal(i, menu.HitRow(width, height, width / 2, page.FirstY + i * page.RowStep + 6, Menu, extraLine: false));
            Assert.True(page.FirstY + (count - 1) * page.RowStep + 30 < height - 30);
            Assert.Equal(-1, menu.HitRow(width, height, 5, height / 2, Menu, extraLine: false));
        }
        Assert.Equal(OptionsMenuModel.Page.Volumes, menu.Current);
        var bar = OptionsMenuModel.Slider(width);
        Assert.True(bar.X > 350 && bar.Width > 100 && bar.Right < width - 60);
        Assert.Equal((0, 50, 100), (OptionsMenuModel.SliderPercent(bar.X, width), OptionsMenuModel.SliderPercent(bar.CenterX, width), OptionsMenuModel.SliderPercent(bar.Right, width)));
        Assert.Null(OptionsMenuModel.SliderPercent(100, width));
        Assert.Equal((1, -1, 1, 0), (OptionsMenuModel.StepOf(new() { Right = true }), OptionsMenuModel.StepOf(new() { Left = true }),
            OptionsMenuModel.StepOf(new() { Wheel = 1 }), OptionsMenuModel.StepOf(new() { Up = true })));
    }

    [Theory]
    [InlineData(InputLayout.Port)] [InlineData(InputLayout.Native)]
    public void Alt_M_was_free_in_both_layouts(InputLayout layout)
    {
        var chord = new KeyBinding(Keys.M, InputModifiers.Alt);
        var map = new ActionMap(InputActionCatalog.For(true), layout);
        Assert.Equal(chord, map.BindingOf(InputActionCatalog.SwitchSoundMix));
        Assert.Single(map.Definitions, d => map.BindingOf(d.Name) == chord || map.AlternatesOf(d.Name).Contains(chord));
        Assert.DoesNotContain(DefaultInputMap.ParseKeyMap(DefaultInputMap.EmbeddedText), b => b.Vk == 77 && b.Modifiers == InputModifiers.Alt);
    }
}
