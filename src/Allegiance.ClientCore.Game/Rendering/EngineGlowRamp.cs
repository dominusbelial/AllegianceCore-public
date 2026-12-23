using System;
using System.Collections.Generic;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>What one ship's engines show this frame: the value that feeds native's size and colour formula,
/// and whether the afterburner sets it.</summary>
public readonly record struct EngineGlowLevel(float Value, bool Booster);

/// <summary>NG4C — the displayed engine glow of every visible ship, shared by the desktop and browser
/// clients. Native applies the glow at once (<c>SetThrust</c> → <c>UpdateGlow</c>,
/// <c>effect/thinggeo.cpp:440-477</c>), which is what this returns, without keeping any state, while
/// <c>visuals.engine.glowFromThrust</c> and <c>visuals.engine.glowFade</c> are off. With either on, the value
/// moves to its target at a steady rate. Display only: nothing here reaches the ship or the wire.</summary>
/// <remarks>
/// <para><b>One ramp.</b> When the target changes, the rate is set to arrive in <see cref="ThrustSeconds"/>
/// (<see cref="FadeSeconds"/> with only the fade on), and never drops during a movement. So a reversal
/// continues from the current value, a short tap returns as quickly as it rose, and a throttle that keeps
/// moving cannot hold the glow back.</para>
/// <para><b>The booster bypasses it</b> (<c>thinggeo.cpp:449-451</c>): 1 while it fires. The ramp keeps
/// running underneath, so the glow returns to the level it would have had.</para>
/// </remarks>
public sealed class EngineGlowRamp
{
    /// <summary>Time for a change of level with <c>glowFromThrust</c> on, whether or not the fade is on too.</summary>
    public const float ThrustSeconds = 0.5f;

    /// <summary>Time for a change of level with only <c>glowFade</c> on.</summary>
    public const float FadeSeconds = 0.3f;

    private struct State
    {
        public float Value, Target, Rate;
        public long Frame;
        public short Hull;
    }

    private readonly Dictionary<short, State> _ships = new(64);
    private long _frame;
    private float _dt;
    private double _now;

    /// <summary>Ships with a remembered value.</summary>
    public int Count => _ships.Count;

    /// <summary>Forget every ship: the next frame starts at the target. Call it when the view changes.</summary>
    public void Clear() => _ships.Clear();

    /// <summary>Forget one ship whose glow is not drawn (docked, or seen from its own cockpit).</summary>
    public void Remove(short shipId) => _ships.Remove(shipId);

    /// <summary>Start a frame. Ships that were not shown in the last frame are forgotten, so one that returns,
    /// or a new ship with the same id, starts at its target. The same goes for all of them after a pause in
    /// which no frame ran (the hangar).</summary>
    public void BeginFrame(float dtSec, double now)
    {
        if (now < _now || now - _now > ThrustSeconds + Math.Max(0f, dtSec)) _ships.Clear();
        _now = now;
        _dt = dtSec > 0f ? dtSec : 0f;
        _frame++;
        foreach (var (id, ship) in _ships)          // removing while enumerating is allowed and does not allocate
            if (ship.Frame < _frame - 1) _ships.Remove(id);
    }

    /// <summary>One visible ship's glow for this frame. Call it once per ship per frame.</summary>
    public EngineGlowLevel Step(short shipId, short hullId, bool hasAfterburner, int stateM, float throttle, VisualOptions visuals)
    {
        bool fromThrust = visuals.IsOn(VisualFlags.EngineGlowFromThrustKey);
        bool booster = hasAfterburner && (stateM & ShipControlState.AfterburnerButton) != 0;
        if (!fromThrust && !visuals.IsOn(VisualFlags.EngineGlowFadeKey))
        {
            _ships.Remove(shipId);
            return new(ShipEffectRules.NozzleGlow(hasAfterburner, booster, throttle), booster);
        }

        float target = fromThrust ? ShipEffectRules.ThrustGlow(stateM, throttle) : ShipEffectRules.NozzleGlow(false, false, throttle);
        if (!float.IsFinite(target)) target = 0f;   // native: a NaN thrust is 0, thinggeo.cpp:443
        if (!_ships.TryGetValue(shipId, out var ship) || ship.Hull != hullId)
            ship = new State { Value = target, Target = target, Hull = hullId };
        else
        {
            if (target != ship.Target)
            {
                ship.Rate = MathF.Max(ship.Rate, MathF.Abs(target - ship.Value) / (fromThrust ? ThrustSeconds : FadeSeconds));
                ship.Target = target;
            }
            float move = ship.Rate * _dt, gap = target - ship.Value;
            if (MathF.Abs(gap) <= move + 1e-5f) { ship.Value = target; ship.Rate = 0f; }
            else ship.Value += MathF.CopySign(move, gap);
        }
        ship.Frame = _frame;
        _ships[shipId] = ship;
        return new(booster ? 1f : ship.Value, booster);
    }
}
