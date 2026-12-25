using System;
using System.Collections.Generic;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One boosting ship for looks A and B, at the place where its hull is drawn.</summary>
/// <param name="Ports">The drawn model's ports (<see cref="ShipExhaust"/>); null or empty: today's point behind the hull's centre.</param>
/// <param name="Own">The ship this player flies, seen from outside.</param>
public readonly record struct BoostingShip(short Id, Vector3 Position, Vector3 Velocity, Vector3 Right, Vector3 Up, Vector3 Back,
    float Radius, float Power, float ModelScale, IReadOnlyList<ExhaustPort>? Ports, bool Own)
{
    public static BoostingShip From(in EngineTrailShip ship, float modelScale, IReadOnlyList<ExhaustPort>? ports, bool own)
        => new(ship.Id, PoseConverter.ToXna(ship.Position), PoseConverter.ToXna(ship.Velocity), PoseConverter.ToXna(ship.Orientation.GetRight()),
            PoseConverter.ToXna(ship.Orientation.GetUp()), PoseConverter.ToXna(ship.Orientation.GetBackward()),
            ship.Radius > 0f ? ship.Radius : 1f, ship.ThrustPower, modelScale, ports is { Count: > 0 } ? ports : null, own);
}

/// <summary>BP1 — the memory behind looks A and B: where each boosting ship was when it threw out each puff. A puff keeps the
/// speed the ship had then, as native's particles do (<c>effect/thinggeo.cpp:582-616</c>), so the trail bends in a turn, and it is
/// thrown out on a fixed beat, whatever the frame rate, so there are no gaps at speed. Fixed arrays; nothing is allocated after
/// the start. <see cref="MaxShips"/> ships have smoke at once. When all places are taken a nearer ship takes the farthest ship's
/// place; a ship without one still has its full flame.</summary>
public sealed class BoosterPlumes
{
    public const int MaxShips = 128;

    /// <summary>Puffs of one stream.</summary>
    public const int Puffs = 30;

    public struct Puff
    {
        public Vector3 Position, Velocity, Right, Up, Back;
        public float Born, Power;
        public int Number;
    }

    public sealed class Trail
    {
        internal readonly Puff[] Ring = new Puff[Puffs + 2];
        internal int First, Length, Thrown;
        internal float NextBirth, LastSeen;
        public short Id;
        public bool InUse, Lit;
        public float LitAt, Distance;
        public BoostingShip Ship;

        public int Count => Length;

        /// <summary>0 is the oldest.</summary>
        public ref readonly Puff this[int i] => ref Ring[(First + i) % Ring.Length];

        internal void Clear() { First = Length = 0; }

        internal ref Puff Push()
        {
            if (Length == Ring.Length) { First = (First + 1) % Ring.Length; Length--; }
            return ref Ring[(First + Length++) % Ring.Length];
        }
    }

    private readonly Trail[] _trails = new Trail[MaxShips];
    private float _now, _dt;

    public BoosterPlumes() { for (int i = 0; i < _trails.Length; i++) _trails[i] = new Trail(); }

    /// <summary>This frame's boosting ships, in the order they came.</summary>
    public List<BoostingShip> Ships { get; } = new(256);
    public BoosterLook Look { get; private set; } = BoosterLook.Jet;
    public float Now => _now;
    public ReadOnlySpan<Trail> Trails => _trails;
    public int TrailCount { get { int n = 0; foreach (var t in _trails) if (t.InUse) n++; return n; } }

    public void Reset()
    {
        foreach (var t in _trails) { t.InUse = t.Lit = false; t.Clear(); }
        Ships.Clear();
        _now = 0f;
    }

    /// <summary>Starts a frame. A change of look forgets the old look's smoke.</summary>
    public void Begin(BoosterLook look, float dt)
    {
        if (look != Look) { Reset(); Look = look; }
        // The clock stays small, so that it stays exact; nothing lives longer than two seconds.
        if (_now > 600f) Rewind();
        _dt = MathF.Max(dt, 0f);
        _now += _dt;
        Ships.Clear();
    }

    private void Rewind()
    {
        foreach (var t in _trails)
        {
            t.LitAt -= _now; t.LastSeen -= _now; t.NextBirth -= _now;
            for (int i = 0; i < t.Ring.Length; i++) t.Ring[i].Born -= _now;
        }
        _now = 0f;
    }

    /// <summary>Forgets one ship at once: the own ship's smoke must not hang in the view when the camera moves into the cockpit.</summary>
    public void Drop(short id) { if (Find(id) is { } t) { t.InUse = t.Lit = false; t.Clear(); } }

