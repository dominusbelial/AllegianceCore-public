//! RS-H61 — visibility exports and refresh: the per-recipient first-sight
//! exports, discovery packets, the ship-status gate, hidden-state stripping, the
//! N-side group fan-out, join-time refresh and stale-export expiry.
//!
//! # What this ports
//!
//! The C# server's cross-side object machinery, exactly as it runs in the
//! per-tick broadcast suffix (`Server.Broadcast.cs:405-437`), in C#'s sweep
//! order:
//!
//! 1. **Ship identity** — `SweepCrossSideExports`
//!    (`src/Allegiance.Server/Server.Broadcast.cs:1804-1901`): for every ship,
//!    every *other* side whose seated peer shares the ship's sector and which
//!    does not get that ship's cloak-hidden telemetry, send the full
//!    `EXPORT(26)`/`OT_ship` **once per (recipient, ship)** through a latch, and
//!    re-send a latched identity on the 600-tick phase-staggered self-heal
//!    cadence.
//! 2. **Mine identity** — `SweepCrossSideMineExports`
//!    (`Server.Broadcast.cs:2096-2154`): a mine one side's scanner net now sees
//!    goes out as `EXPORT(26)`/`OT_mine` to every seated peer of that side,
//!    latched per (peer, mine), carrying the mine's OWN owner side and the real
//!    launcher id.
//! 3. **Static discovery** — `SweepCrossSideDiscoveryExports`
//!    (`Server.Broadcast.cs:2188-2293`): per sector and side, in C#'s order —
//!    warps, then mineable rocks, then the sector's model list for probes and
//!    treasures — each newly seen static object plus its `OBJECT_SPOTTED(6)`
//!    (stations through their own identity path, mines through #2).
//! 4. **Cross-side ship status** — `SweepCrossSideShipStatuses`
//!    (`Server.Broadcast.cs:2480-2572`) with the production default
//!    `broadcast.shipStatusChangeGate` ON (`Server.ShipStatusGate.cs:272-320`):
//!    the spotted/hidden edge, the per-side copy comparison, the bounded
//!    per-recipient catch-up and the hidden copy's `Unknown` bit.
//!
//! Join-time refresh is `AnnouncePlayerToMission` (PLAYERINFO, P775,
//! `Server.Broadcast.cs:1983-2051`) and `SendStatusDumpToJoiner`
//! (`Server.ShipStatusGate.cs:407-472`, the native dump of
//! `fsmission.cpp:4303-4323`), plus the station identity path
//! (`ExportDiscoveredStations`, `Server.Research.cs:16-55`) that runs from the
//! stations step. Stale-export expiry is the packet-cache generation prune
//! (`Server.Broadcast.cs:1899-1900`), the latch drop at removal
//! (`Server.Combat.cs:551`) and the fresh-ship drops (`AnnounceFreshShip`,
//! `Server.Broadcast.cs:2008-2024`).
//!
//! # Native classification
//!
//! * **Native rules** (cited above at each site): `ShowObject`/`HideObject`
//!   drives a per-side `EXPORT` of a newly seen predictable object
//!   (`FedSrv/FedSrv.CPP:10749-10778`), `OBJECT_SPOTTED` (6) for a station, an
//!   aleph or a special asteroid (`:11055-11062`, gate `:11051-11054`), the
//!   per-side latched `SeenBySide` flag (`Igc/igc.h` `SeenBySide`; the C++
//!   `ThingSiteImpl::SideVisibility`, `ThingSiteImpl::UpdateSideVisibility`
//!   `FedSrv/FedSrv.CPP:10876-10945`), the `ShipStatusSpotted`/`ShipStatusHidden`
//!   transitions (`fsship.cpp:237-291`) and the per-frame status delta
//!   (`FedSrv.CPP:3665-3719`, `if (*pss != *pssOld)`), and the join status dump
//!   (`fsmission.cpp:4303-4323`).
//! * **C#-port policy** (say so, never cited as native): the per-(recipient,
//!   object) one-shot latches (`_crossSideExportSent` etc.), the 600-tick
//!   identity self-heal and its per-pair phase stagger (P369/P604b), the
//!   100-tick status catch-up phase rotation (P493/P604b), the encoded-packet
//!   cache with its generation prune, and the `CrossSideSweepCache` audience /
//!   phase scheduling (P863). Native re-sends on its own per-frame delta and
//!   keeps one `ShipStatus` per (ship, side); the port's incremental per-pair
//!   streams need these explicit latches and repairs. The station step's P324
//!   object-sync cadence and the N-side `bySide` audience grouping are port
//!   designs too (native sends to `CFSSide::FromIGC(side)->GetGroup()` on its
//!   own events).
//! * **C#-port rule** — the telemetry-aligned identity gate (P369): a ship's
//!   identity goes to a side when one of its seated peers is in the ship's
//!   sector and the ship is not a cloak-hidden enemy, *not* on the narrower
//!   detection radius, because the render-only client must be able to draw every
//!   ship whose telemetry it receives.
//!
//! # Sides
//!
//! The N-side fan-out is the C# `bySide` dictionary: peers grouped by their
//! ship's side in `_peerShips` insertion order, each side's seated connections
//! the audience for every object that side sees, and a side with no seated peer
//! skipped entirely. Three- and four-side missions are the same code path
//! (proved by the oracle tapes).
//!
//! # Allocation
//!
//! Steady state (no new first sight, no audience change, no identity change)
//! grows no buffer: every scratch container, the encoded-packet cache and the
//! latch/audience maps keep their capacity. `tests/export_alloc.rs` proves it
//! with a counting allocator.

pub mod encode;

use std::collections::HashSet;

use crate::broadcast::publisher::{self, Category};
use crate::visibility::state::SideVisibility;
use crate::wire::export::{AsteroidRecord, MineRecord, ProbeRecord, StationRecord, WarpRecord};
use crate::wire::schema::SchemaError;

use self::encode::{PlayerInfoFields, Scratch};

/// `CrossSideIdentityRefreshTicks` (`Server.cs:1062`), the P369 identity
/// self-heal cadence (600 ticks @ 20 upd/s = 30 s).
pub const IDENTITY_REFRESH_TICKS: i64 = 600;
/// `CrossSideStatusRefreshTicks` (`Server.cs:1050`), the P493 status catch-up
/// cadence (100 ticks @ 20 upd/s = 5 s).
pub const STATUS_REFRESH_TICKS: i64 = 100;
/// `Sector.c_nPassesPerUpdate` (`src/Allegiance.Core/Model/Sector.cs:5313`
/// neighbourhood; native `Igc/clusterIGC.h:22`), the object-sync cadence the
/// station identity export rides (`Server.Broadcast.cs:2671`).
pub const STATION_CADENCE_TICKS: i64 = 10;

/// Native `ObjectType` values the discovery latch keys carry
/// (`src/Allegiance.Core/IgcObjectType.cs:8-22`, `src/Igc/igc.h:114-160`).
pub const OT_STATION: u8 = 1;
pub const OT_PROBE: u8 = 4;
pub const OT_ASTEROID: u8 = 5;
pub const OT_WARP: u8 = 7;
pub const OT_TREASURE: u8 = 8;

/// `ShipStatusMessage.StateFlying` / `StateDocked` / `StateObserver` /
/// `StateTurret` (`src/Allegiance.Core/Wire/ShipStatus.cs:70-74`).
pub const STATE_FLYING: u8 = 3;
pub const STATE_DOCKED: u8 = 2;
pub const STATE_OBSERVER: u8 = 4;
pub const STATE_TURRET: u8 = 5;

/// `c_ptPlayer` (`src/Igc/igc.h:685`), the pilot type a human ship carries.
pub const PILOT_TYPE_PLAYER: u8 = 10;

/// Native `NA` sentinel.
pub const NA: i16 = -1;

/// Sweeper options. The status change gate is ON in production since P991
/// (`broadcast.shipStatusChangeGate`, `Server.ShipStatusGate.cs:66-77`); the
/// cadences are exposed so a harness can shorten them without touching the
/// production constants.
#[derive(Clone, Copy, Debug)]
pub struct Config {
    pub status_change_gate: bool,
    pub identity_refresh_ticks: i64,
    pub status_refresh_ticks: i64,
}

