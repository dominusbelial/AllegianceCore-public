using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>FX3 — the looks of shield hits (<c>visuals.shieldHits.look</c>) and of the mining beam (<c>visuals.miningBeam.look</c>):
/// their keys, and drawing them in place of the classic ones. Which hits and which beams there are is decided before
/// (<c>Game1.Rendering.cs</c>, <c>Game1.MiningBolt.cs</c>) and is the same for every look.</summary>
public sealed partial class Game1
{
    private ShieldHitRenderer? _shieldHitRenderer;
    private bool _shieldHitTried, _shieldHitsKeyHeld, _miningBeamKeyHeld;
    private MiningBeamRenderer? _miningBeamRenderer;
    private short? _miningBeamSector;
    private readonly List<MiningBeam> _drawMiningBeams = new(MiningBoltRenderer.MaxBolts);

    internal static string ShieldHitLookName(ShieldHitLook look) => look switch
        { ShieldHitLook.Cells => "A, cells", ShieldHitLook.Threads => "B, ripples", _ => "Classic" };

    internal static string MiningBeamLookName(MiningBeamLook look) => look switch
        { MiningBeamLook.Arc => "A, blue arc", MiningBeamLook.Drill => "B, golden drill", _ => "Classic" };

    private void UpdateEffectLookInput(KeyboardState keys, bool focused)
    {
        if (LookKeyPressed(keys, focused, InputActionCatalog.CycleShieldHitsLook, ref _shieldHitsKeyHeld))
        {
            StepVisualChoice(VisualFlags.Find(VisualFlags.ShieldHitsLookKey)!);
            LookNotice("SHIELD HITS: " + ShieldHitLookName(EffectLooks.ShieldHits(_visuals)));
        }
        if (LookKeyPressed(keys, focused, InputActionCatalog.CycleMiningBeamLook, ref _miningBeamKeyHeld))
        {
            StepVisualChoice(VisualFlags.Find(VisualFlags.MiningBeamLookKey)!);
            LookNotice("MINING BEAM: " + MiningBeamLookName(EffectLooks.MiningBeam(_visuals)));
        }
    }

    private bool LookKeyPressed(KeyboardState keys, bool focused, string action, ref bool held)
    {
        var map = KeyBindingStore.Instance.Map;
        bool down = map.IsDown(keys, action), pressed = down && !held && !AppearanceKeyBlocked(map, keys, action, focused);
        held = down;
        return pressed;
    }

    private void LookNotice(string text)
    {
        _hudSkinNotice = text;
        _hudSkinNoticeUntil = _nowSeconds + 2;
    }

    /// <summary>NG2's rule, without a new delegate in the frames that have no flare.</summary>
    private void FollowShieldFlares(short me)
    {
        if (_shieldFlareParticles.ActiveCount == 0) return;
        _followMe = me;
        _shieldFlareParticles.Follow(_drawnHullOfFlare ??= id => DrawnHull(id, _followMe));
    }
    private short _followMe;
    private Func<short, (Allegiance.Core.Collision.Vector3 Center, Allegiance.Core.Sim.Orientation Orientation, short HullId)?>? _drawnHullOfFlare;

    /// <summary>Draws this frame's hits in a new look. False: draw classic. That is also the answer at the Low effects setting and
    /// when the shader cannot be loaded.</summary>
    private bool DrawShieldHitLook(short me, Vector3 cameraEye, Matrix view, Matrix projection)
    {
        var look = EffectLooks.ShieldHits(_visuals);
        if (look == ShieldHitLook.Classic || _upscaling.Effects == EffectsDetail.Low) return false;
        if (!_shieldHitTried)
        {
            _shieldHitTried = true;
            if (_shaders?.Load(ShieldHitRenderer.ShaderPath) is { } effect) _shieldHitRenderer = new ShieldHitRenderer(effect);
        }
        if (_shieldHitRenderer is null) return false;
        _shieldHitRenderer.Draw(look, _drawShieldFlares, me, cameraEye, view, projection, _softContext);
        return true;
    }

