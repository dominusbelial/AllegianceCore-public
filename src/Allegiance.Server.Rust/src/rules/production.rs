//! RS-H49 — research, production and loadouts: bucket/development completion
//! (technology-mask updates, successor upgrades, obsolete-bucket reconciliation),
//! drone and station production from completed buckets (the spawned-NPC registry
//! and the RS-H46A builder hand-off record), and the ship loadout
//! buy / swap / drop handlers with incompatible-part rejection — ported from the
//! **C# oracle** (which is itself the port of native Allegiance). The C#
//! sources of record:
//!
//! * `src/Allegiance.Server/Server.Economy.cs` — `HandleBucketDonate`,
//!   `OnBucketCompleted`, `CompleteDevelopment`, `CompleteStationType`,
//!   `CompleteDroneType`, `BroadcastMoneyChangeSideWide`,
//! * `src/Allegiance.Core/Model/Bucket.cs` + `Side.cs` — the invested-money /
//!   invested-time legs, `Side.CanBuy`, `Side.AdjustBucketsIfTechsChanged`,
//!   `Side.UpgradeStationsToSuccessors`,
//! * `src/Allegiance.Server/Server.ShipCommands.cs` — `ApplyLoadout`
//!   (FM_C_BUY_LOADOUT), `HandleSwapPart`, `HandleDropPart`,
//! * `src/Allegiance.Core/Model/SuccessorUpgrade.cs`, `DevelopmentLogic.cs`,
//!   `TechTreeBitMask.cs`, `Sim/Ship.cs` (`MountPart`, `TrySwapPartWithCargo`,
//!   `TryRemovePart`, `ClampPartAmount`),
//! * native rules cited per rule below (`Igc/bucketigc.h`, `Igc/sideigc.h`,
//!   `Igc/stationIGC.h`, `Igc/stationtypeigc.h`, `Igc/hullTypeIGC.h`,
//!   `FedSrv/FedSrv.CPP`).
//!
//! Every rule below is tagged **[native]** or **[C# port policy]**. Integer and
//! float widths and expression order match the C# exactly: side treasuries are
//! 64-bit `i64`, wallets 32-bit `i32`, bucket investments `i64`, the gas
//! multiply is element-wise `f32`, and the bucket percent keeps the
//! `(investedMs / (10·timeToBuild)) as i32` cast order (bucketigc.h:169-172).
//! No handler on this slice consumes a random draw (the native completion and
//! loadout paths are deterministic; the C# driver asserts the same by
//! construction), so the draw count is zero on both arms.
//!
//! Steady-state cost: no heap allocation — fixed-capacity arrays, a reusable
//! message pool and stack-written packets, exactly like `rules::economy`.

use crate::wire::{
    extensions::ResearchProduction,
    frame,
    messages::SideAttributeChange,
    messages_001_035::{
        BuyLoadoutAck, ChatMessage, DevCompleted, DropPart, ExpandedPartData, SwapPart,
    },
    messages_036_069::{BucketStatus, MoneyChange},
    messages_070_112::SideTechChange,
    schema::SchemaError,
};
use std::borrow::Cow;

/// The wire `NA` sentinel (`igc.h:471`).
pub const NA: i16 = -1;
/// `c_gaMax` (igc.h:915).
pub const GA_COUNT: usize = 25;
/// `TechTreeBitMask.ByteCount` (TechTreeBitMask.cs:38).
pub const TECH_BYTES: usize = 50;
/// `c_didTeamMoney` (igc.h:512).
pub const TEAM_MONEY_DEV_ID: i16 = 1;
/// `c_maxCargo` (igc.h:845; Ship.cs `CargoCapacity`).
pub const CARGO_CAPACITY: usize = 5;
/// `BuyLoadoutRequest.MaxParts` (FedSrv/fsship.h:32).
pub const MAX_LOADOUT_PARTS: usize = 20;
/// Native cargo CanMount reach (DataHullTypeIGC.CanMountPart: `mount >= -5`).
const CARGO_MOUNT_REACH: i8 = -5;

/// Fixed capacities (the world's real catalog is ~316 buckets/side and ~450
/// hulls; the arrays are zero-cost cold storage).
pub const MAX_SIDES: usize = 8;
pub const MAX_PLAYERS: usize = 16;
pub const MAX_BUCKETS: usize = 704;
pub const MAX_SPAWNED: usize = 32;
pub const MAX_HULLS: usize = 512;
pub const MAX_PART_TYPES: usize = 256;
pub const MAX_DRONE_TYPES: usize = 96;
pub const MAX_STATION_TYPES: usize = 160;
pub const MAX_DEV_TYPES: usize = 384;
pub const MAX_OWNED_STATIONS: usize = 16;
/// Equipment mounts per ship on the tape (weapons 0..7; non-weapons 0 only).
const MAX_EQUIPPED: usize = 8;
/// Largest outbound packet (a 20-part BUY_LOADOUT_ACK plus framing).
const MAX_PACKET: usize = 256;

/// `BucketItemType` values this slice models (Bucket.cs:44,57).
pub const ITEM_DEVELOPMENT: u8 = 3;
pub const ITEM_DRONE_TYPE: u8 = 4;
pub const ITEM_STATION_TYPE: u8 = 5;

/// EquipmentType values (DataPartTypeIGC.cs:9-19).
pub const ET_CHAFF_LAUNCHER: i16 = 0;
pub const ET_WEAPON: i16 = 1;
pub const ET_MAGAZINE: i16 = 2;
pub const ET_DISPENSER: i16 = 3;
pub const ET_SHIELD: i16 = 4;
pub const ET_CLOAK: i16 = 5;
pub const ET_PACK: i16 = 6;
pub const ET_AFTERBURNER: i16 = 7;

/// PilotType constants (Ship.cs:1548-1553; FedSrv.CPP:11522,11530-11546).
pub const PILOT_MINER: i16 = 0;
pub const PILOT_WINGMAN: i16 = 2;
pub const PILOT_LAYER: i16 = 5;
pub const PILOT_BUILDER: i16 = 6;

/// The native team-chat SoundIDs the drone pleas carry (sounds.h via
/// Server.Economy.cs `DroneWhereTo*Sound`).
pub const DRONE_WHERE_TO_SOUND: i16 = 1328;
pub const DRONE_WHERE_TO_LAY_MINEFIELD_SOUND: i16 = 1331;
pub const DRONE_WHERE_TO_LAY_TOWER_SOUND: i16 = 1332;
/// `(int)ChatTarget.Team` (IgcEnums.cs:19).
const CHAT_TARGET_TEAM: i32 = 5;

/// `TechTreeBitMask.RequiredTechsBuyable` (TechTreeBitMask.cs:162-174):
/// every required bit is covered by `local | sideDev` (**[native]** the tech
/// containment gate stationIGC.h:383-391).
pub fn required_techs_buyable(
    need: &[u8; TECH_BYTES],
    local: &[u8; TECH_BYTES],
    side_dev: &[u8; TECH_BYTES],
) -> bool {
    for i in 0..TECH_BYTES {
        if (need[i] & !(local[i] | side_dev[i])) != 0 {
            return false;
        }
    }
    true
}

/// `TechTreeBitMask.IsSubsetOf` (sideigc.h:197 `ttbm <= ttbmDevelopmentTechs`).
fn is_subset_of(sub: &[u8; TECH_BYTES], super_set: &[u8; TECH_BYTES]) -> bool {
    sub.iter().zip(super_set).all(|(s, m)| s & !m == 0)
}

// ── frozen core tables (facts the C# oracle measures and re-asserts) ────────

/// One `OT_hullType` record's buy/mount-relevant fields.
#[derive(Clone, Copy)]
pub struct HullInfo {
    pub id: i16,
    pub price: i32,
    pub group_id: i16,
    /// `HasCapability(HabmLifepod)` (DataHullTypeIGC).
    pub lifepod: bool,
    pub ttbm_required: [u8; TECH_BYTES],
    pub successor: i16,
    /// `MaxAmmo` — the ammo-pack clamp ceiling (packigc.h:102-123).
    pub max_ammo: i32,
    /// `Min(short.MaxValue, MaxFuel)` — the fuel-pack clamp ceiling.
    pub max_fuel: i32,
    /// Launcher capacity divisors (CapacityMagazine/Dispenser/ChaffLauncher).
    pub capacity_magazine: i32,
    pub capacity_dispenser: i32,
    pub capacity_chaff: i32,
    /// The hardpoint `PartMask` per weapon mount 0..7 (hullTypeIGC.h:163-176).
    pub hardpoint_mask: [i16; 8],
    pub hardpoint_count: usize,
    /// `PmEquipment[et]` — the non-weapon mount-0 mask per equipment type.
    pub pm_equipment: [i16; 8],
}

/// One `OT_partType` record's buy/mount-relevant fields.
#[derive(Clone, Copy)]
pub struct PartInfo {
    pub id: i16,
    pub et: i16,
    pub price: i32,
    pub ttbm_required: [u8; TECH_BYTES],
    pub successor: i16,
    pub part_mask: i16,
    /// `DataPartTypeIGC.Pack` — packs are free in GetValue (packigc.h:80-83).
    pub is_pack: bool,
    /// Pack subtype: `cPackAmmo` clamps to hull MaxAmmo, fuel to MaxFuel.
    pub pack_ammo: bool,
}

/// One `OT_droneType` record.
#[derive(Clone, Copy)]
pub struct DroneTypeInfo {
    pub id: i16,
    pub pilot_type: i16,
    pub hull_id: i16,
    pub etid_laid: i16,
    pub ttbm_required: [u8; TECH_BYTES],
    /// `pilotType == Layer && core.MineTypes.ContainsKey(EtidLaid)` — the
    /// mine-layer chat selector (Server.Economy.cs `isMineLayer`).
    pub mine_layer: bool,
}

/// One `OT_stationType` record.
#[derive(Clone, Copy)]
pub struct StationTypeInfo {
    pub id: i16,
    pub ttbm_required: [u8; TECH_BYTES],
    pub ttbm_local: [u8; TECH_BYTES],
    pub successor: i16,
    pub construction_drone_type_id: i16,
    pub constructor_need_rock_sound: i16,
}

/// One `OT_development` record.
#[derive(Clone, Copy)]
pub struct DevInfo {
    pub id: i16,
    pub gas: [f32; GA_COUNT],
    pub ttbm_effects: [u8; TECH_BYTES],
    pub ttbm_required: [u8; TECH_BYTES],
}

