using Allegiance.ClientCore.State;
using Allegiance.Core.Audio;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>SD1 — the new mix, beside today's. Today's (<see cref="ApplyVoiceBudget"/>) starts every sound and silences what
/// is over its limits one frame later. This one decides first: a sound that matters to the pilot or is near gets a voice of
/// its own, everything else joins <see cref="DistantBattle"/>. <see cref="SoundMixer"/> does the rest.</summary>
public sealed partial class SoundManager
{
    private bool _newMix;
    private SoundMixer? _mixer;
    private IMixOutput? _mixerOutput;
    private readonly DistantBattle _distant = new();
    private readonly MixVoice?[] _crowd = new MixVoice?[DistantBattle.Cells];
    private Task<SoundPcm[]>? _crowdWaves;
    private readonly ContactCueGate _enemyContact = new(), _friendContact = new();
    private readonly Dictionary<SoundEffect, double> _lastStart = new();
    private readonly CuesOfAFrame _cues = new();
    private readonly Dictionary<short, double> _lastGun = new();
    private readonly Dictionary<ProjectileEntity, Bolt> _bolts = new();
    private readonly Stack<Bolt> _spareBolts = new();
    private readonly List<Bolt> _boltOrder = new();
    private double _soundNow, _mixClock, _lastBoltVoice, _hitUntil, _blastUntil;
    private float _eventRate, _duckVoice, _duckAny;
    private Listener3D _ear;

    private sealed class Bolt
    {
        public ProjectileEntity Key = null!;
        public Vector3 Position;
        public float Gain, Score, Distance;
        public bool Mine, Threat;
        public AudioVoice? Voice;
        public static readonly Comparison<Bolt> Louder = (a, b) => b.Score.CompareTo(a.Score);
    }

    /// <summary>False on heads whose sound does not go through OpenAL here (Android, Quest, iOS): they keep today's mix.</summary>
    public static bool NewMixSupported => SoundMixerOutput.Supported || PageMixOutput.Port is not null;

    /// <summary>The new mix instead of today's. Can be changed at any moment: loops carry on in the other mix, a sound that
    /// plays once ends in the mix it began in.</summary>
    public bool NewMix
    {
        get => _newMix;
        set
        {
            if (PageMixOutput.Port is not null) value = true;   // the classic mix has no limiter: in a page it went to 6 times full scale
            if (value == _newMix) return;
            if (value && !StartMixer()) return;
            _newMix = value;
            if (!IsLoaded) return;
            StopBoltVoices();
            _bolts.Clear();
            foreach (var (_, voice) in _projectileAmbients) { ForgetVoice(voice); Safe(voice.Dispose); }
            _projectileAmbients.Clear();
            _voicesByWave.RemoveAll(v => v.Voice.Disposed);
            foreach (var (voice, stem, original, asr) in _voicesByWave)
            {
                if (!voice.IsLooped) continue;
                try { Rebuild(voice, stem, original, asr); }
                catch (Exception e) { WarnOnce($"sound '{stem}' could not change over: {e.Message}"); }
            }
            foreach (var voice in _managedVoices) voice.LastAdmitted = false;
            if (!value) { _distant.Clear(); foreach (var cell in _crowd) cell?.FadeOut(BattleMixRules.StealFade); Array.Clear(_crowd); }
        }
    }

    internal SoundMixer? Mixer => _mixer;
    internal int Underruns => _mixerOutput?.Underruns ?? 0;

    private bool StartMixer()
    {
        if (!NewMixSupported || !IsLoaded) return false;
        if (_mixerOutput is { Failed: false } && _crowdWaves is not null) return true;
        try
        {
            if (!StartPageMixer())
            {
                _mixer ??= new SoundMixer(SoundMixerOutput.DeviceRate());
                _mixerOutput?.Dispose();
                _mixerOutput = new SoundMixerOutput(_mixer);
            }
        }
        catch (Exception e) { WarnOnce($"the new sound mix cannot run here: {e.Message}"); return false; }
        // The waves of a fight, read and laid out before they are needed. The content folder is only read.
        string root = _content.RootDirectory;
        _crowdWaves ??= Task.Run(() => new[]
        {
            DistantBattle.Texture([SoundPcm.ReadContent(root, "Sounds/erbeam"), SoundPcm.ReadContent(root, "Sounds/pulselaser")], 1),
            DistantBattle.Texture([SoundPcm.ReadContent(root, "Sounds/ef120"), SoundPcm.ReadContent(root, "Sounds/ef24")], 2),
        });
        return true;
    }

