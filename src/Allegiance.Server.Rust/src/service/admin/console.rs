//! The stdin/embedding console — port of `Server.Console.cs`
//! (`RequestConsoleCommand`, `ReadConsoleInput`, `ProcessConsoleCommands`,
//! `ExecuteConsoleCommand`, `PrintConsolePlayers`, `PrintConsoleStatus`,
//! `BootConsolePlayer`, `SendConsoleChat`, `ObserveConsoleChat`,
//! `ConsoleText`/`StripConsoleControls`).
//!
//! Native authority: the AllSrvUI admin console this replaces —
//! `AllSrvUI/PagePlayers.cpp:94-120,431-454,472-511` (roster events) and
//! `:776-829` (boot), `AllSrvUI/PageChat.cpp:515-520` +
//! `AdminPageThreadWnd.cpp:182-213` (the console line replacing the message
//! box; `FedSrv/FedSrv.CPP:3129-3130` routes only `CHAT_ADMIN` to the admin
//! page), `AllSrvUISheet.cpp:155-204` (stage), `FedSrv/counters.h:4-36`
//! (activity counters), `FedSrv/AdminUser.cpp:168-175` (QSR_AdminBooted).
//! The stdin console itself is a C#-port design (P913); every rule is
//! classified in `docs/parity/rs-h65-admin.csv`.

use super::{
    CHAT_EVERYONE, CHAT_INDIVIDUAL, CID_NONE, Effects, QSR_ADMIN_BOOTED, SecretSources,
    TECH_MAX_BITS, TECH_MAX_SIDES, World, pack_frame,
};
use crate::session::social::wire::{chat_message, quit_mission};
use std::collections::{BTreeMap, VecDeque};

/// `ConsoleChatCapacity` (`Server.Console.cs:13`).
pub const CHAT_CAPACITY: usize = 200;
/// `ConsoleCommandLength` (`Server.Console.cs:14`).
pub const COMMAND_LENGTH: usize = 1024;
/// The bounded command queue (`Server.Console.cs:15-16`).
pub const QUEUE_CAPACITY: usize = 64;
/// Commands executed per pass (`ProcessConsoleCommands`, 8 max).
pub const COMMANDS_PER_PASS: usize = 8;

/// `ConsoleUsage` (`Server.Console.cs:17`).
pub const USAGE: &str = "usage: help | players | boot <id> | say <text> | whisper <id> <text> | \
                         status | chat [n|on|off] | alerts on|off | skills | override-tech \
                         <game-index> <side> <bit> on|off";

/// The counters/facts `status` and `players` read
/// (`Server.Console.cs:190-203`: `LoopIterations`, `Overruns` and the
/// cumulative `Counters` window read without draining profiler windows).
#[derive(Clone, Debug, Default)]
pub struct Status {
    /// `_consoleConnections.Count`.
    pub connections: usize,
    /// `LoopIterations`.
    pub ticks: u64,
    /// `Overruns`.
    pub overruns: u64,
    pub packets_out: u64,
    pub bytes_out: u64,
    pub timeouts: u64,
}

/// The console plane: the command queue, the chat ring, the toggles and the
/// redaction secrets.
#[derive(Debug)]
pub struct Console {
    queue: VecDeque<String>,
    chats: VecDeque<String>,
    enabled: bool,
    alerts: bool,
    secrets: Vec<String>,
    started_ms: i64,
    /// `Mission.TechOverrides` applied through `override-tech`
    /// (game index → (side, bit) → setting).
    tech: BTreeMap<usize, BTreeMap<(usize, usize), bool>>,
}

