using System;
using System.Collections.Generic;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>BP1 — native's booster exhaust (<c>visuals.booster.look</c> = <c>classic</c>), exact: <c>AddThrustParticles</c>
/// (<c>effect/thinggeo.cpp:758-917</c>) at every "smoke" and "rocket" frame, in native's own rolling buffer
/// (<c>effect/particlegeo.cpp:266-337</c>). A hull with neither frame emits nothing. Unlike <see cref="ShipEngineTrailParticles"/>
/// nothing is scaled to the hull: native's size is 4 units on a scout and on a cruiser.</summary>
public sealed class BoosterClassicParticles
{
    /// <summary><c>m_sizeSmoke</c>, <c>m_fAfterburnerFireDuration</c>, <c>m_fAfterburnerSmokeDuration</c> (thinggeo.cpp:235-237).</summary>
    public const float Size = 4f, FireSeconds = 0.333f, SmokeSeconds = 2f;

    /// <summary><c>SmokeEffects</c> loads as 3 (<c>WinTrek/WinTrek.cpp:3293,5024-5033</c>): particles per frame at most.</summary>
    public const int ShowSmoke = 3;

    /// <summary><c>PARTICLE_BUFFER_SIZE * GetShowSmoke()</c> (particlegeo.cpp:266,314). When it is full the oldest particle goes.</summary>
    public const int Capacity = 256 * ShowSmoke;

    public enum Kind : byte { Booster, Fire, Smoke }

    public struct Particle
    {
        public SimVec Position, Velocity;
        public float Size, Age, Duration, Angle;
        public Kind Kind;
    }

    private readonly Particle[] _buffer = new Particle[Capacity];
    private int _next, _used;

    public void Reset() { _next = _used = 0; Array.Clear(_buffer); }

    public int ActiveCount { get { int n = 0; for (int i = 0; i < _used; i++) if (Alive(_buffer[i])) n++; return n; } }

    /// <summary>The buffer in its own order; skip what is not <see cref="Alive"/>.</summary>
    public ReadOnlySpan<Particle> Particles => _buffer.AsSpan(0, _used);

    /// <summary>Native draws a particle up to and including its last moment (particlegeo.cpp:383).</summary>
    public static bool Alive(in Particle p) => p.Duration > 0f && p.Age <= p.Duration;

    public void Update(float dt)
    {
        for (int i = 0; i < _used; i++) _buffer[i].Age += dt;
    }

    /// <summary>Particles per frame of the model in one picture (thinggeo.cpp:763-775).</summary>
    public static int PerFrame(float speed, float dt, float power)
        => Math.Clamp((int)(2f * (speed * dt) / (Size * power)), 1, ShowSmoke);

    /// <summary>One picture of one ship. <paramref name="ship"/> holds its place now; native starts from the place of the last
    /// picture (thinggeo.cpp:870-873). <paramref name="frames"/> null, a stand-in hull, emits nothing.</summary>
    public void Emit(in EngineTrailShip ship, IReadOnlyList<MdlFrame>? frames, float modelScale, float dt, ITrailRandom random)
    {
        float power = ship.ThrustPower;
        if (frames is null || !(power > 0f) || !(dt > 0f)) return;
        int perFrame = PerFrame(ship.Velocity.Length(), dt, power);
        float between = dt / perFrame;
        var thrust = ship.Orientation.GetBackward();      // WinTrek/WinTrek.cpp:8002
        var last = ship.Position - ship.Velocity * dt;
        for (int f = 0; f < frames.Count; f++)
        {
            var kind = ShipExhaust.KindOf(frames[f].Name);
            if (kind == ExhaustFrameKind.None) continue;
            var p = frames[f].Position;
            var origin = last + NativeFrameAnchors.WorldOffset(new SimVec(p[0], p[1], p[2]), modelScale, ship.Orientation);
            for (int i = 0; i < perFrame; i++)
            {
                float size = Size * random.Range(0.875f, 1.125f), effect = size * power;
                if (kind == ExhaustFrameKind.Rocket)
                {
                    float at = between * (i + random.Range(0f, 1f));
                    // ComputeFireParticleParameters (thinggeo.cpp:537-579): it still ends where a straight flight would.
                    var fire = thrust * (random.Range(9f, 12f) * effect);
                    var start = origin + fire * at;
                    var from = start + random.Direction() * (0.2f * effect);
                    Add(Kind.Fire, from, (start + fire * FireSeconds - from) * (1f / FireSeconds) + ship.Velocity, size, FireSeconds, random);
                    var smoke = thrust * (random.Range(18f, 24f) * effect);
                    Add(Kind.Smoke, origin + smoke * at + random.Direction() * (0.1f * effect), smoke + ship.Velocity, size, SmokeSeconds, random);
                    continue;
                }
                // thinggeo.cpp:876-909: every axis of the velocity is spread by up to the size itself.
                var spread = new SimVec(random.Range(-effect, effect), random.Range(-effect, effect), random.Range(-effect, effect));
                float since = between * (i + random.Range(0f, 1f));
                var push = thrust * (random.Range(12f, 15f) * effect);
                Add(Kind.Booster, origin + push * since + random.Direction() * (0.1f * effect), push + ship.Velocity + spread, size, SmokeSeconds, random);
            }
        }
    }

    private void Add(Kind kind, SimVec position, SimVec velocity, float size, float seconds, ITrailRandom random)
    {
        _buffer[_next] = new Particle { Kind = kind, Position = position, Velocity = velocity, Size = size, Duration = seconds, Angle = random.Range(0f, MathHelper.TwoPi) };
        _next = (_next + 1) % Capacity;
        _used = Math.Max(_used, _next == 0 ? Capacity : _next);
    }

    /// <summary>The decals of one kind, relative to the camera. Half a decal's side is native's size: its corners lie that far
    /// along each axis (<c>engine/context.cpp:211-224</c>).</summary>
    public void Gather(Kind kind, Vector3 eye, List<ParticleBillboard> into)
    {
        into.Clear();
        for (int i = 0; i < _used; i++)
        {
            ref readonly var p = ref _buffer[i];
            if (p.Kind != kind || !Alive(p)) continue;
            var at = p.Position + p.Velocity * p.Age;
            float left = (p.Duration - p.Age) / p.Duration;
            var centre = new Vector3(at.X, at.Y, at.Z) - eye;
            if (kind == Kind.Fire)
            {
                var f = NativeParticleCurves.ComputeFire(1f - left);
                into.Add(new(centre, p.Size * f.SizeScale, new Color(f.R, f.G, f.B, f.A), p.Angle));
            }
            else
            {
                var (r, g, b, a) = kind == Kind.Booster ? NativeParticleCurves.BoosterColor(1f - left) : NativeParticleCurves.SmokeColor(left);
                float scale = kind == Kind.Booster ? NativeParticleCurves.BoosterSizeScale(1f - left) : NativeParticleCurves.SmokeSizeScale(left);
                into.Add(new(centre, p.Size * scale, new Color(r, g, b, a), p.Angle));
            }
        }
    }
}