    /// <summary>BR1 — on a page the music needs it before any sound is loaded.</summary>
    private bool StartPageMixer()
    {
        if (PageMixOutput.Port is not { } port) return false;
        _mixer ??= new SoundMixer(port.Rate);
        _mixerOutput ??= new PageMixOutput(_mixer, port);
        return true;
    }

    /// <summary>Once a frame, on every screen.</summary>
    internal void StepMixer() => _mixerOutput?.Step();

    /// <summary>The port's own music on a page: as loud as elsewhere, where it plays beside the mixer. Null elsewhere.</summary>
    internal AudioVoice? ScoreVoice(SoundPcm pcm)
    {
        if (!StartPageMixer()) return null;
        var voice = new AudioVoice(_mixer!.Create(new AsrSoundTemplate(pcm, AsrRegion.Whole(pcm)), looped: true, tail: false));
        voice.Place(MixBus.Voices, 1);
        SetGroup(voice, SoundGroup.Music);
        return voice;
    }

    // ── where a voice belongs ───────────────────────────────────────────────

    private MixVoice MixVoiceOf(string stem) => _mixer!.Create(new AsrSoundTemplate(
        _packSounds.TryGetValue(stem, out var pack) ? pack.Pcm : Pcm(stem), WholeOf(stem)), looped: false, tail: false);
    private AsrRegion WholeOf(string stem) => AsrRegion.Whole(_packSounds.TryGetValue(stem, out var pack) ? pack.Pcm : Pcm(stem));

    /// <summary>Give a living voice the backend of the mix that is on now.</summary>
    private void Rebuild(AudioVoice voice, string stem, SoundEffect? original, SoundTemplateSettings? asr)
    {
        if (original is not null)
        {
            if (_newMix) { var mix = MixVoiceOf(stem); mix.IsLooped = voice.IsLooped; voice.Replace(null, null, mix); }
            else voice.Replace(Wave(original).CreateInstance(), null);
            return;
        }
        var template = AsrTemplate(stem, asr.GetValueOrDefault(SoundTemplateSettings.Default));
        if (_newMix) voice.Replace(null, null, _mixer!.Create(template, looped: true, tail: true));
        else voice.Replace(null, template);
    }

    private void PlaceByCategory(AudioVoice voice, SoundCategory category)
    {
        voice.Place(category switch
        {
            SoundCategory.Warning => MixBus.Voices,
            SoundCategory.HitMine or SoundCategory.ExplosionBig or SoundCategory.WeaponBurst => MixBus.Important,
            SoundCategory.EngineBed => MixBus.OwnShip,
            SoundCategory.WorldAmbient => MixBus.OwnShip,
            SoundCategory.Interface => MixBus.Voices,
            _ => MixBus.Effects,
        }, BattleMixRules.Gain(BattleMixRules.TrimDb(category)));
        SetGroup(voice, category switch
        {
            SoundCategory.Warning or SoundCategory.Interface => SoundGroup.Voices,
            SoundCategory.EngineBed => SoundGroup.OwnShip,
            _ => SoundGroup.Effects,
        });
    }

    // ── what the game asks for ──────────────────────────────────────────────

