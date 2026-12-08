//! RS-H47 — treasure and goal objects: spawn/respawn, analytical drift, the
//! swept pickup pass with its spatial grid, ordered pickup candidates and
//! winners, award effects, artifact/flag attribution and death drops.
//!
//! Oracle: the C# `Mission.GenerateTreasure` / `Sector.ResolveTreasurePickups`
//! slice at identical float widths, expression order and draw order — no FMA,
//! no reassociation. Native rules are cited per function; C#-port-only policy
//! is marked as such. Steady state (update + resolve with no events) is
//! allocation-free: every scratch container is reused across ticks.

use std::collections::HashMap;

use crate::data::topology::MapRandom;
use crate::sim::motion::Vector;

/// The generation draw surface: `MapRandom` plus the single-arg
/// `Rng.Next(rng, site, max)` form (Mission.Treasure.cs:129 —
/// `RespawnArtifact`'s neutral pick), whose C# call is the one-argument
/// overload; the default keeps the `Next(0, max)` consumption identical.
pub trait TreasureRandom: MapRandom {
    fn next_max(&mut self, max: i32) -> i32 {
        self.next_range(0, max)
    }
}

/// `c_deceleration` (Igc/treasureIGC.cpp:18) — constant 10 units/s² decel.
pub const DECELERATION: f32 = 10.0;
/// `SetRadius(5.0f)` — NYI, needs the DB (Igc/treasureIGC.cpp:193).
pub const PICKUP_RADIUS: f32 = 5.0;
/// `SIDE_TEAMLOBBY` (Igc/igc.h:514) — the neutral artifact sentinel.
pub const ARTIFACT_SENTINEL_FLAG: i16 = -2;

/// `PowerupCode` bits (Igc/igc.h:2094-2098).
pub const POWERUP_HULL: i32 = 0x01;
pub const POWERUP_SHIELD: i32 = 0x02;
pub const POWERUP_ENERGY: i32 = 0x04;
pub const POWERUP_FUEL: i32 = 0x08;
pub const POWERUP_AMMO: i32 = 0x10;

/// Treasure tags (Igc/igc.h:2086-2091; DataTreasureSetIGC.Decode casts).
pub const CODE_PART: u8 = 1;
pub const CODE_POWERUP: u8 = 2;
pub const CODE_DEVELOPMENT: u8 = 3;
pub const CODE_CASH: u8 = 4;
pub const CODE_FLAG: u8 = 5;

/// The analytical trajectory shared by simulation and clients
/// (Igc/treasureIGC.cpp:18,221-259; C# TreasureMotion.cs). Position and
/// velocity keep the C# expression order exactly, including the
/// divide-by-reciprocal scalar multiply baked into `Vector`.
pub fn position_at(origin: Vector, velocity: Vector, elapsed: f64) -> Vector {
    let speed = velocity.length();
    if speed == 0.0 {
        return origin;
    }
    // float t = (float)Math.Clamp(elapsed, 0, speed / Deceleration);
    let hi = (speed / DECELERATION) as f64;
    let t = if elapsed < 0.0 {
        0.0
    } else if elapsed > hi {
        hi
    } else {
        elapsed
    } as f32;
    // origin + velocity * (t - 0.5f * t * t * Deceleration / speed)
    let drift = ((0.5 * t) * t) * DECELERATION / speed;
    origin + velocity * (t - drift)
}

pub fn velocity_at(velocity: Vector, elapsed: f64) -> Vector {
    let speed = velocity.length();
    if speed == 0.0 {
        return Vector::ZERO;
    }
    // velocity * Math.Max(0, 1 - Deceleration * (float)Math.Max(0, elapsed) / speed)
    let t = if elapsed < 0.0 { 0.0 } else { elapsed } as f32;
    let scale = (1.0 - (DECELERATION * t) / speed).max(0.0);
    velocity * scale
}

/// The 44-byte `DataTreasureIGC` payload (Igc/igc.h; C# DataTreasureIGC.cs),
/// mirrored field-for-field from `data::records::Treasure` widths.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct TreasureData {
    pub p0: [f32; 3],
    pub v0: [f32; 3],
    pub lifespan: f32,
    pub time0: u32,
    pub object_id: i16,
    pub treasure_id: i16,
    pub cluster_id: i16,
    pub amount: i16,
    pub code: u8,
    pub create_now: bool,
}

/// A live pickup (C# Sim/Treasure.cs). The exported trajectory
/// (`TreasureData`) never changes; `position`/`velocity`/`sweep_velocity`
/// follow the analytical curve at the sim clock.
#[derive(Debug, Clone)]
pub struct Treasure {
    pub data: TreasureData,
    pub sector: usize,
    /// `CreateNow ? now : time0/1000` — the identity clock conversion of the
    /// oracle site (IIgcSite defaults are the identity).
    pub created_at: f64,
    pub expire_at: f64,
    pub position: Vector,
    pub previous_position: Vector,
    pub velocity: Vector,
    /// `(Position - PreviousPosition) / dt` — the sweep velocity the pickup
    /// pass reads (Treasure.cs `CollisionVelocity`).
    pub sweep_velocity: Vector,
    /// `Model._lastUpdate` (Model.cs:68,119-125): the forward-clock guard and
    /// the sweep divisor's source — `InitClock(now)` seeds it at creation.
    pub last_update: f64,
    /// Cleared by the expiry leg (native `KillTreasureEvent`,
    /// treasureIGC.cpp:215-218); the driver removes the model.
    pub alive: bool,
}

impl Treasure {
    /// The C# `Treasure` constructor (Sim/Treasure.cs:36-60): created-at,
    /// expiry, the pose/velocity sampled at `now` and `SideVisibility
    /// .Predictable = true` (a treasure is a predictable static model,
    /// treasureIGC.cpp:167-177). The stored data normalizes `Time0`/`CreateNow`
    /// exactly like `data with { ... }` (Treasure.cs:44).
    pub fn new(data: TreasureData, sector: usize, now: f64) -> Self {
        let mut data = data;
        let created_at = if data.create_now {
            now
        } else {
            data.time0 as f64 / 1000.0
        };
        data.time0 = if data.create_now {
            (now * 1000.0) as u32
        } else {
            data.time0
        };
        data.create_now = false;
        let origin = Vector(data.p0);
        let velocity0 = Vector(data.v0);
        let position = position_at(origin, velocity0, now - created_at);
        Self {
            data,
            sector,
            created_at,
            expire_at: created_at + data.lifespan as f64,
            position,
            previous_position: position,
            velocity: velocity_at(velocity0, now - created_at),
            sweep_velocity: velocity_at(velocity0, now - created_at),
            last_update: now,
            alive: true,
        }
    }

