using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.ClientCore.State;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MA027 — the cockpit interior's place in the frame. It runs after the scene is finished and its marks are
/// projected, and before the HUD, so every list it reads is this frame's own; only the HUD's measured text
/// boxes are the frame before's. See <see cref="CockpitInteriorGate"/>, <see cref="CockpitFootprints"/> and
/// <see cref="CockpitInteriorRenderer"/>.
/// </summary>
public partial class Game1
{
    private CockpitInteriorRenderer? _cockpitInterior;
    private CockpitFootprints? _cockpitFootprints;
    /// <summary>Why the last flight frame had or had not an interior; read by the proof tool.</summary>
    private CockpitInteriorState _cockpitState = CockpitInteriorState.FlagOff;
    private (short Ship, short Sector, short Hull) _cockpitScene = (-1, -1, -1);
    private uint _cockpitSceneFrame;
    private double _cockpitSeconds;

    // MA028 — the display on the console.
    private CockpitDisplay? _cockpitDisplay;
    private CockpitDisplayContent? _cockpitDisplayContent;
    /// <summary>The last flight frame had a cabin in which the display's text could be read.</summary>
    private bool _cockpitDisplayReadable;
    /// <summary>The HUD's permanent places among the footprints.</summary>
    private int _cockpitZonesFrom, _cockpitZonesTo;

    /// <summary>MA028 — bring the display's image up to date, before anything of the frame is drawn. The values are the
    /// ones this frame's HUD model is about to be made from. Whether there is a cabin to show it in is known only
    /// after the scene, so the frame before decides; the first frame of a cabin has a dark panel.</summary>
    private void PrepareCockpitDisplay()
    {
        if (!_visuals.IsOn(VisualFlags.CockpitDisplaysKey) || !_visuals.IsOn(VisualFlags.CockpitInteriorKey)
            || _cockpitState != CockpitInteriorState.Drawn || !_cockpitDisplayReadable || _frameHud.Telemetry is null)
        {
            _cockpitDisplay?.Forget();
            return;
        }
        var hud = _frameHud;
        _cockpitDisplayContent ??= new CockpitDisplayContent();
        _cockpitDisplayContent.Read(hud.Telemetry, hud.Turret, gaugesShown: _hudSettings.ShowCenterHud,
            weaponListShown: !(hud.Info.InventoryVisible && hud.Info.Inventory is { Rows.Count: > 0 }),
            modern: ActiveHud.Id == HudSkinIds.Modern, _hudSettings.ColorBlindSafe, CaptionHud?.SkinInk);
        _cockpitDisplay ??= new CockpitDisplay(GraphicsDevice, _portBig ?? _hudBig);
        _cockpitDisplay.Update(_cockpitDisplayContent, _nowSeconds);
    }

    private void DrawCockpitInterior(short me, Flight.PredictedPose pose, in Matrix view, in Matrix proj, Vector3 eye)
    {
        if (!_visuals.IsOn(VisualFlags.CockpitInteriorKey))
        {
            // The flag is off: nothing below runs and the frame is the one it always was.
            _cockpitState = CockpitInteriorState.FlagOff;
            _cockpitInterior?.Reset();
            return;
        }
        double seconds = _nowSeconds - _cockpitSeconds;
        _cockpitSeconds = _nowSeconds;
        _cockpitState = CockpitInteriorGate.Evaluate(CockpitInputs(me));
        if (_cockpitState == CockpitInteriorState.Drawn)
        {
            _cockpitFootprints ??= new CockpitFootprints();
            var viewport = GraphicsDevice.Viewport;
            _cockpitFootprints.Begin(viewport.Width, viewport.Height, view, proj);
            ProtectScene(_cockpitFootprints, me, eye, view);
            ProtectHud(_cockpitFootprints, viewport.Width, viewport.Height);
            if (!_cockpitFootprints.Valid) _cockpitState = CockpitInteriorState.ProtectionFailed;
            else if (_cockpitFootprints.CoversAll) _cockpitState = CockpitInteriorState.EyeInsideObject;
        }
        if (_cockpitState != CockpitInteriorState.Drawn)
        {
            _cockpitInterior?.Reset();
            _cockpitDisplay?.Forget();
            return;
        }
        _cockpitInterior ??= new CockpitInteriorRenderer(GraphicsDevice);
        var ship = PoseConverter.ToXnaRotation(pose.Orientation);
        bool display = _visuals.IsOn(VisualFlags.CockpitDisplaysKey);
        _cockpitDisplayReadable = display && CockpitDisplayReadable(ship, view, proj);
        _cockpitInterior.Draw(_cockpitFootprints!, ship, view, proj, _sectorLighting, (float)seconds,
            display, _cockpitDisplayReadable ? _cockpitDisplay?.Screen : null);
    }

