//! Single process/tick owner. C# Server.cs:208-271, Server.Broadcast.cs:100-215,
//! Server.Lifecycle.cs:2271-2302,2331-2657,2861-2945. Session and wire rules
//! remain in H34/H53/H57; publication is H60 and shutdown is H65.
use super::{
    bootstrap::{Bootstrap, flag, number},
    credentials::Credentials,
    io::{Command, Network},
    lifecycle::Signals,
    services::{Directory, Log, Logging, Updates},
};
use crate::{
    broadcast::publisher::{Category, Offer, Options, Publisher, SendFailure},
    net::ingress,
    service::{
        admin::{self, Admin, AdminCheatsConfig, SecretSources, console},
        metrics,
    },
    session::{
        join::{Packet, engine::JoinSession},
        logon::{admission::Request, ping::PingThrottle},
        resume::{
            self,
            engine::{Outcome, Rejoin},
        },
    },
    tick::{self, Owner},
    wire::{frame, messages_001_035, messages_036_069},
};
use std::{
    collections::{BTreeMap, BTreeSet},
    io::{self, Read, Write},
    sync::{Arc, Mutex, mpsc},
    thread,
    time::{Duration, Instant},
};

type Routes = Arc<Mutex<BTreeMap<u32, u32>>>;
struct Connection {
    logical: u32,
    accepted: i64,
    authenticated: bool,
}
/// Public process state is intentionally small: B's family replay can drive the
/// same dispatch and tick methods without creating a second server executable.
pub struct Process {
    pub join: JoinSession,
    teams: super::live::teams::Teams,
    pub resume: resume::ResumeSession,
    pub credentials: Credentials,
    connections: BTreeMap<u32, Connection>,
    tokens: BTreeMap<u32, u32>,
    ready_known: BTreeSet<u32>,
    routes: Routes,
    pub admin: Admin<super::lobby::Http>,
    ping: PingThrottle,
    log: Log,
    pub metrics: metrics::Metrics,
    out: Vec<Packet>,
    close_after_publish: Vec<(u32, u32)>,
    booted: Vec<u32>,
    time_scale: Option<f32>,
    current_time_scale: f64,
    output: Option<super::output::Output>,
    resume_output: Option<super::output::Output>,
    session_flight: bool,
    emissions: super::output::Emissions,
    identity: crate::service::identity::bind::Config,
    research_briefings: Vec<(i16, Vec<u8>)>,
    fixed_ship_reservations: Vec<i16>,
    social: Option<super::configured::social::Social>,
}
impl Process {
    fn new(boot: &Bootstrap, routes: Routes, log: Log) -> Result<Self, super::StartupError> {
        let v = &boot.settings.values;
        let cheats = AdminCheatsConfig {
            enabled: flag(v, "liveSettings.adminCheats.enabled", false),
            allow_names: super::bootstrap::at(v, "liveSettings.adminCheats.allowNames")
                .as_array()
                .into_iter()
                .flatten()
                .filter_map(|v| v.as_str().map(str::to_owned))
                .collect(),
            secret: super::bootstrap::at(v, "liveSettings.adminCheats.secret")
                .as_str()
                .map(str::to_owned),
        };
        let secrets = SecretSources {
            admin_secret: cheats.secret.clone(),
            harness_secret: super::bootstrap::at(v, "liveSettings.testHarness.secret")
                .as_str()
                .map(str::to_owned),
            ..Default::default()
        };
        let mut resume = resume::ResumeSession::new(resume::Config {
            grace_enabled: flag(v, "reconnect.enabled", false),
            grace_seconds: number(v, "reconnect.graceSeconds", 30.),
            ..Default::default()
        });
        for mission in &boot.join.missions {
            resume.add_mission(
                resume::Mission {
                    cookie: mission.cookie,
                    epoch: 1,
                    stage: mission.stage,
                    owner_side: None,
                },
                mission
                    .sides
                    .iter()
                    .map(|side| resume::Side {
                        id: side.id,
                        leader: None,
                        auto_accept: true,
                        active: true,
                    })
                    .collect(),
            );
        }
        Ok(Self {
            join: JoinSession::new(boot.join.clone()),
            teams: Default::default(),
            resume,
            credentials: Credentials::new(boot.settings.limits),
            connections: BTreeMap::new(),
            tokens: BTreeMap::new(),
            ready_known: BTreeSet::new(),
            routes,
            admin: Admin::new(
                0,
                secrets,
                cheats,
                admin::cheats::GuessLimits {
                    enabled: false,
                    max_failures_per_connection: boot.settings.limits.max_failures_per_connection,
                },
            ),
            ping: PingThrottle::new(1000),
            log,
            metrics: metrics::Metrics::default(),
            out: Vec::new(),
            close_after_publish: Vec::new(),
            booted: Vec::new(),
            time_scale: None,
            current_time_scale: boot
                .settings
                .effective
                .get("liveSettings.timeScale")
                .and_then(|v| v.as_f64())
                .unwrap_or(1.),
            output: if !boot.periodic_output || boot.join.missions.is_empty() {
                None
            } else {
                Some(super::output::Output::new(&boot.settings, &boot.join)?)
            },
            // Replay has a complete H61 model even when periodic fixture
            // publication is disabled. It never schedules periodic output.
            resume_output: if !boot.periodic_output && !boot.join.missions.is_empty() {
                Some(super::output::Output::new(&boot.settings, &boot.join)?)
            } else {
                None
            },
            session_flight: boot.session_flight,
            emissions: super::output::Emissions::default(),
            identity: boot.join.logon.identity.clone(),
            research_briefings: boot.research_briefings.clone(),
            fixed_ship_reservations: boot.join.logon.reserved_ship_ids.clone(),
            // Dispatch uses H55 for fixture and ordinary admissions alike.
            // Server.Dispatch.cs:609,1925; native FedSrv.CPP:4922-5054,6989-7025.
            social: (!boot.join.missions.is_empty()).then(|| {
                super::configured::social::Social::new(
                    &boot.settings,
                    &JoinSession::new(boot.join.clone()),
                )
            }),
        })
    }
    fn freeze_out(&mut self) {
        if self.out.is_empty() {
            return;
        }
        let mut packets = std::mem::take(&mut self.out);
        if self.research_briefings.is_empty() {
            for packet in packets.drain(..) {
                self.freeze_packet(packet);
            }
            self.out = packets;
            return;
        }
        // SendSideTechToPeer publishes the selected-plan view immediately
        // after its last BUCKET_STATUS (or CREATE_BUCKETS for an empty side),
        // before SET_BRIEFING_TEXT. C# Server.Lobby.cs:4600-4631. H53 retains
        // its fixed API; the process supplies the H58 codec at this boundary.
        let seats = self.join.snapshot().seats;
        let mut pending = BTreeMap::<u32, usize>::new();
        for packet in packets.drain(..) {
            let recipient = packet.recipient;
            for message in &packet.messages {
                match message.get(2..4) {
                    Some([191, 0]) => {
                        if let Some(side) =
                            seats.iter().find(|s| s.peer == recipient).and_then(|seat| {
                                self.join
                                    .config()
                                    .world
                                    .sides
                                    .iter()
                                    .find(|side| side.id == seat.side_id)
                            })
                        {
                            pending.insert(recipient, side.buckets.len());
                        }
                    }
                    Some([65, 0]) => {
                        if let Some(count) = pending.get_mut(&recipient) {
                            *count = count.saturating_sub(1);
                        }
                    }
                    _ => {}
                }
            }
            self.freeze_packet(packet);
            if pending.get(&recipient) == Some(&0) {
                pending.remove(&recipient);
                if let Some(message) = seats
                    .iter()
                    .find(|s| s.peer == recipient)
                    .and_then(|seat| {
                        self.research_briefings
                            .iter()
                            .find(|(side, _)| *side == seat.side_id)
                    })
                    .map(|(_, message)| message.clone())
                {
                    self.freeze_packet(Packet::single(recipient, message));
                }
            }
        }
        self.out = packets;
    }
    fn freeze_packet(&mut self, mut packet: Packet) {
        // SendTimescaleTo includes pending side-select peers, at the actual
        // current scale (Server.Timescale.cs:298-309). H53 owns packet order.
        for message in &mut packet.messages {
            if message.get(2..4) == Some(&991u16.to_le_bytes()) && message.len() == 8 {
                message[4..8].copy_from_slice(
                    &((self.current_time_scale as f32 * 1000.).round_ties_even() as u32)
                        .to_le_bytes(),
                );
            }
        }
        use crate::broadcast::events::Offers;
        if let Some(output) = &mut self.output {
            for message in &packet.messages {
                output.acknowledge(packet.recipient, message);
            }
        }
        let messages = packet
            .messages
            .iter()
            .map(Vec::as_slice)
            .collect::<Vec<_>>();
        if let Ok(length) = frame::packed_len(&messages) {
            let mut bytes = vec![0; length];
            if frame::pack_into(&messages, &mut bytes).is_ok() {
                self.emissions.offer(packet.recipient, &bytes, 0, true);
            }
        }
    }
    /// Inline SendPeer publishes ingress responses during Drain, before the
    /// simulation and its periodic suffix (Broadcast.cs:129,463;
    /// BroadcastSnapshot.cs:42-54). Native Messages.cpp:529-543.
    fn publish_inline(&mut self, publisher: &Publisher, tick: i64) {
        self.freeze_out();
        if self.emissions.0.is_empty() {
            return;
        }
        let mut builder = publisher.begin(tick).expect("inline publication");
        for offer in self.emissions.0.drain(..) {
            builder.queue_frozen(
                offer.peer,
                &offer.bytes,
                offer.key,
                offer.guaranteed,
                Category::Other,
            );
        }
        builder.complete();
        publisher.flush();
    }
    fn project(
        &mut self,
        before: bool,
        tick: u32,
        now: f64,
        worlds: &[super::world::RuntimeWorld],
    ) {
        self.freeze_out();
        if let Some(output) = &mut self.output {
            let connections = &self.connections;
            output.refresh(self.join.config(), &self.join.snapshot(), |peer| {
                connections.values().any(|c| c.logical == peer)
            });
            if self.session_flight
                && let Some(world) = worlds
                    .iter()
                    .find(|w| w.key.cookie == self.join.snapshot().cookie)
            {
                output.refresh_live(&world.live, &world.session, tick, now);
                if !before {
                    // Combat happened before Owner increments its tick. C#
                    // freezes GunfireBatch.Tick at BeginGunfireTick, before
                    // TickIndex++ (Server.GunfireBatch.cs:120-125;
                    // Server.Broadcast.cs:183,259-261; port batch policy).
                    output.live_effects(
                        &world.live,
                        tick.saturating_sub(1),
                        now,
                        &mut self.emissions,
                    );
                }
            }
            if before {
                output.before(tick, now, &mut self.emissions);
            } else {
                output.after(tick, now, &mut self.emissions);
            }
        }
        self.emissions.native_own_status_order();
    }
    fn joined(&mut self, physical: u32, network: &Network, now: i64) {
        self.connections.insert(
            physical,
            Connection {
                logical: physical,
                accepted: now,
                authenticated: false,
            },
        );
        self.routes
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .insert(physical, physical);
        if let Some(meta) = network
            .metadata
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .get(&physical)
        {
            self.credentials.joined(physical, meta.address);
            if meta.web_socket {
                self.resume.accepted(physical, now);
            }
        }
        self.join.peer_joined(physical, utc_ms());
    }
    fn flush_match_events(
        &mut self,
        world: &super::world::RuntimeWorld,
        tick: u32,
        now: f64,
        publisher: &Publisher,
    ) {
        self.freeze_out();
        if let Some(output) = &mut self.output {
            let connections = &self.connections;
            output.refresh(self.join.config(), &self.join.snapshot(), |peer| {
                connections.values().any(|c| c.logical == peer)
            });
            output.refresh_live(&world.live, &world.session, tick, now);
            output.live_effects(&world.live, tick, now, &mut self.emissions);
            output.finish_combat(&mut self.emissions);
        }
        let mut builder = publisher.begin(i64::from(tick)).expect("pre-result events");
        for offer in self.emissions.0.drain(..) {
            builder.queue_frozen(
                offer.peer,
                &offer.bytes,
                offer.key,
                offer.guaranteed,
                Category::Other,
            );
        }
        builder.complete();
        publisher.flush();
    }
    /// H52B chooses allocation, re-seat order, leadership and lobby messages;
    /// H53 reuses its existing full join encoder for each new canonical ship.
    fn rotate_match<'a>(
        &mut self,
        boot: &'a Bootstrap,
        owner: &mut Owner<'a>,
        worlds: &mut [super::world::RuntimeWorld],
        game: &mut super::matchplay::Game,
        now_ms: i64,
    ) -> Result<(), super::StartupError> {
        use crate::rules::rotation::{self as r, migrate::FreshSide};
        // CompleteMatch finalizes the old mission's SC1 receipt exactly once
        // (Server.Lobby.cs:572; SkillTelemetry.cs:98-116; port telemetry).
        let mut skills = String::new();
        worlds[0].live.state.skills.write(&mut skills, true);
        for line in skills.lines() {
            self.log.line(line);
        }
        let old = self.join.snapshot();
        let seats: Vec<_> = old
            .seats
            .iter()
            .filter(|s| {
                self.connections
                    .values()
                    .any(|c| c.authenticated && c.logical == s.peer)
            })
            .cloned()
            .collect();
        let old_sides = old.sides.iter().map(|s| (s.id, s.leader_ship_id)).collect();
        let poses: BTreeMap<_, _> = seats
            .iter()
            .filter_map(|seat| {
                worlds[0]
                    .session
                    .flight
                    .actor(seat.peer)
                    .map(|actor| (seat.peer, actor.pose))
            })
            .collect();
        let selection = game
            .rotation
            .advance_match()
            .map_err(|e| super::StartupError(e.message()))?;
        let handles: Vec<_> = owner
            .world(worlds[0].key)
            .expect("finished world")
            .members(crate::world::Kind::Ship)
            .map(|(h, _, _)| h)
            .collect();
        for h in handles {
            let entity = owner.world_mut(worlds[0].key).unwrap().get_mut(h).unwrap();
            entity.peer = None;
            let (id, in_sector) = (entity.id, entity.sector.is_some());
            // H69F inserted compatibility models through World rather than
            // Owner::insert_entity. Adopt that ship-ID lease before H24's
            // ordinary retirement balances it (tick.rs:259-263).
            if in_sector && !owner.ship_ids.is_live(id) {
                owner.ship_ids.retain(id);
            }
        }
        let mut fresh = super::world::rotate(owner, &worlds[0], &boot.cold[0], &selection)?;
        fresh.live.state.skills.match_id = worlds[0].live.state.skills.match_id + 1;
        worlds[0] = fresh;
        let config = self.join.config().clone();
        let fresh_sides = config
            .world
            .sides
            .iter()
            .map(|s| FreshSide {
                id: s.id,
                home_station: config
                    .world
                    .home_sector(s.id)
                    .and_then(|home| config.world.dock_station(home, s.id))
                    .map(|st| st.station_id),
            })
            .collect();
        let next = *self.join.logon_session_mut().ship_allocation_mut().0;
        let mut migration = r::Migration::new(r::MigrationInput {
            seats: seats
                .iter()
                .map(|s| r::PeerSeat {
                    conn: s.peer,
                    ship_id: s.ship_id,
                    side_id: Some(s.side_id),
                    ready: self.ready_known.contains(&s.peer).then(|| {
                        self.resume
                            .peers
                            .iter()
                            .flatten()
                            .find(|p| p.conn == s.peer)
                            .is_some_and(|p| p.ready)
                    }),
                    request_name: Some(s.name.clone()),
                    name: s.name.clone(),
                    mission: 0,
                })
                .collect(),
            old_mission: 0,
            old_sides,
            old_owner_side: old.mission_owner_side,
            fresh_sides,
            next_ship_id: next,
            live_ids: seats.iter().map(|s| s.ship_id).collect(),
            initial_miners: 0,
            auto_next_match: false,
            timed_auto_seat: false,
            batch: usize::MAX,
            countdown_target: None,
            now: owner.now,
        });
        let outcome = migration.drain_to_completion(1024);
        let (missions, scores, last_sides) = self.join.match_reset_projection_mut();
        missions[0].stage = 0;
        missions[0].over = false;
        scores.clear();
        last_sides.clear();
        self.join.live_world_projection_mut().1.clear();
        let (leaders, owner_side) = self.join.ownership_projection_mut();
        leaders.clear();
        *owner_side = outcome.owner_side;
        for peer in &outcome.prepared {
            if peer.is_old_leader {
                leaders.insert(peer.side_id, peer.new_ship_id);
            }
        }
        self.resume.rotate();
        for peer in &outcome.prepared {
            let home = config
                .world
                .home_sector(peer.side_id)
                .ok_or_else(|| super::StartupError("migration home sector absent".into()))?;
            let station = config
                .world
                .dock_station(home, peer.side_id)
                .map_or(-1, |s| s.station_id);
            let seat = self
                .join
                .seat_view_mut(peer.conn)
                .expect("retained migrant");
            seat.ship_id = peer.new_ship_id;
            seat.side_id = peer.side_id;
            seat.sector_id = home.id;
            seat.station_id = station;
            seat.money = 0;
            seat.score = Default::default();
            // AssignMigratedShip replaces dictionary values, so the global
            // peer count stays constant across this prep pass (Server.cs:1282).
            let count = seats.len();
            seat.position_bits = [
                720. * (1. + (count % 12) as f32),
                730.,
                920. + (count / 12) as f32 * 720.,
            ]
            .map(f32::to_bits);
            let seat = seat.clone();
            if let Some(admission) = self
                .join
                .logon_session_mut()
                .seated_projection_mut(peer.conn)
            {
                admission.ship_id = peer.new_ship_id;
                admission.side_id = peer.side_id;
            }
            self.resume.seat(
                resume::Seat {
                    peer: peer.conn,
                    ship: peer.new_ship_id,
                    name: seat.name,
                    side: peer.side_id,
                    sector: home.id,
                    station: (station >= 0).then_some(station),
                    hull: seat.hull_id,
                    token: self.tokens.get(&peer.conn).copied().unwrap_or(0),
                    ready: peer.ready.unwrap_or(false),
                    account: None,
                    wallet: 0,
                    value: 0,
                    controls_neutral: true,
                },
                now_ms,
            );
        }
        *self.join.logon_session_mut().ship_allocation_mut().0 = outcome.next_ship_id;
        owner.ship_ids.set_counter(outcome.next_ship_id);
        self.teams = Default::default();
        let world = &mut worlds[0];
        world.live.state.host.as_mut().unwrap().side_names.extend(
            config
                .world
                .sides
                .iter()
                .map(|s| (s.id, s.name.as_bytes().to_vec())),
        );
        world.session.synchronize(
            &mut world.live,
            self.join.config(),
            &self.join.snapshot(),
            |peer| self.connections.values().any(|c| c.logical == peer),
        )?;
        // The physical connection survives H52B. Retain its input receipt and
        // let H56 invalidate the old ship's pose before the fresh join burst.
        // C# Server.Lobby.cs:5633-5640; native fsship.h:313-321.
        for (&peer, &pose) in &poses {
            let index = world.session.flight.peer_index(peer).unwrap();
            let actor = &mut world.session.flight.actors[index];
            actor.pose = pose;
            let identity = actor.ship;
            let cookie = world
                .session
                .flight
                .authorized_reposition(identity)
                .unwrap();
            world
                .live
                .state
                .host
                .as_mut()
                .unwrap()
                .bind(peer, identity, cookie);
        }
        world.session.packets.clear();
        world.live.seed_starting_visibility();
        super::session_projection::refresh(&mut self.join, &mut self.resume, world);
        world
            .registry
            .refresh(&mut world.live, owner.world_mut(world.key).unwrap());
        world
            .registry
            .session_peers(&world.session, owner.world_mut(world.key).unwrap());
        self.output = Some(super::output::Output::new(
            &boot.settings,
            self.join.config(),
        )?);
        self.output.as_mut().unwrap().rotation_join();
        for peer in &outcome.prepared {
            let mut burst = self.join.replay_retained_connection(
                peer.conn,
                utc_ms(),
                poses.get(&peer.conn).map_or(0, |pose| pose.cookie),
            );
            let lobby = outcome.packets.iter().find(|p| {
                p.recipient == peer.conn
                    && p.messages
                        .first()
                        .is_some_and(|m| m.get(2..4) == Some(&121u16.to_le_bytes()))
            });
            if let Some(lobby) = lobby {
                let packet = burst
                    .iter_mut()
                    .find(|p| {
                        p.messages
                            .first()
                            .is_some_and(|m| m.get(2..4) == Some(&121u16.to_le_bytes()))
                    })
                    .expect("H53 lobby snapshot");
                packet.messages.clone_from(&lobby.messages);
            }
            self.out.extend(burst);
        }
        game.rotations += 1;
        game.matcher.stage = crate::world::Stage::NotStarted;
        self.log.line(format!("[matchup] {}", selection.receipt));
        self.log.line(format!(
            "[normal-fixture] rotation={} cookie={} incarnation={} peers={} stage=NotStarted",
            game.rotations,
            world.key.cookie,
            world.key.incarnation,
            outcome.prepared.len()
        ));
        Ok(())
    }
    fn disconnected(&mut self, physical: u32, requested: bool, now: i64) {
        let Some(conn) = self.connections.remove(&physical) else {
            return;
        };
        let id = conn.logical;
        if requested {
            // LOGOFF's echo must reach the transport before its route goes
            // away. C# Server.Lifecycle.cs:2340-2341, AfterQueuedSends.
            self.close_after_publish.push((id, physical));
        } else {
            self.routes
                .lock()
                .unwrap_or_else(|e| e.into_inner())
                .remove(&id);
        }
        self.credentials.left(id);
        self.ping.forget_peer(id);
        // Native Messages.h:797-798; C# Lifecycle.cs:2331-2341.
        let reason = if requested {
            resume::wire::QSR_QUIT
        } else {
            resume::wire::QSR_LINKDEAD
        };
        let (_, receipt) = self.resume.disconnect(id, requested, reason, now);
        if let Some(output) = &mut self.output {
            if receipt.outcome == Outcome::Parked {
                output.park_peer(id);
            } else {
                output.retire_peer(id);
            }
        }
        if receipt.outcome != Outcome::Parked {
            let h53 = self.join.leave(id, requested);
            self.out
                .extend(self.teams.departed(id, requested).unwrap_or(h53));
            self.tokens.remove(&id);
            self.ready_known.remove(&id);
        } else {
            self.log.line(format!(
                "[reconnect] ship {} parked",
                receipt.ship.unwrap_or(-1)
            ));
        }
    }
    /// Admission supplies H53's existing ordered NPC input. Restore the
    /// mission-registry projection immediately after the lobby welcome.
    fn logon(
        &mut self,
        now: i64,
        request: &Request,
        worlds: &[super::world::RuntimeWorld],
    ) -> crate::session::join::engine::LogonResult {
        if self.social.is_none() {
            return self.join.logon(now, request);
        }
        let original = self.join.config().world.npcs.clone();
        if let Some(world) = worlds.first() {
            let order = world
                .live
                .state
                .lobby_ship_order(&world.live.stages.sectors);
            self.join
                .live_world_projection_mut()
                .0
                .npcs
                .sort_by_key(|n| {
                    order
                        .iter()
                        .position(|&id| id == n.id)
                        .unwrap_or(usize::MAX)
                });
        }
        let result = self.join.logon(now, request);
        self.join.live_world_projection_mut().0.npcs = original;
        result
    }
    #[allow(clippy::too_many_arguments)]
    fn dispatch(
        &mut self,
        physical: u32,
        bytes: &[u8],
        network: &Network,
        now: i64,
        worlds: &mut [super::world::RuntimeWorld],
        tick: u32,
        sim_now: f64,
    ) {
        let Ok(packet) = frame::Frame::unpack(bytes) else {
            return;
        };
        self.metrics.capture(false, bytes);
        let mut context = super::live::session::PacketContext::default();
        for message in packet.messages() {
            let Some(id) = self.connections.get(&physical).map(|c| c.logical) else {
                break;
            };
            if message.len() < 4 {
                continue;
            }
            let fmid = u16::from_le_bytes([message[2], message[3]]);
            match fmid {
                1 => {
                    let Ok(req) = messages_001_035::LogonRequest::decode(message) else {
                        continue;
                    };
                    let mut request = Request {
                        peer: id,
                        character_name: req.body.character_name.as_deref().map(latin1),
                        zone_ticket: req.body.zone_ticket.as_deref().map(<[u8]>::to_vec),
                        mission_password: req.body.mission_password.as_deref().map(latin1),
                        crc_file_list: req.body.crc_file_list,
                        client_version: req.client_version.as_deref().map(latin1),
                        time: req.body.time,
                        dw_cookie: req.body.dw_cookie,
                        fedsrv_ver: req.body.fedsrv_ver,
                    };
                    let token = req.resume_token;
                    if self
                        .connections
                        .get(&physical)
                        .is_some_and(|c| c.authenticated)
                    {
                        continue;
                    }
                    // H34's immutable Request keeps the caller's spelling. The
                    // process supplies the canonical signed callsign to both
                    // H34 and H53, matching Server.Identity.cs:115. Verification
                    // here is read-only; H34 alone consumes the replay cache.
                    if self.identity.identity.is_some()
                        && request
                            .character_name
                            .as_deref()
                            .is_none_or(|name| !crate::session::logon::policy::illegal_name(name))
                        && request
                            .zone_ticket
                            .as_deref()
                            .is_some_and(|ticket| !ticket.is_empty())
                    {
                        let mut projection = crate::service::identity::bind::IdentityBinder {
                            config: self.identity.clone(),
                            ..Default::default()
                        };
                        if let (
                            crate::service::identity::bind::Verdict::Verified,
                            _,
                            Some(claims),
                        ) = projection.bind(id, request.zone_ticket.as_deref(), utc_ms())
                        {
                            request.character_name = Some(claims.callsign);
                        }
                    }
                    let name = request.character_name.clone().unwrap_or_default();
                    let cookie = if request.dw_cookie == u32::MAX {
                        self.join
                            .config()
                            .missions
                            .first()
                            .map_or(u32::MAX, |m| m.cookie)
                    } else {
                        request.dw_cookie
                    };
                    if let Some(lease) = self
                        .resume
                        .leases
                        .iter()
                        .find(|l| l.cookie == cookie && l.name.eq_ignore_ascii_case(&name))
                        .cloned()
                    {
                        let (packets, receipt) = self.resume.rejoin(
                            &Rejoin {
                                peer: lease.conn,
                                cookie,
                                name: name.clone(),
                                token,
                                claimed_account: None,
                                time: request.time,
                            },
                            now,
                        );
                        if receipt.outcome == Outcome::Resumed {
                            // Logical seat identities survive socket replacement. Only
                            // the routing table changes; no ship ID is reassigned.
                            self.routes
                                .lock()
                                .unwrap_or_else(|e| e.into_inner())
                                .remove(&id);
                            self.routes
                                .lock()
                                .unwrap_or_else(|e| e.into_inner())
                                .insert(lease.conn, physical);
                            if let Some(meta) = network
                                .metadata
                                .lock()
                                .unwrap_or_else(|e| e.into_inner())
                                .get(&physical)
                            {
                                self.credentials.left(id);
                                self.credentials.joined(lease.conn, meta.address);
                            }
                            if let Some(conn) = self.connections.get_mut(&physical) {
                                conn.logical = lease.conn;
                                conn.authenticated = true;
                            }
                            self.resume.pending.remove(&physical);
                            self.out.extend(
                                packets
                                    .into_iter()
                                    .map(|p| Packet::new(p.recipient, p.messages)),
                            );
                            self.ready_known.insert(lease.conn);
                            if let Some(output) = &mut self.output {
                                output.resume_peer(lease.conn);
                            }
                            let mut burst = self.join.replay_join(lease.conn, utc_ms());
                            // C# Server.Lobby.cs:5320-5324 includes the restored
                            // false ready flag too. H53's fresh seats have no
                            // ready entry; H57's resumed seats do.
                            let ready = self
                                .resume
                                .peers
                                .iter()
                                .flatten()
                                .filter(|p| self.ready_known.contains(&p.conn))
                                .map(|p| {
                                    let mut bytes = vec![0u8; 8];
                                    let msg = messages_036_069::PlayerReady {
                                        f_ready: p.ready,
                                        ship_id: p.ship,
                                    };
                                    msg.encode(&mut bytes).expect("PLAYER_READY fits");
                                    bytes
                                })
                                .collect::<Vec<_>>();
                            if let Some(packet) = burst.iter_mut().rev().find(|p| {
                                p.messages.iter().any(|m| {
                                    m.len() >= 4
                                        && matches!(u16::from_le_bytes([m[2], m[3]]), 121 | 123)
                                })
                            }) {
                                packet.messages.extend(ready);
                            }
                            // Only this newly constructed resume list may be projected.
                            // C# ReconnectGrace.cs:327-353; native fsmission.cpp:4122-4250.
                            for world in worlds.iter_mut() {
                                // As in project(), only the seat's mission owns this view.
                                if world.key.cookie != self.join.snapshot().cookie {
                                    continue;
                                }
                                world
                                    .session
                                    .set_connected(&mut world.live, lease.conn, true);
                                burst = world.session.resume_notices(
                                    &mut world.live,
                                    lease.conn,
                                    burst,
                                    tick,
                                );
                                if let Some(output) =
                                    self.output.as_mut().or(self.resume_output.as_mut())
                                {
                                    output.resume_peer(lease.conn);
                                    let connections = &self.connections;
                                    output.refresh(
                                        self.join.config(),
                                        &self.join.snapshot(),
                                        |peer| {
                                            connections
                                                .values()
                                                .any(|c| c.authenticated && c.logical == peer)
                                        },
                                    );
                                    output.refresh_live(&world.live, &world.session, tick, sim_now);
                                    burst = output.resume_status_dump(lease.conn, burst);
                                }
                            }
                            self.out.extend(burst);
                            let _ = network.tx.try_send(Command::Authenticate(
                                physical,
                                request
                                    .character_name
                                    .as_ref()
                                    .is_some_and(|n| !n.is_empty() && !n.starts_with("mcp-")),
                            ));
                            self.log.line(format!(
                                "[reconnect] resumed ship {}",
                                receipt.ship.unwrap_or(-1)
                            ));
                            continue;
                        }
                        if receipt.outcome == Outcome::Refused {
                            // Do not let a wrong-token connection get the parked name
                            // as a fresh seat. H34 owns the refusal flag/bytes.
                            let outcome = self.logon(utc_ms(), &request, worlds);
                            self.out.extend(outcome.packets);
                            continue;
                        }
                    }
                    let result = self.logon(utc_ms(), &request, worlds);
                    self.out.extend(result.packets);
                    if result.validated {
                        self.tokens.insert(id, token);
                        self.resume.logon_ok(id);
                        if let Some(conn) = self.connections.get_mut(&physical) {
                            conn.authenticated = true;
                        }
                        let _ = network.tx.try_send(Command::Authenticate(
                            physical,
                            request
                                .character_name
                                .as_ref()
                                .is_some_and(|n| !n.is_empty() && !n.starts_with("mcp-")),
                        ));
                    }
                }
                3 => {
                    self.disconnected(physical, true, now);
                    break;
                }
                39 | 41 | 52 | 123
                    if self.session_flight
                        && self
                            .connections
                            .get(&physical)
                            .is_some_and(|c| c.authenticated)
                        && self.join.snapshot().seats.iter().any(|s| s.peer == id) =>
                {
                    let cookie = self.join.snapshot().cookie;
                    if let Some(world) = worlds.iter_mut().find(|w| w.key.cookie == cookie) {
                        self.out.extend(self.teams.message(
                            &mut self.join,
                            &mut world.live,
                            id,
                            message,
                            false,
                            &mut world.session,
                            tick,
                        ));
                    }
                }
                39 => {
                    if let Ok(position) = messages_036_069::PositionReq::decode(message) {
                        self.join.position(id, position.body.side_id);
                    }
                }
                35 => {
                    if self
                        .connections
                        .get(&physical)
                        .is_some_and(|c| c.authenticated)
                        && let Ok(mut ping) = crate::wire::messages::Ping::decode(message)
                        && self.ping.should_answer(id, now)
                    {
                        ping.time_server = now as u32;
                        let mut bytes = vec![0; 16];
                        if let Ok(len) = ping.encode(&mut bytes) {
                            bytes.truncate(len);
                            self.out.push(Packet::single(id, bytes));
                        }
                    }
                }
                45 | 47 | 157
                    if self.social.is_some()
                        && self
                            .connections
                            .get(&physical)
                            .is_some_and(|c| c.authenticated) =>
                {
                    let social = self.social.as_mut().unwrap();
                    social.synchronize(&self.join, |peer| {
                        self.connections.values().any(|c| c.logical == peer)
                    });
                    let packets = social.message(
                        id,
                        message,
                        worlds.first().map_or(0., |w| w.live.stages.last_update),
                    );
                    // H57 retains an explicitly accepted ready flag, including
                    // false; never turn an absent fresh-seat flag into a replay.
                    if fmid == 45
                        && packets.iter().any(|p| {
                            p.messages
                                .iter()
                                .any(|m| m.get(2..4) == Some(&45u16.to_le_bytes()))
                        })
                    {
                        self.ready_known.insert(id);
                        if let Some(peer) = self
                            .resume
                            .peers
                            .iter_mut()
                            .flatten()
                            .find(|p| p.conn == id)
                        {
                            peer.ready = social
                                .owner
                                .state()
                                .seats
                                .iter()
                                .find(|s| s.peer == id)
                                .is_some_and(|s| s.ready);
                        }
                    }
                    self.out.extend(packets);
                }
                23 if self.social.is_some() => self.chat(id, message, now, worlds),
                21 => self.chat(id, message, now, worlds),
                _ => {
                    if self.session_flight
                        && self
                            .connections
                            .get(&physical)
                            .is_some_and(|c| c.authenticated)
                    {
                        for world in worlds.iter_mut() {
                            world.session.set_connected(&mut world.live, id, true);
                            let purchased = world.session.message_with_budget(
                                &mut world.live,
                                id,
                                message,
                                sim_now,
                                tick,
                                now,
                                &mut |peer| {
                                    self.social
                                        .as_mut()
                                        .is_none_or(|s| s.owner.charge_flight_relay(peer))
                                },
                                &mut context,
                            );
                            if matches!(fmid, 4 | 48 | 64 | 67) {
                                super::session_projection::refresh(
                                    &mut self.join,
                                    &mut self.resume,
                                    world,
                                );
                            }
                            for (recipient, bytes) in world.session.packets.drain(..) {
                                if let Ok(frame) = frame::Frame::unpack(&bytes) {
                                    self.out.push(Packet::new(
                                        recipient,
                                        frame.messages().map(<[u8]>::to_vec).collect(),
                                    ));
                                }
                            }
                            if purchased {
                                // Dispose the C# purchase batch before routing the next
                                // inbound message (Ship.cs:412-429; fsship.cpp:694-735).
                                self.freeze_out();
                                let key = world.session.binding(id).unwrap();
                                let ship = world.live.state.ships.ship(key.identity).unwrap();
                                let notice = super::live::session::Session::purchase_notice(
                                    &world.live,
                                    key.identity,
                                );
                                for (recipient, other) in world.session.bindings() {
                                    if self
                                        .connections
                                        .values()
                                        .any(|c| c.authenticated && c.logical == recipient)
                                        && (recipient == id
                                            || (self.output.as_ref().is_some_and(|o| {
                                                o.teammate_exported(recipient, key.identity)
                                            }) && world
                                                .live
                                                .state
                                                .ships
                                                .ship(other.identity)
                                                .is_some_and(|s| s.side == ship.side)))
                                    {
                                        self.out.push(Packet::single(recipient, notice.clone()));
                                    }
                                }
                            }
                            world.session.receipts.clear();
                        }
                    }
                }
            }
        }
    }
    fn chat(
        &mut self,
        id: u32,
        message: &[u8],
        now: i64,
        worlds: &mut [super::world::RuntimeWorld],
    ) {
        let Ok(chat) = messages_001_035::ChatMessage::decode(message) else {
            return;
        };
        let bytes = chat.message.as_deref().unwrap_or_default();
        let text = latin1(bytes);
        let peers = self.admin_peers();
        let missions = self.admin_missions();
        let world = admin::World {
            peers: &peers,
            missions: &missions,
            local_training: false,
        };
        let Some(peer) = world.peer(id) else { return };
        let (consumed, effects) =
            self.credentials
                .chat(&mut self.admin, peer, &world, &text, now as f64 / 1000.);
        self.effects(effects);
        if !consumed && let Some(social) = &mut self.social {
            social.synchronize(&self.join, |peer| {
                self.connections.values().any(|c| c.logical == peer)
            });
            let mut packets = social.owner.chat(
                id,
                &crate::session::social::Chat {
                    target: chat.chat_target,
                    recipient: chat.oid_recipient,
                    message: text,
                    voice_over: chat.voice_over,
                    command_id: i16::from(chat.command_id),
                    object_model: chat.b_object_model,
                    oid_target: chat.oid_target,
                    ot_target: chat.ot_target,
                },
            );
            // A voice-only message may have no CB_ZTS item. H55 owns routing,
            // capping and sender stamping; preserve the original nullable blob
            // at the host codec boundary (ChatMessage.cs:103-106;
            // Dispatch.cs:665-683; native Messages.h:214-223).
            if chat.message.is_none() {
                for packet in &mut packets {
                    for message in &mut packet.messages {
                        if let Ok(mut relay) = messages_001_035::ChatMessage::decode(message) {
                            relay.message = None;
                            let mut bytes = vec![0; messages_001_035::ChatMessage::FIXED_SIZE];
                            relay.encode(&mut bytes).expect("nullable chat relay");
                            *message = bytes;
                        }
                    }
                }
            }
            // SC1 records one successful relay, regardless of audience size
            // (Server.Dispatch.cs:659-662; port telemetry).
            if !packets.is_empty()
                && let Some(world) = worlds
                    .iter_mut()
                    .find(|w| w.key.cookie == self.join.snapshot().cookie)
            {
                world.live.state.skills.record(
                    Some(peer.side_id),
                    if chat.voice_over >= 0 { 30 } else { 29 },
                );
            }
            self.out.extend(packets);
        }
    }
    fn effects(&mut self, effects: admin::Effects) {
        self.booted.extend(effects.booted);
        self.time_scale = effects.timescale.or(self.time_scale);
        for logical in effects.closes {
            if let Some(physical) = self
                .routes
                .lock()
                .unwrap_or_else(|e| e.into_inner())
                .get(&logical)
                .copied()
            {
                self.close_after_publish.push((logical, physical));
            }
        }
        for line in effects.console {
            self.log.line(line);
        }
        for frame in effects.frames {
            if let Ok(packet) = frame::Frame::unpack(&frame.bytes) {
                self.out.push(Packet::new(
                    frame.peer,
                    packet.messages().map(<[u8]>::to_vec).collect(),
                ));
            }
        }
    }
    fn admin_peers(&self) -> Vec<admin::Peer> {
        self.join
            .snapshot()
            .seats
            .into_iter()
            .map(|s| admin::Peer {
                id: s.peer,
                name: s.name,
                ship_id: s.ship_id,
                side_id: s.side_id,
                side_name: self
                    .join
                    .config()
                    .world
                    .sides
                    .iter()
                    .find(|side| side.id == s.side_id)
                    .map(|s| s.name.clone())
                    .unwrap_or_default(),
                station_id: (s.station_id >= 0).then_some(s.station_id),
                mission: Some(0),
                sector_id: Some(s.sector_id),
                sector_name: self
                    .join
                    .config()
                    .world
                    .sectors
                    .iter()
                    .find(|sector| sector.id == s.sector_id)
                    .map(|s| s.name.clone())
                    .unwrap_or_default(),
                ..Default::default()
            })
            .collect()
    }
    fn admin_missions(&self) -> Vec<admin::Mission> {
        self.join
            .config()
            .missions
            .iter()
            .map(|m| admin::Mission {
                name: "RS-H53 join".into(),
                stage: match m.stage {
                    0 => "NotStarted",
                    1 => "Starting",
                    2 => "Started",
                    _ => "Over",
                }
                .into(),
                not_started: m.stage == 0,
                sides: m
                    .sides
                    .iter()
                    .map(|s| admin::Side {
                        id: s.id,
                        name: s.name.clone(),
                    })
                    .collect(),
                sectors: self
                    .join
                    .config()
                    .world
                    .sectors
                    .iter()
                    .map(|s| admin::Sector {
                        id: s.id,
                        name: s.name.clone(),
                    })
                    .collect(),
            })
            .collect()
    }
    // Console commands and skill snapshots precede Drain/mission updates,
    // exactly Server.Broadcast.cs:102-103 and Server.Skills.cs:11-15.
    fn console_pass(
        &mut self,
        now: i64,
        owner: &Owner<'_>,
        console: &mpsc::Receiver<String>,
        worlds: &[super::world::RuntimeWorld],
    ) {
        for line in console.try_iter().take(64) {
            self.admin.console.request(&line);
        }
        let peers = self.admin_peers();
        let missions = self.admin_missions();
        let world = admin::World {
            peers: &peers,
            missions: &missions,
            local_training: false,
        };
        let effects = self.admin.process(
            &world,
            &console::Status {
                connections: self.connections.len(),
                ticks: owner.ticks as u64,
                overruns: owner.overruns as u64,
                ..Default::default()
            },
            now,
        );
        self.effects(effects);
        // Server.Skills.cs:11-15 reads each live Mission.Skills on request.
        // Take/restore uses H65's existing latch on this single owner thread;
        // the sparse snapshot allocates only for a requested query.
        if self.admin.skills.take() {
            self.admin.set_skill_rows(
                worlds
                    .iter()
                    .map(|w| w.live.state.skills.snapshot())
                    .collect(),
            );
            self.admin.skills.request();
            for line in self.admin.skills_print() {
                self.log.line(line);
            }
        }
    }
    fn advance(&mut self, network: &Network, now: i64) {
        self.out.extend(self.join.advance(utc_ms()));
        for s in self.join.snapshot().seats {
            if !self.resume.ships.contains_key(&s.ship_id) {
                let token = self.tokens.get(&s.peer).copied().unwrap_or(0);
                self.resume.seat(
                    resume::Seat {
                        peer: s.peer,
                        ship: s.ship_id,
                        name: s.name,
                        side: s.side_id,
                        sector: s.sector_id,
                        station: (s.station_id >= 0).then_some(s.station_id),
                        hull: s.hull_id,
                        token,
                        ready: false,
                        account: self.join.logon_session().binder().peers.get(&s.peer).map(
                            |identity| resume::Account {
                                account: identity.claims.sub.clone(),
                            },
                        ),
                        wallet: i64::from(s.money),
                        value: 0,
                        controls_neutral: true,
                    },
                    now,
                );
            }
        }
        let before = self
            .resume
            .leases
            .iter()
            .map(|l| (l.conn, l.ship))
            .collect::<Vec<_>>();
        let (departures, _) = self.resume.advance(now);
        self.out.extend(
            departures
                .into_iter()
                .map(|p| Packet::new(p.recipient, p.messages)),
        );
        for (peer, ship) in before {
            if self.resume.ships.get(&ship).is_none_or(|s| !s.alive) {
                // H57 already encoded the native retirement/departure above.
                // Retire H53/H54 membership too, without a second announcement.
                // ReconnectGrace.cs:370-392; native FedSrv.CPP:4549-4566.
                self.join.leave(peer, false);
                self.teams.departed(peer, false);
                if let Some(output) = &mut self.output {
                    output.retire_peer(peer);
                }
                self.tokens.remove(&peer);
                self.ready_known.remove(&peer);
            }
        }
        let deadline = self.join.config().logon.pre_logon_timeout_ms;
        let timed_out = self
            .connections
            .iter()
            .filter(|(_, c)| !c.authenticated && deadline > 0 && now - c.accepted >= deadline)
            .map(|(p, _)| *p)
            .collect::<Vec<_>>();
        for physical in timed_out {
            self.disconnected(physical, false, now);
            let _ = network.tx.try_send(Command::Close(physical));
        }
        network
            .listing
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .players = self.resume.peer_count() as i32;
    }
}
// H34/H33's shared admission clock is UTC (IdentityBinder::bind). Transport,
// H57 grace and the tick owner retain their independent monotonic clocks.
fn utc_ms() -> i64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map_or(0, |d| d.as_millis() as i64)
}
fn latin1(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| char::from(*byte)).collect()
}

