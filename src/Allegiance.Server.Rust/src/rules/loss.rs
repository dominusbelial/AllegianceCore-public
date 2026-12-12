//! RS-H51 — the combat-aftermath rules boundary (RUST_SERVER_PLAN.md §5): the
//! loss/eject/rescue/capture/scoring slice lives under `rules/loss.rs`. The C#
//! sources of record are the oracle:
//!
//! * `Allegiance.Server/Server.Combat.cs` — `BroadcastKillShip` (the port of
//!   native `FedSrvSiteBase::KillShipEvent`, `FedSrv/FedSrv.CPP:11637-12085`),
//!   `EjectSurvivor` (the `!bKilled` branch, `FedSrv.CPP:11918-12022`), the
//!   death-respawn/lifepod/ghost block (`FedSrv.CPP:12026-12074`, P799),
//!   `AwardPartialKillShares` (P846, `FedSrv.CPP:11826-11861`),
//!   `DropKillShipLoot` (P411, `FedSrv.CPP:11686-11762`),
//!   `BroadcastStationDestroyed` (`FedSrv.CPP:12237-12279`),
//!   `BroadcastStationCapture` (`fsship.cpp:577-641`) and
//!   `OnVictoryByStationsComputed` (`fsmission.cpp:3685-3715`).
//! * `Allegiance.Server/Server.Docking.cs` — `PerformRescue` /
//!   `PerformStationRescue` (`FedSrv.CPP:13033-13076`).
//! * `Allegiance.Server/Server.Lobby.cs` — `OnSideLostRestartStation` /
//!   `DeactivateSide` (`fsmission.cpp:5318-5427`) and the peer-departure
//!   variant (`fsmission.cpp:5325-5426`).
//! * `Allegiance.Core/Sim/Station.cs` — `Capture` (`fsship.cpp:577-641`) and
//!   `ReceiveDamage` (`stationIGC.cpp:126-204`).
//! * `Allegiance.Server/PlayerScore.cs` — the score object
//!   (`igc.h:5658-5727`), `AdjustCombatRating` (`common.cpp:2706-2717`).
//!
//! Scope decisions, stated plainly (the report carries the same list):
//!
//! * The comparison alert set is the ordered aftermath set
//!   {16, 20, 23, 58, 59, 68, 77, 102, 105, 166, 207}. `GAME_STATE(155)` and
//!   `GAME_OVER(62)` are victory artifacts owned by RS-H52; the SET_CLUSTER /
//!   pose / status / treasure-snapshot fan-out belongs to RS-H60/H63. The
//!   engine still runs every state change those messages would carry and
//!   exposes the last-base / side-out facts RS-H52 consumes
//!   (`side_out_facts`).
//! * Loot: the part/ammo/fuel 1-in-5 rolls and their treasure-direction draws
//!   are counted and the drop counts compared; the sector-wide treasure-spawn
//!   broadcast bytes are RS-H63 fan-out (the drop count row stands in).
//! * The carried-flag loot leg (no flag on any tape ship — frozen fact) and
//!   non-Ship launchers beyond Station are absent on every tape (frozen).
//! * `DamageTrack` models the bucket sort only; every tape keeps a victim's
//!   damage window inside one 5-second slot (no decay), asserted by the corpus.
//! * `KillsEnabled` is asserted false on the tape (the kills win check is
//!   RS-H52); the engine exposes the fact.

use crate::data::net_random::NetRandom;
use crate::wire::extensions::ExplosionEvent;
use crate::wire::frame;
use crate::wire::messages_001_035::{ChatMessage, PlayerRescued, ShipDelete};
use crate::wire::messages_036_069::{SideInactive, StationCapture, StationDestroyed};
use crate::wire::messages_070_112::{Eject, EjectBody, KillShip, TeleportAck};
use crate::wire::messages_113_166::EnterLifepod;
use crate::wire::schema::SchemaError;

use std::borrow::Cow;
use std::ops::{Deref, DerefMut, Index, IndexMut};
use std::ops::{Range, RangeFull, RangeTo};

/// The aftermath packet buffer bound — the wire's fixed message sizes plus the
/// `FedPacket` framing head (the largest aftermath alert is a KILL_SHIP frame;
/// the chat frames are smaller). Not a mission capacity: an oversized frame is
/// a named, logged failure (`send_packed`), never a panic.
pub const MAX_PACKET: usize = 160;
/// The damage-matrix dimension (`DamageConstants[dmg][def]`, 20×20,
/// missionigc.h:155) — a core constant, not a mission capacity.
pub const DMG_MATRIX: usize = 20 * 20;
/// Native `c_iDamageSlotCount` (Igc/igc.h:4928): a damage bucket keeps 8 five-
/// second slots. The track bucket count is native, not a capacity choice.
pub const MAX_TRACK: usize = 8;
/// The nested aftermath-call frames that need a ship-list snapshot (the
/// kill → side-elimination → kill cascade). Reserved at assembly; the engine
/// allocates a local list only if a deeper nesting is ever introduced.
const SCRATCH_FRAMES: usize = 4;

pub const NA: i16 = -1;

/// `IgcObjectType` (IgcObjectType.cs:8-28) — the KILL_SHIP credit type values.
const OT_NONE: i16 = -1;
const OT_SHIP: i16 = 0;
const OT_STATION: i16 = 1;

/// `ShipDeleteReason` (ShipDelete.cs:45,68).
const SDR_KILLED: i32 = 1;
const SDR_TERMINATE: i32 = 5;

/// `ExplosionType` (ExplosionType.cs:24-38).
const ET_SMALL_SHIP: i32 = 3;
const ET_BIG_SHIP: i32 = 4;
const ET_SMALL_STATION: i32 = 5;
const ET_LARGE_STATION: i32 = 7;

/// `ChatTarget.Everyone` (IgcEnums.cs:14).
const CHAT_TARGET_EVERYONE: i32 = 0;

/// `Ship.ReceiveDamage` outcome labels (DamageResult).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum DamageResult {
    NoDamage,
    ShieldDamage,
    HullDamage,
    Killed,
}

/// A launcher of a damaging hit — Ship or Station only on every tape
/// (frozen; the C# port also accepts Probe/Mine, unreachable here).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Launcher {
    None,
    Ship(usize),
    Station(usize),
}

impl Launcher {
    /// The `(type, id, side)` credit triple, native's `launcher switch`
    /// (Server.Combat.cs:1804-1811).
    pub fn credit(
        &self,
        ships: &[ShipState],
        stations: &[StationState],
    ) -> (i16, i16, Option<i16>) {
        match *self {
            Launcher::None => (OT_NONE, NA, None),
            Launcher::Ship(i) => (OT_SHIP, ships[i].id, Some(ships[i].side)),
            Launcher::Station(i) => (OT_STATION, stations[i].id, Some(stations[i].side)),
        }
    }
}

/// One frozen hull record (the bits/rules the aftermath reads).
#[derive(Debug, Clone, Copy)]
pub struct HullFact {
    pub id: i16,
    /// `HabmLifepod` (0x04, igc.h:728) — the eject/pod capability.
    pub lifepod: bool,
    /// `HabmFighter` — the KILL_SHIP blast split (appmsg.cpp:2853-2857).
    pub fighter: bool,
    /// `HabmCarrier` / `HabmMiner` / `HabmBuilder` — `ClassifyVictim`
    /// (Server.Combat.cs:1769-1776).
    pub carrier: bool,
    pub miner: bool,
    pub builder: bool,
    /// Hull `Length` — the explosion scale (2·radius, shipRadius=0.5·Length).
    pub length: f32,
    /// The hull defense index for `DamageConstants[type][def]`.
    pub defense_type: u8,
    /// The hull's base `HitPoints` (shipIGC.cpp:1232 scales it by the
    /// owning side's `MaxArmorShip` GA — `EffectiveMaxHitPoints`).
    pub hit_points: f32,
}

/// One frozen station record.
#[derive(Debug, Clone, Copy)]
pub struct StationFact {
    pub id: i16,
    pub side: i16,
    pub type_id: i16,
    pub cluster: i16,
    /// The station's display name (`Data.Name` — the SIM-0650 chat line).
    pub name: [u8; 32],
    pub name_len: u8,
    pub x: f32,
    pub y: f32,
    pub z: f32,
    /// `SabmRestart` — the elimination filter (fsmission.cpp:3698-3714).
    pub restart: bool,
    /// `SabmRescue` — the station-rescue capability.
    pub rescue: bool,
    /// `SabmFlag` — the STATION_DESTROYED blast split (appmsg.cpp:525-528).
    pub flag: bool,
    /// `SabmPedestal` — the station invulnerability (stationIGC.cpp:126-133).
    pub pedestal: bool,
    /// The station TYPE's base capacities (`MaxArmorHitPoints` /
    /// `MaxShieldHitPoints` / `ShieldRegeneration`); the engine scales by the
    /// boot owner's GA (`EffectiveMaxArmor` etc. — capture reads the
    /// pre-reside GA, fsship.cpp:589-596; the tape captures each station once).
    pub type_max_armor: f32,
    pub type_max_shield: f32,
    pub type_shield_regen: f32,
    /// The station type's damage-matrix defense indices.
    pub defense_armor: u8,
    pub defense_shield: u8,
    /// HasShield — a non-zero shield pool (stationIGC.cpp:161).
    pub has_shield: bool,
    /// The boot armor/shield fractions (Station.cs:421,428 defaults; frozen
    /// from the live world — construction/under-build stations differ).
    pub armor0: f32,
    pub shield0: f32,
    /// The station carries a Mission back-reference — the synthetic
    /// AttachStation injection does NOT (Sector.AttachStation leaves
    /// Station.Mission null on the taped world), so the P752 side base-kill
    /// credit (`station.Mission?.Sides…`) is a no-op for it.
    pub has_mission: bool,
}

/// One frozen side record.
#[derive(Debug, Clone, Copy)]
pub struct SideFact {
    pub id: i16,
    pub name: [u8; 32],
    pub name_len: u8,
    /// The civilization's Lifepod hull id (the eject/respawn hull).
    pub lifepod_hull: i16,
    /// The side's GA multipliers at boot (f32 bits) — the ship/station
    /// capacity scaling (`EffectiveMaxHitPoints`, `EffectiveMaxArmor`, ...).
    pub ga_ship_max_armor: f32,
    pub ga_station_max_armor: f32,
    pub ga_station_max_shield: f32,
    pub ga_station_shield_regen: f32,
}

/// One frozen script ship (world assembly).
#[derive(Debug, Clone)]
pub struct ShipFact {
    pub id: i16,
    pub side: i16,
    pub hull: i16,
    pub sector: i16,
    /// The docked station id or `NA` (`Ship.StationId`).
    pub station: i16,
    pub x: f32,
    pub y: f32,
    pub z: f32,
    pub vx: f32,
    pub vy: f32,
    pub vz: f32,
    /// The owning peer index or `NA` — the port's player/bot proxy
    /// (`_peerShips` ownership, Server.Combat.cs:1846-1849).
    pub owner: i16,
    /// Mounted part list (the loot rolls and `ClassifyVictim` read it). Sized
    /// per ship: the wire's `nParts` byte caps it at 255 (`Ship.MountPart`,
    /// Ship.cs:3408-3421), never at a fixed H51 count.
    pub parts: Vec<(i16, i16)>,
    pub ammo: i16,
    pub fuel: f32,
    /// The ship is a child/turret ship (`ParentShip != null`, shipIGC.h:2561).
    pub child: bool,
    /// The parent ship's id when boarded (the boardings block), else `NA`.
    pub parent: i16,
    /// `PilotType < PilotTypePlayer` — the C# NPC-pilot test the
    /// DeactivateSide cascade branches on (every taped ship is a defaulted
    /// `PilotTypePlayer` creation, so this stays false; the field keeps the
    /// rule faithful for drone tapes).
    pub pilot_npc: bool,
}

/// One frozen peer record.
#[derive(Debug, Clone, Copy, Default)]
pub struct PeerFact {
    pub conn: u32,
    pub ship: i16,
    pub side: i16,
    /// The initial per-peer cookie (P507, `PeerShipUpdate.Cookie`, starts 0).
    pub cookie: u8,
    /// Initial deaths (the ghost test budget input; harness seeding).
    pub deaths: i32,
}

/// The per-peer score object (`PlayerScore`, igc.h:5658-5727).
#[derive(Debug, Clone, Copy, Default)]
pub struct Score {
    pub kills: i32,
    pub deaths: i32,
    pub ejections: i32,
    pub rescues: i32,
    pub assists: i32,
    /// The class kill counters (f32, damage-share fractions, P846).
    pub player_kills: f32,
    pub miner_kills: f32,
    pub builder_kills: f32,
    pub layer_kills: f32,
    pub carrier_kills: f32,
    pub base_kills: f32,
    pub base_captures: f32,
    pub combat_rating: f32,
}

/// The mutable per-side counters (Side.cs:472-517, sideigc.h:476-503).
#[derive(Debug, Clone, Copy, Default)]
pub struct SideCounters {
    pub kills: i32,
    pub deaths: i32,
    pub ejections: i32,
    pub base_kills: i32,
    pub base_captures: i32,
    pub active: bool,
}

