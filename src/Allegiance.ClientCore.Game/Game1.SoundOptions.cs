using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>SD1 — the player's side of the sound: volumes, the switch between today's mix and the new one, pointer and pad
/// in the options menu, and which wave belongs to a shot.</summary>
public sealed partial class Game1
{
    private bool _soundMixKeyHeld;
    /// <summary>What the player chose. The mixer itself says "classic" while there is no sound device, and that must not be saved as a choice.</summary>
    private bool? _newMixChosen;

    private static string SoundMixName(bool newMix) => newMix ? "NEW" : "CLASSIC";
    private bool NewSoundMix => _sound?.NewMix ?? false;

    private void ApplySoundPreferences(IntroPreferences prefs)
    {
        _newMixChosen = prefs.NewSoundMix;
        if (_sound is not { } sound) return;
        sound.Volumes = prefs.Volumes;
        sound.NewMix = prefs.NewSoundMix;
    }

    private void UpdateSoundMixInput(KeyboardState keys, bool focused)
    {
        var map = KeyBindingStore.Instance.Map;
        if (!SoundManager.NewMixSupported) return;   // and there is no such key
        bool down = map.IsDown(keys, InputActionCatalog.SwitchSoundMix);
        if (down && !_soundMixKeyHeld && !AppearanceKeyBlocked(map, keys, InputActionCatalog.SwitchSoundMix, focused)) SwitchSoundMix();
        _soundMixKeyHeld = down;
    }

    /// <summary>The one path for the flight key, the menu row and the recording player. Heard at once and saved.</summary>
    private void SwitchSoundMix()
    {
        if (!SoundManager.NewMixSupported || _sound is not { } sound) return;
        sound.NewMix = !sound.NewMix;
        _newMixChosen = sound.NewMix;
        ChangeSoundPreferences(p => p.NewSoundMix = sound.NewMix);
        _hudSkinNotice = "SOUND MIX: " + SoundMixName(sound.NewMix);
        _hudSkinNoticeUntil = _nowSeconds + 2;
        Console.WriteLine($"[sound] mix -> {(sound.NewMix ? "new" : "classic")} (saved)");
    }

    partial void ChangeOptionsVolumes(SoundVolumes volumes)
    {
        ChangeSoundPreferences(p => p.Volumes = volumes);
        if (_sound is { } sound) sound.Volumes = volumes;
    }

    private void ChangeSoundPreferences(Action<IntroPreferences> change)
    {
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        change(prefs);
        prefs.Save(_playerPrefsPath);
        if (_optionsPrefsLoaded) change(_optionsPrefs);   // its next save must not undo this one
    }

    // ── pointer and pad in the options menu ─────────────────────────────────

    private PadNav _optionsPad;
    private long _optionsPadRead;
    private bool _optionsDragging;
    private (float W, float H) _optionsWindow;

    partial void NoteOptionsWindow(float width, float height) => _optionsWindow = (width, height);

    partial void ReadOptionsInput(ref OptionsMenuInput input)
    {
        var pad = GamePadNavNow();
        long now = Environment.TickCount64;
        // The button that opened this menu is still down on the first frame.
        var was = now - _optionsPadRead > 200 ? pad : _optionsPad;
        (_optionsPad, _optionsPadRead) = (pad, now);
        input.Up |= pad.Up && !was.Up;
        input.Down |= pad.Down && !was.Down;
        input.Left |= pad.Left && !was.Left;
        input.Right |= pad.Right && !was.Right;
        input.Accept |= pad.Accept && !was.Accept;
        input.Back |= pad.Back && !was.Back;

        var (w, h) = _optionsWindow;
        if (w <= 0) return;
        int hit = _optionsMenu.HitRow(w, h, _introMouseAt.X, _introMouseAt.Y, CurrentOptionsState(), OptionsShareLine, _optionsDetailRoom);
        if (hit >= 0 && (_introPointerMoved || _introClick) && !_optionsDragging) _optionsMenu.Row0 = hit;
        if (_introClick) _optionsDragging = hit >= 0 && OptionsMenuModel.SliderPercent(_introMouseAt.X, w) is not null;
        if (!_introMouseDown) _optionsDragging = false;
        if (_optionsDragging) input.Percent = OptionsMenuModel.SliderPercent(Math.Clamp(_introMouseAt.X, OptionsMenuModel.Slider(w).X, OptionsMenuModel.Slider(w).Right), w);
        if (_introClick && hit >= 0) input.Click = true;
        input.Wheel = _introWheel;
    }

