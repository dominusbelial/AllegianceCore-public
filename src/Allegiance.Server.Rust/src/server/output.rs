//! H61/H62/H63 process adapters. Scalar views are rebuilt from the current
//! seat registry at the phase boundary; histories stay with the fixed owners.
//! C# Server.Broadcast.cs:146,405-550, Server.NativeBroadcastOrder.cs:41-96;
//! native FedSrv/FedSrv.CPP:4237-4254. This module never fabricates a packet.
use super::bootstrap::{Settings, flag, number};
use crate::{
    broadcast::{
        events::{self, Events, Offers, Phase, PoseStage, Schedule, ShipStates, Step},
        export, pose,
        publisher::Category,
    },
    session::join::engine::{Config, Snapshot},
    visibility::state::SideVisibility,
    wire::{
        compact::{Fractions, Percent},
        export::{AsteroidRecord, StationRecord, WarpRecord},
    },
};

pub struct Output {
    pub world: events::World,
    exports: export::World,
    sweeper: export::ExportSweeper,
    events: Events,
    states: ShipStates,
    poses: PoseStage,
    schedule: Schedule,
    stage: i32,
    cookie: u32,
    cluster: Vec<u8>,
    // Identity and insertion order survive a parked seat. Recycled wire IDs
    // receive a new generation; a replacement socket only resets its latches.
    identities: Vec<(i16, u64)>,
    generation: u64,
    joined: Vec<u32>,
    acknowledged: Vec<(u32, Vec<u8>)>,
    resuming: Vec<u32>,
    rotation_join: bool,
}
struct ExportSink<'a>(&'a mut dyn Offers);
impl export::Offers for ExportSink<'_> {
    fn offer(&mut self, peer: u32, bytes: &[u8], _: Category) {
        self.0.offer(peer, bytes, 0, true);
    }
}
struct MineSink<'a> {
    events: &'a mut Events,
    world: &'a events::World,
    now: f64,
    out: &'a mut dyn Offers,
}
impl export::Offers for MineSink<'_> {
    fn offer(&mut self, peer: u32, bytes: &[u8], _: Category) {
        if let Ok(mine) = crate::wire::export::MineExport::decode(&bytes[..bytes.len() - 4])
            && let Some(source) = self
                .world
                .ships
                .iter()
                .position(|s| s.view.pose.id == mine.payload.launcher_id)
        {
            self.events
                .ensure_source_pose(self.world, peer, source, self.now, self.out);
        }
        self.out.offer(peer, bytes, 0, true);
    }
}
fn visibility(seen: [bool; 6]) -> SideVisibility {
    let mut vis = SideVisibility::new(true);
    for (side, seen) in seen.into_iter().enumerate() {
        vis.set_side_visibility(side as i16, seen);
    }
    vis
}
fn mask(seen: [bool; 6]) -> u64 {
    seen.into_iter()
        .enumerate()
        .fold(0, |mask, (side, seen)| mask | (u64::from(seen) << side))
}
impl Output {
    pub fn new(settings: &Settings, config: &Config) -> Result<Self, super::StartupError> {
        let v = &settings.values;
        let gate = settings
            .effective
            .get("broadcast.shipStatusChangeGate")
            .and_then(|v| v.as_bool())
            .unwrap_or(true);
        let cookie = config.missions.first().map_or(1, |m| m.cookie);
        let mut world = events::World {
            missions: vec![cookie],
            ..Default::default()
        };
        let mut exports = export::World {
            sides: config.world.sides.iter().map(|s| s.id).collect(),
            ..Default::default()
        };
        for sector in &config.world.sectors {
            world.sectors.push((cookie, sector.id));
            for station in &sector.stations {
                let data = StationRecord::decode(&station.payload)
                    .map_err(|e| super::StartupError(e.to_string()))?;
                world.stations.push(events::Station {
                    id: station.station_id,
                    mission: cookie,
                    sector: station.cluster_id,
                    side: station.side_id,
                    seen: mask(station.seen),
                    hull: Percent::from_raw(data.bp_hull).fraction(),
                    shield: Percent::from_raw(data.bp_shield).fraction(),
                    dead: data.bp_hull == 0,
                });
                exports.stations.push(export::Station {
                    data,
                    vis: visibility(station.seen),
                    stale_rock_sides: Vec::new(),
                    consumed_asteroid: None,
                });
            }
            for asteroid in &sector.asteroids {
                let data = AsteroidRecord::decode(&asteroid.payload)
                    .map_err(|e| super::StartupError(e.to_string()))?;
                world.asteroids.push(events::Asteroid {
                    id: asteroid.asteroid_id,
                    mission: cookie,
                    seen: mask(asteroid.seen),
                    ore: data.ore,
                    fraction: Percent::from_raw(data.fraction).fraction(),
                });
                exports.asteroids.push(export::Asteroid {
                    data,
                    vis: visibility(asteroid.seen),
                    building_effect: None,
                });
            }
            for warp in &sector.warps {
                exports.warps.push(export::Warp {
                    data: WarpRecord::decode(&warp.payload)
                        .map_err(|e| super::StartupError(e.to_string()))?,
                    vis: visibility(warp.seen),
                });
            }
        }
        let mut schedule = Schedule::default();
        schedule.native = settings
            .effective
            .get("sim.nativeBroadcastOrder")
            .and_then(|v| v.as_bool())
            .unwrap_or(false);
        Ok(Self {
            world,
            exports,
            sweeper: export::ExportSweeper::new(export::Config {
                status_change_gate: gate,
                ..Default::default()
            }),
            events: Events::new(events::Config {
                batch: settings
                    .effective
                    .get("broadcast.gunfireBatch")
                    .and_then(|v| v.as_bool())
                    .unwrap_or(true),
                cull: settings
                    .effective
                    .get("broadcast.fireAudienceCull")
                    .and_then(|v| v.as_bool())
                    .unwrap_or(false),
            }),
            states: ShipStates::new(gate),
            poses: PoseStage::new(
                pose::Config {
                    native: settings.effective["broadcast.shipUpdateModel"]
                        .as_str()
                        .unwrap_or("native")
                        == "native",
                    tick_hz: settings.updates_per_second as i32,
                    tiers: settings
                        .effective
                        .get("broadcast.interestTiers")
                        .and_then(|v| v.as_bool())
                        .unwrap_or(false),
                    tier1_hz: number(v, "broadcast.tier1Hz", 5.),
                    tier2_hz: number(v, "broadcast.tier2Hz", 2.),
                    engagement: number(v, "broadcast.engagementRange", 1500.) as f32,
                    mid_distance: number(v, "broadcast.midDistanceRange", 6000.) as f32,
                    promotion_epsilon: number(v, "broadcast.promotionEpsilon", 200.) as f32,
                    min_hz: number(v, "broadcast.minUpdateHz", 2.),
                    reuse_buffers: flag(v, "broadcast.reuseBuffers", true),
                    ..Default::default()
                },
                128,
                64,
            )
            .map_err(|s| super::StartupError(s.into()))?,
            schedule,
            stage: config.missions.first().map_or(0, |m| m.stage),
            cookie,
            cluster: config.world.cluster_info.clone(),
            identities: Vec::new(),
            generation: 0,
            joined: Vec::new(),
            acknowledged: Vec::new(),
            resuming: Vec::new(),
            rotation_join: false,
        })
    }
    fn identity(&mut self, ship: i16) -> u64 {
        if let Some((_, id)) = self.identities.iter().find(|(id, _)| *id == ship) {
            return *id;
        }
        self.generation += 1;
        self.identities.push((ship, self.generation));
        self.generation
    }
    /// Current session data, including parked models but excluding their dead
    /// physical routes. Native keeps a link-dead ship until H57 retires it.
    pub fn refresh(
        &mut self,
        config: &Config,
        snapshot: &Snapshot,
        connected: impl Fn(u32) -> bool,
    ) {
        self.stage = snapshot.stage;
        self.identities.retain(|(id, _)| {
            config.world.npcs.iter().any(|n| n.id == *id)
                || snapshot.seats.iter().any(|s| s.ship_id == *id)
        });
        self.world.ships.clear();
        self.world.peers.clear();
        for npc in &config.world.npcs {
            let identity = self.identity(npc.id);
            let mut ship = events::Ship::new(npc.id, identity);
            ship.view.mission = self.cookie;
            ship.view.npc = true;
            ship.view.side = Some(npc.side_id);
            ship.view.sector = npc.sector_id;
            ship.hull_id = npc.hull_id;
            ship.station_id = (npc.station_id >= 0).then_some(npc.station_id);
            ship.view.docked = ship.station_id.is_some();
            self.world.ships.push(ship);
        }
        for seat in &snapshot.seats {
            let identity = self.identity(seat.ship_id);
            let mut ship = events::Ship::new(seat.ship_id, identity);
            ship.view.mission = self.cookie;
            ship.view.side = Some(seat.side_id);
            ship.view.sector = seat.sector_id;
            ship.view.pose.position = seat.position_bits.map(f32::from_bits);
            ship.hull_id = seat.hull_id;
            ship.station_id = (seat.station_id >= 0).then_some(seat.station_id);
            ship.view.docked = ship.station_id.is_some();
            ship.name = [0; 25];
            for (out, ch) in ship.name[..24].iter_mut().zip(seat.name.chars()) {
                *out = u8::try_from(ch as u32).unwrap_or(b'?');
            }
            if let Some(body) = config
                .world
                .fresh_update(seat.side_id, seat.hull_id)
                .filter(|b| b.len() == 47)
            {
                let [hull, shield, ammo, fuel, energy, ore] =
                    Fractions::read(&body, 40).fractions();
                ship.view.pose.hull = hull;
                ship.view.pose.shield = shield;
                ship.view.pose.ammo = ammo;
                ship.view.pose.fuel = fuel;
                ship.view.pose.energy = energy;
                ship.view.pose.ore = ore;
            }
            let index = self.world.ships.len();
            self.world.ships.push(ship);
            if connected(seat.peer) {
                self.world.peers.push(events::Peer {
                    id: seat.peer,
                    ship: index,
                    sector: seat.sector_id,
                    roster_sector: seat.sector_id,
                    admin: false,
                });
            }
        }
        self.exports.tick = 0;
        self.exports.stage_started = matches!(self.stage, 1 | 2);
        self.exports.ships.clear();
        self.exports.models.clear();
        self.exports.peers.clear();
        for (index, ship) in self.world.ships.iter().enumerate() {
            let sector = ship.view.sector as usize;
            let mut view =
                export::Ship::new(ship.view.pose.id, ship.view.side, sector, ship.hull_id);
            view.station_id = ship.station_id;
            view.npc = ship.view.npc;
            self.exports.ships.push(view);
            self.exports.models.push(export::ModelRef::Ship(index));
        }
        for peer in &self.world.peers {
            let ship = &self.world.ships[peer.ship];
            self.exports.peers.push(export::Peer {
                conn: peer.id,
                ship: peer.ship,
                side: ship.view.side,
                sector: self.exports.ships[peer.ship].sector,
                name: ship.name,
            });
        }
    }
    /// C# SendSideWorldSnapshot stamps the cluster refresh and the join burst
    /// commits its status deliveries (Server.Lobby.cs:5491; ShipStatusGate.cs:
    /// 407-472). Acknowledge those exact initial bytes at the H63 sink while
    /// letting its fixed history owner observe the first complete projection.
    pub fn acknowledge(&mut self, peer: u32, message: &[u8]) {
        if message.len() < 4 {
            return;
        }
        match u16::from_le_bytes([message[2], message[3]]) {
            200 => {
                if !self.joined.contains(&peer) {
                    self.joined.push(peer);
                }
                self.acknowledged.push((peer, message.to_vec()));
            }
            90 if !self.rotation_join => self.acknowledged.push((peer, message.to_vec())),
            _ => {}
        }
    }
    /// Rotation skips the ordinary join's status-history commit/dump.
    /// C# Server.Lobby.cs:5410-5419; fresh histories send on the first pass.
    pub fn rotation_join(&mut self) {
        self.rotation_join = true;
    }
    fn prime_discovery(&mut self) {
        if self.joined.is_empty() {
            return;
        }
        // H53 already delivered this side-visible snapshot. Only the joining
        // recipients acquire these H61 latches; existing recipients keep theirs.
        let mut world = self.exports.clone();
        world.peers.retain(|p| self.joined.contains(&p.conn));
        self.sweeper
            .sweep_discovery_exports(&world, &mut Discard)
            .expect("join statics");
        for &peer in &self.joined {
            if let Some(p) = world.peers.iter().find(|p| p.conn == peer).copied() {
                if let Some(side) = p.side {
                    if !self.resuming.contains(&peer) {
                        self.events.dirty_side(side);
                    }
                    let visible = world
                        .stations
                        .iter()
                        .enumerate()
                        .filter_map(|(i, s)| s.vis.seen_by_side(side).then_some(i))
                        .collect::<Vec<_>>();
                    self.sweeper
                        .sweep_station_identities(&mut world, side, &[peer], &visible, &mut Discard)
                        .expect("join stations");
                }
                if !self.rotation_join {
                    self.sweeper
                        .send_status_dump_to_joiner(&world, peer, p.ship, &mut Discard)
                        .expect("join status");
                }
            }
        }
        self.joined.clear();
        self.resuming.clear();
        self.rotation_join = false;
    }
    pub fn teammate_exported(&self, peer: u32, identity: u64) -> bool {
        self.states.teammate_exported(peer, identity)
    }
    fn retire_subject(&mut self, peer: u32) {
        // C# Lifecycle.cs:2470 frees both recipient and departed-subject keys.
        // Native fsmission.cpp:4303-4323 requires a fresh known-ship copy.
        if let Some(p) = self.world.peers.iter().find(|p| p.id == peer) {
            self.states
                .retire_ship(self.world.ships[p.ship].view.identity);
        }
    }
    /// C# parks the whole LiveShip, including LastBroadcast; the new physical
    /// connection replays discovery but does not create a new first own pose
    /// or a TryJoinSide object-sync dirty edge (ReconnectGrace.cs:304-350).
    pub fn park_peer(&mut self, peer: u32) {
        self.retire_subject(peer);
        self.acknowledged.retain(|(p, _)| *p != peer);
        self.states.retire_peer(peer);
        self.sweeper.on_peer_removed(peer);
    }
    pub fn resume_peer(&mut self, peer: u32) {
        if !self.resuming.contains(&peer) {
            self.resuming.push(peer);
        }
    }
    pub fn retire_peer(&mut self, peer: u32) {
        self.retire_subject(peer);
        self.acknowledged.retain(|(p, _)| *p != peer);
        self.states.retire_peer(peer);
        self.poses.projector_mut().retire_peer(peer);
        self.sweeper.on_peer_removed(peer);
    }
    fn prefix(&mut self, tick: u32, now: f64, phase: Phase, out: &mut dyn Offers) {
        if !self.schedule.includes(1, phase) {
            return;
        }
        self.exports.tick = tick as i64;
        self.prime_discovery();
        self.events.prune(&self.world);
        self.sweeper
            .sweep_ship_exports(&self.exports, &mut ExportSink(out))
            .expect("validated exports");
        if phase == Phase::After {
            self.sweeper
                .sweep_mine_exports(
                    &self.exports,
                    &mut MineSink {
                        events: &mut self.events,
                        world: &self.world,
                        now,
                        out,
                    },
                )
                .expect("validated mine exports");
            self.sweeper
                .sweep_discovery_exports(&self.exports, &mut ExportSink(out))
                .expect("validated discovery");
        }
        self.sweeper
            .sweep_ship_statuses(&self.exports, &mut ExportSink(out))
            .expect("validated statuses");
        let in_flight = matches!(self.stage, 1 | 2);
        self.states
            .cross_side_legacy(&self.world, tick, |_| true, |_| in_flight, out);
        self.states.scan(&self.world, |_| true);
        self.poses
            .capture(&self.world, tick, now, now, |_| true)
            .expect("valid frozen poses");
        let cluster = &self.cluster;
        let mut join_status = Acknowledged {
            known: &mut self.acknowledged,
            out,
            pose: None,
            world: &self.world,
        };
        self.states.project(
            &self.world,
            &self.poses,
            tick,
            |_| true,
            |_| in_flight,
            |_| (!cluster.is_empty()).then_some(cluster.as_slice()),
            &mut join_status,
        );
        join_status.flush_pose();
        self.acknowledged.clear();
    }
    /// H69F supplies committed live values to the fixed projection owners.
    pub fn refresh_live(
        &mut self,
        live: &super::live::LiveWorld,
        session: &super::live::session::Session,
        tick: u32,
        now: f64,
    ) {
        super::live::projection::refresh(
            live,
            &mut self.world,
            &mut self.exports,
            tick,
            now,
            Some(session),
        );
    }
    /// C# ShipStatusGate.cs:136-185: the joiner's own-side copy includes
    /// detection and boarded state; native fsship.cpp:237-335, FedSrv.CPP:2454.
    fn current_resume_status(&self, peer: u32, message: &mut [u8]) {
        use crate::wire::messages_070_112::ShipStatus;
        let Ok(mut status) = ShipStatus::decode(message) else {
            return;
        };
        let Some(viewer) = self.exports.peers.iter().find(|p| p.conn == peer) else {
            return;
        };
        let Some((index, ship)) = self
            .exports
            .ships
            .iter()
            .enumerate()
            .find(|(_, s)| s.id == status.ship_id)
        else {
            return;
        };
        if ship.side != viewer.side {
            return;
        }
        status.bitfield = (status.bitfield & !128)
            | if self.world.ships[index].detected {
                128
            } else {
                0
            };
        if self.exports.peer_of_ship(index).is_some()
            && let Some(parent) = ship.parent_id
        {
            status.hull_id = -1;
            status.parent_id = parent;
            status.bitfield = (status.bitfield & !63) | u8::from(ship.turret);
        }
        status.state_time = 0;
        status.encode(message).expect("canonical retained status");
    }
    /// Complete only the newly built retained replay list. H53 supplies the
    /// native burst order; H61 supplies the full current known-ship dump.
    /// C# ShipStatusGate.cs:407-472; native fsmission.cpp:4303-4323.
    pub fn resume_status_dump(
        &mut self,
        peer: u32,
        mut replay: Vec<crate::session::join::Packet>,
    ) -> Vec<crate::session::join::Packet> {
        use crate::{
            session::join::{Packet, burst},
            wire::{frame, messages_070_112::ShipStatus},
        };
        let Some(recipient) = self.exports.peers.iter().find(|p| p.conn == peer).copied() else {
            return replay;
        };
        let own = self.exports.ships[recipient.ship].id;
        let mut world = self.exports.clone();
        // C# permits the join dump in every phase except Over. This clone is
        // a one-shot join view, not the periodic sweep's Started gate.
        world.stage_started = self.stage != burst::STAGE_OVER;
        let mut dump = Emissions::default();
        self.sweeper
            .send_status_dump_to_joiner(&world, peer, recipient.ship, &mut ExportSink(&mut dump))
            .expect("retained status dump");
        // Replace H53's limited NPC dump in this fresh list only. Nothing in
        // the process's queued output is inspected or changed.
        for packet in replay.iter_mut().filter(|p| p.recipient == peer) {
            packet
                .messages
                .retain(|m| !ShipStatus::decode(m).is_ok_and(|s| s.ship_id != own));
            for message in &mut packet.messages {
                self.current_resume_status(peer, message);
            }
        }
        replay.retain(|p| !p.messages.is_empty());
        if let Some(index) = replay.iter().position(|p| {
            p.recipient == peer
                && p.messages
                    .iter()
                    .any(|m| ShipStatus::decode(m).is_ok_and(|s| s.ship_id == own))
        }) {
            let packets = dump.0.into_iter().map(|p| {
                let packet = frame::Frame::unpack(&p.bytes).expect("H61 status packet");
                let mut messages: Vec<_> = packet.messages().map(<[u8]>::to_vec).collect();
                for message in &mut messages {
                    self.current_resume_status(peer, message);
                }
                Packet::new(p.peer, messages)
            });
            replay.splice(index + 1..index + 1, packets);
        }
        replay
    }
    pub fn live_effects(
        &mut self,
        live: &super::live::LiveWorld,
        tick: u32,
        now: f64,
        out: &mut dyn Offers,
    ) {
        self.events.begin(&self.world, tick);
        for effect in &live.state.effects {
            match effect {
                super::live::Effect::HostPacket { index } => {
                    if let Some((peer, bytes)) =
                        live.state.host.as_ref().and_then(|h| h.packets.get(*index))
                    {
                        self.events.send(*peer, bytes, 0, true, out);
                    }
                }
                super::live::Effect::VictimDamaged {
                    attacker,
                    victim,
                    amount,
                } => {
                    if let (Some(a), Some(v)) = (
                        live.state.wire_for_identity(*attacker),
                        live.state.wire_for_identity(*victim),
                    ) {
                        self.events.victim_damage(&self.world, v, a, *amount, out);
                    }
                }
                super::live::Effect::HullHit {
                    source,
                    impact,
                    normal,
                    radius,
                    absorbed,
                } => {
                    if let (Some(index), Some(target)) = (
                        source.and_then(|id| {
                            self.world.ships.iter().position(|s| s.view.identity == id)
                        }),
                        live.state.wire_for_identity(impact.target),
                    ) {
                        self.events.hit(
                            &self.world,
                            events::Hit {
                                source: events::Source::Ship(index),
                                mission: live.state.key.cookie,
                                target,
                                sector: self.world.ships[index].view.sector,
                                source_id: self.world.ships[index].view.pose.id,
                                shield: *absorbed,
                                radius: *radius,
                                position: impact.position1.0,
                                normal: normal.0,
                            },
                            now,
                            out,
                        );
                    }
                }
                _ => {}
            }
            if let super::live::Effect::Shot { ship, shot, .. } = effect
                && let Some(index) = self
                    .world
                    .ships
                    .iter()
                    .position(|s| s.view.identity == *ship)
            {
                self.events.shot(
                    &self.world,
                    events::Shot {
                        source: events::Source::Ship(index),
                        mission: live.state.key.cookie,
                        sector: self.world.ships[index].view.sector,
                        type_id: shot.projectile.id,
                        position: shot.position.0,
                        forward: shot.forward.0,
                        velocity: shot.velocity.0,
                        lifespan: shot.lifespan,
                        type_lifespan: shot.projectile.lifespan,
                    },
                    now,
                    out,
                );
            }
        }
    }
    pub fn before(&mut self, tick: u32, now: f64, out: &mut dyn Offers) {
        self.events.begin(&self.world, tick);
        let mut schedule = std::mem::take(&mut self.schedule);
        schedule.before(&[(1, self.stage == 2)], |step, _, _| {
            if step == Step::Exports {
                self.prefix(tick, now, Phase::Before, out);
            }
            if step == Step::RankedPoses {
                self.poses.ranked(out);
            }
        });
        self.schedule = schedule;
    }
    pub fn finish_combat(&mut self, out: &mut dyn Offers) {
        self.events.complete_gunfire(out);
    }
    pub fn after(&mut self, tick: u32, now: f64, out: &mut dyn Offers) {
        self.events.complete_gunfire(out);
        self.events.set_tick(tick);
        self.prefix(tick, now, Phase::After, out);
        self.exports.tick = tick as i64;
        if !self.schedule.includes(1, Phase::After) {
            self.sweeper
                .sweep_mine_exports(
                    &self.exports,
                    &mut MineSink {
                        events: &mut self.events,
                        world: &self.world,
                        now,
                        out,
                    },
                )
                .expect("validated mine exports");
            self.sweeper
                .sweep_discovery_exports(&self.exports, &mut ExportSink(out))
                .expect("validated discovery");
        }
        let exports = &mut self.exports;
        let sweeper = &mut self.sweeper;
        self.events
            .stations(&self.world, out, |side, peers, stations, out| {
                sweeper
                    .sweep_station_identities(exports, side, peers, stations, &mut ExportSink(out))
                    .expect("validated stations");
            });
        self.events.asteroids(&self.world, out);
        self.events.probes(&self.world, out);
        if self.schedule.includes(1, Phase::After) {
            self.poses.ranked(out);
        }
        self.events.threats(&self.world, out);
        self.events.warnings(&self.world, out);
        self.events.locks(&self.world, |_| now, out);
        self.events.missiles(&self.world, now, out);
        self.events.mining(&self.world, out);
        self.events.cloak(&self.world, out);
        self.events.track(&self.world, out);
    }
}