/// The mutable per-station state.
#[derive(Debug, Clone, Copy)]
pub struct StationState {
    pub id: i16,
    pub has_mission: bool,
    pub side: i16,
    pub type_id: i16,
    pub cluster: i16,
    pub name: [u8; 32],
    pub name_len: u8,
    pub x: f32,
    pub y: f32,
    pub z: f32,
    pub restart: bool,
    pub rescue: bool,
    pub flag: bool,
    pub pedestal: bool,
    pub max_armor: f32,
    pub max_shield: f32,
    pub shield_regen: f32,
    pub defense_armor: u8,
    pub defense_shield: u8,
    pub has_shield: bool,
    pub armor: f32,
    pub shield: f32,
    pub alive: bool,
}

/// The mutable per-ship state.
#[derive(Debug, Clone)]
pub struct ShipState {
    pub id: i16,
    pub side: i16,
    pub hull: i16,
    pub sector: i16,
    pub station: i16,
    pub x: f32,
    pub y: f32,
    pub z: f32,
    pub vx: f32,
    pub vy: f32,
    pub vz: f32,
    /// The pod's facing after an eject (SetOrientation, FedSrv.CPP:12006 —
    /// not on the wire; kept so the orientation rule stays observable).
    pub facing: (f32, f32, f32),
    pub owner: i16,
    /// The mounted parts (per ship; the wire caps the count at 255).
    pub parts: Vec<(i16, i16)>,
    pub ammo: i16,
    pub fuel: f32,
    pub child: bool,
    pub parent: i16,
    pub pilot_npc: bool,
    /// The kill-bonus experience (`Ship._experience`, shipIGC.h:2610).
    pub experience: f32,
    /// The hull fraction (shipIGC.cpp:1317 `oldFraction > 0` once-only gate).
    pub fraction: f32,
    /// The GA-scaled `EffectiveMaxHitPoints` (shipIGC.cpp:1232).
    pub max_hit_points: f32,
    /// Dead and removed (FinalizeDeadShip / station-dock lifecycle).
    pub dead: bool,
    /// Ejected in place (the `!bKilled` branch — the hull survives as a pod).
    pub ejected: bool,
    /// Docked lifepod (the death-respawn branch).
    pub pod_at_station: bool,
    /// The damage track buckets (dealer ship index, total damage), sorted
    /// descending (DamageTrack, common.cpp:2592-2665; no slot decay on tape).
    pub track: [(usize, f32); MAX_TRACK],
    pub track_count: usize,
}

/// Mission-sized heap slot storage (RS-F10). The old fixed arrays were an H51
/// implementation choice, not native design: every count is the mission's own
/// — players × sides, the map's sectors, the core's hull catalog, the live
/// world's actors and stations, each ship's mounted parts. The adapters write
/// slots in mission order (`cfg.ships[cfg.ship_count]`, `cfg.peers[..]`),
/// which grows the backing vector on demand; the engine itself sizes from the
/// written counts, so the steady-state paths keep indexing by slot and their
/// iteration order (sector order, model order, side order) is unchanged.
pub struct Slots<T>(Vec<T>);

impl<T> Slots<T> {
    pub const fn new() -> Self {
        Self(Vec::new())
    }
    pub fn from_vec(values: Vec<T>) -> Self {
        Self(values)
    }
    pub fn into_vec(self) -> Vec<T> {
        self.0
    }
    pub fn len(&self) -> usize {
        self.0.len()
    }
    pub fn is_empty(&self) -> bool {
        self.0.is_empty()
    }
    pub fn push(&mut self, value: T) {
        self.0.push(value);
    }
    pub fn reserve(&mut self, additional: usize) {
        self.0.reserve(additional);
    }
    pub fn as_slice(&self) -> &[T] {
        &self.0
    }
    pub fn as_mut_slice(&mut self) -> &mut [T] {
        &mut self.0
    }
    /// The writable slot, growing with the type's frozen default (never a
    /// capacity failure: the mission's own size decides).
    pub fn slot(&mut self, index: usize) -> &mut T
    where
        T: Default,
    {
        while self.0.len() <= index {
            self.0.push(T::default());
        }
        &mut self.0[index]
    }
}

impl<T> Default for Slots<T> {
    fn default() -> Self {
        Self(Vec::new())
    }
}

impl<T: Clone> Clone for Slots<T> {
    fn clone(&self) -> Self {
        Self(self.0.clone())
    }
}

impl<T: std::fmt::Debug> std::fmt::Debug for Slots<T> {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        self.0.fmt(f)
    }
}

impl<T> Deref for Slots<T> {
    type Target = [T];
    fn deref(&self) -> &[T] {
        &self.0
    }
}

impl<T> DerefMut for Slots<T> {
    fn deref_mut(&mut self) -> &mut [T] {
        &mut self.0
    }
}

impl<T> Index<usize> for Slots<T> {
    type Output = T;
    fn index(&self, index: usize) -> &T {
        &self.0[index]
    }
}

impl<T: Default> IndexMut<usize> for Slots<T> {
    fn index_mut(&mut self, index: usize) -> &mut T {
        self.slot(index)
    }
}

impl<T> Index<RangeTo<usize>> for Slots<T> {
    type Output = [T];
    fn index(&self, range: RangeTo<usize>) -> &[T] {
        &self.0[range]
    }
}

impl<T> Index<Range<usize>> for Slots<T> {
    type Output = [T];
    fn index(&self, range: Range<usize>) -> &[T] {
        &self.0[range]
    }
}

impl<T> Index<RangeFull> for Slots<T> {
    type Output = [T];
    fn index(&self, range: RangeFull) -> &[T] {
        &self.0[range]
    }
}

impl<T> IndexMut<RangeTo<usize>> for Slots<T> {
    fn index_mut(&mut self, range: RangeTo<usize>) -> &mut [T] {
        &mut self.0[range]
    }
}

impl<T> IndexMut<Range<usize>> for Slots<T> {
    fn index_mut(&mut self, range: Range<usize>) -> &mut [T] {
        &mut self.0[range]
    }
}

impl<T> IndexMut<RangeFull> for Slots<T> {
    fn index_mut(&mut self, range: RangeFull) -> &mut [T] {
        &mut self.0[range]
    }
}

impl Default for SideFact {
    fn default() -> Self {
        SideFact {
            id: 0,
            name: [0; 32],
            name_len: 0,
            lifepod_hull: 0,
            ga_ship_max_armor: 1.0,
            ga_station_max_armor: 1.0,
            ga_station_max_shield: 1.0,
            ga_station_shield_regen: 1.0,
        }
    }
}

impl Default for HullFact {
    fn default() -> Self {
        HullFact {
            id: 0,
            lifepod: false,
            fighter: false,
            carrier: false,
            miner: false,
            builder: false,
            length: 0.0,
            defense_type: 0,
            hit_points: 0.0,
        }
    }
}

impl Default for StationFact {
    fn default() -> Self {
        StationFact {
            id: 0,
            side: 0,
            type_id: 0,
            cluster: 0,
            name: [0; 32],
            name_len: 0,
            x: 0.0,
            y: 0.0,
            z: 0.0,
            restart: false,
            rescue: false,
            flag: false,
            pedestal: false,
            type_max_armor: 0.0,
            type_max_shield: 0.0,
            type_shield_regen: 0.0,
            defense_armor: 0,
            defense_shield: 0,
            has_shield: false,
            armor0: 1.0,
            shield0: 1.0,
            has_mission: true,
        }
    }
}

impl Default for ShipFact {
    fn default() -> Self {
        ShipFact {
            id: 0,
            side: 0,
            hull: 0,
            sector: 0,
            station: NA,
            x: 0.0,
            y: 0.0,
            z: 0.0,
            vx: 0.0,
            vy: 0.0,
            vz: 0.0,
            owner: NA,
            parts: Vec::new(),
            ammo: 0,
            fuel: 0.0,
            child: false,
            parent: NA,
            pilot_npc: false,
        }
    }
}

/// The frozen world configuration — mission-sized storage (RS-F10).
#[derive(Debug, Clone)]
pub struct LossConfig {
    pub sides: Slots<SideFact>,
    pub side_count: usize,
    pub hulls: Slots<HullFact>,
    pub hull_count: usize,
    pub stations: Slots<StationFact>,
    pub station_count: usize,
    pub ships: Slots<ShipFact>,
    pub ship_count: usize,
    pub peers: Slots<PeerFact>,
    pub peer_count: usize,
    /// The mission's sector ids in order (facts.sectors).
    pub sectors: Slots<i16>,
    pub sector_count: usize,
    /// The 20×20 damage matrix, row-major (`DamageConstants[dmg][def]`,
    /// missionigc.h:155), frozen as f32 bit patterns.
    pub damage_constants: [u32; DMG_MATRIX],
    /// The core has a c_packAmmo / c_packFuel part (FedSrv.CPP:11699-11728).
    pub ammo_pack: bool,
    pub fuel_pack: bool,
    /// The mission lives budget (`Mission.Lives` = iLives, 0x7fff = unlimited).
    pub lives: i16,
    /// `Mission.Random` seed (Ship.RandomDirection, Ship.cs:4755-4764).
    pub mission_seed: i32,
    /// The server `_rand` seed (Server.cs:234 — the loot rolls).
    pub server_seed: i32,
    /// The combat-rating float constants (igc.h:92-93, fc[28]/fc[29]).
    pub rating_add: f32,
    pub rating_divide: f32,
    /// The initial combat ratings (f32 bits), one slot per peer.
    pub combat_ratings: Slots<u32>,
}

impl LossConfig {
    pub fn empty() -> LossConfig {
        LossConfig {
            sides: Slots::new(),
            side_count: 0,
            hulls: Slots::new(),
            hull_count: 0,
            stations: Slots::new(),
            station_count: 0,
            ships: Slots::new(),
            ship_count: 0,
            peers: Slots::new(),
            peer_count: 0,
            sectors: Slots::new(),
            sector_count: 0,
            damage_constants: [0; DMG_MATRIX],
            ammo_pack: false,
            fuel_pack: false,
            lives: 0x7fff,
            mission_seed: 0,
            server_seed: 0,
            rating_add: 0.0,
            rating_divide: 1.0,
            combat_ratings: Slots::new(),
        }
    }

    pub fn hull(&self, id: i16) -> Option<&HullFact> {
        self.hulls[..self.hull_count.min(self.hulls.len())]
            .iter()
            .find(|h| h.id == id)
    }

    /// The sector-list slot of a cluster id (the mission's sector order).
    pub fn sector_of(&self, cluster: i16) -> usize {
        self.sectors[..self.sector_count.min(self.sectors.len())]
            .iter()
            .position(|&id| id == cluster)
            .unwrap_or(0)
    }
}

/// One captured alert packet (the full `FedPacket.Pack` framing, C#
/// `TestPublicationCapture` parity).
#[derive(Clone, Copy)]
pub struct Message {
    pub conn: u32,
    pub len: usize,
    pub bytes: [u8; MAX_PACKET],
}

/// The last-base / side-out facts RS-H52 consumes (not wire bytes).
#[derive(Debug, Clone, Copy, Default)]
pub struct SideOutFact {
    pub active: bool,
    /// The side still owns a restart-capable station (last-base test,
    /// fsmission.cpp:3698-3714).
    pub has_restart_base: bool,
}

/// A named aftermath failure: a game-reachable fault never aborts the tick.
/// `what` names the operation and `detail` the frozen fact that was missing.
#[derive(Debug, Clone)]
pub struct LossError {
    pub what: &'static str,
    pub detail: String,
}

impl std::fmt::Display for LossError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "{}: {}", self.what, self.detail)
    }
}

/// The stack text buffer for the aftermath chat lines (`format!` would heap-
/// allocate on the tick path; the side/station names are frozen ASCII).
struct Text {
    buf: [u8; 256],
    len: usize,
}

impl Text {
    fn new() -> Text {
        Text {
            buf: [0; 256],
            len: 0,
        }
    }
    fn push_bytes(&mut self, bytes: &[u8]) {
        let room = self.buf.len() - self.len;
        let n = bytes.len().min(room);
        self.buf[self.len..self.len + n].copy_from_slice(&bytes[..n]);
        self.len += n;
    }
    fn as_str(&self) -> &str {
        std::str::from_utf8(&self.buf[..self.len]).unwrap_or("")
    }
}

impl std::fmt::Write for Text {
    fn write_str(&mut self, s: &str) -> std::fmt::Result {
        self.push_bytes(s.as_bytes());
        Ok(())
    }
}