    /// <summary>A sound with a place in the world, new mix. <paramref name="mine"/>: it concerns the pilot.</summary>
    private AudioVoice? StartWorldShot(SoundEffect sound, SoundCategory category, Native3DRole role, SimVec? position,
        float curveVolume, bool mine, float trimDb, float gap)
    {
        Stats.Asked[(int)category]++;
        Vector3 from = position is { } p ? ToXna(p) - _listener3DPosition : Vector3.Zero;
        float distance = from.Length();
        float gain = _sound3DEnabled && position is not null
            ? Sound3DModel.DbToLinear(Sound3DModel.DistanceGainDb(Native3DMix.MinDistance(role), distance)) : curveVolume;
        if (gain <= 0.001f) return null;
        if (category != SoundCategory.HitMine) _eventRate += 1;
        int kind = category == SoundCategory.WeaponFire ? DistantBattle.Fire : DistantBattle.Blasts;
        bool tooSoon = _lastStart.TryGetValue(sound, out double last) && _mixClock - last < gap;
        if (tooSoon || !mine && distance > BattleMixRules.NearRadius(_eventRate))
        {
            Stats.Merged[(int)category]++;
            if (!mine) _distant.Add(kind, from, gain);
            return null;
        }
        // Full house: the newcomer takes the place of the faintest one if it is clearly louder; what concerns the pilot
        // takes the oldest one's place.
        Voice? out_ = null;
        int playing = 0;
        foreach (var v in _managedVoices)
        {
            if (v.Category != category || v.IsLoop || v.Leaving) continue;
            playing++;
            if (out_ is null || (mine ? v.Born < out_.Born : v.Loudness < out_.Loudness)) out_ = v;
        }
        if (playing >= BattleMixRules.Cap(category))
        {
            if (!mine && gain < out_!.Loudness * 1.5f)
            {
                Stats.Merged[(int)category]++;
                _distant.Add(kind, from, gain);
                return null;
            }
            Leave(out_!);
        }
        _lastStart[sound] = _mixClock;
        // Never twice exactly the same: about a semitone and 1.5 dB either way.
        float pitch = ((float)_rng.NextDouble() - 0.5f) * 0.16f, level = ((float)_rng.NextDouble() - 0.5f) * 3f;
        AudioVoice voice;
        try { voice = NewVoice(sound); }
        catch (Exception e) { WarnOnce($"sound unavailable: {e.Message}"); return null; }
        Track(voice, category, isLoop: false, essential: false, loudness: gain, audible: true, started: true, basePitch: pitch, asked: false);
        voice.Place(mine ? MixBus.Important : MixBus.Effects, BattleMixRules.Gain(trimDb + level));
        SetWorldEmitter(voice, role, position);
        var tracked = _managedVoices[^1];
        Steer(tracked);
        voice.Play();
        return voice;
    }

    private void Leave(Voice v)
    {
        v.Leaving = true;
        Stats.Cut[(int)v.Category]++;
        v.Instance?.Mix?.FadeOut(BattleMixRules.StealFade);
    }

    /// <summary>A gun of another ship, near enough to be told apart, with its weapon's own wave.</summary>
    public void PlayOtherGun(short singleShotSoundId, short launcherId, SimVec position)
    {
        if (!IsLoaded || !_newMix || WeaponWaveByStem(WeaponSoundMap.SingleShotStem(singleShotSoundId)) is not { } sound) return;
        if (_lastGun.TryGetValue(launcherId, out double last) && _mixClock - last < BattleMixRules.SameGunGap)
        { _eventRate += 1; Stats.Asked[(int)SoundCategory.WeaponFire]++; Stats.Merged[(int)SoundCategory.WeaponFire]++; return; }
        if (StartWorldShot(sound, SoundCategory.WeaponFire, Native3DRole.ProjectileAmbient, position, 1f, mine: false,
                BattleMixRules.NearGunDb, 0.03f) is not null)
            _lastGun[launcherId] = _mixClock;
    }

    private void UpdateBolt(ProjectileEntity key, SimVec? position)
    {
        if (position is not { } p) return;
        if (!_bolts.TryGetValue(key, out var bolt))
        {
            Stats.Asked[(int)SoundCategory.ProjectileAmbient]++;
            bolt = _spareBolts.Count > 0 ? _spareBolts.Pop() : new Bolt();
            bolt.Key = key;
            bolt.Voice = null;
            bolt.Threat = false;
            _bolts.Add(key, bolt);
        }
        bolt.Position = ToXna(p);
    }

    private void DropBolt(ProjectileEntity key)
    {
        if (!_bolts.Remove(key, out var bolt)) return;
        ReleaseBoltVoice(bolt);
        bolt.Key = null!;
        _spareBolts.Push(bolt);
    }