impl Console {
    /// `InitializeConsole` (`Server.Console.cs:29-46`): only the configured
    /// credentials are read, never `LOGONREQ` or identity tickets; each source
    /// also joins in its control-stripped form, deduplicated, longest first so
    /// a redaction cannot leave a shorter secret's tail behind.
    pub fn new(now_ms: i64, secrets: SecretSources) -> Self {
        let SecretSources {
            moderator_accounts,
            admin_secret,
            harness_secret,
            bot_secret,
        } = secrets;
        let mut sources: Vec<String> = moderator_accounts
            .into_iter()
            .chain(admin_secret)
            .chain(harness_secret)
            .chain(bot_secret)
            .filter(|s| !s.is_empty())
            .flat_map(|s| {
                let stripped = strip_controls(&s);
                if stripped.is_empty() {
                    vec![s]
                } else {
                    vec![s, stripped]
                }
            })
            .collect();
        // Distinct, ordered by descending length (a stable order keeps the
        // redaction result identical run to run).
        let mut seen = Vec::new();
        for s in &sources {
            if !seen.contains(s) {
                seen.push(s.clone());
            }
        }
        sources = seen;
        sources.sort_by_key(|s| std::cmp::Reverse(s.len()));
        Self {
            queue: VecDeque::new(),
            chats: VecDeque::new(),
            enabled: false,
            alerts: true,
            secrets: sources,
            started_ms: now_ms,
            tech: BTreeMap::new(),
        }
    }

    /// The `override-tech` overrides applied so far (driver observability;
    /// the C# state lives on `Mission.TechOverrides`).
    pub fn tech_overrides(&self) -> &BTreeMap<usize, BTreeMap<(usize, usize), bool>> {
        &self.tech
    }

    /// `RequestConsoleCommand` (`Server.Console.cs:52-57`): oversize lines
    /// arrive as "?" (the caller never echoes untrusted input); a full queue
    /// rejects immediately. The C# journal hook (RS-H02) is the caller's
    /// concern and has no Rust journal yet.
    pub fn request(&mut self, line: &str) -> bool {
        let clean = if line.chars().count() > COMMAND_LENGTH {
            "?"
        } else {
            line
        };
        if self.queue.len() >= QUEUE_CAPACITY {
            return false;
        }
        self.queue.push_back(clean.to_owned());
        true
    }

    /// `ProcessConsoleCommands` (`Server.Console.cs:86-88`): at most eight
    /// commands per call, on the owner thread.
    pub fn process(&mut self, world: &World<'_>, status: &Status, now_ms: i64, out: &mut Effects) {
        for _ in 0..COMMANDS_PER_PASS {
            let Some(line) = self.queue.pop_front() else {
                break;
            };
            self.execute(&line, world, status, now_ms, out);
        }
    }

    fn execute(
        &mut self,
        line: &str,
        world: &World<'_>,
        status: &Status,
        now_ms: i64,
        out: &mut Effects,
    ) {
        let line = line.trim();
        if line.is_empty() {
            return;
        }
        // `IndexOfAny([' ', '\t'])` — verb = first token, lower-cased.
        let split = line.find([' ', '\t']);
        let (verb, rest) = match split {
            Some(i) => (
                line[..i].to_ascii_lowercase(),
                line[i + 1..].trim().to_owned(),
            ),
            None => (line.to_ascii_lowercase(), String::new()),
        };
        let rest = rest.as_str();
        let empty = rest.is_empty();
        match verb.as_str() {
            "help" if empty => out.console.push(USAGE.to_owned()),
            "skills" if empty => out.skills_requested = true,
            "players" if empty => self.print_players(world, out),
            "status" if empty => self.print_status(world, status, now_ms, out),
            "boot" if console_id(rest).is_some() => {
                self.boot(console_id(rest).expect("checked"), world, out);
            }
            "say" if !empty => self.send_console_chat(world, None, rest, now_ms, out),
            "whisper" => {
                // `rest.IndexOfAny([' ', '\t']) > 0` + a parseable id + a
                // non-empty remainder (`Server.Console.cs:139-145`).
                let whisper = rest
                    .find([' ', '\t'])
                    .filter(|space| *space > 0)
                    .and_then(|space| {
                        console_id(&rest[..space]).map(|id| (id, rest[space + 1..].trim()))
                    });
                match whisper {
                    Some((id, text)) if !text.is_empty() => {
                        self.send_console_chat(world, Some(id), text, now_ms, out);
                    }
                    _ => out.console.push(USAGE.to_owned()),
                }
            }
            "override-tech" => {
                if !self.override_tech(rest, world, out) {
                    out.console.push(USAGE.to_owned());
                }
            }
            "chat" => {
                if rest.eq_ignore_ascii_case("on") || rest.eq_ignore_ascii_case("off") {
                    self.enabled = rest.eq_ignore_ascii_case("on");
                    out.console.push(format!(
                        "[console] chat={} capacity={}",
                        if self.enabled { "on" } else { "off" },
                        CHAT_CAPACITY
                    ));
                    return;
                }
                let mut count = 20usize;
                if !rest.is_empty() {
                    match plain_count(rest) {
                        Some(n) if (1..=CHAT_CAPACITY).contains(&n) => count = n,
                        _ => {
                            out.console.push(USAGE.to_owned());
                            return;
                        }
                    }
                }
                let count = count.min(self.chats.len());
                out.console.push(format!(
                    "[console] chat history={count} retained={} enabled={}",
                    self.chats.len(),
                    // C# renders the bool as "True"/"False".
                    if self.enabled { "True" } else { "False" }
                ));
                for entry in self.chats.iter().take(count) {
                    out.console.push(entry.clone());
                }
            }
            "alerts" if rest.eq_ignore_ascii_case("on") || rest.eq_ignore_ascii_case("off") => {
                self.alerts = rest.eq_ignore_ascii_case("on");
                out.console.push(format!(
                    "[console] alerts={}",
                    if self.alerts { "on" } else { "off" }
                ));
            }
            // Never echo malformed input: it might be a credential pasted at
            // the prompt (`Server.Console.cs:170`).
            _ => out.console.push(USAGE.to_owned()),
        }
    }