/// Stdin is command input only. EOF flushes the last bounded command and ends
/// this worker; it NEVER requests a drain (C# Server.Console.cs:49-72).
fn console_reader() -> mpsc::Receiver<String> {
    let (tx, rx) = mpsc::sync_channel(64);
    thread::spawn(move || {
        let mut input = io::stdin().lock();
        let mut byte = [0u8; 1];
        let mut line = Vec::with_capacity(1024);
        let mut discarded = false;
        loop {
            match input.read(&mut byte) {
                Ok(0) | Err(_) => {
                    if !line.is_empty() && !discarded {
                        let _ = tx.try_send(String::from_utf8_lossy(&line).into_owned());
                    }
                    return;
                }
                Ok(_) => {
                    if byte[0] == b'\n' {
                        if !discarded {
                            let _ = tx.try_send(
                                String::from_utf8_lossy(&line)
                                    .trim_end_matches('\r')
                                    .to_owned(),
                            );
                        }
                        line.clear();
                        discarded = false;
                    } else if line.len() < 4096 {
                        line.push(byte[0]);
                    } else {
                        discarded = true;
                    }
                }
            }
        }
    });
    rx
}

// Ordinary and lobby-created worlds share every host/stage initialization.
// C# Server.Lifecycle.cs:1580-1718; Server.Provisioning.cs:126-142.
fn initialize_worlds(
    owner: &mut Owner<'_>,
    boot: &Bootstrap,
    worlds: &mut [super::world::RuntimeWorld],
) -> Result<(), super::StartupError> {
    if !worlds.is_empty() {
        if worlds.len() != 1
            || boot.join.missions.len() != 1
            || worlds[0].key.cookie != boot.join.missions[0].cookie
        {
            return Err(super::StartupError(
                "unsupported setting ServerConfig.Games: requires one matching cold/live mission"
                    .into(),
            ));
        }
        let world = &mut worlds[0];
        // RS-F10: H51's storage is sized from the mission (players per team ×
        // sides, the live actors + peers, the map's sectors, the core's hull
        // catalog, the live stations), so the old bounded-registry refusal is
        // gone. The one limit kept is the one the C# server also enforces: the
        // per-team cap is a MISSIONDEF byte and its validator refuses a value
        // above 200 (`MissionParamsMsg.Validate`, Allegiance.Core/Wire/
        // MissionParamsMsg.cs:548-549; native `nMaxPlayersPerTeam` is an
        // `unsigned char` validated to 1..=200, Igc/igc.h:1212,1452-1456).
        let max_peers = boot.join.missions[0].max_players_per_team;
        if max_peers > 200 {
            return Err(super::StartupError(
                "unsupported setting ServerConfig.Games.MaxPlayersPerTeam: exceeds the MISSIONDEF per-team cap (1..=200, MissionParamsMsg.cs:548; native igc.h:1452-1456)".into(),
            ));
        }
        if boot
            .join
            .missions
            .iter()
            .any(|m| m.stage != 0 && m.allow_defections)
        {
            return Err(super::StartupError(
                "sessionFlight fixture Started defections require the H43 side-reset adapter"
                    .into(),
            ));
        }
        world.live.stages.stage = match boot.join.missions[0].stage {
            0 => crate::world::Stage::NotStarted,
            1 => crate::world::Stage::Starting,
            2 => crate::world::Stage::Started,
            _ => crate::world::Stage::Over,
        };
        world.live.state.ships.started = world.live.stages.stage == crate::world::Stage::Started;
        if boot.settings.fixture {
            // The C# process fixture changes Stage after Boot, so its first
            // Started Update lazily anchors payday at period + interval
            // (Mission.cs:1172-1173), rather than the standalone live driver's
            // explicit start at zero. No peers exist at this cold boundary.
            world.live.state.economy.initial_payday(owner.period);
            world.live.state.economy.clear_messages();
            // Marking a fixture Started bypasses CompleteStartCountdown's
            // initial distribution (Server.Lobby.cs:2259-2279). Its booted
            // Side.Money is zero, so the first payday contains income alone.
            let economy = &mut world.live.state.economy;
            for side in &mut economy.cfg.sides[..economy.cfg.side_count] {
                side.money = 0;
            }
            world.live.stages.next_payday = world.live.state.economy.next_payday();
        }
        if !boot.settings.fixture {
            owner
                .world_mut(world.key)
                .expect("configured mission")
                .stage = world.live.stages.stage;
        }
        world.session.fixture_launch = boot.session_flight;
        world.live.state.host = Some(super::live::death::Host::new(
            boot.cold[0].options.population.mission_seed,
            number(&boot.settings.values["games"][0], "lives", 32767.) as i16,
        ));
        world.live.state.host.as_mut().unwrap().side_names.extend(
            boot.join
                .world
                .sides
                .iter()
                .map(|s| (s.id, s.name.as_bytes().to_vec())),
        );
    }

    Ok(())
}