    /// <summary>Adds one boosting ship of this frame.</summary>
    public void Add(in BoostingShip ship, Vector3 eye)
    {
        if (!(ship.Power > 0f)) return;
        Ships.Add(ship);
        float distance = Vector3.Distance(ship.Position, eye);
        var trail = Find(ship.Id) ?? Free(distance);
        if (trail is null) return;
        bool known = trail.InUse && trail.Id == ship.Id;
        // A ship that jumped, for example through an aleph, must not draw a line across the sector.
        bool jumped = known && Vector3.Distance(ship.Position, trail.Ship.Position + ship.Velocity * (_now - trail.LastSeen)) > MathF.Max(3f * ship.Radius, 60f);
        if (!known || jumped) { trail.Clear(); trail.Thrown = ship.Id * 131; trail.Lit = false; }
        float beat = BoosterShape.SmokeSeconds(Look) / Puffs;
        if (!trail.Lit) { trail.LitAt = _now - _dt * 0.5f; trail.NextBirth = _now; }
        var before = trail.Lit ? trail.Ship : ship;
        float span = _now - trail.LastSeen;
        // After a long pause only what is still alive.
        if (trail.NextBirth < _now - beat * Puffs) trail.NextBirth = _now - beat * Puffs;
        while (trail.NextBirth <= _now)
        {
            float k = trail.Lit && span > 1e-6f ? Math.Clamp((trail.NextBirth - trail.LastSeen) / span, 0f, 1f) : 1f;
            trail.Push() = new Puff
            {
                Position = Vector3.Lerp(before.Position, ship.Position, k), Velocity = Vector3.Lerp(before.Velocity, ship.Velocity, k),
                Right = Vector3.Lerp(before.Right, ship.Right, k), Up = Vector3.Lerp(before.Up, ship.Up, k), Back = Vector3.Lerp(before.Back, ship.Back, k),
                Power = MathHelper.Lerp(before.Power, ship.Power, k), Born = trail.NextBirth, Number = trail.Thrown++,
            };
            trail.NextBirth += beat;
        }
        trail.InUse = trail.Lit = true;
        trail.Id = ship.Id; trail.Ship = ship; trail.LastSeen = _now; trail.Distance = distance;
    }

    /// <summary>Ends a frame: a ship that no longer boosts, or is no longer seen, throws out nothing more; what it threw out
    /// lives on, as native's particles do.</summary>
    public void End(Vector3 eye)
    {
        float life = BoosterShape.SmokeSeconds(Look);
        foreach (var t in _trails)
        {
            if (!t.InUse) continue;
            while (t.Length > 0 && _now - t[0].Born >= life) { t.First = (t.First + 1) % t.Ring.Length; t.Length--; }
            if (t.LastSeen == _now) continue;
            t.Lit = false;
            if (t.Length == 0) t.InUse = false;
            else t.Distance = Vector3.Distance(t[t.Length - 1].Position, eye);
        }
    }

    /// <summary>How long this ship's booster has been burning; long for a ship without a place.</summary>
    public float SecondsLit(short id) => Find(id) is { Lit: true } t ? _now - t.LitAt : 99f;

    /// <summary>Where gas that left this many seconds ago is now, against the straight line behind the ship: the bend of a
    /// flame in a turn, at its tip.</summary>
    public Vector3 Bend(short id, float seconds, float length)
    {
        if (Find(id) is not { Lit: true, Length: > 1 } t) return Vector3.Zero;
        ref readonly var ship = ref t.Ship;
        // The youngest puff that is at least that old, and what is missing when the trail is younger.
        int i = t.Length - 1;
        while (i > 0 && _now - t[i].Born < seconds) i--;
        ref readonly var old = ref t[i];
        float age = _now - old.Born;
        if (age < 1e-3f) return Vector3.Zero;
        float along = length * age / seconds;
        var off = old.Position + old.Velocity * age + old.Back * along - ship.Position - ship.Back * along;
        off -= ship.Back * Vector3.Dot(off, ship.Back);
        off *= seconds * seconds / (age * age);
        float most = 0.35f * length, size = off.Length();
        return size > most ? off * (most / size) : off;
    }

    private Trail? Find(short id)
    {
        foreach (var t in _trails) if (t.InUse && t.Id == id) return t;
        return null;
    }

    private Trail? Free(float distance)
    {
        Trail? farthest = null;
        foreach (var t in _trails)
        {
            if (!t.InUse) return t;
            if (farthest is null || t.Distance > farthest.Distance) farthest = t;
        }
        // Clearly nearer, or two ships at the same distance would take the place from each other all the time.
        return farthest!.Distance > distance * 1.15f ? farthest : null;
    }
}
