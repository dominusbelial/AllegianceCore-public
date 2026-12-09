//! The P598 auto-restart schedule.
//!
//! `RotateMissionAfterGameOver` arms the fresh mission's deadline
//! (`Server.Lobby.cs:778-785`): `next.Enabled ? IntermissionSeconds :
//! GameConfig.RestartCountdownSeconds ?? 60.0` simulated seconds after the
//! game-over tick. `AdvanceAutoRestarts` (`Server.Lobby.cs:2184-2233`) is the
//! per-tick driver: the P762/SIM-0142 briefing warning, the native force-ready
//! and `FAllReady` gate (`FedSrv.CPP:8212-8241`), the cancel ("Game canceled
//! due to lack of players", `fsmission.cpp:3546`) and the countdown start whose
//! target is `timeStart` (native `fsmission.cpp:3539-3546`), plus P660's
//! briefing after an arena intermission.

use crate::rules::rotation::migrate::RotationPacket;
use crate::rules::rotation::{AutoNextMatch, BRIEFING_COUNTDOWN_SECONDS};

/// `GameConfig.AutoRestart` + `RestartCountdownSeconds` and the live-settings
/// intermission policy.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct AutoRestartConfig {
    pub auto_restart: bool,
    pub restart_countdown_seconds: Option<f64>,
    pub auto_next_match: AutoNextMatch,
    /// `GameSettings.AllowEmptyTeams` (`game.allowEmptyTeams`).
    pub allow_empty_teams: bool,
}

impl AutoRestartConfig {
    /// The deadline interval `RotateMissionAfterGameOver` arms with.
    pub fn interval(&self) -> Option<f64> {
        if self.auto_next_match.enabled || self.auto_restart {
            Some(if self.auto_next_match.enabled {
                self.auto_next_match.intermission_seconds
            } else {
                self.restart_countdown_seconds.unwrap_or(60.0)
            })
        } else {
            None
        }
    }
}

/// One side's readiness, as the native `rgfReady` aggregate.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct SideReady {
    pub id: i16,
    pub ready: bool,
}

/// What `AdvanceAutoRestarts` did this tick.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum AutoRestartEvent {
    /// Not a NotStarted mission with an armed deadline.
    Idle,
    /// The briefing warning (`Warning: Game will be canceled if all teams are
    /// not ready in 30 seconds.`).
    Warn { remaining_seconds: i64 },
    /// The deadline elapsed without every side ready: the mission is canceled.
    Cancel,
    /// The deadline elapsed: the normal start countdown begins at `target`.
    Start { target_seconds: i64 },
}

/// The per-mission deadline state (`_autoRestartDeadline` / `_restartWarnings`).
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct RestartSchedule {
    deadline: Option<f64>,
    warned: bool,
    /// `_startCountdownDeadline[mission]` after `StartCountdownAt`.
    start_deadline: Option<f64>,
}

impl RestartSchedule {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn deadline(&self) -> Option<f64> {
        self.deadline
    }

    pub fn armed(&self) -> bool {
        self.deadline.is_some()
    }

    /// `StartCountdownAt` (`Server.Lobby.cs:2232`) — the absolute start target.
    pub fn arm_start_countdown(&mut self, target: f64) {
        self.start_deadline = Some(target);
        self.deadline = None;
        self.warned = false;
    }

    pub fn start_countdown_target(&self) -> Option<f64> {
        self.start_deadline
    }

    /// The P439 arming step (called for the fresh NotStarted mission).
    pub fn arm(&mut self, cfg: &AutoRestartConfig, now: f64) -> Option<f64> {
        self.deadline = cfg.interval().map(|interval| now + interval);
        self.deadline
    }

    /// The intermission deadline `BroadcastCountdownTime` advertises at
    /// `FinishPendingRotation` (`Server.Lobby.cs:1231-1234`). Native's
    /// `timeStart` target adds the briefing only when the countdown itself
    /// starts (`AdvanceAutoRestarts`, `:2228-2232`).
    pub fn countdown_target(&self, _cfg: &AutoRestartConfig) -> Option<f64> {
        self.deadline
    }

