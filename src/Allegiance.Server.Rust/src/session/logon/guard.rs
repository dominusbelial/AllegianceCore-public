//! The credential-guess guard — `src/Allegiance.Server/CredentialGuessGuard.cs`
//! and the `credentialGuessLimits` section of `server.json`.
//!
//! Native classification: **C#-port policy, no native counterpart.** Native
//! answers a wrong game password immediately (`FedSrv/FedSrv.CPP:648-661`) and
//! compares the bearer GUIDs on arrival (`FedSrv.CPP:664`, `:5817`); there is
//! no throttle anywhere in `FedSrv/`. The guard is Domingo's R1/F7 decision
//! that every server bounds guessing; the pure counting rules are ported here
//! verbatim from C# (the C# file is the oracle).
//!
//! All time is an injected `now` in **seconds** (the C# `SimNow` seconds
//! domain), so every rule is testable without sleeping and the addresses'
//! windows/doubling are deterministic.

use std::collections::BTreeMap;

/// `CredentialGuessLimitsConfig` (`CredentialGuessLimitsConfig.cs:24-108`).
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Limits {
    /// Master switch; `false` restores the unthrottled native behaviour.
    pub enabled: bool,
    /// Bad credentials on ONE connection before it is retired (default 3).
    pub max_failures_per_connection: u32,
    /// Failures from one SOURCE ADDRESS inside `window_seconds` (default 5).
    pub failures_per_window: u32,
    /// The failure-counting window in seconds (default 60).
    pub window_seconds: f64,
    /// The first back-off in seconds (default 15); later ones double.
    pub base_lockout_seconds: f64,
    /// The back-off ceiling (default 300).
    pub max_lockout_seconds: f64,
    /// Hard cap on the per-address table (default 4096).
    pub max_tracked_addresses: usize,
}

impl Default for Limits {
    fn default() -> Self {
        Self {
            enabled: true,
            max_failures_per_connection: 3,
            failures_per_window: 5,
            window_seconds: 60.0,
            base_lockout_seconds: 15.0,
            max_lockout_seconds: 300.0,
            max_tracked_addresses: 4096,
        }
    }
}

impl Limits {
    /// `CredentialGuessLimitsConfig.Validate` (`:76-106`) — the three value
    /// families the C# rejects; the message is the C# text.
    pub fn validate(&self) -> Result<(), &'static str> {
        if !(1..=1000).contains(&self.max_failures_per_connection) {
            return Err(
                "credentialGuessLimits.maxFailuresPerConnection must be between 1 and 1000",
            );
        }
        if !(1..=100_000).contains(&self.failures_per_window) {
            return Err("credentialGuessLimits.failuresPerWindow must be between 1 and 100000");
        }
        if !self.window_seconds.is_finite() || !(1.0..=86_400.0).contains(&self.window_seconds) {
            return Err(
                "credentialGuessLimits.windowSeconds must be finite and between 1 and 86400",
            );
        }
        if !self.base_lockout_seconds.is_finite()
            || !(0.1..=86_400.0).contains(&self.base_lockout_seconds)
        {
            return Err(
                "credentialGuessLimits.baseLockoutSeconds must be finite and between 0.1 and 86400",
            );
        }
        if !self.max_lockout_seconds.is_finite()
            || self.max_lockout_seconds < self.base_lockout_seconds
            || self.max_lockout_seconds > 86_400.0
        {
            return Err(
                "credentialGuessLimits.maxLockoutSeconds must be finite, >= baseLockoutSeconds and <= 86400",
            );
        }
        if !(1..=10_000_000).contains(&self.max_tracked_addresses) {
            return Err("credentialGuessLimits.maxTrackedAddresses must be between 1 and 10000000");
        }
        Ok(())
    }
}

/// The outcome of one recorded failure (`CredentialFailure`).
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Failure {
    /// This connection reached `max_failures_per_connection`.
    pub close_connection: bool,
    /// This failure started a source-address back-off.
    pub locked_out: bool,
    /// The back-off length just started (0 when none).
    pub lockout_seconds: f64,
    /// The failure count inside the current window.
    pub address_failures: u32,
}

#[derive(Clone, Copy, Debug, Default)]
struct AddressState {
    window_start: f64,
    last_failure: f64,
    failures: u32,
    lockouts: u32,
    locked_until: f64,
    touch: u64,
}

/// `CredentialGuessGuard` (`CredentialGuessGuard.cs:110-227`), ported rule for
/// rule: per-connection counts, per-address windows, doubling back-off, the
/// bounded table (prune expired, then evict least-recently-touched) and the
/// two clearing rules (`RecordSuccess` clears the CONNECTION only;
/// `ForgetPeer` drops the connection dimension).
#[derive(Clone, Debug)]
pub struct Guard {
    limits: Limits,
    connection_failures: BTreeMap<u32, u32>,
    addresses: BTreeMap<String, AddressState>,
    touch: u64,
    evicted: u64,
}

impl Guard {
    pub fn new(limits: Limits) -> Self {
        Self {
            limits,
            connection_failures: BTreeMap::new(),
            addresses: BTreeMap::new(),
            touch: 0,
            evicted: 0,
        }
    }

    pub fn limits(&self) -> &Limits {
        &self.limits
    }

