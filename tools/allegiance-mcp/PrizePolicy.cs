using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>PZ1 — what a prize is worth to a ship, and which of several pilots takes it. Pure: no session, no clock.</summary>
internal static class PrizePolicy
{
    /// <summary>What a ship carries now. Fractions come from its own pose, parts from its own inventory.</summary>
    internal readonly record struct Pilot(DataHullTypeIGC Hull, IReadOnlyList<ExpandedPartData> Mounted, IReadOnlyList<ExpandedPartData> Cargo,
        float HullLeft = 1, float Shield = 1, float Energy = 1, float Ammo = 1, float Fuel = 1);

    internal const float LowAmmo = 0.20f, LowFuel = 0.10f;
    /// <summary>A part from the hold replaces a mounted one only when it is clearly better.</summary>
    internal const double Better = 1.2;
    private const int PacksOfAKind = 2;

    private static bool TryPart(StaticCore core, short id, out DataPartTypeIGC part) =>
        core.PartTypes.TryGetValue(id, out part) || core.TryBuildExpendableLauncher(id, out part);

    private static IEnumerable<(ExpandedPartData Entry, DataPartTypeIGC Part)> Parts(StaticCore core, IReadOnlyList<ExpandedPartData> parts)
    {
        foreach (var entry in parts) if (TryPart(core, entry.PartId, out var part)) yield return (entry, part);
    }

    private static bool IsFixed(in DataHullTypeIGC hull, int mount) => mount < hull.Hardpoints.Length && hull.Hardpoints[mount].Fixed;

    /// <summary>The guns the pilot fires; a turret's gun belongs to its gunner.</summary>
    private static IEnumerable<DataPartTypeIGC.Weapon> Guns(StaticCore core, Pilot pilot)
    {
        foreach (var (entry, part) in Parts(core, pilot.Mounted))
            if (part.Type is DataPartTypeIGC.Weapon gun && IsFixed(pilot.Hull, entry.MountId)) yield return gun;
    }

    /// <summary>Some mounted gun, a turret's too, fires rounds. Energy guns never want ammunition.</summary>
    internal static bool UsesAmmo(StaticCore core, Pilot pilot) => pilot.Hull.MaxAmmo > 0
        && Parts(core, pilot.Mounted).Any(p => p.Part.Type is DataPartTypeIGC.Weapon { CAmmoPerShot: > 0 });

    internal static bool UsesFuel(StaticCore core, Pilot pilot) => pilot.Hull.MaxFuel > 0
        && Parts(core, pilot.Mounted).Any(p => p.Part.EquipmentType == EquipmentType.Afterburner);

    /// <summary>The pack type is 0 for ammunition and 1 for fuel (Igc/igc.h:549-550).</summary>
    internal static int Packs(StaticCore core, IReadOnlyList<ExpandedPartData> cargo, bool fuel) =>
        Parts(core, cargo).Count(p => p.Part.Type is DataPartTypeIGC.Pack pack && pack.PackType == (fuel ? 1 : 0) && p.Entry.Amount > 0);

    /// <summary>The pilot has guns, every one needs rounds, there are too few for one shot, and no missiles are left.</summary>
    internal static bool GunsEmpty(StaticCore core, Pilot pilot)
    {
        int least = int.MaxValue;
        foreach (var gun in Guns(core, pilot))
        {
            if (gun.CAmmoPerShot <= 0) return false;
            least = Math.Min(least, gun.CAmmoPerShot);
        }
        return least != int.MaxValue && pilot.Hull.MaxAmmo > 0 && pilot.Ammo * pilot.Hull.MaxAmmo < least
            && !Parts(core, pilot.Mounted).Any(p => p.Part.EquipmentType == EquipmentType.Magazine && p.Entry.Amount > 0);
    }

    internal static bool NeedsAmmo(StaticCore core, Pilot pilot) => pilot.Ammo <= LowAmmo && UsesAmmo(core, pilot) && Packs(core, pilot.Cargo, false) == 0;
    internal static bool NeedsFuel(StaticCore core, Pilot pilot) => pilot.Fuel < LowFuel && UsesFuel(core, pilot) && Packs(core, pilot.Cargo, true) == 0;

    /// <summary>This prize fills what the ship is short of.</summary>
    internal static bool Refills(StaticCore core, Pilot pilot, TreasureCode code, short payload, bool ammo, bool fuel) => code switch
    {
        TreasureCode.Powerup => ammo && (payload & (int)PowerupCode.Ammo) != 0 || fuel && (payload & (int)PowerupCode.Fuel) != 0,
        TreasureCode.Part => TryPart(core, payload, out var part) && part.Type is DataPartTypeIGC.Pack pack
            && (pack.PackType == 0 ? ammo : fuel) && Place(core, pilot, part) != TreasureMountPicker.MountNA,
        _ => false,
    };

