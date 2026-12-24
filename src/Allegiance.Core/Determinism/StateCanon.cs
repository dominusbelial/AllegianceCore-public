using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using SimModel = Allegiance.Core.Sim.Model;

namespace Allegiance.Core.Determinism;

/// <summary>
/// RS-H04 — the <b>phase</b> half of a <c>StateHash</c> (<c>0x0200</c>) record. The
/// value is the high nibble of the record's <c>stage</c> byte; the component family
/// (<see cref="HashFamilies"/>) is the low nibble, so one record names both its phase
/// and its subsystem. The phases are the real boundaries of one tick:
/// <list type="number">
/// <item><see cref="Drain"/> — after <c>ServerHost.Drain</c> applied every admitted
/// input (<c>Server.Broadcast.cs</c> SimPass stage "drain").</item>
/// <item><see cref="Model"/> — after each sector's model loop, i.e. after movement/AI/
/// equipment updates and before the collision block (<c>Sector.Update</c>,
/// <c>clusterIGC.cpp:243</c> models loop then <c>:255</c> collision gate).</item>
/// <item><see cref="Resolution"/> — at the end of each sector's cluster Update: the
/// collision, mine, economy (mining/building/treasure), rescue, docking and visibility
/// passes have all run (<c>clusterIGC.cpp:255-357</c>).</item>
/// <item><see cref="Rules"/> — after the mission's once-per-Update side pass and before
/// its sectors tick (<c>missionigc.cpp:3127-3185</c>).</item>
/// <item><see cref="Visibility"/> — after the host's post-update detection/visibility
/// sweeps in SimPass (<c>Server.Broadcast.cs</c> stage "shipDetection").</item>
/// <item><see cref="Encode"/> — after <c>CompleteBroadcastSnapshot</c>: shared records
/// and per-viewer packets are built and published (<c>Server.Broadcast.cs</c>).</item>
/// <item><see cref="Callbacks"/> — the ordered drained-handler sequence (kind, peer,
/// ordinal), emitted once per tick by the host's drain wrapper.</item>
/// <item><see cref="Offers"/> — the per-peer offer digest of the built snapshot.</item>
/// </list>
/// </summary>
public static class HashStages
{
    public const byte Drain = 1;
    public const byte Model = 2;
    public const byte Resolution = 3;
    public const byte Rules = 4;
    public const byte Visibility = 5;
    public const byte Encode = 6;
    public const byte Callbacks = 7;
    public const byte Offers = 8;

    /// <summary>The record's <c>stage</c> byte: phase in the high nibble, family in the low.</summary>
    public static byte Compose(byte phase, byte family) => (byte)((phase << 4) | family);

    public static byte Phase(byte stage) => (byte)(stage >> 4);

    public static byte Family(byte stage) => (byte)(stage & 0x0F);

    public static string Name(byte stage) => $"{(PhaseName(Phase(stage)))}/{FamilyName(Family(stage))}";

    private static string PhaseName(byte phase) => phase switch
    {
        Drain => "drain", Model => "model", Resolution => "resolution", Rules => "rules",
        Visibility => "visibility", Encode => "encode", Callbacks => "callbacks", Offers => "offers",
        _ => "phase#" + phase,
    };

    private static string FamilyName(byte family) => family switch
    {
        HashFamilies.Whole => "whole",
        HashFamilies.Ships => "ships",
        HashFamilies.Stations => "stations",
        HashFamilies.Rocks => "rocks",
        HashFamilies.Ordnance => "ordnance",
        HashFamilies.Treasures => "treasures",
        HashFamilies.Warps => "warps",
        HashFamilies.Sides => "sides",
        HashFamilies.Mission => "mission",
        _ => "family#" + family,
    };
}

/// <summary>RS-H04 — the component families of a canonical state hash. Family 0 is
/// the whole world (every family concatenated in this order); a divergence at family
/// 0 names the phase, a divergence at a family record names the subsystem.</summary>
public static class HashFamilies
{
    public const byte Whole = 0;
    public const byte Ships = 1;
    public const byte Stations = 2;
    public const byte Rocks = 3;
    public const byte Ordnance = 4;
    public const byte Treasures = 5;
    public const byte Warps = 6;
    public const byte Sides = 7;
    public const byte Mission = 8;

    /// <summary>Every family in hash order (1..8), the order family 0 concatenates.</summary>
    public static readonly byte[] All = [Ships, Stations, Rocks, Ordnance, Treasures, Warps, Sides, Mission];

    /// <summary>The sector-scoped families (model/resolution phases).</summary>
    public static readonly byte[] Sector = [Ships, Stations, Rocks, Ordnance, Treasures, Warps];