impl Default for Config {
    fn default() -> Self {
        Self {
            status_change_gate: true,
            identity_refresh_ticks: IDENTITY_REFRESH_TICKS,
            status_refresh_ticks: STATUS_REFRESH_TICKS,
        }
    }
}

/// The transport sink shape: one recipient and the exact frame bytes. The
/// harness implements this over an RS-H60 `publisher::Builder`, so the export
/// sweeps *offer* bytes and the publisher owns ordering/publication
/// (`Server.BroadcastSnapshot.cs:225-256`).
pub trait Offers {
    fn offer(&mut self, peer: u32, bytes: &[u8], category: Category);
}

impl Offers for publisher::Builder {
    fn offer(&mut self, peer: u32, bytes: &[u8], category: Category) {
        // `SendPeer(peer, packet)` is key 0, guaranteed, "Other"
        // (`Server.BroadcastSnapshot.cs:225`).
        self.queue_frozen(peer, bytes, 0, true, category);
    }
}

// ── world views ───────────────────────────────────────────────────────────

/// A seated peer (`LiveShip`): its connection, ship and current sector.
#[derive(Clone, Copy, Debug)]
pub struct Peer {
    pub conn: u32,
    pub ship: usize,
    pub sector: usize,
    pub side: Option<i16>,
    /// `_peerNames` (`Server.BroadcastBuffers.cs`, `TestSeedPeers`).
    pub name: [u8; 25],
}

/// A ship model (`Ship`) with only the fields these sweeps read.
#[derive(Clone, Debug)]
pub struct Ship {
    pub id: i16,
    pub side: Option<i16>,
    pub sector: usize,
    pub hull_id: i16,
    pub pilot_type: u8,
    pub parts: Vec<encode::Part>,
    pub loadout_version: i64,
    /// `Ship.IsCloaked`: a cloak-hidden enemy gets no telemetry and no identity
    /// (`Server.Broadcast.cs:1871`).
    pub cloaked: bool,
    pub station_id: Option<i16>,
    pub parent_id: Option<i16>,
    pub turret: bool,
    pub npc: bool,
    pub drone_type_id: Option<i16>,
    pub kill_bonus: f32,
    pub alive: bool,
    pub vis: SideVisibility,
}

impl Ship {
    /// A flying, player-piloted ship with no parts.
    pub fn new(id: i16, side: Option<i16>, sector: usize, hull_id: i16) -> Self {
        Self {
            id,
            side,
            sector,
            hull_id,
            pilot_type: PILOT_TYPE_PLAYER,
            parts: Vec::new(),
            loadout_version: 0,
            cloaked: false,
            station_id: None,
            parent_id: None,
            turret: false,
            npc: false,
            drone_type_id: None,
            kill_bonus: 0.0,
            alive: true,
            vis: SideVisibility::new(false),
        }
    }
}

/// A mine model (`Mine`).
#[derive(Clone, Debug)]
pub struct Mine {
    pub id: i16,
    pub side: Option<i16>,
    pub sector: usize,
    pub position: [f32; 3],
    pub type_id: i16,
    pub fraction: f32,
    pub launcher: Option<i16>,
    pub vis: SideVisibility,
}

/// A probe model (`Probe`).
#[derive(Clone, Debug)]
pub struct Probe {
    pub id: i16,
    pub side: Option<i16>,
    pub sector: usize,
    pub position: [f32; 3],
    pub type_id: i16,
    pub launcher: Option<i16>,
    /// The persisted shoot-only target (`(ObjectType, ObjectID)`), `NA/NA` when
    /// there is none (`ExportProbe.FromProbe`).
    pub target: Option<(i16, i16)>,
    pub vis: SideVisibility,
}

/// An asteroid's spawn-side building effect (`BuildingEffect`), as far as the
/// discovery packet carries it (`ExportBuildingEffect.FromBuildingEffect`).
#[derive(Clone, Copy, Debug)]
pub struct BuildingEffectView {
    pub time_start_ms: u32,
    pub radius_asteroid: f32,
    pub radius_station: f32,
    pub position_start: [f32; 3],
    pub position_stop: [f32; 3],
    pub cluster_id: i16,
    pub asteroid_id: i16,
    pub color: [f32; 4],
}

/// A mineable rock (`Asteroid`) whose `Data` is the export payload.
#[derive(Clone, Debug)]
pub struct Asteroid {
    pub data: AsteroidRecord,
    pub vis: SideVisibility,
    /// `Asteroid.BuildingEffect` — the construction in progress on this rock.
    pub building_effect: Option<BuildingEffectView>,
}

/// A resolved aleph (`ResolvedWarp`).
#[derive(Clone, Debug)]
pub struct Warp {
    pub data: WarpRecord,
    pub vis: SideVisibility,
}

/// A runtime station (`Station`).
#[derive(Clone, Debug)]
pub struct Station {
    pub data: StationRecord,
    pub vis: SideVisibility,
    /// `Station.StaleRockSides`: sides that have not yet been told the consumed
    /// rock is gone (`Server.Research.cs:24,51`).
    pub stale_rock_sides: Vec<i16>,
    pub consumed_asteroid: Option<i16>,
}

/// A treasure (`Treasure`) as the `TREASURE(28)` spawn carries it.
#[derive(Clone, Debug)]
pub struct Treasure {
    pub id: i16,
    pub sector: usize,
    pub p0: [f32; 3],
    pub v0: [f32; 3],
    pub lifespan: f32,
    pub time0: u32,
    pub amount: i16,
    pub treasure_code: u8,
    pub vis: SideVisibility,
}

/// One entry of a sector's model list, in the sector's enumeration order
/// (`Sector.Models`). Indices address [`World`]'s per-kind vectors.
#[derive(Clone, Copy, Debug)]
pub enum ModelRef {
    Ship(usize),
    Mine(usize),
    Probe(usize),
    Treasure(usize),
    /// A removed model keeps its slot so later indices stay stable; the sweeps
    /// skip it exactly like a removed `Sector.Models` entry.
    Dead,
}

/// The scripted world the sweeps read. `models` is the sector-major model
/// sequence (`foreach sector in mission.Sectors, foreach model in sector.Models`);
/// the per-kind vectors are in creation order.
#[derive(Clone, Debug, Default)]
pub struct World {
    pub sides: Vec<i16>,
    pub peers: Vec<Peer>,
    pub ships: Vec<Ship>,
    pub mines: Vec<Mine>,
    pub probes: Vec<Probe>,
    pub asteroids: Vec<Asteroid>,
    pub warps: Vec<Warp>,
    pub stations: Vec<Station>,
    pub treasures: Vec<Treasure>,
    pub models: Vec<ModelRef>,
    pub stage_started: bool,
    pub tick: i64,
}

impl World {
    /// The peer that owns `ship`, if any (`PeerName`, `Server.Broadcast.cs:2593`).
    pub fn peer_of_ship(&self, ship: usize) -> Option<&Peer> {
        self.peers.iter().find(|p| p.ship == ship)
    }

    /// The seated peers of one side, in `_peerShips` order, and the distinct
    /// sectors they occupy (`bySide` in `SweepCrossSideExports`).
    fn side_group(&self, side: i16, conns: &mut Vec<u32>, sectors: &mut Vec<usize>) {
        conns.clear();
        sectors.clear();
        for peer in &self.peers {
            if peer.side != Some(side) {
                continue;
            }
            conns.push(peer.conn);
            if !sectors.contains(&peer.sector) {
                sectors.push(peer.sector);
            }
        }
    }

    /// Every side with at least one seated peer, in `_peerShips` first-seen
    /// order (the C# `bySide` dictionary's insertion order).
    fn seated_sides(&self, sides: &mut Vec<i16>) {
        sides.clear();
        for peer in &self.peers {
            if let Some(side) = peer.side.filter(|&side| !sides.contains(&side)) {
                sides.push(side);
            }
        }
    }
}

// ── latches ───────────────────────────────────────────────────────────────

