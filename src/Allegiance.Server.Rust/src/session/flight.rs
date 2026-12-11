//! RS-H56 inbound flight authority. The caller owns the H43 world, H44
//! transit and H45 command slots; this module owns only connection receipts.
//! Native FedSrv/FedSrv.CPP:4851-4895,6385-6653,7264-7339,7811-7814.
//! C# validation/policy differences are classified in rs-h56-flight.csv.
mod commands;
mod npc;
mod pose;
pub mod production;
mod trap;
mod treasure;
pub use npc::NpcCommands;

use crate::sim::{dock, motion, orders, transit};
use crate::wire::{
    frame, messages_001_035 as a, messages_070_112 as b, messages_113_166 as c,
    messages_167_200 as d, schema::SchemaError,
};
use motion::{Controls, Orientation, Vector};
pub use trap::{Trap, TrapKind, TrapLimiter};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Outcome {
    Accepted,
    Ignored,
    NoShip,
    NotStarted,
    Boarded,
    NotFlying,
    Cookie,
    Replay,
    SameTick,
    OutOfDate,
    Invalid,
    Corrected,
    Malformed,
    Refused,
    Unsupported,
    RoutedToProduction,
}
impl Outcome {
    pub fn name(self) -> &'static str {
        match self {
            Self::Accepted => "accepted",
            Self::Ignored => "ignored",
            Self::NoShip => "no-ship",
            Self::NotStarted => "not-started",
            Self::Boarded => "boarded",
            Self::NotFlying => "not-flying",
            Self::Cookie => "cookie",
            Self::Replay => "replay",
            Self::SameTick => "same-tick",
            Self::OutOfDate => "out-of-date",
            Self::Invalid => "invalid",
            Self::Corrected => "corrected",
            Self::Malformed => "malformed",
            Self::Refused => "refused",
            Self::Unsupported => "unsupported",
            Self::RoutedToProduction => "routed to rules::production (RS-H49)",
        }
    }
}

/// Decoded production requests converge on the H49 routing point. The wire
/// ship IDs in swap/drop are deliberately ignored: the connection owns the actor.
#[derive(Clone, Debug)]
pub enum ProductionRequest<'a> {
    Buy(a::BuyLoadoutRequest<'a>),
    Swap(a::SwapPart),
    Drop(a::DropPart),
}

#[derive(Clone, Copy, Debug)]
pub struct ViewTarget {
    pub position: Vector,
    pub sector: i16,
    pub seen: bool,
}

