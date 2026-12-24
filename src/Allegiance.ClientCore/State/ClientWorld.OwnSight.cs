using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

/// <summary>
/// SI1 — the part of native <c>CshipIGC::CanSee</c> (<c>Igc/shipIGC.h:380-389</c>) that runs on the player's own
/// computer: own side, or <c>SeenBySide</c>, <b>or <c>InScannerRange</c> of the own ship, every frame</b>
/// (<c>WinTrek/WinTrek.cpp:7969</c>). The first two reach the client as SHIP_STATUS; this file adds the third, with the
/// shared <see cref="VisibilityMath"/> rule, and joins them into one answer: <see cref="ShipEntity.Seen"/>.
/// <para>It only adds sight. A ship the side sees stays seen whatever this pass finds.</para>
/// </summary>
public sealed partial class ClientWorld
{
    /// <summary>Sight held after the own scanner last had the ship. Native has no such hold on the own check, but its
    /// side sweep keeps a ship seen until the next sweep (every tenth pass, <c>Igc/clusterIGC.cpp:347-357</c>), and the
    /// own ship is one of the scanners in it. This port's sweep period is half a second.</summary>
    public const double OwnSightHoldSeconds = 0.5;

    /// <summary>An older pose says nothing about where the ship is now: the server stops sending a ship that cloaks
    /// unseen. Unseen ships get at least two poses a second.</summary>
    public const double OwnSightPoseSeconds = 1.5;

    /// <summary>True once a client runs <see cref="UpdateOwnSight"/> every frame. Bots never do; they keep reading
    /// the side's knowledge alone.</summary>
    public bool OwnSightActive { get; private set; }

    /// <summary>Scanner tests in the last pass that got past the coarse distance check, for the cost proof.</summary>
    public int OwnSightTests { get; private set; }

    private readonly List<VisibilityMath.SightBody> _sightRocks = new();

    /// <summary>Whether an enemy with no SHIP_STATUS yet still counts as seen: there is no side to compare with, or the
    /// host streams a sector to an observer.</summary>
    internal bool SeenWithoutStatus(ShipEntity ship) => ship.IsMine || MySideId is not { } side
        || TelemetrySectorOverride is not null || (ship.HasRealIdentity && ship.SideId == side);

    /// <summary>One pass per frame, under the world gate, before anything reads <see cref="ShipEntity.Seen"/>.
    /// <paramref name="ownPosition"/>/<paramref name="ownBackward"/> are the drawn pose of the own ship. A gunner or
    /// passenger uses the carrier's scanner, as native does (<c>GetSourceShip</c>, <c>WinTrek/WinTrek.cpp:7729</c>).
    /// Without a flying ship nothing is scanned, and the side's knowledge remains.</summary>
    public void UpdateOwnSight(IReadOnlyDictionary<short, DataHullTypeIGC> hulls, Vector3 ownPosition, Vector3 ownBackward)
    {
        if (!OwnSightActive)
        {
            OwnSightActive = true;
            _newContactCues.Clear();   // queued by the join's EXPORTs, before sight was known; those in sight sound below
            foreach (var ship in _ships.Shared.Values) ship.NewContactSounded = false;
        }
        OwnSightTests = 0;
        double now = NowSeconds();
        bool scanning = false, rocksReady = false;
        short sector = -1;
        VisibilityMath.SightBody scanner = default;
        float range = 0;
        if (MyShipId is { } me && _ships.TryGetValue(me, out var own))
        {
            var source = own;
            if (own.ParentId >= 0 && _ships.TryGetValue(own.ParentId, out var carrier))
            {
                source = carrier;
                if (TryGetRenderPose(carrier.ShipId, now, out var carrierPosition, out var carrierOrientation))
                { ownPosition = carrierPosition; ownBackward = carrierOrientation.GetBackward(); }
                else if (carrier.Latest is { } raw)
                { ownPosition = raw.Position; ownBackward = raw.Orientation.GetBackward(); }
            }
            if (source.ParentId < 0 && source.StationId < 0 && !source.IsNotVisible && source.Latest is not null
                && source.State != ShipStatusMessage.StateDocked && hulls.TryGetValue(source.HullId, out var hull))
            {
                scanning = true;
                sector = source.SectorId;
                scanner = new(ownPosition, 0.5f * hull.Length);
                range = hull.ScannerRange * SightAttribute(source.SideId, GlobalAttributeSet.ScanRange);
            }
        }

        foreach (var ship in _ships.Shared.Values)
        {
            if (ship.ShipId == MyShipId) continue;
            bool inRange = false, posed = false;
            if (scanning && !ship.SideSees && ship.HasRealIdentity && !ship.IsNotVisible && ship.ParentId < 0
                && ship.State != ShipStatusMessage.StateDocked && ship.PoseSectorId == sector && ship.SectorId == sector
                && ship.Latest is { } pose && now - ship.LatestArrivalTime <= OwnSightPoseSeconds
                // How far a cloak has faded in is not on the wire, so a cloaking ship waits for the server's answer.
                && (pose.StateM & ShipControlState.CloakActive) == 0
                && hulls.TryGetValue(ship.HullId, out var hull))
            {
                posed = true;
                inRange = OwnScannerReaches(ship, pose, hull, scanner, range, ownBackward, sector, now, ref rocksReady);
            }
            ship.OwnInRange = inRange;
            if (inRange) ship.OwnSightUntil = now + OwnSightHoldSeconds;
            else if (!posed) ship.OwnSightUntil = 0;
            ship.OwnSight = inRange || ship.OwnSightUntil > now;

            ship.NoteSight(now);

            // Native sounds a contact when it becomes seen (WinTrek/trekigc.cpp:2080-2094,2110-2111).
            if (!ship.Visible) ship.NewContactSounded = false;
            else if (ship.HasRealIdentity && ship.PoseSectorId is not null) AnnounceNewContactIfNew(ship);
        }
    }

