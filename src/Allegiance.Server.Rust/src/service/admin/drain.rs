//! The process lifecycle — port of the C# run/shutdown contract
//! (`Server.Lifecycle.cs` `RunAsync` + `Shutdown`, `Program.cs` `RunAsync`).
//!
//! `SIGINT`/`SIGTERM` cancel the tick loop (`.NET` registers
//! `PosixSignalRegistration` with `ctx.Cancel = true` so teardown runs,
//! `Server.Lifecycle.cs:2916-2936`); the loop then unwinds into `Shutdown`,
//! which tears down in reverse of boot — the heartbeat's best-effort
//! deregistration DELETE FIRST (so the listing is removed before the process
//! goes away), then the transport (joining its threads, closing every peer),
//! then the final `[shutdown] clean: {ticks} ticks, {overruns} overruns`
//! receipt, and `RunAsync` returns **0** (`Server.Lifecycle.cs:2861-2901,
//! 2936-2945`).
//!
//! RS-H65 port design: **stdin EOF also starts the drain.** In C# the stdin
//! reader merely returns on EOF ("EOF does not stop the server",
//! `Server.Console.cs:59`); the Rust process harness treats EOF as the
//! operator's stop signal because a dedicated process with no console left
//! has nothing to read. The drain itself — its order, its console text and
//! its exit code — is identical to the C# signal-triggered drain.
//!
//! The signal-driven drain is a C#-port design (the headless-boot commit
//! `181e020d`, "server: headless boot — core+map missions, 20Hz tick, logon
//! transport, signals"); the plane itself installs no handler — the real
//! process example owns the signal wiring, and the plane is driven purely by
//! injected events and an injected millisecond clock. The drain deadline
//! (`DRAIN_BUDGET_MS`, the bounded wait a clean shutdown may spend per step)
//! is likewise injected: nothing sleeps.

use super::Effects;
use crate::service::directory::client::{Client, Outcome};

/// What started the drain.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Trigger {
    /// `PosixSignal.SIGINT` (Ctrl-C).
    Sigint,
    /// `PosixSignal.SIGTERM` (`docker stop`, the compose drill).
    Sigterm,
    /// The stdin reader hit EOF (RS-H65 port design, see the module docs).
    StdinEof,
}

/// The bounded per-step drain budget the C# teardown gives the deregistration
/// wait (`LobbyHeartbeat.Dispose`: `DeleteAsync(path).Wait(5 s)`,
/// `LobbyHeartbeat.cs:474`).
pub const DRAIN_BUDGET_MS: i64 = 5_000;

/// The drain's exit code: `RunAsync` returns 0 after a clean shutdown
/// (`Server.Lifecycle.cs:2944`).
pub const EXIT_CODE: i32 = 0;

/// The ordered drain steps (`Server.Lifecycle.cs` `Shutdown`, reverse of
/// boot). `PeerCleanup` stands for the transport shutdown that joins the IO
/// threads and closes every peer connection.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Step {
    /// `_heartbeat?.Dispose()` — the deregistration DELETE (`DELETE
    /// /api/servers/{id}?token=...`, best effort, no retry).
    Deregister,
    /// `_host?.Transport?.Shutdown()` — close every peer connection.
    PeerCleanup,
    /// The final `[shutdown] clean:` receipt (`Server.Lifecycle.cs:2893`).
    Receipt,
}

/// The lifecycle state: which trigger fired, when, and whether the drain ran.
#[derive(Debug)]
pub struct Drain<T: crate::service::directory::client::Transport> {
    /// The heartbeat client the DELETE rides (attached by the orchestrator;
    /// `None` = no lobby configured, so `Deregister` is a no-op exactly like
    /// C#'s null heartbeat).
    pub client: Option<Client<T>>,
    trigger: Option<Trigger>,
    trigger_ms: Option<i64>,
    done: bool,
    /// The steps that actually ran, in order (driver observability).
    pub steps: Vec<Step>,
    /// The peers the transport shutdown closed (peer cleanup; the caller's
    /// transport closes the sockets — C# prints nothing per peer here).
    pub closed: Vec<u32>,
    /// The deregistration outcome (`None` = no client attached).
    pub deregister: Option<Outcome>,
    /// The directory client's log lines (the `[lobby] ...` texts).
    pub log: Vec<String>,
}

impl<T: crate::service::directory::client::Transport> Default for Drain<T> {
    fn default() -> Self {
        Self {
            client: None,
            trigger: None,
            trigger_ms: None,
            done: false,
            steps: Vec::new(),
            closed: Vec::new(),
            deregister: None,
            log: Vec::new(),
        }
    }
}

impl<T: crate::service::directory::client::Transport> Drain<T> {
    /// `RunAsync`'s cancellation: the first trigger wins (C# `cts.Cancel()`
    /// is idempotent and later signals change nothing); idempotent, like
    /// `Shutdown`'s `_shutdown` guard.
    pub fn request(&mut self, trigger: Trigger, now_ms: i64) -> bool {
        if self.trigger.is_some() || self.done {
            return false;
        }
        self.trigger = Some(trigger);
        self.trigger_ms = Some(now_ms);
        true
    }

    pub fn triggered(&self) -> bool {
        self.trigger.is_some()
    }

    pub fn trigger(&self) -> Option<Trigger> {
        self.trigger
    }

    /// The injected deadline every step measures against: trigger instant +
    /// the bounded budget. `None` before a trigger.
    pub fn deadline_ms(&self) -> Option<i64> {
        Some(self.trigger_ms? + DRAIN_BUDGET_MS)
    }

    /// Run the drain to completion (`Shutdown` + `return 0`). Every step runs
    /// in the C# order regardless of the deadline — the deadline is the
    /// injected bound a *caller* uses to decide it has waited too long for a
    /// step that runs off-plane (the real DELETE's own 5 s cap is the
    /// directory client's), and [`Drain::past_deadline`] lets the caller
    /// observe an overrun without sleeping.
    pub fn run(&mut self, peers: &[u32], ticks: u64, overruns: u64, out: &mut Effects) {
        if self.done {
            return;
        }
        self.done = true;
        self.trigger = Some(self.trigger.unwrap_or(Trigger::Sigterm));

        // 1. Heartbeat teardown first (reverse of boot): the deregistration
        //    DELETE fires before the process tears down.
        self.steps.push(Step::Deregister);
        if let Some(client) = self.client.as_mut() {
            let outcome = client.shutdown();
            self.log.extend(client.log.iter().cloned());
            self.deregister = Some(outcome);
        }

        // 2. Transport shutdown: peer cleanup. The caller's transport closes
        //    the sockets; the plane records which peers it must close
        //    (C# prints nothing per peer here — `Server.Lifecycle.cs:2881`).
        self.steps.push(Step::PeerCleanup);
        self.closed.extend_from_slice(peers);

        // 3. The final receipt (`Server.Lifecycle.cs:2893`).
        self.steps.push(Step::Receipt);
        out.console.push(format!(
            "[shutdown] clean: {ticks} ticks, {overruns} overruns"
        ));
    }

    /// Whether the injected clock has passed the drain deadline.
    pub fn past_deadline(&self, now_ms: i64) -> bool {
        self.deadline_ms().is_some_and(|deadline| now_ms > deadline)
    }
}