    private bool CockpitDisplayReadable(in Matrix ship, in Matrix view, in Matrix proj)
    {
        var viewport = GraphicsDevice.Viewport;
        Span<Vector2> corners = stackalloc Vector2[4];
        return CockpitDisplayPanel.TryProject(ship, view, proj, viewport.Width, viewport.Height, corners)
            && CockpitDisplayPanel.Readable(corners, _cockpitFootprints!, _cockpitZonesFrom, _cockpitZonesTo);
    }

    private CockpitInteriorInputs CockpitInputs(short me)
    {
        var hud = _frameHud;
        short hull = _frame.Ships.TryGetValue(me, out var own) ? own.HullId : (short)-1;
        var scene = (me, _frame.Identity.Sector ?? (short)-1, hull);
        // The frame before was a flight frame of the same ship, hull and sector.
        bool same = scene == _cockpitScene && unchecked(_hudFrame - _cockpitSceneFrame) == 1;
        _cockpitScene = scene;
        _cockpitSceneFrame = _hudFrame;
        var layout = CockpitHudLayout();
        var viewport = GraphicsDevice.Viewport;
        return new CockpitInteriorInputs(
            FlagOn: true,
            Camera: HudCamera,
            Flying: hud.Telemetry is not null && !hud.Dead && !hud.Ghost && !hud.Docked && !_dockedActive
                && !_nativeHangarScreen && hull >= 0 && !LifepodHud.IsAdriftLifepod(_shopCatalog, hull, -1),
            Turret: hud.Turret || _turretCarrierId >= 0,
            Observer: LocalSpectating || SpectatorCameraActive || _directorActive || _captureSpec is { Chase: false }
                || _benchmark is not null,
            Vr: _vrEyesDrawn || VrEyePass,
            Training: _embeddedHost is not null || TrainingActive,
            Modal: CockpitModalOpen(),
            HudVisible: !_hideHud && !_hudHidden,
            KnownSkin: layout is not null,
            CameraMoving: _camTransActive || LaunchViewRunning,
            SameScene: same,
            Touch: TouchAvailable() && CurrentPadState() is not { IsConnected: true },
            TargetKept: _capActive || GraphicsDevice.PresentationParameters.RenderTargetUsage == RenderTargetUsage.PreserveContents,
            HudLayoutKnown: layout is not null && layout.Size == (viewport.Width, viewport.Height));
    }

    /// <summary>The active skin's text layout: what the HUD placed in the frame before, since the HUD resets
    /// it when it starts drawing. Null for a skin this does not know.</summary>
    private HudTextLayout? CockpitHudLayout() => ActiveHud.Id switch
    {
        HudSkinIds.Classic => _hudRenderer.Layout,
        HudSkinIds.Modern => _modernHudRenderer.Layout,
        _ => null,
    };

    /// <summary>The screens that take the view over: as <see cref="VrHudModalOpen"/>, without the parts that
    /// need this frame's HUD model.</summary>
    private bool CockpitModalOpen() =>
        _minimapExpanded || _scoreboardVisible || _pilotInfoVisible || _teamPaneVisible
        || _consolePanes.GameState || _playerPingsVisible || _spectatorMapOpen || _investActive
        || _helpVisible || _creditsVisible || _mainMenuVisible || _keyBindVisible || _graphicsSettingsVisible
        || _qcMenuOpen || CommandCameraActive || _lodControl.Visible || _session.World.RipcordActive
        || _session.World.GameOverResult is not null || IsBriefingVisible(out _);