    pub fn code(&self) -> u8 {
        self.data.code
    }

    /// `CollisionStatic => Velocity == Vector3.Zero` (Treasure.cs:33) —
    /// component-wise equality, matching the C# `==` on the record struct.
    pub fn collision_static(&self) -> bool {
        self.velocity == Vector::ZERO
    }

    /// `Model.Update` + `Treasure.OnUpdate` (Model.cs:119-125;
    /// Sim/Treasure.cs:56-67; native Update, treasureIGC.cpp:220-277). The
    /// dt is the model's own clock delta (`now - _lastUpdate`), never a
    /// caller-supplied step. Returns false when the treasure expired on this
    /// call (`now >= ExpireAt` → real `Terminate`, P754b).
    pub fn update(&mut self, now: f64, defers_movement: bool) -> bool {
        // The C++ forward-clock guard (modelIGC.cpp:79): a backwards or
        // unchanged clock is a no-op.
        if now <= self.last_update {
            return self.alive;
        }
        let dt = (now - self.last_update) as f32;
        self.last_update = now;
        if now >= self.expire_at {
            self.alive = false;
            return false;
        }
        self.previous_position = self.position;
        let origin = Vector(self.data.p0);
        let velocity0 = Vector(self.data.v0);
        self.position = position_at(origin, velocity0, now - self.created_at);
        self.velocity = velocity_at(velocity0, now - self.created_at);
        // _sweepVelocity = (Position - PreviousPosition) / (float)dt — the
        // scalar divide is the reciprocal multiply of Vector::operator/
        // (vector.h:158-162), which motion::Vector already mirrors.
        self.sweep_velocity = (self.position - self.previous_position) / dt;
        if defers_movement {
            self.position = self.previous_position;
        }
        true
    }
}

/// Non-treasure placement obstacles for the `TooClose` rejection
/// (Mission.Treasure.cs:113-141): ships, mines, probes, ordnance and any
/// other model, plus mineable rocks, station runtimes and warps (the
/// `Near(...)` form).
#[derive(Debug, Clone, Copy)]
pub enum Obstacle {
    /// `500 + 0.5·Length` (Ship branch).
    Ship {
        hull_length: f32,
    },
    /// `25 + PickupRadius` (Treasure branch — handled by the sector's own
    /// treasure list, not here).
    Mine {
        /// `MineType.MineRadius` — used only while generating the neutral
        /// artifact (flag/sentinel) treasure (missionigc.cpp mine-radius note).
        mine_radius: f32,
        /// `MineType.Radius` — every other generation.
        radius: f32,
    },
    Probe {
        radius: f32,
    },
    Ordnance {
        radius: f32,
    },
    /// The `_ => 25f` default branch.
    Other,
    Rock {
        radius: f32,
    },
    Station {
        radius: f32,
    },
    Warp {
        radius: f32,
    },
}

#[derive(Debug, Clone, Copy)]
pub struct Placed {
    pub position: Vector,
    pub kind: Obstacle,
}

/// The mission-parameter subset (Model/TreasureParameters.cs; native
/// Igc/igc.h:1160-1161,1180-1183 defaults at :1287-1290,1321-1322). Rates
/// are treasures per second per sector.
#[derive(Debug, Clone, Copy)]
pub struct Params {
    pub player_sector_rate: f32,
    pub neutral_sector_rate: f32,
    pub player_regen_set: i16,
    pub neutral_regen_set: i16,
    pub player_start_set: i16,
    pub neutral_start_set: i16,
    pub allow_developments: bool,
}

impl Default for Params {
    fn default() -> Self {
        Self {
            player_sector_rate: 0.2 / 60.0,
            neutral_sector_rate: 0.5 / 60.0,
            player_regen_set: 1,
            neutral_regen_set: 1,
            player_start_set: 1,
            neutral_start_set: 1,
            allow_developments: true,
        }
    }
}

/// `MissionParams::Validate` (igc.h:1384-1390) — C# throws
/// `InvalidDataException` on a non-finite or out-of-range rate; the port
/// returns the same predicate so the host raises at its own seam.
pub fn validate_params(p: &Params) -> bool {
    let ok = |v: f32| v.is_finite() && (0.0..=1.0 / 60.0).contains(&v);
    ok(p.player_sector_rate) && ok(p.neutral_sector_rate)
}

/// One weighted set entry: `(treasureId, code, chance)` (the 4-byte on-disk
/// `TreasureData`, DataTreasureSetIGC.cs; treasuresetigc.h:100-117).
pub type SetEntry = (u16, u8, u8);

/// The static tables generation reads (C# `Core.TreasureSets`,
/// `Core.Launchers`, `Core.PartTypes` pack amounts).
pub struct Tables<'a> {
    /// `(setId, entries)` — lookup by id, like the C# dictionary.
    pub sets: &'a [(i16, &'a [SetEntry])],
    /// `(partId, launcher amount)` — `Core.Launchers`.
    pub launchers: &'a [(i16, i16)],
    /// `(partId, pack amount)` — the `DataPartTypeIGC.Pack` branch.
    pub packs: &'a [(i16, i16)],
}

/// The generation outcome: `null` in C# carries six distinct reasons; the
/// trace names each so a divergence localizes.
#[derive(Debug, Clone, Copy, PartialEq)]
pub enum GenOutcome {
    Created,
    NoSet,
    ZeroChance,
    SetMinusOne,
    CashGated,
    UnknownPart,
    Crowded,
    NoNeutralSector,
}

