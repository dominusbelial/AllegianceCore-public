//! The admin-cheat chat gate — port of `Server.AdminCheats.cs` (P554's
//! `DoCheatCode` hook; native `FedSrv/FedSrv.CPP:2814`, called from the chat
//! handler where native calls it, `FedSrv.CPP:5023`, debug builds only, before
//! target selection and relay). A `true` return means the line was a cheat and
//! is CONSUMED — never forwarded as chat (native `bForward = false`,
//! `FedSrv.CPP:5027`); `false` = ordinary chat that falls through to the relay
//! owned by the RS-H55 social plane.
//!
//! Privilege mirrors native `CanCheat`/`UTL::PrivilegedUser`
//! (`FedSrv.CPP:664`) via `liveSettings.adminCheats` and is OFF unless
//! explicitly configured (`ServerConfig.cs:741`). The shared secret (P602) is
//! compared fixed-time; a wrong bearer in front of a known cheat token is a
//! guessing attempt counted per connection (P1022 R1 F7,
//! `Server.CredentialLimits.cs:96`). Only the `relocate`, `timescale` (P612)
//! and `egress` (P661) tokens are ported; native's other tokens
//! (`FedSrv.CPP:2822-3022`) are follow-ups, not ported. Every rule is
//! classified in `docs/parity/rs-h65-admin.csv`.

use super::{AdminCheatsConfig, Effects, Frame, Peer, World, pack_frame};
use crate::session::social::wire::chat_message;
use std::collections::{HashMap, HashSet};

/// The cheat tokens this port recognises (`Server.AdminCheats.cs:100`), used
/// to tell a wrong-bearer GUESS from ordinary chat; keep in sync with
/// [`Cheats::handle`]'s token table.
pub const CHEAT_TOKENS: [&str; 3] = ["relocate", "timescale", "egress"];

/// `LiveSettingsConfig.MinTimeScale`/`MaxTimeScale`
/// (`ServerConfig.cs:516,519`).
pub const MIN_TIMESCALE: f64 = 0.1;
pub const MAX_TIMESCALE: f64 = 1.0;

/// The credential-guessing limits the wrong-bearer path counts against
/// (`CredentialGuessLimitsConfig` defaults, `CredentialGuessGuard.cs:16-42`).
#[derive(Clone, Debug)]
pub struct GuessLimits {
    pub enabled: bool,
    pub max_failures_per_connection: u32,
}

impl Default for GuessLimits {
    fn default() -> Self {
        Self {
            enabled: true,
            max_failures_per_connection: 3,
        }
    }
}

/// An `<allowed> matches <name>` comparison: case-insensitive, and an entry
/// ending in `*` is a PREFIX match (`Server.AdminCheats.cs:52-57`, native's
/// upper-cased allow-list comparison `_Utility/Utility.cpp:60-67`).
pub fn admin_name_matches(allowed: &str, name: &str) -> bool {
    if allowed.is_empty() || name.is_empty() {
        return false;
    }
    if let Some(prefix) = allowed.strip_suffix('*').filter(|_| allowed.len() > 1) {
        return name.len() >= prefix.len() && name[..prefix.len()].eq_ignore_ascii_case(prefix);
    }
    allowed.eq_ignore_ascii_case(name)
}

/// P602 — consume the leading bearer token when it equals the configured
/// secret (constant-time); yields the stripped remainder (the actual cheat
/// line, `""` when the line was just the secret).
pub fn consume_secret_prefix<'a>(secret: Option<&str>, message: &'a str) -> Option<&'a str> {
    let secret = secret.filter(|s| !s.is_empty())?;
    if message.is_empty() {
        return None;
    }
    let trimmed = message.trim_start();
    let split = index_whitespace(trimmed);
    let first = match split {
        Some(i) => &trimmed[..i],
        None => trimmed,
    };
    if !fixed_time_equals(secret, first) {
        return None;
    }
    Some(match split {
        Some(i) => trimmed[i + 1..].trim(),
        None => "",
    })
}

/// P1022 (R1 F7) — is this line a bearer presented in front of a known cheat
/// command? True only when the first whitespace token is non-empty AND the
/// second token is a recognised cheat: the exact shape of a secret guess.
pub fn looks_like_secret_prefixed_command(message: &str) -> bool {
    let trimmed = message.trim_start();
    let first = index_whitespace(trimmed);
    let Some(first) = first else {
        return false;
    };
    if first == 0 {
        return false;
    }
    let rest = trimmed[first + 1..].trim_start();
    if rest.is_empty() {
        return false;
    }
    let second = index_whitespace(rest);
    let token = match second {
        Some(i) => &rest[..i],
        None => rest,
    };
    CHEAT_TOKENS
        .iter()
        .any(|cheat| token.eq_ignore_ascii_case(cheat))
}