type StagedClaim<'a> = (
    Owner<'a>,
    Vec<super::world::RuntimeWorld>,
    super::matchplay::Game,
    super::output::Output,
);
fn stage_claim<'a>(
    current: &Owner<'a>,
    boot: &'a Bootstrap,
) -> Result<StagedClaim<'a>, super::StartupError> {
    let mut staged = Owner::new(boot.settings.updates_per_second);
    staged.set_cookie_counter(current.next_cookie());
    staged.ship_ids.set_counter(current.ship_ids.counter());
    staged.now = current.now;
    staged.ticks = current.ticks;
    staged.time_scale = current.time_scale;
    staged.overruns = current.overruns;
    staged.paused = current.paused;
    let mut worlds = super::world::boot(&mut staged, &boot.cold)?;
    initialize_worlds(&mut staged, boot, &mut worlds)?;
    let game = super::matchplay::Game::configured(boot, &worlds[0])?;
    worlds[0].live.stages.countdown_duration = game.matcher.goals.duration;
    worlds[0].live.stages.countdown_start = game.matcher.countdown_start;
    let output = super::output::Output::new(&boot.settings, &boot.join)?;
    super::listing::Listing::new(boot).map_err(super::StartupError)?;
    Ok((staged, worlds, game, output))
}

pub fn run(initial_boot: Bootstrap, signals: &Signals) -> Result<i32, super::StartupError> {
    // A single retained cold assembly gives borrowed H23 inputs the same
    // lifetime as Owner, without leaking a mission or changing fixed APIs.
    let claimed_boot = std::cell::OnceCell::<Box<super::claimed::Retained>>::new();
    let mut retained_next = &claimed_boot;
    let mut claimed_scope: Option<(crate::world::WorldKey, f64)> = None;
    let mut lobby_dirty = 0i64;
    let mut boot = &initial_boot;
    // Cold adapters/capacity checks complete before any listener binds.
    // C# Server.Lifecycle.cs:87-91 assembles missions before StartNetworking.
    let mut owner = Owner::new(boot.settings.updates_per_second);
    owner.time_scale = boot
        .settings
        .effective
        .get("liveSettings.timeScale")
        .and_then(|v| v.as_f64())
        .unwrap_or(1.0);
    let mut worlds = super::world::boot(&mut owner, &boot.cold)?;
    initialize_worlds(&mut owner, boot, &mut worlds)?;

    let mut game = if boot.normal_game {
        if worlds.len() != 1 {
            return Err(super::StartupError(
                "normalGameScenario requires one cold world".into(),
            ));
        }
        Some(super::matchplay::Game::new(boot, &worlds[0])?)
    } else if !boot.settings.fixture && !worlds.is_empty() {
        Some(super::matchplay::Game::configured(boot, &worlds[0])?)
    } else {
        None
    };
    if let Some(game) = &game {
        // Timeout suppresses the same-tick payday before the host declares
        // the result (Mission.cs:1171-1174; native fsmission.cpp:2508-2516).
        worlds[0].live.stages.countdown_duration = game.matcher.goals.duration;
        worlds[0].live.stages.countdown_start = game.matcher.countdown_start;
    }
    let logging = Logging::start(flag(&boot.settings.values, "consoleVerbose", false))?;
    let log = logging.log.clone();
    let mut ingress = ingress::Ingress::<()>::new(ingress::Settings::default());
    let mut network = Network::start(boot.settings.clone(), ingress.producer())?;
    {
        let mut listing = network.listing.lock().unwrap_or_else(|e| e.into_inner());
        listing.name = boot.settings.values["games"][0]["name"]
            .as_str()
            .unwrap_or("")
            .into();
        listing.map = boot.settings.values["games"][0]["map"]
            .as_str()
            .unwrap_or("")
            .into();
        listing.version = boot.join.world.core_version.to_string();
    }
    let routes: Routes = Arc::new(Mutex::new(BTreeMap::new()));
    let sink_routes = routes.clone();
    let tx = network.tx.clone();
    let publisher = Publisher::new(
        Box::new(move |offer: &Offer<'_>| {
            let physical = sink_routes
                .lock()
                .unwrap_or_else(|e| e.into_inner())
                .get(&offer.delivery.peer)
                .copied();
            if let Some(peer) = physical {
                tx.send(Command::Send {
                    peer,
                    bytes: offer.bytes.to_vec(),
                    guaranteed: offer.delivery.guaranteed,
                    key: offer.delivery.key,
                })
                .map_err(|_| SendFailure("socket owner stopped".into()))?;
            }
            Ok(())
        }),
        Options {
            pending_stream_index: boot
                .settings
                .effective
                .get("broadcast.pendingStreamIndex")
                .and_then(|v| v.as_bool())
                .unwrap_or(false),
        },
    );
    let mut process = Process::new(boot, routes, log.clone())?;
    // Every cold world projects its canonical live session and periodic state.
    // The explicit sessionFlight fixture only adds the one-time launch input.
    // C# Server.Lifecycle.cs:953-1008; Server.Broadcast.cs:405-550.
    process.session_flight = !worlds.is_empty();
    if process.session_flight {
        *process.join.logon_session_mut().ship_allocation_mut().0 = owner.ship_ids.counter();
    }
    let mut directory =
        Directory::start(boot, &network, log.clone()).map_err(super::StartupError)?;
    let updates = Updates::start(&boot.settings, log.clone())?;
    let commands = console_reader();
    let start = Instant::now();
    let mut dilation = if boot.settings.fixture {
        None
    } else {
        // Reuse the resolved config's existing normalized values; no second
        // config parser or environment pass on the ticking path.
        Some(super::configured::dilation::Dilation::from_settings(
            &boot.settings,
            owner.period,
        ))
    };
    let period = Duration::from_secs_f64(owner.period);
    let mut next = Instant::now();
    // One readiness record per enabled listener, after all binds succeeded.
    // No health sidecar/HTTP service or fallback endpoint is introduced.
    println!("port={}", network.tcp_port);
    if let Some(port) = network.ws_port {
        println!("ws_port={port}");
    }
    if let Some(port) = network.udp_port {
        println!("udp_port={port}");
    }
    if let Some(port) = network.discovery_port {
        println!("discovery_port={port}");
    }
    io::stdout().flush()?;
    loop {
        if let Some(trigger) = signals.trigger() {
            process
                .admin
                .drain
                .request(trigger, start.elapsed().as_millis() as i64);
            break;
        }
        if network.is_finished() {
            return Err(super::StartupError(
                "socket owner stopped unexpectedly".into(),
            ));
        }
        // Test-only terminal boundary: the public scenario drains the complete
        // rotation tick across independent transport lanes before SIGTERM.
        if boot.freeze_after_rotation && game.as_ref().is_some_and(|g| g.rotations != 0) {
            thread::sleep(Duration::from_millis(5));
            continue;
        }
        // Match the integration fixture's existing C# clock hold. No ordinary
        // config can enable this explicit process-fixture observation seam.
        if boot.sync_to_client
            && !network
                .data_received
                .load(std::sync::atomic::Ordering::Acquire)
            && start.elapsed() < Duration::from_secs(5)
        {
            next = Instant::now();
            thread::sleep(Duration::from_millis(1));
            continue;
        }
        let now = Instant::now();
        if now < next {
            thread::sleep((next - now).min(Duration::from_millis(5)));
            continue;
        }
        let tick_start = Instant::now();
        let ms = start.elapsed().as_millis() as i64;
        process.console_pass(ms, &owner, &commands, &worlds);
        owner.step(&mut |owner, event| {
            if event == tick::Event::Step("drain") {
                ingress.drain(ingress::Limits::default(), |ingress, event| {
                    match event {
                        ingress::Event::Joined { peer, .. } => process.joined(peer, &network, ms),
                        ingress::Event::Packet { peer, body, .. } => {
                            if process.session_flight {
                                let mut reserved =
                                    process.join.config().logon.reserved_ship_ids.clone();
                                for world in &worlds {
                                    reserved.extend(
                                        world
                                            .live
                                            .entities()
                                            .filter(|e| {
                                                e.kind == super::live::registry::ObjectKind::Ship
                                                    && e.sector.is_some()
                                            })
                                            .map(|e| e.wire),
                                    );
                                }
                                let (_, ids) =
                                    process.join.logon_session_mut().ship_allocation_mut();
                                *ids = reserved;
                            }
                            // One validated frame, one message router in wire order.
                            // Native FedSrv.CPP:4851-4864; C# Dispatch.cs:420-537.
                            process.dispatch(
                                peer,
                                body,
                                &network,
                                ms,
                                &mut worlds,
                                owner.ticks as u32,
                                owner.now,
                            );
                            if !flag(&boot.settings.values, "broadcast.immutableSnapshot", true) {
                                process.publish_inline(&publisher, owner.ticks);
                            }
                        }
                        ingress::Event::Left { peer } => {
                            process.disconnected(peer, false, ms);
                            ingress.producer().remove_peer_accounting(peer);
                            network
                                .metadata
                                .lock()
                                .unwrap_or_else(|e| e.into_inner())
                                .remove(&peer);
                        }
                        ingress::Event::SessionLost => {}
                    }
                    Ok::<(), ()>(())
                });
            }
            if event == tick::Event::Step("preLogonTimeouts") {
                let mut reserved = process.fixed_ship_reservations.clone();
                reserved.extend(
                    worlds
                        .iter()
                        .flat_map(|w| w.live.state.actors.iter().map(|a| a.wire_id)),
                );
                *process.join.logon_session_mut().ship_allocation_mut().1 = reserved;
                process.project(true, owner.ticks as u32, owner.now, &worlds);
                for world in &mut worlds {
                    let economy = &mut world.live.state.peer_economy;
                    let peers: Vec<_> = economy.bindings.iter().map(|&(_, peer)| peer).collect();
                    for peer in peers {
                        let active = process
                            .connections
                            .values()
                            .any(|c| c.authenticated && c.logical == peer);
                        economy.connection(peer, active);
                    }
                }
            }
            if let tick::Event::Mission(key) = event {
                // Server.AllocateShipId walks every mission plus seated and
                // pending peers (Server.Docking.cs:2252-2284). H34 keeps the
                // scalar; H24 supplies the same collision-skip law to H49.
                let seats = process.join.snapshot();
                let mut reserved: Vec<_> = seats
                    .seats
                    .iter()
                    .map(|s| s.ship_id)
                    .chain(seats.pending.iter().map(|s| s.ship_id))
                    .collect();
                reserved.extend(
                    worlds
                        .iter()
                        .filter(|w| w.key != key)
                        .flat_map(|w| w.live.state.actors.iter().map(|a| a.wire_id)),
                );
                let next = *process.join.logon_session_mut().ship_allocation_mut().0;
                let Some(world) = worlds.iter_mut().find(|world| world.key == key) else {
                    return Ok(());
                };
                world.live.set_server_ship_allocator(next, &reserved);
                world
                    .live
                    .update(owner.now)
                    .map_err(|_| tick::CallbackError)?;
                let next = world.live.server_ship_counter();
                *process.join.logon_session_mut().ship_allocation_mut().0 = next;
                owner.ship_ids.set_counter(next);
                world.registry.refresh(
                    &mut world.live,
                    owner.world_mut(key).expect("active incarnation"),
                );
                if process.session_flight {
                    super::session_projection::refresh(
                        &mut process.join,
                        &mut process.resume,
                        world,
                    );
                    process
                        .teams
                        .synchronize(&mut process.join, &mut world.live, &world.session);
                }
            }
            if let tick::Event::Step(stage @ ("rescues" | "stationRescues" | "treasurePickups")) =
                event
            {
                for world in &mut worlds {
                    world.live.host_phase(stage, owner.now);
                    if process.session_flight {
                        super::session_projection::refresh(
                            &mut process.join,
                            &mut process.resume,
                            world,
                        );
                    }
                    for (recipient, bytes) in world.live.state.peer_economy.packets.drain(..) {
                        let frame = frame::Frame::unpack(&bytes).expect("host economy frame");
                        process.out.push(Packet::new(
                            recipient,
                            frame.messages().map(<[u8]>::to_vec).collect(),
                        ));
                    }
                }
            }
            if event == tick::Event::Step("lastBaseObjectives") {
                for world in &mut worlds {
                    world.live.objective_packets(owner.now);
                    for (recipient, bytes) in world.live.state.peer_economy.packets.drain(..) {
                        if let Ok(frame) = frame::Frame::unpack(&bytes) {
                            process.out.push(Packet::new(
                                recipient,
                                frame.messages().map(<[u8]>::to_vec).collect(),
                            ));
                        }
                    }
                }
            }
            if event == tick::Event::Step("npcAutoLaunch") {
                for world in &mut worlds {
                    world.session.auto_launch(&mut world.live, owner.now);
                    super::session_projection::refresh(
                        &mut process.join,
                        &mut process.resume,
                        world,
                    );
                }
            }
            if event == tick::Event::Step("startCountdowns")
                && let Some(social) = &mut process.social
            {
                social.synchronize(&process.join, |peer| {
                    process.connections.values().any(|c| c.logical == peer)
                });
                process.out.extend(social.advance(owner.now));
                // Ordinary starts belong to H55. Explicit process fixtures
                // retain their H52/scripted stage owner, while still sharing
                // H55's debt/refill and readiness handlers.
                if !boot.settings.fixture {
                    let stage = social.owner.stage();
                    process.join.match_reset_projection_mut().0[0].stage = stage;
                    for world in &mut worlds {
                        world.live.stages.stage = match stage {
                            0 => crate::world::Stage::NotStarted,
                            1 => crate::world::Stage::Starting,
                            2 => crate::world::Stage::Started,
                            _ => crate::world::Stage::Over,
                        };
                        world.live.state.ships.started = stage == 2;
                        owner
                            .world_mut(world.key)
                            .expect("configured stage owner")
                            .stage = world.live.stages.stage;
                        if let Some(m) = process.resume.missions.get_mut(&world.key.cookie) {
                            m.stage = stage;
                        }
                        if let Some(g) = &mut game {
                            g.matcher.stage = world.live.stages.stage;
                        }
                    }
                }
            }
            if event == tick::Event::Step("countdownClock")
                && let Some(social) = &process.social
            {
                process.out.extend(social.clock(owner.now));
            }
            if event == tick::Event::Step("periodicRules")
                && let Some(game) = game.as_mut()
            {
                game.refresh(&worlds[0], &process.join, owner.now, |peer| {
                    process.connections.values().any(|c| c.logical == peer)
                });
                if game.matcher.countdown(owner.now, false).expired {
                    process.flush_match_events(
                        &worlds[0],
                        owner.ticks as u32,
                        owner.now,
                        &publisher,
                    );
                    let mut matcher = game.matcher.clone();
                    let mut failure = None;
                    let declared = super::services::MatchEnd {
                        publisher: &publisher,
                        updates: &updates,
                        tick: owner.ticks,
                    }
                    .countdown(&mut matcher, owner.now, || {
                        if let Err(error) = process.rotate_match(boot, owner, &mut worlds, game, ms)
                        {
                            failure = Some(error);
                        }
                    });
                    if let Some(error) = failure {
                        process
                            .log
                            .line(format!("[normal-fixture] rotation failed: {error}"));
                        return Err(tick::CallbackError);
                    }
                    if declared {
                        matcher.stage = crate::world::Stage::NotStarted;
                        game.matcher = matcher;
                    }
                }
            }
            if event == tick::Event::Advanced {
                process.current_time_scale = owner.time_scale;
                process.advance(&network, ms);
                if process.session_flight {
                    let snapshot = process.join.snapshot();
                    for world in &mut worlds {
                        if world.key.cookie == snapshot.cookie {
                            process.teams.synchronize(
                                &mut process.join,
                                &mut world.live,
                                &world.session,
                            );
                            world.session.flight.tick = owner.ticks as u32;
                            world
                                .session
                                .synchronize(
                                    &mut world.live,
                                    process.join.config(),
                                    &snapshot,
                                    |peer| process.connections.values().any(|c| c.logical == peer),
                                )
                                .map_err(|_| tick::CallbackError)?;
                            for (recipient, bytes) in world.session.packets.drain(..) {
                                let frame =
                                    frame::Frame::unpack(&bytes).expect("live session output");
                                process.out.push(Packet::new(
                                    recipient,
                                    frame.messages().map(<[u8]>::to_vec).collect(),
                                ));
                            }
                            world.registry.refresh(
                                &mut world.live,
                                owner.world_mut(world.key).expect("active incarnation"),
                            );
                            world.registry.session_peers(
                                &world.session,
                                owner.world_mut(world.key).expect("active incarnation"),
                            );
                            super::session_projection::ownership(
                                &process.join,
                                &mut process.resume,
                                &world.live,
                            );
                        }
                    }
                }
            }
            if event == tick::Event::Encode {
                for logical in std::mem::take(&mut process.booted) {
                    let physical = process
                        .routes
                        .lock()
                        .unwrap_or_else(|e| e.into_inner())
                        .get(&logical)
                        .copied();
                    if let Some(physical) = physical {
                        process.disconnected(physical, true, ms);
                    }
                }
                if let Some(scale) = process.time_scale.take() {
                    owner.time_scale = f64::from(scale);
                }
                let mut builder = publisher.begin(owner.ticks).expect("live publisher");
                process.project(false, owner.ticks as u32, owner.now, &worlds);
                for offer in process.emissions.0.drain(..) {
                    builder.queue_frozen(
                        offer.peer,
                        &offer.bytes,
                        offer.key,
                        offer.guaranteed,
                        Category::Other,
                    );
                }
                for (logical, physical) in process.close_after_publish.drain(..) {
                    let routes = process.routes.clone();
                    let tx = network.tx.clone();
                    builder.add_after_publish(move || {
                        let _ = tx.send(Command::Close(physical));
                        routes
                            .lock()
                            .unwrap_or_else(|e| e.into_inner())
                            .remove(&logical);
                    });
                }
                builder.complete();
            }
            Ok(())
        });
        if boot.session_flight {
            publisher.flush();
            for world in &mut worlds {
                world
                    .session
                    .launch_pending_fixture(&mut world.live, owner.ticks as u32)?;
                super::session_projection::refresh(&mut process.join, &mut process.resume, world);
                for (recipient, bytes) in world.session.packets.drain(..) {
                    let frame = frame::Frame::unpack(&bytes).expect("fixture launch frame");
                    process.out.push(Packet::new(
                        recipient,
                        frame.messages().map(<[u8]>::to_vec).collect(),
                    ));
                }
            }
            process.publish_inline(&publisher, owner.ticks);
        }
        if let Some(directory) = directory.as_mut() {
            let mut per_side = [0; 6];
            for peer in process.resume.peers.iter().flatten() {
                if let Some(side) = process
                    .resume
                    .ships
                    .get(&peer.ship)
                    .and_then(|ship| ship.side)
                    .filter(|side| (0..6).contains(side))
                {
                    per_side[side as usize] += 1;
                }
            }
            // PlayerCreated's no-show lifecycle belongs only to a claimed
            // world, never an ordinary configured or authored fixture mission.
            // C# Periodic.cs:80-124; native FedSrv.CPP:7871-7910.
            if !owner.paused
                && let Some((key, created_at)) = claimed_scope
            {
                let snapshot = process.join.snapshot();
                if super::claimed::no_shows(
                    created_at,
                    owner.now,
                    snapshot.pending.len(),
                    process.resume.peer_count(),
                ) {
                    if let Some(world) = owner.world_mut(key) {
                        world.disposed = true;
                    }
                    worlds.clear();
                    game = None;
                    process.output = None;
                    process.resume_output = None;
                    process.social = None;
                    process.session_flight = false;
                    process.teams = Default::default();
                    process.resume.missions.remove(&key.cookie);
                    process.resume.sides.clear();
                    process.resume.ships.clear();
                    process.resume.leases.clear();
                    process.resume.caches = Default::default();
                    process.resume.pending_join.clear();
                    // These are mission projections. Physical connections,
                    // guards, identity replay history and ship allocation stay.
                    let admission = JoinSession::new(initial_boot.join.clone());
                    *process.join.claimed_config_mut() = initial_boot.join.clone();
                    *process.join.logon_session_mut().claimed_config_mut() =
                        admission.logon_session().config().clone();
                    let (_, scores, sides) = process.join.match_reset_projection_mut();
                    scores.clear();
                    sides.clear();
                    let (leaders, owner_side) = process.join.ownership_projection_mut();
                    leaders.clear();
                    *owner_side = None;
                    process.join.live_world_projection_mut().1.clear();
                    boot = &initial_boot;
                    claimed_scope = None;
                    lobby_dirty = lobby_dirty.wrapping_add(1);
                    directory
                        .publish_missions(boot, lobby_dirty)
                        .map_err(super::StartupError)?;
                    {
                        let mut listing = network.listing.lock().unwrap_or_else(|e| e.into_inner());
                        listing.name.clear();
                        listing.map.clear();
                    }
                    log.line(format!("[periodic] no one showed up for player-created mission (cookie {}), killing it (FedSrv.CPP:7906)",key.cookie));
                }
            }
            while !owner.paused
                && let Some(claim) = directory.take_claimed()
            {
                // C# Provisioning.cs:59-142 rechecks capacity, validates and
                // assembles on the simulation owner before ready(cookie).
                let prepared = if !worlds.is_empty() || !process.join.config().missions.is_empty() {
                    Err(super::StartupError(
                        "one canonical live mission is currently supported".into(),
                    ))
                } else if process.join.config().missions.len()
                    >= number(&boot.settings.values, "maxGames", 99.) as usize
                {
                    Err(super::StartupError("server game limit reached".into()))
                } else {
                    super::claimed::prepare(&boot.settings, &claim)
                };
                match prepared {
                    Err(error) => {
                        log.line(format!(
                            "[provision] request {} refused: {}",
                            claim.id, error
                        ));
                        directory.complete(claim.id, None);
                    }
                    Ok(prepared) => {
                        let cookie = owner.next_cookie().wrapping_add(1);
                        let mut prepared = prepared;
                        prepared.join.missions[0].cookie = cookie;
                        let node = retained_next.get_or_init(|| {
                            Box::new(super::claimed::Retained {
                                boot: prepared,
                                next: std::cell::OnceCell::new(),
                            })
                        });
                        retained_next = &node.next;
                        let retained = &node.boot;
                        // Assemble against a private empty owner first. A bad
                        // asset or host projection cannot leave a partial world
                        // in the ticking owner or publish a ready cookie.
                        let staged = stage_claim(&owner, retained);
                        match staged {
                            Err(error) => {
                                log.line(format!(
                                    "[provision] request {} refused: {}",
                                    claim.id, error
                                ));
                                directory.complete(claim.id, None);
                            }
                            Ok((staged_owner, created, staged_game, staged_output)) => {
                                owner = staged_owner;
                                let admission = JoinSession::new(retained.join.clone());
                                *process.join.claimed_config_mut() = retained.join.clone();
                                *process.join.logon_session_mut().claimed_config_mut() =
                                    admission.logon_session().config().clone();
                                *process.join.logon_session_mut().ship_allocation_mut().0 =
                                    owner.ship_ids.counter();
                                process.resume.add_mission(
                                    resume::Mission {
                                        cookie,
                                        epoch: 1,
                                        stage: 0,
                                        owner_side: None,
                                    },
                                    retained.join.missions[0]
                                        .sides
                                        .iter()
                                        .map(|s| resume::Side {
                                            id: s.id,
                                            leader: None,
                                            auto_accept: true,
                                            active: true,
                                        })
                                        .collect(),
                                );
                                process.social = Some(super::configured::social::Social::new(
                                    &retained.settings,
                                    &process.join,
                                ));
                                game = Some(staged_game);
                                process.output = Some(staged_output);
                                process.session_flight = true;
                                claimed_scope = Some((created[0].key, owner.now));
                                worlds = created;
                                boot = retained;
                                dilation =
                                    Some(super::configured::dilation::Dilation::from_settings(
                                        &boot.settings,
                                        owner.period,
                                    ));
                                lobby_dirty = lobby_dirty.wrapping_add(1);
                                directory
                                    .publish_missions(boot, lobby_dirty)
                                    .map_err(super::StartupError)?;
                                {
                                    let mut listing =
                                        network.listing.lock().unwrap_or_else(|e| e.into_inner());
                                    listing.name = super::bootstrap::text(
                                        &boot.settings.values["games"][0],
                                        "name",
                                        "",
                                    );
                                    listing.map = super::bootstrap::text(
                                        &boot.settings.values["games"][0],
                                        "map",
                                        "",
                                    );
                                    listing.version = boot.join.world.core_version.to_string();
                                }
                                log.line(format!(
                                    "[provision] request {} created: cookie={} stage=NotStarted",
                                    claim.id, cookie
                                ));
                                directory.complete(claim.id, Some(cookie));
                            }
                        }
                    }
                }
            }
            let capacity = (boot.settings.fixture || worlds.is_empty())
                && process.join.config().missions.len()
                    < number(&boot.settings.values, "maxGames", 99.) as usize
                && super::bootstrap::text(&boot.settings.values, "showcase.techMode", "unlocked")
                    != "research";
            directory.tick(ms, process.resume.peer_count() as i32, per_side, capacity);
        }
        if let Some(dilation) = &mut dilation {
            if (owner.time_scale - dilation.scale).abs() > 1e-9 {
                dilation.manual(owner.time_scale);
            }
            if dilation.tick(
                tick_start.elapsed().as_secs_f64(),
                start.elapsed().as_millis(),
                owner.paused,
            ) {
                owner.time_scale = dilation.scale;
                let mut bytes = vec![0; 8];
                crate::wire::extensions::TimescaleUpdate {
                    scale_x1000: ((dilation.scale as f32) * 1000.).round_ties_even() as u32,
                }
                .encode(&mut bytes)
                .expect("timescale");
                let peers = process
                    .connections
                    .values()
                    .filter(|c| c.authenticated)
                    .map(|c| c.logical)
                    .collect::<BTreeSet<_>>();
                for peer in peers {
                    process.out.push(Packet::single(peer, bytes.clone()));
                }
            }
        }
        if tick_start.elapsed() > period {
            owner.overruns += 1;
            next = Instant::now();
        } else {
            next += period;
        }
    }
    if process.session_flight {
        use super::live::registry::ObjectKind;
        let entities = worlds
            .iter()
            .flat_map(|w| w.live.entities())
            .filter(|e| {
                matches!(
                    e.kind,
                    ObjectKind::Ship
                        | ObjectKind::Projectile
                        | ObjectKind::Mine
                        | ObjectKind::Treasure
                )
            })
            .count();
        let ships = worlds
            .iter()
            .flat_map(|w| w.live.entities())
            .filter(|e| e.kind == ObjectKind::Ship)
            .count();
        println!(
            "[{}] ticks={} entities={} ships={}",
            if boot.settings.fixture {
                "session-fixture"
            } else {
                "ordinary"
            },
            owner.ticks,
            entities,
            ships
        );
    }
    if claimed_boot.get().is_some() {
        println!(
            "[claimed] missions={} nextCookie={}",
            worlds.len(),
            owner.next_cookie()
        );
    }
    // C# Shutdown: guaranteed publication barrier -> directory DELETE ->
    // transport cleanup -> final receipt. Stdin EOF has no route to this path.
    publisher.flush();
    if let Some(directory) = directory.take()
        && let Some(client) = directory.finish()
    {
        process.admin.set_directory(client);
    }
    let peers = process.connections.keys().copied().collect::<Vec<_>>();
    let mut effects = admin::Effects::default();
    process.admin.drain.run(
        &peers,
        owner.ticks as u64,
        owner.overruns as u64,
        &mut effects,
    );
    network.shutdown()?;
    owner.shutdown(&mut |_, _| Ok(()));
    for line in process.admin.drain.log {
        log.line(line);
    }
    for line in effects.console {
        log.line(line);
    }
    let update_checks = updates.finish_counted();
    if let Some(game) = game.filter(|_| boot.settings.fixture) {
        println!(
            "[normal-fixture] rotations={} updateChecks={} stage={:?}",
            game.rotations, update_checks, game.matcher.stage
        );
    }
    logging.finish();
    Ok(admin::drain::EXIT_CODE)
}

#[cfg(test)]
#[path = "../../../../tests/Allegiance.Server.Rust.Tests/process_order.rs"]
mod order_tests;