/// A sector's treasure state (Mission.Treasure.cs + Sector.Pickables.cs).
#[derive(Debug, Default)]
pub struct Sector {
    /// `Cluster.HomeSector` — picks the player/neutral rate and set.
    pub home: bool,
    /// `Sector.PendingTreasures` — the fractional regeneration accumulator.
    pub pending: f64,
    /// Live treasures, insertion order (the C# `_models` treasure subset is
    /// the same order: `Add` appends).
    pub treasures: Vec<Treasure>,
    /// The non-treasure models for `TooClose`, in `_models` order.
    pub obstacles: Vec<Placed>,
    /// `_pendingTreasurePickups` (Sector.cs:338): the queued `(ship, grid
    /// index)` pairs; the host drains them after the tick (DrainTreasurePickups
    /// clears, Sector.cs:2022-2026).
    pub pickups: Vec<(usize, usize)>,
    // Reused scratch — zero steady-state allocation.
    pub grid: PickupGrid,
    done: Vec<bool>,
    done_count: usize,
}

impl Sector {
    pub fn new(home: bool) -> Self {
        Self {
            home,
            ..Default::default()
        }
    }
}

/// The weighted core-table selection and native placement/lifetime rules
/// (Igc/missionigc.cpp:4125-4214; Igc/treasuresetigc.h:100-117; C#
/// Mission.Treasure.cs `GenerateTreasure`).
#[derive(Debug, Default)]
pub struct Mission {
    pub params: Params,
    /// The mission-level `AllowDevelopments` gate — cash requires BOTH it and
    /// `TreasureParameters.AllowDevelopments` (Mission.Treasure.cs:49).
    pub allow_developments: bool,
    /// The `NextObjectId` counter (Mission.cs:786-798): an unchecked 16-bit
    /// walk that skips ids a live model already holds.
    next_object_id: i32,
    pub sectors: Vec<Sector>,
    /// Every live treasure's `(sector, index-in-sector)` for the id scan and
    /// the driver's global view.
    pub all: Vec<(usize, usize)>,
}

impl Mission {
    pub fn new(sectors: &[bool]) -> Self {
        Self {
            params: Params::default(),
            allow_developments: true,
            // Mission.cs:735 — _nextObjectId starts at 71000.
            next_object_id: 71000,
            sectors: sectors.iter().map(|&home| Sector::new(home)).collect(),
            all: Vec::new(),
        }
    }

    /// `Mission.NextObjectId` (Mission.cs:786-798) — 65536 attempts against
    /// the live treasure ids (the oracle's ships live in their own id
    /// namespace and never collide; noted in the report).
    fn next_object_id(&mut self) -> i16 {
        for _ in 0..65536 {
            let candidate = self.next_object_id as i16;
            self.next_object_id = self.next_object_id.wrapping_add(1);
            if !self.all.iter().any(|&(s, i)| {
                self.sectors[s].treasures[i].alive
                    && self.sectors[s].treasures[i].data.object_id == candidate
            }) {
                return candidate;
            }
        }
        (self.next_object_id.wrapping_sub(1)) as i16
    }

    /// The public allocation seam the host uses for directly-placed models
    /// (Mission.cs:780-786 — "Public ... so the owning Server ... can allocate
    /// an id for a treasure it places directly").
    pub fn alloc_object_id(&mut self) -> i16 {
        self.next_object_id()
    }

    /// `Sector.Add(treasure)` + the P1031 visibility refresh (a no-op export
    /// hook here) + `Site.TreasureGeneratedEvent`.
    fn insert(&mut self, si: usize, t: Treasure) -> usize {
        let index = self.sectors[si].treasures.len();
        self.sectors[si].treasures.push(t);
        self.all.push((si, index));
        index
    }

    /// `RegenerateTreasures` (Mission.Treasure.cs:15-27): the fractional
    /// accumulator at the C# width — `double pending = Pending + elapsed *
    /// rate`, the `(int)` truncate-toward-zero count and the fractional
    /// carry-back.
    pub fn regenerate(
        &mut self,
        now: f64,
        elapsed: f64,
        rng: &mut impl MapRandom,
        tables: &Tables,
    ) {
        for si in 0..self.sectors.len() {
            let home = self.sectors[si].home;
            let rate = if home {
                self.params.player_sector_rate
            } else {
                self.params.neutral_sector_rate
            };
            let pending = self.sectors[si].pending + elapsed * rate as f64;
            // C# (int)double saturates; Rust `as` saturates identically.
            let count = pending as i32;
            self.sectors[si].pending = pending - count as f64;
            let set = if home {
                self.params.player_regen_set
            } else {
                self.params.neutral_regen_set
            };
            for _ in 0..count {
                self.generate(now, si, set, rng, tables);
            }
        }
    }

    /// `PopulateTreasures` (Mission.Treasure.cs:133-145; native
    /// Igc/common.cpp:3081-3107).
    pub fn populate(
        &mut self,
        now: f64,
        home_count: i32,
        neutral_count: i32,
        artifacts: bool,
        rng: &mut impl MapRandom,
        tables: &Tables,
    ) {
        for si in 0..self.sectors.len() {
            let home = self.sectors[si].home;
            if !home && artifacts {
                self.generate(now, si, -2, rng, tables);
            }
            let count = if home { home_count } else { neutral_count };
            let set = if home {
                self.params.player_start_set
            } else {
                self.params.neutral_start_set
            };
            for _ in 0..count {
                self.generate(now, si, set, rng, tables);
            }
        }
    }

    /// `RespawnArtifact` (Mission.Treasure.cs:125-131; native
    /// FedSrv/FedSrv.CPP:13847-13868): any neutral cluster — the native does
    /// NOT exclude clusters that already hold a flag.
    pub fn respawn_artifact(
        &mut self,
        now: f64,
        rng: &mut impl TreasureRandom,
        tables: &Tables,
    ) -> GenOutcome {
        // C# builds the neutral array first, then draws, then indexes — no
        // other draw intervenes, so count → draw → re-walk is order-identical.
        let neutral = (0..self.sectors.len())
            .filter(|&si| !self.sectors[si].home)
            .count();
        if neutral == 0 {
            return GenOutcome::NoNeutralSector;
        }
        // Rng.Next(random, TapeSites.TreasureNeutralPick, neutral.Length)
        let pick = rng.next_max(neutral as i32) as usize;
        let sector = (0..self.sectors.len())
            .filter(|&si| !self.sectors[si].home)
            .nth(pick)
            .expect("neutral sector exists");
        self.generate(now, sector, -2, rng, tables)
    }

