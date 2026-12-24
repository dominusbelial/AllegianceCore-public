namespace Allegiance.Core.Collision;

/// <summary>What a hit that reached the hull landed near.</summary>
public enum HullPart : byte { None, Engine, Gun }

/// <summary>
/// MA-045 — where a hull type has its engines and guns, in the ship's own frame (x right, y up, the nose is -z) and in
/// world units, so a contact point (<see cref="HitContactPoint"/>) can be compared directly. Port-only: native has one
/// hull value and no parts (<c>Allegiance/src/Igc/shipIGC.cpp:1212-1335</c>).
/// <para>Guns are the weapon hardpoints of the collision file, the same points the rounds leave from
/// (<see cref="HullWeaponPositions"/>, native <c>hullTypeIGC.cpp:89-136</c>). Collision files name no engines, so those
/// come from the ship model: every frame whose name contains "thrust", where native draws the engine glow
/// (<c>Allegiance/src/effect/thinggeo.cpp:1426-1443</c>).</para>
/// </summary>
public sealed class HullPartPoints
{
    /// <summary>A hit counts for a part within this share of the ship's radius.</summary>
    public const float ZoneShare = 0.3f;

    private readonly Vector3[] _engines;
    private readonly Vector3?[] _guns;
    private readonly float _zone;

    private HullPartPoints(Vector3[] engines, Vector3?[] guns, float radius)
        => (_engines, _guns, _zone, Radius) = (engines, guns, radius * ZoneShare, radius);

    /// <summary>Half the hull's length, native's ship radius (<c>hullTypeIGC.cpp:62</c>).</summary>
    public float Radius { get; }
    public IReadOnlyList<Vector3> Engines => _engines;
    /// <summary>By hardpoint number; null where the collision file does not name the hardpoint.</summary>
    public IReadOnlyList<Vector3?> Guns => _guns;

    /// <summary>The points of one hull type, or null and the reason why this hull has no part damage.</summary>
    /// <param name="engineFrames">The "thrust" frames of the ship model in file coordinates; null without a model.</param>
    public static HullPartPoints? Create(DataHullTypeIGC hull, CvhFile? collision, IReadOnlyList<Vector3>? engineFrames, out string? problem)
    {
        problem = collision is null ? "no collision file" : engineFrames is null ? "no ship model"
            : engineFrames.Count == 0 ? "the model names no engine" : null;
        if (problem is not null) return null;

        float radius = 0.5f * hull.Length, scale = radius / collision!.Radius;
        // The model file looks the other way: native turns it by half a circle around y when drawing
        // (thinggeo.cpp:1064-1076). The collision file flips x alone, see HullLandingBay.Transform.
        var engines = engineFrames!.Select(p => new Vector3(-p.X, p.Y, -p.Z) * scale).ToArray();
        var offsets = HullWeaponPositions.Compute(hull, collision);
        var guns = new Vector3?[hull.Hardpoints.Length];
        for (int i = 0; i < guns.Length; i++)
            if (collision.Frames.Any(f => string.Equals(f.Name, hull.Hardpoints[i].FrameName, StringComparison.Ordinal))) guns[i] = offsets[i];
        if (!guns.Any(g => g is not null)) problem = "no gun mount";
        else if (Gap(engines, guns) < 2 * ZoneShare * radius) problem = "engines and guns too close together";
        return problem is null ? new(engines, guns, radius) : null;
    }

    /// <summary>The shortest distance between an engine and a gun.</summary>
    public static float Gap(IEnumerable<Vector3> engines, IEnumerable<Vector3?> guns)
        => engines.SelectMany(e => guns.Where(g => g is not null).Select(g => (g!.Value - e).Length())).DefaultIfEmpty(float.MaxValue).Min();

    /// <summary>What <paramref name="point"/> is near. The zones of engines and guns never overlap; between two guns the
    /// nearer one counts.</summary>
    /// <param name="armed">The mounts that carry a gun, one bit each; an empty mount is only hull.</param>
    public HullPart At(Vector3 point, uint armed, out int mount)
    {
        mount = -1;
        float best = _zone * _zone;
        var part = HullPart.None;
        foreach (var engine in _engines)
            if ((engine - point).LengthSquared() is var d && d <= best) (best, part) = (d, HullPart.Engine);
        for (int i = 0; i < _guns.Length; i++)
            if ((armed >> i & 1) != 0 && _guns[i] is { } gun && (gun - point).LengthSquared() is var d && d < best) (best, part, mount) = (d, HullPart.Gun, i);
        return part;
    }
}