/// `IndexWhitespace` (`Server.AdminCheats.cs:213-219`).
fn index_whitespace(s: &str) -> Option<usize> {
    s.char_indices()
        .find(|(_, c)| matches!(c, ' ' | '\t' | '\r' | '\n'))
        .map(|(i, _)| i)
}

/// Constant-time secret comparison (length + bytes), so the presence/absence
/// of a single correct prefix character doesn't leak via timing
/// (`Server.AdminCheats.cs:75-80`).
fn fixed_time_equals(a: &str, b: &str) -> bool {
    let (ab, bb) = (a.as_bytes(), b.as_bytes());
    let mut diff = ab.len() ^ bb.len();
    for (x, y) in ab.iter().zip(bb.iter()) {
        diff |= usize::from(x ^ y);
    }
    diff == 0
}

/// P612 — the admin-unrestricted spectator predicate
/// (`Server.Spectate.cs:40-45`): allow-listed name + enabled section. Kept
/// here because the cheat bootstrap gate (P602) shares it.
pub fn admin_spectator_allowed(cfg: Option<&AdminCheatsConfig>, name: Option<&str>) -> bool {
    let Some(cfg) = cfg.filter(|c| c.enabled) else {
        return false;
    };
    let Some(name) = name.filter(|n| !n.is_empty()) else {
        return false;
    };
    cfg.allow_names
        .iter()
        .any(|allowed| admin_name_matches(allowed, name))
}

/// The cheat gate state: authenticated connections and per-connection guess
/// failure counts.
#[derive(Debug)]
pub struct Cheats {
    cfg: AdminCheatsConfig,
    limits: GuessLimits,
    authenticated: HashSet<u32>,
    failures: HashMap<u32, u32>,
    /// The P618 load-driven time-dilation controller is active (`sim.timeDilation`
    /// defaults to "auto", `ServerConfig.cs:538`): a manual `timescale` cheat
    /// then prints the MANUAL OVERRIDE line and the reply carries the
    /// suspension suffix (`Server.Timescale.cs:281-291`,
    /// `Server.AdminCheats.cs:203`).
    time_dilation_controller: bool,
}

/// The outcome of one chat line at the cheat gate.
#[derive(Debug, Default)]
pub struct CheatOutcome {
    /// The line was consumed (never relayed as chat).
    pub consumed: bool,
    /// `relocate` requests the caller applies to the world (validated here;
    /// see [`Cheats::relocate`]).
    pub relocate: Option<RelocateRequest>,
    /// `timescale` requests (already clamped).
    pub timescale: Option<f64>,
    /// An `egress` diagnostic was requested (the console line is emitted).
    pub egress: bool,
    /// The bootstrap secret authenticated this peer (P602).
    pub bootstrap: bool,
    /// A wrong bearer was counted (P1022).
    pub guessed: bool,
    /// The guess guard closed this connection (failure cap reached).
    pub closed: bool,
    /// A docked target's dock is cleared with the move (ship id).
    pub dock_cleared: Option<i16>,
    /// Individual no-filter replies to the sender (`SendAdminReply`).
    pub replies: Vec<String>,
}

/// A validated `relocate` request ( [`Cheats::relocate`] resolved it).
#[derive(Debug)]
pub struct RelocateRequest {
    pub target_ship: i16,
    pub sector_id: i16,
    pub x: f32,
    pub y: f32,
    pub z: f32,
    pub facing: Option<(f32, f32, f32)>,
}

impl Cheats {
    pub fn new(cfg: AdminCheatsConfig, limits: GuessLimits) -> Self {
        Self {
            cfg,
            limits,
            authenticated: HashSet::new(),
            failures: HashMap::new(),
            time_dilation_controller: true,
        }
    }

    /// The P618 controller flag (`Server.AdminCheats.cs:203` reads it for the
    /// reply suffix; `Server.Timescale.cs:281-291` for the console line).
    pub fn set_time_dilation_controller(&mut self, active: bool) {
        self.time_dilation_controller = active;
    }

    pub fn time_dilation_controller(&self) -> bool {
        self.time_dilation_controller
    }

    pub fn enabled(&self) -> bool {
        self.cfg.enabled
    }

    /// The active option (the spectator eligibility check shares it).
    pub fn config(&self) -> &AdminCheatsConfig {
        &self.cfg
    }

    pub fn is_authenticated(&self, peer: u32) -> bool {
        self.authenticated.contains(&peer)
    }