    /// <summary>Everything the scene pass drew, from the lists it drew from. Dust, the sky and the sun are
    /// scenery and are not protected.</summary>
    private void ProtectScene(CockpitFootprints into, short me, Vector3 eye, in Matrix view)
    {
        // Solid things first: what is wholly behind one of them gets no hole of its own.
        foreach (var rock in _drawRooks)
        {
            var at = PoseConverter.ToXna(rock.Pos);
            if (!OutsideRadialView(at, eye, rock.Radius)) into.AddSphere(at - eye, rock.Radius, solid: true);
        }
        foreach (var station in _drawStations)
        {
            var at = PoseConverter.ToXna(station.Pos);
            if (!OutsideRadialView(at, eye, station.Radius)) into.AddSphere(at - eye, station.Radius);
        }
        foreach (var (id, ship) in _poses)
        {
            if (InsideHull(id, me) || !_frame.DrawShips.Contains(id)) continue;
            var at = PoseConverter.ToXna(ship.Position);
            float radius = _shipRadiusById.TryGetValue(id, out var r) && r > 0f ? r : 0f;
            if (OutsideRadialView(at, eye, radius)) continue;
            into.AddSphere(at - eye, MathF.Max(radius, MinimumShipRadius));
        }
        foreach (var far in _drawFarSprites) into.AddSprite(far.CentreEye, far.Half);
        foreach (var warp in _drawWarps)
        {
            var at = PoseConverter.ToXna(warp.Pos);
            float radius = warp.Radius * WarpRenderer.VisualScaleMultiplier;
            if (!OutsideRadialView(at, eye, radius)) into.AddSphere(at - eye, radius);
        }
        foreach (var build in _drawBuilds)
            into.AddSphere(PoseConverter.ToXna(build.Position) - eye, build.Radius * 1.1f);

        bool classicShots = ShotLookShape.Of(_visuals) == ShotLook.Classic;
        foreach (var bolt in _drawBolts)
        {
            var at = PoseConverter.ToXna(bolt.Pos) - eye;
            if (bolt.Visual.Kind == ProjectileVisualKind.Billboard)
            {
                into.AddSprite(at, MathF.Max(bolt.Visual.Radius * NativeDecalSize.RoundHalfPerRadius, MinBoltLength));
                continue;
            }
            // Beams, and the box a round falls back to: its length each way along its flight.
            var along = PoseConverter.ToXna(bolt.Dir) * MathF.Max(bolt.Len, bolt.Visual.Radius);
            float across = MathF.Max(ProjectileCullWidth(bolt.Visual), bolt.Visual.EffectiveWidth);
            if (classicShots && bolt.Visual.Kind == ProjectileVisualKind.Directional) across = MathF.Max(across, NativeDecalSize.BeamHalfWidth(bolt.Visual));
            into.AddBeam(at - along, at + along, across);
            if (bolt.Visual.Kind == ProjectileVisualKind.Model) into.AddSphere(at, MathF.Max(bolt.Visual.Radius, bolt.Len));
        }
        // P1164 — Lance beams skip _drawBolts. Our own start beside the eye: holes for them would take the cabin apart
        // at every shot, and they tell us nothing.
        foreach (var beam in _flightEffects.CrystalLance.Beams)
            if (!beam.Own) into.AddBeam(beam.Tail - eye, beam.Head - eye, LaserStreakRenderer.WorldWidth);
        foreach (var missile in _drawMissiles)
        {
            var at = PoseConverter.ToXna(missile.Pos);
            if (!OutsideRadialView(at, eye)) into.AddSphere(at - eye, MissileRadius);
        }
        foreach (var probe in _drawProbes)
        {
            if (OutsideRadialView(probe.Pos, eye)) continue;
            float radius = _shopCatalog?.ProbeTypes?.TryGetValue(probe.TypeId, out var type) == true ? type.Radius : 0f;
            into.AddSphere(probe.Pos - eye, MathF.Max(radius, MinimumProbeRadius));
        }
        // Flying inside a minefield puts mines all round: that whole view is the field's.
        foreach (var field in _drawMines)
            if (!OutsideRadialView(field.Pos, eye, field.Radius)) into.AddSphere(field.Pos - eye, field.Radius + 2f);
        float chaffReach = ChaffGlints.Of(_visuals) == ChaffLook.Classic ? ChaffRenderer.HalfExtentScale : ChaffGlints.ReachPerRadius;
        foreach (var chaff in _drawChaff) into.AddSprite(chaff.Pos - eye, chaff.Radius * chaffReach);
        foreach (var item in _drawTreasureItems)
            if (!OutsideRadialView(item.Position, eye)) into.AddSphere(item.Position - eye, TreasureProtectRadius);

        foreach (var bolt in _drawMiningBolts)
            into.AddBeam(PoseConverter.ToXna(bolt.Nose) - eye, PoseConverter.ToXna(bolt.Tip) - eye, MiningBoltHalfWidth);
        ProtectMiningBeams(into);   // FX3
        foreach (var strobe in _drawNavStrobes) into.AddSprite(PoseConverter.ToXna(strobe.Position) - eye, strobe.HalfExtent);
        foreach (var lamp in _drawLamps) into.AddSprite(lamp.Position, lamp.Unit * 1.3f);   // NL1
        foreach (var glow in _drawNozzleGlows) into.AddSprite(PoseConverter.ToXna(glow.Position) - eye, glow.HalfExtent);
        foreach (var halo in _drawNozzleHalos) into.AddSprite(PoseConverter.ToXna(halo.Position) - eye, halo.HalfExtent * 1.2f);
        foreach (var bulb in _drawEngineBulbs)
            into.AddSphere(PoseConverter.ToXna(bulb.Base) - eye, bulb.AxisA.Length() + bulb.Out.Length());

        ProtectSmoke(into, _drawTrailViews, eye);
        ProtectSmoke(into, _drawEngineTrailViews, eye);
        foreach (var puff in _drawDebrisViews)
            ProtectPuff(into, PoseConverter.ToXna(puff.Position) - eye, puff.Size, puff.RemainingFrac);
        foreach (var spark in _drawSparkViews) into.AddSprite(PoseConverter.ToXna(spark.Position) - eye, spark.Size);
        foreach (var strip in _drawMotionTrailStrips)
            for (int i = 1; i < strip.Sections; i++)
                into.AddBeam(PoseConverter.ToXna(strip.Centres[i - 1]) - eye, PoseConverter.ToXna(strip.Centres[i]) - eye,
                    MathF.Max(strip.Rights[i - 1].Length(), strip.Rights[i].Length()));

        foreach (var bit in _drawHullHitViews) into.AddSphere(PoseConverter.ToXna(bit.Position) - eye, bit.Size);
        foreach (var flash in _drawHullHitFlashes) into.AddSphere(PoseConverter.ToXna(flash.Position) - eye, HullHitFlashRadius);
        ProtectHullHits(into, eye);   // HH1
        foreach (var flare in _drawShieldFlares)
            into.AddSphere(PoseConverter.ToXna(flare.Center) - eye, MathF.Max(flare.Radius, flare.MeshRadius) * 1.3f);
        foreach (var blast in _drawExplosions) ProtectExplosion(into, blast, eye, view);
        if (_flightEffects.Ejecta is { } ejecta)
        {
            foreach (var smoke in ejecta.SmokeBehind) into.AddSprite(smoke.CentreEye, smoke.Half);
            foreach (var smoke in ejecta.SmokeInFront) into.AddSprite(smoke.CentreEye, smoke.Half);
            foreach (var bit in ejecta.Debris) into.AddSprite(bit.CentreEye, bit.AxisA.Length() + bit.AxisB.Length());
            foreach (var spark in ejecta.Sparks) into.AddSprite(spark.CentreEye, spark.AxisA.Length() + spark.AxisB.Length());
        }
    }