    /// The `override-tech <game> <side> <bit> on|off` command
    /// (`Server.Console.cs:114-129`): four whitespace-separated arguments,
    /// a game index below the mission count, integer side/bit and an on/off
    /// verb; `Mission.OverrideTechBit` (`Model/Mission.TechOverrides.cs:10-17`,
    /// native `AdminGame.cpp:312-328`) accepts only a `NotStarted` stage, a
    /// native side slot and a native tech bit — a refused call changes
    /// nothing and the console still reports the attempt.
    fn override_tech(&mut self, rest: &str, world: &World<'_>, out: &mut Effects) -> bool {
        let args: Vec<&str> = rest.split_whitespace().collect();
        if args.len() != 4 {
            return false;
        }
        let Some(game) = console_id(args[0]) else {
            return false;
        };
        let game = game as usize;
        if game >= world.missions.len() {
            return false;
        }
        // `int.TryParse(..., NumberStyles.Integer, ...)`: optional sign, digits.
        let (Ok(side), Ok(bit)) = (args[1].parse::<i32>(), args[2].parse::<i32>()) else {
            return false;
        };
        let on = match args[3] {
            "on" => true,
            "off" => false,
            _ => return false,
        };
        let accepted = world.missions[game].not_started
            && (0..TECH_MAX_SIDES as i32).contains(&side)
            && (0..TECH_MAX_BITS as i32).contains(&bit);
        if accepted {
            self.tech
                .entry(game)
                .or_default()
                .insert((side as usize, bit as usize), on);
        }
        out.console.push(format!(
            "[console] override-tech game={game} side={side} bit={bit} {} {}",
            args[3],
            if accepted { "accepted" } else { "refused" }
        ));
        true
    }

    /// `PrintConsolePlayers` (`Server.Console.cs:160-177`): query the live
    /// state, never a second roster.
    fn print_players(&self, world: &World<'_>, out: &mut Effects) {
        let seated = world.peers.iter().filter(|p| !p.pending).count();
        let _pending = world.peers.len() - seated;
        out.console.push(format!(
            "[console] players={} (id=ship/user id)",
            world.peers.len()
        ));
        for peer in world.peers.iter().filter(|p| !p.pending) {
            let game = peer
                .mission
                .and_then(|m| world.missions.get(m))
                .map_or("", |m| m.name.as_str());
            let state = if peer.aboard {
                "aboard"
            } else if peer.station_id.is_some() {
                "docked"
            } else if peer.sector_id.is_none() {
                "lobby"
            } else {
                "flying"
            };
            out.console.push(format!(
                "[player] id={} peer={} name='{}' game='{}' team='{}' sector='{}' state={}",
                peer.ship_id,
                peer.id,
                self.console_text(&peer.name, 128),
                self.console_text(game, 128),
                self.console_text(world.side_name(peer), 128),
                self.console_text(&peer.sector_name, 128),
                state
            ));
        }
        for peer in world.peers.iter().filter(|p| p.pending) {
            let game = peer
                .mission
                .and_then(|m| world.missions.get(m))
                .map_or("", |m| m.name.as_str());
            out.console.push(format!(
                "[player] id={} peer={} name='{}' game='{}' team='lobby' sector='' state=side-select",
                peer.ship_id,
                peer.id,
                self.console_text(&peer.name, 128),
                self.console_text(game, 128)
            ));
        }
    }