/// Synchronous owner callbacks. Required methods have no silent success
/// defaults: integration must supply the existing owner at this boundary.
/// send receives a complete CRC-framed packet borrowed only for the call.
pub trait Site: dock::Site + transit::Site {
    fn send(&mut self, peer: u32, packet: &[u8]);
    fn receipt(&mut self, _peer: u32, _fmid: u16, _outcome: Outcome) {}
    fn trap(&mut self, _peer: u32, _ship: i16, _trap: Trap) {}
    fn malformed(&mut self, _peer: u32, _fmid: u16, _error: &SchemaError) {}
    fn bad_packet(&mut self, peer: u32, error: &frame::FrameError);
    /// Bind the authenticated entity to the existing H49 owner. Refresh its live
    /// wallet/loadout/side/station snapshot before returning. Flight calls the
    /// public rules and delivers their packets; this hook never applies a rule.
    fn route_to_production(
        &mut self,
        peer: u32,
        ship: u64,
        request: ProductionRequest<'_>,
    ) -> &mut crate::rules::production::Production;
    /// Observation only, like `receipt`; no protocol bytes originate here.
    fn production_outcome(&mut self, _ship: u64, _outcome: production::Result) {}
    fn view_target(
        &self,
        world: &dock::World,
        viewer: u64,
        kind: i16,
        id: i16,
    ) -> Option<ViewTarget>;
    fn sector_exists(&self, sector: i16) -> bool;
    fn fire_missile(&mut self, world: &mut dock::World, ship: u64, lock: f32) -> bool;
    fn fire_expendable(&mut self, world: &mut dock::World, ship: u64, equipment: i16) -> bool;
    fn take_treasure_offer(&mut self, ship: u64) -> Option<(i16, i16)>;
    fn part_type(&self, id: i16) -> Option<&crate::data::core_parts::Part>;
    fn launcher_treasure_ack(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        part: i16,
        amount: i16,
        mount: u8,
        now: f64,
    ) -> bool;
    fn decline_treasure(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        part: i16,
        amount: i16,
        now: f64,
    ) -> bool;
    fn inventory_changed(&mut self, world: &mut dock::World, ship: u64);
    fn suicide(&mut self, world: &mut dock::World, ship: u64) -> bool;
    fn build_order(
        &mut self,
        world: &mut dock::World,
        sender: u64,
        target: u64,
        request: b::OrderChange,
    ) -> bool;
    fn nearest_npc_station(
        &self,
        world: &dock::World,
        ship: u64,
        capability: i16,
    ) -> Option<orders::slots::Reference>;
    fn launch_npc(&mut self, world: &mut dock::World, ship: u64, now: f64);
    fn npc_state_changed(&mut self, world: &mut dock::World, ship: u64, state: NpcCommands);
    fn voice_event(&mut self, ship: u64);
    fn pickup_target(&mut self, world: &mut dock::World, target: u64, sender: u64);
    fn command_target(
        &self,
        world: &dock::World,
        mission: Option<u64>,
        kind: i16,
        id: i16,
    ) -> Option<orders::slots::Reference>;
    fn command_changed(&mut self, _ship: u64, _slot: usize, _command: orders::Command) {}
    fn charge_relay(&mut self, peer: u32) -> bool;
    fn refresh_status(&mut self, world: &dock::World, ship: u64);
    fn promoted(&mut self, world: &dock::World, parent: u64, child: u64);
    fn buoy_consumer(&mut self, target: orders::slots::Reference, add: bool);
}

#[derive(Clone, Copy, Debug)]
pub struct PoseReceipt {
    pub cookie: u8,
    pub native_client: bool,
    pub has_client_time: bool,
    pub last_client_time: u32,
    pub last_pose_at: f64,
    pub has_anchor: bool,
    pub budget_at: f64,
    pub credit: f32,
    pub anchor: Vector,
    pub accepted: u64,
    pub rejected: u64,
}
impl Default for PoseReceipt {
    fn default() -> Self {
        Self {
            cookie: 0,
            native_client: false,
            has_client_time: false,
            last_client_time: 0,
            last_pose_at: f64::NEG_INFINITY,
            has_anchor: false,
            budget_at: 0.0,
            credit: 0.0,
            anchor: Vector::ZERO,
            accepted: 0,
            rejected: 0,
        }
    }
}
impl PoseReceipt {
    /// fsship.h:313-321; C# NextCookie keeps monotonic input time on a warp.
    pub fn next_cookie(&mut self, reposition: bool) -> u8 {
        if reposition {
            self.has_anchor = false;
            self.last_pose_at = f64::NEG_INFINITY;
        }
        self.cookie = self.cookie.wrapping_add(1);
        self.cookie
    }
}

/// Connection identity and wire identity are separate from H43's qualified
/// entity handle. Metadata is created/retired at the H53 seat boundary.
#[derive(Clone, Copy, Debug)]
pub struct TurretRelay {
    pub time: u32,
    pub controls: Controls,
    pub orientation: Orientation,
}

