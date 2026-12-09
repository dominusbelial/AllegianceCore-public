//! RS-H58: showcase/skirmish orchestration. These are **C# port policies**,
//! not native victory rules: P703/P727 research pacing/briefings, P745B finale
//! epochs, P930 bounded matches, P378/P388 debug and P1093/P1116 local hosting.
//! Native parameters underneath are `Igc/igc.h:1162,1185,1246-1249,1526-1528`
//! and `FedSrv/fsmission.cpp:1992-2004,2294-2326,2339-2504,2514-2552`.
//! The owner supplies the simulation clock and immutable world/codec facts.
//! No sleeping, transport, random draws or new dependencies live here.
//! Victory/publication and next-match selection are the existing H52 modules.

mod briefing;
mod config;
mod debug;
mod map;
mod objectives;
mod presets;
pub use briefing::{Briefing, Development};
pub use config::{Config, Game, Harness, Unlock};
pub use debug::{DebugSpawn, DebugTopology, debug_spawn, prepare_debug_map};
pub use map::{asteroid_type, prepare_research_map};
pub use objectives::{Geometry, Objectives, Peer};
pub use presets::{Skirmish, SkirmishPreset, Speed};

use super::matchplay::{Decision, Match, Sink};
use crate::world::Stage;

/// P745B request provenance: resolve against the peer's CURRENT mission/side,
/// never a cached previous world. `Server.Showcase.cs:30-33`.
#[derive(Clone, Copy, Debug)]
pub struct Request<'a> {
    pub in_mission: bool,
    pub seated_side: Option<i16>,
    pub winner: i16,
    /// Canonical Guid.ToString("N") (lowercase, 32 hex digits).
    pub epoch: &'a str,
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Finale {
    pub deadline: f64,
    pub armed_by: i16,
}