    /// `PrintConsoleStatus` (`Server.Console.cs:181-191`): `uptime` is the
    /// injected elapsed seconds (`F1`), `LoopIterations`/`Overruns` and the
    /// cumulative counters read without draining profiler windows.
    fn print_status(&self, world: &World<'_>, status: &Status, now_ms: i64, out: &mut Effects) {
        let seated = world.peers.iter().filter(|p| !p.pending).count();
        let uptime = (now_ms - self.started_ms) as f64 / 1000.0;
        out.console.push(format!(
            "[console] status connections={} players={} seated={} missions={} uptime={uptime:.1}s \
             ticks={} overruns={} packetsOut={} bytesOut={} timeouts={}",
            status.connections,
            world.peers.len(),
            seated,
            world.missions.len(),
            status.ticks,
            status.overruns,
            status.packets_out,
            status.bytes_out,
            status.timeouts,
        ));
        for mission in world.missions {
            out.console.push(format!(
                "[console] game='{}' stage={}",
                self.console_text(&mission.name, 128),
                mission.stage
            ));
        }
    }

    /// `BootConsolePlayer` (`Server.Console.cs:194-203`): the same guaranteed
    /// notice/departure path as ADM-0001 — `BootAdminPlayer` sends
    /// `QUIT_MISSION(AdminBooted)` (native `AdminUser.cpp:168-175`
    /// `QSR_AdminBooted`) and the caller releases the peer (the departure's
    /// own packets belong to the session planes and are recorded as the
    /// `booted` effect, not replayed here).
    fn boot(&mut self, id: i16, world: &World<'_>, out: &mut Effects) {
        if let Some(peer) = world.peer_by_ship(id) {
            let message = quit_mission(peer.ship_id, QSR_ADMIN_BOOTED, "");
            out.frames.push(pack_frame(peer.id, &message));
            out.booted.push(peer.id);
            out.console.push(format!("[console] boot id={id}"));
            return;
        }
        out.console.push(format!("[console] no player id={id}"));
    }

    /// `SendConsoleChat` (`Server.Console.cs:209-241`): object-model system
    /// chat with `NA` targets and no command/voice
    /// (`AdminUser.cpp:114-124`, `AdminServer.cpp:121-133`).
    fn send_console_chat(
        &mut self,
        world: &World<'_>,
        target: Option<i16>,
        text: &str,
        now_ms: i64,
        out: &mut Effects,
    ) {
        let text = self.console_text(text, COMMAND_LENGTH);
        if text.is_empty() {
            out.console.push(USAGE.to_owned());
            return;
        }
        if let Some(target) = target {
            let peer = world.peer_by_ship(target);
            let Some(peer) = peer else {
                out.console.push(format!("[console] no player id={target}"));
                return;
            };
            let message = chat_message(
                -1,
                CHAT_INDIVIDUAL,
                target,
                -1,
                CID_NONE,
                true,
                -1,
                -1,
                &text,
            );
            out.frames.push(pack_frame(peer.id, &message));
            self.observe_chat(
                peer.mission,
                world,
                Some("SERVER"),
                CHAT_INDIVIDUAL,
                target,
                &text,
                now_ms,
                out,
            );
            out.console
                .push(format!("[console] whisper id={target} sent"));
        } else {
            for index in 0..world.missions.len() {
                let message =
                    chat_message(-1, CHAT_EVERYONE, -1, -1, CID_NONE, true, -1, -1, &text);
                // `_peerShips` order first, then `_pendingSideSelect`
                // (`Server.Console.cs:229-235`) — the caller supplies the
                // roster in that order.
                for peer in world.peers.iter() {
                    if peer.mission == Some(index) {
                        out.frames.push(pack_frame(peer.id, &message));
                    }
                }
                self.observe_chat(
                    Some(index),
                    world,
                    Some("SERVER"),
                    CHAT_EVERYONE,
                    -1,
                    &text,
                    now_ms,
                    out,
                );
            }
            out.console
                .push("[console] say sent to all games".to_owned());
        }
    }