    // Sizes for things whose own list does not carry one.
    private const float MinimumShipRadius = 8f;      // the smallest hull is longer than this
    private const float MissileRadius = 10f;         // native missile meshes reach 6 from their centre
    private const float MinimumProbeRadius = 6f;
    private const float TreasureProtectRadius = 9f;  // native pickup radius 5 (treasureIGC.cpp:193), square decal
    private const float MiningBoltHalfWidth = 6f;
    private const float HullHitFlashRadius = 3f;     // native flash grows to 2 (efgeo.cpp:716-724), square decal

    private void ProtectSmoke(CockpitFootprints into, List<TrailParticleView> puffs, Vector3 eye)
    {
        foreach (var puff in puffs)
            ProtectPuff(into, PoseConverter.ToXna(puff.Position) - eye, puff.Size, puff.RemainingFrac);
    }

    /// <summary>One puff at the largest size any effects tier draws it. The enhanced tier does not draw one
    /// this close to the eye (<see cref="ParticleNearFade.Flight"/>).</summary>
    private void ProtectPuff(CockpitFootprints into, Vector3 at, float size, float remaining)
    {
        if (remaining <= 0f || _enhancedVfx && at.LengthSquared() < ParticleNearFade.Flight.FadeStart * ParticleNearFade.Flight.FadeStart) return;
        into.AddSprite(at, size * 0.5f * MathF.Max(NativeParticleCurves.SmokeSizeScale(Math.Clamp(remaining, 0f, 1f)) * 1.8f, 2f));
    }