/// `SweepLatchSet<T>` (`CrossSideSweepCache.cs:7-42`): the per-(recipient,
/// subject) one-shot sets, with a removal version that invalidates the derived
/// sweep cache (`CrossSideSweepCache.Begin`).
#[derive(Debug, Default)]
pub struct LatchSet<T> {
    entries: HashSet<T>,
    removal_version: u64,
}

impl<T: std::hash::Hash + Eq + Copy> LatchSet<T> {
    pub fn add(&mut self, entry: T) -> bool {
        self.entries.insert(entry)
    }

    pub fn contains(&self, entry: &T) -> bool {
        self.entries.contains(entry)
    }

    pub fn len(&self) -> usize {
        self.entries.len()
    }

    pub fn is_empty(&self) -> bool {
        self.entries.is_empty()
    }

    pub fn removal_version(&self) -> u64 {
        self.removal_version
    }

    /// `RemoveWhere`: drops every matching entry and bumps the removal version
    /// when it dropped any (`CrossSideSweepCache.cs:16-21`).
    pub fn remove_where(&mut self, keep: impl Fn(&T) -> bool) -> usize {
        let before = self.entries.len();
        self.entries.retain(|entry| keep(entry));
        let removed = before - self.entries.len();
        if removed != 0 {
            self.removal_version += 1;
        }
        removed
    }

    pub fn clear(&mut self) {
        if !self.entries.is_empty() {
            self.entries.clear();
            self.removal_version += 1;
        }
    }
}

/// One side audience: its connections, their phase buckets and a version that
/// changes only when the connection list or period changes
/// (`CrossSideSweepCache.Audience`, `CrossSideSweepCache.cs:50-78`).
#[derive(Debug, Default)]
struct Audience {
    scope: u32,
    side: i16,
    connections: Vec<u32>,
    phases: Vec<Vec<u32>>,
    max_connection: u32,
    version: u64,
}

#[derive(Debug)]
struct DoneEntry {
    scope: u32,
    subject: i64,
    side: i16,
    audience: u64,
    generation: u64,
}

/// `CrossSideSweepCache` (`src/Allegiance.Server/CrossSideSweepCache.cs`): the
/// **P863 port design** (scheduling only — every visibility gate, latch and
/// message stays in the sweeps). It retains the completed (subject, side,
/// audience) work and returns only the recipients whose refresh phase is due;
/// an audience change, a latch removal or an object replacement re-enters the
/// original full loop.
#[derive(Debug, Default)]
pub struct AudienceCache {
    audiences: Vec<Audience>,
    done: Vec<DoneEntry>,
    removal_version: Option<u64>,
    generation: u64,
}

impl AudienceCache {
    pub fn new() -> Self {
        Self::default()
    }

    /// `Begin(removalVersion)` (`CrossSideSweepCache.cs:60-65`): a latch-removal
    /// version change discards the derived work.
    pub fn begin(&mut self, removal_version: u64) {
        if self.removal_version != Some(removal_version) {
            self.done.clear();
            self.removal_version = Some(removal_version);
        }
        self.generation += 1;
    }

    /// `Dispose` (`CrossSideSweepCache.cs:95-99`): drop entries not touched this
    /// generation.
    pub fn end(&mut self) {
        let generation = self.generation;
        self.done.retain(|entry| entry.generation == generation);
    }

    fn find(&self, scope: u32, side: i16) -> Option<usize> {
        self.audiences
            .iter()
            .position(|a| a.scope == scope && a.side == side)
    }

    /// `SetAudience(side, connections, period, scope)`: records the side's
    /// audience and, when it changed, rebuilds the phase buckets.
    pub fn set_audience(&mut self, side: i16, connections: &[u32], period: usize, scope: u32) {
        let index = match self.find(scope, side) {
            Some(i) => i,
            None => {
                self.audiences.push(Audience {
                    scope,
                    side,
                    ..Audience::default()
                });
                self.audiences.len() - 1
            }
        };
        let audience = &mut self.audiences[index];
        if audience.connections == connections && audience.phases.len() == period {
            return;
        }
        audience.connections.clear();
        audience.connections.extend_from_slice(connections);
        audience.max_connection = connections.iter().copied().max().unwrap_or(0);
        audience.version += 1;
        audience.phases.clear();
        for _ in 0..period {
            audience.phases.push(Vec::new());
        }
        if period > 0 {
            for &conn in connections {
                audience.phases[(conn as usize) % period].push(conn);
            }
        }
    }

    /// `Recipients(subject, side, id, tick, force, scope)`
    /// (`CrossSideSweepCache.cs:79-94`). Returns the full connection list on the
    /// first visit for this (subject, side) under the audience version (or when
    /// forced); afterwards the phase bucket due at `tick`, or nothing when the
    /// audience has no refresh period (the discovery sweep's `period = 0`).
    pub fn recipients(
        &mut self,
        subject: i64,
        side: i16,
        id: i16,
        tick: i64,
        force: bool,
        scope: u32,
    ) -> &[u32] {
        let Some(index) = self.find(scope, side) else {
            return &[];
        };
        let version = self.audiences[index].version;
        let generation = self.generation;
        let complete = {
            let done = &mut self.done;
            match done
                .iter_mut()
                .find(|e| e.scope == scope && e.subject == subject && e.side == side)
            {
                Some(entry) => {
                    let complete = entry.audience == version;
                    entry.audience = version;
                    entry.generation = generation;
                    complete
                }
                None => {
                    done.push(DoneEntry {
                        scope,
                        subject,
                        side,
                        audience: version,
                        generation,
                    });
                    false
                }
            }
        };
        let audience = &self.audiences[index];
        if !complete || force {
            return &audience.connections;
        }
        let period = audience.phases.len();
        if period == 0 {
            return &[];
        }
        // The original phase adds uint IDs with wrap; unusual IDs fall back to
        // the exact full loop (`CrossSideSweepCache.cs:89-91`).
        if id < 0 || audience.max_connection > u32::MAX - (id as u32) {
            return &audience.connections;
        }
        let period_i = period as i64;
        let phase = (period_i - (tick + id as i64).rem_euclid(period_i)) % period_i;
        &audience.phases[phase as usize]
    }
}

/// One side's connection list plus the sectors its peers occupy, in peer order.
#[derive(Debug, Default)]
struct SideGroup {
    side: i16,
    conns: Vec<u32>,
    sectors: Vec<usize>,
}

/// A peer's mission score, the values `MissionScoreOf` feeds
/// `BuildPlayerInfo` (`Server.Broadcast.cs:2043-2051`; native
/// `GetKills()/GetDeaths()/GetEjections()`, `FedSrv.CPP:2085-2087`).
#[derive(Clone, Copy, Debug, Default)]
pub struct MissionScore {
    pub kills: i16,
    pub deaths: i16,
    pub ejections: i16,
    pub rank: i16,
}

/// The exact `SHIP_STATUS(90)` content value the change gate compares
/// (`ShipStatusContent`, `Server.ShipStatusGate.cs:24-61`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct StatusContent {
    pub hull_id: i16,
    pub sector_id: i16,
    pub station_id: i16,
    pub parent_id: i16,
    pub flags: u8,
}

impl StatusContent {
    /// `CrossSideStatusContent` (`Server.ShipStatusGate.cs:176-186`):
    /// last-known sector, `Detected=false` (the seeing side's copy is never
    /// marked detected) and the hidden transition as `Unknown=true`.
    pub fn cross_side(ship: &Ship, sector_id: i16, spotted: bool) -> Self {
        let docked = ship.station_id.is_some();
        Self {
            hull_id: ship.hull_id,
            sector_id,
            station_id: ship.station_id.unwrap_or(NA),
            parent_id: NA,
            flags: encode::status_bitfield(
                if docked { STATE_DOCKED } else { STATE_FLYING },
                !spotted,
                false,
            ),
            // The board/turret branch is `OwnStatusContent` only; a cross-side
            // copy of a boarded enemy still carries hull/NA parent
            // (`Server.ShipStatusGate.cs:176-186`).
        }
    }
}