    /// `GenerateTreasure` (Mission.Treasure.cs:31-112). Draw order per
    /// attempt: z, angle, distance; then the amount draw; then the lifetime
    /// draw (TapeSites.TreasurePositionZ/Angle/Distance/Amount/Lifetime).
    pub fn generate(
        &mut self,
        now: f64,
        si: usize,
        set_id: i16,
        rng: &mut impl MapRandom,
        tables: &Tables,
    ) -> GenOutcome {
        let (code, payload): (u8, i16);
        if set_id >= 0 {
            let Some(&(_, entries)) = tables.sets.iter().find(|(id, _)| *id == set_id) else {
                return GenOutcome::NoSet;
            };
            // int total = set.Entries.Sum(e => (int)e.Chance);
            let total: i32 = entries.iter().map(|e| i32::from(e.2)).sum();
            if total == 0 {
                return GenOutcome::ZeroChance;
            }
            let mut choice = rng.next_range(1, total + 1);
            // First(e => (choice -= e.Chance) <= 0)
            let entry = entries
                .iter()
                .find(|e| {
                    choice -= i32::from(e.2);
                    choice <= 0
                })
                .expect("positive weighted sum");
            code = entry.1;
            payload = entry.0 as i16;
        } else if set_id == -1 {
            return GenOutcome::SetMinusOne;
        } else {
            code = CODE_FLAG;
            payload = ARTIFACT_SENTINEL_FLAG;
        }

        if code == CODE_CASH && (!self.allow_developments || !self.params.allow_developments) {
            return GenOutcome::CashGated;
        }

        // Native fixed placement constants (missionigc.cpp:2685-2686,
        // 4158-4169), not the mutable universe-boundary slots.
        let mut radius = 5000.0f32;
        let mut tries = if code == CODE_FLAG { i32::MAX } else { 3 };
        let artifact_mine = code == CODE_FLAG && payload == ARTIFACT_SENTINEL_FLAG;
        let position;
        loop {
            // z ∈ [-1, 1]; angle ∈ [0, 2π); distance ~ r·(0.001+0.999u)^⅓
            let z = (2.0 * rng.next_double() - 1.0) as f32;
            let angle = (2.0 * std::f64::consts::PI * rng.next_double()) as f32;
            let xy = (1.0 - z * z).max(0.0).sqrt();
            let distance = radius * (0.001 + 0.999 * rng.next_double() as f32).powf(1.0 / 3.0);
            let p = Vector([
                xy * angle.cos() * distance,
                xy * angle.sin() * distance,
                z * distance * 0.2,
            ]);
            if !self.too_close(si, p, artifact_mine) {
                position = p;
                break;
            }
            radius *= 1.05;
            tries -= 1;
            if tries == 0 {
                return GenOutcome::Crowded;
            }
        }

        // Initialize's amount normalization (treasureIGC.cpp:46-92).
        let mut amount: i16 = -1;
        if code == CODE_CASH {
            amount = payload;
        } else if code == CODE_PART {
            if let Some(&(_, launcher_amount)) =
                tables.launchers.iter().find(|(id, _)| *id == payload)
            {
                // Rng.Next(random, TapeSites.TreasureAmount, 1, Amount + 1)
                amount = rng.next_range(1, launcher_amount as i32 + 1) as i16;
            } else if let Some(&(_, pack_amount)) =
                tables.packs.iter().find(|(id, _)| *id == payload)
            {
                amount = rng.next_range(pack_amount as i32 / 2, pack_amount as i32 + 1) as i16;
            } else {
                return GenOutcome::UnknownPart;
            }
        }

        // Flag: 10 days (treasureIGC.cpp / FedSrv.CPP:11750); else
        // 300 + 300·u seconds.
        let lifespan = if code == CODE_FLAG {
            10.0 * 24.0 * 3600.0
        } else {
            300.0 + 300.0 * rng.next_double() as f32
        };

        let data = TreasureData {
            p0: position.0,
            v0: [0.0; 3],
            lifespan,
            time0: (now * 1000.0) as u32,
            object_id: self.next_object_id(),
            treasure_id: payload,
            cluster_id: si as i16,
            amount,
            code,
            create_now: true,
        };
        let index = self.insert(si, Treasure::new(data, si, now));
        // P1031: RefreshTreasureVisibility + Site.TreasureGeneratedEvent —
        // the port emits the generated event through the driver's sink; the
        // module itself keeps no wire state.
        let _ = index;
        GenOutcome::Created
    }

    /// `TooClose` (Mission.Treasure.cs:113-141): the model list first
    /// (`10·r²` against the branch radius), then rocks/stations/warps in the
    /// `Near` form (`10·(25+r)²`).
    fn too_close(&self, si: usize, p: Vector, artifact_mine: bool) -> bool {
        // The sector's own treasures: `25 + PickupRadius` (live only —
        // terminated treasures left `_models`, Sector.cs Add/Remove).
        for t in &self.sectors[si].treasures {
            if !t.alive {
                continue;
            }
            let r = 25.0 + PICKUP_RADIUS;
            if (t.position - p).length_squared() < 10.0 * r * r {
                return true;
            }
        }
        for o in &self.sectors[si].obstacles {
            let r = match o.kind {
                Obstacle::Ship { hull_length } => 500.0 + 0.5 * hull_length,
                Obstacle::Mine {
                    mine_radius,
                    radius,
                } => {
                    if artifact_mine {
                        25.0 + mine_radius
                    } else {
                        25.0 + radius
                    }
                }
                Obstacle::Probe { radius } => 25.0 + radius,
                Obstacle::Ordnance { radius } => 25.0 + radius,
                Obstacle::Other => 25.0,
                // Rocks/stations/warps take the Near form below; skip here.
                Obstacle::Rock { .. } | Obstacle::Station { .. } | Obstacle::Warp { .. } => {
                    continue;
                }
            };
            if (o.position - p).length_squared() < 10.0 * r * r {
                return true;
            }
        }
        for o in &self.sectors[si].obstacles {
            let r = match o.kind {
                Obstacle::Rock { radius }
                | Obstacle::Station { radius }
                | Obstacle::Warp { radius } => radius,
                _ => continue,
            };
            // Near: (other - p).LengthSquared() < 10·(25+r)²
            if (o.position - p).length_squared() < 10.0 * (25.0 + r) * (25.0 + r) {
                return true;
            }
        }
        false
    }
}