    private void ProtectExplosion(CockpitFootprints into, ExplosionEntity blast, Vector3 eye, in Matrix view)
    {
        ExplosionPreset preset;
        try { preset = ExplosionPresets.For(blast.Type); }
        catch (ArgumentOutOfRangeException) { return; }   // not drawn either
        float age = Math.Max(0f, (_frameTimeMs - blast.ReceivedLocalMs) / 1000f);
        var at = PoseConverter.ToXna(blast.Position + blast.Velocity * age) - eye;
        // Fireballs start up to half a radius out (ExplosionSampler.OffsetFor) and are a radius large;
        // the volumetric tiers stay inside that.
        into.AddSprite(at, preset.RadiusExplosion * 1.6f);
        // The ring grows to its full size in one second, in the exploding object's plane, on every tier (BB2, BB3).
        if (age <= 1f && preset.HasShockWave && ShockRing.Quad(blast, at,
                preset.RadiusShockWave * MathF.Min(1f, age + 0.05f), Color.White, view) is { } ring)
            into.AddQuad(at, ring.AxisA, ring.AxisB);
    }

    /// <summary>Everything the HUD draws: its marks at this frame's places, its fixed blocks at the places both
    /// skins give them, and the text it measured in the frame before.</summary>
    private void ProtectHud(CockpitFootprints into, int width, int height)
    {
        foreach (var contact in _drawRadarContacts)
        {
            float bracket = contact.ScreenRadius is { } radius
                ? RadarBracketRenderer.BracketRadius(radius, contact.DistanceToEdge ?? float.PositiveInfinity)
                : RadarBracketRenderer.FallbackBracketRadius;
            into.AddCircle(new Vector2(contact.Position.X, contact.Position.Y), bracket * 1.4143f + 22f);
        }
        foreach (var tag in _drawShipTags) into.AddCircle(new Vector2(tag.Point.X, tag.Point.Y - 22f), 18f);
        if (_targetSelectionBracket is { } target)
            into.AddCircle(target.Center, MathF.Max(target.ScreenRadius ?? 0f, LockBracketStyle.BaseHalfSize) * 1.6f + 12f);
        if (_lockBracket is { } locked)
            into.AddCircle(locked.Center, (MathF.Max(MathF.Min(locked.ScreenRadius ?? 0f, 120f), LockBracketStyle.BaseHalfSize) + 40f) * 1.4143f);
        if (_leadIndicator is { } lead)
        {
            into.AddCircle(lead.LeadCenter, 34f);
            into.AddCircle(lead.TargetCenter, 34f);
        }
        if (_velocityMarker is { } velocity) into.AddCircle(velocity, 30f);
        if (_chaseAim is { } aim) into.AddCircle(aim, 30f);
        for (int i = 0; i < _lastBaseHud.Count; i++)
        {
            if (_lastBaseHud[i].Bracket is { } bracket)
                into.AddCircle(bracket.Center, MathF.Max(bracket.ScreenRadius ?? 0f, LockBracketStyle.BaseHalfSize) * 1.6f + 12f);
            // HudRenderer draws these bearing arrows at 190 + 110 i from the right, 330 from the foot.
            if (_lastBaseHud[i].Bearing is not null) into.AddCircle(new Vector2(width - 190 - i * 110, height - 320), 40f);
        }
        if (_targetBearingScreenDir is not null) into.AddCircle(new Vector2(width - 96, height - 46), 40f);

        _cockpitZonesFrom = into.Count;
        CockpitHudZones.Protect(into, width, height);
        _cockpitZonesTo = into.Count;
        if (_skirmish is not null) into.AddBox(new Rectangle(0, 0, width, 34));

        // The port's own two lines at the foot, which no layout knows (DrawFlightPartsHud, DrawCargoHud).
        ProtectFootLine(into, _frameHud.Info.Parts, height - FlightPartsLineFromFoot);
        ProtectFootLine(into, _frameHud.Info.Cargo, height - CargoLineFromFoot);

        ProtectSlidingPanes(into, width, height);

        // The player's own HUD settings decide sizes and what is shown, so the rest comes from the HUD
        // itself. A contact's label may have moved since: hence the wider margin around text.
        var layout = CockpitHudLayout()!;
        foreach (var text in layout.PlacedText) into.AddBox(text.Bounds, 16f);
        foreach (var zone in layout.ClaimedZones) into.AddBox(zone, 10f);
        if ((ActiveHud.Id == HudSkinIds.Modern ? _modernHudRenderer : _hudRenderer).RollGauge is { } roll) into.AddBox(roll, 10f);
        CaptionHud?.ProtectCaptions(into);
    }