    /// <summary>The mission-scoped families (rules phase).</summary>
    public static readonly byte[] MissionScoped = [Sides, Mission];
}

/// <summary>
/// RS-H04 — the optional per-tick phase probe a <see cref="Mission"/> and its sectors
/// call at their real phase boundaries. The production implementation is the host's
/// hash recorder; it is <c>null</c> on every run without the opt-in journal, and the
/// only cost then is one null test per boundary (no delegate, no interface dispatch,
/// no allocation).
/// </summary>
public interface ITickPhaseObserver
{
    /// <summary><paramref name="sector"/> is null for a mission-scoped boundary
    /// (<see cref="HashStages.Rules"/>).</summary>
    void Phase(byte stage, Mission mission, Sector? sector);
}

/// <summary>
/// RS-H04 — versioned, little-endian, length-delimited canonical serialization of
/// mission state, hashed per (phase, component family). Layout authority:
/// <c>tools/rs-oracle/state/README.md</c> + <c>schema.json</c>.
/// </summary>
/// <remarks>
/// <para><b>Exact bits.</b> Floats are written as their raw IEEE-754 bit patterns
/// (<c>BinaryPrimitives.WriteSingleLittleEndian</c> / the <c>double</c> form): signed
/// zero, denormals and NaN payloads are preserved, and no quantisation is applied
/// (contrast P928's portable trace, which rounds).
/// <para><b>Stable order.</b> Missions are ordered by <see cref="Mission.Cookie"/>;
/// sectors by <see cref="Sector.Id"/>; sides by <see cref="Side.Id"/>; ships, probes,
/// mines, missiles, projectiles and treasures by model <c>Id</c> within their kind;
/// stations by <c>StationId</c>; rocks by <c>AsteroidId</c>; warps by <c>WarpId</c>.
/// Nothing iterates a dictionary, hash set or the live <c>_models</c> insertion order,
/// and no host pointer, capacity or bucket index enters the digest.</para>
/// <para><b>Length-delimited.</b> Every family body starts with the format version,
/// the family byte and a <c>u32</c> record count, and every variable list has a
/// <c>u32</c> count, so a truncated or extended stream cannot be confused with a valid
/// one.</para>
/// </remarks>
public static class StateCanon
{
    /// <summary>Canonical layout version. Bump only with a schema change in
    /// <c>tools/rs-oracle/state/schema.json</c>.</summary>
    public const ushort FormatVersion = 1;

    /// <summary>Part types whose <c>Type.Type</c> subtype is a weapon — their realized
    /// <see cref="Weapon"/> state (fire/load clock) is hashed with the part.</summary>
    private static readonly Comparison<MountedPart> MountOrder =
        static (a, b) => a.MountId != b.MountId ? a.MountId.CompareTo(b.MountId) : a.PartId.CompareTo(b.PartId);

    // ── public entry points ─────────────────────────────────────────────────

    /// <summary>Serialize one family of one sector (phases Model/Resolution).</summary>
    public static void WriteSector(CanonicalBytes w, Sector sector, byte family, int sideCount)
    {
        w.Reset();
        w.Label("header.version"); w.U16(FormatVersion);
        w.Label("header.family"); w.U8(family);
        w.Label("header.missionCount"); w.U32(1);
        w.Label("header.sector"); w.U32((uint)sector.Id);
        switch (family)
        {
            case HashFamilies.Whole:
                w.U32((uint)HashFamilies.Sector.Length);
                foreach (byte sub in HashFamilies.Sector) WriteSectorFamily(w, sector, sub, sideCount);
                break;
            default:
                WriteSectorFamily(w, sector, family, sideCount);
                break;
        }
    }

    /// <summary>Serialize one family of one mission (phase Rules).</summary>
    public static void WriteMission(CanonicalBytes w, Mission mission, byte family,
        IReadOnlyList<long>? streamOrdinals)
    {
        w.Reset();
        w.Label("header.version"); w.U16(FormatVersion);
        w.Label("header.family"); w.U8(family);
        w.Label("header.missionCount"); w.U32(1);
        w.Label("header.mission"); w.U32(mission.Cookie);
        switch (family)
        {
            case HashFamilies.Whole:
                w.U32((uint)HashFamilies.MissionScoped.Length);
                foreach (byte sub in HashFamilies.MissionScoped) WriteMissionFamily(w, mission, sub, streamOrdinals);
                break;
            default:
                WriteMissionFamily(w, mission, family, streamOrdinals);
                break;
        }
    }

