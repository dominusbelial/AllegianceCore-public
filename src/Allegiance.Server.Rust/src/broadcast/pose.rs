//! Ranked pose projection (RS-H62). The owner freezes scalar ship/peer inputs,
//! calls `project` in registration order, then submits the H60 snapshot. No
//! model, socket or live orientation crosses the publication boundary.
//!
//! Native: FedSrv/FedSrv.CPP:3774-3796,3923-3950,4044-4196;
//! Igc/shipIGC.cpp:3113-3115; Inc/Messages.h:890-905.
//! Density quotas (P604b/P632), floor/ages (P659), tiers (P813/P813a),
//! deterministic ties (P1087), scratch (P1089), dirty gates (P332/P391) and
//! keys (P606/P608) are C# policies; see docs/parity/rs-h62-poses.csv.

mod cadence;
mod encode;
use crate::broadcast::publisher::{Builder, Category};
use crate::session::flight::{FlightSession, TurretRelay};
use crate::wire::compact::ShipWireSnapshot;
use cadence::Cadence;
pub use cadence::{AgeBand, AgeWindow, Stamp};

pub const OWN_KEY: i32 = 12;
pub const MATES_KEY: i32 = 1;
pub const RANKED_KEY: i32 = 2;
pub const IDENTITY: [f32; 9] = [1., 0., 0., 0., 1., 0., 0., 0., 1.];