#[derive(Debug)]
pub struct Actor {
    pub ship: u64,
    pub wire_id: i16,
    pub peer: Option<u32>,
    pub ghost: bool,
    pub leader: bool,
    pub spectator_admin: bool,
    pub viewed_sector: Option<i16>,
    pub wing: i16,
    pub pose: PoseReceipt,
    pub orders: orders::Slots,
    pub queued: orders::slots::PlayerQueue,
    pub trap_limiter: TrapLimiter,
    /// Ore/power projection supplied by their owners, never client fractions.
    pub ore_fraction: f32,
    pub turret_relay: Option<TurretRelay>,
    pub last_turret: Option<TurretRelay>,
    pub npc: NpcCommands,
}
impl Actor {
    pub fn new(ship: u64, wire_id: i16, peer: Option<u32>) -> Self {
        Self {
            ship,
            wire_id,
            peer,
            ghost: false,
            leader: false,
            spectator_admin: false,
            viewed_sector: None,
            wing: 0,
            pose: PoseReceipt::default(),
            orders: orders::Slots::default(),
            queued: orders::slots::PlayerQueue::default(),
            trap_limiter: TrapLimiter::default(),
            ore_fraction: 0.0,
            turret_relay: None,
            last_turret: None,
            npc: NpcCommands::default(),
        }
    }
}