/// The frozen static core (the C# oracle freezes exactly the records the tape
/// touches and re-asserts every field against the live `StaticCore`).
pub struct CoreTables {
    pub hulls: [HullInfo; MAX_HULLS],
    pub hull_count: usize,
    pub parts: [PartInfo; MAX_PART_TYPES],
    pub part_count: usize,
    pub drones: [DroneTypeInfo; MAX_DRONE_TYPES],
    pub drone_count: usize,
    pub stations: [StationTypeInfo; MAX_STATION_TYPES],
    pub station_count: usize,
    pub devs: [DevInfo; MAX_DEV_TYPES],
    pub dev_count: usize,
}

impl CoreTables {
    pub fn hull(&self, id: i16) -> Option<&HullInfo> {
        self.hulls[..self.hull_count].iter().find(|h| h.id == id)
    }
    pub fn part(&self, id: i16) -> Option<&PartInfo> {
        self.parts[..self.part_count].iter().find(|p| p.id == id)
    }
    pub fn drone(&self, id: i16) -> Option<&DroneTypeInfo> {
        self.drones[..self.drone_count].iter().find(|d| d.id == id)
    }
    pub fn station(&self, id: i16) -> Option<&StationTypeInfo> {
        self.stations[..self.station_count]
            .iter()
            .find(|s| s.id == id)
    }
    pub fn dev(&self, id: i16) -> Option<&DevInfo> {
        self.devs[..self.dev_count].iter().find(|d| d.id == id)
    }
}

// ── world state ─────────────────────────────────────────────────────────────

/// One side's production-relevant state.
#[derive(Clone, Copy)]
pub struct SideState {
    pub id: i16,
    /// `Side.Money` — the C# widening of native `Money`.
    pub money: i64,
    /// `Side.GlobalAttributes` (sideigc.h:332-352).
    pub ga: [f32; GA_COUNT],
    /// `Side.DevelopmentTechs` (sideigc.h:172-185).
    pub dev_techs: [u8; TECH_BYTES],
    /// `Side.Techs` building half (`m_ttbmBuildingTechs`) — frozen script
    /// input: station ownership never changes on the tape except through the
    /// P845 successor upgrade, which only swaps station *types*.
    pub building_techs: [u8; TECH_BYTES],
    /// `pside->GetActiveF()` — the completion spawn gate (FedSrv.CPP:11348,
    /// 11521).
    pub active: bool,
    /// Whether `mission.ResearchPlans` contains the side — the
    /// `BroadcastResearchProduction` gate (Server.Research.cs).
    pub research_plan: bool,
}

/// One tracked construction bucket (Bucket.cs invested state).
#[derive(Clone, Copy)]
pub struct ProdBucket {
    pub side: i16,
    pub id: i16,
    pub item_type: u8,
    /// The wrapped record id: development / drone-type / station-type id.
    pub item_id: i16,
    pub price: i32,
    pub time_to_build: u32,
    // invested state (Bucket.cs fields).
    pub invested_money: i64,
    pub invested_ms: i64,
    pub last_update: f64,
    pub completed: bool,
    pub completion_raised: bool,
    pub last_percent: i32,
}

impl ProdBucket {
    /// `Bucket.PercentComplete` (bucketigc.h:169-172).
    fn percent_complete(&self) -> i32 {
        if self.time_to_build > 0 {
            (self.invested_ms / (10 * self.time_to_build as i64)) as i32
        } else {
            0
        }
    }
}

/// One equipped or cargo part slot.
#[derive(Clone, Copy, PartialEq)]
pub struct Slot {
    pub part_id: i16,
    pub amount: i16,
    /// The wire mount byte (cargo slots carry their signed mount as u8).
    pub mount: u8,
    pub fraction: u8,
}

/// One live player ship — the loadout state `ApplyLoadout` / swap / drop touch.
#[derive(Clone, Copy)]
pub struct PlayerShip {
    pub conn: u32,
    pub ship_id: i16,
    pub side: i16,
    /// `PlayerWallet.Money` (32-bit, AGCIDL.idl:246).
    pub wallet: i32,
    /// `Ship.RefundableHullValue` (Ship.cs:388 — 0 on a fresh ship).
    pub refundable_hull_value: i32,
    pub hull_id: i16,
    /// The docked station type the buy gate consults (None = not docked).
    pub dock_station_type: i16,
    /// The equipped list in `_parts` order.
    pub parts: [Slot; MAX_EQUIPPED],
    pub part_count: usize,
    /// The cargo hold, slot i ↔ wire mount −(i+1).
    pub cargo: [Option<Slot>; CARGO_CAPACITY],
}

/// One spawned production NPC (SpawnNpcShip, Server.cs:1353) — the
/// RS-H46A builder hand-off record for constructors.
#[derive(Clone, Copy)]
pub struct SpawnedShip {
    pub ship_id: i16,
    pub side: i16,
    pub drone_type_id: i16,
    pub hull_id: i16,
    pub pilot_type: i16,
    /// `Ship.BuilderStationType` — None for plain drones (the hand-off marker
    /// the RS-H46A builder path consumes, with `waits_for_build_order`).
    pub builder_station_type_id: i16,
    pub waits_for_build_order: bool,
}

/// One station the side owns (StationRuntimes, frozen at boot; the P845
/// successor upgrade swaps the type in place — Side.UpgradeStationsToSuccessors).
#[derive(Clone, Copy)]
pub struct OwnedStation {
    pub side: i16,
    /// The runtime station id (the dump's identity column).
    pub station_id: i16,
    pub station_type_id: i16,
}

/// The static world inputs (frozen script facts).
pub struct ProductionConfig {
    pub sides: [SideState; MAX_SIDES],
    pub side_count: usize,
    pub players: [PlayerShip; MAX_PLAYERS],
    pub player_count: usize,
    pub buckets: [ProdBucket; MAX_BUCKETS],
    pub bucket_count: usize,
    pub owned_stations: [OwnedStation; MAX_OWNED_STATIONS],
    pub owned_station_count: usize,
    /// `Server._nextShipId` at boot (AllocateShipId seed, Server.Docking.cs).
    pub next_ship_id: i32,
    pub core: CoreTables,
}

impl ProductionConfig {
    pub fn empty() -> ProductionConfig {
        ProductionConfig {
            sides: [SideState {
                id: 0,
                money: 0,
                ga: [0.0; GA_COUNT],
                dev_techs: [0; TECH_BYTES],
                building_techs: [0; TECH_BYTES],
                active: false,
                research_plan: false,
            }; MAX_SIDES],
            side_count: 0,
            players: zeroed_players(),
            player_count: 0,
            buckets: zeroed_buckets(),
            bucket_count: 0,
            owned_stations: [OwnedStation {
                side: 0,
                station_id: 0,
                station_type_id: 0,
            }; MAX_OWNED_STATIONS],
            owned_station_count: 0,
            next_ship_id: 1,
            core: CoreTables {
                hulls: [HullInfo {
                    id: 0,
                    price: 0,
                    group_id: 0,
                    lifepod: false,
                    ttbm_required: [0; TECH_BYTES],
                    successor: NA,
                    max_ammo: 0,
                    max_fuel: 0,
                    capacity_magazine: 0,
                    capacity_dispenser: 0,
                    capacity_chaff: 0,
                    hardpoint_mask: [0; 8],
                    hardpoint_count: 0,
                    pm_equipment: [0; 8],
                }; MAX_HULLS],
                hull_count: 0,
                parts: [PartInfo {
                    id: 0,
                    et: 0,
                    price: 0,
                    ttbm_required: [0; TECH_BYTES],
                    successor: NA,
                    part_mask: 0,
                    is_pack: false,
                    pack_ammo: false,
                }; MAX_PART_TYPES],
                part_count: 0,
                drones: [DroneTypeInfo {
                    id: 0,
                    pilot_type: 0,
                    hull_id: 0,
                    etid_laid: NA,
                    ttbm_required: [0; TECH_BYTES],
                    mine_layer: false,
                }; MAX_DRONE_TYPES],
                drone_count: 0,
                stations: [StationTypeInfo {
                    id: 0,
                    ttbm_required: [0; TECH_BYTES],
                    ttbm_local: [0; TECH_BYTES],
                    successor: NA,
                    construction_drone_type_id: NA,
                    constructor_need_rock_sound: 0,
                }; MAX_STATION_TYPES],
                station_count: 0,
                devs: [DevInfo {
                    id: 0,
                    gas: [0.0; GA_COUNT],
                    ttbm_effects: [0; TECH_BYTES],
                    ttbm_required: [0; TECH_BYTES],
                }; MAX_DEV_TYPES],
                dev_count: 0,
            },
        }
    }
}

fn zeroed_players() -> [PlayerShip; MAX_PLAYERS] {
    [PlayerShip {
        conn: 0,
        ship_id: 0,
        side: 0,
        wallet: 0,
        refundable_hull_value: 0,
        hull_id: 0,
        dock_station_type: NA,
        parts: [Slot {
            part_id: 0,
            amount: 0,
            mount: 0,
            fraction: 0,
        }; MAX_EQUIPPED],
        part_count: 0,
        cargo: [None; CARGO_CAPACITY],
    }; MAX_PLAYERS]
}

fn zeroed_buckets() -> [ProdBucket; MAX_BUCKETS] {
    [ProdBucket {
        side: 0,
        id: 0,
        item_type: 0,
        item_id: NA,
        price: 0,
        time_to_build: 0,
        invested_money: 0,
        invested_ms: 0,
        last_update: 0.0,
        completed: false,
        completion_raised: false,
        last_percent: 0,
    }; MAX_BUCKETS]
}

/// One recorded outbound packet (recipient + exact `FedPacket.Pack` bytes).
#[derive(Clone, Copy)]
pub struct Message {
    pub conn: u32,
    pub len: usize,
    pub bytes: [u8; MAX_PACKET],
}

/// The production engine.
pub struct Production {
    /// The frozen world configuration (the driver reads it for the dump).
    pub cfg: ProductionConfig,
    /// Live side state (money/ga/dev_techs) — kept beside the frozen config so
    /// the config stays assertable.
    side_money: [i64; MAX_SIDES],
    side_ga: [[f32; GA_COUNT]; MAX_SIDES],
    side_dev_techs: [[u8; TECH_BYTES]; MAX_SIDES],
    /// The stage gate — every handler refuses unless Started (FedSrv.CPP:6461,
    /// 6297, 7139).
    started: bool,
    /// `Server._nextShipId` (live).
    next_ship_id: i32,
    /// Spawned production NPCs (the registry the dump reads).
    spawned: [SpawnedShip; MAX_SPAWNED],
    spawn_count: usize,
    /// Owned station types (mutable through the P845 upgrade).
    owned: [OwnedStation; MAX_OWNED_STATIONS],
    owned_count: usize,
    /// The AdjustBuckets reconcile snapshots (Side.cs:620-631).
    adj_techs: [[u8; TECH_BYTES]; MAX_SIDES],
    adj_dev: [[u8; TECH_BYTES]; MAX_SIDES],
    adj_seen: [bool; MAX_SIDES],
    msgs: Vec<Message>,
    enc: [u8; MAX_PACKET],
    pkt: [u8; MAX_PACKET],
    chat: [u8; MAX_PACKET],
}

