using Allegiance.Core.Collision;

namespace Allegiance.Core.Sim;

public sealed partial class Ship
{
    /// <summary>MA-045 — damaged engines and guns; null while everything works, and always without <c>modern-1</c>.</summary>
    public ShipPartDamage? PartDamage { get; private set; }

    /// <summary>What the engines still give, 0.5 to 1.</summary>
    public float EngineShare => PartDamage?.EngineShare ?? 1f;

    /// <summary>True for a gun mount that part damage has put out of action.</summary>
    public bool IsMountOffline(int mount) => PartDamage is { } parts && parts.OfflineMount == mount;

    /// <summary>A direct hit took <paramref name="hullShare"/> of the hull at <paramref name="contact"/>.</summary>
    private void DamagePartAt(PartDamage rules, HitContact contact, float hullShare, double now)
    {
        // Drones keep native's retreat rules, which only know the hull (shipIGC.cpp:1740-1748, shipIGC.h:2230-2235), and a
        // pod is the way home.
        if (!contact.Touched || contact.Part < HitShape.ConvexHullMin || IsNpc || _hull.HasCapability(DataHullTypeIGC.HabmLifepod)
            || rules.PointsOf(_hull) is not { } points) return;
        uint guns = 0;
        foreach (var weapon in _weapons)
            if ((uint)weapon.MountId < 32) guns |= 1u << weapon.MountId;
        var part = points.At(contact.Point, guns, out int mount);
        if (part == HullPart.None) return;
        PartDamage ??= new(_hull.Hardpoints.Length);
        if (part == HullPart.Engine) PartDamage.HitEngine(hullShare, now);
        else PartDamage.HitGun(mount, hullShare, mayFail: HasAnotherGun(mount));
        rules.Counted?.Invoke(this, part);
    }

    /// <summary>A gun the pilot fires alone is only given up for another one of that kind: turrets need a gunner.</summary>
    private bool HasAnotherGun(int mount)
    {
        bool pilotFires = _hull.Hardpoints[mount].Fixed;
        foreach (var weapon in _weapons)
            if (weapon.MountId != mount && (!pilotFires || (uint)weapon.MountId < (uint)_hull.Hardpoints.Length && _hull.Hardpoints[weapon.MountId].Fixed))
                return true;
        return false;
    }

    private void RepairParts(float hullShare)
    {
        PartDamage?.Repair(hullShare);
        if (PartDamage?.IsWhole == true) PartDamage = null;
    }
}