/// The encoded-identity cache entry (`ExportCache`, `Server.BroadcastBuffers.cs:18-23`).
#[derive(Debug, Default)]
struct ExportCache {
    ship_id: i16,
    loadout_version: i64,
    hull: i16,
    side: i16,
    name: [u8; 25],
    bytes: Vec<u8>,
    generation: u32,
}

/// Sweeper counters, for the allocation/perf receipts and the report.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Counters {
    pub ship_exports: u64,
    pub mine_exports: u64,
    pub discovery_packets: u64,
    pub status_packets: u64,
    pub player_infos: u64,
    pub station_identities: u64,
    pub stale_exports_pruned: u64,
}

/// The export sweeper: latches, the encoded-packet cache, the audience cache
/// and all reusable scratch.
#[derive(Debug)]
pub struct ExportSweeper {
    config: Config,
    identity_sent: LatchSet<(u32, i16)>,
    mine_sent: LatchSet<(u32, i16)>,
    discovery_sent: LatchSet<(u32, u8, i16)>,
    building_effect_sent: LatchSet<(u32, i16)>,
    station_identity_sent: LatchSet<(u32, i16, i16)>,
    player_info_sent: LatchSet<(u32, i16)>,
    /// `_crossSideShipStatusSeen`: the last visibility the side was told.
    status_seen: Vec<((i16, i16), bool)>,
    /// `_crossSideShipStatusTick`: per-(recipient, subject) delivery tick.
    status_tick: Vec<((u32, i16), i64)>,
    /// `_lastStatusSentBySide`: the copy the whole side was last sent.
    last_status_by_side: Vec<((i16, i16), (StatusContent, i64))>,
    // Three caches, exactly the C# server's three (`_exportSweepCache`,
    // `_discoverySweepCache`, `_statusSweepCache`, `Server.BroadcastBuffers.cs:14`):
    // each keeps its own audiences, phases and completed-work generations.
    identity_audiences: AudienceCache,
    discovery_audiences: AudienceCache,
    status_audiences: AudienceCache,
    export_cache: Vec<ExportCache>,
    generation: u32,
    scratch: Scratch,
    parts: Vec<u8>,
    recipients_buf: Vec<u32>,
    groups: Vec<SideGroup>,
    sides: Vec<i16>,
    counters: Counters,
}

impl Default for ExportSweeper {
    fn default() -> Self {
        Self::new(Config::default())
    }
}

impl ExportSweeper {
    pub fn new(config: Config) -> Self {
        Self {
            config,
            identity_sent: LatchSet::default(),
            mine_sent: LatchSet::default(),
            discovery_sent: LatchSet::default(),
            building_effect_sent: LatchSet::default(),
            station_identity_sent: LatchSet::default(),
            player_info_sent: LatchSet::default(),
            status_seen: Vec::new(),
            status_tick: Vec::new(),
            last_status_by_side: Vec::new(),
            identity_audiences: AudienceCache::new(),
            discovery_audiences: AudienceCache::new(),
            status_audiences: AudienceCache::new(),
            export_cache: Vec::new(),
            generation: 0,
            scratch: Scratch::new(),
            parts: Vec::new(),
            recipients_buf: Vec::new(),
            groups: Vec::new(),
            sides: Vec::new(),
            counters: Counters::default(),
        }
    }

    pub fn config(&self) -> Config {
        self.config
    }

    pub fn counters(&self) -> Counters {
        self.counters
    }

    /// Identity latches currently held (report/bench detail).
    pub fn identity_latch_len(&self) -> usize {
        self.identity_sent.len()
    }

    pub fn export_cache_len(&self) -> usize {
        self.export_cache.len()
    }

    // ── shared helpers ────────────────────────────────────────────────────

    /// The phase bucket for one (subject, side), copied into the reusable
    /// recipient buffer so a due phase never allocates. `cache` picks the
    /// sweep's own cache: 0 identity, 1 discovery, 2 status.
    fn fill_recipients(&mut self, cache: u8, subject: i64, side: i16, id: i16, tick: i64) {
        self.recipients_buf.clear();
        let list = match cache {
            0 => self
                .identity_audiences
                .recipients(subject, side, id, tick, false, 0),
            1 => self
                .discovery_audiences
                .recipients(subject, side, id, tick, false, 0),
            _ => self
                .status_audiences
                .recipients(subject, side, id, tick, false, 0),
        };
        self.recipients_buf.extend_from_slice(list);
    }

    fn seated_groups(&mut self, world: &World) {
        self.sides.clear();
        world.seated_sides(&mut self.sides);
        self.groups.truncate(self.sides.len());
        while self.groups.len() < self.sides.len() {
            self.groups.push(SideGroup::default());
        }
        for (slot, &side) in self.sides.iter().enumerate() {
            let group = &mut self.groups[slot];
            group.side = side;
            world.side_group(side, &mut group.conns, &mut group.sectors);
        }
    }

    fn ship_name(&self, world: &World, ship: &Ship) -> [u8; 25] {
        if let Some(peer) = world
            .peers
            .iter()
            .find(|p| world.ships.get(p.ship).is_some_and(|s| s.id == ship.id))
        {
            return peer.name;
        }
        let mut name = [0u8; 25];
        let prefix = b"Ship ";
        name[..prefix.len()].copy_from_slice(prefix);
        let digits = ship.id.unsigned_abs().to_string();
        let mut at = prefix.len();
        if ship.id < 0 {
            name[at] = b'-';
            at += 1;
        }
        for byte in digits.bytes() {
            if at >= name.len() {
                break;
            }
            name[at] = byte;
            at += 1;
        }
        name
    }

    /// The cached `EXPORT(26)/OT_ship` packet for one ship+side
    /// (`CrossSideExportPacket`, `Server.BroadcastBuffers.cs:26-43`), encoding on
    /// a miss and stamping the cache generation for this tick's prune.
    fn ship_export_bytes(
        &mut self,
        world: &World,
        ship_index: usize,
        seeing_side: i16,
    ) -> Result<&[u8], SchemaError> {
        let ship = &world.ships[ship_index];
        let side = ship.side.unwrap_or(seeing_side);
        let name = self.ship_name(world, ship);
        let generation = self.generation;
        if let Some(index) = self.export_cache.iter().position(|c| {
            c.ship_id == ship.id
                && c.loadout_version == ship.loadout_version
                && c.hull == ship.hull_id
                && c.side == side
                && c.name == name
        }) {
            let entry = &mut self.export_cache[index];
            entry.generation = generation;
            return Ok(&entry.bytes);
        }
        let tail_len = ship.parts.len() * encode::size::PART;
        self.parts.clear();
        self.parts.resize(tail_len, 0);
        let written = encode::Part::write_tail(&ship.parts, &mut self.parts);
        debug_assert_eq!(written, tail_len);
        let out = self.scratch.message(encode::size::SHIP_EXPORT + tail_len);
        let len = encode::ship_export(
            out,
            ship.hull_id,
            ship.id,
            side,
            ship.pilot_type,
            &name,
            &self.parts[..tail_len],
        )?;
        self.scratch.begin_packet();
        self.scratch.stage(len);
        let bytes = self.scratch.pack().to_vec();
        let entry = ExportCache {
            ship_id: ship.id,
            loadout_version: ship.loadout_version,
            hull: ship.hull_id,
            side,
            name,
            bytes,
            generation,
        };
        // C# keys the cache by ship id (`_crossSideExportPackets[ship.Id]`), so a
        // fresh ship reusing an id REPLACES the old holder's entry.
        let index = match self.export_cache.iter().position(|c| c.ship_id == ship.id) {
            Some(index) => {
                self.export_cache[index] = entry;
                index
            }
            None => {
                self.export_cache.push(entry);
                self.export_cache.len() - 1
            }
        };
        Ok(&self.export_cache[index].bytes)
    }

    /// Offer one built message `len` bytes long as a single-message packet.
    fn offer_message(&mut self, out: &mut dyn Offers, peer: u32, len: usize) {
        self.scratch.begin_packet();
        self.scratch.stage(len);
        let frame = self.scratch.pack();
        out.offer(peer, frame, Category::Other);
    }

    // ── 1. ship identity sweep ────────────────────────────────────────────