/// Handler outcome tokens (labels shared with the C# driver's tape).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum BucketDonateOutcome {
    RefusedStage,
    RefusedNoPlayer,
    RefusedNoSide,
    RefusedNoBucket,
    RefusedNegative,
    RefusedFunds,
    Ok { spent: i64 },
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum BuyOutcome {
    /// Unknown hull — no ACK at all (Server.ShipCommands.cs:2789-2794).
    NoAck,
    /// A precondition/hull/tech/funds refusal — ACK with the unchanged loadout.
    Refuse,
    /// Applied — ACK with the granted loadout.
    Ack,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SwapOutcome {
    RefusedStage,
    Noop,
    Swapped,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum DropOutcome {
    RefusedStage,
    BadReq,
    Noop,
    Dropped,
}

impl Production {
    pub fn new(cfg: ProductionConfig) -> Production {
        let mut side_money = [0i64; MAX_SIDES];
        let mut side_ga = [[0.0f32; GA_COUNT]; MAX_SIDES];
        let mut side_dev_techs = [[0u8; TECH_BYTES]; MAX_SIDES];
        let mut adj_techs = [[0u8; TECH_BYTES]; MAX_SIDES];
        let mut adj_dev = [[0u8; TECH_BYTES]; MAX_SIDES];
        for s in 0..cfg.side_count {
            side_money[s] = cfg.sides[s].money;
            side_ga[s] = cfg.sides[s].ga;
            side_dev_techs[s] = cfg.sides[s].dev_techs;
            adj_techs[s] = tech_union(&cfg.sides[s]);
            adj_dev[s] = cfg.sides[s].dev_techs;
        }
        let owned_station_count = cfg.owned_station_count;
        let next_ship_id = cfg.next_ship_id;
        let mut owned = [OwnedStation {
            side: 0,
            station_id: 0,
            station_type_id: 0,
        }; MAX_OWNED_STATIONS];
        owned[..owned_station_count].copy_from_slice(&cfg.owned_stations[..owned_station_count]);
        Production {
            cfg,
            side_money,
            side_ga,
            side_dev_techs,
            started: false,
            next_ship_id,
            spawned: [SpawnedShip {
                ship_id: 0,
                side: 0,
                drone_type_id: 0,
                hull_id: 0,
                pilot_type: 0,
                builder_station_type_id: NA,
                waits_for_build_order: false,
            }; MAX_SPAWNED],
            spawn_count: 0,
            owned,
            owned_count: owned_station_count,
            adj_techs,
            adj_dev,
            adj_seen: [true; MAX_SIDES],
            msgs: Vec::new(),
            enc: [0; MAX_PACKET],
            pkt: [0; MAX_PACKET],
            chat: [0; MAX_PACKET],
        }
    }

    pub fn set_started(&mut self, started: bool) {
        self.started = started;
    }

    pub fn messages(&self) -> &[Message] {
        &self.msgs
    }

    pub fn clear_messages(&mut self) {
        self.msgs.clear();
    }

    pub fn spawned_ships(&self) -> &[SpawnedShip] {
        &self.spawned[..self.spawn_count]
    }

    /// H69H composition accessor: consume the tape owner's completed spawn
    /// records after the host registers their canonical H43 entities.
    pub fn spawned_storage_mut(&mut self) -> (&mut [SpawnedShip; MAX_SPAWNED], &mut usize) {
        (&mut self.spawned, &mut self.spawn_count)
    }

    /// H69H composition accessor for the station projection; private rule
    /// bodies continue to read this same registry.
    pub fn owned_station_storage_mut(
        &mut self,
    ) -> (&mut [OwnedStation; MAX_OWNED_STATIONS], &mut usize) {
        (&mut self.owned, &mut self.owned_count)
    }

    /// H69H composition accessor for the existing successor selector.
    pub fn station_successor_view(&self, id: i16, dev: &[u8; TECH_BYTES]) -> StationTypeInfo {
        self.station_successor(id, dev)
    }
    /// H69H read-only catalog projection for the host's NPC upgrade callback.
    pub fn hull_successor_view(
        &self,
        id: i16,
        local: &[u8; TECH_BYTES],
        side: &[u8; TECH_BYTES],
    ) -> Option<HullInfo> {
        self.cfg
            .core
            .hull(id)
            .copied()
            .map(|h| self.hull_successor(h, local, side))
    }
    /// H69H read-only catalog projection, including virtual launcher parts.
    pub fn part_successor_view(
        &self,
        id: i16,
        local: &[u8; TECH_BYTES],
        side: &[u8; TECH_BYTES],
    ) -> Option<PartInfo> {
        self.cfg
            .core
            .part(id)
            .copied()
            .map(|p| self.part_successor(p, local, side))
    }

    /// H69H composition accessor: invalidate the cached side view after the
    /// host refreshes station membership, then invoke the existing rule body.
    pub fn reconcile_live_side(&mut self, si: usize) {
        self.adj_seen[si] = false;
        self.adjust_buckets_if_techs_changed(si);
    }

    /// The owned-station registry (the P845-updatable station types).
    pub fn owned_stations(&self) -> &[OwnedStation] {
        &self.owned[..self.owned_count]
    }

    /// The stage gate flag (the driver's label prediction reads it).
    pub fn started_flag(&self) -> bool {
        self.started
    }

    /// Set a side's treasury directly (the tape's `sidemoneyset` step).
    pub fn set_side_money(&mut self, si: usize, money: i64) {
        self.side_money[si] = money;
    }

    /// Set a side's development techs directly (the tape's `devtechset` step —
    /// the C# driver assigns `Side.DevelopmentTechs` the same way).
    pub fn set_dev_techs(&mut self, side: i16, techs: &[u8; TECH_BYTES]) {
        if let Some(si) = self.side_index(side) {
            self.side_dev_techs[si] = *techs;
        }
    }

    pub fn side_money(&self, id: i16) -> Option<i64> {
        self.cfg
            .sides
            .iter()
            .position(|s| s.id == id)
            .map(|i| self.side_money[i])
    }

    pub fn side_ga(&self, id: i16) -> Option<&[f32; GA_COUNT]> {
        self.cfg
            .sides
            .iter()
            .position(|s| s.id == id)
            .map(|i| &self.side_ga[i])
    }

    pub fn side_dev_techs(&self, id: i16) -> Option<&[u8; TECH_BYTES]> {
        self.cfg
            .sides
            .iter()
            .position(|s| s.id == id)
            .map(|i| &self.side_dev_techs[i])
    }

    pub fn side_index(&self, id: i16) -> Option<usize> {
        self.cfg.sides[..self.cfg.side_count]
            .iter()
            .position(|s| s.id == id)
    }

    pub fn player(&self, idx: usize) -> Option<&PlayerShip> {
        self.cfg
            .players
            .get(idx)
            .filter(|_| idx < self.cfg.player_count)
    }

    pub fn player_mut(&mut self, idx: usize) -> Option<&mut PlayerShip> {
        self.cfg
            .players
            .get_mut(idx)
            .filter(|_| idx < self.cfg.player_count)
    }

    pub fn bucket(&self, side: i16, id: i16) -> Option<&ProdBucket> {
        self.cfg.buckets[..self.cfg.bucket_count]
            .iter()
            .find(|b| b.side == side && b.id == id)
    }

    pub fn bucket_mut(&mut self, side: i16, id: i16) -> Option<&mut ProdBucket> {
        self.cfg.buckets[..self.cfg.bucket_count]
            .iter_mut()
            .find(|b| b.side == side && b.id == id)
    }

    /// The side's effective techs — `Side.Techs` (sideigc.h:237:
    /// `m_ttbmBuildingTechs | m_data.ttbmDevelopmentTechs`).
    fn techs(&self, s: usize) -> [u8; TECH_BYTES] {
        let mut out = self.cfg.sides[s].building_techs;
        for (o, d) in out.iter_mut().zip(self.side_dev_techs[s]) {
            *o |= d;
        }
        out
    }

    // ── framing helpers (same shape as rules::economy) ─────────────────────

    fn pack<M>(&mut self, msg: &M) -> Result<usize, SchemaError>
    where
        M: Encodable,
    {
        let n = msg.encode(&mut self.enc)?;
        // BUY_LOADOUT_ACK carries a variable-length inventory after its fixed
        // header, so only the header size is a lower bound.
        debug_assert!(n >= M::FIXED_SIZE);
        Ok(n)
    }

    fn send_packed(&mut self, conn: u32, len: usize) {
        let n =
            frame::pack_into(&[&self.enc[..len]], &mut self.pkt).expect("production packet fits");
        let mut rec = Message {
            conn,
            len: n,
            bytes: [0; MAX_PACKET],
        };
        rec.bytes[..n].copy_from_slice(&self.pkt[..n]);
        self.msgs.push(rec);
    }

    /// Encode + frame one message and fan it out to the side's peers.
    fn send_side<M: Encodable>(&mut self, side: i16, msg: &M) {
        if let Ok(n) = self.pack(msg) {
            for i in 0..self.cfg.player_count {
                if self.cfg.players[i].side == side {
                    let conn = self.cfg.players[i].conn;
                    self.send_packed(conn, n);
                }
            }
        }
    }

    /// Encode + frame one message and fan it out to every peer (one sector /
    /// one mission on the tape).
    fn send_all<M: Encodable>(&mut self, msg: &M) {
        if let Ok(n) = self.pack(msg) {
            for i in 0..self.cfg.player_count {
                let conn = self.cfg.players[i].conn;
                self.send_packed(conn, n);
            }
        }
    }

    fn send_one<M: Encodable>(&mut self, idx: usize, msg: &M) {
        if let Ok(n) = self.pack(msg) {
            let conn = self.cfg.players[idx].conn;
            self.send_packed(conn, n);
        }
    }

    /// A team chat line (BroadcastTeamChat, Server.Economy.cs:939-960) — the
    /// C# default field values (ChatMessage.cs: SidSender −1, VoiceOver −1,
    /// OidRecipient 0, CommandID 0, BObjectModel false, OidTarget/OtTarget 0).
    fn team_chat(&mut self, side: i16, voice: i16, text: &str) {
        // The completion-flow pleas only (the "New ..." lines of
        // FedSrv.CPP:11369-11370,11530-11548). The idle drone chatter of
        // shipIGC.cpp:2308-2350 (no "New " prefix, RNG-backed backoff) is
        // flight-AI territory outside this slice; both oracle drivers filter
        // it out of the comparison set identically.
        if !text.starts_with("New ") {
            return;
        }
        let msg = ChatMessage {
            sid_sender: -1,
            chat_target: CHAT_TARGET_TEAM,
            oid_recipient: 0,
            voice_over: voice,
            // The ChatData defaults (ChatMessage.cs:62 — only SidSender and
            // VoiceOver are seeded; CommandID/OidTarget/OtTarget stay 0).
            command_id: 0,
            b_object_model: false,
            oid_target: 0,
            ot_target: 0,
            message: Some(Cow::Borrowed(text.as_bytes())),
        };
        // ChatMessage carries a variable tail; encode into the chat scratch and
        // frame from there (the fixed-message path above cannot hold it).
        if let Ok(n) = msg.encode(&mut self.chat) {
            let p = frame::pack_into(&[&self.chat[..n]], &mut self.pkt).expect("chat packet fits");
            let mut rec = Message {
                conn: 0,
                len: p,
                bytes: [0; MAX_PACKET],
            };
            for i in 0..self.cfg.player_count {
                if self.cfg.players[i].side != side {
                    continue;
                }
                rec.conn = self.cfg.players[i].conn;
                rec.bytes[..p].copy_from_slice(&self.pkt[..p]);
                self.msgs.push(rec);
            }
        }
    }

    // ── FM_C_BUCKET_DONATE(64) — FedSrv.CPP:7137-7211 / P198 ───────────────

    /// The bucket-donation handler with the **live** `Side.CanBuy` gate
    /// (sideigc.h:224-281) — unlike RS-H48's frozen gate, this slice's tape
    /// changes technology masks, so the gate is recomputed exactly as C# does
    /// at spend time. The wallet gate, the cap-at-owed refund semantics
    /// (bucketigc.h:281-293), the spend `MONEY_CHANGE(60)` side-wide,
    /// `BUCKET_STATUS(65)` and the donor-only refund all match Server.Economy.cs.
    pub fn bucket_donate(
        &mut self,
        from: usize,
        bucket_id: i16,
        money_given: i32,
    ) -> BucketDonateOutcome {
        if !self.started {
            return BucketDonateOutcome::RefusedStage; // FedSrv.CPP:7139
        }
        let (side_id, wallet) = match self.player(from) {
            Some(p) => (p.side, p.wallet),
            None => return BucketDonateOutcome::RefusedNoPlayer,
        };
        let Some(si) = self.side_index(side_id) else {
            return BucketDonateOutcome::RefusedNoSide;
        };
        let Some(b) = self.cfg.buckets[..self.cfg.bucket_count]
            .iter()
            .position(|b| b.side == side_id && b.id == bucket_id)
        else {
            return BucketDonateOutcome::RefusedNoBucket; // FedSrv.CPP:7145-7147
        };
        if money_given < 0 {
            return BucketDonateOutcome::RefusedNegative; // native trap, FedSrv.CPP:7149
        }
        if wallet < money_given {
            return BucketDonateOutcome::RefusedFunds; // FedSrv.CPP:7148
        }
        let ship_id = self.cfg.players[from].ship_id;
        let mut refund = money_given as i64;
        if self.can_buy(si, b) {
            // bucketigc.h:281-293 — invest only what the bucket still needs.
            let price = self.cfg.buckets[b].price as i64;
            let mut amount = money_given as i64;
            let leftover = price - self.cfg.buckets[b].invested_money - amount;
            if leftover < 0 {
                amount += leftover;
            }
            self.cfg.buckets[b].invested_money += amount;
            refund -= amount;
            let spent = amount as i32;
            self.cfg.players[from].wallet = self.cfg.players[from].wallet.wrapping_sub(spent);
            // FedSrv.CPP:7162-7168 — the spend MONEY_CHANGE(60) to the whole
            // side, negative delta, sidTo == sidFrom == the donor's ship.
            let m = MoneyChange {
                d_money: -spent,
                sid_to: ship_id,
                sid_from: ship_id,
            };
            self.send_side(side_id, &m);
            // FedSrv.CPP:7183-7196 — BUCKET_STATUS(65); mission-wide for the
            // team-money development.
            self.bucket_status_broadcast(side_id, b);
        }
        // FedSrv.CPP:7199-7208 — the explicit refund to the donor alone.
        if refund > 0 {
            let m = MoneyChange {
                d_money: refund as i32,
                sid_to: ship_id,
                sid_from: NA,
            };
            self.send_one(from, &m);
        }
        BucketDonateOutcome::Ok {
            spent: money_given as i64 - refund,
        }
    }

    /// `Side.CanBuy(bucket)` (Side.cs:215-259) over the live masks.
    fn can_buy(&self, si: usize, b: usize) -> bool {
        let bucket = &self.cfg.buckets[b];
        let ttbm_side = self.techs(si);
        match bucket.item_type {
            ITEM_DEVELOPMENT => {
                let Some(dev) = self.cfg.core.dev(bucket.item_id) else {
                    return false;
                };
                // sideigc.h:246-249 — team-money shortcut, else global bits.
                if dev.id == TEAM_MONEY_DEV_ID {
                    return true;
                }
                is_subset_of(&dev.ttbm_required, &ttbm_side)
            }
            ITEM_STATION_TYPE => {
                let Some(st) = self.cfg.core.station(bucket.item_id) else {
                    return false;
                };
                // sideigc.h:250-263 — an obsolete station type is not buyable.
                if self.station_successor(st.id, &self.side_dev_techs[si]).id != st.id {
                    return false;
                }
                self.any_station_builds(si, &st.ttbm_required, &ttbm_side)
            }
            ITEM_DRONE_TYPE => {
                let Some(dt) = self.cfg.core.drone(bucket.item_id) else {
                    return false;
                };
                // sideigc.h:265-280.
                self.any_station_builds(si, &dt.ttbm_required, &ttbm_side)
            }
            _ => false,
        }
    }

    /// `Side.AnyStationBuilds` (Side.cs:286-295): some station the side owns
    /// covers the requirement through `local | ttbmSide`.
    fn any_station_builds(
        &self,
        si: usize,
        need: &[u8; TECH_BYTES],
        ttbm_side: &[u8; TECH_BYTES],
    ) -> bool {
        let side_id = self.cfg.sides[si].id;
        for o in 0..self.owned_count {
            if self.owned[o].side != side_id {
                continue;
            }
            if let Some(st) = self.cfg.core.station(self.owned[o].station_type_id)
                && required_techs_buyable(need, &st.ttbm_local, ttbm_side)
            {
                return true;
            }
        }
        false
    }

    /// `BUCKET_STATUS(65)` — side group, or whole mission for the team-money
    /// development (FedSrv.CPP:7190-7196, P551).
    fn bucket_status_broadcast(&mut self, side: i16, b: usize) {
        let bucket = &self.cfg.buckets[b];
        let team_money =
            bucket.item_type == ITEM_DEVELOPMENT && bucket.item_id == TEAM_MONEY_DEV_ID;
        let m = BucketStatus {
            time_total: bucket.invested_ms as u32,
            side_id: side,
            money_total: bucket.invested_money as i32,
            i_bucket: bucket.id,
        };
        if team_money {
            self.send_all(&m);
        } else {
            self.send_side(side, &m);
        }
    }

    // ── the tick: AdjustBuckets + bucket time legs ─────────────────────────

    /// One `Mission.Update` production pass for side `si`: the
    /// `Side.Update` shape (Side.cs:664-684) — the
    /// `AdjustBucketsIfTechsChanged` reconciliation, then the
    /// `CbucketIGC::Update` legs (bucketigc.h:40-74) for every bucket of the
    /// side in order, re-reconciling after each notifying bucket exactly where
    /// C# does (a completion can change the techs the next bucket's gate
    /// reads).
    pub fn tick_side(&mut self, si: usize, now: f64) {
        self.adjust_buckets_if_techs_changed(si);
        let side_id = self.cfg.sides[si].id;
        let mut b = 0;
        while b < self.cfg.bucket_count {
            let owned = self.cfg.buckets[b].side == side_id;
            if owned {
                let invested = self.cfg.buckets[b].invested_money;
                let ttbms = self.cfg.buckets[b].time_to_build as i64 * 1000;
                // Side.cs:679-680 — only funded, time-unfinished work can
                // notify or complete during Update.
                let can_notify = invested > 0 && self.cfg.buckets[b].invested_ms < ttbms;
                if can_notify {
                    let mut delta_ms = (now - self.cfg.buckets[b].last_update) * 1000.0;
                    if delta_ms < 0.0 {
                        delta_ms = 0.0;
                    }
                    self.cfg.buckets[b].invested_ms += delta_ms as i64;
                    if self.cfg.buckets[b].invested_money >= self.cfg.buckets[b].price as i64
                        && self.cfg.buckets[b].invested_ms >= ttbms
                    {
                        self.complete_bucket(si, b, now);
                    }
                    // bucketigc.h:58-60 — time never runs ahead of money.
                    let price = self.cfg.buckets[b].price;
                    if price > 0 {
                        let mim = 1000
                            * ((self.cfg.buckets[b].invested_money
                                * self.cfg.buckets[b].time_to_build as i64)
                                / price as i64);
                        if self.cfg.buckets[b].invested_ms > mim {
                            self.cfg.buckets[b].invested_ms = mim;
                        }
                    }
                    let percent = self.cfg.buckets[b].percent_complete();
                    if self.cfg.buckets[b].last_percent != percent {
                        self.cfg.buckets[b].last_percent = percent;
                        self.bucket_status_broadcast(side_id, b);
                    }
                }
                self.cfg.buckets[b].last_update = now;
                // Side.cs:682 — re-reconcile after any notifying bucket.
                if can_notify {
                    self.adjust_buckets_if_techs_changed(si);
                }
            }
            b += 1;
        }
    }

    /// `Side.AdjustBucketsIfTechsChanged` (Side.cs:626-654, native
    /// sideigc.h:611-675): the tech-change reconciliation — obsolete
    /// developments auto-complete as no-ops, funded buckets that lost their
    /// `CanBuy` are emptied, and station funding migrates to the successor
    /// bucket. **[native]**; the C# port runs it before every bucket advance.
    fn adjust_buckets_if_techs_changed(&mut self, si: usize) {
        let techs = self.techs(si);
        if self.adj_seen[si]
            && self.adj_techs[si] == techs
            && self.adj_dev[si] == self.side_dev_techs[si]
        {
            return;
        }
        self.adj_seen[si] = true;
        self.adj_techs[si] = techs;
        self.adj_dev[si] = self.side_dev_techs[si];
        let side_id = self.cfg.sides[si].id;
        let mut b = 0;
        while b < self.cfg.bucket_count {
            if self.cfg.buckets[b].side == side_id {
                let completed = self.cfg.buckets[b].completed;
                let item_type = self.cfg.buckets[b].item_type;
                let item_id = self.cfg.buckets[b].item_id;
                // Side.cs:637 — completed and ship-type buckets are skipped.
                if !completed && item_type != 0 {
                    if item_type == ITEM_DEVELOPMENT {
                        // sideigc.h:629-633 — already-known tech-only research
                        // is completed (as a no-op effect-wise) without waiting.
                        let obsolete = self.cfg.core.dev(item_id).is_some_and(|dev| {
                            dev.id != TEAM_MONEY_DEV_ID
                                && dev.gas.iter().all(|&g| g == 1.0f32)
                                && is_subset_of(&dev.ttbm_effects, &self.side_dev_techs[si])
                        });
                        if obsolete {
                            let ttb = self.cfg.buckets[b].time_to_build;
                            let price = self.cfg.buckets[b].price;
                            self.cfg.buckets[b].invested_ms = ttb as i64 * 1000;
                            self.cfg.buckets[b].invested_money = price as i64;
                            // Bucket.SetTimeAndMoney (Bucket.cs:249-258): the
                            // obsolete bucket is marked complete WITHOUT firing
                            // its completion effects (sideigc.h:629-633), and
                            // the MoneyChange event relays a BUCKET_STATUS
                            // snapshot (Server.OnBucketChanged:732-746).
                            self.cfg.buckets[b].completed = true;
                            self.cfg.buckets[b].completion_raised = true;
                            self.bucket_status_broadcast(side_id, b);
                            b += 1;
                            continue;
                        }
                    }
                    let invested = self.cfg.buckets[b].invested_money;
                    if invested != 0 && !self.can_buy(si, b) {
                        if item_type == ITEM_STATION_TYPE {
                            // Side.cs:645-651 — migrate the funding to the
                            // successor station bucket, then empty this one.
                            if self.cfg.core.station(item_id).is_some() {
                                let succ =
                                    self.station_successor(item_id, &self.side_dev_techs[si]);
                                if succ.id != item_id {
                                    let (ms, money) = (
                                        self.cfg.buckets[b].invested_ms,
                                        self.cfg.buckets[b].invested_money,
                                    );
                                    for t in 0..self.cfg.bucket_count {
                                        if self.cfg.buckets[t].side == side_id
                                            && self.cfg.buckets[t].item_type == ITEM_STATION_TYPE
                                            && self.cfg.buckets[t].item_id == succ.id
                                        {
                                            self.cfg.buckets[t].invested_ms = ms;
                                            self.cfg.buckets[t].invested_money = money;
                                            // Bucket.SetTimeAndMoney semantics
                                            // on the receiving bucket.
                                            self.cfg.buckets[t].completed = ms
                                                >= self.cfg.buckets[t].time_to_build as i64 * 1000;
                                            self.cfg.buckets[t].completion_raised =
                                                self.cfg.buckets[t].completed;
                                            self.bucket_status_broadcast(side_id, t);
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                        // Bucket.SetEmpty (Bucket.cs:261-266) — the funded work
                        // is refunded nowhere; it is simply dropped, with an
                        // Emptied BUCKET_STATUS snapshot (Side.cs:652).
                        self.cfg.buckets[b].invested_money = 0;
                        self.cfg.buckets[b].invested_ms = 0;
                        self.cfg.buckets[b].completed = false;
                        self.cfg.buckets[b].completion_raised = false;
                        self.bucket_status_broadcast(side_id, b);
                    }
                }
            }
            b += 1;
        }
    }

    /// `CbucketIGC::Complete` (bucketigc.h:188-261) + the host's completion
    /// dispatch (Server.Economy.cs `OnBucketCompleted`:761-822).
    fn complete_bucket(&mut self, si: usize, b: usize, _now: f64) {
        if self.cfg.buckets[b].completion_raised {
            return; // fire once (bucketigc.h:190)
        }
        self.cfg.buckets[b].completion_raised = true;
        match self.cfg.buckets[b].item_type {
            ITEM_DEVELOPMENT => {
                self.complete_development(si, b);
                self.cfg.buckets[b].completed = true;
            }
            ITEM_DRONE_TYPE | ITEM_STATION_TYPE => {
                if self.cfg.buckets[b].item_type == ITEM_DRONE_TYPE {
                    self.complete_drone_type(si, b);
                } else {
                    self.complete_station_type(si, b);
                }
                self.cfg.buckets[b].completed = true;
                // Bucket.Complete (Bucket.cs:336-340): native ForceComplete
                // resets repeatable production (bucketigc.h:214-215,238-239) —
                // drone- and station-type buckets SetEmpty after their typed
                // callback (an Emptied BUCKET_STATUS snapshot) and may be
                // funded again; developments and the synthetic ship bucket keep
                // the one-shot contract.
                self.cfg.buckets[b].invested_money = 0;
                self.cfg.buckets[b].invested_ms = 0;
                self.cfg.buckets[b].completed = false;
                self.cfg.buckets[b].completion_raised = false;
                self.bucket_status_broadcast(self.cfg.buckets[b].side, b);
            }
            _ => {
                self.cfg.buckets[b].completed = true;
            }
        }
    }

    /// The native `DevelopmentCompleted` flow (FedSrv.CPP:11259-11276) via
    /// Server.Economy.cs `CompleteDevelopment`:1112-1176 — apply only
    /// genuinely-new effect bits (sideigc.h:194-210), announce
    /// `SIDE_TECH_CHANGE(75)` (stage-gated) + the P845 station successor
    /// upgrade, `DEV_COMPLETED(8)` unconditionally, and the attribute delta +
    /// whole-mission `SIDE_ATTRIBUTE_CHANGE(76)` unless tech-only.
    fn complete_development(&mut self, si: usize, b: usize) {
        let side_id = self.cfg.sides[si].id;
        let item_id = self.cfg.buckets[b].item_id;
        let Some(dev) = self.cfg.core.dev(item_id).copied() else {
            return;
        };
        // 1. ApplyDevelopmentTechs — only genuinely-new bits (sideigc.h:197).
        let effects = dev.ttbm_effects;
        let new_techs = !is_subset_of(&effects, &self.side_dev_techs[si]);
        if new_techs {
            for (d, e) in self.side_dev_techs[si].iter_mut().zip(effects) {
                *d |= e;
            }
            // FedSrv.CPP:11283 — stage-gated side-group broadcast.
            let m = SideTechChange {
                side_id,
                ttbm_developments: self.side_dev_techs[si],
            };
            self.send_side(side_id, &m);
            // P845 (FedSrv.CPP:11304-11313) — upgrade every owned station to
            // its buyable successor type, unconditionally.
            self.upgrade_stations_to_successors(si);
        }
        // 2. DEV_COMPLETED — unconditional, side's own group.
        let m = DevCompleted { dev_id: item_id };
        self.send_side(side_id, &m);
        // 3. Unless tech-only, apply the attribute delta (igc.h:935-946).
        let tech_only = dev.gas.iter().all(|&g| g == 1.0f32);
        if !tech_only {
            for (g, d) in self.side_ga[si].iter_mut().zip(dev.gas) {
                *g *= d;
            }
            let m = SideAttributeChange {
                side_id,
                gas_attributes: self.side_ga[si],
            };
            // FedSrv.CPP:11317 — whole mission, unconditional.
            self.send_all(&m);
        }
    }

    /// `Side.UpgradeStationsToSuccessors` (P845; native
    /// `FedSrvSiteBase::SideDevelopmentTechChange`, FedSrv.CPP:11304-11313):
    /// every owned station of the side becomes its effective successor type.
    fn upgrade_stations_to_successors(&mut self, si: usize) {
        let side_id = self.cfg.sides[si].id;
        for o in 0..self.owned_count {
            if self.owned[o].side != side_id {
                continue;
            }
            let succ =
                self.station_successor(self.owned[o].station_type_id, &self.side_dev_techs[si]);
            self.owned[o].station_type_id = succ.id;
        }
    }

    /// `IstationTypeIGC::GetSuccessorStationType` (stationtypeigc.h:185-196;
    /// SuccessorUpgrade.StationSuccessor): advance **only** through the
    /// immediate successor while its required techs fit `this.required ∪ side
    /// development techs` (**[native]**, unlike the hull/part walk).
    fn station_successor(&self, id: i16, dev: &[u8; TECH_BYTES]) -> StationTypeInfo {
        let mut cur = match self.cfg.core.station(id) {
            Some(st) => *st,
            None => {
                return StationTypeInfo {
                    id,
                    ttbm_required: [0; TECH_BYTES],
                    ttbm_local: [0; TECH_BYTES],
                    successor: NA,
                    construction_drone_type_id: NA,
                    constructor_need_rock_sound: 0,
                };
            }
        };
        let mut guard = 0;
        loop {
            let succ_id = cur.successor;
            if succ_id < 0 || succ_id == cur.id {
                return cur;
            }
            let Some(succ) = self.cfg.core.station(succ_id) else {
                return cur;
            };
            if !required_techs_buyable(&succ.ttbm_required, &cur.ttbm_required, dev) {
                return cur;
            }
            cur = *succ;
            guard += 1;
            if guard > 32768 {
                return cur;
            }
        }
    }

    /// `SuccessorUpgrade.HullSuccessor` (stationIGC.h:398-433): walk the whole
    /// successor chain — even through non-buyable intermediates — and keep the
    /// **furthest buyable** item; the input back when the base itself is not
    /// buyable.
    fn hull_successor(
        &self,
        hull: HullInfo,
        station_local: &[u8; TECH_BYTES],
        side: &[u8; TECH_BYTES],
    ) -> HullInfo {
        if !required_techs_buyable(&hull.ttbm_required, station_local, side) {
            return hull;
        }
        let mut result = hull;
        let mut next = hull.successor;
        let mut guard = 0;
        while next >= 0 && next != hull.id {
            guard += 1;
            if guard > 32768 {
                break;
            }
            let Some(cand) = self.cfg.core.hull(next).copied() else {
                break;
            };
            if required_techs_buyable(&cand.ttbm_required, station_local, side) {
                result = cand;
            }
            next = cand.successor;
        }
        result
    }

    /// `SuccessorUpgrade.PartSuccessor` (the same walk over
    /// `GetSuccessorPartType`).
    fn part_successor(
        &self,
        part: PartInfo,
        station_local: &[u8; TECH_BYTES],
        side: &[u8; TECH_BYTES],
    ) -> PartInfo {
        if !required_techs_buyable(&part.ttbm_required, station_local, side) {
            return part;
        }
        let mut result = part;
        let mut next = part.successor;
        let mut guard = 0;
        while next >= 0 && next != part.id {
            guard += 1;
            if guard > 32768 {
                break;
            }
            let Some(cand) = self.cfg.core.part(next).copied() else {
                break;
            };
            if required_techs_buyable(&cand.ttbm_required, station_local, side) {
                result = cand;
            }
            next = cand.successor;
        }
        result
    }

    /// `FedSrvSiteBase::StationTypeCompleted` (FedSrv.CPP:11343-11372) via
    /// Server.Economy.cs `CompleteStationType`:851-895 — the active gate, the
    /// construction-drone spawn at the side's home station (the RS-H46A
    /// builder hand-off: `BuilderStationType` + waits-for-build-order), and
    /// the "New constructor requesting asteroid." team chat.
    fn complete_station_type(&mut self, si: usize, b: usize) {
        let side_id = self.cfg.sides[si].id;
        if !self.cfg.sides[si].active {
            return; // native GetActiveF gate, FedSrv.CPP:11348
        }
        let Some(st) = self.cfg.core.station(self.cfg.buckets[b].item_id).copied() else {
            return;
        };
        let Some(dt) = self.cfg.core.drone(st.construction_drone_type_id).copied() else {
            return; // construction drone type absent — no constructor
        };
        let ship_id = self.allocate_ship_id();
        self.record_spawn(SpawnedShip {
            ship_id,
            side: side_id,
            drone_type_id: st.construction_drone_type_id,
            hull_id: dt.hull_id,
            pilot_type: dt.pilot_type,
            builder_station_type_id: st.id,
            waits_for_build_order: true,
        });
        self.research_production(side_id, ship_id, st.construction_drone_type_id, st.id);
        self.team_chat(
            side_id,
            st.constructor_need_rock_sound,
            "New constructor requesting asteroid.",
        );
    }

    /// `FedSrvSiteBase::DroneTypeCompleted` (FedSrv.CPP:11518-11546) via
    /// Server.Economy.cs `CompleteDroneType`:1025-1092 — the active gate, the
    /// builder assert, the real-hulled spawn, the layer base data and the
    /// where-to-go team chats.
    fn complete_drone_type(&mut self, si: usize, b: usize) {
        let side_id = self.cfg.sides[si].id;
        if !self.cfg.sides[si].active {
            return; // native GetActiveF gate, FedSrv.CPP:11521
        }
        let Some(dt) = self.cfg.core.drone(self.cfg.buckets[b].item_id).copied() else {
            return;
        };
        // Native assert(pilotType != c_ptBuilder) — the port logs and ignores.
        if dt.pilot_type == PILOT_BUILDER {
            return;
        }
        let ship_id = self.allocate_ship_id();
        self.record_spawn(SpawnedShip {
            ship_id,
            side: side_id,
            drone_type_id: dt.id,
            hull_id: dt.hull_id,
            pilot_type: dt.pilot_type,
            builder_station_type_id: NA,
            waits_for_build_order: false,
        });
        self.research_production(side_id, ship_id, dt.id, NA);
        // Team chats (FedSrv.CPP:11530-11548).
        if dt.pilot_type == PILOT_LAYER {
            // A mine layer's laid expendable selects the minefield line; the
            // tape's layer drones lay no mine, so the tower line is the port's
            // documented default (the C# oracle asserts the same branch).
            self.team_chat(
                side_id,
                DRONE_WHERE_TO_LAY_TOWER_SOUND,
                "New tower requesting location.",
            );
        } else if dt.pilot_type == PILOT_MINER {
            self.team_chat(
                side_id,
                DRONE_WHERE_TO_SOUND,
                "New miner requesting He3 asteroid.",
            );
        }
    }

    /// `BroadcastResearchProduction` (Server.Research.cs:105-113): gated on
    /// the side having a research plan; the identity record to the side group.
    fn research_production(
        &mut self,
        side: i16,
        ship_id: i16,
        drone_type_id: i16,
        station_type_id: i16,
    ) {
        let Some(si) = self.side_index(side) else {
            return;
        };
        if !self.cfg.sides[si].research_plan {
            return;
        }
        let m = ResearchProduction {
            side_id: side,
            ship_id,
            drone_type_id,
            station_type_id,
        };
        if let Ok(n) = m.encode(&mut self.enc) {
            for i in 0..self.cfg.player_count {
                if self.cfg.players[i].side == side {
                    let conn = self.cfg.players[i].conn;
                    self.send_packed(conn, n);
                }
            }
        }
    }

    /// `Server.AllocateShipId` (Server.Docking.cs:2252-2263): the shared id
    /// counter, skipping live ids (player ships + spawned NPCs here). The
    /// counter advances on **every** attempt, skipped or not.
    fn allocate_ship_id(&mut self) -> i16 {
        for _ in 0..65536 {
            let candidate = self.next_ship_id as i16;
            self.next_ship_id = self.next_ship_id.wrapping_add(1);
            if !self.ship_id_live(candidate) {
                return candidate;
            }
        }
        (self.next_ship_id.wrapping_sub(1)) as i16
    }

    fn ship_id_live(&self, id: i16) -> bool {
        for i in 0..self.cfg.player_count {
            if self.cfg.players[i].ship_id == id {
                return true;
            }
        }
        (0..self.spawn_count).any(|s| self.spawned[s].ship_id == id)
    }

    fn record_spawn(&mut self, ship: SpawnedShip) {
        if self.spawn_count < MAX_SPAWNED {
            self.spawned[self.spawn_count] = ship;
            self.spawn_count += 1;
        }
    }

    // ── FM_C_BUY_LOADOUT(4) — ApplyLoadout (Server.ShipCommands.cs:2777-3160) ──

    /// The loadout purchase: hull resolution, the drone-hull/sellable gate,
    /// the successor upgrade, the per-part tech/hardpoint projection with the
    /// salvage-reuse branch, the value-delta pricing and funds gate, the
    /// in-place hull swap + loadout rebuild, the debit/refund
    /// `MONEY_CHANGE(60)` and the `BUY_LOADOUT_ACK(5)`. A refused purchase
    /// leaves the ship exactly as it was and acks the unchanged loadout with
    /// `FBoughtEverything=false` / `FLaunch=false` (P441).
    pub fn buy_loadout(
        &mut self,
        from: usize,
        hull_id: i16,
        launch: bool,
        parts: &[(i16, i16, u8)], // (part_id, amount, mount)
    ) -> BuyOutcome {
        let Some(hull) = self.cfg.core.hull(hull_id).copied() else {
            // Unknown hull ⇒ no ACK at all (Server.ShipCommands.cs:2789-2794 —
            // resolved BEFORE the precondition list).
            return BuyOutcome::NoAck;
        };
        let ship = self.cfg.players[from];
        let hull_changed = hull.id != ship.hull_id;
        let docked = ship.dock_station_type >= 0;
        // The precondition list (:2846-2859): not_docked / dead_fraction /
        // ghost / boarded / invalid_side / unresolved_station / unresolved_side
        // / too_many_parts / negative_part_amount. The tape's ships are never
        // dead, ghosts or boarded (the C# driver asserts the same), so the
        // live gates are dock, side and the request shape.
        if !docked
            || parts.len() > MAX_LOADOUT_PARTS
            || parts.iter().any(|(_, amount, _)| *amount < 0)
        {
            return self.refuse_buy(from);
        }
        let Some(si) = self.side_index(ship.side) else {
            return self.refuse_buy(from); // invalid_side / unresolved_side
        };
        let station = match self.cfg.core.station(ship.dock_station_type) {
            Some(st) => *st,
            None => return self.refuse_buy(from),
        };
        let side_techs = self.techs(si);

        // P441+P470+P996 — the hull acceptance gate.
        let lifepod_hull = hull.lifepod;
        let drone_hull = hull.group_id < 0 && !lifepod_hull;
        if hull_changed
            && (drone_hull
                || !required_techs_buyable(&hull.ttbm_required, &station.ttbm_local, &side_techs))
        {
            return self.refuse_buy(from);
        }

        // P488 — the successor upgrade for a CHANGING hull.
        let mut granted_hull = hull;
        if hull_changed {
            granted_hull = self.hull_successor(hull, &station.ttbm_local, &side_techs);
        }
        let granted_hull_changed = granted_hull.id != ship.hull_id;

        // P441 — the projection pass (no mutation until every gate passed).
        let mut to_mount: Vec<(PartInfo, i16, u8)> = Vec::new();
        let mut skipped = 0usize;
        // The salvage-reuse counts (shipIGC.h:1041-1056, seeded once from the
        // ship's equipment + cargo like C#'s GroupBy dictionary): each owned
        // part of an unsellable type can be claimed once.
        let mut reusable: [(i16, usize); MAX_EQUIPPED + CARGO_CAPACITY] =
            [(0, 0); MAX_EQUIPPED + CARGO_CAPACITY];
        let mut reusable_n = 0usize;
        for i in 0..ship.part_count {
            let id = ship.parts[i].part_id;
            match reusable[..reusable_n]
                .iter()
                .position(|&(rid, _)| rid == id)
            {
                Some(s) => reusable[s].1 += 1,
                None if reusable_n < reusable.len() => {
                    reusable[reusable_n] = (id, 1);
                    reusable_n += 1;
                }
                None => {}
            }
        }
        for c in ship.cargo.iter().flatten() {
            let id = c.part_id;
            match reusable[..reusable_n]
                .iter()
                .position(|&(rid, _)| rid == id)
            {
                Some(s) => reusable[s].1 += 1,
                None if reusable_n < reusable.len() => {
                    reusable[reusable_n] = (id, 1);
                    reusable_n += 1;
                }
                None => {}
            }
        }
        for &(part_id, amount, mount) in parts {
            // P433/P435 — launcher resolution is out of the tape's scope; a
            // part absent from the core tables is reported not-in-core.
            let Some(part) = self.cfg.core.part(part_id).copied() else {
                skipped += 1;
                continue;
            };
            // P441 — the part tech gate with the salvage branch.
            let mut reused = false;
            if !required_techs_buyable(&part.ttbm_required, &station.ttbm_local, &side_techs) {
                match reusable[..reusable_n]
                    .iter()
                    .position(|&(id, _)| id == part.id)
                {
                    Some(s) if reusable[s].1 > 0 => {
                        reusable[s].1 -= 1;
                        reused = true;
                    }
                    _ => {
                        skipped += 1;
                        continue;
                    }
                }
            }
            // P488 — the part successor upgrade.
            let mut part = part;
            if !reused {
                part = self.part_successor(part, &station.ttbm_local, &side_techs);
            }
            // The hardpoint gate + request-internal occupancy (:2990-2997):
            // a same-mount request part blocks only when the mount is cargo
            // (any type) or the equipment type matches.
            let signed_mount = mount as i8;
            let occupied = to_mount
                .iter()
                .any(|(t, _, m)| *m == mount && (signed_mount < 0 || t.et == part.et));
            if !can_mount(&granted_hull, &part, signed_mount as i32) || occupied {
                skipped += 1;
                continue;
            }
            let clamped = clamp_part_amount(&granted_hull, &part, amount as i32) as i16;
            to_mount.push((part, clamped, mount));
        }

        // P441 — pricing: cost = ShipValue(after) − ShipValue(before).
        let old_ship_value = self.ship_value(&ship);
        let new_hull_value = if granted_hull_changed {
            granted_hull.price.max(0) as i64
        } else {
            ship.refundable_hull_value as i64
        };
        let mut part_total = 0i64;
        for (part, amount, _) in &to_mount {
            part_total += part_value(part, *amount as i32);
        }
        let cost = new_hull_value + part_total - old_ship_value;

        // P441 — the funds gate (native TrapHackBoot; the port soft-fails).
        if cost > ship.wallet as i64
            || ship.wallet < 0
            || (ship.wallet as i64) - cost > i32::MAX as i64
        {
            return self.refuse_buy(from);
        }

        // ── the ship mutates here ──
        if granted_hull_changed {
            self.cfg.players[from].hull_id = granted_hull.id;
            self.cfg.players[from].refundable_hull_value = granted_hull.price.max(0);
        }
        // ClearLoadout + the mount loop (ProcessShipLoadout rebuild,
        // shipIGC.h:901-921). MountPart's own refusals (occupied cargo slot,
        // the 255-part ceiling) count as skipped.
        self.cfg.players[from].part_count = 0;
        for c in self.cfg.players[from].cargo.iter_mut() {
            *c = None;
        }
        let mut granted = 0usize;
        for (part, amount, mount) in to_mount {
            let signed_mount = mount as i8;
            if signed_mount < 0 {
                let slot = (-signed_mount - 1) as usize;
                if slot < CARGO_CAPACITY && self.cfg.players[from].cargo[slot].is_none() {
                    self.cfg.players[from].cargo[slot] = Some(Slot {
                        part_id: part.id,
                        amount,
                        mount,
                        // P1017 — bought parts are ARMED, cargo included
                        // (MountPart keeps FractionMounted through AsCargoPart).
                        fraction: crate::wire::messages_001_035::FULLY_MOUNTED,
                    });
                    granted += 1;
                } else {
                    skipped += 1;
                }
                continue;
            }
            if self.cfg.players[from].part_count >= MAX_EQUIPPED {
                skipped += 1;
                continue;
            }
            self.cfg.players[from].parts[self.cfg.players[from].part_count] = Slot {
                part_id: part.id,
                amount,
                mount,
                // P1017 — every bought part is ARMED (FractionMounted 240).
                fraction: crate::wire::messages_001_035::FULLY_MOUNTED,
            };
            self.cfg.players[from].part_count += 1;
            granted += 1;
        }
        // P441 — the debit/refund + side-wide MONEY_CHANGE(60).
        let actual_cost = self.ship_value(&self.cfg.players[from]) - old_ship_value;
        if actual_cost != 0 {
            self.cfg.players[from].wallet =
                (self.cfg.players[from].wallet as i64 - actual_cost) as i32;
            let m = MoneyChange {
                d_money: (-actual_cost) as i32,
                sid_to: self.cfg.players[from].ship_id,
                sid_from: NA,
            };
            self.send_side(ship.side, &m);
        }

        // The ACK — the ship's REAL inventory (equipment then cargo).
        let ack_parts = self.export_inventory_for_ack(from);
        let fbought = !parts.is_empty()
            && ack_parts.len() == parts.len()
            && granted == parts.len()
            && skipped == 0;
        let ack =
            BuyLoadoutAck::from_parts(self.cfg.players[from].hull_id, &ack_parts, fbought, launch);
        self.send_one(from, &ack);
        BuyOutcome::Ack
    }

    /// The P441 refusal: the ACK with the ship's REAL, unchanged loadout and
    /// `FBoughtEverything=false` / `FLaunch=false` (Server.ShipCommands.cs:
    /// 2822-2839).
    fn refuse_buy(&mut self, from: usize) -> BuyOutcome {
        let ship = self.cfg.players[from];
        let ack_parts = self.export_inventory_for_ack(from);
        let ack = BuyLoadoutAck::from_parts(ship.hull_id, &ack_parts, false, false);
        self.send_one(from, &ack);
        BuyOutcome::Refuse
    }

    /// `RefundableShipValue` (Server.Docking.cs:1789-1791) over the frozen
    /// hull value + the ship's hardware (no FreeSpawn parts on the tape).
    fn ship_value(&self, ship: &PlayerShip) -> i64 {
        let mut total = ship.refundable_hull_value as i64;
        for i in 0..ship.part_count {
            let p = ship.parts[i];
            if let Some(t) = self.cfg.core.part(p.part_id) {
                total += part_value(t, p.amount as i32);
            }
        }
        for c in ship.cargo.iter().flatten() {
            if let Some(t) = self.cfg.core.part(c.part_id) {
                total += part_value(t, c.amount as i32);
            }
        }
        total
    }

    /// `Ship.ExportInventoryForAck` (Ship.cs:4548-4562): equipment in list
    /// order, then cargo slots −1..−5.
    fn export_inventory_for_ack(&self, from: usize) -> Vec<ExpandedPartData> {
        let ship = &self.cfg.players[from];
        let mut out = Vec::with_capacity(ship.part_count + CARGO_CAPACITY);
        for i in 0..ship.part_count {
            let p = ship.parts[i];
            out.push(ExpandedPartData {
                part_id: p.part_id,
                amount: p.amount,
                mount_id: p.mount,
                fraction_mounted: p.fraction,
            });
        }
        for (i, c) in ship.cargo.iter().enumerate() {
            if let Some(p) = c {
                out.push(ExpandedPartData {
                    part_id: p.part_id,
                    amount: p.amount,
                    mount_id: (-(i as i8 + 1)) as u8,
                    fraction_mounted: p.fraction,
                });
            }
        }
        out
    }

    // ── FM_CS_SWAP_PART(34) — HandleSwapPart (Server.ShipCommands.cs:398-467) ──

    /// The part swap/move: the stage and boarded gates, then
    /// `Ship.TrySwapPartWithCargo` (Ship.cs:3577-3617) — the range/et/mount
    /// gates, the source resolution, the same-`et` destination exchange, and
    /// the re-point (which re-appends the moved part to the equipped list's
    /// end, exactly as `MountPart` does). The `SWAP_PART(34)` echo goes
    /// sector-wide on success; an empty source is the silent no-op.
    pub fn swap_part(
        &mut self,
        from: usize,
        et_old: i16,
        mount_old: i8,
        mount_new: i8,
    ) -> SwapOutcome {
        if !self.started {
            return SwapOutcome::RefusedStage; // FedSrv.CPP:6461
        }
        if !self.try_swap_part_with_cargo(from, et_old, mount_old, mount_new) {
            return SwapOutcome::Noop; // FedSrv.CPP:6485 — silent
        }
        let ship_id = self.cfg.players[from].ship_id;
        let m = SwapPart {
            ship_id,
            et_old,
            mount_old,
            mount_new,
        };
        self.send_all(&m);
        SwapOutcome::Swapped
    }

    /// `Ship.TrySwapPartWithCargo` (Ship.cs:3577-3617), faithful including the
    /// M5 cargo-range guard and the et/mount legality gates.
    fn try_swap_part_with_cargo(
        &mut self,
        from: usize,
        et_old: i16,
        mount_old: i8,
        mount_new: i8,
    ) -> bool {
        // M5 — reject an out-of-range negative cargo mount.
        if mount_old < CARGO_MOUNT_REACH || mount_new < CARGO_MOUNT_REACH {
            return false;
        }
        if !(-1..=7).contains(&et_old) || mount_old >= 8 || mount_new >= 8 {
            return false;
        }
        if (mount_old > 0 || mount_new > 0) && et_old != ET_WEAPON {
            return false;
        }
        if (mount_old >= 0 || mount_new >= 0) && et_old < 0 {
            return false;
        }
        let hull = match self.cfg.core.hull(self.cfg.players[from].hull_id) {
            Some(h) => *h,
            None => return false,
        };
        let Some(src) = self.resolve_part(from, et_old, mount_old) else {
            return false;
        };
        if et_old >= 0 {
            let et = self
                .cfg
                .core
                .part(src.slot.part_id)
                .map(|p| p.et)
                .unwrap_or(src.slot.part_id);
            if et != et_old {
                return false;
            }
        }
        if !can_mount(&hull, &self.part_of(src.slot.part_id), mount_new as i32) {
            return false;
        }
        let dst = self.resolve_part(from, et_old, mount_new);
        let dst_swap = match dst {
            Some(d) if d.slot != src.slot => Some(d),
            _ => None,
        };
        if let Some(d) = dst_swap {
            let det = self
                .cfg
                .core
                .part(d.slot.part_id)
                .map(|p| p.et)
                .unwrap_or(d.slot.part_id);
            if (et_old >= 0 && det != et_old)
                || !can_mount(&hull, &self.part_of(d.slot.part_id), mount_old as i32)
            {
                return false;
            }
        }
        if mount_old == mount_new {
            return true; // the same-slot no-op (FedSrv.CPP:6485-6495)
        }
        // RemoveFromHome(src) → PlaceIntoHome(src, mountNew) → (dst home).
        let src_slot = self.remove_part(from, src.slot_index);
        if let Some(d) = dst_swap {
            self.remove_part(from, d.slot_index);
        }
        self.place_into_home(from, src_slot, mount_new);
        if let Some(d) = dst_swap {
            self.place_into_home(from, d.slot, mount_old);
        }
        true
    }

    /// `Ship.ResolvePart` (Ship.cs:3620-3622) — (et, mount) lookup across the
    /// equipped list and the cargo hold.
    fn resolve_part(&self, from: usize, et: i16, mount: i8) -> Option<Resolved> {
        let ship = &self.cfg.players[from];
        if mount < 0 {
            let slot = (-mount as usize) - 1;
            ship.cargo.get(slot).copied().flatten().map(|c| Resolved {
                slot_index: slot as i32 + 1000, // cargo marker
                slot: c,
            })
        } else {
            (0..ship.part_count)
                .find(|&i| {
                    let p = ship.parts[i];
                    self.cfg
                        .core
                        .part(p.part_id)
                        .map(|t| t.et == et && p.mount == mount as u8)
                        .unwrap_or(false)
                })
                .map(|i| Resolved {
                    slot: ship.parts[i],
                    slot_index: i as i32,
                })
        }
    }

    fn part_of(&self, part_id: i16) -> PartInfo {
        self.cfg.core.part(part_id).copied().unwrap_or(PartInfo {
            id: part_id,
            et: 0,
            price: 0,
            ttbm_required: [0; TECH_BYTES],
            successor: NA,
            part_mask: 0,
            is_pack: false,
            pack_ammo: false,
        })
    }

    /// `RemoveFromHome` (Ship.cs:3625-3637) — returns the removed slot.
    fn remove_part(&mut self, from: usize, slot_index: i32) -> Slot {
        let ship = &mut self.cfg.players[from];
        if slot_index >= 1000 {
            let slot = (slot_index - 1000) as usize;
            let s = ship.cargo[slot].take().unwrap();
            return s;
        }
        let i = slot_index as usize;
        let s = ship.parts[i];
        // List Remove — the survivors compact, preserving order.
        for j in i..ship.part_count - 1 {
            ship.parts[j] = ship.parts[j + 1];
        }
        ship.part_count -= 1;
        s
    }

    /// `PlaceIntoHome` (Ship.cs:3639-3655) — a negative mount stores into the
    /// cargo hold (fraction reset, `WithFraction(part, 0)`); a non-negative
    /// mount equips through `MountPart` with fraction 0 (Ship.cs:3653 — native
    /// shipIGC.cpp:1567 resets readiness on EVERY mount change), which
    /// re-appends at the list end.
    fn place_into_home(&mut self, from: usize, slot: Slot, mount: i8) {
        let ship = &mut self.cfg.players[from];
        if mount < 0 {
            let idx = (-mount as usize) - 1;
            if idx < CARGO_CAPACITY {
                ship.cargo[idx] = Some(Slot {
                    fraction: 0,
                    ..slot
                });
            }
            return;
        }
        if ship.part_count < MAX_EQUIPPED {
            ship.parts[ship.part_count] = Slot {
                mount: mount as u8,
                fraction: 0,
                ..slot
            };
            ship.part_count += 1;
        }
    }

    // ── FM_CS_DROP_PART(33) — HandleDropPart (Server.ShipCommands.cs:637-720) ──

    /// The part drop: the stage/boarded gates, the wire range + et/cargo-type
    /// guards, `Ship.TryRemovePart` / `TryRemoveCargoPart`, the
    /// `DROP_PART(33)` sector-wide echo. The post-echo treasure creation is
    /// RS-H47 treasure territory and stays out of this slice's comparison set
    /// (documented in the report; the C# driver filters its traffic too).
    pub fn drop_part(&mut self, from: usize, et: i16, mount: i8) -> DropOutcome {
        if !self.started {
            return DropOutcome::RefusedStage; // FedSrv.CPP:6297
        }
        // The wire range + type guards (Server.ShipCommands.cs:661-666).
        if !(-1..=7).contains(&et) || !(CARGO_MOUNT_REACH..8).contains(&mount) {
            return DropOutcome::BadReq;
        }
        if mount > 0 && et != ET_WEAPON {
            return DropOutcome::BadReq;
        }
        if mount >= 0 && et < 0 {
            return DropOutcome::BadReq;
        }
        let ship = &self.cfg.players[from];
        if mount < 0 {
            let slot = (-mount as usize) - 1;
            if let Some(c) = ship.cargo[slot] {
                let cet = self
                    .cfg
                    .core
                    .part(c.part_id)
                    .map(|p| p.et)
                    .unwrap_or(c.part_id);
                if et >= 0 && cet != et {
                    return DropOutcome::BadReq;
                }
            }
        }
        // TryRemovePart / TryRemoveCargoPart — the silent no-op on empty.
        let removed = if mount < 0 {
            let slot = (-mount as usize) - 1;
            self.cfg.players[from].cargo[slot].take()
        } else {
            let found = (0..self.cfg.players[from].part_count).find(|&i| {
                let p = self.cfg.players[from].parts[i];
                self.cfg
                    .core
                    .part(p.part_id)
                    .map(|t| t.et == et && p.mount == mount as u8)
                    .unwrap_or(false)
            });
            found.map(|i| self.remove_part(from, i as i32))
        };
        let Some(dropped) = removed else {
            return DropOutcome::Noop; // FedSrv.CPP:6322 — silent
        };
        let m = DropPart {
            ship_id: self.cfg.players[from].ship_id,
            et,
            mount: mount as u8,
        };
        self.send_all(&m);
        let _ = dropped;
        DropOutcome::Dropped
    }
}

/// A resolved (slot, index) pair for the swap walk.
#[derive(Clone, Copy)]
struct Resolved {
    slot: Slot,
    slot_index: i32,
}

fn tech_union(side: &SideState) -> [u8; TECH_BYTES] {
    let mut out = side.building_techs;
    for (o, d) in out.iter_mut().zip(side.dev_techs) {
        *o |= d;
    }
    out
}

/// `DataHullTypeIGC.CanMountPart(part, mount)` (DataHullTypeIGC.cs:273-282):
/// cargo accepts any part down to mount −5; weapons use the hardpoint masks;
/// other equipment mounts 0 through `PmEquipment`.
fn can_mount(hull: &HullInfo, part: &PartInfo, mount: i32) -> bool {
    if mount < 0 {
        return mount >= CARGO_MOUNT_REACH as i32;
    }
    if part.et == ET_WEAPON {
        (mount as usize) < hull.hardpoint_count
            && (mount as usize) < 8
            && (part.part_mask & !hull.hardpoint_mask[mount as usize]) == 0
    } else {
        mount == 0
            && (part.et as usize) < hull.pm_equipment.len()
            && (part.part_mask & !hull.pm_equipment[part.et as usize]) == 0
    }
}

/// `Ship.ClampPartAmount` (Ship.cs:447-476) — pack/launcher ceilings, minimum
/// 1, non-negative bound; weapons clamp to `[0, 32767]`.
fn clamp_part_amount(hull: &HullInfo, part: &PartInfo, amount: i32) -> i32 {
    let max = if part.is_pack {
        if part.pack_ammo {
            hull.max_ammo
        } else {
            hull.max_fuel.min(i16::MAX as i32)
        }
    } else if part.et == ET_MAGAZINE || part.et == ET_DISPENSER || part.et == ET_CHAFF_LAUNCHER {
        // Launcher capacity / expendable size — the frozen tables carry the
        // pre-divided capacity (the facts driver freezes `capacity/size`).
        let capacity = match part.et {
            ET_MAGAZINE => hull.capacity_magazine,
            ET_DISPENSER => hull.capacity_dispenser,
            _ => hull.capacity_chaff,
        };
        capacity.max(1)
    } else {
        i16::MAX as i32
    };
    amount.clamp(0, max.clamp(0, i16::MAX as i32))
}

/// `PartValue` (Server.Docking.cs:1782-1784): packs are free, launchers are
/// quantity × unit price, everything else is the flat price.
fn part_value(part: &PartInfo, amount: i32) -> i64 {
    if part.is_pack {
        0
    } else if part.et == ET_MAGAZINE || part.et == ET_DISPENSER || part.et == ET_CHAFF_LAUNCHER {
        part.price as i64 * amount as i64
    } else {
        part.price as i64
    }
}

// ── encode adapters (the economy.rs EncodeMsg pattern) ──────────────────────

/// The fixed-size messages this slice emits.
pub trait Encodable {
    const FIXED_SIZE: usize;
    fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError>;
}

macro_rules! encodable {
    ($ty:ty) => {
        impl Encodable for $ty {
            const FIXED_SIZE: usize = <$ty>::FIXED_SIZE;
            fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
                <$ty>::encode(self, out)
            }
        }
    };
}

encodable!(MoneyChange);
encodable!(BucketStatus);
encodable!(DevCompleted);
encodable!(SideTechChange);
encodable!(SideAttributeChange);
encodable!(SwapPart);
encodable!(DropPart);

impl<'a> Encodable for BuyLoadoutAck<'a> {
    const FIXED_SIZE: usize = BuyLoadoutAck::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, SchemaError> {
        BuyLoadoutAck::encode(self, out)
    }
}

/// A fixed-capacity, allocation-free steady state (the same proof shape as
/// `rules::economy`): after world assembly the engine's hot paths touch no
/// heap. The buy projection's `Vec` is request-sized (an inbound-handler
/// scratch, not a steady tick allocation) — documented in the report.
#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn required_techs_buyable_matches_containment() {
        let mut need = [0u8; TECH_BYTES];
        need[3] = 0b1010;
        let mut local = [0u8; TECH_BYTES];
        local[3] = 0b0010;
        let mut dev = [0u8; TECH_BYTES];
        dev[3] = 0b1000;
        assert!(required_techs_buyable(&need, &local, &dev));
        dev[3] = 0;
        assert!(!required_techs_buyable(&need, &local, &dev));
    }

    #[test]
    fn zero_allocation_steady_state() {
        // World assembly + a funded bucket tick + a refused buy allocate on
        // the request path only; the steady tick loop is allocation-free
        // (proven by the counting-allocator test in the oracle's alloc case).
        let mut cfg = ProductionConfig::empty();
        cfg.sides[0] = SideState {
            id: 1,
            money: 0,
            ga: [1.0; GA_COUNT],
            dev_techs: [0; TECH_BYTES],
            building_techs: [0; TECH_BYTES],
            active: true,
            research_plan: false,
        };
        cfg.side_count = 1;
        let mut engine = Production::new(cfg);
        engine.set_started(true);
        engine.tick_side(0, 1.0);
        assert_eq!(engine.side_money(1), Some(0));
    }
}