    private void ReleaseBoltVoice(Bolt bolt)
    {
        if (bolt.Voice is not { } voice) return;
        bolt.Voice = null;
        voice.Mix?.FadeOut(BattleMixRules.StealFade);
        if (VoiceFor(voice) is { } tracked) { tracked.IsLoop = false; tracked.Leaving = true; }
    }

    private void StopBoltVoices() { foreach (var bolt in _bolts.Values) ReleaseBoltVoice(bolt); }

    /// <summary>The pilot's own ship, to tell its bolts from the others.</summary>
    public short OwnShipId { get; set; } = -1;

    /// <summary>Will this bolt pass close by within the next second and a half?</summary>
    internal static bool ComesClose(Vector3 fromListener, Vector3 velocity)
    {
        float speed2 = velocity.LengthSquared();
        if (speed2 < 1) return false;
        float t = -Vector3.Dot(fromListener, velocity) / speed2;
        return t is > 0 and < 1.5f && (fromListener + velocity * t).LengthSquared() < 80 * 80;
    }

    private void MixBolts()
    {
        _boltOrder.Clear();
        float near = BattleMixRules.NearRadius(_eventRate);
        foreach (var bolt in _bolts.Values)
        {
            Vector3 from = bolt.Position - _ear.Position;
            bolt.Distance = from.Length();
            bolt.Gain = Sound3DModel.DbToLinear(Sound3DModel.DistanceGainDb(Native3DMix.MinDistance(Native3DRole.ProjectileAmbient), bolt.Distance));
            bolt.Mine = OwnShipId >= 0 && bolt.Key.LauncherId == OwnShipId && bolt.Key.LauncherType == Allegiance.Core.IgcObjectType.Ship;
            bolt.Threat = !bolt.Mine && (bolt.Threat || ComesClose(from, ToXna(bolt.Key.Velocity) - _ear.Velocity));
            // One that has a voice keeps it unless another is clearly more important.
            bolt.Score = bolt.Gain * (bolt.Mine ? 0.1f : bolt.Threat ? 4f : 1f) * (bolt.Voice is null ? 1f : 1.6f);
            if (bolt.Distance > near && !bolt.Threat) bolt.Score = 0;
            _boltOrder.Add(bolt);
        }
        _boltOrder.Sort(Bolt.Louder);
        int cap = BattleMixRules.Cap(SoundCategory.ProjectileAmbient);
        for (int i = 0; i < _boltOrder.Count; i++)
        {
            var bolt = _boltOrder[i];
            if (i < cap && bolt.Score > 0.01f)
            {
                if (bolt.Voice is null && _mixClock - _lastBoltVoice >= 0.05) StartBoltVoice(bolt);
                if (bolt.Voice is { } voice)
                {
                    var tracked = VoiceFor(voice)!;
                    tracked.Emitter = new World3DEmitter(bolt.Position, Vector3.Zero);
                    voice.Place(bolt.Threat ? MixBus.Important : MixBus.Effects,
                        BattleMixRules.Gain(bolt.Threat ? BattleMixRules.ThreatBoltDb : BattleMixRules.BoltDb));
                    continue;
                }
            }
            else if (bolt.Voice is not null) { Stats.Cut[(int)SoundCategory.ProjectileAmbient]++; ReleaseBoltVoice(bolt); }
            if (!bolt.Mine) _distant.Add(DistantBattle.Fire, bolt.Position - _ear.Position, bolt.Gain, steady: true);
        }
    }

    private void StartBoltVoice(Bolt bolt)
    {
        var voice = TryAsrLoop("erbeam", SoundTemplateSettings.Default);
        if (voice?.Mix is not { } mix) return;
        _lastBoltVoice = _mixClock;
        Track(voice, SoundCategory.ProjectileAmbient, isLoop: true, essential: false, loudness: bolt.Gain, audible: true, started: true,
            role3D: Native3DRole.ProjectileAmbient, basePitch: ((float)_rng.NextDouble() - 0.5f) * 0.2f, asked: false);
        var tracked = _managedVoices[^1];
        tracked.Emitter = new World3DEmitter(bolt.Position, Vector3.Zero);
        tracked.HasEmitter = true;
        Steer(tracked);
        bolt.Voice = voice;
        // Each one starts somewhere else in the wave, so two of them never line up.
        mix.Play(0.03f, (float)_rng.NextDouble());
    }

