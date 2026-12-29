using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>Port addition: the own sounds of the largest weapons, and the backgrounds.</summary>
public sealed partial class Game1
{
    private readonly Dictionary<short, WarpBombVisual.Countdown> _bombedAlephs = [];
    private readonly List<(SimVec Position, double Remaining, long Sequence)> _bombedHere = [];
    private long _chargePlayed = -1;

    /// <summary>The menu row. Works at once and is saved.</summary>
    private void ToggleNewEffects()
    {
        bool on = !(_sound?.NewEffects ?? _optionsPrefs.NewEffects);
        ChangeSoundPreferences(p => p.NewEffects = on);
        if (_sound is { } sound) UseNewEffects(sound, on);
        Console.WriteLine($"[sound] new effects and backgrounds -> {(on ? "on" : "off")} (saved)");
    }

    private void UseNewEffects(SoundManager sound, bool on)
    {
        if (sound.NewEffects == on) return;
        sound.NewEffects = on;
        if (on) sound.WantPortSounds();
        foreach (var cmd in _warpSoundPlanner.Plan([])) sound.StopWarpAmbient(cmd.WarpId);   // the next frame starts the other one
    }

    private void UpdateBackground() => _sound?.SetBackground(_benchmark is not null || _worldAmbientMuted || _state != ClientState.Flying
        ? PortBackground.None : _dockedActive ? PortBackground.Hangar : PortBackground.Space);

    /// <summary>Under the session's lock: the alephs of this sector with a bomb on them.</summary>
    private void FindBombedAlephs(ClientWorld world, short? sector)
    {
        _bombedHere.Clear();
        if (world.WarpBombs.Count == 0 || sector is not { } here) return;
        WarpBombVisual.Capture(world, _bombedAlephs);
        foreach (var (id, bomb) in _bombedAlephs)
            if (bomb.RemainingSeconds is > -5 and < 20 && world.Warps.TryGetValue(id, out var warp) && warp.ClusterId == here)
                _bombedHere.Add((Vec(warp.Position), bomb.RemainingSeconds, bomb.Sequence));
    }

    private void PlayAlephCharges(SoundManager sound, SimVec ear)
    {
        foreach (var (position, remaining, sequence) in _bombedHere)
            if (sequence > _chargePlayed && BigBlastRules.ChargeDue(remaining))
            {
                _chargePlayed = sequence;
                sound.PlayAlephCharge(position, (position - ear).Length(), sequence);
                Console.WriteLine($"[sound] aleph build-up {sequence % 3 + 1}");
            }
    }

    /// <summary>True when the blast had a sound of the port's own.</summary>
    private bool PlayedBigBlast(SoundManager sound, ExplosionSoundEntity blast, short? sector, SimVec? ear)
    {
        if (blast.ClusterId != sector || ear is not { } at) return false;
        long variant = -1;
        foreach (var bomb in _bombedHere) if ((bomb.Position - blast.Position).Length() < 50) variant = bomb.Sequence;
        var kind = BigBlastRules.Of(blast, variant >= 0);
        float distance = (blast.Position - at).Length();
        if (kind == BigBlast.None || !sound.PlayBigBlast(kind, blast.Position, distance, variant)) return false;
        Console.WriteLine($"[sound] {kind} blast, {distance:0} m away");
        return true;
    }
}
