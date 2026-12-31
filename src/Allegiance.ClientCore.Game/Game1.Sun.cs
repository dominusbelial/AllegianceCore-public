using System;
using System.Collections.Generic;
using System.IO;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// SU1 — the glowing sun in the client (<c>visuals.space.sun</c>, new and black sky): which sky draws it, what covers it this frame,
/// the light over the scene and the rims on hulls. Drawing only: nothing here is read by targeting, detection or bots. With the flag
/// off none of its objects exist and no pass changes.
/// </summary>
public sealed partial class Game1
{
    private SunRenderer? _sun;
    private SunOcclusion? _sunTest;
    private SunRim? _sunRim;
    private bool _sunOutput, _sunTested;
    private SectorLook? _sunLook;
    private Allegiance.Core.DataClusterIGC? _sunLookFor;
    private double _sunSeconds;
    // Which entries of this frame's depth lists can cover the sun.
    private readonly List<int> _sunShips = [], _sunContentShips = [], _sunRocks = [], _sunStations = [];

    /// <summary>The flag is on and the sky tier can show the new sun. The native and HD tiers keep theirs.</summary>
    private bool SunOn => (ProceduralSkyOn || string.Equals(_skyTier, "black", StringComparison.OrdinalIgnoreCase)) && _visuals.IsOn(VisualFlags.SunKey);

    /// <summary>Once per frame, before the targets are sized.</summary>
    private void PrepareSun()
    {
        bool on = SunOn;
        if (on != _sunOutput)
        {
            _sunOutput = on;
            SyncSkyOutput();
            if (!on) { _sun?.Dispose(); _sunTest?.Dispose(); (_sun, _sunTest) = (null, null); }
        }
        if (on)
        {
            _sun ??= new SunRenderer(GraphicsDevice);
            _sun.Glare = _upscaling.SunGlare;
            _sun.Cheap = _upscaling.Effects == State.EffectsDetail.Low;
            _sun.Visibility = _sun.WideVisibility = null;
        }
        _proceduralSky?.UseSun(_sun);
        if (_blackSky is not null) _blackSky.Sun = _sun;
        _alephGlimpseRenderer.SunState = on ? 1 + (int)_upscaling.SunGlare : 0;

        if (_sunLookFor != _frame.Sky)
        {
            _sunLookFor = _frame.Sky;
            _sunLook = _frame.Sky is { } sector ? SectorLook.From(sector) : null;
            _sunTest?.Forget();
        }
        PreparePlanet();   // SK3B — it may cover the sun
        PrepareEclipse();
        if (_sun is not null) _sun.Seen = _planetSunSeen;
        _sunRim = on && !_sun!.Cheap && _sunLook is { HasSun: true } look && SunLimits.GlowShare(_sun.Glare) is > 0f and var share
            ? SunRim.For(look, share * _planetSunSeen * (1f - SunEclipsed)) : null;
        _sunTested = on && !_sun!.Cheap && _sun.Glare != SunGlare.Off && _sunLook is { HasSun: true }
            && _post?.LinearDepthEffect is not null && Vector3.Dot(SunToward, Matrix.Invert(_frameCamera.View).Forward) > -0.5f;
        if (!_sunTested && SunEclipsed > 0f)   // no outline to measure: the estimate
        {
            if (_sun is not null) _sun.Seen *= 1f - SunEclipsed;
            if (_proceduralSky is not null) _proceduralSky.SunSeen *= 1f - SunEclipsed;
        }
        if (!_sunTested) _sunTest?.Forget();   // the glow is out of sight, or there is no test
    }

    private Vector3 SunToward => _sunLook is { } look ? new(look.SunDirection.X, look.SunDirection.Y, look.SunDirection.Z) : Vector3.Up;

    private void ClearSunCovers()
    {
        _sunShips.Clear(); _sunContentShips.Clear(); _sunRocks.Clear(); _sunStations.Clear();
    }

    /// <summary>A cloaked ship never counts: a glow that shrinks around nothing would give it away.</summary>
    private bool CoversSun(short ship, Vector3 at, float radius) => _sunTested && !_cloakedShips.Contains(ship) && CoversSun(at, radius > 0f ? radius : 30f);
    private bool CoversSun(Vector3 at, float radius) => _sunTested && SunOcclusion.Covers(at, radius, SunToward, _sunLook!.Value.Sun.CoreDegrees);