    /// <summary>Serialize one family of the whole world (phases Drain/Visibility/Encode).</summary>
    public static void WriteWorld(CanonicalBytes w, IReadOnlyList<Mission> missions, byte family,
        IReadOnlyList<long>? streamOrdinals)
    {
        w.Reset();
        w.Label("header.version"); w.U16(FormatVersion);
        w.Label("header.family"); w.U8(family);
        w.Label("header.missionCount"); w.U32((uint)missions.Count);
        var ordered = OrderMissions(missions);
        switch (family)
        {
            case HashFamilies.Whole:
                w.U32((uint)HashFamilies.All.Length);
                foreach (byte sub in HashFamilies.All) WriteWorldFamily(w, ordered, sub, streamOrdinals);
                break;
            default:
                WriteWorldFamily(w, ordered, family, streamOrdinals);
                break;
        }
    }

    /// <summary>SHA-256 of the written bytes as four little-endian <c>u64</c>s (the
    /// <c>hash u64×4</c> field of a <c>StateHash</c>/<c>OfferHash</c> record).</summary>
    public static (ulong A, ulong B, ulong C, ulong D) Digest(CanonicalBytes w)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(w.Written, digest);
        return (BinaryPrimitives.ReadUInt64LittleEndian(digest),
                BinaryPrimitives.ReadUInt64LittleEndian(digest[8..]),
                BinaryPrimitives.ReadUInt64LittleEndian(digest[16..]),
                BinaryPrimitives.ReadUInt64LittleEndian(digest[24..]));
    }

    /// <summary>Order missions by cookie (the mission's stable identity; native
    /// <c>CFSMission::m_cookie</c>, <c>fsmission.cpp</c>).</summary>
    public static List<Mission> OrderMissions(IReadOnlyList<Mission> missions)
    {
        var ordered = new List<Mission>(missions);
        ordered.Sort(static (a, b) => a.Cookie.CompareTo(b.Cookie));
        return ordered;
    }

    // ── world / family dispatch ────────────────────────────────────────────

    private static void WriteWorldFamily(CanonicalBytes w, List<Mission> missions, byte family,
        IReadOnlyList<long>? streamOrdinals)
    {
        w.U32((uint)missions.Count);
        foreach (var mission in missions)
        {
            w.Label("mission=", mission.Cookie);
            w.U32(mission.Cookie);
            w.Label("mission.body");
            switch (family)
            {
                case HashFamilies.Sides:
                case HashFamilies.Mission:
                    WriteMissionFamily(w, mission, family, streamOrdinals);
                    break;
                default:
                    WriteSectorsFamily(w, mission, family, mission.Sides.Count);
                    break;
            }
        }
    }

    private static void WriteMissionFamily(CanonicalBytes w, Mission mission, byte family,
        IReadOnlyList<long>? streamOrdinals)
    {
        switch (family)
        {
            case HashFamilies.Sides:
                WriteSides(w, mission);
                break;
            case HashFamilies.Mission:
                WriteMissionCounters(w, mission, streamOrdinals);
                break;
            default:
                WriteSectorsFamily(w, mission, family, mission.Sides.Count);
                break;
        }
    }

    private static void WriteSectorsFamily(CanonicalBytes w, Mission mission, byte family, int sideCount)
    {
        var sectors = new List<Sector>(mission.Sectors);
        sectors.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        w.U32((uint)sectors.Count);
        foreach (var sector in sectors)
        {
            w.Label("sector=", sector.Id);
            w.U32((uint)sector.Id);
            w.Label("sector.body");
            WriteSectorFamily(w, sector, family, sideCount);
        }
    }

    private static void WriteSectorFamily(CanonicalBytes w, Sector sector, byte family, int sideCount)
    {
        switch (family)
        {
            case HashFamilies.Ships: WriteShips(w, sector, sideCount); break;
            case HashFamilies.Stations: WriteStations(w, sector, sideCount); break;
            case HashFamilies.Rocks: WriteRocks(w, sector, sideCount); break;
            case HashFamilies.Ordnance: WriteOrdnance(w, sector, sideCount); break;
            case HashFamilies.Treasures: WriteTreasures(w, sector, sideCount); break;
            case HashFamilies.Warps: WriteWarps(w, sector, sideCount); break;
            default: throw new ArgumentOutOfRangeException(nameof(family), family, "not a sector family");
        }
    }

    // ── ships ───────────────────────────────────────────────────────────────

    private static void WriteShips(CanonicalBytes w, Sector sector, int sideCount)
    {
        var ships = new List<Ship>();
        foreach (var model in sector.Models)
            if (model is Ship ship) ships.Add(ship);
        ships.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        w.U32((uint)ships.Count);
        foreach (var ship in ships) WriteShip(w, ship, sideCount);
    }

    private static void WriteShip(CanonicalBytes w, Ship ship, int sideCount)
    {
        w.Label("ship=", ship.Id);
        w.I16(ship.Id);
        w.Label("ship.hull"); w.I16(ship.HullType.HullId);
        w.Label("ship.pilot"); w.U8(ship.PilotType);
        w.Label("ship.isNpc"); w.U8((byte)(ship.IsNpc ? 1 : 0));
        w.Label("ship.side"); w.I16(ship.SideId ?? -1);
        w.Label("ship.position"); w.Vec(ship.Position);
        w.Label("ship.velocity"); w.Vec(ship.Velocity);
        w.Label("ship.orientation"); w.Basis(ship.Orientation);
        // Discrete pools (shipIGC.cpp model fields): hull/shield fraction, energy, ammo,
        // fuel and ore are the authoritative combat/economy state the wire derives from.
        w.Label("ship.fraction"); w.F32(ship.Fraction);
        w.Label("ship.shieldFraction"); w.F32(ship.ShieldFraction);
        w.Label("ship.energy"); w.F32(ship.Energy);
        w.Label("ship.ammo"); w.I16(ship.Ammo);
        w.Label("ship.fuel"); w.F32(ship.Fuel);
        w.Label("ship.ore"); w.F32(ship.Ore);
        w.Label("ship.controls"); w.F32(ship.Controls.Yaw);
        w.F32(ship.Controls.Pitch);
        w.F32(ship.Controls.Roll);
        w.F32(ship.Controls.Throttle);
        w.Label("ship.state"); w.I32(ship.StateM);
        // Membership / attachment bits (shipIGC.cpp m_stationID, m_pshipParent, m_turretID).
        w.Label("ship.station"); w.I16(ship.StationId ?? -1);
        w.Label("ship.parent"); w.I16(ship.ParentShip?.Id ?? -1);
        w.Label("ship.turret"); w.I16(ship.TurretId ?? -1);
        w.Label("ship.wing"); w.I16(ship.WingId);
        // AI / command targets — the model id and its wire type (NA when unset).
        w.Label("ship.commandTarget"); WriteTarget(w, ship.CommandTarget);
        w.Label("ship.pickupTarget"); WriteTarget(w, ship.PickupTarget);
        w.Label("ship.repairTarget"); WriteTarget(w, ship.RepairTarget);
        w.Label("ship.goto");
        var gotoOrder = ship.GotoWaypoint;
        w.U8((byte)(gotoOrder is null ? 0 : 1));
        if (gotoOrder is { } order)
        {
            w.U8((byte)order.Kind);
            w.I16(order.ClusterId);
            w.Vec(order.Position);
            w.U8((byte)(order.TargetType is null ? 0xFF : (byte)order.TargetType.Value));
            w.I16(order.TargetId ?? -1);
            w.I16(order.TargetStationId ?? -1);
        }
        w.Label("ship.acceptedCommand"); w.I16(ship.AcceptedCommandId);
        w.Label("ship.queuedCommand"); w.I16(ship.QueuedCommandId);
        w.Label("ship.queuedAt"); w.F64(ship.QueuedAt);
        // Inventory: the mounted parts ordered by (mount id, part id), each with its
        // wire quantities and its realized weapon's fire clock (weaponIGC.h m_timeBurst).
        var parts = new List<MountedPart>(ship.Parts);
        parts.Sort(MountOrder);
        w.Label("ship.parts"); w.U32((uint)parts.Count);
        foreach (var part in parts)
        {
            w.Label("ship.part[" + part.MountId + "/" + part.PartId + "]");
            w.I16(part.PartId);
            w.I16(part.Amount);
            w.U8(part.MountId);
            w.F32(part.MountedFraction);
            w.F64(part.TimeLoaded);
            if (part.FunctionalWeapon is { } weapon)
            {
                w.U8(1);
                w.F64(weapon.NextFire);
                w.I32(weapon.TurretRoundsFired);
                w.U8((byte)(weapon.Active ? 1 : 0));
                w.U8((byte)(weapon.FiringShot ? 1 : 0));
                w.U8((byte)(weapon.FiringBurst ? 1 : 0));
            }
            else w.U8(0);
        }
        // Clocks / timers (shipIGC.cpp m_lastUpdate, warp timers, launch/dock, reload).
        w.Label("ship.lastUpdate"); w.F64(ship.LastUpdate);
        w.Label("ship.timeNextWarp"); w.F64(ship.TimeNextWarp);
        w.Label("ship.lastLaunchTime"); w.F64(ship.LastLaunchTime);
        w.Label("ship.lastDockTime"); w.F64(ship.LastDockTime);
        w.Label("ship.timeLastMineExplosion"); w.F64(ship.TimeLastMineExplosion);
        w.Label("ship.lifepodTimeToDie"); w.F64(ship.LifepodTimeToDie ?? double.NaN);
        w.Label("ship.lastAutoReloadAt"); w.F64(ship.LastAutoReloadAt);
        w.Label("ship.lastLauncherAutoReloadAt"); w.F64(ship.LastLauncherAutoReloadAt);
        w.Label("ship.lastFuelAutoReloadAt"); w.F64(ship.LastFuelAutoReloadAt);
        w.Label("ship.nextLaunchSlot"); w.I32(ship.NextLaunchSlot);
        w.Label("ship.cloaking"); w.F32(ship.Cloaking);
        // MA-045 — only in a game with the modern-1 rules, so every other game hashes as before.
        if (ship.Mission?.PartDamage is not null)
        {
            w.Label("ship.partDamage"); w.F32(ship.PartDamage?.EngineDamage ?? 0f);
            w.I16((short)(ship.PartDamage?.OfflineMount ?? -1));
            for (int mount = 0; mount < ship.HullType.Hardpoints.Length; mount++) w.F32(ship.PartDamage?.GunDamage[mount] ?? 0f);
        }
        // Discoveries/latches: the per-side visibility bit and current-eye bit
        // (ThingSiteImpl::m_rgSideVisibility, FedSrv.CPP:11172).
        w.Label("ship.visibility"); WriteVisibility(w, ship.SideVisibility, sideCount);
    }

    private static void WriteTarget(CanonicalBytes w, object? target)
    {
        w.U8(target is null ? (byte)0 : (byte)1);
        w.I16(TargetId(target));
        w.U8(target is null ? (byte)0xFF : WireKind(target));
    }

    /// <summary>The canonical wire-kind byte of a model/target reference. Stable,
    /// self-defined (native <c>OT_*</c> has no missile/projectile object type,
    /// <c>IgcObjectType.cs</c>): documented in <c>tools/rs-oracle/state/schema.json</c>.</summary>
    private static byte WireKind(object model) => model switch
    {
        Ship => 1,
        Station => 2,
        Asteroid => 3,
        Treasure => 4,
        Probe => 5,
        Mine => 6,
        ResolvedWarp => 7,
        Missile => 8,
        Projectile => 9,
        _ => 0xFE,
    };

    private static short TargetId(object? target) => target switch
    {
        SimModel model => model.Id,
        Station station => station.StationId,
        Asteroid rock => rock.Data.AsteroidId,
        ResolvedWarp warp => warp.Warp.WarpId,
        _ => -1,
    };

    // ── stations / rocks / warps ────────────────────────────────────────────

    private static void WriteStations(CanonicalBytes w, Sector sector, int sideCount)
    {
        var stations = new List<Station>(sector.StationRuntimes);
        stations.Sort(static (a, b) => a.StationId.CompareTo(b.StationId));
        w.U32((uint)stations.Count);
        foreach (var station in stations)
        {
            w.Label("station=", station.StationId);
            w.I16(station.StationId);
            w.Label("station.side"); w.I16(station.SideId);
            w.Label("station.cluster"); w.I16(station.ClusterId);
            w.Label("station.center"); w.Vec(station.Center);
            w.Label("station.armor"); w.F32(station.ArmorFraction);
            w.Label("station.shield"); w.F32(station.ShieldFraction);
            w.Label("station.consumedAsteroid"); w.I16(station.ConsumedAsteroid?.Data.AsteroidId ?? -1);
            var stale = new List<short>(station.StaleRockSides);
            stale.Sort();
            w.Label("station.staleSides"); w.U32((uint)stale.Count);
            foreach (short side in stale) w.I16(side);
            w.Label("station.visibility"); WriteVisibility(w, station.SideVisibility, sideCount);
        }
    }

    private static void WriteRocks(CanonicalBytes w, Sector sector, int sideCount)
    {
        var rocks = new List<Asteroid>(sector.Mineable);
        rocks.Sort(static (a, b) => a.Data.AsteroidId.CompareTo(b.Data.AsteroidId));
        w.U32((uint)rocks.Count);
        foreach (var rock in rocks)
        {
            w.Label("rock=", rock.Data.AsteroidId);
            w.I16(rock.Data.AsteroidId);
            w.Label("rock.cluster"); w.I16(rock.Data.ClusterId);
            w.Label("rock.position"); w.Vec(Position3(rock.Data.Position));
            w.Label("rock.radius"); w.F32(rock.Data.Radius);
            w.Label("rock.oreRemaining"); w.F32(rock.OreRemaining);
            w.Label("rock.oreMax"); w.F32(rock.OreMax);
            w.Label("rock.fraction"); w.F32(rock.Fraction);
            // Per-side ore knowledge (asteroidigc.h:58-82, SetOreWithFraction).
            w.Label("rock.oreSeenBySide"); w.U32((uint)sideCount);
            for (short side = 0; side < sideCount; side++) w.F32(rock.GetOreSeenBySide(side));
            w.Label("rock.buildingEffect"); w.I16(rock.BuildingEffect is null ? (short)-1 : rock.ConstructedStation?.StationId ?? -1);
            w.Label("rock.visibility"); WriteVisibility(w, rock.SideVisibility, sideCount);
        }
    }

    private static void WriteWarps(CanonicalBytes w, Sector sector, int sideCount)
    {
        var warps = new List<ResolvedWarp>(sector.Warps);
        warps.Sort(static (a, b) => a.Warp.WarpId.CompareTo(b.Warp.WarpId));
        w.U32((uint)warps.Count);
        foreach (var warp in warps)
        {
            w.Label("warp=", warp.Warp.WarpId);
            w.I16(warp.Warp.WarpId);
            w.Label("warp.cluster"); w.I16(warp.Warp.ClusterId);
            w.Label("warp.destination"); w.I16(warp.Warp.DestinationId);
            w.Label("warp.position"); w.Vec(warp.Position);
            w.Label("warp.radius"); w.F32(warp.Radius);
            w.Label("warp.massLimit"); w.F32(warp.Warp.MassLimit);
            w.Label("warp.visibility"); WriteVisibility(w, warp.SideVisibility, sideCount);
        }
    }

    // ── ordnance / treasures ────────────────────────────────────────────────

    private static void WriteOrdnance(CanonicalBytes w, Sector sector, int sideCount)
    {
        // One stable order across the four ordnance kinds: kind rank, then id.
        var ordnance = new List<SimModel>();
        foreach (var model in sector.Models)
            if (model is Projectile or Missile or Mine or Probe) ordnance.Add(model);
        ordnance.Sort(static (a, b) =>
        {
            int ra = OrdnanceRank(a), rb = OrdnanceRank(b);
            return ra != rb ? ra.CompareTo(rb) : a.Id.CompareTo(b.Id);
        });
        w.U32((uint)ordnance.Count);
        foreach (var model in ordnance)
        {
            w.Label("ordnance[" + OrdnanceRank(model) + "]=" + model.Id);
            w.U8((byte)OrdnanceRank(model));
            w.I16(model.Id);
            w.Label("ordnance.position"); w.Vec(model.Position);
            switch (model)
            {
                case Projectile p:
                    w.Label("projectile.velocity"); w.Vec(p.Velocity);
                    w.Label("projectile.timeExpire"); w.F64(p.TimeExpire);
                    w.Label("projectile.initialLifespan"); w.F64(p.InitialLifespan);
                    break;
                case Missile m:
                    w.Label("missile.velocity"); w.Vec(m.Velocity);
                    w.Label("missile.fraction"); w.F32(m.Fraction);
                    w.Label("missile.timeExpire"); w.F64(m.TimeExpire);
                    w.Label("missile.target"); WriteTarget(w, m.Target);
                    break;
                case Mine n:
                    w.Label("mine.fraction"); w.F32(n.Fraction);
                    w.Label("mine.timeExpire"); w.F64(n.TimeExpire);
                    w.Label("mine.side"); w.I16(n.SideId ?? -1);
                    break;
                case Probe pr:
                    w.Label("probe.fraction"); w.F32(pr.Fraction);
                    w.Label("probe.ammo"); w.I16(pr.Ammo);
                    w.Label("probe.timeExpire"); w.F64(pr.TimeExpire);
                    w.Label("probe.side"); w.I16(pr.SideId ?? -1);
                    w.Label("probe.forward"); w.Vec(pr.Orientation.GetForward());
                    w.Label("probe.target"); WriteTarget(w, pr.Target);
                    break;
            }
        }
    }

    private static int OrdnanceRank(SimModel model) => model switch
    {
        Projectile => 1,
        Missile => 2,
        Mine => 3,
        Probe => 4,
        _ => 0,
    };

    private static void WriteTreasures(CanonicalBytes w, Sector sector, int sideCount)
    {
        var treasures = new List<Treasure>();
        foreach (var model in sector.Models)
            if (model is Treasure treasure) treasures.Add(treasure);
        treasures.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        w.U32((uint)treasures.Count);
        foreach (var treasure in treasures)
        {
            w.Label("treasure=", treasure.Id);
            w.I16(treasure.Id);
            w.Label("treasure.data"); w.I16(treasure.Data.TreasureId);
            w.Label("treasure.code"); w.U8((byte)treasure.Code);
            w.Label("treasure.amount"); w.I16(treasure.Amount);
            w.Label("treasure.position"); w.Vec(treasure.Position);
            w.Label("treasure.velocity"); w.Vec(treasure.Velocity);
            w.Label("treasure.createdAt"); w.F64(treasure.CreatedAt);
            w.Label("treasure.expireAt"); w.F64(treasure.ExpireAt);
            w.Label("treasure.visibility"); WriteVisibility(w, treasure.SideVisibility, sideCount);
        }
    }

    // ── sides / mission counters ────────────────────────────────────────────

    private static void WriteSides(CanonicalBytes w, Mission mission)
    {
        var sides = new List<Side>(mission.Sides);
        sides.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        w.U32((uint)sides.Count);
        foreach (var side in sides)
        {
            w.Label("side=", side.Id);
            w.I16(side.Id);
            w.Label("side.money"); w.I64(side.Money);                    // pooled side cash (fsmission.cpp side money)
            w.Label("side.developmentTechs"); w.Bytes(side.DevelopmentTechs.AsSpan());
            w.Label("side.buildingTechs"); w.Bytes(side.BuildingTechs.AsSpan());
            w.Label("side.kills"); w.I16(side.Kills);
            w.Label("side.deaths"); w.I16(side.Deaths);
            w.Label("side.ejections"); w.I16(side.Ejections);
            w.Label("side.baseKills"); w.I16(side.BaseKills);
            w.Label("side.baseCaptures"); w.I16(side.BaseCaptures);
            w.Label("side.flags"); w.I16(side.Flags);
            w.Label("side.artifacts"); w.I16(side.Artifacts);
            w.Label("side.ready"); w.U8((byte)(side.Ready ? 1 : 0));
            w.Label("side.active"); w.U8((byte)(side.Active ? 1 : 0));
            w.Label("side.conquest"); w.U8(side.ConquestPercent);
            w.Label("side.territory"); w.U8(side.TerritoryCount);
            w.Label("side.updateCount"); w.I64(side.UpdateCount);
            w.Label("side.lastUpdate"); w.F64(side.LastUpdate);
        }
    }

    private static void WriteMissionCounters(CanonicalBytes w, Mission mission,
        IReadOnlyList<long>? streamOrdinals)
    {
        w.Label("missionRecord.cookie"); w.U32(mission.Cookie);
        w.Label("missionRecord.stage"); w.U8((byte)mission.Stage);
        w.Label("missionRecord.lastUpdate"); w.F64(mission.LastUpdate);
        // Next-ID counters (P316 / native GenerateNewObjectID).
        w.Label("missionRecord.nextObjectId"); w.I32(mission.NextObjectIdCounter);
        w.Label("missionRecord.visibilityRefresh"); w.I32(mission.VisibilityRefreshCounter);
        w.Label("missionRecord.nextPayday"); w.F64(mission.NextPaydayTime);
        w.Label("missionRecord.sideCount"); w.U32((uint)mission.Sides.Count);
        w.Label("missionRecord.sectorCount"); w.U32((uint)mission.Sectors.Count);
        w.Label("missionRecord.warpCount"); w.U32((uint)mission.Warps.Count);
        // RNG positions: the mission generator's per-stream ordinal (RS-H03) plus the
        // host's per-stream ordinals when the recorder knows them (9 u64 slots,
        // -1 = generator not installed).
        w.Label("missionRecord.rngPosition"); w.I64(mission.Random is TapedSource taped ? taped.OrdinalPosition : -1);
        w.Label("missionRecord.streamOrdinals"); w.U32((uint)(streamOrdinals?.Count ?? 0));
        if (streamOrdinals is not null)
            foreach (long ordinal in streamOrdinals) w.I64(ordinal);
        // Scheduled work: the drain-deferred queues this mission's sectors hold.
        var sectors = new List<Sector>(mission.Sectors);
        sectors.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        w.Label("missionRecord.scheduledWork"); w.U32((uint)sectors.Count);
        foreach (var sector in sectors)
        {
            var work = sector.PendingWork;
            w.Label("missionRecord.scheduledWork[" + sector.Id + "]");
            w.U32((uint)sector.Id);
            w.U32((uint)work.RipcordAborts);
            w.U32((uint)work.RipcordTeleports);
            w.U32((uint)work.Rescues);
            w.U32((uint)work.StationRescues);
            w.U32((uint)work.CarrierLandings);
            w.U32((uint)work.TreasurePickups);
            w.U32((uint)work.BuildingEffectStops);
            w.U32((uint)work.BuildingEffectStarts);
        }
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static void WriteVisibility(CanonicalBytes w, SideVisibilityState visibility, int sideCount)
    {
        w.U32((uint)sideCount);
        for (short side = 0; side < sideCount; side++)
        {
            w.Label("visibility[" + side + "]");
            w.U8((byte)(visibility.SeenBySide(side) ? 1 : 0));
            w.U8((byte)(visibility.GetCurrentEye(side) ? 1 : 0));
        }
    }

    private static Vector3 Position3(float[]? value) => value is { Length: >= 3 }
        ? new Vector3(value[0], value[1], value[2]) : Vector3.Zero;
}

