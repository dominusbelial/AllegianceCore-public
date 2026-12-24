using Microsoft.Xna.Framework.Audio;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>MA-047 — the sounds of the active look packs. A sound has the name of its wave in native's sound list
/// (<c>artwork/sounddef.mdl</c>, <see cref="NativeSoundTemplateSettings"/>); a pack replaces the wave only. When a sound plays, how loud and how far it
/// is heard stay the template's. Training recordings and music are not covered.</summary>
public sealed partial class SoundManager
{
    private readonly Dictionary<SoundEffect, string> _stems = new();
    private readonly Dictionary<string, (SoundPcm Pcm, SoundEffect Effect)> _packSounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly RepeatFirePcmCache _packRepeatFire = new();
    /// <summary>Voices that a switch may have to change; finished ones are dropped now and then.</summary>
    private readonly List<(AudioVoice Voice, string Stem, SoundEffect? Original, SoundTemplateSettings? Asr)> _voicesByWave = [];
    private int _pruneVoicesAt = 128;

    /// <summary>The waves that packs replace now.</summary>
    public IReadOnlyCollection<string> PackSoundStems => _packSounds.Keys;

    private SoundEffect Wave(SoundEffect original)
        => _packSounds.Count > 0 && _stems.TryGetValue(original, out string? stem) && _packSounds.TryGetValue(stem, out var pack) ? pack.Effect : original;

    private AudioVoice NewVoice(SoundEffect original)
    {
        var voice = new AudioVoice(Wave(original).CreateInstance());
        return _stems.TryGetValue(original, out string? stem) ? Remember(voice, stem, null, original) : voice;
    }

    private AudioVoice Remember(AudioVoice voice, string stem, SoundTemplateSettings? asr, SoundEffect? original = null)
    {
        if (_voicesByWave.Count >= _pruneVoicesAt)
        {
            _voicesByWave.RemoveAll(v => v.Voice.Disposed);
            _pruneVoicesAt = Math.Max(128, 2 * _voicesByWave.Count);
        }
        _voicesByWave.Add((voice, stem, original, asr));
        return voice;
    }

    /// <summary>An authored loop region belongs to the original wave, so a pack's wave loops whole. Repeating fire keeps the
    /// weapon's interval.</summary>
    private AsrSoundTemplate PackLoop(SoundPcm pcm, SoundTemplateSettings settings)
    {
        if (settings.RepeatSeconds <= 0) return new(pcm, AsrRegion.Whole(pcm));
        int two = 2 * (int)Math.Ceiling(settings.RepeatSeconds * pcm.SampleRate) * pcm.FrameBytes;
        if (pcm.Data.Length < two)
        {
            var padded = new byte[two];
            pcm.Data.CopyTo(padded, 0);
            pcm = pcm with { Data = padded };
        }
        return _packRepeatFire.Get(pcm, settings.RepeatSeconds);
    }

    /// <summary>Play these waves in place of the game's own from now on; null is none. Running loops change over at once.</summary>
    public void UsePackSounds(IReadOnlyDictionary<string, SoundPcm>? sounds)
    {
        if (!IsLoaded || sounds is null && _packSounds.Count == 0) return;
        sounds ??= new Dictionary<string, SoundPcm>();
        var changed = _packSounds.Keys.Concat(sounds.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(stem => !(sounds.TryGetValue(stem, out var now) && _packSounds.TryGetValue(stem, out var before) && ReferenceEquals(now, before.Pcm)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (changed.Count == 0) return;
        var old = new Dictionary<string, SoundEffect>(StringComparer.OrdinalIgnoreCase);
        foreach (string stem in changed)
        {
            if (_packSounds.Remove(stem, out var before)) old[stem] = before.Effect;
            if (!sounds.TryGetValue(stem, out var pcm)) continue;
            try { _packSounds[stem] = (pcm, new SoundEffect(pcm.Data, pcm.SampleRate, (AudioChannels)pcm.Channels)); }
            catch (Exception e) { WarnOnce($"look pack sound '{stem}' cannot be played ({e.Message}); playing the original"); }
        }
        _packRepeatFire.Clear();
        _voicesByWave.RemoveAll(v => v.Voice.Disposed);
        foreach (var (voice, stem, original, asr) in _voicesByWave)
        {
            if (!changed.Contains(stem)) continue;
            // An original that plays once may finish; a pack's cannot, its wave goes away below.
            if (original is not null && !voice.IsLooped && !old.ContainsKey(stem)) continue;
            try
            {
                if (original is null) voice.Replace(null, AsrTemplate(stem, asr.GetValueOrDefault(SoundTemplateSettings.Default)));
                else voice.Replace(Wave(original).CreateInstance(), null);
            }
            catch (Exception e) { WarnOnce($"sound '{stem}' could not change over: {e.Message}"); }
        }
        foreach (var effect in old.Values) Safe(effect.Dispose);
    }

    private void DisposePackSounds()
    {
        foreach (var (voice, stem, _, _) in _voicesByWave)
            if (_packSounds.ContainsKey(stem)) Safe(voice.Dispose);
        foreach (var (_, effect) in _packSounds.Values) Safe(effect.Dispose);
        _packSounds.Clear();
        _packRepeatFire.Clear();
        _voicesByWave.Clear();
    }
}