    /// `ObserveConsoleChat` (`Server.Console.cs:246-266`): the ring and the
    /// live alert line; `CHAT_ADMIN` targets alert only while alerts are on.
    #[allow(clippy::too_many_arguments)] // the C# entry point takes the same nine facts
    pub fn observe_chat(
        &mut self,
        mission: Option<usize>,
        world: &World<'_>,
        sender: Option<&str>,
        target: i32,
        recipient: i16,
        message: &str,
        now_ms: i64,
        out: &mut Effects,
    ) {
        let alert = target == super::CHAT_ADMIN;
        if !self.enabled && (!alert || !self.alerts) {
            return;
        }
        let game = mission
            .and_then(|m| world.missions.get(m))
            .map_or("", |m| m.name.as_str());
        let entry = format!(
            "[{}] {} game='{}' sender='{}' target={target} recipient={recipient} message='{}'",
            if alert && self.alerts {
                "admin-alert"
            } else {
                "admin-chat"
            },
            iso8601(now_ms),
            self.console_text(game, 128),
            self.console_text(sender.unwrap_or("SERVER"), 128),
            self.console_text(message, COMMAND_LENGTH),
        );
        if self.enabled {
            if self.chats.len() >= CHAT_CAPACITY {
                self.chats.pop_front();
            }
            self.chats.push_back(entry.clone());
        }
        if self.enabled || (alert && self.alerts) {
            out.console.push(entry);
        }
    }

    /// `ConsoleText` (`Server.Console.cs:268-276`): redact BEFORE truncation
    /// so a cut-off credential cannot escape as a prefix, strip control and
    /// format characters, redact again, then truncate.
    pub fn console_text(&self, text: &str, limit: usize) -> String {
        let mut text = text.to_owned();
        for secret in &self.secrets {
            text = text.replace(secret, "[redacted]");
        }
        text = strip_controls(&text);
        for secret in &self.secrets {
            text = text.replace(secret, "[redacted]");
        }
        if text.chars().count() > limit {
            text.chars().take(limit).collect()
        } else {
            text
        }
    }
}

/// `StripConsoleControls` (`Server.Console.cs:278-284`): drop control
/// characters and Unicode format (`Cf`) characters. `char::is_control` covers
/// `Cc`; the `Cf` set is the format block list (the same categories the .NET
/// `UnicodeCategory.Format` test removes).
pub fn strip_controls(text: &str) -> String {
    let mut result = String::with_capacity(text.len());
    for c in text.chars() {
        if c.is_control() || is_format(c) {
            continue;
        }
        result.push(c);
    }
    result
}

/// The `Cf` (format) code points `UnicodeCategory.Format` reports, as the
/// block ranges .NET maps to `Format` for the BMP + supplementary planes.
fn is_format(c: char) -> bool {
    matches!(c,
        '\u{00AD}'                    // SOFT HYPHEN
        | '\u{0600}'..='\u{0605}'     // ARABIC NUMBER SIGN..DOMARK
        | '\u{061C}'                  // ARABIC LETTER MARK
        | '\u{06DD}' | '\u{070F}' | '\u{0890}' | '\u{0891}' | '\u{08E2}'
        | '\u{180E}'                  // MONGOLIAN VOWEL SEPARATOR
        | '\u{200B}'..='\u{200F}'     // ZWSP..RLM
        | '\u{202A}'..='\u{202E}'     // embedding/override controls
        | '\u{2060}'..='\u{2064}'     // word joiner..invisible plus
        | '\u{2066}'..='\u{206F}'     // bidi isolates..deprecated format
        | '\u{FEFF}'                  // ZERO WIDTH NO-BREAK SPACE
        | '\u{FFF9}'..='\u{FFFB}'     // interlinear annotation
        | '\u{110BD}' | '\u{110CD}'
        | '\u{1BCA0}'..='\u{1BCA3}'
        | '\u{1D173}'..='\u{1D17A}'
        | '\u{E0001}'
        | '\u{E0020}'..='\u{E007F}')
}