    /// The authenticated set, sorted (driver observability; the C#
    /// `_adminAuthenticated`).
    pub fn authenticated(&self) -> Vec<u32> {
        let mut ids: Vec<u32> = self.authenticated.iter().copied().collect();
        ids.sort_unstable();
        ids
    }

    /// `PrivilegedConnection` (`Server.Privileges.cs:11-13`): with a secret,
    /// the authenticated set; without, a verified loopback socket.
    fn privileged(&self, peer: &Peer) -> bool {
        match self.cfg.secret.as_deref().filter(|s| !s.is_empty()) {
            Some(_) => self.authenticated.contains(&peer.id),
            None => peer.loopback,
        }
    }

    /// P554/P602 — `CanUseAdminCheats` (`Server.AdminCheats.cs:151-159`).
    pub fn can_use(&self, peer: &Peer) -> bool {
        if !self.cfg.enabled || !self.privileged(peer) {
            return false;
        }
        if peer.name.is_empty() {
            return false;
        }
        self.cfg
            .allow_names
            .iter()
            .any(|a| admin_name_matches(a, &peer.name))
    }

    /// `TryHandleAdminCheat` (`Server.AdminCheats.cs:167-211`), for one
    /// inbound chat line from `peer` (whose seated ship must exist —
    /// `Server.Dispatch.cs:637` runs it only for a seated sender with a
    /// mission).
    pub fn handle(&mut self, peer: &Peer, world: &World<'_>, message: &str) -> CheatOutcome {
        let mut out = CheatOutcome::default();
        if message.is_empty() {
            return out;
        }
        // Authenticate a secret-bearing command before enabling passive
        // viewing; only enabled, allow-listed peers may use this bootstrap.
        let bootstrap_eligible = admin_spectator_allowed(Some(&self.cfg), Some(peer.name.as_str()));
        if bootstrap_eligible {
            if consume_secret_prefix(self.cfg.secret.as_deref(), message).is_some() {
                self.authenticated.insert(peer.id);
                out.bootstrap = true;
                // A correct secret is never slowed (P1022 R1 F7).
                self.failures.remove(&peer.id);
            } else if self.cfg.secret.as_deref().is_some_and(|s| !s.is_empty())
                && !self.authenticated.contains(&peer.id)
                && looks_like_secret_prefixed_command(message)
            {
                // P1022 (R1 F7) — a WRONG bearer in front of a known cheat is
                // a guessing attempt (`RecordCredentialGuessFailure`).
                out.guessed = true;
                let failures = self.failures.entry(peer.id).or_insert(0);
                *failures += 1;
                if self.limits.enabled && *failures >= self.limits.max_failures_per_connection {
                    out.closed = true;
                    // `if (RecordCredentialGuessFailure(...)) return true;` —
                    // the guard's close decision consumes the line.
                    out.consumed = true;
                    return out;
                }
            }
        }
        if !self.can_use(peer) {
            return out;
        }

        // Strip a presented bearer; an authenticated logon session may also
        // send commands without repeating it.
        let mut msg = message;
        let presented = consume_secret_prefix(self.cfg.secret.as_deref(), msg).is_some();
        if presented {
            msg = consume_secret_prefix(self.cfg.secret.as_deref(), message)
                .expect("presented checked");
        }
        if msg.is_empty() {
            out.consumed = presented;
            return out;
        }

        // Token = first whitespace-delimited word (native ZString::GetToken,
        // FedSrv.CPP:2819), matched case-insensitively like native's lstrcmpi.
        let trimmed = msg.trim_start();
        let split = index_whitespace(trimmed);
        let (token, rest) = match split {
            Some(i) => (&trimmed[..i], trimmed[i + 1..].trim()),
            None => (trimmed, ""),
        };

        if token.eq_ignore_ascii_case("relocate") {
            self.relocate(peer, world, rest, &mut out);
            return into_consumed(out, presented);
        }
        if token.eq_ignore_ascii_case("timescale") {
            self.timescale(peer, rest, &mut out);
            return into_consumed(out, presented);
        }
        if token.eq_ignore_ascii_case("egress") {
            out.egress = true;
            return into_consumed(out, presented);
        }
        // Privileged but an unrecognized/out-of-scope token → not a cheat
        // (native fIsCheat=false) → forwarded as ordinary chat.
        out.consumed = presented;
        out
    }