/// One ordered publication queue spans the pre-update and post-update planes.
/// Packet boundaries, coalesce keys and reliability are preserved through H60.
#[derive(Default)]
pub struct Emissions(pub Vec<Emission>);
impl Emissions {
    /// The process keeps native's per-frame own status before own pose even
    /// after undock/reposition (FedSrv.CPP:3691-3719,4187). H63's standalone
    /// projector retains the C# producer API (Broadcast.cs:881,903-912).
    /// Only an adjacent pair for the same recipient/own ship can move.
    pub fn native_own_status_order(&mut self) {
        for i in 1..self.0.len() {
            let (pose, status) = (&self.0[i - 1], &self.0[i]);
            if pose.peer == status.peer
                && pose.key == pose::OWN_KEY
                && pose.bytes.len() == 60
                && status.bytes.len() == 28
                && pose.bytes.get(2..4) == Some(&78u16.to_le_bytes())
                && status.bytes.get(2..4) == Some(&90u16.to_le_bytes())
                && pose.bytes.get(6..8) == status.bytes.get(4..6)
            {
                self.0.swap(i - 1, i);
            }
        }
    }
}
pub struct Emission {
    pub peer: u32,
    pub bytes: Vec<u8>,
    pub key: i32,
    pub guaranteed: bool,
}
impl Offers for Emissions {
    fn offer(&mut self, peer: u32, bytes: &[u8], key: i32, guaranteed: bool) {
        self.0.push(Emission {
            peer,
            bytes: bytes.to_vec(),
            key,
            guaranteed,
        });
    }
}