/// Frozen projection input, ordered like Sector.Models; identity is generation
/// qualified (not just the recycled wire id). Visibility is supplied by H50.
#[derive(Clone, Debug)]
pub struct Ship {
    pub identity: u64,
    /// Sector registration order, updated by the owner on transfer/re-entry.
    pub ordinal: u64,
    pub mission: u32,
    pub sector: i16,
    pub side: Option<i16>,
    pub alliance: Option<i8>,
    pub pose: ShipWireSnapshot,
    pub parent: Option<usize>,
    pub target: Option<usize>,
    /// Resolved non-ship target fractions (H61/H63 do not own pose selection).
    pub target_fractions: [u8; 2],
    pub dead: bool,
    pub docked: bool,
    pub npc: bool,
    pub turret: bool,
    pub cloaked: bool,
    pub seen_sides: u64,
    pub weapon_range: f32,
    pub has_shield: bool,
    pub mining: bool,
    pub ripcord: bool,
    pub owner_fuel: f32,
    pub relay: Option<TurretRelay>,
    /// Last accepted kind is active, even if it is outside the age window.
    pub pending_relay: bool,
}
impl Ship {
    pub fn new(id: i16, identity: u64) -> Self {
        Self {
            identity,
            ordinal: identity,
            mission: 0,
            sector: 0,
            side: Some(0),
            alliance: None,
            pose: ShipWireSnapshot {
                id,
                state: 0,
                controls: [0., 0., 0., -1.],
                time: 0,
                position: [0.; 3],
                orientation: IDENTITY,
                velocity: [0.; 3],
                turn_rates: [0.; 3],
                hull: 1.,
                shield: 0.,
                ammo: 0.,
                fuel: 1.,
                energy: 0.,
                ore: 0.,
                power: 0.,
            },
            parent: None,
            target: None,
            target_fractions: [255; 2],
            dead: false,
            docked: false,
            npc: false,
            turret: false,
            cloaked: false,
            seen_sides: 0,
            weapon_range: 0.,
            has_shield: false,
            mining: false,
            ripcord: false,
            owner_fuel: 1.,
            relay: None,
            pending_relay: false,
        }
    }
    fn candidate(&self) -> bool {
        !self.dead && !self.docked && self.parent.is_none()
    }
    fn visible(&self, viewer: &Self, admin: bool) -> bool {
        admin
            || self.side == viewer.side
            || !self.cloaked
            || viewer.side.is_none()
            || viewer
                .side
                .is_some_and(|s| (0..64).contains(&s) && self.seen_sides & (1u64 << s) != 0)
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Peer {
    pub id: u32,
    pub ship: usize,
    pub sector: i16,
    pub admin: bool,
}
#[derive(Clone, Debug)]
pub struct Config {
    pub native: bool,
    pub tiers: bool,
    pub tick_hz: i32,
    pub min_hz: f64,
    pub tier1_hz: f64,
    pub tier2_hz: f64,
    pub engagement: f32,
    pub mid_distance: f32,
    pub promotion_epsilon: f32,
    pub sample_ages: bool,
    /// C# pooled and legacy tier paths differ in target promotion baselines.
    pub reuse_buffers: bool,
}
impl Default for Config {
    fn default() -> Self {
        Self {
            native: true,
            tiers: false,
            tick_hz: 20,
            min_hz: 2.,
            tier1_hz: 5.,
            tier2_hz: 2.,
            engagement: 1500.,
            mid_distance: 6000.,
            promotion_epsilon: 200.,
            sample_ages: false,
            reuse_buffers: true,
        }
    }
}
impl Config {
    pub fn validate(&mut self) -> Result<(), &'static str> {
        if !self.min_hz.is_finite() || self.min_hz < 0. {
            return Err("invalid minimum pose rate");
        }
        if !self.tier1_hz.is_finite()
            || self.tier1_hz <= 0.
            || !self.tier2_hz.is_finite()
            || self.tier2_hz <= 0.
            || !self.engagement.is_finite()
            || self.engagement <= 0.
            || !self.mid_distance.is_finite()
            || self.mid_distance < self.engagement
            || !self.promotion_epsilon.is_finite()
            || self.promotion_epsilon < 0.
        {
            return Err("invalid interest tier configuration");
        }
        let max = self.tick_hz.max(1) as f64;
        self.min_hz = self.min_hz.min(max);
        self.tier2_hz = self.tier2_hz.max(self.min_hz).min(max);
        self.tier1_hz = self.tier1_hz.max(self.tier2_hz).min(max);
        Ok(())
    }
}
#[derive(Clone, Copy, Debug, Default)]
struct LastPose {
    identity: u64,
    position: [f32; 3],
    forward: [f32; 3],
    up: [f32; 3],
    shield: f32,
    mining: bool,
    ever: bool,
}
impl LastPose {
    fn capture(ship: &Ship) -> Self {
        let o = ship.pose.orientation;
        Self {
            identity: ship.identity,
            position: ship.pose.position,
            forward: [-o[6], -o[7], -o[8]],
            up: [o[3], o[4], o[5]],
            shield: ship.pose.shield,
            mining: ship.mining,
            ever: true,
        }
    }
    fn moved(self, next: Self) -> bool {
        distance_sq(self.position, next.position).sqrt() >= 1e-3
            || distance_sq(self.forward, next.forward).sqrt() >= 1e-3
            || distance_sq(self.up, next.up).sqrt() >= 1e-3
    }
    fn dirty(self, next: Self) -> bool {
        !self.ever
            || self.identity != next.identity
            || self.moved(next)
            || self.mining != next.mining
            || (self.shield - next.shield).abs() >= 0.005
    }
}
#[derive(Debug)]
struct Viewer {
    peer: u32,
    identity: u64,
    last: LastPose,
    cadence: Cadence,
    mates: Vec<Option<u64>>,
    pending: LastPose,
    own: bool,
}
impl Viewer {
    fn new(peer: Peer, ship: &Ship, size: usize) -> Self {
        Self {
            peer: peer.id,
            identity: ship.identity,
            last: LastPose::default(),
            cadence: Cadence::new(size),
            mates: vec![None; size],
            pending: LastPose::default(),
            own: false,
        }
    }
}
#[derive(Debug)]
pub struct PoseProjector {
    config: Config,
    viewers: Vec<Viewer>,
    deviations: Vec<(u64, f32)>,
    candidates: Vec<usize>,
    selected: Vec<usize>,
    light: Vec<usize>,
    ranked: Vec<(usize, f32, usize, u8)>,
    bytes: Vec<u8>,
    mate_bytes: Vec<u8>,
    heavy_cache: Vec<[u8; 39]>,
    single_cache: Vec<[u8; 56]>,
    active: Vec<usize>,
    inactive: Vec<usize>,
}
impl PoseProjector {
    pub fn new(mut config: Config, ships: usize, peers: usize) -> Result<Self, &'static str> {
        config.validate()?;
        Ok(Self {
            config,
            viewers: Vec::with_capacity(peers),
            deviations: Vec::with_capacity(ships),
            candidates: Vec::with_capacity(ships),
            selected: Vec::with_capacity(ships),
            light: Vec::with_capacity(ships),
            ranked: Vec::with_capacity(ships),
            bytes: Vec::with_capacity(65536),
            mate_bytes: Vec::with_capacity(14336),
            heavy_cache: Vec::with_capacity(ships),
            single_cache: Vec::with_capacity(ships),
            active: Vec::with_capacity(ships),
            inactive: Vec::with_capacity(ships),
        })
    }
    /// H53 peer retirement; clears state even if a wire connection id is reused
    /// before another projection pass can observe its absence.
    pub fn retire_peer(&mut self, peer: u32) {
        if let Some(identity) = self
            .viewers
            .iter()
            .find(|v| v.peer == peer)
            .map(|v| v.identity)
        {
            self.viewers.retain(|v| v.peer != peer);
            for v in &mut self.viewers {
                for mate in &mut v.mates {
                    if *mate == Some(identity) {
                        *mate = None;
                    }
                }
            }
        }
    }
    pub fn config(&self) -> &Config {
        &self.config
    }
    pub fn deviation(&self, slot: usize) -> f32 {
        self.deviations[slot].1
    }
    pub fn set_deviation(&mut self, slot: usize, value: f32) {
        self.deviations[slot].1 = value;
    }
    fn tracks_cadence(&self) -> bool {
        self.config.tiers || self.config.min_hz > 0. || self.config.sample_ages
    }
    pub fn stamps(&self, peer: u32) -> Option<&[Stamp]> {
        if !self.tracks_cadence() {
            return None;
        }
        self.viewers
            .iter()
            .find(|v| v.peer == peer)
            .map(|v| v.cadence.stamps.as_slice())
    }
    pub fn ages(&self, peer: u32) -> Option<&AgeWindow> {
        if !self.tracks_cadence() {
            return None;
        }
        self.viewers
            .iter()
            .find(|v| v.peer == peer)
            .map(|v| &v.cadence.window)
    }
    pub fn tier_ages(&self, peer: u32) -> Option<&AgeWindow> {
        if !self.tracks_cadence() {
            return None;
        }
        self.viewers
            .iter()
            .find(|v| v.peer == peer)
            .map(|v| &v.cadence.tier_window)
    }
    /// H66 can merge/drain completed windows before reporting or peer
    /// retirement without disturbing the pose stamps or fair-sweep cursor.
    pub fn take_age_windows(&mut self, peer: u32) -> Option<(AgeWindow, AgeWindow)> {
        if !self.tracks_cadence() {
            return None;
        }
        self.viewers.iter_mut().find(|v| v.peer == peer).map(|v| {
            (
                std::mem::take(&mut v.cadence.window),
                std::mem::take(&mut v.cadence.tier_window),
            )
        })
    }
    pub fn own_latch(&self, peer: u32) -> bool {
        self.viewers.iter().any(|v| v.peer == peer && v.last.ever)
    }
    pub fn mate_latch(&self, peer: u32, slot: usize) -> bool {
        self.viewers
            .iter()
            .find(|v| v.peer == peer)
            .is_some_and(|v| v.mates.get(slot).is_some_and(|x| x.is_some()))
    }
    /// H56 one-shot marks are taken once BEFORE projecting any viewer. The
    /// frozen relay remains available to all recipients in this pass. Native
    /// ResetLastUpdate: FedSrv/FedSrv.CPP:3796; fsship.h:290-293 (P822).
    pub fn take_relays(ships: &mut [Ship], peers: &[Peer], flight: &mut FlightSession) {
        for peer in peers {
            let ship = &mut ships[peer.ship];
            ship.relay = flight.take_turret_relay(peer.id);
            ship.pending_relay = ship.relay.is_some();
        }
    }
    /// Reserve growth and reconcile peer identities before a pass. Cold joins
    /// may allocate; repeated projection at an established high-water does not.
    pub fn prepare(&mut self, ships: &[Ship], peers: &[Peer]) -> Result<(), &'static str> {
        self.prepare_inner(ships, peers, false)
    }
    fn prepare_inner(
        &mut self,
        ships: &[Ship],
        peers: &[Peer],
        keep_absent: bool,
    ) -> Result<(), &'static str> {
        if peers.iter().any(|p| p.ship >= ships.len() || p.sector < 0)
            || ships.iter().any(|s| {
                s.parent.is_some_and(|p| p >= ships.len())
                    || s.target.is_some_and(|p| p >= ships.len())
            })
        {
            return Err("invalid frozen pose membership");
        }
        for ship in ships {
            let mut parent = ship.parent;
            let mut depth = 0;
            while let Some(i) = parent {
                depth += 1;
                if depth > ships.len() {
                    return Err("cyclic parent membership");
                }
                parent = ships[i].parent;
            }
        }
        self.deviations.resize(ships.len(), (0, 0.));
        self.heavy_cache.resize(ships.len(), [0; 39]);
        self.single_cache.resize(ships.len(), [0; 56]);
        for (i, s) in ships.iter().enumerate() {
            if self.deviations[i].0 != s.identity {
                self.deviations[i] = (s.identity, 0.);
            }
        }
        let same = self.viewers.len() >= peers.len()
            && (keep_absent || self.viewers.len() == peers.len())
            && self
                .viewers
                .iter()
                .zip(peers)
                .all(|(v, p)| v.peer == p.id && v.identity == ships[p.ship].identity);
        if !same {
            self.viewers.retain(|v| {
                peers
                    .iter()
                    .find(|p| p.id == v.peer)
                    .map_or(keep_absent, |p| ships[p.ship].identity == v.identity)
            });
            for (i, p) in peers.iter().enumerate() {
                let j = if let Some(j) = self.viewers.iter().position(|v| v.peer == p.id) {
                    j
                } else {
                    self.viewers
                        .push(Viewer::new(*p, &ships[p.ship], ships.len()));
                    self.viewers.len() - 1
                };
                self.viewers.swap(i, j);
            }
        }
        for v in &mut self.viewers {
            v.mates.resize(ships.len(), None);
            v.cadence.resize(ships.len());
        }
        Ok(())
    }
    /// Invalid membership is rejected before offers/latches, so callers can
    /// correct it and retry with the same open H60 builder. Do not discard an
    /// open builder to retry: H60 deliberately refuses a subsequent begin.
    /// Ranked deviations remain serial across recipients (P603/P1087).
    pub fn project(
        &mut self,
        ships: &[Ship],
        peers: &[Peer],
        tick: u32,
        now: f64,
        mission_time: f64,
        builder: &mut Builder,
    ) -> Result<(), &'static str> {
        self.project_inner(ships, peers, tick, now, mission_time, builder, false)
    }
    /// H63's native before/after-update mission subsets retain the other
    /// phase's live viewer latches. Retirement remains explicit via H53.
    /// Native FedSrv.CPP:4237-4254; C# Server.NativeBroadcastOrder.cs:41-96.
    pub fn project_phase(
        &mut self,
        ships: &[Ship],
        peers: &[Peer],
        tick: u32,
        now: f64,
        mission_time: f64,
        builder: &mut Builder,
    ) -> Result<(), &'static str> {
        self.project_inner(ships, peers, tick, now, mission_time, builder, true)
    }
    #[allow(clippy::too_many_arguments)]
    fn project_inner(
        &mut self,
        ships: &[Ship],
        peers: &[Peer],
        tick: u32,
        now: f64,
        mission_time: f64,
        builder: &mut Builder,
        keep_absent: bool,
    ) -> Result<(), &'static str> {
        self.prepare_inner(ships, peers, keep_absent)?;
        for (i, s) in ships.iter().enumerate() {
            encode::heavy(s, tick, &mut self.heavy_cache[i]);
            encode::single(s, tick, false, &mut self.single_cache[i]);
        }
        for (vi, p) in peers.iter().enumerate() {
            let v = &mut self.viewers[vi];
            let ship = &ships[p.ship];
            v.pending = LastPose::capture(ship);
            v.own = v.last.dirty(v.pending);
        }
        // Pose-only slice of BroadcastShipStates. Export/status/loadout effects
        // stay at their H61/H63 seams; all mate reads use frozen LAST poses.
        for (vi, p) in peers.iter().enumerate() {
            if self.viewers[vi].own {
                let mut own = [0; 56];
                encode::single(&ships[p.ship], tick, true, &mut own);
                queue(builder, p.id, &own, OWN_KEY, true);
            }
            if !self.config.native && !self.config.tiers && ships[p.ship].side.is_some() {
                self.mate_bytes.clear();
                for (mi, mate) in peers.iter().enumerate() {
                    if mate.ship == p.ship
                        || ships[mate.ship].mission != ships[p.ship].mission
                        || ships[mate.ship].side != ships[p.ship].side
                    {
                        continue;
                    }
                    let mv = &self.viewers[mi];
                    if self.viewers[vi].mates[mate.ship] != Some(ships[mate.ship].identity)
                        || mv.last.moved(mv.pending)
                    {
                        self.mate_bytes
                            .extend_from_slice(&self.single_cache[mate.ship]);
                        self.viewers[vi].mates[mate.ship] = Some(ships[mate.ship].identity);
                        if self.mate_bytes.len() == 256 * 56 {
                            queue_capacity(
                                builder,
                                p.id,
                                &self.mate_bytes,
                                MATES_KEY,
                                false,
                                peers.len().min(256) * 56 + 4,
                            );
                            self.mate_bytes.clear();
                        }
                    }
                }
                if !self.mate_bytes.is_empty() {
                    queue_capacity(
                        builder,
                        p.id,
                        &self.mate_bytes,
                        MATES_KEY,
                        false,
                        peers.len().min(256) * 56 + 4,
                    );
                }
            }
        }
        for v in &mut self.viewers {
            if v.own {
                v.last = v.pending;
            }
        }
        for (vi, p) in peers.iter().enumerate() {
            self.ranked_peer(ships, *p, vi, tick, now, mission_time, builder)?;
        }
        Ok(())
    }
    #[allow(clippy::too_many_arguments)]
    fn ranked_peer(
        &mut self,
        ships: &[Ship],
        peer: Peer,
        vi: usize,
        tick: u32,
        now: f64,
        mission_time: f64,
        builder: &mut Builder,
    ) -> Result<(), &'static str> {
        let self_ship = &ships[peer.ship];
        let source = &ships[self_ship.parent.unwrap_or(peer.ship)];
        let parent = self_ship
            .parent
            .filter(|p| !ships[*p].dead && !ships[*p].docked && ships[*p].sector == peer.sector);
        let target = self_ship
            .target
            .filter(|i| ships[*i].sector == peer.sector)
            .map(|mut i| {
                while let Some(parent) = ships[i].parent {
                    i = parent;
                }
                i
            })
            .filter(|i| *i != peer.ship);
        self.candidates.clear();
        self.selected.clear();
        self.light.clear();
        self.ranked.clear();
        for (i, s) in ships.iter().enumerate() {
            if s.mission == self_ship.mission && s.sector == peer.sector && s.candidate() {
                self.candidates.push(i);
            }
        }
        self.candidates.sort_unstable_by_key(|i| ships[*i].ordinal);
        let tracking = self.config.tiers || self.config.min_hz > 0. || self.config.sample_ages;
        let cadence = &mut self.viewers[vi].cadence;
        if tracking {
            cadence.begin(ships, &self.candidates, peer, &self.config, now);
        }
        if let Some(t) = target.filter(|t| ships[*t].visible(self_ship, peer.admin)) {
            self.selected.push(t);
        }
        if self.config.tiers {
            for (ordinal, &i) in self.candidates.iter().enumerate() {
                if i == peer.ship || Some(i) == target || !ships[i].visible(self_ship, peer.admin) {
                    continue;
                }
                let tier = cadence.stamps[i].tier;
                let big = tier != 0
                    && cadence.promotable(
                        &ships[i],
                        i,
                        now,
                        self.config.promotion_epsilon * self.config.promotion_epsilon,
                    );
                let hz = if tier == 1 {
                    self.config.tier1_hz
                } else {
                    self.config.tier2_hz
                };
                if tier == 0
                    || cadence.tier_due(i, now, hz, self.config.tick_hz, tick, self_ship.pose.id)
                    || big
                {
                    self.ranked.push((i, self.deviations[i].1, ordinal, tier));
                } else {
                    self.deviations[i].1 += 1.;
                }
            }
            self.ranked.sort_unstable_by(|a, b| {
                a.3.cmp(&b.3)
                    .then_with(|| float_order(b.1, a.1))
                    .then(a.2.cmp(&b.2))
            });
            for &(i, _, _, _) in &self.ranked {
                self.selected.push(i);
                self.deviations[i].1 = 0.;
            }
        } else if self.candidates.len() <= 2 {
            for &i in &self.candidates {
                if i != peer.ship && Some(i) != target && ships[i].visible(self_ship, peer.admin) {
                    self.selected.push(i);
                    self.deviations[i].1 = 0.;
                }
            }
        } else {
            for (ordinal, &i) in self.candidates.iter().enumerate() {
                if i != peer.ship && Some(i) != target && ships[i].visible(self_ship, peer.admin) {
                    self.ranked.push((i, self.deviations[i].1, ordinal, 0));
                }
            }
            let target_slot = usize::from(target.is_some());
            let heavy_count = 2
                .max((self.ranked.len().max(1) as f64 / 30.).ceil() as usize + target_slot)
                - target_slot;
            let served_limit = heavy_count + 2;
            let order = |a: &(usize, f32, usize, u8), b: &(usize, f32, usize, u8)| {
                float_order(b.1, a.1).then(a.2.cmp(&b.2))
            };
            if self.ranked.len() > served_limit {
                self.ranked.select_nth_unstable_by(served_limit, order);
                for &(i, _, _, _) in &self.ranked[served_limit..] {
                    self.deviations[i].1 += 1.;
                }
                self.ranked.truncate(served_limit);
            }
            self.ranked.sort_unstable_by(order);
            for (ordinal, &(i, _, _, _)) in self.ranked.iter().enumerate() {
                if ordinal < heavy_count || (ordinal < served_limit && !self.config.native) {
                    self.selected.push(i);
                    self.deviations[i].1 = 0.;
                } else if ordinal < served_limit {
                    self.light.push(i);
                    self.deviations[i].1 += 0.70;
                } else {
                    self.deviations[i].1 += 1.;
                }
            }
        }
        if let Some(p) = parent
            .filter(|p| !(self.selected.contains(p) || self.config.tiers && Some(*p) == target))
        {
            self.light.retain(|i| *i != p);
            self.selected.push(p);
        }
        if tracking {
            for &i in &self.selected {
                cadence.mark(i, now);
            }
            if self.config.tiers {
                for &i in &self.selected {
                    // Legacy only stamps the non-target tier loop, P813a.
                    if self.config.reuse_buffers || self.ranked.iter().any(|r| r.0 == i) {
                        cadence.mark_position(i, &ships[i], now);
                    }
                }
            } else {
                cadence.floor(
                    &mut self.selected,
                    now,
                    self.config.min_hz,
                    self.config.tick_hz,
                );
            }
        }
        self.active.clear();
        self.inactive.clear();
        for (i, s) in ships.iter().enumerate() {
            if s.mission != self_ship.mission
                || s.sector != peer.sector
                || s.npc
                || s.dead
                || s.docked
                || !s.turret
                || s.parent.is_none_or(|p| ships[p].docked)
            {
                continue;
            }
            if s.pending_relay {
                if let Some(r) = s.relay {
                    let dt = r.time as f64 / 1000. - mission_time;
                    if (-1.5..=1.5).contains(&dt) && i != peer.ship {
                        self.active.push(i);
                    }
                }
            } else if s.pose.state & 0xc000 == 0 {
                self.inactive.push(i);
            }
        }
        self.active.sort_unstable_by_key(|i| ships[*i].ordinal);
        self.inactive.sort_unstable_by_key(|i| ships[*i].ordinal);
        encode::ranked(
            &mut self.bytes,
            ships,
            &self.selected,
            &self.light,
            &self.active,
            &self.inactive,
            &self.heavy_cache,
            source,
            target,
            tick,
            self.config.tick_hz,
            self_ship.target_fractions,
        )?;
        // Keep the lease bucket stable as the age floor changes the selected
        // count. This reserves the population high-water, not wire padding;
        // only the actual encoded length is sealed/published.
        queue_capacity(
            builder,
            peer.id,
            &self.bytes,
            RANKED_KEY,
            false,
            ships.len() * 39 + 52,
        );
        Ok(())
    }
}
fn queue(builder: &mut Builder, peer: u32, bytes: &[u8], key: i32, guaranteed: bool) {
    queue_capacity(builder, peer, bytes, key, guaranteed, bytes.len() + 4);
}
fn queue_capacity(
    builder: &mut Builder,
    peer: u32,
    bytes: &[u8],
    key: i32,
    guaranteed: bool,
    capacity: usize,
) {
    let lease = builder.rent_lease(capacity.min(1 << 17).max(bytes.len() + 4));
    builder.write_lease(lease, bytes);
    builder.queue_lease(
        peer,
        lease,
        bytes.len(),
        key,
        guaranteed,
        if key == RANKED_KEY {
            Category::HeavyShipUpdates
        } else {
            Category::Other
        },
    );
}
fn distance_sq(a: [f32; 3], b: [f32; 3]) -> f32 {
    let x = a[0] - b[0];
    let y = a[1] - b[1];
    let z = a[2] - b[2];
    x * x + y * y + z * z
}
fn float_order(a: f32, b: f32) -> std::cmp::Ordering {
    a.partial_cmp(&b).unwrap_or_else(|| {
        if a.is_nan() {
            if b.is_nan() {
                std::cmp::Ordering::Equal
            } else {
                std::cmp::Ordering::Less
            }
        } else {
            std::cmp::Ordering::Greater
        }
    })
}