/// <summary>
/// RS-H04 — a reusable little-endian canonical byte writer. It is allocated once per
/// hash session (i.e. only when the opt-in journal is on) and reset per record; floats
/// are written as raw IEEE-754 bits, never formatted or rounded.
/// </summary>
public sealed class CanonicalBytes
{
    private byte[] _buffer = new byte[1024];
    private int _pos;
    private Action<string, int, int>? _labels;
    private string? _pendingLabel;
    private int _pendingStart;

    public void Reset() { _pos = 0; _pendingLabel = null; }

    /// <summary>RS-H05 — opt-in field labels for the first-divergence drill-down.
    /// Off (null) is the hashing path: every <see cref="Label"/> is one null test,
    /// no bytes change. The sink receives (name, byte offset, byte length) for the
    /// field or group that just ended, so the diff tool can map the first differing
    /// canonical byte to a named field.</summary>
    public void EnableTrace(Action<string, int, int> sink) => _labels = sink;

    /// <summary>Close the pending labelled span and open a new one. No-op without
    /// a trace sink; never writes bytes.</summary>
    public void Label(string name)
    {
        if (_labels is null) return;
        if (_pendingLabel is not null) _labels(_pendingLabel, _pendingStart, _pos - _pendingStart);
        _pendingLabel = name;
        _pendingStart = _pos;
    }