    /// `SweepCrossSideExports` (`Server.Broadcast.cs:1804-1901`). Must run after
    /// the RS-H50 visibility sweep so the `SeenBySide` latches read this tick.
    pub fn sweep_ship_exports(
        &mut self,
        world: &World,
        out: &mut dyn Offers,
    ) -> Result<(), SchemaError> {
        self.identity_audiences
            .begin(self.identity_sent.removal_version());
        self.generation = self.generation.wrapping_add(1);
        self.seated_groups(world);
        if self.groups.is_empty() {
            self.identity_audiences.end();
            return Ok(());
        }
        // P863 audiences, per side, exactly as the C# sweep registers them before
        // the mission gate.
        for group in &self.groups {
            self.identity_audiences.set_audience(
                group.side,
                &group.conns,
                self.config.identity_refresh_ticks as usize,
                0,
            );
        }
        if !world.stage_started {
            self.identity_audiences.end();
            return Ok(());
        }
        for model in &world.models {
            let ModelRef::Ship(ship_index) = *model else {
                continue;
            };
            let ship = &world.ships[ship_index];
            if !ship.alive {
                continue;
            }
            // The cache generation is stamped for every live ship this tick.
            for entry in &mut self.export_cache {
                if entry.ship_id == ship.id {
                    entry.generation = self.generation;
                }
            }
            let own_side = ship.side;
            for slot in 0..self.groups.len() {
                let side_id = self.groups[slot].side;
                if own_side == Some(side_id) {
                    continue;
                }
                // Telemetry-aligned identity gate (P369).
                if !self.groups[slot].sectors.contains(&ship.sector) {
                    continue;
                }
                if ship.cloaked && !ship.vis.seen_by_side(side_id) {
                    continue;
                }
                let period = self.config.identity_refresh_ticks;
                self.fill_recipients(0, i64::from(ship.id), side_id, ship.id, world.tick);
                for recipient_index in 0..self.recipients_buf.len() {
                    let conn = self.recipients_buf[recipient_index];
                    let fresh = self.identity_sent.add((conn, ship.id));
                    let refresh = !fresh
                        && (world.tick
                            + i64::from((conn + (ship.id as i32) as u32) % period as u32))
                            % period
                            == 0;
                    if !fresh && !refresh {
                        continue;
                    }
                    let bytes = self.ship_export_bytes(world, ship_index, side_id)?;
                    let frame = bytes.to_vec();
                    out.offer(conn, &frame, Category::Other);
                    self.counters.ship_exports += 1;
                }
            }
        }
        // Stale-export expiry: a cached identity not seen this tick belongs to a
        // ship that left the world (`Server.Broadcast.cs:1899-1900`).
        let generation = self.generation;
        let before = self.export_cache.len();
        self.export_cache
            .retain(|entry| entry.generation == generation);
        self.counters.stale_exports_pruned += (before - self.export_cache.len()) as u64;
        self.identity_audiences.end();
        Ok(())
    }

    // ── 2. mine identity sweep ────────────────────────────────────────────

    /// `SweepCrossSideMineExports` (`Server.Broadcast.cs:2096-2154`).
    pub fn sweep_mine_exports(
        &mut self,
        world: &World,
        out: &mut dyn Offers,
    ) -> Result<(), SchemaError> {
        self.seated_groups(world);
        if self.groups.is_empty() || !world.stage_started {
            return Ok(());
        }
        for model in &world.models {
            let ModelRef::Mine(index) = *model else {
                continue;
            };
            let mine = &world.mines[index];
            let Some(owner_side) = mine.side else {
                continue;
            };
            for slot in 0..self.groups.len() {
                let side_id = self.groups[slot].side;
                if side_id == owner_side {
                    continue;
                }
                if !mine.vis.seen_by_side(side_id) {
                    continue;
                }
                for conn_index in 0..self.groups[slot].conns.len() {
                    let conn = self.groups[slot].conns[conn_index];
                    if !self.mine_sent.add((conn, mine.id)) {
                        continue;
                    }
                    // `PeerInMission` is trivially true for a single-mission
                    // world: every seated peer's ship lives in the mission whose
                    // sectors contain the mine.
                    let record = MineRecord {
                        p0: mine.position,
                        time0: world.tick as u32,
                        mine_id: mine.id,
                        export_f: true,
                        cluster_id: mine.sector as i16,
                        mine_type_id: mine.type_id,
                        launcher_id: mine.launcher.unwrap_or(NA),
                        side_id: owner_side,
                        fraction: percent(mine.fraction),
                        create_now: true,
                    };
                    let out_buf = self.scratch.message(encode::size::MINE_EXPORT);
                    let len = encode::mine_export(out_buf, record)?;
                    self.offer_message(out, conn, len);
                    self.counters.mine_exports += 1;
                }
            }
        }
        Ok(())
    }

    // ── 3. static discovery sweep ─────────────────────────────────────────

    /// `SweepCrossSideDiscoveryExports` (`Server.Broadcast.cs:2188-2293`): per
    /// sector and seeing side, C#'s exact order (warps → rocks → model list).
    pub fn sweep_discovery_exports(
        &mut self,
        world: &World,
        out: &mut dyn Offers,
    ) -> Result<(), SchemaError> {
        self.discovery_audiences
            .begin(self.discovery_sent.removal_version());
        self.seated_groups(world);
        if self.groups.is_empty() {
            self.discovery_audiences.end();
            return Ok(());
        }
        for group in &self.groups {
            self.discovery_audiences
                .set_audience(group.side, &group.conns, 0, 0);
        }
        if !world.stage_started {
            self.discovery_audiences.end();
            return Ok(());
        }
        let sectors = sector_count(world);
        for sector in 0..sectors {
            for slot in 0..self.groups.len() {
                let side_id = self.groups[slot].side;
                // warps (`sector.Warps` order)
                for index in 0..world.warps.len() {
                    if world.warps[index].data.cluster_id as usize != sector {
                        continue;
                    }
                    let warp = &world.warps[index];
                    if !warp.vis.seen_by_side(side_id) {
                        continue;
                    }
                    self.fill_recipients(
                        1,
                        i64::from(warp.data.warp_id),
                        side_id,
                        warp.data.warp_id,
                        world.tick,
                    );
                    let mut packet: Option<Vec<u8>> = None;
                    for recipient_index in 0..self.recipients_buf.len() {
                        let conn = self.recipients_buf[recipient_index];
                        if !self.discovery_sent.add((conn, OT_WARP, warp.data.warp_id)) {
                            continue;
                        }
                        if packet.is_none() {
                            packet = Some(self.warp_discovery_packet(world, index, side_id)?);
                        }
                        out.offer(conn, packet.as_deref().unwrap(), Category::Other);
                        self.counters.discovery_packets += 1;
                    }
                }
                // mineable rocks (`sector.Mineable` order)
                for index in 0..world.asteroids.len() {
                    let rock = &world.asteroids[index];
                    if rock.data.cluster_id as usize != sector {
                        continue;
                    }
                    if !rock.vis.seen_by_side(side_id) {
                        continue;
                    }
                    self.fill_recipients(
                        1,
                        i64::from(rock.data.asteroid_id),
                        side_id,
                        rock.data.asteroid_id,
                        world.tick,
                    );
                    for recipient_index in 0..self.recipients_buf.len() {
                        let conn = self.recipients_buf[recipient_index];
                        if !self
                            .discovery_sent
                            .add((conn, OT_ASTEROID, rock.data.asteroid_id))
                        {
                            continue;
                        }
                        let packet = self.asteroid_discovery_packet(world, index, conn, side_id)?;
                        out.offer(conn, &packet, Category::Other);
                        self.counters.discovery_packets += 1;
                    }
                }
                // the sector's model list: probes and treasures
                for model in &world.models {
                    match *model {
                        ModelRef::Probe(index) => {
                            let probe = &world.probes[index];
                            if probe.sector != sector || !probe.vis.seen_by_side(side_id) {
                                continue;
                            }
                            self.fill_recipients(
                                1,
                                i64::from(probe.id),
                                side_id,
                                probe.id,
                                world.tick,
                            );
                            let mut packet: Option<Vec<u8>> = None;
                            for recipient_index in 0..self.recipients_buf.len() {
                                let conn = self.recipients_buf[recipient_index];
                                if !self.discovery_sent.add((conn, OT_PROBE, probe.id)) {
                                    continue;
                                }
                                if packet.is_none() {
                                    packet = Some(self.probe_discovery_packet(world, index)?);
                                }
                                out.offer(conn, packet.as_deref().unwrap(), Category::Other);
                                self.counters.discovery_packets += 1;
                            }
                        }
                        ModelRef::Treasure(index) => {
                            let treasure = &world.treasures[index];
                            if treasure.sector != sector || !treasure.vis.seen_by_side(side_id) {
                                continue;
                            }
                            self.fill_recipients(
                                1,
                                i64::from(treasure.id),
                                side_id,
                                treasure.id,
                                world.tick,
                            );
                            let mut packet: Option<Vec<u8>> = None;
                            for recipient_index in 0..self.recipients_buf.len() {
                                let conn = self.recipients_buf[recipient_index];
                                if !self.discovery_sent.add((conn, OT_TREASURE, treasure.id)) {
                                    continue;
                                }
                                if packet.is_none() {
                                    packet = Some(self.treasure_packet(world, index)?);
                                }
                                out.offer(conn, packet.as_deref().unwrap(), Category::Other);
                                self.counters.discovery_packets += 1;
                            }
                        }
                        _ => {}
                    }
                }
            }
        }
        self.discovery_audiences.end();
        Ok(())
    }

