//! RS-H65 — the admin and process plane.
//!
//! The Rust port of the unchanged C# server's admin surface:
//! `Server.Console.cs` (the stdin/embedding console: `help`, `players`,
//! `status`, `boot`, `say`, `whisper`, `chat`, `alerts`, `skills` and
//! `override-tech`, the bounded command queue, the chat-history ring, the
//! secret redaction and control stripping), `Server.AdminCheats.cs` (the P554
//! `DoCheatCode` hook — native `FedSrv/FedSrv.CPP:2814`, privilege gate
//! `FedSrv.CPP:664` `CanCheat`/`UTL::PrivilegedUser`, the P602 shared secret,
//! the P1022 wrong-bearer guess counting and the `relocate`/`timescale`/`egress`
//! tokens), `Server.Spectate.cs` (the P612 admin spectator free camera),
//! `Server.Skills.cs` (the console skills-telemetry request latch) and the
//! process lifecycle of `Server.Lifecycle.cs` `RunAsync`/`Shutdown`
//! (`SIGINT`/`SIGTERM` and — an RS-H65 port design — stdin EOF start an
//! orderly drain: the directory deregistration DELETE first, then peer
//! cleanup, then the final `[shutdown] clean:` receipt, exit code 0).
//!
//! Pure state plus an injected millisecond clock; nothing sleeps and nothing
//! spawns. The plane owns no sockets: outbound wire frames are returned as raw
//! bytes ([`frame::pack_into`], byte-identical to `FedPacket.Pack`) and the
//! drain's DELETE rides the existing `service::directory::client` over
//! `service::http_client`. The world it reads is caller-supplied fact views
//! ([`Peer`], [`Mission`]); every rule cites the C# oracle line in its docs and
//! is classified in `docs/parity/rs-h65-admin.csv`.
//!
//! Submodules: [`console`] (stdin console), [`cheats`] (admin-cheat chat),
//! [`spectate`] (admin spectator), [`skills`] (telemetry latch), [`drain`]
//! (process lifecycle).

pub mod cheats;
pub mod console;
pub mod drain;
pub mod skills;
pub mod spectate;

use crate::service::directory::client::{Client, Transport};

/// The cheat gate's per-line outcome (re-exported for the drivers).
pub use crate::service::admin::cheats::CheatOutcome;

/// `ChatTarget` values this plane emits (native `Igc/igc.h:2729-2739`, C#
/// `Sim/IgcEnums.cs:12-30`).
pub const CHAT_EVERYONE: i32 = 0;
pub const CHAT_ADMIN: i32 = 2;
pub const CHAT_INDIVIDUAL: i32 = 6;
pub const CHAT_INDIVIDUAL_NOFILTER: i32 = 7;

/// `QuitSideReason.AdminBooted` (`Wire/QuitSideReason.cs:20`).
pub const QSR_ADMIN_BOOTED: i32 = 2;

/// `c_cidNone` (`igc.h:897`).
pub const CID_NONE: i8 = -1;

/// `TechBitOverrides.MaxSides` (`Model/TechBitOverrides.cs:7`,
/// `igc.h:507` `c_cSidesMax`).
pub const TECH_MAX_SIDES: usize = 6;
/// `TechBitOverrides.MaxBits = TechTreeBitMask.ByteCount * 8`
/// (`Model/TechBitOverrides.cs:8`, `TechTreeBitMask.cs:38` → 50 × 8).
pub const TECH_MAX_BITS: usize = 400;

/// The static lobby block for the drain's deregistration (`LobbyConfig`).
pub use crate::service::directory::client::Settings as DirectorySettings;

/// One connection the plane can see (`_peerShips` / `_pendingSideSelect`
/// facts: the roster the console prints, the cheat/spectate authorization
/// reads and the drain's peer cleanup closes).
#[derive(Clone, Debug, Default)]
pub struct Peer {
    /// Connection id (`ConnectionId.Value`).
    pub id: u32,
    /// The character name (`_peerNames`); empty for a pending side-select
    /// peer that has not logged on yet (its name comes from the request).
    pub name: String,
    /// The seated ship's id, or the pending request's `ShipId`.
    pub ship_id: i16,
    /// `Ship.SideId`; negative = team lobby.
    pub side_id: i16,
    /// The side's display name (`Sides.FirstOrDefault(s => s.Id == SideId)`);
    /// "lobby" when the peer has no side.
    pub side_name: String,
    /// `Ship.StationId`.
    pub station_id: Option<i16>,
    /// `Ship.ParentShip is not null` (aboard another ship).
    pub aboard: bool,
    /// `Ship.Dead`.
    pub dead: bool,
    /// Index into [`World::missions`]; `None` = the peer has no mission.
    pub mission: Option<usize>,
    /// The seated ship's sector id; `None` = lobby/unplaced.
    pub sector_id: Option<i16>,
    /// The ship's sector display name.
    pub sector_name: String,
    /// `true` for a `_pendingSideSelect` peer (name = the request's
    /// character name, `team='lobby'`, `state=side-select`).
    pub pending: bool,
    /// The transport reports the peer as loopback (`IsPeerLoopback`, P655).
    pub loopback: bool,
    /// The P655 test-harness grant for this connection (`HarnessGrantFor`).
    pub harness: bool,
}