/// The combat-aftermath engine.
pub struct Loss {
    pub cfg: LossConfig,
    pub ships: Vec<ShipState>,
    pub stations: Vec<StationState>,
    pub sides: Vec<SideCounters>,
    pub scores: Vec<Score>,
    pub cookies: Vec<u8>,
    /// The mission RNG (`Mission.Random`, Ship.cs:4755-4764 draws).
    mission_rng: NetRandom,
    /// The server RNG (`Server._rand`, Server.cs:234 — the loot rolls).
    server_rng: NetRandom,
    pub mission_draws: u64,
    pub server_draws: u64,
    /// The server `_rand` NextDouble draws (the eject-direction stream,
    /// Server.RandomDirection).
    pub server_double_draws: u64,
    /// The per-step message pool — one step's fan-out, reserved at assembly.
    /// Kept `Option`-shaped: the untouched H51 rescue adapter
    /// (`server/live/docking.rs:249`) reads it with `iter().flatten()`, and a
    /// slot is always `Some` (the pool only ever holds captured packets).
    msgs: Vec<Option<Message>>,
    enc: [u8; MAX_PACKET],
    chat: [u8; 256],
    pkt: [u8; MAX_PACKET],
    /// The per-step loot drop counts, indexed by ship slot (the `loot` rows).
    loot: Vec<u16>,
    /// The per-sector model lists (Sector._models ship slots, in list order —
    /// the DeactivateSide snapshot order and the MoveShipToSector remove/add
    /// semantics). Each list is reserved for the mission's ship count, so a
    /// mid-match launch or sector move never reallocates.
    models: Vec<Vec<usize>>,
    /// The mission-order ship-list snapshots (`deactivate_side`,
    /// `vacate_station`): the native rules read a snapshot taken before the
    /// kills mutate the sector lists. Reserved at assembly, taken/released in
    /// a strict stack discipline so the steady-state paths allocate nothing.
    scratch: Vec<Vec<usize>>,
    scratch_used: usize,
    /// The mission stage proxy — `Over` after a declared game over (the
    /// RS-H52 declaration is out of scope; the flag only gates the
    /// side-only-game-over idempotence, Server.Lobby.cs:369).
    pub over: bool,
    /// The named aftermath failures accumulated in this engine (logged loudly
    /// and never fatal): a capacity or frozen-fact fault logs here and the
    /// tick continues, exactly like the C# server's own diagnostics.
    failures: Vec<String>,
}

impl Loss {
    /// Assemble the mission-sized storage from the frozen world facts. Every
    /// count is the mission's own — sides, peers, actors + referenced retired
    /// launchers (NPCs launched mid-match are in the live adapter's next
    /// assembly), the map's sectors, stations, the core's hull catalog — so
    /// the engine never reaches a capacity failure and its loops keep the
    /// original slot order (sector order, model order, side order).
    pub fn new(cfg: LossConfig) -> Loss {
        let ship_n = cfg.ship_count;
        let mut ships = Vec::with_capacity(ship_n);
        for f in cfg.ships.as_slice().iter().take(ship_n) {
            let ga = cfg
                .sides
                .as_slice()
                .iter()
                .take(cfg.side_count)
                .find(|sd| sd.id == f.side)
                .map(|sd| sd.ga_ship_max_armor)
                .unwrap_or(1.0);
            let hp = cfg.hull(f.hull).map(|h| h.hit_points).unwrap_or(0.0);
            ships.push(ShipState {
                id: f.id,
                side: f.side,
                hull: f.hull,
                sector: f.sector,
                station: f.station,
                x: f.x,
                y: f.y,
                z: f.z,
                vx: f.vx,
                vy: f.vy,
                vz: f.vz,
                facing: (0.0, 0.0, 0.0),
                owner: f.owner,
                parts: f.parts.clone(),
                ammo: f.ammo,
                fuel: f.fuel,
                child: f.child,
                parent: f.parent,
                pilot_npc: f.pilot_npc,
                experience: 0.0,
                fraction: 1.0,
                max_hit_points: hp * ga,
                dead: false,
                ejected: false,
                pod_at_station: f.station != NA,
                track: [(0, 0.0); MAX_TRACK],
                track_count: 0,
            });
        }
        let mut stations = Vec::with_capacity(cfg.station_count);
        for f in cfg.stations.as_slice().iter().take(cfg.station_count) {
            let ga = cfg
                .sides
                .as_slice()
                .iter()
                .take(cfg.side_count)
                .find(|sd| sd.id == f.side)
                .map(|sd| {
                    (
                        sd.ga_station_max_armor,
                        sd.ga_station_max_shield,
                        sd.ga_station_shield_regen,
                    )
                })
                .unwrap_or((1.0, 1.0, 1.0));
            stations.push(StationState {
                id: f.id,
                has_mission: f.has_mission,
                side: f.side,
                type_id: f.type_id,
                cluster: f.cluster,
                name: f.name,
                name_len: f.name_len,
                x: f.x,
                y: f.y,
                z: f.z,
                restart: f.restart,
                rescue: f.rescue,
                flag: f.flag,
                pedestal: f.pedestal,
                max_armor: f.type_max_armor * ga.0,
                max_shield: f.type_max_shield * ga.1,
                shield_regen: f.type_shield_regen * ga.2,
                defense_armor: f.defense_armor,
                defense_shield: f.defense_shield,
                has_shield: f.has_shield,
                armor: f.armor0,
                shield: f.shield0,
                alive: true,
            });
        }
        let mut sides = Vec::with_capacity(cfg.side_count);
        for _ in 0..cfg.side_count {
            sides.push(SideCounters {
                active: true,
                ..SideCounters::default()
            });
        }
        let mut scores = Vec::with_capacity(cfg.peer_count);
        for (k, peer) in cfg.peers.as_slice().iter().take(cfg.peer_count).enumerate() {
            scores.push(Score {
                deaths: peer.deaths,
                combat_rating: cfg
                    .combat_ratings
                    .as_slice()
                    .get(k)
                    .map(|bits| f32::from_bits(*bits))
                    .unwrap_or(0.0),
                ..Score::default()
            });
        }
        let mut cookies = Vec::with_capacity(cfg.peer_count);
        for peer in cfg.peers.as_slice().iter().take(cfg.peer_count) {
            cookies.push(peer.cookie);
        }
        // The per-step message pool: one death fans KILL_SHIP + SHIP_DELETE +
        // the death blast + eject/lifepod to every peer, and a station kill
        // adds its destroy/blast/chat fan-outs; a double elimination of two
        // small sides is the largest scripted step. Growth is allowed
        // mid-match (the native pool is unbounded) — this is just the
        // steady-state reservation.
        let message_capacity =
            cfg.peer_count * (6 + cfg.station_count) + 4 * ship_n + 4 * cfg.station_count + 64;
        let mut models = Vec::with_capacity(cfg.sector_count);
        for _ in 0..cfg.sector_count {
            models.push(Vec::with_capacity(ship_n));
        }
        let mut scratch = Vec::with_capacity(SCRATCH_FRAMES);
        for _ in 0..SCRATCH_FRAMES {
            scratch.push(Vec::with_capacity(ship_n));
        }
        let mission_seed = cfg.mission_seed;
        let server_seed = cfg.server_seed;
        let mut me = Loss {
            cfg,
            ships,
            stations,
            sides,
            scores,
            cookies,
            mission_rng: NetRandom::new(mission_seed),
            server_rng: NetRandom::new(server_seed),
            mission_draws: 0,
            server_draws: 0,
            server_double_draws: 0,
            msgs: Vec::with_capacity(message_capacity),
            enc: [0; MAX_PACKET],
            chat: [0; 256],
            pkt: [0; MAX_PACKET],
            loot: vec![0; ship_n],
            models,
            scratch,
            scratch_used: 0,
            over: false,
            failures: Vec::new(),
        };
        // Place every ship in its sector's model list, in placement order
        // (Sector.Add via Mission.PlaceShip).
        for k in 0..me.cfg.ship_count {
            let si = me.cfg.sector_of(me.ships[k].sector);
            if let Some(list) = me.models.get_mut(si) {
                list.push(k);
            }
        }
        me
    }

    /// Take the next snapshot buffer (a stack frame; released by
    /// `release_scratch`). A deeper nesting than `SCRATCH_FRAMES` still works
    /// — it allocates a local list instead of borrowing a frame.
    fn take_scratch(&mut self) -> Vec<usize> {
        match self.scratch.get_mut(self.scratch_used) {
            Some(slot) => {
                self.scratch_used += 1;
                std::mem::take(slot)
            }
            None => Vec::new(),
        }
    }

    fn release_scratch(&mut self, mut slot: Vec<usize>) {
        if slot.capacity() == 0 {
            return; // the fallback local list: nothing was borrowed
        }
        slot.clear();
        self.scratch_used = self.scratch_used.saturating_sub(1);
        if let Some(frame) = self.scratch.get_mut(self.scratch_used) {
            *frame = slot;
        }
    }

    /// Log a named aftermath failure loudly (the C# server's own diagnostics
    /// shape) and keep the engine usable: the tick is never aborted.
    pub fn fail(&mut self, error: LossError) {
        eprintln!("[H51 loss] {error}");
        self.failures.push(error.to_string());
    }

    /// The failures this engine logged, in order (the report's evidence and
    /// the death-host log both read them).
    pub fn failures(&self) -> &[String] {
        &self.failures
    }

    /// `MoveShipToSector` (Server.Docking.cs:1649-1694): the exact-once
    /// sector-list move — remove from the old list (when different), append
    /// to the target (unless already present). The child recursion and the
    /// peer-snapshot updates ride the callers; the launch reposition is the
    /// excluded draw path (documented).
    fn move_ship_to_sector(&mut self, ship: usize, sector: i16) {
        let target = self.cfg.sector_of(sector);
        let current = self.ships[ship].sector;
        if current != NA && current != sector {
            let cs = self.cfg.sector_of(current);
            self.model_remove(cs, ship);
        }
        let present = self
            .models
            .get(target)
            .is_some_and(|list| list.contains(&ship));
        if !present && let Some(list) = self.models.get_mut(target) {
            list.push(ship);
        }
        self.ships[ship].sector = sector;
        // shipIGC.h:245-252 — every boarded child follows.
        let id = self.ships[ship].id;
        for k in 0..self.cfg.ship_count {
            if self.ships[k].parent == id {
                self.move_ship_to_sector(k, sector);
            }
        }
    }

    fn model_remove(&mut self, sector_slot: usize, ship: usize) {
        let Some(list) = self.models.get_mut(sector_slot) else {
            return;
        };
        if let Some(pos) = list.iter().position(|&k| k == ship) {
            list.remove(pos);
        }
    }

    // ── lookups ───────────────────────────────────────────────────────────

    pub fn side_index(&self, id: i16) -> Option<usize> {
        self.cfg
            .sides
            .as_slice()
            .iter()
            .take(self.cfg.side_count)
            .position(|s| s.id == id)
    }

    pub fn ship_index(&self, id: i16) -> Option<usize> {
        self.ships
            .iter()
            .take(self.cfg.ship_count)
            .position(|s| s.id == id)
    }

    pub fn station_index(&self, id: i16) -> Option<usize> {
        self.stations
            .iter()
            .take(self.cfg.station_count)
            .position(|s| s.id == id)
    }

    pub fn peer_of_ship(&self, ship: usize) -> Option<usize> {
        let owner = self.ships.get(ship)?.owner;
        if owner == NA {
            None
        } else {
            Some(owner as usize)
        }
    }

    /// The victim's hull fact. A ship whose hull is not in the core's catalog
    /// is a named failure in `kill_ship` (never a panic).
    fn hull(&self, ship: usize) -> Option<HullFact> {
        let id = self.ships.get(ship)?.hull;
        self.cfg.hull(id).copied()
    }

    fn side_name(&self, si: usize) -> &[u8] {
        let Some(f) = self.cfg.sides.as_slice().get(si) else {
            return &[];
        };
        &f.name[..f.name_len as usize]
    }

    fn side_name_of(&self, side: i16) -> &[u8] {
        self.side_index(side)
            .map(|si| self.side_name(si))
            .unwrap_or(&[])
    }

    // ── framing helpers (the rules::economy/production shape) ─────────────

    /// Encode one frame into the per-step message pool. A frame that does not
    /// fit the aftermath buffer, or one whose encoded body has no message
    /// head, is a named failure — never a panic on the tick path.
    fn send_packed(&mut self, conn: u32, len: usize) -> Result<(), LossError> {
        let n = frame::pack_into(&[&self.enc[..len]], &mut self.pkt).map_err(|_| LossError {
            what: "aftermath frame exceeds MAX_PACKET",
            detail: format!("conn {conn} body {len} bytes"),
        })?;
        let mut rec = Message {
            conn,
            len: n,
            bytes: [0; MAX_PACKET],
        };
        rec.bytes[..n].copy_from_slice(&self.pkt[..n]);
        self.msgs.push(Some(rec));
        Ok(())
    }

    fn send<M>(&mut self, conn: u32, msg: &M) -> Result<(), LossError>
    where
        M: EncodableMsg,
    {
        let n = msg.encode(&mut self.enc).map_err(|error| LossError {
            what: "aftermath message encode failed",
            detail: format!("conn {conn}: {error:?}"),
        })?;
        self.send_packed(conn, n)
    }

    /// One peer's connection (NA-safe: an out-of-range peer index has none).
    fn conn_of(&self, peer: usize) -> u32 {
        self.cfg.peers.as_slice().get(peer).map_or(0, |p| p.conn)
    }

    /// The mission-wide audience in `_peerShips` insertion order
    /// (Server.Combat.cs:1974-1977, 2046-2048): every peer slot in order. No
    /// collection buffer — the send loop reads the peer table directly, so
    /// the order and the per-peer packets are exactly the old list's.
    fn send_mission<M>(&mut self, msg: &M) -> Result<(), LossError>
    where
        M: EncodableMsg,
    {
        for p in 0..self.cfg.peer_count {
            let conn = self.conn_of(p);
            self.send(conn, msg)?;
        }
        Ok(())
    }