    /// <summary>Entity label (<c>prefix + id</c>), formatted only while a trace sink is
    /// attached, so the recorder's hashing path allocates no strings per entity.</summary>
    public void Label(string prefix, long id)
    {
        if (_labels is null) return;
        Label(prefix + id.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Close the last labelled span (end of a family body).</summary>
    public void EndTrace()
    {
        if (_labels is null) return;
        if (_pendingLabel is not null) _labels(_pendingLabel, _pendingStart, _pos - _pendingStart);
        _pendingLabel = null;
    }

    public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _pos);

    public int Length => _pos;

    private Span<byte> Need(int bytes)
    {
        if (_pos + bytes > _buffer.Length)
        {
            int size = _buffer.Length;
            while (size < _pos + bytes) size <<= 1;
            Array.Resize(ref _buffer, size);
        }
        return _buffer.AsSpan(_pos, bytes);
    }

    public void U8(byte value) { Need(1)[0] = value; _pos++; }
    public void I8(sbyte value) { Need(1)[0] = unchecked((byte)value); _pos++; }

    public void U16(ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(Need(2), value); _pos += 2;
    }

    public void I16(short value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(Need(2), value); _pos += 2;
    }

    public void U32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(Need(4), value); _pos += 4;
    }

    public void I32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(Need(4), value); _pos += 4;
    }

    public void I64(long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(Need(8), value); _pos += 8;
    }

    /// <summary>A float as its exact raw bit pattern (signed zero, denormal and NaN
    /// payload preserved).</summary>
    public void F32(float value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(Need(4), BitConverter.SingleToInt32Bits(value)); _pos += 4;
    }

    public void F64(double value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(Need(8), BitConverter.DoubleToInt64Bits(value)); _pos += 8;
    }

    public void Vec(Vector3 value) { F32(value.X); F32(value.Y); F32(value.Z); }

    public void Basis(Orientation orientation)
    {
        Vec(orientation.GetRight());
        Vec(orientation.GetUp());
        Vec(orientation.GetBackward());
    }

    public void Bytes(ReadOnlySpan<byte> value)
    {
        value.CopyTo(Need(value.Length));
        _pos += value.Length;
    }
}