/// One mission the plane can see (`_missions` facts).
#[derive(Clone, Debug, Default)]
pub struct Mission {
    /// `GameSettings(mission).Name`.
    pub name: String,
    /// `mission.Stage` rendered as the C# enum name (`NotStarted`, ...).
    pub stage: String,
    /// The side slots for `override-tech` and the players roster.
    pub sides: Vec<Side>,
    /// The sector slots (`relocate` destinations and the spectator gate).
    pub sectors: Vec<Sector>,
    /// `mission.Stage == MissionStage.NotStarted` (`override-tech` gate,
    /// `Model/Mission.TechOverrides.cs:11`).
    pub not_started: bool,
}

/// A side slot.
#[derive(Clone, Debug, Default)]
pub struct Side {
    pub id: i16,
    pub name: String,
}

/// A sector slot.
#[derive(Clone, Debug, Default)]
pub struct Sector {
    pub id: i16,
    pub name: String,
}

/// The cumulative counters the `status` command reads without draining
/// profiler windows (`FedSrv/counters.h:4-36`, `Server.Console.cs:196-203`).
#[derive(Clone, Debug, Default)]
pub struct Counters {
    pub packets_out: u64,
    pub bytes_out: u64,
    pub timeouts: u64,
}

/// The read-only world view every plane step is given.
#[derive(Clone, Debug, Default)]
pub struct World<'a> {
    pub peers: &'a [Peer],
    pub missions: &'a [Mission],
    /// `Server.LocalTraining` (the spectator broadcast gate,
    /// `Server.Spectate.cs:74-83`).
    pub local_training: bool,
}

impl<'a> World<'a> {
    /// `_peerShips` lookup by connection id.
    pub fn peer(&self, id: u32) -> Option<&'a Peer> {
        self.peers.iter().find(|p| p.id == id && !p.pending)
    }
    /// The peer whose seated (or pending-request) ship id is `ship_id`,
    /// `_peerShips` first then `_pendingSideSelect` (`Server.Console.cs:184-189`).
    pub fn peer_by_ship(&self, ship_id: i16) -> Option<&'a Peer> {
        self.peers
            .iter()
            .find(|p| !p.pending && p.ship_id == ship_id)
            .or_else(|| {
                self.peers
                    .iter()
                    .find(|p| p.pending && p.ship_id == ship_id)
            })
    }
    /// A side's display name for a ship (`side?.Name ?? "lobby"`).
    pub fn side_name<'b>(&self, peer: &'b Peer) -> &'b str {
        if peer.side_id < 0 {
            return "lobby";
        }
        peer.side_name.as_str()
    }
    /// A sector by id, only inside the given mission
    /// (`Server.Spectate.cs:66-67`).
    pub fn sector(&self, mission: usize, id: i16) -> Option<&'a Sector> {
        self.missions
            .get(mission)
            .and_then(|m| m.sectors.iter().find(|s| s.id == id))
    }
}

/// One outbound wire frame (`SendPeer`), raw bytes exactly as `FedPacket.Pack`
/// produces them (message bytes plus the trailing little-endian CRC).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Frame {
    pub peer: u32,
    pub bytes: Vec<u8>,
}

/// Pack one message into a [`Frame`] the way the C# send path does.
pub fn pack_frame(peer: u32, message: &[u8]) -> Frame {
    let mut out = vec![0u8; crate::wire::frame::packed_len(&[message]).expect("length fits")];
    let used = crate::wire::frame::pack_into(&[message], &mut out).expect("sized buffer");
    out.truncate(used);
    Frame { peer, bytes: out }
}