    /// Address entries currently held (bounded by `max_tracked_addresses`).
    pub fn tracked_addresses(&self) -> usize {
        self.addresses.len()
    }

    /// Entries dropped because the table was full.
    pub fn evicted_addresses(&self) -> u64 {
        self.evicted
    }

    /// `IsLockedOut` (`:120-126`).
    pub fn is_locked_out(&self, peer: u32, address: &str, now: f64) -> bool {
        if !self.limits.enabled {
            return false;
        }
        if self
            .connection_failures
            .get(&peer)
            .is_some_and(|failures| *failures >= self.limits.max_failures_per_connection)
        {
            return true;
        }
        self.addresses
            .get(address)
            .is_some_and(|state| now < state.locked_until)
    }

    /// `ConnectionExhausted` (`:128-131`).
    pub fn connection_exhausted(&self, peer: u32) -> bool {
        self.limits.enabled
            && self
                .connection_failures
                .get(&peer)
                .is_some_and(|failures| *failures >= self.limits.max_failures_per_connection)
    }

    /// `LockoutRemaining` (`:133-136`).
    pub fn lockout_remaining(&self, address: &str, now: f64) -> f64 {
        match self.addresses.get(address) {
            Some(state) if now < state.locked_until => state.locked_until - now,
            _ => 0.0,
        }
    }

    /// The per-connection failure count (0 when none) — the dump field.
    pub fn connection_failures(&self, peer: u32) -> u32 {
        self.connection_failures.get(&peer).copied().unwrap_or(0)
    }

    /// The address window snapshot (`failures`, `lockouts`, `locked_until`) —
    /// the dump fields. `None` when the address was never counted.
    pub fn address_state(&self, address: &str) -> Option<(u32, u32, f64)> {
        self.addresses
            .get(address)
            .map(|state| (state.failures, state.lockouts, state.locked_until))
    }

    /// `RecordFailure` (`:138-172`) — one FAILED credential comparison.
    pub fn record_failure(&mut self, peer: u32, address: &str, now: f64) -> Failure {
        if !self.limits.enabled {
            return Failure::default();
        }

        let connection_failures = self.connection_failures.get(&peer).copied().unwrap_or(0) + 1;
        self.connection_failures.insert(peer, connection_failures);
        let close_connection = connection_failures == self.limits.max_failures_per_connection;

        match self.addresses.get_mut(address) {
            None => {
                self.ensure_capacity(now);
                self.addresses.insert(
                    address.to_owned(),
                    AddressState {
                        window_start: now,
                        last_failure: now,
                        ..AddressState::default()
                    },
                );
            }
            Some(state) => {
                // A whole clean window since the last failure (and since any
                // back-off ended): the escalation restarts at the base duration.
                if now - state.last_failure.max(state.locked_until) >= self.limits.window_seconds {
                    state.lockouts = 0;
                }
            }
        }
        let state = self
            .addresses
            .get_mut(address)
            .expect("address just ensured");
        if now - state.window_start >= self.limits.window_seconds {
            state.window_start = now;
            state.failures = 0;
        }
        state.failures += 1;
        state.last_failure = now;
        self.touch += 1;
        state.touch = self.touch;

        let mut locked_out = false;
        let mut lockout_seconds = 0.0;
        let counted = state.failures;
        if state.failures >= self.limits.failures_per_window {
            state.lockouts += 1;
            lockout_seconds = (self.limits.base_lockout_seconds
                * 2f64.powi(state.lockouts as i32 - 1))
            .min(self.limits.max_lockout_seconds);
            state.locked_until = now + lockout_seconds;
            state.failures = 0;
            state.window_start = now;
            locked_out = true;
        }
        Failure {
            close_connection,
            locked_out,
            lockout_seconds,
            address_failures: counted,
        }
    }

    /// `RecordSuccess` (`:174-178`) — a CORRECT credential clears the
    /// connection's failures only; the address window is deliberately kept.
    pub fn record_success(&mut self, peer: u32) {
        if !self.limits.enabled {
            return;
        }
        self.connection_failures.remove(&peer);
    }

    /// `ForgetPeer` (`:180-181`) — drop the connection dimension on release.
    pub fn forget_peer(&mut self, peer: u32) {
        self.connection_failures.remove(&peer);
    }

    /// `EnsureCapacity` (`:183-201`): prune expired entries, then evict the
    /// least recently touched one while the table is full.
    fn ensure_capacity(&mut self, now: f64) {
        if self.addresses.len() < self.limits.max_tracked_addresses {
            return;
        }
        let expired: Vec<String> = self
            .addresses
            .iter()
            .filter(|(_, state)| {
                now >= state.locked_until && now - state.last_failure >= self.limits.window_seconds
            })
            .map(|(key, _)| key.clone())
            .collect();
        for key in expired {
            if self.addresses.remove(&key).is_some() {
                self.evicted += 1;
            }
        }
        while self.addresses.len() >= self.limits.max_tracked_addresses {
            let oldest = self
                .addresses
                .iter()
                .min_by_key(|(_, state)| state.touch)
                .map(|(key, _)| key.clone());
            match oldest {
                Some(key) if self.addresses.remove(&key).is_some() => self.evicted += 1,
                _ => break,
            }
        }
    }
}