/// One generation of one world. A successor gets a new policy/epoch, preventing
/// retries from arming it. `Server.Showcase.cs:11,24-60` (P745B/P930).
#[derive(Debug)]
pub struct Showcase {
    pub epoch: String,
    pub preset: bool,
    pub lan: bool,
    finale: Option<Finale>,
    summary: [String; 2],
    audience: Vec<u32>,
    message: Vec<u8>,
    frames: [Vec<u8>; 2],
}
impl Showcase {
    pub fn new(epoch: String, config: &Config, game: Game) -> Self {
        Self {
            epoch,
            preset: !game.player_created
                && !game.lan
                && (game.skirmish || config.tech_mode == "research" || config.goal_rotation),
            lan: game.lan,
            finale: None,
            summary: std::array::from_fn(|_| String::with_capacity(512)),
            audience: Vec::with_capacity(1024),
            message: vec![0; 1020],
            frames: std::array::from_fn(|_| vec![0; 1024]),
        }
    }
    pub fn finale(&self) -> Option<Finale> {
        self.finale
    }
    /// P930 overrides the selected native `dtGameLength` after goal rotation,
    /// preserving an authored shorter timer. C# casts ONCE, to f32, at the end.
    /// `Server.Lifecycle.cs:1499-1500,1516-1523`; `Igc/igc.h:1162,1526-1528`.
    pub fn apply(&mut self, config: &Config, game: &mut Match) {
        self.prepare(game);
        game.policy.showcase = self.preset;
        game.policy.debug = config.debug;
        game.policy.station_kills_deadline = config.station_kills_decide_deadline;
        if self.preset && config.match_cap_seconds > 0.0 {
            game.goals.duration = if game.goals.duration != 0.0 {
                f64::from(game.goals.duration).min(config.match_cap_seconds)
            } else {
                config.match_cap_seconds
            } as f32;
        }
    }
    /// Cold admission/name-change preparation. Ordinary ticks and final
    /// publication reuse these buffers; legal authored names need not fit the
    /// wire's truncated team-name reservation. H54/host calls this on a growing
    /// roster or name. The result path also handles an unprepared cold change.
    pub fn prepare(&mut self, game: &Match) {
        let text = 64 + game.sides.iter().map(|s| s.name.len() + 16).sum::<usize>();
        for line in &mut self.summary {
            line.reserve(text.saturating_sub(line.len()));
        }
        self.message.resize(text + 32, 0);
        for packet in &mut self.frames {
            packet.resize(text + 36, 0);
        }
        self.audience
            .reserve(game.players.len().saturating_sub(self.audience.len()));
    }
    /// `Server.Showcase.cs:18-20`: authored preset countdowns also clamp a
    /// finale when the separate cap option is disabled.
    pub fn countdown_end(&self, game: &Match) -> Option<f64> {
        (self.preset && game.goals.duration != 0.0)
            .then_some(game.countdown_start + f64::from(game.goals.duration))
    }
    pub fn effective_cap(&self, config: &Config, game: &Match) -> f64 {
        if self.preset && config.match_cap_seconds > 0.0 {
            f64::from(game.goals.duration)
        } else {
            0.0
        }
    }
    /// P745B/P832g/P930. Authorization is independent of countdown eligibility:
    /// the arming side need not be the side that ultimately wins the ranking.
    pub fn arm(&mut self, config: &Config, game: &Match, now: f64, req: Request<'_>) -> bool {
        if self.lan
            || config.goal_rotation
            || config.tech_mode != "research"
            || !req.in_mission
            || game.stage != Stage::Started
            || req.seated_side != Some(req.winner)
            || !game.side(req.winner).is_some_and(|s| s.active)
            || req.epoch != self.epoch
            || self.finale.is_some()
        {
            return false;
        }
        let deadline = now + config.finale_timeout_seconds;
        self.finale = Some(Finale {
            deadline: self
                .countdown_end(game)
                .map_or(deadline, |end| deadline.min(end)),
            armed_by: req.winner,
        });
        true
    }
    /// P745B final pass. Call AFTER the normal periodic countdown pass. At a
    /// coincident cap the strict native `now > end` owns the result, including
    /// equality (`fsmission.cpp:2339`; `Server.Showcase.cs:40-60`).
    pub fn advance_finale(
        &mut self,
        game: &mut Match,
        now: f64,
        still_registered: bool,
        sink: &mut impl Sink,
    ) -> Decision {
        let Some(finale) = self.finale else {
            return Decision::default();
        };
        if !still_registered || game.stage != Stage::Started {
            self.finale = None;
            return Decision::default();
        }
        if now < finale.deadline {
            return Decision::default();
        }
        if self
            .countdown_end(game)
            .is_some_and(|end| now >= end && finale.deadline >= end)
        {
            return Decision::default();
        }
        self.finale = None;
        self.resolve(game, now, true, sink)
    }
    // P914 preset presentation. The two chats precede the frozen H52 result,
    // in summary order and then recipient order (`Server.Lobby.cs:565-572`).
    // Intercept the stage transition so packet observers already see Over.
    fn resolve(
        &mut self,
        game: &mut Match,
        now: f64,
        forced: bool,
        sink: &mut impl Sink,
    ) -> Decision {
        use super::matchplay::Output;
        use std::fmt::Write;
        let decision = game.countdown(now, forced);
        if !decision.expired || game.policy.training {
            return decision;
        }
        let mut sizes = [0; 2];
        if self.preset {
            self.prepare(game);
            self.summary[0].clear();
            self.summary[0].push_str("Station kills: ");
            self.summary[1].clear();
            self.summary[1].push_str("Enemy base shattered: ");
            let mut any = false;
            for (i, side) in game.sides.iter().enumerate() {
                if i > 0 {
                    self.summary[0].push_str(", ");
                }
                write!(self.summary[0], "{}={}", side.name, side.station_kills).unwrap();
                if side.station_kills > 0 {
                    if any {
                        self.summary[1].push_str(", ");
                    }
                    write!(self.summary[1], "{} ({})", side.name, side.station_kills).unwrap();
                    any = true;
                }
            }
            if !any {
                self.summary[1].push_str("none");
            }
            write!(
                self.summary[1],
                "; uncredited={}",
                game.uncredited_station_kills
            )
            .unwrap();
            self.audience.clear();
            self.audience.extend(
                game.players
                    .iter()
                    .filter(|p| p.connected && p.in_scope)
                    .map(|p| p.connection),
            );
            for (i, size) in sizes.iter_mut().enumerate() {
                let chat = crate::wire::messages_001_035::ChatMessage {
                    sid_sender: -1,
                    chat_target: 0,
                    oid_recipient: -1,
                    voice_over: -1,
                    command_id: -1,
                    message: Some(std::borrow::Cow::Borrowed(self.summary[i].as_bytes())),
                    b_object_model: false,
                    oid_target: 0,
                    ot_target: 0,
                };
                let len = chat
                    .encode(&mut self.message)
                    .expect("prepared preset summary fits");
                *size = crate::wire::frame::pack_into(&[&self.message[..len]], &mut self.frames[i])
                    .expect("summary frame fits");
            }
        }
        let preset = self.preset;
        game.resolve_countdown(now, forced, &mut |event: Output<'_>| {
            let stage_changed = matches!(event, Output::StageChanged(Stage::Over));
            sink.emit(event);
            if preset && stage_changed {
                for (packet, &size) in self.frames.iter().zip(&sizes) {
                    for &connection in &self.audience {
                        sink.emit(Output::Publish {
                            connection,
                            packet: &packet[..size],
                        });
                    }
                }
            }
        })
    }
    /// `Server.Periodic.cs:55`: a normal expiry consumes the finale as well.
    pub fn advance_countdown(
        &mut self,
        game: &mut Match,
        now: f64,
        sink: &mut impl Sink,
    ) -> Decision {
        let decision = self.resolve(game, now, false, sink);
        if decision.expired {
            self.finale = None;
        }
        decision
    }
}