struct Discard;
impl export::Offers for Discard {
    fn offer(&mut self, _: u32, _: &[u8], _: Category) {}
}
struct Acknowledged<'a> {
    known: &'a mut Vec<(u32, Vec<u8>)>,
    out: &'a mut dyn Offers,
    pose: Option<(u32, Vec<u8>, i32, bool)>,
    world: &'a events::World,
}
impl Acknowledged<'_> {
    fn flush_pose(&mut self) {
        if let Some((peer, bytes, key, guaranteed)) = self.pose.take() {
            self.out.offer(peer, &bytes, key, guaranteed);
        }
    }
}
impl Offers for Acknowledged<'_> {
    fn offer(&mut self, peer: u32, bytes: &[u8], key: i32, guaranteed: bool) {
        if let Ok(frame) = crate::wire::frame::Frame::unpack(bytes) {
            let mut messages = frame.messages();
            if let Some(message) = messages.next()
                && messages.next().is_none()
            {
                // The join status and the first change-gate status are both
                // sent (Server.Lobby.cs:5403-5408; Broadcast.cs:903-912).
                // Keep native's status-before-pose order at this adapter,
                // without changing H63's standalone projection contract.
                // Native FedSrv.CPP:3691-3719,4187.
                if key == pose::OWN_KEY
                    && self.known.iter().any(|(p, known)| {
                        *p == peer
                            && known.get(2..4) == Some(&90u16.to_le_bytes())
                            && known.get(4..6) == message.get(6..8)
                    })
                {
                    self.flush_pose();
                    self.pose = Some((peer, bytes.to_vec(), key, guaranteed));
                    return;
                }
                let matching = self.known.iter().position(|(p, known)| {
                    if *p != peer || known.len() != message.len() {
                        return false;
                    }
                    if known.get(2..4) == Some(&90u16.to_le_bytes()) {
                        // StateTime is the presentation timestamp; status content
                        // is the native fields before it (fsship.cpp:237-291).
                        known[..20] == message[..20]
                    } else {
                        known == message
                    }
                });
                if let Some(index) = matching {
                    self.known.remove(index);
                    if message.get(2..4) == Some(&90u16.to_le_bytes())
                        && self.world.peers.iter().any(|p| {
                            p.id == peer
                                && message.get(4..6)
                                    == Some(
                                        self.world.ships[p.ship]
                                            .view
                                            .pose
                                            .id
                                            .to_le_bytes()
                                            .as_slice(),
                                    )
                        })
                    {
                        self.out.offer(peer, bytes, key, guaranteed);
                        self.flush_pose();
                    }
                    return;
                }
            }
        }
        self.flush_pose();
        self.out.offer(peer, bytes, key, guaranteed);
    }
}
