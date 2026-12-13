//! Freeze goal inputs at native synchronous callbacks, before another lethal
//! contact or secure can change the winning side or the result's scores.
//! Server.Combat.cs:1718-1749,3123-3170; FedSrv.CPP:11872-11881,13111-13158.
use super::*;
use crate::rules::{loss, matchplay};

#[derive(Clone)]
pub enum Trigger {
    Kill,
    Secure { flag: i16, pilot: String },
}
#[derive(Clone)]
pub struct Fact {
    pub trigger: Trigger,
    pub cookies: Vec<(u32, u8)>,
    scores: BTreeMap<u32, loss::Score>,
    secured: BTreeMap<u32, (i32, i32)>,
    losses: BTreeMap<i16, loss::SideCounters>,
    sides: Vec<(i16, crate::sim::treasure::SideCounters, i32)>,
}
impl Fact {
    pub fn apply(&self, game: &mut matchplay::Match) {
        for player in &mut game.players {
            if let Some(score) = self.scores.get(&player.connection) {
                player.score.apply_loss(*score);
            }
            if player.connected {
                let (flags, artifacts) = self
                    .secured
                    .get(&player.connection)
                    .copied()
                    .unwrap_or_default();
                player.score.flags = flags;
                player.score.artifacts = artifacts;
            }
        }
        for side in &mut game.sides {
            let loss = self.losses.get(&side.id).copied().unwrap_or_default();
            side.kills = loss.kills as i16;
            side.deaths = loss.deaths as i16;
            side.ejections = loss.ejections as i16;
            if let Some((_, counters, bases)) = self.sides.iter().find(|(id, _, _)| *id == side.id)
            {
                side.flags = counters.flags;
                side.artifacts = counters.artifacts;
                side.base_captures = *bases as i16;
            }
        }
    }
}
impl State {
    pub(super) fn record_victory(&mut self, trigger: Trigger) {
        let fact = Fact {
            trigger,
            cookies: self
                .host
                .as_ref()
                .map(|h| h.peers.iter().map(|p| (p.id, p.cookie)).collect())
                .unwrap_or_default(),
            scores: self
                .host
                .as_ref()
                .map(|h| h.scores.clone())
                .unwrap_or_default(),
            secured: self
                .host
                .as_ref()
                .map(|h| h.secured.clone())
                .unwrap_or_default(),
            losses: self
                .host
                .as_ref()
                .map(|h| h.sides.clone())
                .unwrap_or_default(),
            sides: self
                .sides
                .iter()
                .enumerate()
                .map(|(i, s)| (s.id, self.counters[i], self.base_captures[i]))
                .collect(),
        };
        self.victory_facts.push(fact);
    }
}