    /// `HandleRelocateCheat` (`Server.AdminCheats.cs:290-360`): parse, resolve
    /// the target, check ownership and the P1029 flying-only gate, clear a
    /// dock, and queue the reply. The world move itself is the caller's
    /// effect (`Relocation`) applied through the SAME path a warp transit
    /// uses (`RelocateShipToSector`).
    fn relocate(&mut self, sender: &Peer, world: &World<'_>, rest: &str, out: &mut CheatOutcome) {
        let parts: Vec<&str> = rest.split_whitespace().collect();
        if parts.len() != 5 && parts.len() != 8 {
            out.replies
                .push("relocate: need <shipId> <sectorId> <x> <y> <z> [fx fy fz]".to_owned());
            return;
        }
        let (Some(target_ship), Some(sector_id)) = (parse_cs_i16(parts[0]), parse_cs_i16(parts[1]))
        else {
            out.replies.push(
                "relocate: bad numbers — expected <shipId:int> <sectorId:int> <x> <y> <z> [fx fy fz]"
                    .to_owned(),
            );
            return;
        };
        let (Some(x), Some(y), Some(z)) = (
            parse_cs_f32(parts[2]),
            parse_cs_f32(parts[3]),
            parse_cs_f32(parts[4]),
        ) else {
            out.replies.push(
                "relocate: bad numbers — expected <shipId:int> <sectorId:int> <x> <y> <z> [fx fy fz]"
                    .to_owned(),
            );
            return;
        };

        // Resolve the TARGET ship (`_peerShips` lookup by ship id).
        let Some(target) = world.peer_by_ship(target_ship).filter(|p| !p.pending) else {
            out.replies
                .push(format!("relocate: no live peer ship {target_ship}"));
            return;
        };

        // Ownership: the sender's own ship, or an MCP-harness bot
        // (`MayRelocate`, `Server.AdminCheats.cs:255-260`; a prefix alone is
        // insufficient — P655 requires the harness grant).
        if target.ship_id != sender.ship_id && !target.harness {
            out.replies.push(format!(
                "relocate: ship {target_ship} is not a ship you control or launched \
                 (not your own, and not an MCP-harness bot) — refused"
            ));
            return;
        }

        let Some(mission) = target.mission else {
            out.replies
                .push(format!("relocate: no sector {sector_id} in this mission"));
            return;
        };
        let Some(dest) = world.sector(mission, sector_id) else {
            out.replies
                .push(format!("relocate: no sector {sector_id} in this mission"));
            return;
        };

        // P1029 — flying-only targets: dead, boarded or team-lobby ships are
        // refused; a docked ship is allowed and its dock is cleared.
        let grounded = if target.dead {
            Some("dead")
        } else if target.aboard {
            Some("boarded on another ship")
        } else if target.side_id < 0 {
            Some("in the team lobby (not on a side)")
        } else {
            None
        };
        if let Some(grounded) = grounded {
            out.replies.push(format!(
                "relocate: ship {} is {grounded} — cannot relocate, only a flying ship can be moved",
                target.ship_id
            ));
            return;
        }
        if target.station_id.is_some() {
            // appmsg.cpp:1044-1049 SetStation(NULL); the P75 re-dock debounce
            // timestamp is the caller's clock. Cleared BEFORE the sector check,
            // exactly where C# clears it (`Server.AdminCheats.cs:327-331`).
            out.dock_cleared = Some(target.ship_id);
        }

        if target.sector_id.is_none() {
            out.replies.push(
                "relocate: ship is not in a sector (docked/unplaced) — cannot relocate".to_owned(),
            );
            return;
        }

        let mut facing = None;
        if parts.len() == 8 {
            let (Some(fx), Some(fy), Some(fz)) = (
                parse_cs_f32(parts[5]),
                parse_cs_f32(parts[6]),
                parse_cs_f32(parts[7]),
            ) else {
                return; // C# returns silently on a bad facing triple
            };
            facing = Some((fx, fy, fz));
        }

        out.relocate = Some(RelocateRequest {
            target_ship,
            sector_id,
            x,
            y,
            z,
            facing,
        });
        out.replies.push(format!(
            "relocate: ship {target_ship} -> sector {sector_id} ({}) at ({x:.1},{y:.1},{z:.1})",
            dest.name
        ));
    }