    /// `DiscoveryPacket` (`Server.Broadcast.cs:2299-2310`): the OT_warp export
    /// followed by `OBJECT_SPOTTED(6)` carrying the side's last spotter.
    fn warp_discovery_packet(
        &mut self,
        world: &World,
        index: usize,
        side_id: i16,
    ) -> Result<Vec<u8>, SchemaError> {
        let warp = &world.warps[index];
        let (ot, oid) = warp.vis.last_spotter_for(side_id);
        self.scratch.begin_packet();
        let buf = self.scratch.message(encode::size::WARP_EXPORT);
        let len = encode::warp_export(buf, warp.data)?;
        self.scratch.stage(len);
        let buf = self.scratch.message(encode::size::OBJECT_SPOTTED);
        let len = encode::object_spotted(buf, OT_WARP as i16, warp.data.warp_id, ot, oid)?;
        self.scratch.stage(len);
        Ok(self.scratch.pack().to_vec())
    }

    /// `AsteroidDiscoveryPacket` (`Server.Broadcast.cs:2319-2341`): the rock's
    /// export, the building effect when this peer has not been told it yet, and
    /// `OBJECT_SPOTTED` for a special (non-plain-buildable) rock.
    fn asteroid_discovery_packet(
        &mut self,
        world: &World,
        index: usize,
        conn: u32,
        side_id: i16,
    ) -> Result<Vec<u8>, SchemaError> {
        let rock = &world.asteroids[index];
        self.scratch.begin_packet();
        let buf = self.scratch.message(encode::size::ASTEROID_EXPORT);
        let len = encode::asteroid_export(buf, rock.data)?;
        self.scratch.stage(len);
        if let Some(effect) = rock.building_effect
            && self.building_effect_sent.add((conn, rock.data.asteroid_id))
        {
            let record = crate::wire::export::BuildingEffectRecord {
                time_start: effect.time_start_ms,
                radius_asteroid: effect.radius_asteroid,
                radius_station: effect.radius_station,
                position_start: effect.position_start,
                position_stop: effect.position_stop,
                cluster_id: effect.cluster_id,
                asteroid_id: effect.asteroid_id,
                color_r: effect.color[0],
                color_g: effect.color[1],
                color_b: effect.color[2],
                color_a: effect.color[3],
            };
            let buf = self.scratch.message(encode::size::BUILDING_EFFECT);
            let len = encode::building_effect_export(buf, record)?;
            self.scratch.stage(len);
        }
        // `(capabilities & ~c_aabmBuildable) != 0` with `c_aabmBuildable = 0x08`
        // (`Server.Broadcast.cs:2329`, `igc.h:765`).
        if (rock.data.aabm_capabilities & !0x08) != 0 {
            let (ot, oid) = rock.vis.last_spotter_for(side_id);
            let buf = self.scratch.message(encode::size::OBJECT_SPOTTED);
            let len =
                encode::object_spotted(buf, OT_ASTEROID as i16, rock.data.asteroid_id, ot, oid)?;
            self.scratch.stage(len);
        }
        Ok(self.scratch.pack().to_vec())
    }

    /// `ProbeDiscoveryPacket` (`Server.Broadcast.cs:2347-2355`).
    fn probe_discovery_packet(
        &mut self,
        world: &World,
        index: usize,
    ) -> Result<Vec<u8>, SchemaError> {
        let probe = &world.probes[index];
        let (ot, oid) = probe.target.unwrap_or((NA, NA));
        let record = ProbeRecord {
            p0: probe.position,
            time0: world.tick as u32,
            probe_id: probe.id,
            export_f: true,
            probe_type_id: probe.type_id,
            side_id: probe.side.unwrap_or(NA),
            cluster_id: probe.sector as i16,
            ship_id: probe.launcher.unwrap_or(NA),
            ot_target: ot,
            oid_target: oid,
            create_now: true,
        };
        let buf = self.scratch.message(encode::size::PROBE_EXPORT);
        let len = encode::probe_export(buf, record)?;
        self.scratch.begin_packet();
        self.scratch.stage(len);
        Ok(self.scratch.pack().to_vec())
    }

    /// The treasure's `TREASURE(28)` spawn (`Server.Broadcast.cs:2282`;
    /// `Treasure.ExportData`, `Treasure.cs:47-51`).
    fn treasure_packet(&mut self, world: &World, index: usize) -> Result<Vec<u8>, SchemaError> {
        let treasure = &world.treasures[index];
        let buf = self.scratch.message(encode::size::TREASURE);
        let len = encode::treasure_spawn(
            buf,
            treasure.p0,
            treasure.v0,
            treasure.lifespan,
            treasure.time0,
            treasure.id,
            treasure.id,
            treasure.sector as i16,
            treasure.amount,
            treasure.treasure_code,
        )?;
        self.scratch.begin_packet();
        self.scratch.stage(len);
        Ok(self.scratch.pack().to_vec())
    }

    // ── 4. cross-side ship status (gate ON) ───────────────────────────────