/// P1093/P1116 embedded-host clock. `Server.Timescale.cs:40-53` and
/// `Server.Broadcast.cs:105-112`: pause stops the WHOLE rules pass, including
/// cap/finale/economy/restarts; transport admits only PING. The absolute
/// deadlines are not rewritten, and resume restores the previous scale.
#[derive(Clone, Copy, Debug)]
pub struct Clock {
    pub now: f64,
    scale: f64,
    resume_scale: f64,
    paused: bool,
    pub allow_pause: bool,
}
impl Clock {
    pub fn new(now: f64, scale: f64, allow_pause: bool) -> Self {
        Self {
            now,
            scale,
            resume_scale: 1.0,
            paused: false,
            allow_pause,
        }
    }
    pub fn paused(&self) -> bool {
        self.paused
    }
    pub fn scale(&self) -> f64 {
        self.scale
    }
    pub fn set_paused(&mut self, paused: bool) -> Result<bool, &'static str> {
        if !self.allow_pause {
            return Err("Pause is single-player only");
        }
        if paused == self.paused {
            return Ok(false);
        }
        if paused {
            self.resume_scale = self.scale;
            self.scale = 0.0;
        } else {
            self.scale = self.resume_scale;
        }
        self.paused = paused;
        Ok(true)
    }
    pub fn advance(&mut self, period: f64) -> Option<f64> {
        if self.paused {
            return None;
        }
        self.now += period * self.scale;
        Some(self.now)
    }
    pub fn admits(&self, fmid: u16) -> bool {
        !self.paused || fmid == 35
    }
}

/// P703: acceleration AFTER the native base-income cast plus station sum.
/// Keep the native f32 base expression, then the C# double multiply and i64
/// conversion. `Mission.cs:1181-1183`, `fsmission.cpp:2536-2546`.
pub fn income(base: f32, civilization_bonus: f32, station_income: i64, multiplier: f64) -> i64 {
    fn cast(value: f64) -> i64 {
        // C# target-runtime conv.i8 (NaN/out of range -> i64::MIN).
        if !value.is_finite() || !(-9223372036854775808.0..9223372036854775808.0).contains(&value) {
            i64::MIN
        } else {
            value as i64
        }
    }
    let native =
        cast(f64::from(base * (1.0_f32 + civilization_bonus))).wrapping_add(station_income);
    cast(native as f64 * multiplier)
}

/// P378 explicit override wins, even if zero. Native hull endurance remains
/// the caller's default (`Server.Lifecycle.cs:393-404`).
pub fn lifepod_endurance(debug: bool, explicit: Option<f64>) -> Option<f64> {
    explicit.or(if debug { Some(1800.0) } else { None })
}

/// P1093 LAN-end action in peer insertion order; `Server.LanHost.cs:9-28`,
/// native `FedSrv/fsmission.cpp:281-283`. The owner completes/flushes its H60
/// snapshot before invoking this, then closes each peer AFTER queued sends.
/// Repeated calls are allowed until the owner's real shutdown flag is set.
pub fn end_lan(
    lan: bool,
    shutdown: bool,
    peers: &[(u32, i16)],
    mut send_then_close: impl FnMut(u32, &[u8]),
) {
    if !lan || shutdown {
        return;
    }
    use crate::wire::{frame, messages_113_166::QuitMission};
    for &(connection, ship) in peers {
        let msg = QuitMission {
            ship_id: ship,
            reason: 3,
            message: Some(std::borrow::Cow::Borrowed(b"The host ended the LAN game.")),
        };
        let mut message = [0u8; 128];
        let len = msg
            .encode(&mut message)
            .expect("fixed LAN-end message fits");
        let mut packet = [0u8; 132];
        let used = frame::pack_into(&[&message[..len]], &mut packet).expect("frame fits");
        send_then_close(connection, &packet[..used]);
    }
}
