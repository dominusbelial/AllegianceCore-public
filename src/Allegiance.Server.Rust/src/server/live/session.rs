//! H53/H57 seats reach H56's flight validator and the canonical H43 equipment.
//! C# Server.Dispatch.cs:420-537, Server.Lobby.cs:4970-5108,
//! Server.ReconnectGrace.cs:421-449; native FedSrv.CPP:4851-4864.
//! Purchases and TREASURE_ACK share the same authenticated identity. H56 owns
//! flight/treasure validation; H49 owns loadout selection. Other command
//! families retain their process gates.
use super::{registry::Key, *};
use crate::{
    session::{
        flight::{self, FlightSession},
        join::engine::{Config, Snapshot},
    },
    sim::{orders, transit},
    wire::{frame, messages_001_035 as a, messages_070_112 as b, schema::SchemaError},
};

/// C# Server.Dispatch.cs:420-537 keeps scripted echo state within one frame.
#[derive(Default)]
pub struct PacketContext {
    scripted: bool,
    saved: (crate::sim::motion::Controls, i32),
}

#[derive(Default)]
pub struct Session {
    pub flight: FlightSession,
    pub packets: Vec<(u32, Vec<u8>)>,
    pub receipts: Vec<(u32, flight::Outcome)>,
    bindings: Vec<(u32, Key)>,
    pub fixture_launch: bool,
    pending_fixture_launches: Vec<u32>,
}
impl Session {
    /// H56 command slots for ownerless ships share the canonical incarnation.
    pub fn project_npcs(&mut self, world: &LiveWorld) {
        let retired: Vec<_> = self
            .flight
            .actors
            .iter()
            .filter(|a| a.peer.is_none() && world.state.ships.ship(a.ship).is_none())
            .map(|a| a.ship)
            .collect();
        for id in retired {
            self.flight.retire(id);
        }
        for actor in &world.state.actors {
            let Some(ship) = world
                .state
                .ships
                .ship(actor.identity)
                .filter(|s| s.pilot_type < 10)
            else {
                continue;
            };
            if self.flight.actors.iter().any(|a| a.ship == actor.identity) {
                continue;
            }
            let mut receipt = flight::Actor::new(actor.identity, actor.wire_id, None);
            receipt.orders.npc = true;
            receipt.orders.pilot = ship.pilot_type;
            self.flight.register(receipt);
        }
    }
    /// Native clusterIGC.cpp:116-140; Server.Docking.cs:2680-2708. The host
    /// decides when a docked NPC may launch; H43 owns the complete transition.
    pub fn auto_launch(&mut self, world: &mut LiveWorld, now: f64) {
        self.project_npcs(world);
        // ServerHost.cs:1355-1361 completes a docked NPC's accepted order,
        // except a paused retreat. The H56 receipt must observe that same
        // H43 callback before this pass tests its force-launch permission.
        for effect in &world.state.effects {
            if let Effect::Dock(dock::Event::Dock { ship, .. }) = effect
                && !world
                    .state
                    .actors
                    .iter()
                    .any(|a| a.identity == *ship && a.support.slots.running_away)
                && let Some(receipt) = self
                    .flight
                    .actors
                    .iter_mut()
                    .find(|a| a.ship == *ship && a.peer.is_none())
            {
                receipt.npc.accepted = orders::slots::Command::default();
                receipt.orders.commands[orders::slots::ACCEPTED] =
                    orders::slots::Command::default();
            }
        }
        let speed = world.state.core.base.constants.float_constants[4].value();
        let candidates: Vec<_> = world
            .stages
            .sectors
            .iter()
            .flat_map(|s| world.state.ships.members(s.id).iter().copied())
            .collect();
        for id in candidates {
            let Some(ship) = world.state.ships.ship(id) else {
                continue;
            };
            if ship.pilot_type >= 10 || ship.station.is_none() || ship.parent.is_some() {
                continue;
            }
            let receipt = self.flight.actors.iter().find(|a| a.ship == id);
            if receipt.is_some_and(|a| a.npc.stay_docked) {
                continue;
            }
            let command = receipt
                .map(|a| a.npc.accepted.id)
                .filter(|&id| id != -1)
                .or_else(|| world.state.jobs.job(id).map(|j| j.accepted_command))
                .unwrap_or(-1);
            let forced = matches!(command, orders::slots::GOTO | orders::slots::BUILD);
            if now - ship.last_dock < 10.0 && !forced {
                continue;
            }
            if let Some(receipt) = self.flight.actors.iter_mut().find(|a| a.ship == id) {
                receipt.npc.stay_docked = false;
            }
            world.state.with_docking_rng(|ships, rng, site| {
                ships.undock(id, None, now, speed, rng, site);
            });
        }
    }
    pub fn binding(&self, peer: u32) -> Option<Key> {
        self.bindings
            .iter()
            .find(|(p, _)| *p == peer)
            .map(|(_, k)| *k)
    }
    /// An admitted seat is created once. A parked/replaced socket retains the
    /// same opaque entity; a freed/recycled wire ID receives a fresh identity.
    pub fn attach(&mut self, world: &mut LiveWorld, peer: u32, wire: i16, cookie: u8) -> bool {
        let Some(actor) = world.state.actor(wire) else {
            return false;
        };
        let key = Key {
            world: world.state.key,
            identity: actor.identity,
        };
        if self.binding(peer) == Some(key) {
            return true;
        }
        if self.binding(peer).is_some() || self.bindings.iter().any(|(_, k)| *k == key) {
            return false;
        }
        let Some(ship) = world.state.ships.ship_mut(key.identity) else {
            return false;
        };
        ship.peer = true;
        world.state.peer_economy.bindings.push((key.identity, peer));
        world.state.peer_economy.joined(peer);
        world.state.peer_economy.wires.insert(key.identity, wire);
        world.state.wallets.entry(key.identity).or_insert(0);
        if let Some(host) = world.state.host.as_mut() {
            host.bind(peer, key.identity, cookie);
        }
        let mut actor = flight::Actor::new(key.identity, wire, Some(peer));
        actor.pose.cookie = cookie;
        self.flight.register(actor);
        self.bindings.push((peer, key));
        true
    }
    pub fn detach(&mut self, peer: u32) {
        if let Some(key) = self.binding(peer) {
            self.flight.retire(key.identity);
        }
        self.bindings.retain(|(p, _)| *p != peer);
    }
    pub fn release(&mut self, world: &mut LiveWorld, peer: u32) {
        if let Some(key) = self.binding(peer) {
            world.state.peer_economy.wires.remove(&key.identity);
        }
        self.detach(peer);
        world.state.peer_economy.departed(peer);
        world
            .state
            .peer_economy
            .bindings
            .retain(|&(_, p)| p != peer);
    }
    /// H57's parked LiveShip retains its wallet but leaves the active peer map
    /// (Server.ReconnectGrace.cs:65-68). H48/H47 resolve only active peers.
    pub fn set_connected(&self, world: &mut LiveWorld, peer: u32, connected: bool) {
        if self.binding(peer).is_none() {
            return;
        }
        world.state.peer_economy.connection(peer, connected);
    }
    pub fn bindings(&self) -> impl Iterator<Item = (u32, Key)> + '_ {
        self.bindings.iter().copied()
    }
    pub fn synchronize(
        &mut self,
        world: &mut LiveWorld,
        config: &Config,
        snapshot: &Snapshot,
        connected: impl Fn(u32) -> bool,
    ) -> Result<(), StartupError> {
        let removed: Vec<_> = self
            .bindings
            .iter()
            .filter(|(p, _)| !snapshot.seats.iter().any(|s| s.peer == *p))
            .copied()
            .collect();
        for (peer, key) in removed {
            self.release(world, peer);
            if let Some(host) = &mut world.state.host {
                host.unbind(peer);
            }
            if key.world == world.state.key
                && let Some(wire) = world
                    .state
                    .actors
                    .iter()
                    .find(|a| a.identity == key.identity)
                    .map(|a| a.wire_id)
            {
                world.retire_ship(wire);
            }
        }
        for seat in &snapshot.seats {
            if self.binding(seat.peer).is_none() {
                let core = Arc::clone(&world.state.core);
                let ga = world
                    .state
                    .civilizations
                    .iter()
                    .find(|(side, _)| *side == seat.side_id)
                    .and_then(|(_, civ)| core.civilizations.get(*civ))
                    .map(|c| &c.gas_base_attributes);
                world.insert_ship(
                    seat.ship_id,
                    seat.hull_id,
                    Some(seat.side_id),
                    seat.sector_id,
                    Vector(seat.position_bits.map(f32::from_bits)),
                    world.stages.last_update,
                    ga,
                )?;
                if let Some((hull, bytes)) = &config.world.fresh_loadout
                    && *hull == seat.hull_id
                {
                    let ack =
                        a::BuyLoadoutAck::decode(bytes).map_err(|e| StartupError(e.to_string()))?;
                    for part in ack.parts() {
                        if !world.mount(
                            seat.ship_id,
                            part.part_id,
                            part.mount_id,
                            i32::from(part.amount),
                        ) {
                            return Err(StartupError(
                                "session default loadout part unavailable".into(),
                            ));
                        }
                    }
                }
                let free = Self::inventory(&world.state.ship(seat.ship_id).unwrap().equipment)
                    .into_iter()
                    .map(|p| (p.part_id, p.amount, p.mount_id))
                    .collect();
                let identity = world.state.actor(seat.ship_id).unwrap().identity;
                world.state.peer_economy.free.insert(identity, free);
                let station = world
                    .state
                    .static_models
                    .iter()
                    .find(|s| s.kind == sight::StaticKind::Station && s.wire_id == seat.station_id)
                    .map(|s| s.identity);
                world
                    .state
                    .ship_mut(seat.ship_id)
                    .unwrap()
                    .set_station(station, world.stages.last_update);
                // H53 may restore an archived PlayerScore on fresh seating;
                // H51 must start from that record, not zero it at first kill.
                if let Some(host) = &mut world.state.host {
                    host.scores
                        .entry(seat.peer)
                        .or_insert(crate::rules::loss::Score {
                            kills: i32::from(seat.score.kills),
                            deaths: i32::from(seat.score.deaths),
                            ejections: i32::from(seat.score.ejections),
                            ..Default::default()
                        });
                }
                if !self.attach(world, seat.peer, seat.ship_id, 1) {
                    return Err(StartupError("session entity binding refused".into()));
                }
                if self.fixture_launch {
                    self.pending_fixture_launches.push(seat.peer);
                }
            }
            if let Some(actor) = world
                .state
                .actors
                .iter_mut()
                .find(|a| a.wire_id == seat.ship_id)
            {
                actor.name.clone_from(&seat.name);
            }
            self.set_connected(world, seat.peer, connected(seat.peer));
            if !connected(seat.peer)
                && let Some(key) = self.binding(seat.peer)
                && let Some(s) = world.state.ships.ship_mut(key.identity)
            {
                s.equipment.inputs.controls = crate::sim::motion::Controls {
                    throttle: -1.0,
                    ..Default::default()
                };
                s.equipment.state_m = 0;
            }
        }
        self.project_npcs(world);
        Ok(())
    }
    /// Explicit process-fixture setup, not an H49 purchase/launch handler.
    /// Both process arms invoke the existing H43 undock/launch owner once
    /// after admission. Ordinary Games cannot opt into this fixture contract.
    pub fn launch_fixture(
        &mut self,
        world: &mut LiveWorld,
        peer: u32,
        tick: u32,
    ) -> Result<(), StartupError> {
        let key = self
            .binding(peer)
            .ok_or_else(|| StartupError("unbound fixture pilot".into()))?;
        let ship = world
            .state
            .ships
            .ship(key.identity)
            .ok_or_else(|| StartupError("fixture ship missing".into()))?;
        let Some(station) = ship.station else {
            return Ok(());
        };
        let capabilities = world.state.ships.station(station).unwrap().capabilities;
        world
            .state
            .ships
            .repair_for_launch(key.identity, capabilities);
        world
            .state
            .ships
            .ship_mut(key.identity)
            .unwrap()
            .set_station(None, world.stages.last_update);
        let speed = world.state.core.base.constants.float_constants[4].value();
        if !world.state.ships.launch_pose(
            key.identity,
            station,
            None,
            world.stages.last_update,
            speed,
            &mut world.state.random,
        ) {
            return Err(StartupError("fixture launch station unavailable".into()));
        }
        // The fixture invokes Station.Launch's normal SC1 observation too.
        // Core/Sim/Station.cs:141; no counter is recorded on a failed launch.
        world.state.skills.record(
            world.state.ships.ship(key.identity).and_then(|s| s.side),
            26,
        );
        let cookie = self
            .flight
            .authorized_reposition(key.identity)
            .expect("fixture flight receipt");
        if let Some(host) = &mut world.state.host {
            host.bind(peer, key.identity, cookie);
        }
        let wire = world.state.wire_for_identity(key.identity).unwrap();
        let message = Self::cluster(world, wire, tick, cookie);
        let mut frame = vec![0; message.len() + 4];
        crate::wire::frame::pack_into(&[&message], &mut frame).expect("fixture SET_CLUSTER");
        self.packets.push((peer, frame));
        Ok(())
    }
    /// The paired C# fixture invokes PerformUndock after TickSim returns
    /// (tools/rs-process-oracle/SessionProcess.cs:27-35), so the first docked
    /// status/pose must finish publication before this one-time input.
    pub fn launch_pending_fixture(
        &mut self,
        world: &mut LiveWorld,
        tick: u32,
    ) -> Result<(), StartupError> {
        for peer in std::mem::take(&mut self.pending_fixture_launches) {
            self.launch_fixture(world, peer, tick)?;
        }
        Ok(())
    }
    pub(super) fn cluster(world: &LiveWorld, wire: i16, tick: u32, cookie: u8) -> Vec<u8> {
        let mut views = crate::broadcast::events::World {
            ships: vec![crate::broadcast::events::Ship::new(
                wire,
                world.state.actor(wire).unwrap().identity,
            )],
            ..Default::default()
        };
        super::projection::refresh(
            world,
            &mut views,
            &mut Default::default(),
            tick,
            world.stages.last_update,
            None,
        );
        let pose = &views.ships[0].view.pose;
        let mut encoded = [0u8; 52];
        crate::wire::messages_167_200::ShipReset {
            ship: super::projection::record(pose),
            cookie,
        }
        .encode(&mut encoded)
        .expect("live pose");
        crate::session::join::burst::set_cluster(
            &encoded[4..51],
            views.ships[0].view.sector,
            wire,
            pose.position,
            tick,
            cookie,
        )
    }
    /// Live inventory projection only: Ship.cs:4548-4562 and Lobby.cs:5269-5278;
    /// native load.cpp:535-538, igc.h:1687-1690. H09 owns quantization/encoding.
    pub fn loadout(world: &LiveWorld, wire: i16) -> Vec<u8> {
        let eq = &world.state.ship(wire).expect("live inventory").equipment;
        let parts = Self::inventory(eq);
        let ack = a::BuyLoadoutAck::from_parts(eq.hull.hull_id, &parts, false, false);
        let mut bytes = vec![0; a::BuyLoadoutAck::FIXED_SIZE + 2 + parts.len() * 6];
        let n = ack.encode(&mut bytes).expect("live loadout");
        bytes.truncate(n);
        bytes
    }
    pub(super) fn inventory(eq: &crate::sim::equipment::Ship) -> Vec<a::ExpandedPartData> {
        let part = |p: &crate::sim::equipment::PartState, mount_id| a::ExpandedPartData {
            part_id: p.part_id,
            amount: p.amount,
            mount_id,
            fraction_mounted: crate::wire::compact::Percent::from_fraction(p.mounted_fraction)
                .raw(),
        };
        let mut parts: Vec<_> = eq.parts.iter().map(|p| part(p, p.mount_id)).collect();
        for (i, p) in eq.cargo.iter().enumerate() {
            if let Some(p) = p {
                parts.push(part(p, (-(i as i8 + 1)) as u8));
            }
        }
        parts
    }
    /// Build only the dedicated H57 resume burst from the canonical live ship.
    /// C# Server.ReconnectGrace.cs:327-353; Lobby.cs:5269-5278.
    /// Native fsmission.cpp:3943-3974,4122-4250. Never accepts queued output.
    pub fn resume_notices(
        &mut self,
        world: &mut LiveWorld,
        peer: u32,
        mut replay: Vec<crate::session::join::Packet>,
        tick: u32,
    ) -> Vec<crate::session::join::Packet> {
        let Some(key) = self.binding(peer) else {
            return replay;
        };
        let Some(entry) = world.resolve_entity(key) else {
            return replay;
        };
        for packet in replay.iter_mut().filter(|p| p.recipient == peer) {
            for message in &mut packet.messages {
                if frame::Header::read(message).is_some_and(|h| h.fmid == 5) {
                    *message = Self::loadout(world, entry.wire);
                }
                if let Ok(cluster) = a::SetCluster::decode(message)
                    && cluster.ship_id == entry.wire
                {
                    *message = Self::cluster(world, entry.wire, tick, cluster.cookie);
                    let index = self.flight.peer_index(peer).unwrap();
                    self.flight.authorized_reposition(key.identity);
                    self.flight.actors[index].pose.cookie = cluster.cookie;
                    if let Some(host) = &mut world.state.host {
                        host.bind(peer, key.identity, cluster.cookie);
                    }
                }
            }
        }
        replay
    }
    /// Preserve packet-local scripted echo semantics: H56 owns the entire
    /// ordered SHIP_UPDATE subset of one already-CRC-validated ingress packet.
    pub fn packet(
        &mut self,
        world: &mut LiveWorld,
        peer: u32,
        bytes: &[u8],
        now: f64,
        tick: u32,
        ms: i64,
    ) {
        self.packet_with_budget(world, peer, bytes, now, tick, ms, &mut |_| true);
    }
    /// Process relay charging uses the same H55 budget as chat/readiness.
    #[allow(clippy::too_many_arguments)]
    pub fn packet_with_budget(
        &mut self,
        world: &mut LiveWorld,
        peer: u32,
        bytes: &[u8],
        now: f64,
        tick: u32,
        ms: i64,
        charge: &mut impl FnMut(u32) -> bool,
    ) {
        let Ok(packet) = frame::Frame::unpack(bytes) else {
            return;
        };
        let mut context = PacketContext::default();
        for message in packet.messages() {
            self.message_with_budget(world, peer, message, now, tick, ms, charge, &mut context);
        }
    }
    /// Final purchase batch notification, after ACK and any launch cluster.
    /// C# ShipCommands.cs:3038,3150-3191; Ship.cs:412-429;
    /// Server.Combat.cs:523-611; native fsship.cpp:694-735.
    pub fn purchase_notice(world: &LiveWorld, id: u64) -> Vec<u8> {
        let wire = world.state.wire_for_identity(id).unwrap();
        let ship = world.state.ships.ship(id).unwrap();
        let inventory = Self::loadout(world, wire);
        let mut passengers = Vec::new();
        for child in &ship.children {
            if let Some(child) = world.state.ships.ship(*child) {
                passengers.extend_from_slice(
                    &world
                        .state
                        .wire_for_identity(child.id)
                        .unwrap()
                        .to_le_bytes(),
                );
                passengers.push(child.turret.unwrap_or(-1) as u8);
                passengers.push(0);
            }
        }
        let message = b::LoadoutChangeBody {
            sid_ship: wire,
            loadout: Some(inventory[9..].into()),
            passengers: Some(passengers.into()),
        };
        let mut bytes =
            vec![0; 14 + inventory.len() - 9 + message.passengers.as_ref().unwrap().len()];
        message.encode(&mut bytes).expect("purchase loadout change");
        bytes
    }
    /// Single live-message route, interleaved with the process's host handlers.
    /// Native FedSrv.CPP:4851-4864; C# Server.Dispatch.cs:420-537.
    /// Returns whether the host must publish the final successful purchase.
    #[allow(clippy::too_many_arguments)]
    pub fn message_with_budget(
        &mut self,
        world: &mut LiveWorld,
        peer: u32,
        message: &[u8],
        now: f64,
        tick: u32,
        ms: i64,
        charge: &mut impl FnMut(u32) -> bool,
        context: &mut PacketContext,
    ) -> bool {
        if world.state.peer_economy.parked.contains(&peer) {
            return false;
        }
        let Some(key) = self.binding(peer) else {
            return false;
        };
        if let Some(cookie) = world
            .state
            .host
            .as_ref()
            .and_then(|h| h.peers.iter().find(|p| p.id == peer).map(|p| p.cookie))
        {
            let index = self.flight.peer_index(peer).expect("bound flight receipt");
            if self.flight.actors[index].pose.cookie != cookie {
                self.flight.authorized_reposition(key.identity);
                self.flight.actors[index].pose.cookie = cookie;
            }
        }

        if world.resolve_entity(key).is_none() {
            return false;
        }
        self.project_npcs(world);
        self.flight.now = now;
        self.flight.tick = tick;
        self.flight.now_ms = ms;
        let mut declines = Vec::new();
        let mut npc_launches = Vec::new();
        let Some(header) = frame::Header::read(message) else {
            return false;
        };
        let fmid = header.fmid;
        // Server.Dispatch.cs:916-958; native FedSrv.CPP:7031-7135.
        if fmid == 48 {
            if let Ok(request) = crate::wire::messages_036_069::DockedClient::decode(message) {
                self.dock_request(world, peer, request.station_id, now, tick);
                self.packets.append(&mut world.state.peer_economy.packets);
            }
            return false;
        }
        // Server.Economy.cs:312-407; native FedSrv.CPP:7213-7262.
        if fmid == 67 {
            if let Ok(request) = crate::wire::messages_036_069::PlayerDonate::decode(message) {
                world.donate_player(peer, key.identity, request, charge);
                self.packets.append(&mut world.state.peer_economy.packets);
            }
            return false;
        }
        if fmid == 104
            && let Ok(request) = b::ViewClusterRequest::decode(message)
        {
            world.prepare_view(key.identity, request);
        }
        if fmid == 64 {
            if let Ok(request) = crate::wire::messages_036_069::BucketDonate::decode(message) {
                world.donate_bucket(peer, key.identity, request);
                self.packets.append(&mut world.state.peer_economy.packets);
            }
            return false;
        }
        if fmid == 4 {
            if let Ok(request) = a::BuyLoadoutRequest::decode(message) {
                let ghost = self.flight.actor(peer).is_some_and(|a| a.ghost);
                let launch = world.buy(peer, key.identity, request, ghost);
                self.packets.append(&mut world.state.peer_economy.packets);
                if launch == Some(true) {
                    let speed = world.state.core.base.constants.float_constants[4].value();
                    world.state.with_docking_rng(|ships, rng, site| {
                        ships.undock(key.identity, None, now, speed, rng, site)
                    });
                    let cookie = self
                        .flight
                        .authorized_reposition(key.identity)
                        .expect("purchase launch cookie");
                    if let Some(host) = &mut world.state.host {
                        host.bind(peer, key.identity, cookie);
                    }
                    let wire = world.state.wire_for_identity(key.identity).unwrap();
                    let message = Self::cluster(world, wire, tick, cookie);
                    let mut bytes = vec![0; message.len() + 4];
                    frame::pack_into(&[&message], &mut bytes).unwrap();
                    self.packets.push((peer, bytes));
                }
                return launch.is_some();
            }
            return false;
        }
        if fmid == 93 {
            // Incremental H56 admission: only the complete docked-drone
            // stay/launch and pickup branches are composed here
            // (FedSrv.CPP:7288-7305; shipIGC.h:1661-1678;
            // Server.ShipCommands.cs:1148-1179,1205-1245). Other jobs stay gated.
            let Ok(request) = b::OrderChange::decode(message) else {
                return false;
            };
            if request.command_id as i16 == orders::slots::BUILD {
                return false;
            }
            if request.command_id as i16 != orders::slots::PICKUP {
                let Some(target) = world
                    .state
                    .actor(request.ship_id)
                    .and_then(|a| world.state.ships.ship(a.identity))
                else {
                    return false;
                };
                let sender = world.state.ships.ship(key.identity).unwrap();
                if target.pilot_type >= 10 || target.station.is_none() || target.side != sender.side
                {
                    return false;
                }
            }
        } else if !matches!(fmid, 24 | 104 | 163) {
            // Keep the existing flight-intent gate (and its compiled
            // part-ack control) while admitting the newly routed request.
            let is_ripcord_request = fmid == 184;
            if !is_ripcord_request {
                return false;
            }
        }
        let mut site = FlightSite {
            packets: &mut self.packets,
            receipts: &mut self.receipts,
            parked: &world.state.peer_economy.parked,
            npc_launches: Some(&mut npc_launches),
            view: Some(super::commands::ViewFacts {
                statics: &world.state.static_models,
                mines: &world.state.mines,
                armament: &world.state.armament,
                treasures: &world.state.treasures,
                visibility: &world.state.visibility,
                sectors: &world.stages.sectors,
            }),
            treasure: Some(TreasureSite {
                core: &world.state.core,
                actors: &mut world.state.actors,
                bindings: &world.state.peer_economy.bindings,
                declines: &mut declines,
            }),
        };
        self.flight.message_in_packet(
            peer,
            message,
            &mut world.state.ships,
            &mut world.transit,
            &mut site,
            &mut context.scripted,
            &mut context.saved,
        );
        // C# Dispatch.cs:500-520,2579-2739 and Server.cs:412-425 share one receipt.
        // H56 corrections advance that cookie too; commit it before the next
        // message can observe H51's host projection (native fsship.h:313-321).
        if let Some(host) = &mut world.state.host {
            host.bind(
                peer,
                key.identity,
                self.flight.actor(peer).unwrap().pose.cookie,
            );
        }
        for (id, part, amount, now) in declines.drain(..) {
            world.state.decline_part(id, part, amount, now);
        }
        for (id, now) in npc_launches.drain(..) {
            let speed = world.state.core.base.constants.float_constants[4].value();
            world
                .state
                .with_docking_rng(|ships, rng, site| ships.undock(id, None, now, speed, rng, site));
        }
        self.packets.append(&mut world.state.peer_economy.packets);
        false
    }
}
struct FlightSite<'a> {
    packets: &'a mut Vec<(u32, Vec<u8>)>,
    receipts: &'a mut Vec<(u32, flight::Outcome)>,
    treasure: Option<TreasureSite<'a>>,
    parked: &'a std::collections::BTreeSet<u32>,
    npc_launches: Option<&'a mut Vec<(u64, f64)>>,
    view: Option<super::commands::ViewFacts<'a>>,
}
struct TreasureSite<'a> {
    core: &'a StaticCore,
    actors: &'a mut [Actor],
    bindings: &'a [(u64, u32)],
    declines: &'a mut Vec<(u64, i16, i16, f64)>,
}
impl dock::Site for FlightSite<'_> {}
impl transit::Site for FlightSite<'_> {}
// H56's Site also describes the remaining command/economy families. Admission
// below covers flight, treasure and docked NPC stay/launch; other callbacks
// remain unreachable behind the message/branch filters.
impl flight::Site for FlightSite<'_> {
    fn send(&mut self, _peer: u32, _packet: &[u8]) {
        if self.parked.contains(&_peer) {
            return;
        }
        self.packets.push((_peer, _packet.to_vec()));
    }
    fn trap(&mut self, _peer: u32, _ship: i16, _trap: flight::Trap) {}
    fn malformed(&mut self, _peer: u32, _fmid: u16, _error: &SchemaError) {}
    fn bad_packet(&mut self, _peer: u32, _error: &frame::FrameError) {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn route_to_production(
        &mut self,
        _peer: u32,
        _ship: u64,
        _request: flight::ProductionRequest<'_>,
    ) -> &mut crate::rules::production::Production {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn production_outcome(&mut self, _ship: u64, _outcome: flight::production::Result) {}
    fn view_target(
        &self,
        _world: &dock::World,
        _viewer: u64,
        _kind: i16,
        _id: i16,
    ) -> Option<flight::ViewTarget> {
        let facts = self.view.as_ref()?;
        facts.target(self.treasure.as_ref()?.actors, _world, _viewer, _kind, _id)
    }
    fn sector_exists(&self, _sector: i16) -> bool {
        self.view
            .as_ref()
            .is_some_and(|v| v.sectors.iter().any(|s| s.id == _sector))
    }
    fn fire_missile(&mut self, _world: &mut dock::World, _ship: u64, _lock: f32) -> bool {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn fire_expendable(&mut self, _world: &mut dock::World, _ship: u64, _equipment: i16) -> bool {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn take_treasure_offer(&mut self, _ship: u64) -> Option<(i16, i16)> {
        self.treasure
            .as_mut()?
            .actors
            .iter_mut()
            .find(|a| a.identity == _ship)?
            .treasure
            .pending_offer
            .take()
    }
    fn part_type(&self, _id: i16) -> Option<&crate::data::core_parts::Part> {
        self.treasure.as_ref()?.core.base.parts.get(_id)
    }
    fn launcher_treasure_ack(
        &mut self,
        _world: &mut dock::World,
        _ship: u64,
        _part: i16,
        _amount: i16,
        _mount: u8,
        _now: f64,
    ) -> bool {
        let Some(ctx) = self.treasure.as_mut() else {
            return false;
        };
        let Some(kind) = crate::sim::launcher::Type::resolve(ctx.core, _part) else {
            return false;
        };
        let Some(ship) = _world.ship_mut(_ship) else {
            return false;
        };
        let capacity = kind.capacity(&ship.equipment);
        let amount = _amount.clamp(0, capacity);
        if _mount == crate::wire::messages_113_166::TreasureAck::MOUNT_NA {
            ctx.declines.push((_ship, _part, amount, _now));
            return true;
        }
        if !crate::sim::equipment::can_mount_part(
            &ship.equipment.hull,
            kind.part_mask,
            kind.equipment(),
            i32::from(_mount as i8),
        ) {
            return false;
        }
        let cargo = (_mount as i8) < 0;
        let existing = if cargo {
            ship.equipment.cargo[(-i32::from(_mount as i8) - 1) as usize].as_mut()
        } else {
            ship.equipment
                .parts
                .iter_mut()
                .find(|p| p.equipment == kind.equipment() && p.mount_id == _mount)
        };
        let granted = if let Some(existing) = existing {
            if existing.part_id != _part {
                return false;
            }
            let total = (i32::from(existing.amount) + i32::from(amount))
                .clamp(0, i32::from(capacity)) as i16;
            let granted = (i32::from(total) - i32::from(existing.amount)).max(0) as i16;
            existing.amount = total;
            granted
        } else {
            if !ship
                .equipment
                .mount_launcher(ctx.core, _part, i32::from(amount), _mount, 0)
            {
                return false;
            }
            amount
        };
        let mut message = [0; 12];
        crate::wire::messages_113_166::AddPart {
            ship_id: ctx
                .actors
                .iter()
                .find(|a| a.identity == _ship)
                .expect("ack ship")
                .wire_id,
            part_id: _part,
            amount: granted,
            mount_id: _mount,
        }
        .encode(&mut message)
        .expect("ADD_PART");
        let mut packet = vec![0; message.len() + 4];
        frame::pack_into(&[&message], &mut packet).expect("ADD_PART packet");
        // Same-sector audience, in connection order (FedSrv.CPP:6117-6120).
        let sector = _world.ship(_ship).and_then(|s| s.sector);
        for &(identity, peer) in ctx.bindings {
            if self.parked.contains(&peer) {
                continue;
            }
            if _world.ship(identity).is_some_and(|s| s.sector == sector) {
                self.packets.push((peer, packet.clone()));
            }
        }
        true
    }
    fn decline_treasure(
        &mut self,
        _world: &mut dock::World,
        _ship: u64,
        _part: i16,
        _amount: i16,
        _now: f64,
    ) -> bool {
        let Some(ctx) = self.treasure.as_mut() else {
            return false;
        };
        ctx.declines.push((_ship, _part, _amount, _now));
        true
    }
    fn inventory_changed(&mut self, _world: &mut dock::World, _ship: u64) {
        // H56/H40 mutate the canonical equipment directly.
    }
    fn suicide(&mut self, _world: &mut dock::World, _ship: u64) -> bool {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn build_order(
        &mut self,
        _world: &mut dock::World,
        _sender: u64,
        _target: u64,
        _request: b::OrderChange,
    ) -> bool {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn nearest_npc_station(
        &self,
        _world: &dock::World,
        _ship: u64,
        _capability: i16,
    ) -> Option<orders::slots::Reference> {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn launch_npc(&mut self, _world: &mut dock::World, _ship: u64, _now: f64) {
        self.npc_launches
            .as_mut()
            .expect("admitted docked NPC order")
            .push((_ship, _now));
    }
    fn npc_state_changed(
        &mut self,
        _world: &mut dock::World,
        _ship: u64,
        _state: flight::NpcCommands,
    ) {
        // H56 keeps the authoritative stay/queued/accepted receipt; the host
        // auto-launch pass consumes that same receipt before calling H43.
    }
    fn voice_event(&mut self, _ship: u64) {
        // Voice text/ID is already in the H56 reply; H59 telemetry is pending.
    }
    fn pickup_target(&mut self, _world: &mut dock::World, _target: u64, _sender: u64) {
        // Server.ShipCommands.cs:1148-1179; Ship.cs:2405-2415.
        // H56 owns capability/side/liveness and queued player replies.
        let Some(ctx) = self.treasure.as_mut() else {
            return;
        };
        let Some(wire) = ctx
            .actors
            .iter()
            .find(|a| a.identity == _sender)
            .map(|a| a.wire_id)
        else {
            return;
        };
        let Some(actor) = ctx.actors.iter_mut().find(|a| a.identity == _target) else {
            return;
        };
        let changed = actor.support.job.pickup != Some(_sender);
        crate::sim::jobs_support::resupply::set_pickup(
            &mut actor.support.job,
            &mut actor.support.slots,
            Some(orders::slots::Reference {
                handle: _sender,
                kind: orders::slots::Type::Ship,
                wire_id: wire,
            }),
        );
        if changed {
            actor.navigation.reset();
        }
    }
    fn command_target(
        &self,
        _world: &dock::World,
        _mission: Option<u64>,
        _kind: i16,
        _id: i16,
    ) -> Option<orders::slots::Reference> {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn command_changed(&mut self, _ship: u64, _slot: usize, _command: orders::Command) {}
    fn charge_relay(&mut self, _peer: u32) -> bool {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn refresh_status(&mut self, _world: &dock::World, _ship: u64) {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn promoted(&mut self, _world: &dock::World, _parent: u64, _child: u64) {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn buoy_consumer(&mut self, _target: orders::slots::Reference, _add: bool) {
        unreachable!("non-flight callback behind SHIP_UPDATE filter")
    }
    fn receipt(&mut self, peer: u32, _fmid: u16, outcome: flight::Outcome) {
        self.receipts.push((peer, outcome));
    }
}