    /// <summary>The value of a part by the rules a bot buys with; 0 for a gun that does no damage and for a bomb.</summary>
    internal static double Score(StaticCore core, in DataHullTypeIGC hull, DataPartTypeIGC part)
    {
        var role = TechLoadoutSelector.Classify(hull);
        return part.Type is DataPartTypeIGC.Weapon gun
            ? gun.EnergyPerShot <= hull.MaxEnergy && gun.CAmmoPerShot <= Math.Max(0, (int)hull.MaxAmmo) ? TechLoadoutSelector.WeaponScore(core, part, role) : 0
            : TechLoadoutSelector.SupportScore(core, part, role, preferMines: true);
    }

    private static bool Repairs(StaticCore core, DataPartTypeIGC part) =>
        part.Type is DataPartTypeIGC.Weapon gun && core.ProjectileTypes.TryGetValue(gun.ProjectileTypeId, out var shot) && shot.Power < 0;

    /// <summary>Where an offered part goes: the native client's own search (<see cref="TreasureMountPicker"/>, shipIGC.h:1239-1305), or
    /// "decline" for what this ship has no use for. The last free place in the hold is kept for a pack when the ship can use one.</summary>
    internal static sbyte Place(StaticCore core, Pilot pilot, DataPartTypeIGC part, short amount = 0)
    {
        const sbyte no = TreasureMountPicker.MountNA;
        sbyte mount = TreasureMountPicker.PickMount(pilot.Hull, core, part, pilot.Mounted, pilot.Cargo, amount);
        if (mount == no || !pilot.Hull.CanMountPart(part, mount)) return no;
        bool ammo = UsesAmmo(core, pilot), fuel = UsesFuel(core, pilot);
        if (part.Type is DataPartTypeIGC.Pack pack) return (pack.PackType == 0 ? ammo : fuel) ? mount : no;
        bool repairer = Parts(core, pilot.Mounted).Any(p => Repairs(core, p.Part));
        if (Repairs(core, part) ? !repairer : Score(core, pilot.Hull, part) <= 0) return no;
        return mount < 0 && (ammo || fuel) && pilot.Cargo.Count >= Ship.CargoCapacity - 1 && !pilot.Cargo.Any(c => unchecked((sbyte)c.MountId) == mount) ? no : mount;
    }

    /// <summary>Worth a small turn: money, a refill that fills something, a part for an empty mount, a spare magazine or a better part.</summary>
    internal static bool Wants(StaticCore core, Pilot pilot, TreasureCode code, short payload, short amount)
    {
        if (code == TreasureCode.Cash) return amount > 0 || payload > 0;
        if (code == TreasureCode.Powerup)
            return (payload & (int)PowerupCode.Hull) != 0 && pilot.HullLeft < 0.95f
                || (payload & (int)PowerupCode.Shield) != 0 && pilot.Shield < 0.9f && Parts(core, pilot.Mounted).Any(p => p.Part.EquipmentType == EquipmentType.Shield)
                || (payload & (int)PowerupCode.Energy) != 0 && pilot.Energy < 0.7f && pilot.Hull.MaxEnergy > 0
                || (payload & (int)PowerupCode.Fuel) != 0 && pilot.Fuel < 0.8f && UsesFuel(core, pilot)
                || (payload & (int)PowerupCode.Ammo) != 0 && pilot.Ammo < 0.9f && UsesAmmo(core, pilot);
        if (code != TreasureCode.Part || !TryPart(core, payload, out var part)) return false;   // a flag is a duty; the server hands out no development
        sbyte mount = Place(core, pilot, part, amount);
        if (mount == TreasureMountPicker.MountNA) return false;
        if (part.Type is DataPartTypeIGC.Pack pack) return amount > 0 && Packs(core, pilot.Cargo, pack.PackType == 1) < PacksOfAKind;
        bool launcher = TreasureMountPicker.IsLauncher(part);
        if (launcher && amount <= 0) return false;
        return mount >= 0 || launcher || SwapTarget(core, pilot, part, mount) is not null;
    }

    /// <summary>The mount where a part from the hold is clearly better than what is there and may trade places with it; the weakest first.</summary>
    internal static int? SwapTarget(StaticCore core, Pilot pilot, DataPartTypeIGC part, sbyte from)
    {
        double mine = Score(core, pilot.Hull, part);
        if (mine <= 0 || part.Type is DataPartTypeIGC.Pack) return null;
        int? best = null;
        double weakest = double.MaxValue;
        foreach (var (entry, old) in Parts(core, pilot.Mounted))
        {
            if (old.EquipmentType != part.EquipmentType || Repairs(core, old) || part.EquipmentType == EquipmentType.Weapon && !IsFixed(pilot.Hull, entry.MountId)
                || !pilot.Hull.CanMountPart(part, entry.MountId) || !pilot.Hull.CanMountPart(old, from)) continue;
            double theirs = Score(core, pilot.Hull, old);
            if (mine > theirs * Better && theirs < weakest) { weakest = theirs; best = entry.MountId; }
        }
        return best;
    }

