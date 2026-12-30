using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>BP1 — the desktop side of <c>visuals.booster.look</c>. <c>standard</c> runs none of it. Which ships have an exhaust is
/// decided before this, by the same gather as in <c>standard</c>: a ship this client may see and draws, and the own ship only from
/// outside (<c>UpdateEngineTrail</c>). That is native's rule too: a ship that the player's ship cannot see gets no thrust
/// (<c>WinTrek/WinTrek.cpp:7974,7996-8017</c>), and a cloaked ship that can be seen keeps its whole exhaust.</summary>
public sealed partial class Game1
{
    private BoosterPlumeRenderer? _boosterPlumeRenderer;
    private ParticleBillboardBatcher? _boosterDecals;
    private readonly List<ParticleBillboard> _drawBoosterDecals = [];
    private bool _boosterPlumesTried;

    /// <summary>The look that can be drawn here. Without the shader, and on Android where nobody has measured it, A and B are
    /// today's picture.</summary>
    private BoosterLook ActiveBoosterLook()
    {
        var look = BoosterShape.Of(_visuals);
        if (look is not (BoosterLook.Jet or BoosterLook.Blaze)) return look;
        if (OperatingSystem.IsAndroid()) return BoosterLook.Standard;
        if (!_boosterPlumesTried)
        {
            _boosterPlumesTried = true;
            if (_shaders?.Load(BoosterPlumeRenderer.ShaderPath) is { } effect) _boosterPlumeRenderer = new BoosterPlumeRenderer(effect);
        }
        return _boosterPlumeRenderer is null ? BoosterLook.Standard : look;
    }

    /// <summary>Emits and draws this frame's booster exhaust in place of the P358 trail. False: <c>standard</c>, draw that.</summary>
    private bool DrawBoosterLook(Vector3 cameraEye, Matrix view, Matrix proj, float dt, short me)
    {
        var look = ActiveBoosterLook();
        if (look == BoosterLook.Standard) return false;
        _engineTrail.Reset();   // left over from before the change of look
        if (look == BoosterLook.Classic) DrawClassicBoosters(cameraEye, view, proj, dt);
        else DrawBoosterPlumes(look, cameraEye, view, proj, dt, me);
        return true;
    }

    private EngineTrailShip BoosterShipOf(short id, in EngineTrailEmitter e)
        => new(id, e.Position, e.Velocity, e.Orientation, e.Radius, _shipThrustPower.GetValueOrDefault(id));

    private void DrawClassicBoosters(Vector3 cameraEye, Matrix view, Matrix proj, float dt)
    {
        var pool = _flightEffects.BoosterClassic;
        if (!VrRepeatPass) foreach (var kv in _engineTrailEmitters)
        {
            var (frames, scale) = NativeShipFramesFor(kv.Key);
            pool.Emit(BoosterShipOf(kv.Key, kv.Value), frames, scale, dt, _trailRandom);
        }
        _boosterDecals ??= new ParticleBillboardBatcher(GraphicsDevice);
        Decals(BoosterClassicParticles.Kind.Booster, NativeEffectTextures.BoosterStem);
        Decals(BoosterClassicParticles.Kind.Smoke, NativeEffectTextures.SmokeStem);
        Decals(BoosterClassicParticles.Kind.Fire, NativeEffectTextures.FireStem);

        void Decals(BoosterClassicParticles.Kind kind, string stem)
        {
            pool.Gather(kind, cameraEye, _drawBoosterDecals);
            if (_drawBoosterDecals.Count > 0)
                _boosterDecals.Draw(_drawBoosterDecals, _nativeEffects.TextureFor(stem) ?? _nativeEffects.SoftFallback, view, proj);
        }
    }

    private void DrawBoosterPlumes(BoosterLook look, Vector3 cameraEye, Matrix view, Matrix proj, float dt, short me)
    {
        var plumes = _flightEffects.BoosterPlumes;
        if (!VrRepeatPass)
        {
            plumes.Begin(look, dt);
            if (EyeInOwnShip) plumes.Drop(me);
            foreach (var kv in _engineTrailEmitters)
            {
                var (frames, scale) = NativeShipFramesFor(kv.Key);
                plumes.Add(BoostingShip.From(BoosterShipOf(kv.Key, kv.Value), scale, frames is null ? null : ExhaustPortsFor(kv.Key), kv.Key == me), cameraEye);
            }
            plumes.End(cameraEye);
        }
        _boosterPlumeRenderer!.Simple = _upscaling.Effects == EffectsDetail.Low;
        _boosterPlumeRenderer.Draw(plumes, cameraEye, view, proj, GraphicsDevice.Viewport.Height, _sectorLighting);
    }

    /// <summary>The ports of the model this ship is drawn with now, classic or remodelled.</summary>
    private IReadOnlyList<ExhaustPort>? ExhaustPortsFor(short id)
    {
        if (!_nativeShipRefById.TryGetValue(id, out var nref) || nref?.ModelStem is not { } stem) return null;
        return _visuals.IsOn(VisualFlags.EngineHalfSphereKey) ? _nativeShipRenderer.SeatedExhaustsFor(stem, nref.Look) : _nativeShipRenderer.ExhaustsFor(stem, nref.Look);
    }

    /// <summary>The power of the player's booster: their own simulation's, else the server's byte (recordings, gunners).</summary>
    private float OwnBoosterPower(Allegiance.Core.Wire.ServerShipUpdate up) =>
        HudFormat.AfterburnerPower(_ownShipPrediction && _ownSim.HaveHull && !Rewatching, _ownSim.Power, up.Power);
}