    // ── every frame ─────────────────────────────────────────────────────────

    /// <summary>Level, side, pitch and highs of one voice from where it is now.</summary>
    private void Steer(Voice v)
    {
        if (v.Instance is not { } inst) return;
        if (v.HasEmitter && _sound3DEnabled)
        {
            Follow(v, _soundNow);
            var result = Sound3DMix.Solve(new Voice3DState(v.Loudness, v.BasePitch, v.Emitter, v.Role3D, v.Cone, v.Facing, v.TemplateGainDb), _ear, true);
            (v.Loudness, v.Audible) = (result.Loudness, result.Audible);
            inst.Pan = result.Pan;
            inst.Pitch = Math.Clamp(v.BasePitch + result.PitchDelta, -2f, 2f);
            if (inst.Mix is { } mix && v.Category != SoundCategory.Warning)
                mix.LowPassHz = BattleMixRules.LowPassHz((v.Emitter.Position - _ear.Position).Length());
        }
        else if (v.BasePitch != 0) inst.Pitch = v.BasePitch;
        inst.Volume = Math.Clamp(v.Audible ? v.Loudness * CategoryVolume(v.Category) * _masterVolume : 0f, 0f, 1f);
    }

    private void ApplyBattleMix(float dt)
    {
        if (_mixerOutput is { Failed: true }) { WarnOnce("the new sound mix lost its device; back to the classic one"); NewMix = false; return; }
        _mixClock += dt;
        _voiceAgeClock += dt;
        _eventRate *= MathF.Exp(-dt);   // events of about the last second
        _ear = Listener;
        _soundNow = SoundNow;

        bool speaking = false;
        for (int i = _managedVoices.Count - 1; i >= 0; i--)
        {
            var v = _managedVoices[i];
            if (v.Instance is not { } inst || (!v.IsLoop && inst.State == SoundState.Stopped))
            {
                HearLine(v);
                if (v.LineHeard) LineListener?.LineEnded(v.Id);
                v.Instance?.Dispose();
                _managedVoices.RemoveAt(i);
                continue;
            }
            if (!v.IsLoop) HearLine(v);
            if (v.Category == SoundCategory.Warning && !v.IsLoop && v.Spoken) speaking = true;
            Steer(v);
        }
        KeepNearest(SoundCategory.WorldAmbient);
        KeepNearest(SoundCategory.MissileAmbient);
        MixBolts();
        _distant.Update(dt);
        MixCrowd();
        int audible = 0;
        foreach (var v in _managedVoices) if (v.Instance is { Volume: > 0 }) audible++;
        Stats.Audible = audible;

        // Who steps back. A voice or warning: everybody else. A hit on the own ship or a great blast: the bed alone.
        bool warned = _slides.Count > 0 || Sounding(_missileWarning) || Sounding(_boundsWarning) || Sounding(_missileTone);
        bool matters = speaking || warned || _mixClock < _hitUntil || _mixClock < _blastUntil;
        Glide(ref _duckVoice, speaking || warned ? 1 : 0, dt);
        Glide(ref _duckAny, matters ? 1 : 0, dt);
        _mixer!.SetBus(MixBus.OwnShip, BattleMixRules.Gain(BattleMixRules.BedDuckDb * _duckAny));
        _mixer.SetBus(MixBus.Music, BattleMixRules.Gain(BattleMixRules.CrowdDuckDb * _duckVoice));
        _mixer.SetBus(MixBus.Crowd, BattleMixRules.Gain(BattleMixRules.CrowdDuckDb * _duckVoice));
        _mixer.SetBus(MixBus.Effects, BattleMixRules.Gain(BattleMixRules.EffectsDuckDb * _duckVoice));
    }

    private static bool Sounding(AudioVoice? voice) => voice is { State: SoundState.Playing, Volume: > 0 };