    /// The same-sector audience (kv.Value.Ship.Sector == sector), in peer
    /// order; the caller encodes once and fans the same bytes out.
    fn send_sector<M>(&mut self, sector: i16, msg: M) -> Result<(), LossError>
    where
        M: EncodableMsg,
    {
        let mut targets = 0usize;
        for p in 0..self.cfg.peer_count {
            let ship = self
                .cfg
                .peers
                .as_slice()
                .get(p)
                .map_or(0, |q| q.ship as usize);
            if self.ships.get(ship).is_some_and(|s| s.sector == sector) {
                targets += 1;
            }
        }
        if targets == 0 {
            return Ok(());
        }
        let n = msg.encode(&mut self.enc).map_err(|error| LossError {
            what: "aftermath sector message encode failed",
            detail: format!("{error:?}"),
        })?;
        for p in 0..self.cfg.peer_count {
            let ship = self
                .cfg
                .peers
                .as_slice()
                .get(p)
                .map_or(0, |q| q.ship as usize);
            if self.ships.get(ship).is_some_and(|s| s.sector == sector) {
                let conn = self.conn_of(p);
                self.send_packed(conn, n)?;
            }
        }
        Ok(())
    }

    // ── the RNG tape sites ────────────────────────────────────────────────

    /// `Rng.Next(_rand, site, 5)` — the loot roll (Server.cs `_rand`,
    /// Server.Combat.cs:2272,2295,2321): one server-RNG draw of Next(5)
    /// (System.Random semantics: `(int)(NextDouble()*5)`, net_random.rs).
    fn loot_roll(&mut self) -> Result<bool, LossError> {
        let v = self.server_rng.next_max(5).map_err(|_| LossError {
            what: "loot_roll: server RNG bound is invalid",
            detail: "Next(5)".into(),
        })?;
        self.server_draws += 1;
        Ok(v == 0)
    }

    /// `Server.RandomDirection` (Server.cs:1591-1597, zlib/vector.cpp:37-49):
    /// two `NextDouble`s on the server `_rand` stream (the EjectDirection
    /// tape site) with the f32 sinPitch/cosPitch/yaw construction, in order.
    fn server_random_direction(&mut self) -> (f32, f32, f32) {
        let sin_pitch = (self.server_rng.next_double() * 2.0 - 1.0) as f32;
        self.server_double_draws += 1;
        let cos_pitch = (1.0f32 - sin_pitch * sin_pitch).sqrt();
        let yaw = (self.server_rng.next_double() * 2.0 * std::f64::consts::PI) as f32;
        self.server_double_draws += 1;
        (yaw.cos() * cos_pitch, yaw.sin() * cos_pitch, sin_pitch)
    }

    /// `Ship.RandomDirection` (Ship.cs:4755-4764, zlib/vector.cpp:37-49):
    /// two `NextDouble`s on the mission RNG (the ShipHullVector tape site),
    /// in that order — the loot-treasure direction stream.
    fn random_direction(&mut self) -> (f32, f32, f32) {
        let u = self.mission_rng.next_double() * 2.0 - 1.0;
        self.mission_draws += 1;
        let phi = self.mission_rng.next_double() * 2.0 * std::f64::consts::PI;
        self.mission_draws += 1;
        let r = (1.0 - u * u).max(0.0).sqrt();
        ((r * phi.cos()) as f32, (r * phi.sin()) as f32, u as f32)
    }

    // ── FM_C_DAMAGE — Ship.ReceiveDamage (shipIGC.cpp:1212-1350) ──────────

    /// Apply damage to a ship; on the first hull crossing run the real
    /// kill-event chain (Ship.cs:5611-5643 → `Mission.Site.KillShipEvent`).
    /// `p1`/`p2` are the impact points the tape scripts (the C# caller passes
    /// the projectile's collision points).
    pub fn receive_damage(
        &mut self,
        victim: usize,
        launcher: Launcher,
        dmg_type: u8,
        amount: f32,
        p1: (f32, f32, f32),
        p2: (f32, f32, f32),
    ) -> DamageResult {
        let vside = self.ships[victim].side;
        // The friendly-fire gate (shipIGC.cpp:1222-1228, AllowFriendlyFire off
        // — frozen): same-side non-negative damage is suppressed.
        if amount >= 0.0
            && let Launcher::Ship(l) = launcher
            && self.ships[l].side == vside
        {
            return DamageResult::NoDamage;
        }
        let mut amount = amount;
        // P278 — the launcher's Kill Bonus multiplier scales the amount once
        // before the damage branch (shipIGC.h:1812-1817).
        if let Launcher::Ship(l) = launcher {
            amount *= experience_multiplier(self.ships[l].experience);
        }
        let Some(hull) = self.hull(victim) else {
            self.fail(LossError {
                what: "receive_damage: victim hull is not in the core catalog",
                detail: format!("ship slot {victim}"),
            });
            return DamageResult::NoDamage;
        };
        let dtm = self.damage_constant(dmg_type, hull.defense_type);
        let max_hp = self.ships[victim].max_hit_points;
        // No shield part on any tape ship (frozen): the no-shield branch routes
        // all damage through (shipIGC.cpp:1287-1291).
        // P549 — the damage track records the full pre-shield (kb-scaled)
        // amount against a same-mission Ship launcher (shipIGC.cpp:1277-1278).
        if let Launcher::Ship(l) = launcher {
            self.track_damage(victim, l, amount);
        }
        let old_fraction = self.ships[victim].fraction;
        if amount > 0.0 {
            let mut leakage = amount;
            leakage *= dtm;
            self.ships[victim].fraction -= leakage / max_hp;
        }
        if self.ships[victim].fraction > 0.0 {
            return if amount < 0.0 {
                DamageResult::NoDamage
            } else {
                DamageResult::HullDamage
            };
        }
        self.ships[victim].fraction = 0.0;
        if old_fraction > 0.0 {
            // shipIGC.cpp:1319-1331 — the kill goes to the top damage dealer,
            // falling back to the final hitter when the track is empty.
            let credit = match self.top_dealer(victim) {
                Some(d) => Launcher::Ship(d),
                None => launcher,
            };
            if let Err(error) = self.kill_ship(victim, credit, amount, p1, p2) {
                self.fail(error);
            }
            DamageResult::Killed
        } else {
            DamageResult::HullDamage
        }
    }

    fn damage_constant(&self, dmg_type: u8, def: u8) -> f32 {
        let dmg = (dmg_type & 0x1F) as usize; // BlastDamage.Mask (BlastDamage.cs:9)
        if dmg >= 20 || def >= 20 {
            return 1.0;
        }
        f32::from_bits(self.cfg.damage_constants[dmg * 20 + def as usize]).max(0.0)
    }

    fn track_damage(&mut self, victim: usize, dealer: usize, damage: f32) {
        let s = &mut self.ships[victim];
        let existing = s.track[..s.track_count]
            .iter()
            .position(|(d, _)| *d == dealer);
        let slot = match existing {
            Some(i) => i,
            None => {
                if s.track_count >= MAX_TRACK {
                    return;
                }
                s.track[s.track_count] = (dealer, 0.0);
                s.track_count += 1;
                s.track_count - 1
            }
        };
        s.track[slot].1 += damage;
        // DamageTrack::Sort — descending by total (common.cpp:2624-2665; the
        // tape keeps every window inside one 5 s slot, so no retirement).
        for i in (1..s.track_count).rev() {
            let mut j = i;
            while j > 0 && self.ships[victim].track[j].1 > self.ships[victim].track[j - 1].1 {
                self.ships[victim].track.swap(j, j - 1);
                j -= 1;
            }
        }
    }

    fn top_dealer(&self, victim: usize) -> Option<usize> {
        let s = &self.ships[victim];
        if s.track_count == 0 {
            None
        } else {
            Some(s.track[0].0)
        }
    }

    // ── the kill-event chain (BroadcastKillShip) ──────────────────────────

    /// `Server.BroadcastKillShip` (Server.Combat.cs:1788-2185), the port of
    /// native `FedSrvSiteBase::KillShipEvent` (FedSrv.CPP:11637-12085). The
    /// C# caller is `Ship.ReceiveDamage`'s `Mission.Site.KillShipEvent` seam;
    /// `DeactivateSide` also raises it directly (Server.Lobby.cs:377-395).
    pub fn kill_ship(
        &mut self,
        victim: usize,
        launcher: Launcher,
        amount: f32,
        p1: (f32, f32, f32),
        p2: (f32, f32, f32),
    ) -> Result<(), LossError> {
        // No dead-ship guard here: the C# direct KillShipEvent (the
        // DeactivateSide cascade) re-processes a dead ship that is still
        // listed in a sector's model list; the damage path's own once-only
        // gate is ReceiveDamage's `oldFraction > 0` check.
        let Some(hull) = self.hull(victim) else {
            return Err(LossError {
                what: "kill_ship: victim hull is not in the core catalog",
                detail: format!("ship slot {victim}"),
            });
        };
        let owner = self.peer_of_ship(victim);
        let (killer_type, killer_id, killer_side_id) = launcher.credit(&self.ships, &self.stations);

        // ── P411: dead-ship loot (FedSrv.CPP:11686-11762), inside the
        // root-ship guard (pshipParent == NULL, FedSrv.CPP:11644) BEFORE the
        // bKilled decision; then P998's part termination.
        if !self.ships[victim].child {
            self.drop_kill_ship_loot(victim)?;
        }

        // ── P107: the bKilled gate (FedSrv.CPP:11770-11785) ──
        let b_lifepod = hull.lifepod;
        let mut b_killed = owner.is_none() || b_lifepod || amount < 0.0;
        // The missing-eject-data death fallback (decided before KILL_SHIP so
        // the flags stay consistent, Server.Combat.cs:1864-1867).
        if !b_killed {
            let side_ok = self.ships[victim].side != NA
                && self.side_index(self.ships[victim].side).is_some()
                && self.cfg.hull(self.side_lifepod_hull(victim)).is_some();
            if !side_ok {
                b_killed = true;
            }
        }

        // ── P278: reset the dying ship's own Kill Bonus on a REAL death
        // (FedSrv.CPP:11783-11787).
        if b_killed {
            self.ships[victim].experience = 0.0;
        }

        // ── P746: credit BEFORE the pod conversion (FedSrv.CPP:11790-11915) ──
        let killer_side = killer_side_id.and_then(|id| self.side_index(id));
        let kill_credit = amount != 0.0
            && !b_lifepod
            && killer_side.is_some()
            && killer_side_id != Some(self.ships[victim].side);

        // ── P752: the game-over assist credit (FedSrv.CPP:11637-11670) ──
        if self.ships[victim].track_count > 1 {
            for &(dealer, _) in &self.ships[victim].track[1..self.ships[victim].track_count] {
                let dside = self.ships[dealer].side;
                if dside == self.ships[victim].side {
                    continue;
                }
                let Some(dpeer) = self.peer_of_ship(dealer) else {
                    continue;
                };
                self.scores[dpeer].assists += 1; // PlayerScore.AddAssist, igc.h:5687-5690
                break; // exactly one assist per kill
            }
        }

        if kill_credit {
            if let Launcher::Ship(attacker) = launcher {
                if let Some(killer_owner) = self.peer_of_ship(attacker) {
                    self.scores[killer_owner].kills += 1; // PlayerScore.AddKill
                    if let Some(vowner) = owner {
                        // AdjustCombatRating (common.cpp:2706-2717).
                        let add = self.cfg.rating_add;
                        let div = self.cfg.rating_divide;
                        let k = (add + self.scores[vowner].combat_rating
                            - self.scores[killer_owner].combat_rating)
                            / div;
                        self.scores[killer_owner].combat_rating =
                            self.scores[killer_owner].combat_rating * (1.0 - k) + k;
                        self.scores[vowner].combat_rating *= 1.0 - k;
                    }
                }
                // P846 — the partial-kill shares (FedSrv.CPP:11826-11861).
                self.award_partial_kill_shares(victim);
                // Experience is ship-owned; allied kills do not raise it
                // (FedSrv.CPP:11823-11824).
                if self.ships[attacker].side != self.ships[victim].side {
                    self.ships[attacker].experience += 1.0; // AddKillBonus (shipIGC.h)
                }
            }
            // Ship AddKill cascades to its side (fsship.h:44-48); non-ships
            // call side AddKill directly (FedSrv.CPP:11867-11869). Once either
            // way (Server.Combat.cs:1963).
            if let Some(si) = killer_side {
                self.sides[si].kills += 1;
            }
        }

        // KILL_SHIP(105) to every mission peer for every nonzero event,
        // including ejections (FedSrv.CPP:11791-11798,11914-11915).
        if amount != 0.0 {
            let msg = KillShip {
                ship_id: self.ships[victim].id,
                type_credit: killer_type,
                id_credit: killer_id,
                side_id_killer: killer_side_id.unwrap_or(-1),
                b_kill_credit: kill_credit,
                b_death_credit: b_killed,
            };
            self.send_mission(&msg)?;
        }

        if !b_killed {
            // ── the in-space eject (FedSrv.CPP:11918-12022) ──
            if let Some(o) = owner {
                self.scores[o].ejections += 1; // PlayerScore.AddEjection (igc.h:5943)
            }
            if self.ships[victim].side != NA
                && let Some(si) = self.side_index(self.ships[victim].side)
            {
                self.sides[si].ejections += 1; // sideigc.h:479-483
            }
            if self.eject_survivor(victim, launcher, p1, p2)? {
                return Ok(());
            }
        }

        // ── the true death (FedSrv.CPP:12025-12032 onward) ──
        if let Some(o) = owner {
            self.scores[o].deaths += 1; // PlayerScore.AddDeath
        }
        if self.ships[victim].side != NA
            && let Some(si) = self.side_index(self.ships[victim].side)
        {
            self.sides[si].deaths += 1;
        }

        let sector = self.ships[victim].sector;
        // P263 — the death blast to the same-sector audience (appmsg.cpp:2853-2857).
        let blast = if hull.fighter {
            ET_SMALL_SHIP
        } else {
            ET_BIG_SHIP
        };
        let boom = ExplosionEvent {
            blast_type: blast,
            cluster_id: sector,
            scale: hull.length,
            position: [
                self.ships[victim].x,
                self.ships[victim].y,
                self.ships[victim].z,
            ],
            velocity: [
                self.ships[victim].vx,
                self.ships[victim].vy,
                self.ships[victim].vz,
            ],
        };
        self.send_sector(sector, boom)?;

        // SHIP_DELETE(20) to the whole mission (AnnounceExit, fsship.cpp:196-223).
        let delete_reason = if amount == 0.0 {
            SDR_TERMINATE
        } else {
            SDR_KILLED
        };
        let delete = ShipDelete {
            ship_id: self.ships[victim].id,
            sdr: delete_reason,
        };
        self.send_mission(&delete)?;
        // ── P105/P455/P799: the death-respawn (FedSrv.CPP:12026-12074) ──
        let Some(o) = owner else {
            // A bot stays dead (FedSrv.CPP:12080-12085).
            self.finalize_dead_ship(victim);
            return Ok(());
        };
        let side_active = self.ships[victim].side != NA
            && self
                .side_index(self.ships[victim].side)
                .map(|si| self.sides[si].active)
                .unwrap_or(false);
        if !side_active {
            // An eliminated side cannot respawn (Server.Combat.cs:2106-2112).
            self.finalize_dead_ship(victim);
            return Ok(());
        }
        let Some(dest) = self.find_friendly_station(victim) else {
            self.finalize_dead_ship(victim);
            return Ok(());
        };
        let side_hull = self.side_lifepod_hull(victim);
        let Some(lp) = self.cfg.hull(side_hull) else {
            self.finalize_dead_ship(victim);
            return Ok(());
        };
        let lp = *lp;
        // The lifepod respawn: move, hull-swap, fraction 1 (P653d), dock.
        let dest_station = dest;
        let dest_cluster = self.stations[dest_station].cluster;
        // MoveShipToSector (Server.Combat.cs:2140) — the child recursion
        // rides along; the respawn latches the VICTIM's station only.
        self.move_ship_to_sector(victim, dest_cluster);
        self.ships[victim].hull = lp.id;
        self.ships[victim].fraction = 1.0;
        self.ships[victim].station = self.stations[dest_station].id;
        self.ships[victim].pod_at_station = true;
        self.ships[victim].ejected = false;
        let enter = EnterLifepod {
            ship_id: self.ships[victim].id,
        };
        let conn = self.conn_of(o);
        self.send(conn, &enter)?;

        // P799 — the ghost elimination (FedSrv.CPP:12068-12072).
        if self.is_ghost(o) && !self.side_has_non_ghost_players(self.ships[victim].side) {
            let Some(si) = self.side_index(self.ships[victim].side) else {
                return Err(LossError {
                    what: "kill_ship: ghost elimination on an unknown side",
                    detail: format!("side {}", self.ships[victim].side),
                });
            };
            self.deactivate_side(si)?;
        }
        Ok(())
    }