/// The indexed sweep grid (Model/TreasurePickupGrid.cs). One endpoint per
/// treasure, so each query returns each original index at most once; the
/// domain bound keeps the relative-segment float error bounded and the
/// squared length from overflowing. The grid indexes the sector's live
/// treasures by position (the C# holds live references; a synchronous site
/// move between Build and Touch is not part of the oracle contract).
/// One indexed endpoint: the sweep geometry plus the identity the gate and
/// the emission need (the C# holds the live `Treasure` reference).
#[derive(Debug, Clone, Copy)]
pub struct GridEntry {
    pub position: Vector,
    pub previous_position: Vector,
    pub code: u8,
    pub treasure_id: i16,
    /// The sector treasure index (the emission maps grid → model).
    pub index: usize,
}

#[derive(Debug)]
pub struct PickupGrid {
    /// One endpoint per indexed treasure, in `Treasures` order.
    pub treasures: Vec<GridEntry>,
    /// Reused hash table (clear keeps capacity — zero steady-state
    /// allocation), the C# `Dictionary<(int,int,int), int> _heads`.
    heads: HashMap<(i32, i32, i32), i32>,
    next: Vec<i32>,
    max_drift: f32,
    /// The C# `Candidates` (sorted original indices).
    pub candidates: Vec<usize>,
}

impl Default for PickupGrid {
    fn default() -> Self {
        Self {
            treasures: Vec::new(),
            heads: HashMap::new(),
            next: Vec::new(),
            max_drift: 0.0,
            candidates: Vec::new(),
        }
    }
}

/// Bound the float error of the relative segment (and avoid squared-length
/// overflow): at 2^20, relative endpoints ≤ 2^21 and relative travel ≤ 2^22.
fn in_domain(p: Vector) -> bool {
    p.0.iter().all(|v| v.abs() <= 1_048_576.0)
}

/// `Cell` — `(int)Math.Floor(coordinate / CellSize)`, CellSize = 128.
fn cell(coordinate: f32) -> i32 {
    ((coordinate / 128.0) as f64).floor() as i32
}

impl PickupGrid {
    /// `Build` (TreasurePickupGrid.cs:26-45): false below 16 treasures, on
    /// any out-of-domain endpoint, or with ≤ 1 occupied cell — the caller
    /// then scans linearly.
    pub fn build(&mut self) -> bool {
        self.heads.clear();
        self.next.clear();
        self.max_drift = 0.0;
        if self.treasures.len() < 16 {
            return false;
        }
        for (i, entry) in self.treasures.iter().enumerate() {
            let (end, start) = (entry.position, entry.previous_position);
            if !in_domain(start) || !in_domain(end) {
                return false;
            }
            let delta = end - start;
            self.max_drift = self
                .max_drift
                .max(delta.0[0].abs().max(delta.0[1].abs()).max(delta.0[2].abs()));
            let key = (cell(end.0[0]), cell(end.0[1]), cell(end.0[2]));
            let head = match self.heads.get(&key) {
                Some(&old) => old,
                None => -1,
            };
            self.next.push(head);
            self.heads.insert(key, i as i32);
        }
        self.heads.len() > 1
    }

    /// `Query` (TreasurePickupGrid.cs:47-67): the padded swept-bounds cell
    /// walk; false means "fall back to the linear scan" (out of domain, a
    /// non-finite/negative-hull radius, or > 512 cells).
    pub fn query(&mut self, start: Vector, end: Vector, radius: f32) -> bool {
        // C#: !(MathF.Abs(radius) <= 1048576) — a NaN radius refuses.
        let bounded = |v: f32| v.abs() <= 1_048_576.0;
        if !in_domain(start) || !in_domain(end) || !bounded(radius) {
            return false;
        }
        // The scalar test squares radius; include both sweeps even for
        // negative hull lengths. Four world units cover rounding in relative
        // endpoints, travel, interpolation and the outward cell bounds.
        let pad = radius.abs() + self.max_drift + 4.0;
        let x0 = cell(start.0[0].min(end.0[0]) - pad);
        let x1 = cell(start.0[0].max(end.0[0]) + pad);
        let y0 = cell(start.0[1].min(end.0[1]) - pad);
        let y1 = cell(start.0[1].max(end.0[1]) + pad);
        let z0 = cell(start.0[2].min(end.0[2]) - pad);
        let z1 = cell(start.0[2].max(end.0[2]) + pad);
        let cells = (x1 - x0 + 1) as i64 * (y1 - y0 + 1) as i64 * (z1 - z0 + 1) as i64;
        if cells > 512 {
            return false;
        }
        self.candidates.clear();
        for x in x0..=x1 {
            for y in y0..=y1 {
                for z in z0..=z1 {
                    let mut head = match self.heads.get(&(x, y, z)) {
                        Some(&h) => h,
                        None => continue,
                    };
                    while head >= 0 {
                        self.candidates.push(head as usize);
                        head = self.next[head as usize];
                    }
                }
            }
        }
        self.candidates.sort_unstable();
        true
    }
}

/// The pickup-eligible ship view (the eligibility gate of
/// `ScanTreasurePickups`, Sector.cs:1966-1971).
#[derive(Debug, Clone, Copy)]
pub struct ShipScan {
    pub index: usize,
    pub position: Vector,
    /// `CollisionVelocity` — a ship's is its `Velocity` (Ship.cs:1117).
    pub collision_velocity: Vector,
    pub hull_length: f32,
    pub pilot_type: u8,
    pub side_id: Option<i16>,
    pub dead: bool,
    pub station_docked: bool,
    /// The `HasCapability(HabmRescue)` bit (DataHullTypeIGC.cs:172, 0x02).
    pub habm_rescue: bool,
    /// `Ship.Flag` — the carried flag's original side (or the artifact
    /// sentinel); `None` while empty (NA). The hit gate reads it.
    pub flag: Option<i16>,
}