    /// <summary>The first part in the hold that belongs in a mount instead.</summary>
    internal static (EquipmentType Type, sbyte From, sbyte To)? Swap(StaticCore core, Pilot pilot)
    {
        foreach (var (entry, part) in Parts(core, pilot.Cargo))
            if (!(TreasureMountPicker.IsLauncher(part) && entry.Amount <= 0) && SwapTarget(core, pilot, part, unchecked((sbyte)entry.MountId)) is { } to)
                return (part.EquipmentType, unchecked((sbyte)entry.MountId), (sbyte)to);
        return null;
    }

    /// <summary>The pack to open, the last one first as the native client does (clintlib/clintlib.cpp:3425-3555): -1 empties it, a smaller
    /// number leaves the rest. Null without a pack of that kind.</summary>
    internal static ReloadData? Reload(StaticCore core, Pilot pilot, bool fuel)
    {
        float most = fuel ? pilot.Hull.MaxFuel : pilot.Hull.MaxAmmo, left = (fuel ? pilot.Fuel : pilot.Ammo) * most;
        int room = (int)Math.Ceiling(most - left);
        if (room <= 0) return null;
        foreach (var (entry, part) in Parts(core, pilot.Cargo).OrderBy(p => unchecked((sbyte)p.Entry.MountId)))
            if (part.Type is DataPartTypeIGC.Pack pack && pack.PackType == (fuel ? 1 : 0) && entry.Amount > 0)
                return new(entry.Amount <= room ? (short)-1 : (short)room, unchecked((sbyte)entry.MountId));
        return null;
    }

    /// <summary>One ship that could take a prize: whether it flies towards it, how far it is and its number.</summary>
    internal readonly record struct Rival(short Ship, bool Comes, float Distance);

    /// <summary>Flies towards it, a little wider than <see cref="BotManager.PodOnTheWay"/>, so that a pilot who has begun counts as coming
    /// while it still turns. A mate who only happens to be near keeps nobody from the prize.</summary>
    internal static bool Comes(Vector3 offset, Vector3 velocity)
    {
        float d = offset.Length(), speed = velocity.Length(), along = offset * velocity;
        return d <= BotManager.PickupBeside ? along >= 0f : speed > 1f && along >= 0.7f * d * speed;
    }

    /// <summary>So much nearer the pilot with the higher number must be to go first.</summary>
    internal const float Lead = 30f;

    /// <summary>One pilot of a side takes a prize. Every program works it out from the ships all of them see: who flies towards it before who
    /// flies away, then the nearer; the higher number only when it is nearer by <see cref="Lead"/>. Both sides of a pair ask the same question,
    /// so from one picture exactly one goes. Two programs whose pictures differ can both go when the two are about <see cref="Lead"/> apart,
    /// until the next look; a pilot that nobody sends would leave the prize lying.</summary>
    internal static bool Yields(Rival me, Rival mate)
    {
        if (me.Comes != mate.Comes) return mate.Comes;
        var (low, high) = me.Ship < mate.Ship ? (me, mate) : (mate, me);
        bool highGoes = high.Distance < low.Distance - Lead;
        return highGoes == (me.Ship == low.Ship);
    }

    /// <summary>How far beside its way a bomber on a run turns for a prize.</summary>
    internal const float PassingBeside = 250f;

    /// <summary>It lies ahead and so close to the line of flight that a loaded bomber loses no more than a moment.</summary>
    internal static bool InPassing(Vector3 offset, Vector3 velocity)
    {
        float speed = velocity.Length(), d = offset.Length();
        if (speed <= 1f || d > BotManager.PickupAhead) return false;
        float along = offset * velocity / speed;
        return along > 0f && MathF.Sqrt(Math.Max(0f, d * d - along * along)) <= PassingBeside;
    }

    /// <summary>What a bomber on a run takes: all it can use, but of missiles, mines and probes only more of what it has mounted.</summary>
    internal static bool WantsInPassing(StaticCore core, Pilot pilot, TreasureCode code, short payload, short amount) =>
        Wants(core, pilot, code, payload, amount) && (code != TreasureCode.Part || !TryPart(core, payload, out var part)
            || !TreasureMountPicker.IsLauncher(part) || pilot.Mounted.Any(m => m.PartId == payload));
}
