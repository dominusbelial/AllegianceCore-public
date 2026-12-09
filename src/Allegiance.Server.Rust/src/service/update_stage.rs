//! Stage signed updates (RS-H67): the server half of the auto-update.
//!
//! Ports `src/Allegiance.Server/Server.Update.cs` (the game-over trigger and the
//! opt-in gate) and the staging half of `src/Allegiance.Update/UpdateClient.cs`
//! (`CheckAndStageAsync`: feed index, manifest signature, version gate, delta
//! download, size/hash checks, the staging tree and the pending marker), with the
//! feed contract of `UpdateManifest.cs` / `UpdateManifestBuilder.cs` and the
//! ECDSA P-256 signature of `UpdateSignature.cs`.
//!
//! Native/policy classification: the *shape* is native — fetch the official file
//! list, verify local files one by one, download only the differences, restart
//! (`clintlib/AutoDownload.cpp:225-282`, `:993+`; the server role was the
//! standalone `src/AutoUpdate/AutoUpdate.cpp:325-356`), and the trigger is the
//! lobbied `AUTO_UPDATE_INFO(253)` (`lobby/client.cpp:272-281`,
//! `lobby/messageslc.h:45-52`). The SHA-256 manifest, the ECDSA signature and the
//! HTTPS feed replace native's CRC-32 list over anonymous FTP with plaintext
//! credentials — an era constraint, not a rule to copy. The staged tree, the
//! pending marker (`autoupdate/pending.json`) and the `autoupdate/staging` layout
//! are the C# port's contract for RS-H68 (apply/recover), so they are reproduced
//! byte for byte.
//!
//! Boundaries:
//! * the update **trust key** is distinct from the backend/identity trust
//!   (`service::identity`) — `UpdateSettings.public_key_pem` is the feed key, and
//!   a backend trust root can never verify a feed;
//! * no HTTP, TLS, clock, thread or timer: fetching is the owned `FeedSource`
//!   trait with typed outcomes (not-found, offline, timeout, short read), and
//!   timeouts are injected outcomes, so the crate keeps its reviewed dependency
//!   set and the transport decision stays with Domingo (report §transport);
//! * applying and rolling back a staged update is RS-H68 and is not implemented
//!   here; the module only writes the state RS-H68 consumes;
//! * the match-end call site belongs to RS-H52: `trigger::GameOverGate::on_game_over`
//!   is the entry point it will call, and nothing else in the module checks.
pub mod dirfeed;
pub mod feed;
// RS-H67B — the production HTTPS feed (feature-gated; off by default).
#[cfg(feature = "update-https")]
pub mod https;
pub mod staging;
pub mod state;
pub mod trigger;

pub use dirfeed::{DirectoryFeed, FeedFaults};
pub use feed::{
    DEFAULT_TIMESTAMP, EXCLUDED_PREFIXES, FeedIndex, INDEX_FILE, INSTALLED_MANIFEST_FILE, Manifest,
    ManifestFile, PENDING_FILE, PendingUpdate, ReleaseVersion, STAGED_MANIFEST_FILE, STAGING_DIR,
    STATE_DIR,
};
pub use staging::{
    CheckStatus, FeedSource, Fetch, MAX_APPLY_ATTEMPTS, StageOptions, UpdateCheckResult,
    check_and_stage, installed_version, pending_marker, staged_manifest, verify_signature,
};
pub use trigger::{GameOverGate, GateSkip, UpdateSettings, is_configured};