#[derive(Debug, Default)]
pub struct FlightSession {
    pub actors: Vec<Actor>,
    peers: Vec<(u32, usize)>,
    pub now: f64,
    pub tick: u32,
    pub now_ms: i64,
    pub paused: bool,
    pub local_training: bool,
    ping_queries: Vec<(u32, f64)>,
    reply_scratch: Vec<u8>,
}
impl FlightSession {
    pub fn with_capacity(capacity: usize) -> Self {
        Self {
            actors: Vec::with_capacity(capacity),
            peers: Vec::with_capacity(capacity),
            ping_queries: Vec::with_capacity(capacity),
            reply_scratch: Vec::with_capacity((capacity + 1) * 10 + 4),
            ..Self::default()
        }
    }
    pub fn register(&mut self, actor: Actor) {
        assert!(
            !self.actors.iter().any(|a| a.ship == actor.ship),
            "duplicate ship handle"
        );
        if let Some(peer) = actor.peer {
            let i = self
                .peers
                .binary_search_by_key(&peer, |p| p.0)
                .expect_err("duplicate peer");
            self.peers.insert(i, (peer, self.actors.len()));
        }
        self.actors.push(actor);
    }
    pub fn retire(&mut self, ship: u64) {
        if let Some(i) = self.actors.iter().position(|a| a.ship == ship) {
            if let Some(peer) = self.actors[i].peer {
                self.ping_queries.retain(|p| p.0 != peer);
            }
            self.actors.remove(i);
            self.peers.retain(|p| p.1 != i);
            for p in &mut self.peers {
                if p.1 > i {
                    p.1 -= 1;
                }
            }
        }
    }
    /// The authoritative SET_CLUSTER owner calls this for launch, warp,
    /// ripcord and respawn, including a same-sector teleport (P1029).
    pub fn authorized_reposition(&mut self, ship: u64) -> Option<u8> {
        self.actors
            .iter_mut()
            .find(|a| a.ship == ship)
            .map(|a| a.pose.next_cookie(true))
    }
    /// H62 consumes each accepted active relay once; inactivity cancels only
    /// the pending mark and retains the most recently reported client record.
    pub fn take_turret_relay(&mut self, peer: u32) -> Option<TurretRelay> {
        let i = self.peer_index(peer)?;
        self.actors[i].turret_relay.take()
    }
    pub fn peer_index(&self, peer: u32) -> Option<usize> {
        self.peers
            .binary_search_by_key(&peer, |p| p.0)
            .ok()
            .map(|i| self.peers[i].1)
    }
    pub fn actor(&self, peer: u32) -> Option<&Actor> {
        self.peer_index(peer).map(|i| &self.actors[i])
    }
    fn same_side(&self, w: &dock::World, from: u64, id: i16) -> Option<usize> {
        let s = w.ship(from)?;
        self.actors.iter().position(|a| {
            a.wire_id == id
                && w.ship(a.ship)
                    .is_some_and(|t| t.live && t.mission == s.mission && t.side == s.side)
        })
    }
    pub fn packet(
        &mut self,
        peer: u32,
        bytes: &[u8],
        world: &mut dock::World,
        transit: &mut transit::Transit,
        site: &mut impl Site,
    ) {
        let frame = match frame::Frame::unpack(bytes) {
            Ok(f) => f,
            Err(e) => {
                site.bad_packet(peer, &e);
                return;
            }
        };
        let mut scripted = false;
        let mut saved = (Controls::default(), 0);
        for bytes in frame.messages() {
            self.message_inner(peer, bytes, world, transit, site, &mut scripted, &mut saved);
        }
    }
    pub fn message(
        &mut self,
        peer: u32,
        bytes: &[u8],
        world: &mut dock::World,
        transit: &mut transit::Transit,
        site: &mut impl Site,
    ) -> Outcome {
        self.message_inner(
            peer,
            bytes,
            world,
            transit,
            site,
            &mut false,
            &mut (Controls::default(), 0),
        )
    }
    /// H69H composition accessor: retain H56's packet-local scripted controls
    /// while host-owned purchase handlers run between individual messages.
    /// This forwards to the unchanged dispatcher and exposes no rule decision.
    #[allow(clippy::too_many_arguments)]
    pub fn message_in_packet(
        &mut self,
        peer: u32,
        bytes: &[u8],
        world: &mut dock::World,
        transit: &mut transit::Transit,
        site: &mut impl Site,
        scripted: &mut bool,
        saved: &mut (Controls, i32),
    ) -> Outcome {
        self.message_inner(peer, bytes, world, transit, site, scripted, saved)
    }
    #[allow(clippy::too_many_arguments)]
    fn message_inner(
        &mut self,
        peer: u32,
        bytes: &[u8],
        world: &mut dock::World,
        transit: &mut transit::Transit,
        site: &mut impl Site,
        scripted: &mut bool,
        saved: &mut (Controls, i32),
    ) -> Outcome {
        let fmid = frame::Header::read(bytes).map_or(0, |h| h.fmid);
        if self.paused {
            return Outcome::Ignored;
        }
        let result = self.decode_dispatch(peer, fmid, bytes, world, transit, site, scripted, saved);
        let outcome = match result {
            Ok(r) => r,
            Err(e) => {
                site.malformed(peer, fmid, &e);
                Outcome::Malformed
            }
        };
        site.receipt(peer, fmid, outcome);
        outcome
    }
    #[allow(clippy::too_many_arguments)]
    fn decode_dispatch(
        &mut self,
        peer: u32,
        fmid: u16,
        bytes: &[u8],
        world: &mut dock::World,
        transit: &mut transit::Transit,
        site: &mut impl Site,
        scripted: &mut bool,
        saved: &mut (Controls, i32),
    ) -> Result<Outcome, SchemaError> {
        // Decode before authority gates, exactly ProcessInboundPacket's try/read.
        macro_rules! read {
            ($t:ty) => {
                <$t>::decode(bytes)?
            };
        }
        macro_rules! actor {
            () => {
                match self.peer_index(peer) {
                    Some(i) if world.ship(self.actors[i].ship).is_some() => i,
                    _ => return Ok(Outcome::NoShip),
                }
            };
        }
        Ok(match fmid {
            24 => {
                let u = read!(a::ShipUpdate);
                let i = actor!();
                self.ship_pose(i, u, world, transit, site, scripted, saved)
            }
            99 => {
                let u = read!(b::ActiveTurretUpdate);
                let i = actor!();
                self.turret_pose(i, u, world, site)
            }
            100 => {
                read!(b::InactiveTurretUpdate);
                let i = actor!();
                self.inactive_turret(i, world)
            }
            103 => {
                let u = read!(b::BoardShip);
                let i = actor!();
                self.board(i, u.sid_parent, world, site)
            }
            190 => {
                let u = read!(d::PromoteRequest);
                let i = actor!();
                self.promote(i, u.mount_id_promoted, world, site)
            }
            104 => {
                let u = read!(b::ViewClusterRequest);
                let i = actor!();
                self.view(i, u, world, site)
            }
            129 => {
                let u = read!(c::Reload<'_>);
                let i = actor!();
                self.reload(i, u, world, site)?
            }
            93 => {
                let u = read!(b::OrderChange);
                let i = actor!();
                self.order(i, u, world, site)
            }
            106 => {
                let u = read!(b::SetWingId);
                let i = actor!();
                self.wing(i, u, world, site)?
            }
            184 => {
                let u = read!(d::RipcordRequest);
                let i = actor!();
                let id = self.actors[i].ship;
                if transit.request(
                    world,
                    id,
                    if u.sid_ripcord == -1 {
                        None
                    } else {
                        Some(u.sid_ripcord)
                    },
                    site,
                ) {
                    Outcome::Accepted
                } else {
                    Outcome::Refused
                }
            }
            70 => {
                let u = read!(b::FireMissile<'_>);
                let i = actor!();
                self.fire(i, Some(u.body.lock), 0, world, site)
            }
            82 => {
                let u = read!(b::FireExpendableRequest);
                let i = actor!();
                self.fire(i, None, u.et(), world, site)
            }
            163 => {
                let u = read!(c::TreasureAck);
                let i = actor!();
                self.treasure(i, u.mount_id, world, site)
            }
            80 => {
                read!(b::Suicide);
                let i = actor!();
                self.suicide(i, world, site)
            }
            195 => {
                read!(d::ReqPingData);
                self.ping_data(peer, world, site)
            }
            4 => {
                let u = read!(a::BuyLoadoutRequest<'_>);
                let i = actor!();
                self.route_to_rules_production(
                    peer,
                    self.actors[i].ship,
                    ProductionRequest::Buy(u),
                    world,
                    site,
                )
            }
            34 => {
                let u = read!(a::SwapPart);
                let i = actor!();
                self.route_to_rules_production(
                    peer,
                    self.actors[i].ship,
                    ProductionRequest::Swap(u),
                    world,
                    site,
                )
            }
            33 => {
                let u = read!(a::DropPart);
                let i = actor!();
                self.route_to_rules_production(
                    peer,
                    self.actors[i].ship,
                    ProductionRequest::Drop(u),
                    world,
                    site,
                )
            }
            _ => {
                if let Some(i) = self.peer_index(peer) {
                    self.trap(i, Trap::unknown(), site);
                }
                Outcome::Unsupported
            }
        })
    }
    fn send(&self, peer: u32, msg: &[u8], site: &mut impl Site) {
        let mut packet = [0u8; 128];
        let n = frame::pack_into(&[msg], &mut packet).expect("bounded flight reply");
        site.send(peer, &packet[..n]);
    }
    fn trap(&mut self, i: usize, trap: Trap, site: &mut impl Site) {
        if self.actors[i].trap_limiter.acquire(self.now_ms) {
            site.trap(self.actors[i].peer.unwrap(), self.actors[i].wire_id, trap);
        }
    }
}

fn controls(
    yaw: crate::wire::compact::ControlAxis,
    pitch: crate::wire::compact::ControlAxis,
    roll: crate::wire::compact::ControlAxis,
    throttle: crate::wire::compact::ControlAxis,
) -> Controls {
    Controls {
        axes: [yaw.axis(), pitch.axis(), roll.axis()],
        throttle: throttle.axis(),
    }
}
fn orientation(q: crate::wire::compact::OrientationQ) -> Orientation {
    Orientation(std::array::from_fn(|i| {
        std::array::from_fn(|j| q.basis()[i * 3 + j])
    }))
}
fn finite(v: Vector) -> bool {
    v.0.iter().all(|x| x.is_finite())
}
// MathF.Min/Max propagate NaN and retain C# signed-zero preference.
fn min(a: f32, b: f32) -> f32 {
    if a.is_nan() || a < b || a == b && a.is_sign_negative() {
        a
    } else {
        b
    }
}
fn max(a: f32, b: f32) -> f32 {
    if a.is_nan() || a > b || a == b && !a.is_sign_negative() {
        a
    } else {
        b
    }
}