/// The effects one plane step produced, in the order the C# code performs
/// them. The caller (the real process harness or the oracle driver) applies
/// them: printing the console lines, sending the frames, closing peers and
/// carrying out the boot/relocate/timescale effects.
#[derive(Clone, Debug, Default)]
pub struct Effects {
    /// Console lines, in order (`Console.WriteLine`).
    pub console: Vec<String>,
    /// Outbound wire frames, in send order.
    pub frames: Vec<Frame>,
    /// `BootAdminPlayer` effects: the peer was told to quit
    /// (`QuitMission(AdminBooted)`, already in `frames`) and the session
    /// plane must release it (the departure side effects — `SHIP_DELETE`,
    /// side recompute — belong to the RS-H53/54 session planes and are
    /// recorded here, not replayed).
    pub booted: Vec<u32>,
    /// `relocate` successes to apply to the world: (ship id, mission, sector
    /// id, x, y, z, facing) — the C# `RelocateShipToSector` move plus the
    /// `ShipWarped` → `SET_CLUSTER` notification the caller's transport sends.
    pub relocations: Vec<Relocation>,
    /// Ships whose dock the `relocate` cheat cleared (`StationId = null`,
    /// `StateM = 0`, `LastLaunchTime = now` — `Server.AdminCheats.cs:330-335`).
    pub dock_cleared: Vec<i16>,
    /// The `timescale` cheat's clamped scale, when one was applied.
    pub timescale: Option<f32>,
    /// A wrong bearer was counted for this peer (`route` = "admin-secret-chat").
    pub guess_failures: Vec<u32>,
    /// A correct bearer cleared this peer's failure count (P1022).
    pub guess_successes: Vec<u32>,
    /// The connection the guess guard closes at the failure cap
    /// (`RecordCredentialGuessFailure` → `ClosePeerAfterFlush`).
    pub closes: Vec<u32>,
    /// The console `skills` request was consumed by this step
    /// (`PrintRequestedSkills` runs on the next simulation pass; the
    /// skill rows themselves are RS-H66 telemetry and are not this
    /// plane's to write).
    pub skills_requested: bool,
}

/// A successful `relocate` to apply (`Server.AdminCheats.cs:337-360`).
#[derive(Clone, Debug, PartialEq)]
pub struct Relocation {
    pub ship_id: i16,
    pub mission: usize,
    pub sector_id: i16,
    pub x: f32,
    pub y: f32,
    pub z: f32,
    /// The facing given on the line, or `None` = keep the ship's current
    /// forward.
    pub facing: Option<(f32, f32, f32)>,
}

/// The admin-cheat option shape (`ServerConfig.cs:741-780`,
/// `liveSettings.adminCheats`).
#[derive(Clone, Debug, Default)]
pub struct AdminCheatsConfig {
    pub enabled: bool,
    pub allow_names: Vec<String>,
    pub secret: Option<String>,
}

/// The console/embedding secret sources (`Server.Console.cs:37-46`:
/// configured moderator accounts, the admin cheat secret, the test-harness
/// secret and the bot secret — never `LOGONREQ` or identity tickets — each
/// also in its control-stripped form, deduplicated, longest first).
#[derive(Clone, Debug, Default)]
pub struct SecretSources {
    pub moderator_accounts: Vec<String>,
    pub admin_secret: Option<String>,
    pub harness_secret: Option<String>,
    pub bot_secret: Option<String>,
}

/// The whole admin plane: the console, the cheat gate, the spectator
/// override, the skills latch and the process drain, over one injected clock.
#[derive(Debug)]
pub struct Admin<T: Transport> {
    pub console: console::Console,
    pub cheats: cheats::Cheats,
    pub spectate: spectate::Spectate,
    pub skills: skills::Skills,
    pub drain: drain::Drain<T>,
    /// The per-mission skill rows `PrintRequestedSkills` writes
    /// (`Mission.Skills` facts; RS-H66 owns the counters themselves).
    skill_rows: Vec<skills::MissionSkills>,
}

impl<T: Transport> Admin<T> {
    /// `Server.InitializeConsole` + the plane construction. `now_ms` is the
    /// boot instant the console uptime is measured from (`_consoleStarted`).
    pub fn new(
        now_ms: i64,
        secrets: SecretSources,
        cheats: AdminCheatsConfig,
        guess_limits: cheats::GuessLimits,
    ) -> Self {
        Self {
            console: console::Console::new(now_ms, secrets),
            cheats: cheats::Cheats::new(cheats, guess_limits),
            spectate: spectate::Spectate::default(),
            skills: skills::Skills::default(),
            drain: drain::Drain::default(),
            skill_rows: Vec::new(),
        }
    }