    /// <summary>Find out how much of the sun is covered. True when the render target was changed.</summary>
    private bool TestSun()
    {
        if (!_sunTested) return false;
        _sunTest ??= new SunOcclusion(GraphicsDevice);
        var (view, projection) = SunOcclusion.Camera(SunToward, _sunLook!.Value.Sun.CoreDegrees);
        var effect = _post!.LinearDepthEffect!;
        // Everything is nearer than this near plane, so the depth shader writes 0 for all of it: black.
        const float near = 1e9f, far = near + 1000f;
        _sunTest.Begin();
        _skyBodies?.DrawBlack(view, projection);
        foreach (int i in _sunShips)
        {
            var (geo, world, scale, stem) = _drawNativeShipDepth[i];
            _nativeShipRenderer.DrawDepth(geo, world, view, projection, scale, effect, near, far, true, stem);
        }
        foreach (int i in _sunContentShips)
        {
            var (model, world, scale) = _drawShipDepth[i];
            _shipRenderer.DrawDepth(model, world, view, projection, scale, effect, near, far, true);
        }
        foreach (int i in _sunRocks) DrawRockDepth(_drawRookDepth[i], view, projection, effect, near, far, true);
        foreach (int i in _sunStations) DrawStationDepth(_drawStationDepth[i], view, projection, effect, near, far, true);
        _sunTest.End((float)(_nowSeconds - _sunSeconds));
        _sunSeconds = _nowSeconds;
        (_sun!.Visibility, _sun.WideVisibility) = (_sunTest.Visible, _sunTest.VisibleWide);
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        return true;
    }

    private void DrawSunVeil(Matrix view, Matrix projection)
    {
        _hdMaterials.Rim = null;
        if (_sunOutput && _sun is { } sun && _sunLook is { } look) sun.DrawVeil(view, projection, look);
    }

    /// <summary>A soft dark spot under every HUD mark that stands on the burnt-out middle of the sun. The marks themselves do not change.</summary>
    private void DrawSunShades()
    {
        if (!_sunOutput || _sun is not { } sun || _sunLook is not { HasSun: true } look || _hideHud || _hudHidden || _directorActive || _vrEyesDrawn || _nativeHangarScreen) return;
        var viewport = GraphicsDevice.Viewport;
        var (view, projection, _) = _frameCamera;
        var seen = Vector4.Transform(new Vector4(Vector3.TransformNormal(SunToward, view), 0f), projection);
        if (seen.W <= 0f) return;
        var middle = new Vector2((seen.X / seen.W + 1f) * 0.5f * viewport.Width, (1f - seen.Y / seen.W) * 0.5f * viewport.Height);
        float core = MathF.Tan(MathHelper.ToRadians(look.Sun.CoreDegrees)) * projection.M22 * viewport.Height * 0.5f;
        float radius = Math.Max(24f, viewport.Height * 0.032f);
        _sunShades.Clear();
        Shade(_chaseAim ?? new Vector2(viewport.Width, viewport.Height) * 0.5f);
        if (_leadIndicator is { Visible: true } lead) Shade(lead.LeadCenter);
        if (_velocityMarker is { } velocity) Shade(velocity);
        if (_lockBracket is { } locked) Shade(locked.Center);
        if (_targetSelectionBracket is { } target) Shade(target.Center);
        foreach (var contact in _drawRadarContacts)
            if (contact.OnScreen) Shade(new Vector2(contact.Position.X, contact.Position.Y));

        void Shade(Vector2 at)
        {
            float strength = SunLimits.MarkShade * (1f - MathHelper.Clamp((Vector2.Distance(at, middle) / core - 1.2f) / 0.8f, 0f, 1f));
            if (strength <= 0f) return;
            foreach (var other in _sunShades) if (Vector2.DistanceSquared(other, at) < radius * radius * 0.25f) return;   // one is enough
            _sunShades.Add(at);
            sun.DrawShade(at, radius, strength, viewport);
        }
    }
    private readonly List<Vector2> _sunShades = [];

    /// <summary>The graphics setting: next strength, at once and saved.</summary>
    private void CycleSunGlare()
    {
        _upscaling.SunGlare = (SunGlare)(((int)_upscaling.SunGlare + 1) % 3);
        try { _upscaling.Save(UpscalingSettings.DefaultPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Console.WriteLine($"[sun] cannot save graphics preferences: {e.Message}"); }
        Console.WriteLine($"[sun] glare: {_upscaling.SunGlare}");
    }
}
