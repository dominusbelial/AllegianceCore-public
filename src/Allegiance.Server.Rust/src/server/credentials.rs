//! C# Server.CredentialLimits.cs:81-145. The existing H34 guard is shared by
//! password/logon and admin credentials in the process, keyed by socket source.
//! Native FedSrv/FedSrv.CPP:648-664 has no address throttle (C# port policy).
use crate::service::directory::client::Transport;
use crate::transport::tcp_read::source_budget_key;
use crate::{
    service::admin::{Admin, Effects, Peer, World},
    session::logon::guard::{Guard, Limits},
};
use std::{collections::BTreeMap, net::IpAddr};

pub struct Credentials {
    pub guard: Guard,
    sources: BTreeMap<u32, String>,
}
impl Credentials {
    pub fn new(limits: Limits) -> Self {
        Self {
            guard: Guard::new(limits),
            sources: BTreeMap::new(),
        }
    }
    pub fn joined(&mut self, peer: u32, address: IpAddr) {
        self.sources
            .insert(peer, source_budget_key(address).to_string());
    }
    pub fn left(&mut self, peer: u32) {
        self.sources.remove(&peer);
        self.guard.forget_peer(peer);
    }
    pub fn address(&self, peer: u32) -> String {
        self.sources
            .get(&peer)
            .cloned()
            .unwrap_or_else(|| format!("peer:{peer}"))
    }
    pub fn blocked(&self, peer: u32, seconds: f64) -> bool {
        self.guard.is_locked_out(peer, &self.address(peer), seconds)
    }
    /// Gate BEFORE the H65 comparison. H65 exposes success/failure effects, so
    /// no new accessor or duplicate secret comparison is necessary.
    pub fn chat<T: Transport>(
        &mut self,
        admin: &mut Admin<T>,
        peer: &Peer,
        world: &World<'_>,
        message: &str,
        seconds: f64,
    ) -> (bool, Effects) {
        if self.blocked(peer.id, seconds) {
            return (true, Effects::default());
        }
        let (outcome, mut effects) = admin.chat(peer, world, message);
        for failed in &effects.guess_failures {
            let result = self
                .guard
                .record_failure(*failed, &self.address(*failed), seconds);
            if result.close_connection && !effects.closes.contains(failed) {
                effects.closes.push(*failed);
            }
        }
        for succeeded in &effects.guess_successes {
            self.guard.record_success(*succeeded);
        }
        (outcome.consumed, effects)
    }
}
