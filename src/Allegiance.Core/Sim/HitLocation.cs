using Allegiance.Core.Collision;

namespace Allegiance.Core.Sim;

/// <summary>MA043 — what a hit touched, as far as the simulation knows.</summary>
public enum HitPlace : byte
{
    /// <summary>No contact at all: a minefield, the sector edge, crowding, a scripted hit, or a
    /// round that reached a pod through the ship it just left.</summary>
    None,
    /// <summary>A convex part of the ship's collision hull.</summary>
    Part,
    /// <summary>A shield that was up when the hit landed. Never carries a part, also when the hit
    /// breaks the shield and the rest reaches the hull.</summary>
    Shield,
    /// <summary>Area damage: it has a centre, not a contact point.</summary>
    Blast,
    /// <summary>The bounding sphere of a ship that has no collision hull file.</summary>
    Whole,
}

/// <summary>The contact the collision pass found, held between the pass and the damage call.</summary>
internal readonly record struct HitContact(bool Touched, int Part, Vector3 Point, string? Against);

/// <summary>One hit on one ship. <paramref name="Victim"/> and <paramref name="Attacker"/> are live
/// objects: read what you need during the call, a kill may replace the hull right after it.</summary>
/// <param name="Part">Index of the convex part in file order, or -1.</param>
/// <param name="Point">Contact point in the ship's own frame, only with <see cref="HitPlace.Part"/>
/// and <see cref="HitPlace.Whole"/>.</param>
/// <param name="Against">For a collision: ship, asteroid or station.</param>
/// <param name="Damage">Incoming damage after the attacker's bonuses, before shield and armour.</param>
/// <param name="ShieldDamage">Shield points this hit took.</param>
/// <param name="HullDamage">Hull points this hit took.</param>
public readonly record struct HitLocation(Ship Victim, Model? Attacker, double Time, HitSource Source, HitPlace Place,
    int Part, Vector3? Point, string? Against, float Damage, float ShieldDamage, float HullDamage, bool Killed);

/// <summary>
/// MA043 — the developer hit log of one mission. Observation only: nothing here feeds back into
/// damage, random numbers, order or the wire. <c>Mission.HitLocations</c> is null unless the server
/// option <c>hitLocationLog</c> is set, and every call site is then a single null test.
/// </summary>
public sealed class HitLocationRecorder(Action<HitLocation> sink)
{
    internal HitContacts Contacts { get; } = new();

    internal void Record(Ship ship, Model? attacker, double now, HitSource source, HitContact contact, bool shieldUp,
        float damage, float shieldDamage, float hullDamage, bool killed)
    {
        HitPlace place = source.Kind == HitKind.Blast ? HitPlace.Blast
            : !contact.Touched ? HitPlace.None
            : shieldUp ? HitPlace.Shield
            : contact.Part >= HitShape.ConvexHullMin ? HitPlace.Part : HitPlace.Whole;
        bool located = place is HitPlace.Part or HitPlace.Whole;
        sink(new(ship, attacker, now, source, place, place == HitPlace.Part ? contact.Part : -1,
            located ? contact.Point : null, contact.Against, damage, shieldDamage, hullDamage, killed));
    }
}

/// <summary>MA043 — carries the contact from the collision pass to the damage call that follows. Used by the hit log and,
/// since MA-045, by part damage.</summary>
internal sealed class HitContacts
{
    private Ship? _touched;
    private HitContact _contact;

    /// <summary>A collision pass is about to damage <paramref name="ship"/> through this contact.</summary>
    internal void Touch(Ship ship, in CollisionEvent ev, string? against)
    {
        bool isA = ReferenceEquals(ev.A.Data, ship);
        var (body, part, other, otherPart) = isA ? (ev.A, ev.HtsA, ev.B, ev.HtsB) : (ev.B, ev.HtsB, ev.A, ev.HtsA);
        // Rounds that land in the step that destroyed the ship reach the pod through the lost ship's
        // body: that part and point are not the pod's, so the hit has no place.
        if (!ReferenceEquals(body.Hull, ship.Sector?.CollisionHulls?.Resolve(ship.HullType.ModelName))) return;
        _touched = ship;
        _contact = new(true, part, HitContactPoint.InShipFrame(body, part, other, otherPart, ev.TCollision), against);
    }

    /// <summary>The contact for the damage call that starts now; empty when there was none.</summary>
    internal HitContact Take(Ship ship)
    {
        var contact = ReferenceEquals(_touched, ship) ? _contact : default;
        _touched = null;
        _contact = default;
        return contact;
    }
}
