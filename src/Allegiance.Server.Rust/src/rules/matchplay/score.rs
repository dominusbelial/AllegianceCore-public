//! Native score finalization: Igc/common.cpp:2667-2695;
//! FedSrv/fsmission.cpp:3144-3158,3178-3402. C# PlayerScore.cs:522-723 and
//! Server.Lobby.cs:1353-1454 supply the exact f32 expression/iteration order.
use super::Match;

#[derive(Clone, Copy, Debug, Default)]
pub struct Score {
    pub kills: i32,
    pub deaths: i32,
    pub ejections: i32,
    pub rescues: i32,
    pub assists: i32,
    pub miner_kills: f32,
    pub builder_kills: f32,
    pub layer_kills: f32,
    pub carrier_kills: f32,
    pub player_kills: f32,
    pub base_kills: f32,
    pub base_captures: f32,
    pub warps: i32,
    pub asteroids: i32,
    pub techs: i32,
    pub high_value: i32,
    pub artifacts: i32,
    pub flags: i32,
    pub repair: f32,
    pub time_played: f32,
    pub rank_ratio: f32,
    pub win: bool,
    pub value: f32,
    pub time_commanded: f32,
    pub commanding: bool,
    pub command_start: f64,
    pub command_credit: bool,
    pub command_win: bool,
    pub command_lose: bool,
}
impl Score {
    /// Read H51's current counters at the same synchronous boundary as C#;
    /// goal/discovery/repair fields are supplied by their respective owners.
    pub fn apply_loss(&mut self, loss: super::super::loss::Score) {
        self.kills = loss.kills;
        self.deaths = loss.deaths;
        self.ejections = loss.ejections;
        self.rescues = loss.rescues;
        self.assists = loss.assists;
        self.miner_kills = loss.miner_kills;
        self.builder_kills = loss.builder_kills;
        self.layer_kills = loss.layer_kills;
        self.carrier_kills = loss.carrier_kills;
        self.player_kills = loss.player_kills;
        self.base_kills = loss.base_kills;
        self.base_captures = loss.base_captures;
    }
    pub fn calculate(&mut self, fc: &[f32]) {
        if self.time_played == 0.0 {
            return;
        }
        let k = self.time_played / (15.0 * 60.0);
        // Keep C# left-association and every multiply/divide at f32. No FMA.
        self.value = self.warps as f32 * fc[15]
            + self.asteroids as f32 * fc[16]
            + self.techs as f32 * fc[17]
            + (self.miner_kills * k) * fc[18] / (self.miner_kills + k)
            + (self.builder_kills * k) * fc[19] / (self.builder_kills + k)
            + (self.layer_kills * k) * fc[20] / (self.layer_kills + k)
            + (self.carrier_kills * k) * fc[21] / (self.carrier_kills + k)
            + self.player_kills * fc[22]
            + (self.base_kills * k) * fc[23] / (self.base_kills + k)
            + (self.base_captures * k) * fc[24] / (self.base_captures + k)
            + self.rescues as f32 * fc[27]
            + self.artifacts as f32 * fc[26]
            + self.flags as f32 * fc[25]
            + self.high_value.min(5).wrapping_mul(4) as f32
            + self.repair * 5.0;
        if self.win {
            self.value *= 2.0;
        }
        self.value *= self.rank_ratio;
    }
}