/// The carried-ship state the award leg reads/writes
/// (Server.Docking.cs `PerformTreasurePickup` + ServerHost.cs
/// `HitTreasureEvent`).
#[derive(Debug, Clone, Copy, Default)]
pub struct ShipAward {
    /// `Ship.Flag` — the ORIGINAL side whose flag is carried (or the
    /// artifact sentinel), `None` while empty (NA).
    pub flag: Option<i16>,
    /// `Ship.PendingTreasureOffer` — `(partTypeId, amount)`; only one offer
    /// buffers at a time (FedSrv.CPP:13604-13607).
    pub pending_offer: Option<(i16, i16)>,
}

/// The per-ship scan record the differential compares: the ordered grid
/// candidates considered, the geometric touches and the accepted pickups,
/// in that order (Sector.cs `ScanTreasurePickups`). Reused across passes —
/// `clear` keeps every inner buffer, so the pass allocates nothing.
#[derive(Debug, Clone, Default)]
pub struct ScanRecord {
    pub active: bool,
    /// Whether the ship's pass used the indexed query at all.
    pub indexed: bool,
    /// Candidate indices in the order considered (empty when not indexed).
    pub candidates: Vec<usize>,
    /// Treasure indices where `Touch` returned true (geometry pass).
    pub touched: Vec<usize>,
    /// Treasure indices accepted (queued + `Done`).
    pub accepted: Vec<usize>,
}

impl ScanRecord {
    fn reset(&mut self) {
        self.active = false;
        self.indexed = false;
        self.candidates.clear();
        self.touched.clear();
        self.accepted.clear();
    }
}

/// The per-pass output: one reusable record per ship plus the emission order
/// (the ships' `_models` order).
#[derive(Debug, Clone, Default)]
pub struct ScanOut {
    /// Whether the pass indexed at all (`Build` returned true for the first
    /// eligible ship) — the C# driver recomputes the same observation.
    pub built: bool,
    /// One record per ship index (parallel to the `ships` slice).
    pub records: Vec<ScanRecord>,
    /// Ship indices in `_models` order (the emission order).
    pub ship_order: Vec<usize>,
}

/// `Sector.ResolveTreasurePickups` / `ScanTreasurePickups`
/// (Sector.cs:1941-2013): the swept proximity pass. `models` is the sector's
/// `_models` order over `ModelRef`s; `ships` indexes the ship states. The
/// grid and `Done` set are sector scratch, reused across ticks (zero
/// steady-state allocation after warmup). `time_update` is forwarded to the
/// site by the host; the module's gate is time-independent.
pub fn scan_pickups(
    sector: &mut Sector,
    models: &[ModelRef],
    ships: &[ShipScan],
    _time_update: f64,
    dt: f32,
    out: &mut ScanOut,
) {
    out.ship_order.clear();
    out.built = false;
    if out.records.len() < ships.len() {
        out.records.resize_with(ships.len(), ScanRecord::default);
    }
    for r in out.records.iter_mut() {
        r.reset();
    }
    if models.len() < 2 {
        return;
    }
    // Lend the grid exclusive scratch for the whole pass (C#: _pickupGrid
    // detach/reattach); the site callbacks are synchronous in the oracle.
    sector.grid.treasures.clear();
    for m in models {
        if let ModelRef::Treasure(ti) = *m {
            let t = &sector.treasures[ti];
            if t.alive && matches!(t.code(), CODE_CASH | CODE_PART | CODE_FLAG | CODE_POWERUP) {
                sector.grid.treasures.push(GridEntry {
                    position: t.position,
                    previous_position: t.previous_position,
                    code: t.code(),
                    treasure_id: t.data.treasure_id,
                    index: ti,
                });
            }
        }
    }
    sector.done.clear();
    sector.done_count = 0;
    if sector.grid.treasures.is_empty() {
        return;
    }
    if sector.done.len() < sector.grid.treasures.len() {
        sector.done.resize(sector.grid.treasures.len(), false);
    }

    let mut rebuild = true;
    let mut indexed = false;
    for m in models {
        let ModelRef::Ship(si) = *m else { continue };
        let ship = ships[si];
        if ship.dead
            || ship.station_docked
            || ship.side_id.is_none()
            || ship.pilot_type < 10 // Ship.PilotTypePlayer (Ship.cs:1553)
            || !ship.habm_rescue
        {
            continue;
        }
        // Treasure.PickupRadius + 0.5·HullType.Length (Sector.cs:1972).
        let threshold = PICKUP_RADIUS + 0.5 * ship.hull_length;
        if rebuild {
            indexed = sector.grid.build();
            out.built = indexed;
            rebuild = false;
        }
        out.ship_order.push(si);
        out.records[si].active = true;
        let mut first = 0usize;
        if indexed {
            let start = ship.position - ship.collision_velocity * dt;
            if sector.grid.query(start, ship.position, threshold) {
                out.records[si].indexed = true;
                out.records[si]
                    .candidates
                    .extend(sector.grid.candidates.iter().copied());
                let considered = sector.grid.candidates.len();
                for k in 0..considered {
                    let i = sector.grid.candidates[k];
                    let hit = touch(sector, ships, si, i, threshold, dt, out, &mut rebuild);
                    if !hit {
                        continue;
                    }
                    out.records[si].touched.push(i);
                    // A site may move either party, or another treasure,
                    // synchronously. Finish this ship with live reads, then
                    // reindex for the next ship.
                    first = i + 1;
                    break;
                }
                if first == 0 {
                    continue;
                }
            }
        }
        for i in first..sector.grid.treasures.len() {
            if touch(sector, ships, si, i, threshold, dt, out, &mut rebuild) {
                out.records[si].touched.push(i);
            }
        }
    }
    sector.grid.candidates.clear();
}