    private bool OwnScannerReaches(ShipEntity ship, ServerShipUpdate pose, in DataHullTypeIGC hull,
        in VisibilityMath.SightBody scanner, float range, Vector3 backward, short sector, double now, ref bool rocksReady)
    {
        if (ship.CarriedFlagSideId != -1) return true;                    // Igc/shipIGC.h:351-354
        float signature = SightSignature(ship, hull, pose);
        float resistance = SightAttribute(ship.SideId, GlobalAttributeSet.Signature);
        if (resistance > 0) signature /= resistance;
        float radius = 0.5f * hull.Length;

        // Most ships are far outside: skip those before working out where they are at this moment.
        Vector3 position = pose.Position;
        float slack = pose.Velocity.Length() * (float)(now - ship.LatestArrivalTime + 0.1) + 50f;
        float reach = VisibilityMath.DetectionRadius(scanner.Radius, range, radius, signature) + slack;
        if ((scanner.Position - position).LengthSquared() > reach * reach) return false;

        OwnSightTests++;
        if (TryGetRenderPose(ship.ShipId, now, out var drawn, out _)) position = drawn;
        var target = new VisibilityMath.SightBody(position, radius);
        if (!VisibilityMath.InDetectRange(scanner, range, target, signature, backward)) return false;
        if (!rocksReady)
        {
            rocksReady = true;
            _sightRocks.Clear();
            foreach (var rock in _asteroids.Values)
                if (rock.ClusterId == sector && rock.Position is { Length: 3 } p)
                    _sightRocks.Add(new(new(p[0], p[1], p[2]), rock.Radius));
        }
        return VisibilityMath.LineOfSightExist(scanner.Position, target, _sightRocks);
    }

    /// <summary>A side's factor: the set last sent by SIDE_ATTRIBUTE_CHANGE, or the civilization's own until then
    /// (<c>Igc/sideIGC.cpp</c> starts a side from its civilization's base attributes).</summary>
    private float SightAttribute(short side, int attribute)
    {
        if (_globalAttributesBySideId.TryGetValue(side, out var set)) return set.Get(attribute);
        return _sideCivilizations.TryGetValue(side, out var civ)
            && MissionCore?.Civilizations.TryGetValue(civ.CivId, out var type) == true
            && type.GasBaseAttributes is { } factors && attribute < factors.Length ? factors[attribute] : 1f;
    }

    /// <summary>What the client can know of <c>GetSignature</c> for another ship: hull and mounted parts from EXPORT,
    /// guns and booster from the pose's state bits. An unknown part counts as nothing, so the ship is seen a little
    /// later than by the server and never earlier.</summary>
    private float SightSignature(ShipEntity ship, in DataHullTypeIGC hull, ServerShipUpdate pose)
    {
        if (!ReferenceEquals(ship.SightLoadout, ship.Loadout) || !ReferenceEquals(ship.SightCore, MissionCore))
        {
            ship.SightLoadout = ship.Loadout;
            ship.SightCore = MissionCore;
            float passive = 0, guns = 0, gun = float.MaxValue, booster = 0;
            if (ship.Loadout is { } parts)
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i].MountId >= 128 || ResolveInterfacePart(parts[i].PartId) is not { } part) continue;
                    switch (part.EquipmentType)
                    {
                        case EquipmentType.Weapon:
                            guns += part.Signature; gun = MathF.Min(gun, part.Signature); break;
                        case EquipmentType.Afterburner: booster = part.Signature; break;
                        case EquipmentType.Shield or EquipmentType.Magazine or EquipmentType.Dispenser
                            or EquipmentType.ChaffLauncher when parts[i].MountId == 0:
                            passive += part.Signature; break;
                    }
                }
            // One gun firing: which one is not on the wire, so the quietest counts.
            ship.SightParts = (passive, guns, gun == float.MaxValue ? 0 : gun, booster);
        }
        var known = ship.SightParts;
        float signature = hull.Signature + known.Passive;
        if ((pose.StateM & ShipControlState.AllWeapons) != 0) signature += known.Guns;
        else if ((pose.StateM & ShipControlState.OneWeapon) != 0) signature += known.Gun;
        // The heavy pose always says "full tank"; the booster's power is the field that shows it really burns.
        if ((pose.StateM & ShipControlState.AfterburnerButton) != 0 && pose.Power > 0) signature += known.Booster;
        return signature;
    }
}
