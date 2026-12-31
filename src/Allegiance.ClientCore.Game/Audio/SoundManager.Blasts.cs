using Allegiance.Core.Sim;
using Microsoft.Xna.Framework.Audio;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>SP2 — what blows up, for the ear. Native has one wave for each of three sizes.</summary>
public enum BlastKind { Pop, Ship, Big, Rock, Base }

/// <summary>SP2 — port addition, no audio in here: which wave a blast has with <c>visuals.explosions.sound</c>.</summary>
public static class BlastSounds
{
    /// <summary>In the order of the choices; the first is the original's three waves.</summary>
    public static readonly string[] Characters = ["", "mix"];

    /// <summary>A blast on a base that is breaking up is part of the big one, and quieter.</summary>
    public const float StageDb = -11;

    public static BlastKind Of(int explosionType) => explosionType switch
    {
        ExplosionType.SmallShip => BlastKind.Ship,
        ExplosionType.BigShip => BlastKind.Big,
        ExplosionType.Asteroid => BlastKind.Rock,
        ExplosionType.SmallStation or ExplosionType.LargeStation => BlastKind.Base,
        _ => BlastKind.Pop,
    };

    public static int Variants(BlastKind kind) => kind is BlastKind.Pop or BlastKind.Ship ? 4 : 3;

    public static string Wave(string character, BlastKind kind, int variant) => $"port_blast_{character}_{kind.ToString().ToLowerInvariant()}{variant + 1}";

    /// <summary>Any variant but the last one played.</summary>
    public static int Next(Random random, int last, int count) => last < 0 || count < 2 ? random.Next(count) : (last + 1 + random.Next(count - 1)) % count;
}

public sealed partial class SoundManager
{
    private readonly Dictionary<(int Character, BlastKind Kind), (SoundEffect[] Waves, int Last)> _blastWaves = [];
    private readonly HashSet<int> _blastsMissing = [];

    private int _blastCharacter;

    /// <summary>Index into <see cref="BlastSounds.Characters"/>; 0 is the original's sounds. Waves are read when chosen, not at the first blast.</summary>
    public int BlastCharacter
    {
        get => _blastCharacter;
        set
        {
            if (value == _blastCharacter || !IsLoaded) return;
            if (value > 0 && ContentFiles.ComesInPacks && !_portSoundsHere)
            {   // reading them one by one stopped the picture for 2.8 s; the original's play until the pack has come
                if (!NewEffects) WantPortSounds();
                return;
            }
            _blastCharacter = value > 0 && value < BlastSounds.Characters.Length ? value : 0;
            if (_blastCharacter > 0) LoadBlasts(_blastCharacter);
        }
    }

    private bool LoadBlasts(int character)
    {
        if (_blastWaves.ContainsKey((character, BlastKind.Pop))) return true;
        if (_blastsMissing.Contains(character)) return false;
        try
        {
            foreach (var kind in Enum.GetValues<BlastKind>())
                _blastWaves[(character, kind)] = (Enumerable.Range(0, BlastSounds.Variants(kind))
                    .Select(i => LoadSound("Sounds/" + BlastSounds.Wave(BlastSounds.Characters[character], kind, i))).ToArray(), -1);
            return true;
        }
        catch (Exception e)
        {
            foreach (var kind in Enum.GetValues<BlastKind>()) _blastWaves.Remove((character, kind));
            _blastsMissing.Add(character);
            WarnOnce($"the new explosion sounds are missing, playing the original's: {e.Message}");
            return false;
        }
    }

    /// <summary>The wave this blast has now, or null for the original's.</summary>
    private SoundEffect? BlastWave(BlastKind kind)
    {
        int character = _blastCharacter;
        if (character == 0 || !LoadBlasts(character)) return null;
        var (waves, last) = _blastWaves[(character, kind)];
        int next = BlastSounds.Next(_rng, last, waves.Length);
        _blastWaves[(character, kind)] = (waves, next);
        return waves[next];
    }

    /// <summary>One of the small blasts on a base that is breaking up. The original has none, so it stays silent with its sounds.</summary>
    public void PlayBaseStage(BlastKind kind, float volume, SimVec position)
    {
        if (!IsLoaded || volume <= 0f || BlastWave(kind) is not { } wave) return;
        PlayPositionalOneShot(wave, SoundCategory.ExplosionDetonation, Native3DRole.ExplosionMedium, position,
            volume * BattleMixRules.Gain(BlastSounds.StageDb), BlastSounds.StageDb);
    }
}