#[allow(clippy::too_many_arguments)]
fn touch(
    sector: &mut Sector,
    ships: &[ShipScan],
    si: usize,
    ti: usize,
    threshold: f32,
    dt: f32,
    out: &mut ScanOut,
    rebuild: &mut bool,
) -> bool {
    if sector.done_count != 0 && sector.done[ti] {
        return false;
    }
    let ship = ships[si];
    let entry = sector.grid.treasures[ti];
    // Relative segment, including crossing trajectories
    // (Igc/treasureIGC.cpp:239-259; Sector.cs:1997-2003).
    let end = ship.position - entry.position;
    let start = ship.position - ship.collision_velocity * dt - entry.previous_position;
    let travel = end - start;
    let length2 = travel.length_squared();
    let fraction = if length2 == 0.0 {
        0.0
    } else {
        // Math.Clamp(-(start * travel) / length2, 0, 1) — the dot is the
        // vector.h:164 component order.
        let dot = start.0[0] * travel.0[0] + start.0[1] * travel.0[1] + start.0[2] * travel.0[2];
        (-dot / length2).clamp(0.0, 1.0)
    };
    let closest = start + travel * fraction;
    if closest.length_squared() > threshold * threshold {
        return false;
    }
    // rebuild = true (Sector.cs:2005) — a site may move either party.
    *rebuild = true;
    if hit_gate(ship.flag, ship.side_id, entry.code, entry.treasure_id) {
        sector.pickups.push((si, ti));
        sector.done[ti] = true;
        sector.done_count += 1;
        out.records[si].accepted.push(ti);
    }
    true
}

/// The flag refusal gates (ServerHost.cs:1560-1569 — the port of
/// FedSrvSiteBase::HitTreasureEvent's top, FedSrv.CPP:13562-13568): a ship
/// already carrying a flag may not take a second one, and a side may not pick
/// up its own flag. False = refused: not queued, treasure stays.
pub fn hit_gate(flag: Option<i16>, side_id: Option<i16>, code: u8, treasure_id: i16) -> bool {
    if code != CODE_FLAG {
        return true;
    }
    if flag.is_some() {
        return false; // FedSrv.CPP:13565
    }
    if side_id == Some(treasure_id) {
        return false; // FedSrv.CPP:13565 — own-side flag
    }
    true
}

/// The model-order reference the pass iterates (Sector `_models`).
#[derive(Debug, Clone, Copy)]
pub enum ModelRef {
    Ship(usize),
    Treasure(usize),
}

/// The award effect a successful pickup hands to the host (the port of the
/// `PerformTreasurePickup` decision tree, Server.Docking.cs:1066-1200; native
/// HitTreasureEvent branches, FedSrv.CPP:13562-13641). Cash is credited by
/// the host's wallet (RS-H48 interface); the powerup is applied here through
/// the RS-H40 resource fields.
#[derive(Debug, Clone, Copy, PartialEq)]
pub enum Award {
    /// c_tcCash: `amount` credited to the picker's (auto-)donate wallet with
    /// the host's `(int)Math.Clamp((long)money + amount, 0, int.MaxValue)`
    /// clamp (FedSrv.CPP:13609) — the host applies it; the module returns
    /// the amount untouched.
    Cash { amount: i16 },
    /// c_tcPart: the offer buffers only when none is pending; `offered`
    /// false is the silent second touch (FedSrv.CPP:13604-13607). The
    /// treasure is destroyed either way.
    Part {
        part_id: i16,
        amount: i16,
        offered: bool,
    },
    /// c_tcPowerup: the `treasureId` PowerupCode bitmap, applied below.
    Powerup { bits: i16 },
    /// c_tcFlag: `ship.Flag = treasureId` (the ORIGINAL side), attribution
    /// whole-mission (FedSrv.CPP:13562-13575).
    Flag { side: i16 },
}

/// `Ship.ApplyPowerup` (Ship.cs:531-548 — native shipIGC.h:1326-1346): each
/// set bit tops its pool to max. The resource view mirrors the RS-H40
/// equipment fields; `has_shield` gates the shield leg exactly like the
/// C# `_parts.Any(EquipmentType.Shield)`.
#[derive(Debug, Clone, Copy, Default)]
pub struct PowerupResources {
    pub hull_fraction: f32,
    pub shield_fraction: f32,
    pub has_shield: bool,
    pub energy: f32,
    pub max_energy: f32,
    pub fuel: f32,
    pub max_fuel: f32,
    pub ammo: i16,
    pub max_ammo: i16,
}

impl PowerupResources {
    pub fn apply(&mut self, bits: i32) {
        if bits & POWERUP_HULL != 0 {
            self.hull_fraction = 1.0; // SetFraction(1.0f)
        }
        if bits & POWERUP_SHIELD != 0 && self.has_shield {
            self.shield_fraction = 1.0;
        }
        if bits & POWERUP_ENERGY != 0 {
            self.energy = self.max_energy; // EffectiveMaxEnergy
        }
        if bits & POWERUP_FUEL != 0 {
            // SetFuel(float.MaxValue) — clamped to the real MaxFuel; the
            // >0→0 zero-transition reload cannot fire from a max fill.
            self.fuel = self.max_fuel;
        }
        if bits & POWERUP_AMMO != 0 {
            // native SetAmmo(0x7fff) clamps to max (Ship.cs:546).
            self.ammo = self.max_ammo;
        }
    }
}

/// The `PerformTreasurePickup` decision tree for one accepted pickup
/// (Server.Docking.cs:1066-1200). Mutates the ship's flag/offer state and
/// the powerup resources, and returns the effect the host routes onward.
pub fn apply_award(
    ship: &mut ShipAward,
    resources: Option<&mut PowerupResources>,
    t: &Treasure,
) -> Award {
    match t.code() {
        CODE_FLAG => {
            // P201 — the treasure's TreasureId IS the original side (or the
            // artifact sentinel); native shipIGC.h:1349.
            ship.flag = Some(t.data.treasure_id);
            Award::Flag {
                side: t.data.treasure_id,
            }
        }
        CODE_PART => {
            if ship.pending_offer.is_none() {
                ship.pending_offer = Some((t.data.treasure_id, t.data.amount));
                Award::Part {
                    part_id: t.data.treasure_id,
                    amount: t.data.amount,
                    offered: true,
                }
            } else {
                Award::Part {
                    part_id: t.data.treasure_id,
                    amount: t.data.amount,
                    offered: false,
                }
            }
        }
        CODE_POWERUP => {
            let bits = t.data.treasure_id as i32;
            if let Some(r) = resources {
                r.apply(bits);
            }
            Award::Powerup {
                bits: t.data.treasure_id,
            }
        }
        _ => Award::Cash {
            amount: t.data.amount,
        },
    }
}

