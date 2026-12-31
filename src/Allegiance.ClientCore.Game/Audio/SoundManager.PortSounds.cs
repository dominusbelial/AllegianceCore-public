using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework.Audio;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>Port addition: what a blast is, beyond native's three sizes.</summary>
public enum BigBlast { None, Nova, Aleph }

/// <summary>Port addition: the background the player is in.</summary>
public enum PortBackground { None, Space, Hangar }

/// <summary>Port addition, no audio in here. Native has one sound for every blast over 100 m, so a Nova Bomb that reaches 3 km
/// sounds like any other.</summary>
public static class BigBlastRules
{
    /// <summary>A round that bursts this wide is a Nova Bomb; other rounds stay far below.</summary>
    public const float NovaRadius = 1000;
    /// <summary>The build-up ends when the aleph goes off.</summary>
    public const double ChargeSeconds = 6.1;
    /// <summary>From here on a Nova Bomb is a dull rumble.</summary>
    public const float FarAway = 2500;
    private const float AudibleRadius = 12000;

    public static BigBlast Of(ExplosionSoundEntity blast, bool atBombedAleph) =>
        blast.BlastRound && blast.Scale >= NovaRadius ? BigBlast.Nova
        : atBombedAleph && blast.Type == ExplosionType.BigShip ? BigBlast.Aleph : BigBlast.None;

    /// <summary>For the classic mix, which has no distances of its own.</summary>
    public static float Volume(float distance) => 0.95f * Math.Clamp(1 - distance / AudibleRadius, 0, 1);

    /// <summary>The build-up starts now: a frame may be late, but half a build-up is worse than none.</summary>
    public static bool ChargeDue(double remainingSeconds) => remainingSeconds is <= ChargeSeconds and > ChargeSeconds - 0.4;
}

public sealed partial class SoundManager
{
    private SoundEffect[] _novas = [], _charges = [], _alephBlasts = [];
    private SoundEffect? _novaFar, _hangarBed, _spaceBed, _alephBed;
    private AudioVoice? _background;
    private PortBackground _backgroundPlace;

    /// <summary>The port's own sounds for the largest weapons and its backgrounds; off is the original's sounds.</summary>
    public bool NewEffects { get; set; } = true;
    internal PortBackground Background => _background is null ? PortBackground.None : _backgroundPlace;

    /// <summary>They are the largest sounds by far. On a page the original's play until these have come.</summary>
    private async Task LoadPortSoundsLater()
    {
        await ContentFiles.Stage!("beds");
        try { LoadLargeSounds(); PlaceBeds(); } catch (Exception e) { WarnOnce($"no cockpit hum and no ambience: {e.Message}"); }
        if (NewEffects) await FetchPortSounds();
    }

    /// <summary>The largest sounds of all. A page in the original's look never asks for them.</summary>
    private async Task FetchPortSounds()
    {
        if (_portSoundsAsked) return;
        _portSoundsAsked = true;
        await ContentFiles.Stage!("portsounds");
        _portSoundsHere = true;
        LoadPortSounds();
    }

    /// <summary>The player has switched the new effects on: on a page they may still have to come.</summary>
    public void WantPortSounds()
    {
        if (IsLoaded && ContentFiles.Stage is not null) _ = FetchPortSounds();
    }
    private bool _portSoundsAsked, _portSoundsHere;

    /// <summary>The original's largest: a flight can begin without them.</summary>
    private void LoadLargeSounds()
    {
        _engineCapital = Loop($"Sounds/{ShipLoopBeds.CapitalMainThruster}");       // P721 — capital main-thruster bed
        _cockpitHum = Loop($"Sounds/{ShipLoopBeds.FighterInterior}");
        _cockpitHumCapital = Loop($"Sounds/{ShipLoopBeds.CapitalInterior}");       // P721 — capital interior bed
        _sideThrustCapital = Loop($"Sounds/{ShipLoopBeds.CapitalSideThrust}"); // P721 — capital sidethrust loop (SIM-0377/0383)
        _ambienceVariants = AmbienceStems.Select(s => LoadSound($"Sounds/{s}")).ToArray();
    }

    private void LoadPortSounds()
    {
        try
        {
            SoundEffect[] three(string stem) => [LoadSoundOrThrow($"Sounds/{stem}1"), LoadSoundOrThrow($"Sounds/{stem}2"), LoadSoundOrThrow($"Sounds/{stem}3")];
            (_novaFar, _hangarBed, _spaceBed, _alephBed) = (LoadSoundOrThrow("Sounds/port_novafar"), LoadSoundOrThrow("Sounds/port_hangar"),
                LoadSoundOrThrow("Sounds/port_space"), LoadSoundOrThrow("Sounds/port_aleph"));
            (_novas, _charges, _alephBlasts) = (three("port_nova"), three("port_charge"), three("port_warpblast"));
        }
        catch (Exception e) { WarnOnce($"the port's own sounds are missing, playing the original's: {e.Message}"); }
    }

    /// <summary>False when the original's blast has to play. <paramref name="variant"/>: the build-up and the blast of one aleph match.</summary>
    public bool PlayBigBlast(BigBlast blast, SimVec position, float distance, long variant)
    {
        var sounds = blast == BigBlast.Nova ? _novas : blast == BigBlast.Aleph ? _alephBlasts : [];
        if (!IsLoaded || !NewEffects || sounds.Length == 0) return false;
        bool far = blast == BigBlast.Nova && distance > BigBlastRules.FarAway;
        var sound = far ? _novaFar!
            : sounds[blast == BigBlast.Nova ? _rng.Next(sounds.Length) : (int)(variant % sounds.Length)];
        PlayPositionalOneShot(sound, SoundCategory.ExplosionBig, Native3DRole.ExplosionLarge, position, BigBlastRules.Volume(distance), trimDb: far ? 9 : 0);   // the distance has taken 20 dB by then
        return true;
    }

    public void PlayAlephCharge(SimVec position, float distance, long variant)
    {
        if (!IsLoaded || !NewEffects || _charges.Length == 0) return;
        PlayPositionalOneShot(_charges[(int)(variant % _charges.Length)], SoundCategory.ExplosionBig, Native3DRole.ExplosionLarge,
            position, BigBlastRules.Volume(distance), trimDb: -4);
    }

    /// <summary>Every frame. The background runs on while the place stays the same.</summary>
    public void SetBackground(PortBackground place)
    {
        if (!IsLoaded) return;
        var bed = !NewEffects ? null : place == PortBackground.Hangar ? _hangarBed : place == PortBackground.Space ? _spaceBed : null;
        if (bed is null) place = PortBackground.None;
        if (place == _backgroundPlace && (_background is null || !_background.Disposed)) return;
        if (_background is { } old)
        {
            ForgetVoice(old);
            if (old.State == SoundState.Playing) Safe(old.Stop);
            Safe(old.Dispose);
            _background = null;
        }
        _backgroundPlace = place;
        if (bed is null) return;
        var voice = NewVoice(bed);
        voice.IsLooped = true;
        voice.Place(MixBus.OwnShip, BattleMixRules.Gain(BackgroundDb));
        SetGroup(voice, SoundGroup.OwnShip);
        voice.Volume = _newMix ? 1 : BattleMixRules.Gain(BackgroundDb);
        Safe(voice.Play);
        _background = voice;
    }

    /// <summary>The waves are quiet already; this keeps them under the engine and the radio.</summary>
    private const float BackgroundDb = -14;
}