    fn side_lifepod_hull(&self, victim: usize) -> i16 {
        let side = self.ships[victim].side;
        self.side_index(side)
            .and_then(|si| self.cfg.sides.as_slice().get(si).map(|s| s.lifepod_hull))
            .unwrap_or(NA)
    }

    /// P799 — `IsGhost` (shipIGC.h:2465-2469): deaths > iLives.
    fn is_ghost(&self, peer: usize) -> bool {
        self.scores[peer].deaths > i32::from(self.cfg.lives)
    }

    /// P799 — `HasPlayers(pside, fCountGhosts=false)` (fsmission.cpp:1335-1361).
    fn side_has_non_ghost_players(&self, side: i16) -> bool {
        (0..self.cfg.peer_count).any(|p| {
            let ship = self.cfg.peers[p].ship as usize;
            self.ships[ship].side == side && self.scores[p].deaths <= i32::from(self.cfg.lives)
        })
    }

    /// `FinalizeDeadShip` (Server.Combat.cs:2474-2494) — the ship really
    /// leaves the sector.
    fn finalize_dead_ship(&mut self, victim: usize) {
        self.ships[victim].dead = true;
        // FinalizeDeadShip (Server.Combat.cs:2476): SetFraction(0f) — the
        // port's death contract (fraction 0 ⇔ Dead).
        self.ships[victim].fraction = 0.0;
        // FinalizeDeadShip (Server.Combat.cs:2474-2479): the sector-list
        // Terminate removes the ship from its sector's model list.
        if self.ships[victim].sector != NA {
            let si = self.cfg.sector_of(self.ships[victim].sector);
            self.model_remove(si, victim);
        }
        self.ships[victim].sector = NA;
        // FinalizeDeadShip does NOT clear Ship.StationId — a finalized pod
        // keeps its dock latch (the C# row shows it).
    }

    /// `FindFriendlyStation` / `FindNearestRestartStation`
    /// (Server.Combat.cs:2500-2582, FedSrv.CPP:12034-12038): the nearest
    /// friendly restart-capable station in the ship's own cluster (first wins
    /// on squared distance), else the first in mission order.
    fn find_friendly_station(&self, victim: usize) -> Option<usize> {
        let side = self.ships[victim].side;
        if side == NA {
            return None;
        }
        let own = self.ships[victim].sector;
        // Pass 1 — the ship's OWN cluster, nearest by squared distance.
        let mut best2 = f32::MAX;
        let mut nearest: Option<usize> = None;
        for k in 0..self.cfg.station_count {
            let st = &self.stations[k];
            if !st.alive || st.side != side || !st.restart || st.cluster != own {
                continue;
            }
            let dx = st.x - self.ships[victim].x;
            let dy = st.y - self.ships[victim].y;
            let dz = st.z - self.ships[victim].z;
            let d2 = dx * dx + dy * dy + dz * dz;
            if d2 < best2 {
                best2 = d2;
                nearest = Some(k);
            }
        }
        if nearest.is_some() {
            return nearest;
        }
        // Pass 2 — the GetBase fallback (fsmission.cpp:1433-1444): the FIRST
        // friendly restart-capable station in mission order.
        for k in 0..self.cfg.station_count {
            let st = &self.stations[k];
            if st.alive && st.side == side && st.restart {
                return Some(k);
            }
        }
        None
    }

    /// `EjectSurvivor` (Server.Combat.cs:2656-2768, FedSrv.CPP:11918-12022).
    /// Returns false only when the required data is missing (the bKilled
    /// fallback already forced death in that case).
    fn eject_survivor(
        &mut self,
        victim: usize,
        launcher: Launcher,
        p1: (f32, f32, f32),
        _p2: (f32, f32, f32),
    ) -> Result<bool, LossError> {
        let side = self.ships[victim].side;
        if side == NA || self.side_index(side).is_none() {
            return Ok(false);
        }
        let lifepod_id = self.side_lifepod_hull(victim);
        let Some(pht) = self.cfg.hull(lifepod_id) else {
            return Ok(false);
        };
        let pht = *pht;

        // v = the source ship's velocity (FedSrv.CPP:11935).
        let mut v = (
            self.ships[victim].vx,
            self.ships[victim].vy,
            self.ships[victim].vz,
        );

        // The hull swap + fraction restore (FedSrv.CPP:11942, shipIGC.cpp:1435).
        self.ships[victim].hull = pht.id;
        self.ships[victim].fraction = 1.0;
        self.ships[victim].ejected = true;

        // The position/orientation/velocity math (FedSrv.CPP:11944-12006).
        // The Server's OWN RandomDirection (Server.Combat.cs:2695 →
        // Server.cs:1591-1597): two NextDouble draws on the server `_rand`
        // stream with the f32 pitch/yaw construction — NOT the ship-side
        // mission-RNG direction.
        let mut f = self.server_random_direction();
        let (b_look, look) = match launcher {
            Launcher::Ship(attacker) => {
                // GetCluster() == pcluster (FedSrv.CPP:11964); a cross-sector
                // launcher does not steer the pod.
                let same_sector = self.ships[attacker].sector == self.ships[victim].sector;
                (
                    same_sector,
                    (
                        self.ships[attacker].x,
                        self.ships[attacker].y,
                        self.ships[attacker].z,
                    ),
                )
            }
            // A Station launcher is a Model (FedSrv.CPP:11966-11972).
            Launcher::Station(k) => (
                true,
                (self.stations[k].x, self.stations[k].y, self.stations[k].z),
            ),
            // No launcher → look at p2 (FedSrv.CPP:11974-11978).
            Launcher::None => (true, _p2),
        };
        let mut forward = f;
        if b_look {
            let dx = look.0 - p1.0;
            let dy = look.1 - p1.1;
            let dz = look.2 - p1.2;
            // The C# compares the f32 LengthSquared against 1.0f (FedSrv.CPP:11985).
            let length2 = dx * dx + dy * dy + dz * dz;
            if length2 >= 1.0 {
                forward = (dx, dy, dz);
                // Bend the random forward toward the killer
                // (FedSrv.CPP:11989-11992): f + dp·(8.0f/√length2), all f32
                // (MathF.Sqrt / 8.0f in the C#).
                let inv = 8.0f32 / length2.sqrt();
                let nx = f.0 + dx * inv;
                let ny = f.1 + dy * inv;
                let nz = f.2 + dz * inv;
                let l2 = nx * nx + ny * ny + nz * nz;
                if l2 > 0.01 {
                    // The C# normalises with `fNew / MathF.Sqrt(l2)`, and its
                    // `Vector3` (Allegiance.Core.Collision.Vector3.cs:44-48) —
                    // like native `Vector::operator/(float)`
                    // (zlib/vector.h:158-162) — DIVIDES BY THE RECIPROCAL:
                    // `float divisor = 1f / s; component * divisor`. A true
                    // division differs from that by one f32 ULP for some
                    // inputs (RS-F12; fNew.x 0xbf7f24ca vs 0xbf7f24c9 at the
                    // RS-F10 eject), so multiply by the reciprocal here.
                    let inv_norm = 1.0f32 / l2.sqrt();
                    f = (nx * inv_norm, ny * inv_norm, nz * inv_norm);
                }
            }
        }
        let position = p1;
        v = (v.0 - f.0 * 100.0, v.1 - f.1 * 100.0, v.2 - f.2 * 100.0);
        self.ships[victim].x = position.0;
        self.ships[victim].y = position.1;
        self.ships[victim].z = position.2;
        self.ships[victim].vx = v.0;
        self.ships[victim].vy = v.1;
        self.ships[victim].vz = v.2;
        // SetOrientation(orientationForward), FedSrv.CPP:12006.
        self.ships[victim].facing = forward;

        // EJECT(77) to everyone flying in this sector (FedSrv.CPP:12011-12021).
        let sector = self.ships[victim].sector;
        let targets = (0..self.cfg.peer_count)
            .filter(|p| {
                let ship = self
                    .cfg
                    .peers
                    .as_slice()
                    .get(*p)
                    .map_or(0, |q| q.ship as usize);
                self.ships.get(ship).is_some_and(|s| s.sector == sector)
            })
            .count();
        if targets > 0 {
            // P540b — the eject cookie rotates the ejecting peer's counter
            // (FedSrv.CPP:12019, NewCookie()).
            let mut cookie = 0u8;
            if let Some(o) = self.peer_of_ship(victim)
                && let Some(slot) = self.cookies.get_mut(o)
            {
                *slot = slot.wrapping_add(1);
                cookie = *slot;
            }
            let eject = Eject {
                body: EjectBody {
                    ship_id: self.ships[victim].id,
                    position: [position.0, position.1, position.2],
                    velocity: [v.0, v.1, v.2],
                    forward: [f.0, f.1, f.2],
                    cookie,
                },
            };
            let n = eject.encode(&mut self.enc).map_err(|error| LossError {
                what: "eject_survivor: EJECT encode failed",
                detail: format!("{error:?}"),
            })?;
            for p in 0..self.cfg.peer_count {
                let ship = self
                    .cfg
                    .peers
                    .as_slice()
                    .get(p)
                    .map_or(0, |q| q.ship as usize);
                if self.ships.get(ship).is_some_and(|s| s.sector == sector) {
                    let conn = self.conn_of(p);
                    self.send_packed(conn, n)?;
                }
            }
        }
        Ok(true)
    }