#[derive(Clone, Debug)]
pub struct Player {
    pub connection: u32,
    pub name: String,
    pub side: Option<i16>,
    pub rank: i16,
    pub connected: bool,
    pub in_scope: bool,
    pub connect_time: f64,
    pub ship_repair: f32,
    /// In-memory career standing BEFORE this match. H64 persists results.
    pub career: f32,
    pub career_after: f32,
    pub score: Score,
}
impl Player {
    pub fn new(connection: u32, name: impl Into<String>, side: Option<i16>) -> Self {
        Self {
            connection,
            name: name.into(),
            side,
            rank: 0,
            connected: true,
            in_scope: true,
            connect_time: 0.0,
            ship_repair: 0.0,
            career: 0.0,
            career_after: 0.0,
            score: Score {
                rank_ratio: 1.0,
                ..Score::default()
            },
        }
    }
    fn finalized(&self) -> bool {
        self.in_scope
            && self.side.is_some()
            && (self.connected || self.side.is_some_and(|s| s >= 0))
    }
}
/// Native GetExpMult, fsmission.cpp:3144-3158, including NaN comparisons.
pub fn experience_multiplier(total: f32, side: f32, count: usize) -> f32 {
    if count < 2 || side <= 0.0 {
        return 1.0;
    }
    let average = (total - side) / (count - 1) as f32;
    if side <= average {
        return 1.0;
    }
    let m = average / side;
    if m < 0.1 { 0.1 } else { m }
}
fn slot(side: i16) -> usize {
    assert!((-1..6).contains(&side), "score side outside native slots");
    (side + 1) as usize
}
impl Match {
    pub fn finalize_scores(&mut self, now: f64, winner: Option<i16>) {
        if self.float_constants.len() <= 29 {
            return;
        }
        let mut present = [false; 6];
        let mut ranks = [0i32; 6];
        for side in &self.sides {
            if self
                .players
                .iter()
                .any(|p| p.connected && p.in_scope && p.side == Some(side.id))
            {
                present[side.id as usize] = true;
                for p in self
                    .players
                    .iter()
                    .filter(|p| p.connected && p.in_scope && p.side == Some(side.id))
                {
                    ranks[side.id as usize] =
                        ranks[side.id as usize].wrapping_add(i32::from(p.rank.max(1)));
                }
            }
        }
        // Native GetSideRankSum narrows AFTER Math.Max, even on overflow.
        let mut ratios = [1.0f32; 6];
        if present.iter().filter(|p| **p).count() == 2 {
            let mut ids = (0..6).filter(|i| present[*i]);
            let a = ids.next().unwrap();
            let b = ids.next().unwrap();
            let ra = ranks[a].max(1) as i16 as f32;
            let rb = ranks[b].max(1) as i16 as f32;
            ratios[a] = rb / ra;
            ratios[b] = ra / rb;
        }
        for p in self
            .players
            .iter_mut()
            .filter(|p| p.connected && p.in_scope && p.side.is_some())
        {
            let sid = p.side.unwrap();
            p.score.repair = p.ship_repair;
            p.score.time_played += (now - p.connect_time).max(0.0) as f32;
            p.score.rank_ratio = if (0..6).contains(&sid) {
                ratios[sid as usize]
            } else {
                1.0
            };
            p.score.win = winner.is_some() && winner == p.side;
            p.score.calculate(&self.float_constants);
        }
        self.scores_finalized = true;
        let mut exp = [0.0f32; 7];
        let mut earned = [0.0f32; 7];
        let mut played = [0.0f32; 7];
        let mut commander: [Option<usize>; 7] = [None; 7];
        let mut total = 0.0f32;
        // Connected first, then departed, regardless of storage interleaving.
        for connected in [true, false] {
            for i in 0..self.players.len() {
                let p = &mut self.players[i];
                if !p.finalized() || p.connected != connected {
                    continue;
                }
                let s = slot(p.side.unwrap());
                if connected && p.score.commanding {
                    p.score.commanding = false;
                    let dt = now - p.score.command_start;
                    if dt > 0.0 {
                        p.score.time_commanded += dt as f32;
                    }
                }
                p.score.command_credit = false;
                p.score.command_win = false;
                p.score.command_lose = false;
                let e = p.score.time_played * p.career;
                total += e;
                exp[s] += e;
                earned[s] += p.score.value;
                played[s] += p.score.time_played;
                if commander[s].is_none_or(|j| {
                    self.players[j].score.time_commanded < self.players[i].score.time_commanded
                }) {
                    commander[s] = Some(i);
                }
            }
        }
        for p in self.players.iter_mut().filter(|p| p.finalized()) {
            let f = experience_multiplier(total, exp[slot(p.side.unwrap())], self.sides.len());
            if f < 1.0 {
                p.score.value *= f;
            }
        }
        for s in 0..7 {
            if played[s] <= 0.0 {
                continue;
            }
            if let Some(i) = commander[s] {
                let mut value = earned[s] / played[s];
                let f = experience_multiplier(total, exp[s], self.sides.len());
                if f < 1.0 {
                    value *= f;
                }
                let p = &mut self.players[i];
                let award = value * p.score.time_played;
                if award > p.score.value {
                    p.score.value = award;
                }
                p.score.command_win = p.score.win;
                p.score.command_lose = !p.score.win;
                p.score.command_credit = true;
            }
        }
        for p in self.players.iter_mut().filter(|p| p.finalized()) {
            p.career_after = p.career + p.score.value;
            p.score.time_commanded = 0.0;
            p.score.commanding = false;
        }
    }
}