    /// P612 — `HandleTimescaleCheat` (`Server.Timescale.cs:320-333`): parse a
    /// float, clamp to [0.1, 1.0], reply. With the P618 controller active the
    /// reply carries the suspension suffix.
    fn timescale(&mut self, _sender: &Peer, rest: &str, out: &mut CheatOutcome) {
        let text = rest.trim();
        match parse_cs_f64(text) {
            Some(v) if v.is_finite() => {
                let clamped = v.clamp(MIN_TIMESCALE, MAX_TIMESCALE);
                out.timescale = Some(clamped);
                let percent = (clamped * 100.0).round() as i64;
                let suffix = if self.time_dilation_controller {
                    "; auto time dilation suspended (manual override)"
                } else {
                    ""
                };
                // C#'s invariant `:P0` renders "50 % speed" (space before the
                // percent sign, `NumberFormatInfo.PercentPositivePattern`).
                out.replies.push(format!(
                    "sim.timeScale = {clamped} (world runs at {percent} % speed){suffix}"
                ));
            }
            _ => out.replies.push(format!(
                "timescale: expected a number in [{MIN_TIMESCALE},{max}] — got '{text}'",
                max = format_max_timescale()
            )),
        }
    }
}

/// `1.0` renders as `1` under C#'s `:R` (`ServerConfig.cs:519`).
fn format_max_timescale() -> &'static str {
    "1"
}

fn into_consumed(mut out: CheatOutcome, presented: bool) -> CheatOutcome {
    out.consumed = true;
    let _ = presented;
    out
}

/// `short.TryParse(text, out short)` with the default `NumberStyles.Integer`
/// (optional leading sign, digits) — `Server.AdminCheats.cs:296-297`.
fn parse_cs_i16(text: &str) -> Option<i16> {
    let (sign, digits) = match text.strip_prefix('+') {
        Some(rest) => (1i32, rest),
        None => match text.strip_prefix('-') {
            Some(rest) => (-1i32, rest),
            None => (1, text),
        },
    };
    if digits.is_empty() || !digits.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    let value: i32 = digits.parse().ok()?;
    i16::try_from(sign * value).ok()
}

/// `float.TryParse(text, NumberStyles.Float, Invariant)` — sign, digits, one
/// decimal point, exponent; no specials, no whitespace (tokens are already
/// split). `Server.AdminCheats.cs:298-301`.
fn parse_cs_f32(text: &str) -> Option<f32> {
    parse_cs_f64(text)
        .map(|v| v as f32)
        .filter(|v| v.is_finite())
}

fn parse_cs_f64(text: &str) -> Option<f64> {
    if text.is_empty() {
        return None;
    }
    let bytes = text.as_bytes();
    let mut i = 0;
    if matches!(bytes[0], b'+' | b'-') {
        i = 1;
    }
    let mut digits = 0;
    let mut point = false;
    while i < bytes.len() {
        match bytes[i] {
            b'0'..=b'9' => digits += 1,
            b'.' if !point => point = true,
            b'e' | b'E' if digits > 0 => {
                // Exponent: optional sign then digits required.
                let mut j = i + 1;
                if j < bytes.len() && matches!(bytes[j], b'+' | b'-') {
                    j += 1;
                }
                if j >= bytes.len() || !bytes[j..].iter().all(|b| b.is_ascii_digit()) {
                    return None;
                }
                return text.parse().ok();
            }
            _ => return None,
        }
        i += 1;
    }
    if digits == 0 {
        return None;
    }
    text.parse().ok()
}

/// The console line the `egress` cheat prints when no profiler window has
/// completed yet (`Server.Egress.cs:127-130`).
pub const EGRESS_NO_WINDOW: &str =
    "[egress-by-type-table] no completed window; enable profiler and wait one report interval";

/// Build the individual no-filter admin reply frame (`SendAdminReply`,
/// `Server.AdminCheats.cs:449-459`): native `SendChatf(NULL,
/// CHAT_INDIVIDUAL_NOFILTER, shipID, NA, text)` (`FedSrv.CPP:2834`). The
/// `ChatData` field initializer leaves voice over at `-1`, the command id at
/// `0` and the object-model flags off.
pub fn admin_reply_frame(peer: u32, ship_id: i16, text: &str) -> Frame {
    let message = chat_message(
        ship_id,
        super::CHAT_INDIVIDUAL_NOFILTER,
        ship_id,
        -1,
        0,
        false,
        0,
        0,
        text,
    );
    pack_frame(peer, &message)
}

/// Drain the cheat outcome into the shared effect list (replies become
/// frames; the guess counters and the close ride the effects). `Effects`
/// fields not owned here (relocations, dock clears, timescale broadcast) are
/// filled by the [`super::Admin`] orchestrator.
pub fn apply_replies(out: &CheatOutcome, peer: &Peer, effects: &mut Effects) {
    for reply in &out.replies {
        effects
            .frames
            .push(admin_reply_frame(peer.id, peer.ship_id, reply));
    }
    if out.guessed {
        effects.guess_failures.push(peer.id);
        if out.closed {
            effects.closes.push(peer.id);
        }
    }
    if out.bootstrap {
        effects.guess_successes.push(peer.id);
    }
}