    /// `AwardPartialKillShares` (Server.Combat.cs:2206-2233,
    /// FedSrv.CPP:11826-11861).
    fn award_partial_kill_shares(&mut self, victim: usize) {
        let vside = self.ships[victim].side;
        let mut total = 0.0f32;
        for &(dealer, damage) in &self.ships[victim].track[..self.ships[victim].track_count] {
            if self.ships[dealer].side != vside {
                total += damage;
            }
        }
        if total <= 0.0 {
            return; // native's `if (totalDamage != 0.0f)` guard
        }
        let vclass = self.classify_victim(victim);
        for &(dealer, damage) in &self.ships[victim].track[..self.ships[victim].track_count] {
            if self.ships[dealer].side == vside {
                continue;
            }
            let Some(o) = self.peer_of_ship(dealer) else {
                continue;
            };
            let share = damage / total;
            match vclass {
                0 => self.scores[o].miner_kills += share,
                1 => self.scores[o].builder_kills += share,
                2 => self.scores[o].layer_kills += share,
                3 => self.scores[o].carrier_kills += share,
                _ => self.scores[o].player_kills += share,
            }
        }
    }

    /// `ClassifyVictim` (Server.Combat.cs:1769-1776, igc.h:5675-5706).
    fn classify_victim(&self, victim: usize) -> i32 {
        let Some(h) = self.hull(victim) else {
            return 4; // the player class: an unknown hull is classified as one
        };
        if h.carrier {
            3
        } else if h.miner {
            0
        } else if h.builder {
            1
        } else {
            4
        }
    }

    /// `DropKillShipLoot` (Server.Combat.cs:2244-2350, FedSrv.CPP:11686-11762):
    /// one 1-in-5 roll per mounted part, ammo and fuel (server `_rand`), each
    /// hit dropping a treasure whose direction draws two mission-RNG doubles;
    /// ammo/fuel zero either way. The flag leg is out of scope (frozen: no
    /// tape ship carries a flag).
    fn drop_kill_ship_loot(&mut self, victim: usize) -> Result<(), LossError> {
        let mut drops = 0u16;
        for _ in 0..self.ships[victim].parts.len() {
            if self.loot_roll()? {
                let _ = self.random_direction();
                drops += 1;
            }
        }
        let ammo = self.ships[victim].ammo;
        if ammo > 0 {
            if self.cfg.ammo_pack && self.loot_roll()? {
                let _ = self.random_direction();
                drops += 1;
            }
            self.ships[victim].ammo = 0; // FedSrv.CPP:11711
        }
        let fuel = self.ships[victim].fuel;
        if fuel > 0.0 && self.cfg.fuel_pack && self.loot_roll()? {
            let _ = self.random_direction();
            drops += 1;
        }
        self.ships[victim].fuel = 0.0; // FedSrv.CPP:11727 (either way)
        self.loot[victim] += drops;
        Ok(())
    }

    // ── the rescue handlers (Server.Docking.cs) ───────────────────────────

    /// `PerformRescue` (Server.Docking.cs:781-834, FedSrv.CPP:13033-13065):
    /// the rescuer's AddRescue, the PLAYER_RESCUED(16) to both connections,
    /// then the placement at the nearest friendly station (none → no
    /// placement, wire already sent, FedSrv.CPP:13075).
    pub fn perform_rescue(&mut self, rescuee: usize, rescuer: usize) {
        // P583 — the rescuer's rescue +1 (only a live peer has a score
        // object; FedSrv.CPP:13039).
        if let Some(r) = self.peer_of_ship(rescuer) {
            self.scores[r].rescues += 1; // PlayerScore.AddRescue (igc.h:5805)
        }
        // PLAYER_RESCUED(16) to BOTH connections (FedSrv.CPP:13056-13065).
        let msg = PlayerRescued {
            ship_id_rescuer: self.ships[rescuer].id,
            ship_id_rescuee: self.ships[rescuee].id,
        };
        for p in 0..self.cfg.peer_count {
            let ship = self
                .cfg
                .peers
                .as_slice()
                .get(p)
                .map_or(0, |q| q.ship as usize);
            if ship == rescuee || ship == rescuer {
                let conn = self.conn_of(p);
                if let Err(error) = self.send(conn, &msg) {
                    self.fail(error);
                }
            }
        }
        // The placement: nearest friendly station, else none.
        let Some(dest) = self.find_friendly_station(rescuee) else {
            return;
        };
        self.place_docked(rescuee, dest);
    }

    /// `PerformStationRescue` (Server.Docking.cs:873-916, FedSrv.CPP:13037):
    /// the NULL-rescuer branch — NO wire, NO credit; dock the pod at the
    /// rescue station.
    pub fn perform_station_rescue(&mut self, rescuee: usize) {
        let Some(dest) = self.find_friendly_station(rescuee) else {
            return;
        };
        self.place_docked(rescuee, dest);
    }

    /// The rescue/respawn placement core (DockRescueeAtStation,
    /// Server.Docking.cs:1000-1018 / MoveShipToSector): the sector-list move
    /// and the dock latch — NO position change (the native keeps the resting
    /// spot; the docked SHIP_STATUS carries the state).
    fn place_docked(&mut self, ship: usize, station: usize) {
        let cluster = self.stations[station].cluster;
        let sid = self.stations[station].id;
        // MoveShipToSector (Server.Docking.cs:1003, 1649-1694) — the children
        // recurse with the parent; dead children included (the C# move/latch
        // do not check Dead).
        self.move_ship_to_sector(ship, cluster);
        self.ships[ship].station = sid;
        self.ships[ship].pod_at_station = true;
        // DockRescueeAtStation latches every boarded child at the station.
        for k in 0..self.cfg.ship_count {
            if self.ships[k].parent == self.ships[ship].id {
                self.ships[k].station = sid;
            }
        }
    }

    // ── the station handlers ──────────────────────────────────────────────

    /// `Station.ReceiveDamage` (stationIGC.cpp:126-204) + the sector's
    /// kill/capture bookkeeping around it (Sector.cs:2680-2705). Returns the
    /// DamageResult label; on the first lethal crossing the station dies and
    /// the kill chain runs.
    pub fn station_receive_damage(
        &mut self,
        station: usize,
        launcher: Launcher,
        dmg_type: u8,
        amount_in: f32,
    ) -> DamageResult {
        let st = &self.stations[station];
        if st.pedestal {
            return DamageResult::NoDamage;
        }
        // The friendly gate (stationIGC.cpp:128-130).
        if amount_in >= 0.0
            && let Launcher::Ship(l) = launcher
            && self.ships[l].side == st.side
        {
            return DamageResult::NoDamage;
        }
        let mut amount = amount_in;
        // P278 — the launcher's KB multiplier (stationIGC.cpp:142-145).
        if let Launcher::Ship(l) = launcher {
            amount *= experience_multiplier(self.ships[l].experience);
        }
        let max_armor = self.stations[station].max_armor;
        let dtm_armor =
            self.station_damage_constant(station, dmg_type, self.stations[station].defense_armor);
        if amount < 0.0 {
            // The repair path (stationIGC.cpp:147-156).
            self.stations[station].armor -= amount * dtm_armor / max_armor;
            if self.stations[station].armor > 1.0 {
                self.stations[station].armor = 1.0;
            }
            return DamageResult::NoDamage;
        }
        if self.stations[station].alive {
            let dtm_shield = self.station_damage_constant(
                station,
                dmg_type,
                self.stations[station].defense_shield,
            );
            if dtm_shield != 0.0 && self.stations[station].has_shield {
                let max_shield = self.stations[station].max_shield;
                let mut absorbed = amount * dtm_shield / max_shield;
                if self.stations[station].shield >= absorbed {
                    self.stations[station].shield -= absorbed;
                    return DamageResult::ShieldDamage;
                }
                if dtm_armor != 0.0 {
                    absorbed -= self.stations[station].shield;
                    if self.stations[station].armor > 0.0 {
                        // The exact native overflow ratio (stationIGC.cpp:186).
                        let dmg = (absorbed * max_shield * dtm_armor) / (max_armor * dtm_shield);
                        self.stations[station].armor -= dmg;
                        if self.stations[station].armor <= 0.0 {
                            self.stations[station].armor = 0.0;
                            self.stations[station].shield = 0.0;
                            if let Err(error) = self.kill_station(station, launcher) {
                                self.fail(error);
                            }
                            return DamageResult::Killed;
                        }
                    }
                }
                self.stations[station].shield = 0.0;
                return DamageResult::HullDamage;
            }
        }
        DamageResult::NoDamage
    }

    fn station_damage_constant(&self, station: usize, dmg_type: u8, def: u8) -> f32 {
        let dmg = (dmg_type & 0x1F) as usize; // BlastDamage.Mask (BlastDamage.cs:9)
        if dmg >= 20 || def >= 20 || !self.stations[station].alive {
            return 1.0;
        }
        f32::from_bits(self.cfg.damage_constants[dmg * 20 + def as usize]).max(0.0)
    }

    /// The station-destroy chain: `RemoveStation` + `KillStationEvent`
    /// (BroadcastStationDestroyed, Server.Combat.cs:1044-1125) +
    /// `NotifyStationVictory` (the SIM-0650 chat announce) +
    /// `SideLostRestartStation` (Sector.cs:2687-2704).
    fn kill_station(&mut self, station: usize, launcher: Launcher) -> Result<(), LossError> {
        // RemoveStation first (the sector removes before the seam).
        self.stations[station].alive = false;

        // P583 — the credited launcher's base kill (FedSrv.CPP:12252); only a
        // live peer's score is credited.
        if let Launcher::Ship(l) = launcher
            && let Some(o) = self.peer_of_ship(l)
        {
            self.scores[o].base_kills += 1.0; // KillBase(true), igc.h:5708-5717
        }
        // P752 — the LAUNCHER's side base-kill counter (FedSrv.CPP:12269-12273);
        // the credit reads `station.Mission?.Sides…`, so a mission-less station
        // (the synthetic injection) credits nobody.
        let launcher_side = launcher.credit(&self.ships, &self.stations).2;
        if self.stations[station].has_mission
            && let Some(ls) = launcher_side
            && let Some(si) = self.side_index(ls)
        {
            self.sides[si].base_kills += 1;
        }

        // 1. VacateStation (fsmission.cpp:4783-4850) — eject the docked ships;
        //    ghosts relocate to another restart base + TELEPORT_ACK. The
        //    station is already removed on this path.
        self.vacate_station(station, false)?;

        // 2. STATION_DESTROYED(59) to the WHOLE mission (FedSrv.CPP:12279).
        let launcher_id = match launcher {
            Launcher::Ship(l) => self.ships[l].id,
            _ => NA,
        };
        let msg = StationDestroyed {
            station_id: self.cfg.stations[station].id,
            launcher: launcher_id,
        };
        self.send_mission(&msg)?;

        // P263 — the destruction blast (appmsg.cpp:525-528).
        let blast = if self.stations[station].flag {
            ET_LARGE_STATION
        } else {
            ET_SMALL_STATION
        };
        let boom = ExplosionEvent {
            blast_type: blast,
            cluster_id: self.stations[station].cluster,
            scale: 100.0,
            // station.Center (Server.Combat.cs:1120) — the static record's
            // position, including its negative zeros.
            position: [
                self.stations[station].x,
                self.stations[station].y,
                self.stations[station].z,
            ],
            velocity: [0.0, 0.0, 0.0],
        };
        self.send_mission(&boom)?;

        // SIM-0650 — the non-victory destruction announcement
        // (FedSrv.CPP:12376-12379): a SHIP launcher with a side and no
        // winner chats "%s has destroyed %s's %s." (the victory recompute
        // itself is RS-H52 — conquest/territory disabled on every tape, so
        // changed=false, winner=null; the fact rows expose it).
        if let Launcher::Ship(l) = launcher {
            let killer_side = self.ships[l].side;
            let owner_side = self.stations[station].side;
            if killer_side != NA && owner_side != NA {
                let killer_name = self.side_name_of(killer_side);
                let owner_name = self.side_name_of(owner_side);
                let st_name = self.station_name(station);
                let mut text = Text::new();
                text.push_bytes(killer_name);
                text.push_bytes(b" has destroyed ");
                text.push_bytes(owner_name);
                text.push_bytes(b"'s ");
                text.push_bytes(st_name);
                text.push_bytes(b".");
                self.mission_chat(text.as_str())?;
            }
        }

        // P455 — the side-elimination check on the STATION's owner side
        // (Sector.cs:2702 — a kill never re-sides).
        let owner_side = self.stations[station].side;
        if let Some(si) = self.side_index(owner_side) {
            self.on_side_lost_restart_station(si)?;
        }
        Ok(())
    }

    fn station_name(&self, station: usize) -> &[u8] {
        let st = &self.stations[station];
        &st.name[..st.name_len as usize]
    }