    /// <summary>Quick to step back (60 ms), slow to return (half a second).</summary>
    private static void Glide(ref float value, float want, float dt) =>
        value += (want - value) * (1 - MathF.Exp(-dt / (want > value ? 0.06f : 0.5f)));

    /// <summary>Only the loudest few loops of a kind stay audible. One that already is stays until another is 1.5 times louder.</summary>
    private void KeepNearest(SoundCategory category)
    {
        int cap = BattleMixRules.Cap(category);
        foreach (var v in _managedVoices)
        {
            if (v.Category != category || !v.IsLoop) continue;
            float own = v.Loudness * (v.LastAdmitted ? 1.5f : 1f) * (v.AtMe ? 10f : 1f);
            int louder = 0;
            foreach (var other in _managedVoices)
                if (other != v && other.Category == category && other.IsLoop)
                {
                    float its = other.Loudness * (other.LastAdmitted ? 1.5f : 1f) * (other.AtMe ? 10f : 1f);
                    if (its > own || (its == own && other.Id < v.Id)) louder++;
                }
            v.Judged = v.Audible && louder < cap;   // decided for all before any of them changes
        }
        foreach (var v in _managedVoices)
        {
            if (v.Category != category || !v.IsLoop) continue;
            if (v.LastAdmitted && !v.Judged) Stats.Cut[(int)category]++;
            v.LastAdmitted = v.Judged;
            if (!v.Judged && v.Instance is { } inst) inst.Volume = 0;
        }
    }

    private void MixCrowd()
    {
        if (_crowdWaves is not { IsCompletedSuccessfully: true } waves) return;
        for (int cell = 0; cell < _crowd.Length; cell++)
        {
            float level = _distant.Level(cell) * EffectsVolume * _masterVolume;
            var voice = _crowd[cell];
            if (voice is null)
            {
                if (level <= 0) continue;
                var pcm = waves.Result[cell / DistantBattle.Directions];
                voice = _crowd[cell] = _mixer!.Create(new AsrSoundTemplate(pcm, AsrRegion.Whole(pcm)), looped: true, tail: false);
                (voice.Bus, voice.Trim) = (MixBus.Crowd, BattleMixRules.Gain(BattleMixRules.CrowdDb));
                // Six directions of one loop, each at another place in it.
                voice.Volume = 0;
                voice.Play(0.05f, (cell % DistantBattle.Directions) / (float)DistantBattle.Directions);
            }
            voice.Volume = level;
            voice.Pan = _ear.HasBasis ? Sound3DModel.Pan(_distant.Toward(cell), _ear.Right) : 0;
            voice.LowPassHz = MathF.Min(BattleMixRules.LowPassHz(MathF.Max(_distant.Distance(cell), 800)), 5000);
        }
    }

    // ── voices outside the budget ───────────────────────────────────────────

    /// <summary>The loops that Load makes once and the ship keeps switching on and off.</summary>
    private void PlaceBeds()
    {
        void Bed(AudioVoice? voice, float db)
        {
            if (voice is null) return;
            voice.Place(MixBus.OwnShip, BattleMixRules.Gain(db));
            SetGroup(voice, SoundGroup.OwnShip);
        }
        void Warning(AudioVoice? voice)
        {
            if (voice is null) return;
            voice.Place(MixBus.Voices, BattleMixRules.Gain(BattleMixRules.VoiceDb));
            SetGroup(voice, SoundGroup.Voices);
        }
        Bed(_engine, BattleMixRules.EngineDb); Bed(_engineCapital, BattleMixRules.EngineDb);
        Bed(_cockpitHum, BattleMixRules.HumDb); Bed(_cockpitHumCapital, BattleMixRules.HumDb);
        Bed(_turnThruster, BattleMixRules.TurnDb); Bed(_turnThrusterCapital, BattleMixRules.TurnDb);
        Bed(_turnThrusterExterior, BattleMixRules.TurnDb); Bed(_turnThrusterExteriorCapital, BattleMixRules.TurnDb);
        Bed(_sideThrustSmall, BattleMixRules.SideThrustDb); Bed(_sideThrustCapital, BattleMixRules.SideThrustDb);
        Bed(_shipExterior, BattleMixRules.ExteriorDb); Bed(_miningLoop, BattleMixRules.EngineDb);
        Warning(_missileTone); Warning(_missileWarning); Warning(_boundsWarning); Warning(_ripcordLoop);
    }

