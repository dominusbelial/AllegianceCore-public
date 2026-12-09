//! C# Server.Lobby.cs shared declaration and countdown lifecycle.
//! Native fsmission.cpp:1926-1976,2239-2278,2691-2710,3170-3454.
use super::{Criterion, Decision, Match, Output, Sink, Station};
use crate::world::Stage;
use std::fmt::Write as _;

/// Context retained at H51's station event boundary, including a destroyed
/// station no longer in the registry. Native FedSrv.CPP:11509-11515,
/// 12344-12379; fsship.cpp:686-695; Mission.StationVictory.cs:24-39.
pub struct StationEvent<'a> {
    pub station: &'a Station,
    pub launcher_side: Option<i16>,
    pub pilot_name: Option<&'a str>,
    pub launcher_ship: Option<i16>,
    pub captured: bool,
    pub built: bool,
}
impl Match {
    fn begin_result(&mut self, now: f64, winner: Option<i16>, sink: &mut impl Sink) -> bool {
        if self.policy.training || self.stage == Stage::Over {
            return false;
        }
        self.stage = Stage::Over;
        self.winner = winner;
        sink.emit(Output::StageChanged(self.stage));
        sink.emit(Output::PlayMatchEnded(winner));
        sink.emit(Output::LobbyDirty);
        self.finalize_scores(now, winner);
        sink.emit(Output::ResultsReady);
        true
    }
    fn finish_result(&mut self, now: f64, winner: Option<i16>, sink: &mut impl Sink) {
        if self.policy.showcase {
            self.reason.push_str("\nStation kills: ");
            for (i, s) in self.sides.iter().enumerate() {
                if i > 0 {
                    self.reason.push_str(", ");
                }
                write!(self.reason, "{}={}", s.name, s.station_kills).unwrap();
            }
            self.reason.push_str("\nEnemy base shattered: ");
            let mut any = false;
            for s in self.sides.iter().filter(|s| s.station_kills > 0) {
                if any {
                    self.reason.push_str(", ");
                }
                write!(self.reason, "{} ({})", s.name, s.station_kills).unwrap();
                any = true;
            }
            if !any {
                self.reason.push_str("none");
            }
            write!(
                self.reason,
                "; uncredited={}",
                self.uncredited_station_destructions()
            )
            .unwrap();
        }
        // Take/restore the reusable string: no clone/allocation, independent
        // mutable borrow for encoding. A growing reason is a slow path.
        let reason = std::mem::take(&mut self.reason);
        let len = self.encode_result(now, winner, &reason);
        self.reason = reason;
        self.broadcast(len, sink);
        sink.emit(Output::RotationMayStart);
        sink.emit(Output::UpdateCheckMayStart);
    }
    fn uncredited_station_destructions(&self) -> i32 {
        self.uncredited_station_kills
    }
    /// One path for all wins and explicit draws; duplicate declarations and
    /// training completion are refused before any output or score mutation.
    pub fn declare(
        &mut self,
        now: f64,
        winner: Option<i16>,
        reason: &str,
        sink: &mut impl Sink,
    ) -> bool {
        if !self.begin_result(now, winner, sink) {
            return false;
        }
        self.reason.clear();
        self.reason.push_str(reason);
        self.finish_result(now, winner, sink);
        true
    }
    pub fn resolve_countdown(
        &mut self,
        now: f64,
        deadline_reached: bool,
        sink: &mut impl Sink,
    ) -> Decision {
        let d = self.countdown(now, deadline_reached);
        if !d.expired || !self.begin_result(now, d.winner, sink) {
            return d;
        }
        self.reason.clear();
        if let Some(s) = d
            .winner
            .and_then(|id| self.sides.iter().find(|s| s.id == id))
        {
            write!(
                self.reason,
                "The clock has stopped. The winner: {} by {}",
                s.name,
                d.criterion.name()
            )
            .unwrap();
        } else {
            self.reason
                .push_str("The clock has stopped. The game is a draw.");
        }
        self.finish_result(now, d.winner, sink);
        d
    }
    pub fn resolve_inactive(
        &mut self,
        now: f64,
        after_deactivation: bool,
        sink: &mut impl Sink,
    ) -> Decision {
        let d = self.inactive(after_deactivation);
        if !d.changed || !self.begin_result(now, d.winner, sink) {
            return d;
        }
        self.reason.clear();
        if let Some(s) = d
            .winner
            .and_then(|id| self.sides.iter().find(|s| s.id == id))
        {
            self.reason.push_str(&s.name);
            if s.ally.is_some() {
                for other in self
                    .sides
                    .iter()
                    .filter(|p| p.id != s.id && p.ally == s.ally)
                {
                    write!(self.reason, " & {}", other.name).unwrap();
                }
            }
            self.reason.push_str(" won by outlasting all other sides.");
        } else {
            self.reason.push_str("All sides were destroyed");
        }
        self.finish_result(now, d.winner, sink);
        d
    }
    pub fn resolve_stations(
        &mut self,
        now: f64,
        excluded_instance: Option<u64>,
        event: Option<StationEvent<'_>>,
        sink: &mut impl Sink,
    ) -> Decision {
        let d = self.stations_decision(excluded_instance);
        if d.changed {
            self.game_state(sink);
        }
        // H51 owns deactivation/vacate and non-victory chat; the caller consumes
        // should_deactivate and its ordered H51 facts at that synchronous seam.
        if d.winner.is_none() {
            return d;
        }
        self.resolve_goal(now, d, event, sink);
        d
    }
    pub fn resolve_prosperity_artifacts(&mut self, now: f64, sink: &mut impl Sink) -> Decision {
        let d = self.prosperity_artifacts();
        if d.changed {
            self.game_state(sink);
        }
        if d.winner.is_some() {
            self.resolve_goal(now, d, None, sink);
        }
        d
    }
    pub fn resolve_flags_kills(&mut self, now: f64, sink: &mut impl Sink) -> Decision {
        let d = self.flags_kills();
        if d.changed {
            self.game_state(sink);
        }
        if d.winner.is_some() {
            self.resolve_goal(now, d, None, sink);
        }
        d
    }
    fn resolve_goal(
        &mut self,
        now: f64,
        d: Decision,
        event: Option<StationEvent<'_>>,
        sink: &mut impl Sink,
    ) {
        if !self.begin_result(now, d.winner, sink) {
            return;
        }
        self.reason.clear();
        let winner = self
            .sides
            .iter()
            .find(|s| s.id == d.winner.unwrap())
            .expect("goal winner is a mission side");
        let name = &winner.name;
        let ally = winner.ally;
        let id = winner.id;
        match d.criterion {
            Criterion::Prosperity | Criterion::Artifacts => {
                write!(
                    self.reason,
                    "{name} won by achieving the prosperity/artifact victory objective."
                )
                .unwrap();
            }
            Criterion::Flags | Criterion::Kills => {
                if self.goals.kills != 0 && winner.kills >= self.goals.kills {
                    write!(
                        self.reason,
                        "{name} won by killing enough of their opponents"
                    )
                    .unwrap();
                } else {
                    write!(
                        self.reason,
                        "{name} won by achieving the flags/kills victory objective."
                    )
                    .unwrap();
                }
            }
            _ => {
                if let Some(e) = event {
                    if e.built {
                        write!(self.reason, "{name} won by out-building their opponents").unwrap();
                    } else if e.captured && e.launcher_ship.is_some() {
                        if let Some(pilot) = e.pilot_name {
                            write!(
                                self.reason,
                                "{name} won because {pilot} captured {}",
                                e.station.name
                            )
                            .unwrap();
                        } else {
                            write!(
                                self.reason,
                                "{name} won because ship{} captured {}",
                                e.launcher_ship.unwrap(),
                                e.station.name
                            )
                            .unwrap();
                        }
                    } else if e.launcher_ship.is_some()
                        && e.launcher_side.is_some_and(|s| self.allied(s, id))
                    {
                        let attacker = self
                            .sides
                            .iter()
                            .find(|s| s.id == e.launcher_side.unwrap())
                            .expect("launcher side");
                        let owner = self
                            .sides
                            .iter()
                            .find(|s| s.id == e.station.side)
                            .expect("station side");
                        write!(
                            self.reason,
                            "{} has destroyed {}'s {} in {}.",
                            attacker.name, owner.name, e.station.name, e.station.sector_name
                        )
                        .unwrap();
                    } else {
                        self.reason.push_str(name);
                        for other in self
                            .sides
                            .iter()
                            .filter(|s| s.id != id && ally.is_some() && s.ally == ally)
                        {
                            write!(self.reason, " & {}", other.name).unwrap();
                        }
                        self.reason.push_str(" won by dominating their opponents");
                    }
                } else {
                    write!(
                        self.reason,
                        "{name} won by achieving the conquest/territory victory objective."
                    )
                    .unwrap();
                }
            }
        }
        self.finish_result(now, d.winner, sink);
    }
    /// C# starting-tech hand-off, stage then MISSION_STAGE then PING +
    /// SET_START_TIME. Native fsmission.cpp:1926-1976; P660 adds the clock sample.
    pub fn start_countdown(&mut self, now: f64, seconds: f32, sink: &mut impl Sink) -> bool {
        self.start_countdown_at(now, now + f64::from(seconds), sink)
    }
    pub fn start_countdown_at(&mut self, now: f64, target: f64, sink: &mut impl Sink) -> bool {
        if self.policy.pending_rotation
            || self.policy.auto_restart_pending
            || self.stage != Stage::NotStarted
        {
            return false;
        }
        sink.emit(Output::ApplyStartingTech);
        self.stage = Stage::Starting;
        self.start_deadline = Some(target);
        sink.emit(Output::StageChanged(self.stage));
        sink.emit(Output::LobbyDirty);
        self.stage_packet(sink);
        self.packet[..24].fill(0);
        self.packet[0..2].copy_from_slice(&16u16.to_le_bytes());
        self.packet[2..4].copy_from_slice(&35u16.to_le_bytes());
        self.packet[8..12].copy_from_slice(&milliseconds(now).to_le_bytes());
        self.packet[16..18].copy_from_slice(&8u16.to_le_bytes());
        self.packet[18..20].copy_from_slice(&14u16.to_le_bytes());
        self.packet[20..24].copy_from_slice(&milliseconds(target).to_le_bytes());
        let len = self.seal(24);
        self.broadcast(len, sink);
        true
    }
    /// Strict expiry; the countdown target, not the late tick, anchors match
    /// length. Native FedSrv.CPP:8235; C# Server.Lobby.cs:2159-2274.
    pub fn advance_start(&mut self, now: f64, sink: &mut impl Sink) -> bool {
        if self.policy.pending_rotation
            || self.stage != Stage::Starting
            || self.start_deadline.is_none_or(|target| now <= target)
            || !self.policy.start_allow_empty
                && !self.players.iter().any(|p| p.connected && p.in_scope)
        {
            return false;
        }
        self.stage = Stage::Started;
        self.countdown_start = self.start_deadline.take().unwrap();
        sink.emit(Output::StageChanged(self.stage));
        sink.emit(Output::LobbyDirty);
        sink.emit(Output::SeedStartingVisibility);
        sink.emit(Output::StartingMoneyAndPayday { now });
        self.packet[..4].copy_from_slice(&[4, 0, 128, 0]);
        let len = self.seal(4);
        self.broadcast(len, sink);
        self.stage_packet(sink);
        true
    }
    fn stage_packet(&mut self, sink: &mut impl Sink) {
        self.packet[..4].copy_from_slice(&[8, 0, 37, 0]);
        let stage = match self.stage {
            Stage::NotStarted => 0i32,
            Stage::Starting => 1,
            Stage::Started => 2,
            Stage::Over => 3,
        };
        self.packet[4..8].copy_from_slice(&stage.to_le_bytes());
        let len = self.seal(8);
        self.broadcast(len, sink);
    }
}
fn milliseconds(t: f64) -> u32 {
    // The target .NET 10 runtime saturates this unchecked double->uint cast;
    // it does not wrap at 49.7 days. Proven by the independent overflow and
    // negative-time vectors in the oracle (Server.Lobby.cs:2143-2147).
    (t * 1000.0) as u32
}
