//! The PING echo path and its reply throttle —
//! `Server.Dispatch.cs:68-104` and `ServerHost.cs:237-268`.
//!
//! Native: `FM_CS_PING` is stamped with the server time and forwarded to the
//! sender's own connection (`FedSrv/FedSrv.CPP:4897-4911`); the native client
//! pings at most once per ~6 s (`clintlib/clintlib.cpp:2052-2085`
//! `CheckServerLag`, `maxLagCheck = 6.0f`). The reply throttle itself (1 s
//! minimum interval, exceeding pings DROPPED and counted) is **C#-port policy**
//! (P645), never a parity claim.
//!
//! The C# host reads `DateTime.UtcNow.Ticks` (not injectable); this port takes
//! the clock as a millisecond `now`, so the throttle edges are exact and the
//! ping path can be proven allocation-free (the only state touched is one
//! `BTreeMap` entry and two counters).

use std::collections::BTreeMap;

/// The steady-state ping reply throttle. `min_interval_ms` mirrors
/// `ServerHost.MinPingReplyIntervalMs` (default 1000 ms).
#[derive(Clone, Debug)]
pub struct PingThrottle {
    min_interval_ms: i64,
    last_reply_ms: BTreeMap<u32, i64>,
    answered: u64,
    throttled: u64,
}

impl PingThrottle {
    pub fn new(min_interval_ms: i64) -> Self {
        Self {
            min_interval_ms,
            last_reply_ms: BTreeMap::new(),
            answered: 0,
            throttled: 0,
        }
    }

    pub fn min_interval_ms(&self) -> i64 {
        self.min_interval_ms
    }

    /// `ServerHost.ShouldAnswerPing` (`:252-263`) with the injected clock:
    /// true = answer and restamp; false = drop and count without answering.
    pub fn should_answer(&mut self, peer: u32, now_ms: i64) -> bool {
        match self.last_reply_ms.get_mut(&peer) {
            Some(last) if now_ms - *last >= self.min_interval_ms => {
                *last = now_ms;
                self.answered += 1;
                true
            }
            Some(_) => {
                self.throttled += 1;
                false
            }
            None => {
                self.last_reply_ms.insert(peer, now_ms);
                self.answered += 1;
                true
            }
        }
    }

    /// The next time this peer's ping may be answered (`last + interval`), or
    /// `None` when it has never pinged. This is the ping-path deadline the
    /// admission dump reports.
    pub fn next_reply_ms(&self, peer: u32) -> Option<i64> {
        self.last_reply_ms
            .get(&peer)
            .map(|last| last + self.min_interval_ms)
    }

    pub fn answered(&self) -> u64 {
        self.answered
    }

    pub fn throttled(&self) -> u64 {
        self.throttled
    }

    /// Drop the peer dimension with the connection (`ReleasePeer` retires the
    /// per-peer trackers; the host's own dictionary is not bounded by that in
    /// C#, which this port deliberately does bound).
    pub fn forget_peer(&mut self, peer: u32) {
        self.last_reply_ms.remove(&peer);
    }
}