    /// `SweepCrossSideShipStatuses` (`Server.Broadcast.cs:2480-2572`) with
    /// `broadcast.shipStatusChangeGate` ON: `StatusGateCrossSide`
    /// (`Server.ShipStatusGate.cs:272-320`).
    pub fn sweep_ship_statuses(
        &mut self,
        world: &World,
        out: &mut dyn Offers,
    ) -> Result<(), SchemaError> {
        if !self.config.status_change_gate {
            return Ok(());
        }
        self.status_audiences.begin(0);
        self.seated_groups(world);
        if self.groups.is_empty() || !world.stage_started {
            self.status_audiences.end();
            return Ok(());
        }
        for group in &self.groups {
            self.status_audiences.set_audience(
                group.side,
                &group.conns,
                self.config.status_refresh_ticks as usize,
                0,
            );
        }
        for model in &world.models {
            let ModelRef::Ship(ship_index) = *model else {
                continue;
            };
            let ship = &world.ships[ship_index];
            if !ship.alive {
                continue;
            }
            let Some(own_side) = ship.side else {
                continue;
            };
            let ship_sector = ship.sector as i16;
            for slot in 0..self.groups.len() {
                let side_id = self.groups[slot].side;
                if side_id == own_side {
                    continue;
                }
                let now_seen = ship.vis.seen_by_side(side_id);
                let key = (side_id, ship.id);
                let was_seen = self
                    .status_seen
                    .iter()
                    .find(|(k, _)| *k == key)
                    .map(|(_, v)| *v)
                    .unwrap_or(false);
                if now_seen != was_seen {
                    // The spotted/hidden edge always goes out (the content's
                    // Unknown bit flips, so the comparison would fire anyway).
                    self.set_status_seen(key, now_seen);
                    let content = StatusContent::cross_side(ship, ship_sector, now_seen);
                    self.set_last_status(key, (content, world.tick));
                    let packet = self.status_packet(ship, ship_sector, now_seen)?;
                    for conn_index in 0..self.groups[slot].conns.len() {
                        let conn = self.groups[slot].conns[conn_index];
                        out.offer(conn, &packet, Category::Other);
                        self.set_status_tick((conn, ship.id), world.tick);
                        self.counters.status_packets += 1;
                    }
                    continue;
                }
                if !now_seen {
                    // Hidden and unchanged: the side already has the hidden copy.
                    continue;
                }
                let content = StatusContent::cross_side(ship, ship_sector, true);
                let committed = match self
                    .last_status_by_side
                    .iter()
                    .find(|(k, _)| *k == key)
                    .map(|(_, v)| *v)
                {
                    Some((sent, _)) if sent == content => None,
                    _ => Some(world.tick),
                };
                let committed_tick = match committed {
                    Some(_) => {
                        self.set_last_status(key, (content, world.tick));
                        let packet = self.status_packet(ship, ship_sector, true)?;
                        for conn_index in 0..self.groups[slot].conns.len() {
                            let conn = self.groups[slot].conns[conn_index];
                            out.offer(conn, &packet, Category::Other);
                            self.set_status_tick((conn, ship.id), world.tick);
                            self.counters.status_packets += 1;
                        }
                        continue;
                    }
                    None => self
                        .last_status_by_side
                        .iter()
                        .find(|(k, _)| *k == key)
                        .map(|(_, (_, tick))| *tick)
                        .unwrap_or(0),
                };
                // The side's copy is unchanged; repair only peers that never
                // received THIS copy, bounded by the phase rotation.
                self.fill_recipients(2, i64::from(ship.id), side_id, ship.id, world.tick);
                for recipient_index in 0..self.recipients_buf.len() {
                    let conn = self.recipients_buf[recipient_index];
                    let last = self
                        .status_tick
                        .iter()
                        .find(|(k, _)| *k == (conn, ship.id))
                        .map(|(_, t)| *t)
                        .unwrap_or(-1);
                    if last >= committed_tick {
                        continue;
                    }
                    let packet = self.status_packet(ship, ship_sector, true)?;
                    out.offer(conn, &packet, Category::Other);
                    self.set_status_tick((conn, ship.id), world.tick);
                    self.counters.status_packets += 1;
                }
            }
        }
        self.status_audiences.end();
        Ok(())
    }

    fn set_status_seen(&mut self, key: (i16, i16), value: bool) {
        match self.status_seen.iter_mut().find(|(k, _)| *k == key) {
            Some(entry) => entry.1 = value,
            None => self.status_seen.push((key, value)),
        }
    }

    fn set_status_tick(&mut self, key: (u32, i16), value: i64) {
        match self.status_tick.iter_mut().find(|(k, _)| *k == key) {
            Some(entry) => entry.1 = value,
            None => self.status_tick.push((key, value)),
        }
    }

    fn set_last_status(&mut self, key: (i16, i16), value: (StatusContent, i64)) {
        match self.last_status_by_side.iter_mut().find(|(k, _)| *k == key) {
            Some(entry) => entry.1 = value,
            None => self.last_status_by_side.push((key, value)),
        }
    }

    /// `PackCrossSideStatus` (`Server.BroadcastBuffers.cs:162-169`).
    fn status_packet(
        &mut self,
        ship: &Ship,
        sector_id: i16,
        spotted: bool,
    ) -> Result<Vec<u8>, SchemaError> {
        let content = StatusContent::cross_side(ship, sector_id, spotted);
        let buf = self.scratch.message(encode::size::SHIP_STATUS);
        let len = encode::ship_status(
            buf,
            ship.id,
            content.hull_id,
            content.sector_id,
            content.station_id,
            content.parent_id,
            content.flags,
        )?;
        self.scratch.begin_packet();
        self.scratch.stage(len);
        Ok(self.scratch.pack().to_vec())
    }

    // ── 5. station first-sight identity ───────────────────────────────────

    /// `ExportDiscoveredStations` (`Server.Research.cs:16-55`), the identity half
    /// of the stations step: a station one side currently sees is instantiated
    /// once per (peer, station, type) together with its `OBJECT_SPOTTED(6)`, and
    /// a side that still owes the consumed-rock retirement gets the
    /// `ASTEROID_DESTROYED(86)` first. The caller gates the cadence
    /// (`TickIndex % c_nPassesPerUpdate == 0` or a join-dirty side,
    /// `Server.Broadcast.cs:2671-2684`); the `STATIONS_UPDATE(57)` health batch
    /// itself is RS-H63's periodic step.
    pub fn sweep_station_identities(
        &mut self,
        world: &mut World,
        side_id: i16,
        conns: &[u32],
        visible: &[usize],
        out: &mut dyn Offers,
    ) -> Result<(), SchemaError> {
        for &station_index in visible {
            let station = &world.stations[station_index];
            let stale_rock =
                station.consumed_asteroid.is_some() && station.stale_rock_sides.contains(&side_id);
            let mut packet: Option<Vec<u8>> = None;
            let mut recipients = 0u32;
            for &peer in conns {
                if !self.station_identity_sent.add((
                    peer,
                    station.data.station_id,
                    station.data.station_type_id,
                )) {
                    continue;
                }
                if packet.is_none() {
                    let (ot, oid) = station.vis.last_spotter_for(side_id);
                    self.scratch.begin_packet();
                    if stale_rock {
                        let consumed = station.consumed_asteroid.unwrap_or(NA);
                        let buf = self.scratch.message(encode::size::ASTEROID_DESTROYED);
                        let len = encode::asteroid_destroyed_gone(
                            buf,
                            station.data.cluster_id,
                            consumed,
                        )?;
                        self.scratch.stage(len);
                    }
                    let buf = self.scratch.message(encode::size::STATION_EXPORT);
                    let len = encode::station_export(buf, station.data)?;
                    self.scratch.stage(len);
                    let buf = self.scratch.message(encode::size::OBJECT_SPOTTED);
                    let len = encode::object_spotted(
                        buf,
                        OT_STATION as i16,
                        station.data.station_id,
                        ot,
                        oid,
                    )?;
                    self.scratch.stage(len);
                    packet = Some(self.scratch.pack().to_vec());
                }
                out.offer(peer, packet.as_deref().unwrap(), Category::Other);
                recipients += 1;
                self.counters.station_identities += 1;
            }
            if recipients > 0 && stale_rock {
                // `station.StaleRockSides.Remove(sideId)` — that side no longer
                // owes the retirement.
                world.stations[station_index]
                    .stale_rock_sides
                    .retain(|&s| s != side_id);
            }
        }
        Ok(())
    }

    // ── 6. join-time refresh ──────────────────────────────────────────────

    /// `AnnouncePlayerToMission` (`Server.Broadcast.cs:1983-1997`, the native
    /// `SendPlayerInfo` audience `GetGroupMission()`, `FedSrv.CPP:2129-2131`):
    /// build one `PLAYERINFO(10)` and send it to every seated peer of the
    /// mission except the subject's own connection, latched per (recipient,
    /// ship id).
    pub fn announce_player_to_mission(
        &mut self,
        world: &World,
        ship_index: usize,
        is_side: i16,
        score: MissionScore,
        out: &mut dyn Offers,
    ) -> Result<(), SchemaError> {
        let ship = &world.ships[ship_index];
        let fields = self.player_info_fields(world, ship_index, is_side, score);
        let buf = self.scratch.message(encode::size::PLAYER_INFO);
        let len = encode::player_info(buf, &fields)?;
        self.scratch.begin_packet();
        self.scratch.stage(len);
        let frame = self.scratch.pack().to_vec();
        for peer in &world.peers {
            if peer.ship == ship_index || !world.ships[peer.ship].alive {
                continue;
            }
            if !self.player_info_sent.add((peer.conn, ship.id)) {
                continue;
            }
            out.offer(peer.conn, &frame, Category::Other);
            self.counters.player_infos += 1;
        }
        Ok(())
    }

