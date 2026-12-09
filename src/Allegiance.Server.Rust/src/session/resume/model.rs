//! Data model of the resume plane: seats, ships, leases and the injected clock.
//!
//! Every structure mirrors a C# field one-for-one so the differential can dump
//! the same canonical rows from both arms:
//!
//! * [`Ship`] is the C# `Ship` + the parts of `LiveShip`
//!   (`Server.Lifecycle.cs:44-52`) the grace path reads: `Ship.Id`, `SideId`,
//!   `Sector`, `StationId`, `Controls`, `StateM`, the resume token, the wallet.
//! * [`Peer`] is one `_peerShips` entry plus the connection-scoped facts
//!   (`_peerNames`, `_playerReady`, `_peerIdentities`, `_preLogonSinceMs`).
//! * [`Lease`] is one `_parkedShips` value (`ParkedPeer`,
//!   `Server.ReconnectGrace.cs:69-77`) keyed by `(cookie, NAME.UPPER)`.
//! * [`Caches`] is the C# per-ship latch catalog (`_teammateExportSent`,
//!   `_playerInfoSent`, `_shipDetected`, `_teammateLoadoutCache`,
//!   `_crossSideShipStatusSeen`) that a park retains, a resume keeps and a
//!   retirement/rotation sweep frees.

use crate::rules::rotation::Latches;

/// Team-lobby side sentinel (`SIDE_TEAMLOBBY`, `Igc/igc.h:514`).
pub const SIDE_TEAM_LOBBY: i16 = -2;
/// Native `NA` sentinel (`Igc/igc.h:516` era).
pub const NA: i16 = -1;

/// Injected configuration (the C# `reconnect.enabled` / `reconnect.graceSeconds`).
#[derive(Clone, Debug, PartialEq)]
pub struct Config {
    pub grace_enabled: bool,
    pub grace_seconds: f64,
    /// Character-name prefix of the automated harness (`HarnessPrefix`, the C#
    /// `CompleteLogon` `SetPeerHuman` gate).
    pub harness_prefix: String,
}

impl Default for Config {
    fn default() -> Self {
        Self {
            grace_enabled: false,
            grace_seconds: 30.0,
            harness_prefix: "Bot ".to_owned(),
        }
    }
}

impl Config {
    /// `ReconnectConfig.Validate` — a negative or non-finite window is a boot
    /// error in C#; the fixture always carries a valid one.
    pub fn grace_ms(&self) -> i64 {
        (self.grace_seconds * 1000.0).round() as i64
    }
}

/// One mission of the session. `epoch` is the port's explicit generation
/// counter: the C# rotation replaces the world object
/// (`Server.Lobby.cs:765-800`, RS-H52B) and a lease minted against the previous
/// generation must never resume into the new one. The C# equivalent guard is
/// `_missions.Contains(parked.Live.Ship.Mission)` plus the
/// `ReferenceEquals(ResolveJoinMission(cookie), parked.Live.Ship.Mission)`
/// check (`Server.ReconnectGrace.cs:225-228`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Mission {
    pub cookie: u32,
    pub epoch: u32,
    pub stage: i32,
    pub owner_side: Option<i16>,
}

/// One side bucket of the mission (`Side.Id`, `LeaderShipId`, `AutoAccept`,
/// `Active`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Side {
    pub id: i16,
    pub leader: Option<i16>,
    pub auto_accept: bool,
    pub active: bool,
}

/// The verified account a lease carries (P808a `_peerIdentities`: `JoinIdentity.Sub`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Account {
    pub account: String,
}

/// One world ship. Parked ships stay in this table (they are still in their
/// sector, simply no longer in `_peerShips`); a retirement removes them.
#[derive(Clone, Debug, PartialEq)]
pub struct Ship {
    pub id: i16,
    pub cookie: u32,
    pub epoch: u32,
    pub name: String,
    pub side: Option<i16>,
    pub sector: Option<i16>,
    pub station: Option<i16>,
    pub hull: i16,
    pub token: u32,
    pub ready: bool,
    pub account: Option<Account>,
    /// `Controls == ControlData.Neutral` (the park's coast decision).
    pub controls_neutral: bool,
    pub state_m: u16,
    pub flag: Option<i16>,
    pub last_side: Option<i16>,
    pub parent: Option<i16>,
    pub children: Vec<i16>,
    pub turret: bool,
    pub donate_to: Option<i16>,
    pub wallet: i64,
    /// `ShipFullValue` at the departure (driver-provided, C#-asserted).
    pub value: i64,
    pub alive: bool,
}

impl Ship {
    pub fn new(seat: &Seat, cookie: u32, epoch: u32) -> Self {
        Self {
            id: seat.ship,
            cookie,
            epoch,
            name: seat.name.clone(),
            side: Some(seat.side),
            sector: Some(seat.sector),
            station: seat.station,
            hull: seat.hull,
            token: seat.token,
            ready: seat.ready,
            account: seat.account.clone(),
            controls_neutral: seat.controls_neutral,
            state_m: 0,
            flag: None,
            last_side: Some(seat.side),
            parent: None,
            children: Vec::new(),
            turret: false,
            donate_to: None,
            wallet: seat.wallet,
            value: seat.value,
            alive: true,
        }
    }
}

/// The input a seat operation carries (the join plane's seat facts).
#[derive(Clone, Debug, PartialEq)]
pub struct Seat {
    pub peer: u32,
    pub ship: i16,
    pub name: String,
    pub side: i16,
    pub sector: i16,
    pub station: Option<i16>,
    pub hull: i16,
    pub token: u32,
    pub ready: bool,
    pub account: Option<Account>,
    pub wallet: i64,
    pub value: i64,
    pub controls_neutral: bool,
}

/// One live peer (a `_peerShips` entry and the connection-scoped facts).
#[derive(Clone, Debug, PartialEq)]
pub struct Peer {
    pub conn: u32,
    pub ship: i16,
    pub name: String,
    pub ready: bool,
    pub account: Option<Account>,
    /// `_preLogonSinceMs` entry (`None` = no pre-logon deadline pending).
    pub pre_logon_ms: Option<i64>,
    /// The transport's authenticated session state (`MarkPeerAuthenticated`).
    pub authenticated: bool,
}

/// One parked seat (`ParkedPeer`, `Server.ReconnectGrace.cs:69-77`).
#[derive(Clone, Debug, PartialEq)]
pub struct Lease {
    pub cookie: u32,
    pub epoch: u32,
    pub name: String,
    pub key: String,
    pub ship: i16,
    pub token: u32,
    pub expires_ms: i64,
    pub reason: i32,
    pub ready: bool,
    pub conn: u32,
    pub account: Option<Account>,
}

/// The per-ship latch catalog, reused verbatim from RS-H52B's retirement rule
/// (`rules::rotation::Latches`) so the grace sweep and the rotation sweep are
/// the same data, not two parallel copies.
pub type Caches = Latches;

/// The uppercase park key (`ParkedKey`, `Server.ReconnectGrace.cs:59`).
pub fn park_key(name: &str) -> String {
    name.to_uppercase()
}