/// The cash-credit clamp (FedSrv.CPP:13609 — `pfsDonate->SetMoney(+amount)`,
/// the host wallet path of RS-H48).
pub fn credit_wallet(money: i32, amount: i16) -> i32 {
    let widened = i64::from(money) + i64::from(amount);
    widened.clamp(0, i64::from(i32::MAX)) as i32
}

/// The per-side flag/artifact counters (sideigc.h:542-557; C# Side.Flags /
/// Side.Artifacts).
#[derive(Debug, Clone, Copy, Default)]
pub struct SideCounters {
    pub flags: i16,
    pub artifacts: i16,
}

/// The flag-secure leg (native FedSrv.CPP:13111-13159; C# OnShipDocked,
/// Server.Combat.cs:3102-3121): a ship docking at ITS OWN side's station
/// while carrying a flag secures it. A carried value of the team-lobby
/// sentinel is a neutral artifact; anything else a real enemy flag.
/// Returns which counter moved (`"artifact"`/`"flag"`), or `None` when the
/// gate refuses (any side mismatch, empty hand).
pub fn secure_flag(
    carried: Option<i16>,
    ship_side: Option<i16>,
    station_side: Option<i16>,
    counters: &mut SideCounters,
) -> Option<&'static str> {
    let sid = carried?;
    let ss = station_side?;
    let ship_side = ship_side?;
    if ship_side != ss {
        return None; // pside == psideOld gate
    }
    if sid == ARTIFACT_SENTINEL_FLAG {
        counters.artifacts = counters.artifacts.wrapping_add(1);
        Some("artifact")
    } else {
        counters.flags = counters.flags.wrapping_add(1);
        Some("flag")
    }
}

/// `Ship.RandomDirection` (Ship.cs:4757-4764 — zlib/vector.h, used at
/// FedSrv.CPP:4329): the equirectangular unit-sphere draw, two
/// `NextDouble`s at the ShipHullVector tape site, in that order.
pub fn random_direction(rng: &mut impl MapRandom) -> Vector {
    let u = rng.next_double() * 2.0 - 1.0;
    let phi = rng.next_double() * 2.0 * std::f64::consts::PI;
    let r = (1.0 - u * u).max(0.0).sqrt();
    Vector([(r * phi.cos()) as f32, (r * phi.sin()) as f32, u as f32])
}

/// The drop-treasure builder shared by the part drop and the kill-ship drops
/// (Ship.cs:4659-4700; native FedSrv.CPP:4329-4335): `p0 = position +
/// (0.5·Length + 10)·direction`, `v0 = direction·dv + velocity`.
#[allow(clippy::too_many_arguments)]
pub fn drop_treasure(
    sid: i16,
    code: u8,
    amount: i16,
    position: Vector,
    velocity: Vector,
    hull_length: f32,
    dv: f32,
    lifespan: f32,
    sector: usize,
    cluster_id: i16,
    now: f64,
    time0: u32,
    object_id: i16,
    rng: &mut impl MapRandom,
) -> Treasure {
    let direction = random_direction(rng);
    let ship_radius = 0.5 * hull_length;
    let p0 = position + direction * (ship_radius + 10.0);
    let v0 = direction * dv + velocity;
    Treasure::new(
        TreasureData {
            p0: p0.0,
            v0: v0.0,
            lifespan,
            time0,
            object_id,
            treasure_id: sid,
            cluster_id,
            amount,
            code,
            create_now: false,
        },
        sector,
        now,
    )
}

/// The kill-ship flag jettison (Ship.cs:4712-4750 — native KillShipEvent's
/// flag leg, FedSrv.CPP:11744-11753): `treasureId = sidFlag`, amount 0,
/// 10-day lifespan, dv = 100.
#[allow(clippy::too_many_arguments)]
pub fn create_flag_treasure(
    sid_flag: i16,
    position: Vector,
    velocity: Vector,
    hull_length: f32,
    sector: usize,
    cluster_id: i16,
    now: f64,
    time0: u32,
    object_id: i16,
    rng: &mut impl MapRandom,
) -> Treasure {
    drop_treasure(
        sid_flag,
        CODE_FLAG,
        0,
        position,
        velocity,
        hull_length,
        100.0,
        10.0 * 24.0 * 3600.0,
        sector,
        cluster_id,
        now,
        time0,
        object_id,
        rng,
    )
}

/// The part-drop quantity rule (Ship.cs:4614-4635 — native FedSrv.CPP:4380-4396):
/// only magazine/dispenser/pack carry a quantity; an empty consumable yields
/// no treasure at all.
#[derive(Debug, Clone, Copy)]
pub enum DropAmount {
    Magazine(i16),
    Dispenser(i16),
    Pack(i16),
    Other,
}

impl DropAmount {
    /// `None` mirrors the native refusal (FedSrv.CPP:4385-4387).
    pub fn resolve(self) -> Option<i16> {
        match self {
            DropAmount::Magazine(a) | DropAmount::Dispenser(a) | DropAmount::Pack(a) => {
                if a == 0 {
                    None
                } else {
                    Some(a)
                }
            }
            DropAmount::Other => Some(0),
        }
    }
}

/// The native-order contact queue's treasure dispatch rule
/// (Sector.TickOrder.cs:228-235 — clusterIGC.cpp:255-343 contact classes):
/// the `picked` dedupe plus the pilot/capability/code gates. The proximity
/// pass owns the sweep; this is the collision-queue consumer's own rule.
pub fn native_contact_pick(
    picked: &[usize],
    treasure_index: usize,
    pilot_type: u8,
    habm_rescue: bool,
    code: u8,
) -> bool {
    if picked.contains(&treasure_index) {
        return false;
    }
    pilot_type >= 10
        && habm_rescue
        && matches!(code, CODE_CASH | CODE_PART | CODE_FLAG | CODE_POWERUP)
}
