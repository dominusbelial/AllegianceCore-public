using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>UL2 — the end of a base in stages: small blasts on its hull while it is nearly gone and still being hit, and more of them in
/// the wreck after the main blast. For looks only: they do no damage, have no shock ring, and nothing else in the game knows of them.
/// The main blast itself, its place and its moment are the server's, and all of this is over when that blast is.</summary>
public sealed class BaseEndBlasts
{
    /// <summary>Below this share of its hull a base starts to break up.</summary>
    public const float Breaking = 0.25f;
    /// <summary>Without a new loss of hull for this long, the small blasts stop: a base that is left alone does not burn on.</summary>
    public const long QuietMs = 3000;
    private const long QuickestMs = 220, SlowestMs = 900;
    /// <summary>Follow-up blasts of a large base and of the others.</summary>
    public const int LargeCount = 14, SmallCount = 7;
    /// <summary>A base last seen this far from a station blast is the one that blew up.</summary>
    private const float SamePlace = 5f;

    /// <summary>A base as it is drawn. <paramref name="Spot"/> gives a place on its hull and the way out from there, for any number.
    /// <paramref name="Shape"/>: its model is known. Until then nothing burns on it, for that would float beside the hull.</summary>
    public readonly record struct Base(short Id, SimVec Position, float Radius, float Hull, bool Shape, Func<uint, (Vector3 At, Vector3 Out)> Spot);

    private sealed class Seen
    {
        public SimVec Position;
        public float Radius, Hull;
        public long LostAt = long.MinValue / 2, NextAt;
        public uint Count;
        public Func<uint, (Vector3 At, Vector3 Out)> Spot = null!;
    }

    private readonly Dictionary<short, Seen> _bases = [];
    private readonly HashSet<ExplosionEntity> _known = new(ReferenceEqualityComparer.Instance);
    private readonly List<ExplosionEntity> _blasts = [];

    /// <summary>All blasts made so far that are not over, those still to come included.</summary>
    public IReadOnlyList<ExplosionEntity> Blasts => _blasts;

    private long _heard = long.MinValue;

    /// <summary>The blasts that begin between the last call and now, each once: for the ear.</summary>
    public IEnumerable<ExplosionEntity> Begun(long now)
    {
        long since = Math.Max(_heard, now - 250);   // after a pause, or switched on late: not all at once
        _heard = now;
        foreach (var blast in _blasts) if (blast.ReceivedLocalMs > since && blast.ReceivedLocalMs <= now) yield return blast;
    }

    public void Reset() { _bases.Clear(); _known.Clear(); _blasts.Clear(); _heard = long.MinValue; }

    /// <summary>Once per frame and base, while it stands.</summary>
    public void Observe(in Base one, short sector, long now)
    {
        if (!(one.Hull > 0f) || !(one.Radius > 0f)) return;
        if (!_bases.TryGetValue(one.Id, out var seen)) _bases[one.Id] = seen = new() { Hull = one.Hull };
        if (one.Hull < seen.Hull) seen.LostAt = now;
        (seen.Position, seen.Radius, seen.Hull, seen.Spot) = (one.Position, one.Radius, one.Hull, one.Spot);
        if (!one.Shape || one.Hull >= Breaking || now - seen.LostAt > QuietMs || now < seen.NextAt) return;
        uint pick = Hash((uint)one.Id * 7919u + seen.Count++);
        var (at, way) = one.Spot(pick);
        Add(ExplosionType.SmallShip, at, way * 6f, sector, now);
        seen.NextAt = now + (long)MathHelper.Lerp(QuickestMs, SlowestMs, one.Hull / Breaking * (0.5f + 0.5f * Share(pick)));
    }

    /// <summary>Once per frame, with the real blasts: a new one of a base brings its follow-ups.</summary>
    public void Follow(IReadOnlyList<ExplosionEntity> real, long now)
    {
        _known.RemoveWhere(blast => now - blast.ReceivedLocalMs > 1000 * ExplosionPresets.For(blast.Type).TotalDurationSeconds);
        _blasts.RemoveAll(blast => now - blast.ReceivedLocalMs > 1000 * ExplosionPresets.For(blast.Type).TotalDurationSeconds);
        for (int i = 0; i < real.Count; i++)
        {
            var blast = real[i];
            if (blast.Type is not (ExplosionType.SmallStation or ExplosionType.LargeStation) || !_known.Add(blast)) continue;
            foreach (var (id, seen) in _bases)
                if ((seen.Position - blast.Position).LengthSquared() <= SamePlace * SamePlace) { Break(id, seen, blast); _bases.Remove(id); break; }
        }
    }

    private void Break(short id, Seen seen, ExplosionEntity main)
    {
        bool large = main.Type == ExplosionType.LargeStation;
        int count = large ? LargeCount : SmallCount;
        float end = ExplosionPresets.For(main.Type).TotalDurationSeconds;
        for (int i = 0; i < count; i++)
        {
            uint pick = Hash((uint)id * 104729u + (uint)i * 31u + 5u);
            int type = large && i % 5 == 1 ? ExplosionType.BigShip : ExplosionType.SmallShip;
            // Close together at first, then fewer. The last one ends with the main blast.
            float last = end - ExplosionPresets.For(type).TotalDurationSeconds;
            float share = (i + Share(pick)) / count, after = last * MathF.Pow(share, 1.4f);
            var (at, way) = seen.Spot(pick);
            // The piece it burns in flies away from the middle. The fast ones leave the big fireball and are seen beside it.
            var speed = way * (seen.Radius * MathHelper.Lerp(0.12f, 0.4f, Share(Hash(pick))));
            Add(type, at + speed * after, speed, main.ClusterId, main.ReceivedLocalMs + (long)(1000 * after));
        }
    }

    private void Add(int type, Vector3 at, Vector3 speed, short sector, long when) => _blasts.Add(new ExplosionEntity
    {
        Type = type, Position = new(at.X, at.Y, at.Z), Velocity = new(speed.X, speed.Y, speed.Z), ClusterId = sector, ReceivedLocalMs = when, LooksOnly = true,
    });

    private static uint Hash(uint x) => EnhancedVfx.Hash(x + 0x9E3779B9u);
    private static float Share(uint x) => (x & 0xFFFF) / 65535f;

    /// <summary>A place on the hull: where a line from a random side to the middle meets the model. Without a model, a place well inside its sphere.</summary>
    public static (Vector3 At, Vector3 Out) SpotOn(RayMesh? surface, in Matrix turn, float scale, Vector3 centre, float radius, uint pick)
    {
        Vector3 first = default;
        for (uint i = 0; i < 6; i++)
        {
            uint s = Hash(pick + i * 977u) | 1u;
            float y = 2f * EnhancedVfx.Rand01(ref s) - 1f, a = MathHelper.TwoPi * EnhancedVfx.Rand01(ref s), r = MathF.Sqrt(MathF.Max(0f, 1f - y * y));
            var way = new Vector3(r * MathF.Cos(a), y, r * MathF.Sin(a));
            if (i == 0) first = way;
            if (surface is null) break;
            // Not straight at the middle: a base with a hole there would never be met.
            var aim = centre + radius * 0.35f * new Vector3(EnhancedVfx.Rand01(ref s) - 0.5f, EnhancedVfx.Rand01(ref s) - 0.5f, EnhancedVfx.Rand01(ref s) - 0.5f);
            var from = aim + way * radius * 1.5f;
            if (surface.Enter(turn, scale, centre, from, -way, 3f * radius, out float distance, out _)) return (from - way * distance, way);
        }
        return (centre + first * radius * 0.55f, first);
    }
}
