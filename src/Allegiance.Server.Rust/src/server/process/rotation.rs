//! Serial, prepared successor installation. Native fsmission.cpp:3427-3454,
//! 3490-3527; C# Server.Lobby.cs:602-618,713-800,1030-1234.
use super::*;
use crate::rules::rotation::{self as r, migrate::FreshSide};

struct Plan<'a> {
    successor: super::super::world::PreparedRotation<'a>,
    join: JoinSession,
    rotation: r::Rotation,
    selection: r::Selection,
    outcome: r::migrate::MigrationOutcome,
    output: super::super::output::Output,
    packets: Vec<Packet>,
}

impl Process {
    fn match_boundary(&self, _point: &'static str) -> Result<(), super::super::StartupError> {
        #[cfg(test)]
        if self.match_fault == Some(_point) {
            return Err(super::super::StartupError(format!(
                "injected {_point} failure"
            )));
        }
        Ok(())
    }
    #[allow(clippy::too_many_arguments)]
    pub(super) fn match_rules<'a>(
        &mut self,
        boot: &'a Bootstrap,
        owner: &mut Owner<'a>,
        worlds: &mut [super::super::world::RuntimeWorld],
        game: &mut super::super::matchplay::Game,
        clock: bool,
        publisher: &Publisher,
        updates: &Updates,
        failures: &std::sync::atomic::AtomicU64,
        ms: i64,
    ) {
        game.refresh(&worlds[0], &self.join, owner.now, |peer| {
            self.connections
                .values()
                .any(|c| c.authenticated && c.logical == peer)
        });
        let finished = if clock {
            game.resolve_clock(owner.now)
        } else {
            game.resolve_live(owner.now)
        };
        self.finish_match(
            boot, owner, worlds, game, finished, publisher, updates, failures, ms,
        );
    }
    /// H52 is already terminal before the first external effect. Preparation
    /// leaves every live projection intact; publication precedes the single
    /// infallible install, then H67 receives one permission. Failures latch Over
    /// and are logged; later ticks cannot repeat results or run the old sim.
    #[allow(clippy::too_many_arguments)]
    pub(super) fn finish_match<'a>(
        &mut self,
        boot: &'a Bootstrap,
        owner: &mut Owner<'a>,
        worlds: &mut [super::super::world::RuntimeWorld],
        game: &mut super::super::matchplay::Game,
        finished: super::super::matchplay::Finished,
        publisher: &Publisher,
        updates: &Updates,
        failures: &std::sync::atomic::AtomicU64,
        ms: i64,
    ) {
        if !finished.terminal || game.failure.is_some() {
            return;
        }
        worlds[0].live.stages.stage = crate::world::Stage::Over;
        worlds[0].live.state.ships.started = false;
        owner.world_mut(worlds[0].key).unwrap().stage = crate::world::Stage::Over;
        self.join.match_reset_projection_mut().0[0].stage = 3;
        self.join.match_reset_projection_mut().0[0].over = true;
        if let Some(social) = &mut self.social {
            social.owner.set_stage(3);
        }
        let result = (|| {
            self.match_boundary("prepare")?;
            let plan = self.prepare_match(boot, owner, &worlds[0], game)?;
            let mut skills = String::new();
            worlds[0].live.state.skills.write(&mut skills, true);
            for line in skills.lines() {
                self.log.line(line);
            }
            self.flush_match_events(&worlds[0], owner.ticks as u32, owner.now, publisher);
            let before = failures.load(std::sync::atomic::Ordering::Acquire);
            self.match_boundary("publish")?;
            let mut builder = publisher.begin(owner.ticks).map_err(|_| {
                super::super::StartupError("match-end publisher already building".into())
            })?;
            for (peer, packet) in &finished.packets {
                builder.queue_frozen(*peer, packet, 0, true, Category::Other);
            }
            let bytes = crate::rules::rotation::migrate::mission_stage(3);
            let mut stage = vec![0; bytes.len() + 4];
            frame::pack_into(&[&bytes], &mut stage).expect("Over frame");
            for p in game
                .matcher
                .players
                .iter()
                .filter(|p| p.connected && p.in_scope)
            {
                builder.queue_frozen(p.connection, &stage, 0, true, Category::Other);
            }
            builder.complete();
            publisher.flush();
            self.match_boundary("install")?;
            if failures.load(std::sync::atomic::Ordering::Acquire) != before {
                return Err(super::super::StartupError(
                    "match-end publication failed".into(),
                ));
            }
            self.install_match(plan, owner, worlds, game, ms)?;
            self.match_boundary("update")?;
            if finished.update {
                updates.on_game_over()?;
            }
            Ok::<_, super::super::StartupError>(())
        })();
        if let Err(error) = result {
            self.log.line(format!(
                "[match-end] failed: {error}; transition will not retry"
            ));
            game.failure = Some(error.to_string());
            game.matcher.stage = crate::world::Stage::Over;
            worlds[0].live.stages.stage = crate::world::Stage::Over;
            worlds[0].live.state.ships.started = false;
            owner.world_mut(worlds[0].key).unwrap().stage = crate::world::Stage::Over;
            let mission = &mut self.join.match_reset_projection_mut().0[0];
            mission.stage = 3;
            mission.over = true;
            if let Some(social) = &mut self.social {
                social.owner.set_stage(3);
            }
        }
    }
    /// H52B chooses allocation, re-seat order, leadership and lobby messages;
    /// H53 reuses its existing full join encoder for each new canonical ship.
    fn prepare_match<'a>(
        &self,
        boot: &'a Bootstrap,
        owner: &Owner<'a>,
        world: &super::super::world::RuntimeWorld,
        game: &super::super::matchplay::Game,
    ) -> Result<Plan<'a>, super::super::StartupError> {
        let old = self.join.snapshot();
        let connected = |peer| {
            self.connections
                .values()
                .any(|c| c.authenticated && c.logical == peer)
        };
        let seats: Vec<_> = old
            .seats
            .iter()
            .filter(|s| connected(s.peer))
            .cloned()
            .collect();
        let poses: BTreeMap<_, _> = seats
            .iter()
            .filter_map(|seat| {
                world.session.flight.actor(seat.peer).map(|actor| {
                    let mut pose = actor.pose;
                    // H51 may have emitted an EJECT in this very update. The
                    // connection receipt must include that newer cookie before
                    // migration advances it again (Lobby.cs:5633-5640).
                    if let Some(cookie) = game
                        .end_cookies
                        .iter()
                        .find(|(peer, _)| *peer == seat.peer)
                        .map(|(_, cookie)| *cookie)
                        .or_else(|| {
                            world.live.state.host.as_ref().and_then(|h| {
                                h.peers.iter().find(|p| p.id == seat.peer).map(|p| p.cookie)
                            })
                        })
                    {
                        pose.cookie = cookie;
                    }
                    (seat.peer, pose)
                })
            })
            .collect();
        let mut rotation = game.rotation.clone();
        let selection = rotation
            .advance_match()
            .map_err(|e| super::super::StartupError(e.message()))?;
        let mut successor =
            super::super::world::prepare_rotation(owner, world, &boot.cold[0], &selection)?;
        let fresh = &mut successor.world;
        fresh.live.state.skills.match_id = world.live.state.skills.match_id + 1;
        let mut join = self.join.clone();
        // Parked ships belong to the discarded incarnation, never its join
        // snapshot (ReconnectGrace.cs:400-416). Do this before synchronize.
        for seat in old.seats.iter().filter(|s| !connected(s.peer)) {
            join.leave(seat.peer, true);
        }
        let config = join.config().clone();
        let fresh_sides = config
            .world
            .sides
            .iter()
            .map(|s| FreshSide {
                id: s.id,
                home_station: config
                    .world
                    .home_sector(s.id)
                    .and_then(|h| config.world.dock_station(h, s.id))
                    .map(|st| st.station_id),
            })
            .collect();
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
            old_sides: old.sides.iter().map(|s| (s.id, s.leader_ship_id)).collect(),
            old_owner_side: old.mission_owner_side,
            fresh_sides,
            next_ship_id: successor.next_ship_id,
            live_ids: seats
                .iter()
                .map(|s| s.ship_id)
                .chain(fresh.live.state.actors.iter().map(|a| a.wire_id))
                .collect(),
            initial_miners: 0,
            auto_next_match: false,
            timed_auto_seat: false,
            batch: usize::MAX,
            countdown_target: None,
            now: owner.now,
        });
        let outcome = migration.drain_to_completion(1024);
        let (missions, scores, last_sides) = join.match_reset_projection_mut();
        missions[0].stage = 0;
        missions[0].over = false;
        scores.clear();
        last_sides.clear();
        join.live_world_projection_mut().1.clear();
        let (leaders, owner_side) = join.ownership_projection_mut();
        leaders.clear();
        *owner_side = outcome.owner_side;
        for peer in &outcome.prepared {
            if peer.is_old_leader {
                leaders.insert(peer.side_id, peer.new_ship_id);
            }
        }
        for peer in &outcome.prepared {
            let home = config
                .world
                .home_sector(peer.side_id)
                .ok_or_else(|| super::super::StartupError("migration home sector absent".into()))?;
            let station = config
                .world
                .dock_station(home, peer.side_id)
                .map_or(-1, |s| s.station_id);
            let seat = join.seat_view_mut(peer.conn).expect("retained migrant");
            seat.ship_id = peer.new_ship_id;
            seat.side_id = peer.side_id;
            seat.sector_id = home.id;
            seat.station_id = station;
            seat.hull_id = config
                .world
                .spawn_hull()
                .ok_or_else(|| super::super::StartupError("migration spawn hull absent".into()))?
                .id;
            seat.money = 0;
            seat.score = Default::default();
            let count = seats.len();
            seat.position_bits = [
                720. * (1. + (count % 12) as f32),
                730.,
                920. + (count / 12) as f32 * 720.,
            ]
            .map(f32::to_bits);
            if let Some(admission) = join.logon_session_mut().seated_projection_mut(peer.conn) {
                admission.ship_id = peer.new_ship_id;
                admission.side_id = peer.side_id;
            }
        }
        *join.logon_session_mut().ship_allocation_mut().0 = outcome.next_ship_id;
        fresh.live.state.host.as_mut().unwrap().side_names.extend(
            config
                .world
                .sides
                .iter()
                .map(|s| (s.id, s.name.as_bytes().to_vec())),
        );
        fresh
            .session
            .synchronize(&mut fresh.live, join.config(), &join.snapshot(), connected)?;
        for (&peer, &pose) in &poses {
            let index = fresh
                .session
                .flight
                .peer_index(peer)
                .expect("connected migrant");
            fresh.session.flight.actors[index].pose = pose;
            let id = fresh.session.flight.actors[index].ship;
            let cookie = fresh.session.flight.authorized_reposition(id).unwrap();
            fresh
                .live
                .state
                .host
                .as_mut()
                .unwrap()
                .bind(peer, id, cookie);
        }
        fresh.session.packets.clear();
        fresh.live.seed_starting_visibility();
        // Encode against the fully prepared world; no artwork/codec failures
        // are allowed beyond the result publication boundary.
        super::super::session_projection::npcs(&mut join, &mut fresh.live);
        let mut output = super::super::output::Output::new(&boot.settings, join.config())?;
        output.rotation_join();
        let mut packets = Vec::new();
        for peer in &outcome.prepared {
            let mut burst = join.replay_retained_connection(
                peer.conn,
                utc_ms(),
                poses.get(&peer.conn).map_or(0, |p| p.cookie),
            );
            if let Some(lobby) = outcome.packets.iter().find(|p| {
                p.recipient == peer.conn
                    && p.messages
                        .first()
                        .is_some_and(|m| m.get(2..4) == Some(&121u16.to_le_bytes()))
            }) && let Some(packet) = burst.iter_mut().find(|p| {
                p.messages
                    .first()
                    .is_some_and(|m| m.get(2..4) == Some(&121u16.to_le_bytes()))
            }) {
                packet.messages.clone_from(&lobby.messages);
            }
            packets.extend(burst);
        }
        Ok(Plan {
            successor,
            join,
            rotation,
            selection,
            outcome,
            output,
            packets,
        })
    }

    fn install_match<'a>(
        &mut self,
        plan: Plan<'a>,
        owner: &mut Owner<'a>,
        worlds: &mut [super::super::world::RuntimeWorld],
        game: &mut super::super::matchplay::Game,
        now_ms: i64,
    ) -> Result<(), super::super::StartupError> {
        let Plan {
            successor,
            join,
            rotation,
            selection,
            outcome,
            output,
            packets,
        } = plan;
        let fresh = successor.commit(owner, worlds[0].key)?;
        worlds[0] = fresh;
        self.join = join;
        self.output = Some(output);
        self.teams = Default::default();
        self.resume.rotate();
        for lease in &self.resume.dropped {
            self.tokens.remove(&lease.conn);
            self.ready_known.remove(&lease.conn);
        }
        for peer in &outcome.prepared {
            let seat = self.join.seat_view_mut(peer.conn).unwrap().clone();
            self.resume.migrate_seat(
                resume::Seat {
                    peer: peer.conn,
                    ship: peer.new_ship_id,
                    name: seat.name,
                    side: peer.side_id,
                    sector: seat.sector_id,
                    station: (seat.station_id >= 0).then_some(seat.station_id),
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
        owner.ship_ids.set_counter(outcome.next_ship_id);
        super::super::session_projection::refresh(&mut self.join, &mut self.resume, &mut worlds[0]);
        self.out.extend(packets);
        worlds[0].live.objectives_joined();
        if let Some(social) = &mut self.social {
            social.reset_match();
        }
        game.rotation = rotation;
        game.rotations += 1;
        game.reset_successor(&worlds[0]);
        worlds[0].live.stages.countdown_duration = game.matcher.goals.duration;
        worlds[0].live.stages.countdown_start = game.matcher.countdown_start;
        self.log.line(format!("[matchup] {}", selection.receipt));
        self.log.line(format!(
            "[normal-fixture] rotation={} cookie={} incarnation={} peers={} stage=NotStarted",
            game.rotations,
            worlds[0].key.cookie,
            worlds[0].key.incarnation,
            outcome.prepared.len()
        ));
        Ok(())
    }
}
