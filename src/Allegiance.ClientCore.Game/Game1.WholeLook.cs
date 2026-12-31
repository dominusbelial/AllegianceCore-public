#if !SMALLGAME
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>WL1 — the look of the whole game: ships, stations, sky, effects, sounds and HUD together. The options have a row with the ready
/// looks; the look key (MA-020) changes between the new side and the original side in the middle of a match. Each side comes back
/// exactly as the player left it.</summary>
public sealed partial class Game1
{
    /// <summary>The original's explosions, smoke and flat light. Read by the renderers every frame.</summary>
    private bool _classicEffects;
    /// <summary>Shown instead of the skin's name when the skin came with a look.</summary>
    private string? _lookNotice;

    private EffectsQuality ShownEffects => _classicEffects ? EffectsQuality.Native : _effectsQuality;

    private LookState LookNow() => new()
    {
        Visuals = WholeLooks.Pick(_visuals), Sky = _newSkyComing ? "procedural" : LaunchOptions.EffectiveSkyTier(_skyTier),
        Remodelled = _nativeShipRenderer?.Look == ShipLook.Remodelled,
        NewSoundMix = _newMixChosen ?? _optionsPrefs?.NewSoundMix ?? true, NewEffects = _sound?.NewEffects ?? _optionsPrefs?.NewEffects ?? true,
        ClassicEffects = _classicEffects, HudSkin = _hudSettings.Skin,
    };

    private WholeLook WhichLook() => WholeLooks.Which(LookNow(), HasShipLooks, SoundManager.NewMixSupported);

    private void LoadWholeLook()
    {
        _classicEffects = _originalLook || IntroPreferences.Load(_playerPrefsPath).ClassicEffects;
        ShowClassicEffects();
        // A page asked for Best: what an earlier visit left behind (the classic HUD, the other side of the look key) must not mix with it.
        if (_bestLook) ApplyLook(WholeLooks.Of(WholeLook.Best), prefs => prefs.OtherLook = null);
    }

    /// <summary>The look key: the other side, told by the ships.</summary>
    private void SwitchWholeLook()
    {
        if (HasShipLooks) ShowSide(toOriginal: _nativeShipRenderer.Look == ShipLook.Remodelled);
    }

    /// <summary>One side, with whatever the player had changed there. LA1's start window asks for it by name, also without a remodel pack.</summary>
    private void ShowSide(bool toOriginal)
    {
        var left = LookNow();
        var next = IntroPreferences.Load(_playerPrefsPath).OtherLook ?? WholeLooks.Of(toOriginal ? WholeLook.Original : WholeLook.New);
        next.Remodelled = !toOriginal;   // the side is told by the ships
        // Ships changed alone in the graphics panel: that mix belongs to neither side, so the way back is the ready look.
        if (left.ClassicEffects == toOriginal) left = WholeLooks.Of(toOriginal ? WholeLook.New : WholeLook.Original);
        ApplyLook(next, prefs => prefs.OtherLook = left);
    }

    /// <summary>The row of the options. It starts both sides afresh; an own mix is kept and offered again.</summary>
    private void NextWholeLook()
    {
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        var now = WhichLook();
        var own = now == WholeLook.Own ? LookNow() : prefs.OwnLook;
        var next = WholeLooks.Next(now, own is not null);
        ApplyLook(next == WholeLook.Own ? own! : WholeLooks.Of(next), p => (p.OwnLook, p.OtherLook) = (own, null));
    }

    /// <summary>At once, and saved for this player in one go.</summary>
    private void ApplyLook(LookState look, Action<IntroPreferences> alsoSave)
    {
        if (_visuals is { } visuals) WholeLooks.Copy(look.Visuals, visuals);
        _classicEffects = look.ClassicEffects;
        ShowClassicEffects();
        if (HasShipLooks) ShowShipLook(look.Remodelled ? ShipLook.Remodelled : ShipLook.Classic);
        _newMixChosen = look.NewSoundMix;
        if (_sound is { } sound)
        {
            if (SoundManager.NewMixSupported) sound.NewMix = look.NewSoundMix;
            UseNewEffects(sound, look.NewEffects);
        }
        if (LaunchOptions.EffectiveSkyTier(_skyTier) != "black" && (look.Sky != _skyTier || _newSkyComing) && _upscaling is not null) SaveSkyTier(look.Sky);
        _hudSettings.Skin = WholeLooks.HudOf(look, _hudSettings.Skin);   // shown and saved at the next frame boundary (CommitHudSkinChange)
        bool remodels = HasShipLooks;
        ChangeSoundPreferences(prefs =>
        {
            WholeLooks.Copy(look.Visuals, prefs.Visuals ??= new());
            prefs.NewSoundMix = look.NewSoundMix;
            prefs.NewEffects = look.NewEffects;
            prefs.ClassicEffects = look.ClassicEffects;
            if (remodels) prefs.Remodelled = look.Remodelled;
            alsoSave(prefs);
        });
        string name = WholeLooks.Name(WhichLook());
        _lookNotice = _hudSkinNotice = "LOOK: " + name;
        _hudSkinNoticeUntil = _nowSeconds + 2;
        Console.WriteLine($"[look] whole look -> {name.ToLowerInvariant()} (saved)");
    }

    private void ShowClassicEffects()
    {
        if (_upscaling is not null) SyncHdMaterialMode();   // no detailed textures in the original look; the player's setting stays
        if (_trailRenderer is not null) _trailRenderer.Classic = _classicEffects;
        if (_damageDebrisRenderer is not null) _damageDebrisRenderer.Classic = _classicEffects;
        if (_engineTrailRenderer is not null) _engineTrailRenderer.Classic = _classicEffects;
        if (_upscaling is not null && _effectLights is not null) ApplyEffectsDetail(_upscaling.Effects);
    }
}
#endif