    fn player_info_fields(
        &self,
        world: &World,
        ship_index: usize,
        is_side: i16,
        score: MissionScore,
    ) -> PlayerInfoFields {
        let ship = &world.ships[ship_index];
        let name = self.ship_name(world, ship);
        PlayerInfoFields {
            name,
            money: 0,
            is_side,
            ship_id: ship.id,
            pilot_type: ship.pilot_type,
            dtid_drone: if ship.npc {
                ship.drone_type_id.filter(|&id| id >= 0).unwrap_or(0)
            } else {
                NA
            },
            experience: ship.kill_bonus,
            kills: if ship.npc { 0 } else { score.kills },
            ejections: if ship.npc { 0 } else { score.ejections },
            deaths: if ship.npc { 0 } else { score.deaths },
            rank: if ship.npc { 0 } else { score.rank },
        }
    }

    /// `SendStatusDumpToJoiner` (`Server.ShipStatusGate.cs:407-472`), the native
    /// join dump of `fsmission.cpp:4303-4323`: every ship on the joiner's own side
    /// (own-side copy) and every other side's ship the joiner's side currently
    /// sees (spotted copy), packed in `FedPacket.MaxMessagesPerPacket` batches.
    /// An unseen enemy is skipped — nothing about it may leak. Returns the number
    /// of status messages sent.
    pub fn send_status_dump_to_joiner(
        &mut self,
        world: &World,
        conn: u32,
        ship_index: usize,
        out: &mut dyn Offers,
    ) -> Result<usize, SchemaError> {
        if !self.config.status_change_gate || !world.stage_started {
            return Ok(0);
        }
        let join_ship = &world.ships[ship_index];
        let Some(join_side) = join_ship.side.filter(|&s| s >= 0) else {
            return Ok(0);
        };
        self.scratch.begin_packet();
        let mut messages = 0usize;
        let mut staged = 0usize;
        for model in &world.models {
            let ModelRef::Ship(other_index) = *model else {
                continue;
            };
            let other = &world.ships[other_index];
            if !other.alive || other_index == ship_index {
                continue;
            }
            let Some(ship_side) = other.side.filter(|&s| s >= 0) else {
                continue;
            };
            let content = if ship_side == join_side {
                // The own-side copy: the subject's LiveShip sector, or its own
                // for an NPC (`SendStatusDumpToJoiner`).
                let sector = world
                    .peer_of_ship(other_index)
                    .map(|p| p.sector as i16)
                    .unwrap_or(other.sector as i16);
                StatusContent {
                    hull_id: other.hull_id,
                    sector_id: sector,
                    station_id: other.station_id.unwrap_or(NA),
                    parent_id: NA,
                    flags: encode::status_bitfield(
                        if other.station_id.is_some() {
                            STATE_DOCKED
                        } else {
                            STATE_FLYING
                        },
                        false,
                        false,
                    ),
                }
            } else if other.vis.seen_by_side(join_side) {
                StatusContent::cross_side(other, other.sector as i16, true)
            } else {
                continue;
            };
            if ship_side == join_side {
                // Record the delivery on the path that owns the ship.
                if world.peer_of_ship(other_index).is_some() {
                    self.set_status_tick((conn, other.id), world.tick);
                }
            } else {
                self.set_status_tick((conn, other.id), world.tick);
            }
            let buf = self.scratch.message(encode::size::SHIP_STATUS);
            let len = encode::ship_status(
                buf,
                other.id,
                content.hull_id,
                content.sector_id,
                content.station_id,
                content.parent_id,
                content.flags,
            )?;
            self.scratch.stage(len);
            messages += 1;
            staged += 1;
            if staged == MAX_MESSAGES_PER_PACKET {
                let frame = self.scratch.pack().to_vec();
                out.offer(conn, &frame, Category::Other);
                self.scratch.begin_packet();
                staged = 0;
            }
        }
        if staged != 0 {
            let frame = self.scratch.pack().to_vec();
            out.offer(conn, &frame, Category::Other);
        }
        self.counters.status_packets += messages as u64;
        Ok(messages)
    }

    // ── 7. removal and fresh-ship expiry ──────────────────────────────────

    /// A peer left (`Server.Lifecycle.cs:2468-2480`): every latch keyed by the
    /// recipient is freed — identity, mine, discovery, building-effect, station
    /// identity, PLAYERINFO and the per-pair status deliveries — while the
    /// subject-dimension entries of other peers survive.
    pub fn on_peer_removed(&mut self, conn: u32) {
        self.identity_sent.remove_where(|&(c, _)| c != conn);
        self.mine_sent.remove_where(|&(c, _)| c != conn);
        self.discovery_sent.remove_where(|&(c, _, _)| c != conn);
        self.building_effect_sent.remove_where(|&(c, _)| c != conn);
        self.station_identity_sent
            .remove_where(|&(c, _, _)| c != conn);
        self.player_info_sent.remove_where(|&(c, _)| c != conn);
        self.status_tick.retain(|((c, _), _)| *c != conn);
    }

    /// A ship left the world: its cross-side identity latch and its per-pair
    /// status deliveries are dropped (the `TestInvalidateClashLatches` shape of
    /// the P648/removal drops, `Server.Combat.cs:551`). The per-(side, ship)
    /// `_crossSideShipStatusSeen` flag is NOT dropped — C# keeps it, which is
    /// why a fresh ship reusing an id and still unseen by a side produces the
    /// hidden edge (parity, not a tidy-up).
    pub fn on_ship_removed(&mut self, ship_id: i16) {
        self.identity_sent.remove_where(|&(_, id)| id != ship_id);
        self.status_tick.retain(|((_, id), _)| *id != ship_id);
    }

    /// `AnnounceFreshShip` (`Server.Broadcast.cs:2008-2024`): a genuinely NEW
    /// ship reusing an id drops the old id's PLAYERINFO latches
    /// (`_playerInfoSent.RemoveWhere`) and every side's committed status copy
    /// (`DropShipStatusContent`), so the new ship's status content is never
    /// suppressed. Exactly those two drops — the seen flags survive, as in C#.
    pub fn on_fresh_ship(&mut self, ship_id: i16) {
        self.player_info_sent.remove_where(|&(_, id)| id != ship_id);
        self.last_status_by_side
            .retain(|((_, id), _)| *id != ship_id);
    }
}

/// `FedPacket.MaxMessagesPerPacket` (`src/Allegiance.Core/Wire/FedPacket.cs`,
/// the `c_maxMessagesPerPacket` cap).
pub const MAX_MESSAGES_PER_PACKET: usize = 256;

/// `CompactQuant.Percent` (`src/Allegiance.Core/Wire/Compact/Quant.cs`): the
/// div-240 quantization the mine/probe exports use for a fraction.
pub fn percent(value: f32) -> u8 {
    // `(double)f * 240.0 + 0.5`, truncating, clamped to 0..=240
    // (`CompactQuant.Percent`, `src/Allegiance.Core/Wire/Compact/Quant.cs:20-26`).
    let scaled = f64::from(value) * 240.0 + 0.5;
    if scaled < 0.0 {
        return 0;
    }
    if scaled >= 241.0 {
        return 240;
    }
    scaled as u8
}

/// Distinct sectors among the world's models (the position a model's sector
/// index may take).
fn sector_count(world: &World) -> usize {
    let mut max = 0usize;
    for model in &world.models {
        let sector = match *model {
            ModelRef::Ship(i) => world.ships[i].sector,
            ModelRef::Mine(i) => world.mines[i].sector,
            ModelRef::Probe(i) => world.probes[i].sector,
            ModelRef::Treasure(i) => world.treasures[i].sector,
            ModelRef::Dead => continue,
        };
        max = max.max(sector + 1);
    }
    for warp in &world.warps {
        max = max.max(warp.data.cluster_id as usize + 1);
    }
    for rock in &world.asteroids {
        max = max.max(rock.data.cluster_id as usize + 1);
    }
    max
}