/// `DateTimeOffset.UtcNow:O` from an injected millisecond instant (UTC).
pub fn iso8601(now_ms: i64) -> String {
    let secs = now_ms.div_euclid(1000);
    let millis = now_ms.rem_euclid(1000);
    let (y, m, d, hh, mm, ss) = civil_from_unix(secs);
    format!("{y:04}-{m:02}-{d:02}T{hh:02}:{mm:02}:{ss:02}.{millis:03}000+00:00")
}

/// Days-from-civil (Howard Hinnant's algorithm) — the proleptic Gregorian
/// calendar the .NET `DateTimeOffset` formatter prints.
fn civil_from_unix(secs: i64) -> (i64, u32, u32, u32, u32, u32) {
    let days = secs.div_euclid(86_400);
    let rem = secs.rem_euclid(86_400);
    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146_096) / 365;
    let y = yoe + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let m = if mp < 10 { mp + 3 } else { mp - 9 } as u32;
    let y = if m <= 2 { y + 1 } else { y };
    (
        y,
        m,
        d,
        (rem / 3600) as u32,
        ((rem % 3600) / 60) as u32,
        (rem % 60) as u32,
    )
}

/// `TryConsoleId` (`Server.Console.cs:173-174`): `short.TryParse` with
/// `NumberStyles.None` (digits only) and `>= 0`.
pub fn console_id(text: &str) -> Option<i16> {
    if text.is_empty() || !text.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    text.parse::<i32>()
        .ok()
        .and_then(|v| i16::try_from(v).ok())
        .filter(|v| *v >= 0)
}

/// `int.TryParse(rest, NumberStyles.None, ...)` for the `chat [n]` count.
fn plain_count(text: &str) -> Option<usize> {
    if text.is_empty() || !text.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    text.parse().ok()
}

/// The stdin reader half of `ReadConsoleInput`
/// (`Server.Console.cs:60-84`): discard oversize lines without retaining them
/// or echoing untrusted input; `\r` is dropped; EOF flushes the partial line
/// (and marks it oversize when the line was truncated). The plane approximates
/// the C# char count with the UTF-8 start-byte count, which is exact for the
/// BMP. RS-H65 note: in C# EOF does NOT stop the server; the Rust port's
/// process harness treats stdin EOF as a drain trigger (a port design — see
/// [`super::drain`]).
#[derive(Debug, Default)]
pub struct Stdin {
    line: Vec<u8>,
    chars: usize,
    oversize: bool,
}

impl Stdin {
    /// Feed one byte; returns the completed command line on '\n'.
    pub fn feed(&mut self, byte: u8) -> Option<String> {
        if byte == b'\n' {
            return self.flush();
        }
        if byte == b'\r' {
            return None;
        }
        let continuation = byte & 0xC0 == 0x80;
        if !continuation {
            self.chars += 1;
        }
        if self.chars > COMMAND_LENGTH {
            self.oversize = true;
            return None;
        }
        if !self.oversize {
            self.line.push(byte);
        }
        None
    }

    /// The EOF flush (`Server.Console.cs:69-73`).
    pub fn eof(&mut self) -> Option<String> {
        self.flush()
    }

    fn flush(&mut self) -> Option<String> {
        if self.oversize {
            self.reset();
            return Some("?".to_owned());
        }
        if self.line.is_empty() {
            self.reset();
            return None;
        }
        let line = String::from_utf8_lossy(&self.line).into_owned();
        self.reset();
        Some(line)
    }

    fn reset(&mut self) {
        self.line.clear();
        self.chars = 0;
        self.oversize = false;
    }
}