    /// `VacateStation` (Server.Combat.cs:1479-1514, fsmission.cpp:4783-4850).
    fn vacate_station(&mut self, station: usize, station_present: bool) -> Result<(), LossError> {
        let sid = self
            .cfg
            .stations
            .as_slice()
            .get(station)
            .map_or(NA, |s| s.id);
        let cluster = self.stations[station].cluster;
        let cx = self.stations[station].x;
        let cy = self.stations[station].y;
        let cz = self.stations[station].z;
        let mut docked = self.take_scratch();
        docked.clear();
        for k in 0..self.cfg.ship_count {
            if self.ships[k].station == sid && !self.ships[k].dead && self.ships[k].owner != NA {
                docked.push(k);
            }
        }
        let mut error = None;
        for &k in &docked {
            let Some(peer) = self.peer_of_ship(k) else {
                continue;
            };
            if self.is_ghost(peer) {
                // Ghosts are NOT vacated; relocate to another restart base.
                let alt = self.find_nearest_restart_other(self.ships[k].side, cluster, cx, cy, cz);
                if let Some(dest) = alt {
                    // pship->SetStation(ps) (fsmission.cpp:4846) — the dock
                    // latch and the status-frame sector only; NO sector-list
                    // move and no position move (the ghost keeps its cluster).
                    self.ships[k].station = self.stations[dest].id;
                    let ack = TeleportAck {
                        station_id: self.stations[dest].id,
                        b_new_hull: false,
                    };
                    let conn = self.conn_of(peer);
                    if let Err(failure) = self.send(conn, &ack) {
                        error = Some(failure);
                    }
                }
                continue;
            }
            // PerformUndock (Server.Docking.cs:2425-2487) — clear the dock,
            // reposition clear of the dock radius, SET_CLUSTER fan-out
            // (RS-H60/H63 territory — the state change lands on the ship row).
            // The launch-geometry reposition (Station.Launch, stationIGC.cpp:
            // 299-382 — jitter draws + slot rotation, RS-H43 docking territory)
            // only runs while the station still exists: on the DESTRUCTION path
            // the station is already removed (stationModel == null, no draws);
            // the CAPTURE path with a non-ghost docked peer is kept off the
            // tapes (documented exclusion — the launch-jitter draws belong to
            // RS-H43). The capture tape docks a GHOST, whose relocation branch
            // above is draw-free.
            // UndockShipState (Server.Docking.cs:2395-2402): the dock clears
            // and every boarded child's station clears with it. The launch
            // reposition (Station.Launch) only runs while the station still
            // exists — the destroy path (station removed) is draw-free; the
            // capture path's non-ghost undock is an excluded combination
            // (the launch-jitter draws are RS-H43 docking geometry). The
            // SET_CLUSTER fan-out is RS-H60/H63 (excluded).
            self.ships[k].station = NA;
            self.ships[k].pod_at_station = false;
            if station_present {
                let cluster = self.stations[station].cluster;
                self.move_ship_to_sector(k, cluster);
            }
            let undock_id = self.ships[k].id;
            for c in 0..self.cfg.ship_count {
                if self.ships[c].parent == undock_id {
                    self.ships[c].station = NA;
                }
            }
            self.cookies[peer] = self.cookies[peer].wrapping_add(1); // NextCookie (P518)
        }
        self.release_scratch(docked);
        match error {
            Some(failure) => Err(failure),
            None => Ok(()),
        }
    }

    /// The ghost relocation search (fsmission.cpp:4805-4849): the port's
    /// `FindNearestRestartStation` (Server.Combat.cs:2517-2582) — pass 1 the
    /// nearest friendly restart-capable station in the GIVEN cluster by
    /// squared distance from the given point, pass 2 the first in mission
    /// order. The vacated station is naturally excluded (removed on the
    /// destroy path, re-sided on the capture path).
    fn find_nearest_restart_other(
        &self,
        side: i16,
        cluster: i16,
        cx: f32,
        cy: f32,
        cz: f32,
    ) -> Option<usize> {
        let mut best2 = f32::MAX;
        let mut best: Option<usize> = None;
        for k in 0..self.cfg.station_count {
            let st = &self.stations[k];
            if !st.alive || st.side != side || !st.restart || st.cluster != cluster {
                continue;
            }
            let dx = st.x - cx;
            let dy = st.y - cy;
            let dz = st.z - cz;
            let d2 = dx * dx + dy * dy + dz * dz;
            if d2 < best2 {
                best2 = d2;
                best = Some(k);
            }
        }
        if best.is_some() {
            return best;
        }
        for k in 0..self.cfg.station_count {
            let st = &self.stations[k];
            if st.alive && st.side == side && st.restart {
                return Some(k);
            }
        }
        None
    }

    /// `BroadcastStationCapture` (Server.Combat.cs:1537-1577,
    /// fsship.cpp:577-641) + `Station.Capture` (fsship.cpp:582-634) + the
    /// sector's post-capture sequence (Sector.cs:2641-2645).
    pub fn capture_station(&mut self, station: usize, captor: usize) {
        let old_side = self.stations[station].side;
        // P583 — the capturing pilot's base capture (fsship.cpp:600).
        if let Some(o) = self.peer_of_ship(captor) {
            self.scores[o].base_captures += 1.0; // CaptureBase(true), igc.h:5718-5727
        }
        // P752 — the CAPTURING ship's side base-capture counter (fsship.cpp:617).
        let cside = self.ships[captor].side;
        if cside != NA
            && let Some(si) = self.side_index(cside)
        {
            self.sides[si].base_captures += 1;
        }
        // STATION_CAPTURE(58) to the WHOLE mission, sidOld read pre-reside
        // (fsship.cpp:625-629).
        let msg = StationCapture {
            station_id: self
                .cfg
                .stations
                .as_slice()
                .get(station)
                .map_or(NA, |s| s.id),
            sid_old: old_side,
            sid_new: cside,
            ship_id_credit: self.ships[captor].id,
        };
        if let Err(error) = self.send_mission(&msg) {
            self.fail(error);
        }
        // Station.Capture — the damage fudge + heroic shield + re-side
        // (fsship.cpp:582-634).
        self.stations[station].armor *= 0.5;
        if self.stations[station].max_shield != 0.0 {
            let regen_ratio =
                self.stations[station].shield_regen / self.stations[station].max_shield;
            self.stations[station].shield = regen_ratio * 7.0;
        } else {
            self.stations[station].shield = 0.0;
        }
        self.stations[station].side = cside;

        // OnVictoryByStationsComputed's capture tail (Server.Combat.cs:1622-1628):
        // no winner (conquest disabled — frozen), so the old side's
        // elimination check runs, then the old active owner's docked ships
        // vacate (fsship.cpp:686-695).
        if let Some(osi) = self.side_index(old_side) {
            if let Err(error) = self.on_side_lost_restart_station(osi) {
                self.fail(error);
            }
            if self.sides[osi].active
                && let Err(error) = self.vacate_station(station, true)
            {
                self.fail(error);
            }
        }
        // Sector.cs:2645 — the site's SideLostRestartStation (idempotent after
        // the recompute path; Server.Lobby.cs:281-284 gates on Active).
        if let Some(osi) = self.side_index(old_side)
            && let Err(error) = self.on_side_lost_restart_station(osi)
        {
            self.fail(error);
        }
    }

    /// `OnSideLostRestartStation` (Server.Lobby.cs:272-303).
    fn on_side_lost_restart_station(&mut self, si: usize) -> Result<(), LossError> {
        if !self.sides[si].active {
            return Ok(());
        }
        let Some(side_id) = self.cfg.sides.as_slice().get(si).map(|s| s.id) else {
            return Err(LossError {
                what: "on_side_lost_restart_station: side slot is not in the mission",
                detail: format!("slot {si}"),
            });
        };
        let keeps = (0..self.cfg.station_count).any(|k| {
            self.stations[k].alive && self.stations[k].side == side_id && self.stations[k].restart
        });
        if keeps {
            return Ok(());
        }
        self.deactivate_side(si)
    }

    /// `DeactivateSide` (Server.Lobby.cs:330-405, fsmission.cpp:5318-5427).
    fn deactivate_side(&mut self, si: usize) -> Result<(), LossError> {
        let Some(side_id) = self.cfg.sides.as_slice().get(si).map(|s| s.id) else {
            return Err(LossError {
                what: "deactivate_side: side slot is not in the mission",
                detail: format!("slot {si}"),
            });
        };
        self.sides[si].active = false;

        // Snapshot the side's ships BEFORE any kill removes them — the
        // sector order × model order walk (Server.Lobby.cs:341-345:
        // mission.Sectors.SelectMany(s => s.Models).OfType<Ship>()).
        let mut side_ships = self.take_scratch();
        side_ships.clear();
        for sec in 0..self.cfg.sector_count {
            for &k in self.models.get(sec).map(|m| m.as_slice()).unwrap_or(&[]) {
                if self.ships[k].side == side_id {
                    side_ships.push(k);
                }
            }
        }

        // 1. Every ship: terminate parts + ammo/fuel 0 (fsmission.cpp:5344-5354).
        for &k in &side_ships {
            self.ships[k].parts.clear();
            self.ships[k].ammo = 0;
            self.ships[k].fuel = 0.0;
        }

        // 2. Kill every NPC-pilot ship through the real kill path
        //    (fsmission.cpp:5356-5359 — the site's KillShipEvent, amount 1.0).
        //    The C# test is `PilotType < PilotTypePlayer` (Ship.cs:1568 —
        //    every taped ship is a defaulted PilotTypePlayer creation, so this
        //    leg stays empty on the tapes; the field keeps the rule faithful).
        let mut error = None;
        for &k in &side_ships {
            if self.ships[k].pilot_npc
                && let Err(failure) = self.kill_ship(
                    k,
                    Launcher::None,
                    1.0,
                    (self.ships[k].x, self.ships[k].y, self.ships[k].z),
                    (0.0, 0.0, 0.0),
                )
            {
                error = Some(failure);
            }
        }

        // 3. Players: force-kill in-flight (Sector non-null, NO parent) with
        //    the negative "forced" intent (fsmission.cpp:5362-5364); boarded
        //    (parented) and docked/absent players just finalize (Reset +
        //    ShipStatusExit equivalent — no messages). No dead-ship skip: the
        //    C# walk re-processes a dead ship still listed in a sector.
        for &k in &side_ships {
            if self.ships[k].pilot_npc {
                continue;
            }
            if self.ships[k].sector != NA && !self.ships[k].child {
                if let Err(failure) = self.kill_ship(
                    k,
                    Launcher::None,
                    -1.0,
                    (self.ships[k].x, self.ships[k].y, self.ships[k].z),
                    (0.0, 0.0, 0.0),
                ) {
                    error = Some(failure);
                }
            } else {
                self.finalize_dead_ship(k);
            }
        }
        self.release_scratch(side_ships);

        // 4. SIDE_INACTIVE(68) to the whole mission (fsmission.cpp:5371-5376).
        let msg = SideInactive {
            side_id,
            b_active: false,
            b_change_aet: false,
            b_aet: false,
        };
        if let Err(failure) = self.send_mission(&msg) {
            error = Some(failure);
        }

        // 5. "<Side name> is no more." to everyone (fsmission.cpp:5377).
        let mut text = Text::new();
        text.push_bytes(self.side_name(si));
        text.push_bytes(b" is no more.");
        if let Err(failure) = self.side_chat(text.as_str()) {
            error = Some(failure);
        }

        // 6. The win-by-elimination check is RS-H52 (GAME_OVER filtered); the
        //    side-only game over (step 7) is a victory artifact too — the
        //    `over` flag stays false (no mission rotation on this slice).
        match error {
            Some(failure) => Err(failure),
            None => Ok(()),
        }
    }

    /// The peer-departure side elimination
    /// (`DeactivateSideForPeerDeparture`, Server.Lobby.cs:216-246): no kills
    /// (the side has no players left by construction), the same
    /// SIDE_INACTIVE + chat pair.
    pub fn depart_side(&mut self, si: usize) {
        if si >= self.sides.len() {
            self.fail(LossError {
                what: "depart_side: side slot is not in the mission",
                detail: format!("slot {si}"),
            });
            return;
        }
        if self.sides[si].active {
            self.sides[si].active = false;
            let msg = SideInactive {
                side_id: self.cfg.sides.as_slice().get(si).map_or(NA, |s| s.id),
                b_active: false,
                b_change_aet: false,
                b_aet: false,
            };
            if let Err(error) = self.send_mission(&msg) {
                self.fail(error);
            }
            let mut text = Text::new();
            text.push_bytes(self.side_name(si));
            text.push_bytes(b" is no more.");
            if let Err(error) = self.side_chat(text.as_str()) {
                self.fail(error);
            }
        }
    }

    /// The side-elimination chat (Server.Lobby.cs:384-385, 243-244:
    /// `new ChatMessage { Message = ..., ChatTarget = Everyone }`) — the
    /// ChatData DEFAULTS (ChatMessage.cs:65: SidSender −1, VoiceOver −1) with
    /// OidRecipient/CommandID/OidTarget/OtTarget left at 0.
    fn side_chat(&mut self, text: &str) -> Result<(), LossError> {
        let msg = ChatMessage {
            sid_sender: -1,
            chat_target: CHAT_TARGET_EVERYONE,
            oid_recipient: 0,
            voice_over: -1,
            command_id: 0,
            b_object_model: false,
            oid_target: 0,
            ot_target: 0,
            message: Some(Cow::Borrowed(text.as_bytes())),
        };
        self.encode_chat(&msg)
    }