    private void PlaceSlot(PlaySoundIfSlot slot, float db)
    {
        if (!_retainedInstances.TryGetValue(slot, out var voice)) return;
        voice.Place(MixBus.OwnShip, BattleMixRules.Gain(db));
        SetGroup(voice, SoundGroup.OwnShip);
    }

    // Training narration belongs to its owner, which stops and disposes a MonoGame instance. In the new mix that instance
    // runs silently as the clock, and the mixer plays the wave for as long as it runs: so narration, too, stays under the
    // limiter.
    private readonly Dictionary<string, SoundPcm> _slideWaves = new();
    private readonly List<(SoundEffectInstance Clock, MixVoice Voice)> _slides = new();

    private void StartSlide(SoundEffectInstance clock, string stem)
    {
        float volume = _groupScale[(int)SoundGroup.Voices];
        if (_newMix)
            try
            {
                var pcm = _slideWaves.TryGetValue(stem, out var read) ? read : Pcm(stem);
                var voice = _mixer!.Create(new AsrSoundTemplate(pcm, AsrRegion.Whole(pcm)), looped: false, tail: false);
                (voice.Bus, voice.Volume) = (MixBus.Voices, volume);
                clock.Volume = 0;
                clock.Play();
                voice.Play();
                _slides.Add((clock, voice));
                return;
            }
            catch (Exception e) { WarnOnce($"narration '{stem}' stays outside the new mix: {e.Message}"); }
        clock.Volume = volume;
        clock.Play();
    }

    private void FollowSlides()
    {
        for (int i = _slides.Count - 1; i >= 0; i--)
        {
            var (clock, voice) = _slides[i];
            if (!clock.IsDisposed && clock.State != SoundState.Stopped) { voice.Volume = _groupScale[(int)SoundGroup.Voices]; continue; }
            if (clock.IsDisposed) voice.FadeOut(SoundMixer.DeclickSeconds);
            _slides.RemoveAt(i);
        }
    }

    /// <summary>A music bed that follows the mix and the volumes like every other sound.</summary>
    internal AudioVoice MusicVoice(string asset) => MusicVoice(LoadSoundOrThrow(asset));
    internal AudioVoice MusicVoice(SoundEffect sound)
    {
        var voice = NewVoice(sound);
        voice.IsLooped = true;
        voice.Place(MixBus.Music, 1);
        SetGroup(voice, SoundGroup.Music);
        return voice;
    }

    // ── the player's volumes ────────────────────────────────────────────────

    private SoundVolumes _volumes = SoundVolumes.Default;
    private readonly float[] _groupScale = [1, 1, 1, 1];
    private float EffectsVolume => _groupScale[(int)SoundGroup.Effects];

    /// <summary>The volumes of the options menu, in both mixes. Everything at 100 leaves today's levels as they are.
    /// <see cref="MasterVolume"/> is separate: the recording player mutes with it.</summary>
    public SoundVolumes Volumes
    {
        get => _volumes;
        set
        {
            _volumes = value.Normalized();
            foreach (var group in Enum.GetValues<SoundGroup>()) _groupScale[(int)group] = _volumes.Gain(group);
            _voicesByWave.RemoveAll(v => v.Voice.Disposed);
            foreach (var (voice, _, _, _) in _voicesByWave) SetGroup(voice, voice.Group);
            if (_slides.Count == 0 && _slideLine is { Instance: { IsDisposed: false } slide }) Safe(() => slide.Volume = _groupScale[(int)SoundGroup.Voices]);
        }
    }

    private void SetGroup(AudioVoice voice, SoundGroup group)
    {
        voice.Group = group;
        try { voice.Scale = _groupScale[(int)group]; }
        catch (Exception) { /* over or without a device */ }
    }

    private void DisposeMixer()
    {
        _mixerOutput?.Dispose();
        _mixerOutput = null;
    }
}