    // ── which wave belongs to a shot ────────────────────────────────────────

    private object? _shotSoundsOf;
    private readonly Dictionary<short, short> _shotSounds = new();

    /// <summary>The single-shot SoundID of the weapon that fires this projectile; 0 when none is known.</summary>
    private short ShotSoundId(short projectileTypeId)
    {
        if (_shopCatalog is not { } catalog) return 0;
        if (!ReferenceEquals(_shotSoundsOf, catalog))
        {
            _shotSoundsOf = catalog;
            _shotSounds.Clear();
            foreach (var part in catalog.Parts)
                if (part.Type is DataPartTypeIGC.Weapon weapon) _shotSounds.TryAdd(weapon.ProjectileTypeId, weapon.SingleShotSound);
        }
        return _shotSounds.GetValueOrDefault(projectileTypeId);
    }

    private const int FreshShotMs = 150;
    private long _rewatchShotMs = -1;

    /// <summary>In a recording the own shots are among the server's (in flight <see cref="EmitOwnShots"/> plays them and
    /// drops the server's copy). They get the same wave here, once per round.</summary>
    private void PlayRecordedOwnShot(ProjectileEntity shot)
    {
        if (_sound is { } sound) sound.PlayWeaponFire(ShotSoundId(shot.ProjectileTypeId));
        Console.WriteLine("[monogame] audio: weapon fire (recorded own shot)");
    }

    // ── cues that flight and a recording share ──────────────────────────────

    private void PlayOwnMatchCues(ClientWorld world)
    {
        // trekigc.cpp:1016-1075: own-ship ripcord voice uses the same
        // countdown waves, with the native -7 dB gain (sounddef.mdl:353-362).
        // Mission countdown audio is handled once by UpdateMissionCountdownSound.
        float ripcordLeft = _ripcordCountdownSound.TimeLeft(world.RipcordActive,
            world.RipcordActiveSinceLocalMs, ClientNowMilliseconds,
            RipcordDurationSeconds(world), world.TimeScale);
        if (_ripcordCountdownSound.Update(world.RipcordActive, ripcordLeft) is { } ripcordSecond)
            _sound?.PlayCountdownSecond(ripcordSecond, RipcordCountdownSound.Gain);

        // Game-over: fire once on the real transition of world.Mission.Stage
        // into Over — driven by the server's GAME_OVER(62) broadcast →
        // ClientWorld.Apply(GameOver) — reusing the exact same world.Mission /
        // stage read as the auto-undock above (no second notion of "ended").
        if (world.Mission is { } gmi && gmi.Stage == (int)Allegiance.Core.Sim.MissionStage.Over && !_gameOverCuePlayed)
        {
            _gameOverCuePlayed = true;
            _sound?.PlayGameOver();
            Console.WriteLine("[monogame] audio: game-over");
        }
    }

    /// <summary>The native cues of one eject, death or rescue line.</summary>
    private void PlayFeedbackCue(FeedbackLine line)
    {
        if (line.IsCritical)
        {
            if (!line.SoundAlreadyQueued) _sound?.PlayCriticalMessage();
            Console.WriteLine($"[eject] CRITICAL: {line.Text}");
        }
        else
        {
            if (!line.SoundAlreadyQueued) _sound?.PlayNonCriticalMessage();
            Console.WriteLine($"[eject] tip: {line.Text}");
        }
        // P578 — rescue lines carry a second native cue (rescuer →
        // rescuePlayerSound, rescuee → jumpSound; appmsg.cpp:325,339).
        switch (line.Extra)
        {
            case FeedbackExtraSound.RescuePlayer:
                _sound?.PlayRescue();
                Console.WriteLine("[eject] rescue cue (hoover)");
                break;
            case FeedbackExtraSound.Jump:
                _sound?.PlayJump();
                Console.WriteLine("[eject] jump cue (jumpin)");
                break;
        }
    }
}