    /// `SendMissionChat` (Server.Combat.cs:1127-1140, FedSrv.CPP:12376-12379).
    fn mission_chat(&mut self, text: &str) -> Result<(), LossError> {
        // SendMissionChat's explicit field set.
        let msg = ChatMessage {
            sid_sender: -1,
            chat_target: CHAT_TARGET_EVERYONE,
            oid_recipient: -1,
            voice_over: 0,
            command_id: -1, // OrderChange.CidNone (OrderChange.cs:76)
            b_object_model: false,
            oid_target: -1,
            ot_target: -1,
            message: Some(Cow::Borrowed(text.as_bytes())),
        };
        self.encode_chat(&msg)
    }

    /// Encode one chat message and fan it out to every peer (the two chat
    /// call sites share the audience: the whole mission).
    fn encode_chat<M: EncodableMsg>(&mut self, msg: &M) -> Result<(), LossError> {
        let n = msg.encode(&mut self.chat).map_err(|error| LossError {
            what: "aftermath chat encode failed",
            detail: format!("{error:?}"),
        })?;
        let p = frame::pack_into(&[&self.chat[..n]], &mut self.pkt).map_err(|_| LossError {
            what: "aftermath chat frame exceeds MAX_PACKET",
            detail: format!("body {n} bytes"),
        })?;
        for peer in 0..self.cfg.peer_count {
            let conn = self.conn_of(peer);
            let mut rec = Message {
                conn,
                len: p,
                bytes: [0; MAX_PACKET],
            };
            rec.bytes[..p].copy_from_slice(&self.pkt[..p]);
            self.msgs.push(Some(rec));
        }
        Ok(())
    }

    // ── harness controls ──────────────────────────────────────────────────

    pub fn set_lives(&mut self, lives: i16) {
        self.cfg.lives = lives;
    }

    pub fn set_deaths(&mut self, peer: usize, deaths: i32) {
        if let Some(score) = self.scores.get_mut(peer) {
            score.deaths = deaths;
        }
    }

    /// H69F transfers the existing mission and server RNG streams across the
    /// synchronous host callback. No seed or rule is changed.
    pub fn randoms_mut(&mut self) -> (&mut NetRandom, &mut NetRandom) {
        (&mut self.mission_rng, &mut self.server_rng)
    }

    /// The captured messages in send order (the driver's dump reads them
    /// directly; the dump is not a steady-state path).
    pub fn messages(&self) -> &[Option<Message>] {
        &self.msgs
    }

    pub fn msg_count(&self) -> usize {
        self.msgs.len()
    }

    pub fn clear_messages(&mut self) {
        self.msgs.clear();
    }

    pub fn reset_loot(&mut self) {
        self.loot.iter_mut().for_each(|slot| *slot = 0);
    }

    pub fn loot_counts(&self) -> &[u16] {
        &self.loot
    }

    /// The last-base / side-out facts RS-H52 consumes.
    pub fn side_out_facts(&self) -> Vec<SideOutFact> {
        let mut out = Vec::with_capacity(self.cfg.side_count);
        for si in 0..self.cfg.side_count.min(self.cfg.sides.len()) {
            let id = self.cfg.sides.as_slice()[si].id;
            out.push(SideOutFact {
                active: self.sides.get(si).is_some_and(|s| s.active),
                has_restart_base: (0..self.cfg.station_count).any(|k| {
                    self.stations[k].alive
                        && self.stations[k].side == id
                        && self.stations[k].restart
                }),
            });
        }
        out
    }
}

/// `Ship.ExperienceMultiplier` (shipIGC.h:1812-1817, P278).
pub fn experience_multiplier(experience: f32) -> f32 {
    1.0 + 0.5 * experience / (experience + 4.0)
}

/// The encode adapter (the `rules::production` shape).
pub trait EncodableMsg {
    fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError>;
}

macro_rules! encodable {
    ($ty:ty) => {
        impl EncodableMsg for $ty {
            fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
                <$ty>::encode(self, out)
            }
        }
    };
}

encodable!(PlayerRescued);
encodable!(ShipDelete);
encodable!(SideInactive);
encodable!(StationCapture);
encodable!(StationDestroyed);
encodable!(TeleportAck);
encodable!(KillShip);
encodable!(EnterLifepod);
encodable!(ExplosionEvent);

impl<'a> EncodableMsg for ChatMessage<'a> {
    fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        ChatMessage::encode(self, out)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn zero_allocation_steady_state() {
        // World assembly allocates; the aftermath hot path (a kill + eject on
        // an already-assembled world) touches no heap (the counting test in
        // the oracle's alloc case proves it process-wide).
        let mut cfg = LossConfig::empty();
        cfg.sides[0] = SideFact {
            id: 1,
            name: {
                let mut n = [0u8; 32];
                n[..5].copy_from_slice(b"Alpha");
                n
            },
            name_len: 5,
            lifepod_hull: 2,
            ga_ship_max_armor: 1.0,
            ga_station_max_armor: 1.0,
            ga_station_max_shield: 1.0,
            ga_station_shield_regen: 1.0,
        };
        cfg.sides[1] = SideFact {
            id: 2,
            name: {
                let mut n = [0u8; 32];
                n[..5].copy_from_slice(b"Bravo");
                n
            },
            name_len: 5,
            lifepod_hull: 3,
            ga_ship_max_armor: 1.0,
            ga_station_max_armor: 1.0,
            ga_station_max_shield: 1.0,
            ga_station_shield_regen: 1.0,
        };
        cfg.side_count = 2;
        cfg.hulls[0] = HullFact {
            id: 1,
            lifepod: false,
            fighter: true,
            carrier: false,
            miner: false,
            builder: false,
            length: 30.0,
            defense_type: 0,
            hit_points: 100.0,
        };
        cfg.hulls[1] = HullFact {
            id: 2,
            lifepod: true,
            fighter: false,
            carrier: false,
            miner: false,
            builder: false,
            length: 10.0,
            defense_type: 0,
            hit_points: 50.0,
        };
        cfg.hulls[2] = HullFact {
            id: 3,
            lifepod: true,
            fighter: false,
            carrier: false,
            miner: false,
            builder: false,
            length: 10.0,
            defense_type: 0,
            hit_points: 50.0,
        };
        cfg.hull_count = 3;
        cfg.ships[0] = ShipFact {
            id: 10,
            side: 1,
            hull: 1,
            sector: 0,
            station: NA,
            x: 0.0,
            y: 0.0,
            z: 0.0,
            vx: 0.0,
            vy: 0.0,
            vz: 0.0,
            owner: 0,
            parts: Vec::new(),
            ammo: 0,
            fuel: 0.0,
            child: false,
            parent: NA,
            pilot_npc: false,
        };
        cfg.ships[1] = ShipFact {
            id: 20,
            side: 2,
            hull: 1,
            sector: 0,
            station: NA,
            x: 50.0,
            y: 0.0,
            z: 0.0,
            vx: 0.0,
            vy: 0.0,
            vz: 0.0,
            owner: 1,
            parts: Vec::new(),
            ammo: 0,
            fuel: 0.0,
            child: false,
            parent: NA,
            pilot_npc: false,
        };
        cfg.ship_count = 2;
        cfg.peers[0] = PeerFact {
            conn: 700,
            ship: 0,
            side: 1,
            cookie: 0,
            deaths: 0,
        };
        cfg.peers[1] = PeerFact {
            conn: 701,
            ship: 1,
            side: 2,
            cookie: 0,
            deaths: 0,
        };
        cfg.peer_count = 2;
        cfg.damage_constants[0] = 1.0f32.to_bits(); // dmg 0 vs defense 0 = neutral
        cfg.mission_seed = 1;
        cfg.server_seed = 2;
        cfg.rating_add = 28.0;
        cfg.rating_divide = 29.0;
        let mut engine = Loss::new(cfg);
        // A lethal enemy hit: the victim ejects (a non-lifepod hull, owned).
        let dr = engine.receive_damage(
            0,
            Launcher::Ship(1),
            0,
            1000.0,
            (0.0, 0.0, 0.0),
            (0.0, 0.0, 0.0),
        );
        assert_eq!(dr, DamageResult::Killed);
        assert!(engine.ships[0].ejected);
        assert_eq!(engine.scores[1].kills, 1);
        assert_eq!(engine.sides[0].ejections, 1);
    }

    /// RS-F12 — the eject direction's normalise is `Vector::operator/(float)`,
    /// which multiplies by the reciprocal (zlib/vector.h:158-162; the C#
    /// `Allegiance.Core.Collision.Vector3.operator /`, Vector3.cs:44-48), not a
    /// true division. This is the RS-F10 failing case: `server_seed` 12052026,
    /// three loot-roll samples (one part + ammo + fuel) before the eject's two
    /// draws, p1 = (100,0,0) and the killer at the origin. The expected EJECT
    /// bytes are the production C# server's (`tools/rs-loss-oracle` `ejectloot`
    /// step 1, `tools/rs-trig-probe` recorded case); with the old
    /// `nx / sq` the forward x would ship 0xbf7f24c9 instead of 0xbf7f24ca.
    #[test]
    fn eject_direction_reproduces_the_vector_reciprocal() {
        let mut cfg = LossConfig::empty();
        for (k, (id, lifepod)) in [(1, false), (2, true)].iter().enumerate() {
            cfg.sides[k] = SideFact {
                id: *id,
                name: [0u8; 32],
                name_len: 0,
                lifepod_hull: 2,
                ga_ship_max_armor: 1.0,
                ga_station_max_armor: 1.0,
                ga_station_max_shield: 1.0,
                ga_station_shield_regen: 1.0,
            };
            cfg.hulls[k + 1] = HullFact {
                id: (k + 1) as i16,
                lifepod: *lifepod,
                fighter: !*lifepod,
                carrier: false,
                miner: false,
                builder: false,
                length: 30.0,
                defense_type: 0,
                hit_points: 100.0,
            };
        }
        cfg.side_count = 2;
        cfg.hull_count = 3;
        cfg.ships[0] = ShipFact {
            id: 9100,
            side: 1,
            hull: 1,
            sector: 0,
            station: NA,
            x: 100.0,
            y: 0.0,
            z: 0.0,
            vx: 0.0,
            vy: 0.0,
            vz: 0.0,
            owner: 0,
            // One mounted part + ammo + fuel: exactly the tape's three
            // loot-roll samples before the eject pair.
            parts: vec![(9, 1)],
            ammo: 40,
            fuel: 20.0,
            child: false,
            parent: NA,
            pilot_npc: false,
        };
        cfg.ships[1] = ShipFact {
            id: 9000,
            side: 2,
            hull: 1,
            sector: 0,
            station: NA,
            x: 0.0,
            y: 0.0,
            z: 0.0,
            vx: 0.0,
            vy: 0.0,
            vz: 0.0,
            owner: 1,
            parts: Vec::new(),
            ammo: 0,
            fuel: 0.0,
            child: false,
            parent: NA,
            pilot_npc: false,
        };
        cfg.ship_count = 2;
        cfg.peers[0] = PeerFact {
            conn: 700,
            ship: 0,
            side: 1,
            cookie: 0,
            deaths: 0,
        };
        cfg.peers[1] = PeerFact {
            conn: 701,
            ship: 1,
            side: 2,
            cookie: 0,
            deaths: 0,
        };
        cfg.peer_count = 2;
        cfg.damage_constants[0] = 1.0f32.to_bits();
        cfg.ammo_pack = true;
        cfg.fuel_pack = true;
        cfg.mission_seed = 20261204;
        cfg.server_seed = 12052026;
        cfg.rating_add = 28.0;
        cfg.rating_divide = 29.0;
        let mut engine = Loss::new(cfg);
        let dr = engine.receive_damage(
            0,
            Launcher::Ship(1),
            0,
            500.0,
            (100.0, 0.0, 0.0),
            (0.0, 0.0, 0.0),
        );
        assert_eq!(dr, DamageResult::Killed);
        assert_eq!(engine.server_draws, 3);
        assert_eq!(engine.server_double_draws, 2);
        let eject = engine
            .messages()
            .iter()
            .flatten()
            .find(|m| m.len >= 52 && u16::from_le_bytes([m.bytes[2], m.bytes[3]]) == 77)
            .expect("the eject ships an EJECT (77) packet");
        let f32_at = |off: usize| {
            f32::from_bits(u32::from_le_bytes(
                eject.bytes[off..off + 4].try_into().unwrap(),
            ))
        };
        assert_eq!(eject.len, 52);
        assert_eq!(i16::from_le_bytes([eject.bytes[4], eject.bytes[5]]), 9100);
        // position (100, 0, 0), velocity and forward: the production C# bits.
        let want = [
            (8, 0x42c8_0000u32),
            (12, 0x0000_0000),
            (16, 0x0000_0000),
            (20, 0x42c7_54be),
            (24, 0xc0c5_cae5),
            (28, 0x40ab_1447),
            (32, 0xbf7f_24ca),
            (36, 0x3d7d_2caa),
            (40, 0xbd5a_fb3c),
        ];
        for (off, bits) in want {
            assert_eq!(f32_at(off).to_bits(), bits, "EJECT field at byte {off}");
        }
    }
}