    /// The mission skill rows the emission writes (caller-supplied facts).
    pub fn set_skill_rows(&mut self, rows: Vec<skills::MissionSkills>) {
        self.skill_rows = rows;
    }

    /// `PrintRequestedSkills` (`Server.Broadcast.cs:104` runs it on the next
    /// simulation pass): the console lines this pass emits, empty when no
    /// request is latched.
    pub fn skills_print(&mut self) -> Vec<String> {
        let mut lines = Vec::new();
        if !self.skills.take() {
            return lines;
        }
        for rows in &self.skill_rows {
            rows.write_lines(&mut lines);
        }
        lines
    }

    /// Attach the drain's directory client (the existing heartbeat client;
    /// its `shutdown()` is the deregistration DELETE the drain's first step).
    pub fn set_directory(&mut self, client: Client<T>) {
        self.drain.client = Some(client);
    }

    /// One simulation-pass console drain (`ProcessConsoleCommands` + the
    /// skills latch hand-off: the console `skills` command requests, the next
    /// pass emits — `Server.Broadcast.cs:103-104`).
    pub fn process(&mut self, world: &World<'_>, status: &console::Status, now_ms: i64) -> Effects {
        let mut effects = Effects::default();
        self.console.process(world, status, now_ms, &mut effects);
        if effects.skills_requested {
            self.skills.request();
            effects.skills_requested = false;
        }
        effects
    }

    /// The skills emission the caller must perform this pass
    /// (`PrintRequestedSkills`; replaced by [`Admin::skills_print`]).
    pub fn skills_pass(&mut self) -> bool {
        self.skills.take()
    }

    /// One inbound chat line at the admin-cheat gate
    /// (`Server.Dispatch.cs:631-640` runs it before the lobby/ballot commands
    /// and the relay). A `false` `CheatOutcome::consumed` means ordinary chat:
    /// the caller falls through to the RS-H55 relay. The individual replies,
    /// the guess counters, the relocate/timescale/egress effects and their
    /// console lines are collected into the returned [`Effects`].
    pub fn chat(
        &mut self,
        peer: &Peer,
        world: &World<'_>,
        message: &str,
    ) -> (CheatOutcome, Effects) {
        let mut effects = Effects::default();
        let outcome = self.cheats.handle(peer, world, message);
        cheats::apply_replies(&outcome, peer, &mut effects);
        if let Some(req) = &outcome.relocate {
            effects.relocations.push(Relocation {
                ship_id: req.target_ship,
                mission: world
                    .peer_by_ship(req.target_ship)
                    .and_then(|p| p.mission)
                    .expect("relocate resolved a seated target"),
                sector_id: req.sector_id,
                x: req.x,
                y: req.y,
                z: req.z,
                facing: req.facing,
            });
        }
        if let Some(ship) = outcome.dock_cleared {
            effects.dock_cleared.push(ship);
        }
        if let Some(scale) = outcome.timescale {
            // `SetTimeScale` (`Server.Timescale.cs:276-291`): the console
            // line (the P618 controller's MANUAL OVERRIDE variant when the
            // auto controller is active); the TimescaleUpdate(991) broadcast
            // to every peer belongs to the caller's transport and is recorded
            // as the effect value.
            effects.timescale = Some(scale as f32);
            effects.console.push(if self.cheats.time_dilation_controller() {
                format!("[timescale] MANUAL OVERRIDE -> sim.timeScale = {scale} (auto time dilation suspended)")
            } else {
                format!("[timescale] sim.timeScale -> {scale}")
            });
        }
        if outcome.egress {
            effects.console.push(cheats::EGRESS_NO_WINDOW.to_owned());
        }
        (outcome, effects)
    }

    /// The admin-cheat option (for the spectator eligibility check).
    pub fn cheats_config(&self) -> &AdminCheatsConfig {
        self.cheats.config()
    }

    /// One `FM_C_VIEW_CLUSTER(104)` at the dispatch gate
    /// (`Server.Dispatch.cs:2029-2055`), with the P655 spectator eligibility
    /// (`Server.Spectate.cs:52-55`).
    pub fn view_cluster(
        &mut self,
        from: u32,
        sector_id: i16,
        world: &World<'_>,
    ) -> spectate::ViewCluster {
        let peer = world.peer(from);
        let is_spectator = peer.is_some_and(|p| {
            self.spectate.is_spectator_admin(
                Some(self.cheats_config()),
                p,
                self.cheats.is_authenticated(p.id),
            )
        });
        self.spectate
            .view_cluster(from, sector_id, world, peer, is_spectator)
    }
}