    /// <summary>Draws the beams of <see cref="_drawMiningBolts"/> in a new look. False: draw classic.</summary>
    private bool DrawMiningBeamLook(Vector3 cameraEye, Matrix view, Matrix projection)
    {
        _drawMiningBeams.Clear();
        var look = EffectLooks.MiningBeam(_visuals);
        if (look == MiningBeamLook.Classic)
        {
            _flightEffects.MiningBeams.Reset();
            return false;
        }
        // Places in one sector mean nothing in the next: no dust travels through an aleph with the camera.
        if (_miningBeamSector != _frame.Identity.Sector) _flightEffects.MiningBeams.Reset();
        _miningBeamSector = _frame.Identity.Sector;
        foreach (var bolt in _drawMiningBolts)
        {
            var (nose, end, normal, radius) = MeetRock(bolt);
            _flightEffects.MiningBeams.Report(bolt.ShipId, nose, end, normal, radius, _gameSeconds);
        }
        _flightEffects.MiningBeams.Gather(_gameSeconds, cameraEye, _drawMiningBeams);
        (_miningBeamRenderer ??= new MiningBeamRenderer(GraphicsDevice)).Draw(look, _drawMiningBeams, _gameSeconds, view, projection, _upscaling.Effects);
        return true;
    }

    /// <summary>Where a native bolt leaves the drawn hull, and where its line first enters a drawn rock before native's tip
    /// (<c>trekigc.cpp:2274-2277</c>). Without such a place the normal is zero and the end is the tip.</summary>
    private (Vector3 Nose, Vector3 End, Vector3 Normal, float ShipRadius) MeetRock(in MiningBoltView bolt)
    {
        Vector3 start = PoseConverter.ToXna(bolt.Nose), tip = PoseConverter.ToXna(bolt.Tip);
        float length = Vector3.Distance(start, tip);
        if (length < 0.01f) return (start, tip, default, 0f);
        var along = (tip - start) / length;
        // Native's r is half the ship's radius; the bolt is 100 + r long and starts r ahead of the middle.
        float ahead = MathF.Max(0f, length - MiningBoltGeometry.AheadUnits), radius = 2f * ahead;
        var middle = start - along * ahead;
        float whole = length + ahead, nose = ahead;
        if (_nativeShipRefById.TryGetValue(bolt.ShipId, out var art) && art?.ModelStem is { } stem
            && (!_meshyPackAvailable || ShipsNativeFor(bolt.ShipId))
            && _nativeShipRenderer.NoseOf(stem, art.Look) * art.NativeScale is > 0f and var measured) nose = MathF.Min(measured, whole);
        // From the ship's middle, so that a nose already inside the rock still finds the side it came in by.
        float at = whole;
        var normal = Vector3.Zero;
        foreach (var rock in _drawRooks)
        {
            var place = PoseConverter.ToXna(rock.Pos);
            var to = place - middle;
            float nearest = Math.Clamp(Vector3.Dot(to, along), 0f, whole);
            if ((to - along * nearest).LengthSquared() > rock.Radius * rock.Radius) continue;
            if (!_asteroidsNative || _nativeAsteroidRenderer.SurfaceOf(rock.ModelStem, rock.Detail) is not { } surface) continue;
            // The transform the rock is drawn with (NativeAsteroidRenderer.Draw), without the move.
            var turn = NativeAsteroidResolver.NoseFlip * PoseConverter.ToXnaRotation(rock.Ori)
                * Matrix.CreateFromAxisAngle(new Vector3(rock.Spin.Axis.X, rock.Spin.Axis.Y, rock.Spin.Axis.Z), rock.Spin.Angle);
            float scale = NativeAsteroidResolver.ScaleForRadius(rock.Radius, _nativeAsteroidRenderer.MeshRadius(rock.ModelStem));
            if (surface.Enter(turn, scale, place, middle, along, at, out float found, out var facing)) (at, normal) = (found, facing);
        }
        return (middle + along * nose, middle + along * MathF.Max(at, nose), normal, radius);
    }

    /// <summary>What a beam leaves around its place on the rock, for the cockpit's cabin, which gives way to it.</summary>
    private void ProtectMiningBeams(CockpitFootprints into)
    {
        foreach (var beam in _drawMiningBeams)
            if (beam.Normal != Vector3.Zero) into.AddSphere(beam.Cut, MiningBeamShape.LineUnits(beam.ShipRadius) * 22f);
    }
}