    /// One `SimPass` tick of the native `bAutoRestart` timer.
    ///
    /// `stage_not_started` is the mission's own guard; `sides` carries each
    /// occupied side's aggregate readiness (the caller re-derives it from the
    /// seated peers' individual flags after the force-ready step, exactly as
    /// `RecomputeSideReady` does). `mission_peers` is the mission's seated peers
    /// in `_peerShips` order (the TeamReady broadcast audience).
    pub fn advance(
        &mut self,
        cfg: &AutoRestartConfig,
        now: f64,
        stage_not_started: bool,
        sides: &mut [SideReady],
        mission_peers: &[u32],
    ) -> (AutoRestartEvent, Vec<RotationPacket>) {
        if !stage_not_started {
            self.deadline = None;
            self.warned = false;
            return (AutoRestartEvent::Idle, Vec::new());
        }
        let Some(deadline) = self.deadline else {
            return (AutoRestartEvent::Idle, Vec::new());
        };
        let mut flipped = Vec::new();
        if !cfg.auto_next_match.enabled {
            let remaining = deadline - now;
            if remaining > BRIEFING_COUNTDOWN_SECONDS {
                if !cfg.allow_empty_teams
                    && remaining <= 2.0 * BRIEFING_COUNTDOWN_SECONDS
                    && !self.warned
                    && !all_ready(sides)
                {
                    self.warned = true;
                    return (
                        AutoRestartEvent::Warn {
                            remaining_seconds: remaining as i64,
                        },
                        Vec::new(),
                    );
                }
                return (AutoRestartEvent::Idle, Vec::new());
            }
            if !cfg.allow_empty_teams {
                // Native force-ready sets the side aggregate directly; the
                // individual flags stay untouched, so no TEAM_READY flips here.
                for side in sides.iter_mut() {
                    side.ready = true;
                }
            }
            if !cfg.allow_empty_teams && !all_ready(sides) {
                if remaining <= 0.0 {
                    self.deadline = None;
                    self.warned = false;
                    return (AutoRestartEvent::Cancel, Vec::new());
                }
                return (AutoRestartEvent::Idle, Vec::new());
            }
        } else if now < deadline {
            return (AutoRestartEvent::Idle, Vec::new());
        }
        self.warned = false;
        // Every connected peer is marked ready and each side's aggregate is
        // re-derived (`RecomputeSideReady`), which broadcasts TEAM_READY only on
        // a flip. When the non-arena gate force-readied the sides already, the
        // recompute is a no-op and nothing is sent.
        for side in sides.iter_mut() {
            if !side.ready {
                side.ready = true;
                flipped.push(side.id);
            }
        }
        self.deadline = None;
        let target = deadline
            + if cfg.auto_next_match.enabled {
                BRIEFING_COUNTDOWN_SECONDS
            } else {
                0.0
            };
        let mut packets = Vec::new();
        for side in sides.iter() {
            if !flipped.contains(&side.id) {
                continue;
            }
            for peer in mission_peers {
                packets.push(RotationPacket::single(
                    *peer,
                    crate::rules::rotation::migrate::team_ready(side.id, true),
                ));
            }
        }
        // `StartCountdownAt` broadcasts MISSION_STAGE(Starting) to the whole
        // mission, then `BroadcastCountdownTime` sends the countdown packet to
        // the same audience (`Server.Lobby.cs:2149-2150`).
        for peer in mission_peers {
            packets.push(RotationPacket::single(
                *peer,
                crate::session::join::burst::mission_stage(
                    crate::session::join::burst::STAGE_STARTING,
                ),
            ));
        }
        for peer in mission_peers {
            packets.push(RotationPacket::batch(
                *peer,
                crate::rules::rotation::migrate::countdown_packet(now, target),
            ));
        }
        // `StartCountdownAt` (`Server.Lobby.cs:2232`) records the target.
        self.start_deadline = Some(target);
        (
            AutoRestartEvent::Start {
                target_seconds: target as i64,
            },
            packets,
        )
    }
}

fn all_ready(sides: &[SideReady]) -> bool {
    sides.iter().all(|s| s.ready)
}
