using System;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>AL1 — the desktop side of <c>visuals.aleph.look</c>: the flight key, the sky the bent look needs, and the one
/// place that draws the sector's alephs. <see cref="WarpRenderer"/> draws each of them.</summary>
public sealed partial class Game1
{
    private bool _alephLookKeyHeld;
    private AlephSkyCube? _alephSky;

    internal static string AlephLookName(AlephLook look) => look switch
    {
        AlephLook.Well => "A, deep well", AlephLook.Spiral => "B, spiral", AlephLook.Bent => "C, bent space", _ => "Classic",
    };

    private void UpdateAlephLookInput(KeyboardState keys, bool focused)
    {
        var map = KeyBindingStore.Instance.Map;
        bool down = map.IsDown(keys, InputActionCatalog.CycleAlephLook);
        if (down && !_alephLookKeyHeld && !AppearanceKeyBlocked(map, keys, InputActionCatalog.CycleAlephLook, focused))
        {
            StepVisualChoice(VisualFlags.Find(VisualFlags.AlephLookKey)!);
            _hudSkinNotice = "ALEPHS: " + AlephLookName(AlephLookShape.Of(_visuals));
            _hudSkinNoticeUntil = _nowSeconds + 2;
        }
        _alephLookKeyHeld = down;
    }

    /// <summary>True when a new look is on. Hands the shared renderer this frame's clock, sky and detail.</summary>
    private bool PrepareAlephLook()
    {
        var look = AlephLookShape.Of(_visuals);
        if (look == AlephLook.Classic) return false;
        _warpRenderer.LookSeconds = _gameSeconds;
        _warpRenderer.SimpleLooks = _upscaling.Effects == EffectsDetail.Low;
        _warpRenderer.LookSky = look == AlephLook.Bent ? _alephSky?.Ready : null;
        return true;
    }

    /// <summary>Keep the sector's sky ready for the bent look. True when the render target was changed. The sky renderer
    /// must already show this sector: on the first frame after a warp it does not, and the cube starts one frame later.</summary>
    private bool UpdateAlephSky()
    {
        if (AlephLookShape.Of(_visuals) != AlephLook.Bent || _upscaling.Effects == EffectsDetail.Low)
        {
            _alephSky?.Release();
            return false;
        }
        if (_frame.Sky is not { } cluster || _frame.Warps.Count == 0) return false;
        var sky = ActiveSkyTier();
        var shown = ProceduralSkyOn ? _skySectorProcedural : ReferenceEquals(sky, _hdSky) ? _skySectorHd : ReferenceEquals(sky, _blackSky) ? _skySectorBlack : _skySectorNative;
        if (shown != cluster) return false;
        return (_alephSky ??= new AlephSkyCube(GraphicsDevice)).Update(sky, cluster.ClusterId, _visuals, _nowSeconds, _alephGlimpseRenderer.SunState);
    }

    /// <summary>The glimpse of the next sector. Classic draws it over the finished picture. A new look prepares it before the
    /// scene (<paramref name="prepareOnly"/>, which may change the render target) and draws it right after the alephs, so
    /// that ships in front of a throat stay in front of it.</summary>
    private bool DrawAlephGlimpsesInScene(Matrix view, Matrix projection, Vector3 cameraEye, bool prepareOnly)
    {
        if (!_alephGlimpse || AlephLookShape.Of(_visuals) == AlephLook.Classic || _frame.Sky is not { } current) return false;
        var targets = _frame.Glimpses;
        for (int i = 0; i < targets.Count; i++)
        {
            var p = targets[i].Warp.Position;
            targets[i] = targets[i] with { DistSq = Vector3.DistanceSquared(new(p[0], p[1], p[2]), cameraEye) };
        }
        if (targets.Count == 0) return false;
        _alephGlimpseRenderer.Visuals = _visuals;
        _alephGlimpseRenderer.Draw(targets, cameraEye, view, projection, current, id => _warpPulses.Strength(id, _nowSeconds),
            TransitFlareOccluded, prepareOnly, allowPreparation: prepareOnly);
        return prepareOnly;
    }

    /// <summary>The bent look's half that belongs to the background.</summary>
    private void DrawBentSkies(Vector3 cameraEye, Matrix view, Matrix proj)
    {
        if (!PrepareAlephLook() || _warpRenderer.LookSky is null) return;
        foreach (var warp in _frame.Warps)
        {
            var at = PoseConverter.ToXna(Vec(warp.Position));
            if (OutsideRadialView(at, cameraEye, warp.Radius)) continue;
            var facing = new Orientation();
            facing.Set(Vec(warp.Forward));
            float radius = warp.Radius * WarpRenderer.VisualScaleMultiplier;
            _warpRenderer.DrawBentSky(PoseConverter.ToXnaRotation(facing) * Matrix.CreateScale(radius)
                * Matrix.CreateTranslation(at - cameraEye), view, proj, radius);
        }
    }

    private void DrawAlephs(Vector3 cameraEye, Matrix view, Matrix proj, double dt)
    {
        foreach (var (wId, wPos, wOri, wRadius, wTex) in _drawWarps)
        {
            var wXnaPos = PoseConverter.ToXna(wPos);
            if (OutsideRadialView(wXnaPos, cameraEye, wRadius)) continue;   // P979 — alephs
            var wRot = PoseConverter.ToXnaRotation(wOri);
            // P562 — the whole-mesh rigid spin is gone; the vortex now
            // flows from the native animated UVs inside WarpRenderer.
            var wWorld = wRot * Matrix.CreateScale(wRadius * WarpRenderer.VisualScaleMultiplier)
                         * Matrix.CreateTranslation(wXnaPos - cameraEye);
            // P585 — an active transit pulse on this warp brightens its
            // funnel (1.0 idle, no change when the glimpse/opt-in is off).
            float funnelBoost = 1f + (WarpRenderer.PeakFunnelBoost - 1f)
                                * (_alephGlimpse ? _warpPulses.Strength(wId, _gameSeconds) : 0f);
            // Native bomb star swell is unconditional; red funnel is optional.
            bool bombed = _warpBombCountdowns.TryGetValue(wId, out var countdown);
            float destabilize = bombed ? WarpBombVisual.OptionalPulse(_visuals, countdown, _gameSeconds) : 0f;
            _warpRenderer.Draw(wWorld, view, proj, dt,
                wRadius * WarpRenderer.VisualScaleMultiplier, wTex, wId, funnelBoost, destabilize);
        }
    }
}