    /// <summary>Four panes come up from under the view and go back there (<see cref="PaneSlideTracker"/>), over
    /// the console. While one is on its way, all it can pass belongs to it: from its resting place down.</summary>
    private void ProtectSlidingPanes(CockpitFootprints into, int width, int height)
    {
        void Down(float left, float top, float across) =>
            into.AddBox(new Vector2(left, top), new Vector2(left + across, height), 12f);
        // The chat's own box, in every state it is drawn in; the widest is 266 and it drifts 20 sideways.
        if (_paneSlides.Progress(SlidingPane.ChatComposition, _nowSeconds) > 0f)
            Down(width / 2f + ComposePaneLayout.OffLeftFromCentre, ComposePaneLayout.Top(height, 23, 1f), 290f);
        // The command bar still goes down after the player is back in the cockpit.
        if (_paneSlides.Progress(SlidingPane.CommandPane, _nowSeconds) > 0f)
            Down(CommandBarLayout.Left(width, 1f), CommandBarLayout.Top(height, 1f), CommandBarLayout.PanelWidth);
        if (_paneSlides.Progress(SlidingPane.TargetPane, _nowSeconds) is > 0f and < 1f)
        {
            // In a small window its labels keep their size and reach out of the pane on both sides.
            var pane = TargetPaneLayout.ReserveRect(width, height, null);
            Down(pane.X - 80f, pane.Y, pane.Width + 160f);
        }
        if (_frameHud.Info is { Inventory: { } inventory, InventorySlide: > 0f and < 1f })
        {
            var pane = InventoryPaneLayout.ReserveRect(inventory.Rows.Count, width, height);
            Down(pane.X, pane.Y, pane.Width);
        }
    }

    private void ProtectFootLine(CockpitFootprints into, string? text, float y)
    {
        if (text is not { Length: > 0 }) return;
        var size = _hudSmall.MeasureString(text);
        into.AddBox(new Vector2(14f, y - 4f), new Vector2(26f + size.X, y + 4f + size.Y), 10f);
    }
}
