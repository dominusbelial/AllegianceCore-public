// The game-over gate (RS-H67): the single owned entry point that starts an
// update check, and the config gate in front of it.
//
// Source rules:
//   * `src/Allegiance.Server/Server.Update.cs:31-56` —
//     `ScheduleServerUpdateCheckAtGameOver` runs the check only when the
//     `updates` section is fully configured, from the game-over quiet point
//     (after `DeclareGameOver` has put every GAME_OVER packet on the wire and
//     rotated the finished mission), never from the simulation thread and never
//     mid-match;
//   * `Server.Update.cs:77-83` — `ServerUpdateGate.IsConfigured`: `enabled`,
//     a non-blank `feedUrl` and a non-blank `publicKeyPem`;
//   * `Server.Update.cs:44-49` — the one-line result log per status.
//
// Match end belongs to RS-H52 (not built yet): the follow-up is to call
// `GameOverGate::on_game_over` from RS-H52's finished-match handler, right
// after the GAME_OVER publication. Until then this file is the only place that
// performs a feed check, and a match in progress refuses to.
//
// Difference from C# (deliberate, brief item 3): C# schedules a check on *every*
// game over, so a release that is staged but not yet applied is downloaded
// again at the next game over. The port latches after a `Pending` stage and does
// not check again until the installed version changes (the apply happened at a
// restart) — the same on-disk result, one download instead of N.

use super::staging::{CheckStatus, FeedSource, StageOptions, UpdateCheckResult, check_and_stage};
use std::path::Path;

/// The `updates` section of the server configuration (`UpdatesConfig`).
#[derive(Clone, Debug, Default)]
pub struct UpdateSettings {
    /// Master switch — default off, exactly like the C# port.
    pub enabled: bool,
    /// The signed release feed root.
    pub feed_url: String,
    /// SubjectPublicKeyInfo PEM of the ECDSA P-256 feed signing key. This is
    /// the **update** trust root: distinct from the backend/identity trust, so a
    /// backend feed cannot stage an update for the identity of another.
    pub public_key_pem: String,
}

/// `ServerUpdateGate.IsConfigured`: the updater runs only when the section is
/// present, enabled, and names both the feed and the verification key.
pub fn is_configured(settings: &UpdateSettings) -> bool {
    settings.enabled
        && !settings.feed_url.trim().is_empty()
        && !settings.public_key_pem.trim().is_empty()
}

/// Why a game-over entry point did not run a check.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum GateSkip {
    /// The `updates` section is not (fully) configured.
    NotConfigured,
    /// A match is still flagged as running — never check mid-match.
    MatchInProgress,
    /// This exact release is already staged and not yet applied.
    AlreadyStaged,
}

/// The owned game-over entry point. One check per game over, and only at game
/// over.
#[derive(Clone, Debug, Default)]
pub struct GameOverGate {
    in_match: bool,
    staged_version: Option<String>,
    /// The installed version observed when the release was staged; the latch is
    /// released once the applier changed it.
    installed_at_stage: Option<String>,
}

impl GameOverGate {
    pub fn new() -> Self {
        Self::default()
    }

    /// A match started: the gate refuses to check until the match-end flag is
    /// cleared. RS-H52 owns the real match lifecycle; this is the flag its
    /// schedule sets.
    pub fn begin_match(&mut self) {
        self.in_match = true;
    }

    /// The match finished (RS-H52's `DeclareGameOver` teardown). A live match
    /// still refuses a game-over check; the finished-match handler clears this
    /// flag and then calls `on_game_over`.
    pub fn end_match(&mut self) {
        self.in_match = false;
    }

    /// True while no check may run.
    pub fn in_match(&self) -> bool {
        self.in_match
    }

    /// The brief's "match end belongs to RS-H52" seam: the synthetic game-over
    /// event. Returns the check result when one ran, or `None` (with the skip
    /// reason) when the gate refused.
    ///
    /// `settings` is the operator's `updates` section; the check itself is
    /// `check_and_stage` with the update trust key.
    pub fn on_game_over<S: FeedSource>(
        &mut self,
        settings: &UpdateSettings,
        feed: &mut S,
        app_root: &Path,
        log: &mut Vec<String>,
    ) -> Result<UpdateCheckResult, GateSkip> {
        if self.in_match {
            return Err(GateSkip::MatchInProgress);
        }
        if !is_configured(settings) {
            return Err(GateSkip::NotConfigured);
        }
        let installed = super::state::read_installed_version(app_root);
        if let Some(staged) = &self.staged_version {
            // The latch: the same staged release is not staged again, and once
            // the applier installed it there is nothing left to stage either.
            if installed.as_deref() != self.installed_at_stage.as_deref() {
                self.staged_version = None;
                self.installed_at_stage = None;
            } else {
                log.push(format!(
                    "[update] {staged} is already staged for the next restart; not checking again"
                ));
                return Err(GateSkip::AlreadyStaged);
            }
        }
        let options = StageOptions {
            public_key_pem: &settings.public_key_pem,
            app_root,
            installed_version: None,
        };
        let result = check_and_stage(feed, &options, log);
        // `Server.Update.cs:44-49`: one line per status.
        log.push(match result.status {
            CheckStatus::Pending => format!(
                "[update] staged {} for the next restart ({} changed file(s), {} bytes)",
                result.version_or_source, result.changed_files, result.bytes_downloaded
            ),
            CheckStatus::UpToDate => {
                format!(
                    "[update] feed {}: server is up to date",
                    result.version_or_source
                )
            }
            CheckStatus::Failed => {
                format!(
                    "[update] check failed: {}",
                    result.error.as_deref().unwrap_or("")
                )
            }
        });
        if result.status == CheckStatus::Pending {
            self.staged_version = Some(result.version_or_source.clone());
            self.installed_at_stage = installed;
        }
        Ok(result)
    }

    /// The release this gate staged and is waiting for the applier to install.
    pub fn staged_version(&self) -> Option<&str> {
        self.staged_version.as_deref()
    }
}
