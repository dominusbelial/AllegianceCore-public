//! Uses the fixed H12 codecs; message/record padding and raw bits are shared
//! with that checked wire plane, not with the independent C# oracle.
//! Native Inc/Messages.h:453-489; FedSrv/fsmission.cpp:3066-3141,3427-3429.
use super::{Match, Output, Sink};
use crate::wire::{
    frame::crc,
    messages_036_069::{GameOver, GameOverPlayerEntry, SideEndgameInfo},
};
use std::borrow::Cow;

/// C# Encoding.Latin1: one replacement byte per UTF-16 code unit, including
/// two replacements for an astral character. Fixed names cap at 24 units.
fn name(s: &str) -> [u8; 25] {
    let mut out = [0; 25];
    for (i, c) in s.encode_utf16().take(24).enumerate() {
        out[i] = u8::try_from(c).unwrap_or(b'?');
    }
    out
}
fn short(value: i32) -> i16 {
    value.clamp(i32::from(i16::MIN), i32::from(i16::MAX)) as i16
}
fn float_short(value: f32) -> i16 {
    // .NET 10's float->int conversion saturates, with NaN -> 0; then
    // Server.Lobby.cs clamps that int to the wire short. Rust casts match.
    short(value as i32)
}

impl Match {
    pub(super) fn seal(&mut self, len: usize) -> usize {
        let crc = crc(&self.packet[..len]);
        self.packet[len..len + 4].copy_from_slice(&crc.to_le_bytes());
        len + 4
    }
    pub(super) fn ensure_packet(&mut self, size: usize) {
        if self.packet.len() < size {
            self.packet.resize(size, 0);
        }
    }
    pub(super) fn broadcast(&self, len: usize, sink: &mut impl Sink) {
        for p in self.players.iter().filter(|p| p.connected && p.in_scope) {
            sink.emit(Output::Publish {
                connection: p.connection,
                packet: &self.packet[..len],
            });
        }
    }
    pub(super) fn game_state(&mut self, sink: &mut impl Sink) {
        self.packet[..32].fill(0);
        self.packet[0..2].copy_from_slice(&28u16.to_le_bytes());
        self.packet[2..4].copy_from_slice(&155u16.to_le_bytes());
        for s in &self.sides {
            let i = s.id as usize;
            self.packet[4 + i] = s.conquest;
            self.packet[10 + i] = s.territory;
            self.packet[16 + i] = s.flags as u8;
            self.packet[22 + i] = s.artifacts as u8;
        }
        let len = self.seal(28);
        self.broadcast(len, sink);
    }
    pub(super) fn encode_result(&mut self, now: f64, winner: Option<i16>, reason: &str) -> usize {
        self.roster.clear();
        for connected in [true, false] {
            for (i, p) in self.players.iter().enumerate() {
                if !p.in_scope || p.connected != connected || p.side.is_none() {
                    continue;
                }
                let played = if connected && !self.scores_finalized {
                    p.score.time_played + (now - p.connect_time).max(0.0) as f32
                } else {
                    p.score.time_played
                };
                if connected {
                    if played <= 0.0 {
                        continue;
                    }
                } else if played == 0.0 || p.side.unwrap() < 0 {
                    continue;
                }
                self.roster.push(i);
            }
        }
        self.reason_bytes.clear();
        self.reason_bytes.extend(
            reason
                .encode_utf16()
                .map(|c| u8::try_from(c).unwrap_or(b'?')),
        );
        let bug = SideEndgameInfo {
            side_name: name("<bug>"),
            civ_id: -1,
            color_r: 0.5,
            color_g: 0.5,
            color_b: 0.5,
            color_a: 1.0,
            c_kills: 0,
            c_deaths: 0,
            c_ejections: 0,
            c_base_kills: 0,
            c_base_captures: 0,
            c_flags: 0,
            c_artifacts: 0,
        };
        let mut sides = [bug; 6];
        for s in &self.sides {
            sides[s.id as usize] = SideEndgameInfo {
                side_name: name(&s.name),
                civ_id: s.civ,
                color_r: s.color[0],
                color_g: s.color[1],
                color_b: s.color[2],
                color_a: s.color[3],
                c_kills: s.kills,
                c_deaths: s.deaths,
                c_ejections: s.ejections,
                c_base_kills: if self.policy.showcase {
                    s.station_kills.min(i32::from(i16::MAX)) as i16
                } else {
                    s.base_kills
                },
                c_base_captures: s.base_captures,
                c_flags: s.flags,
                c_artifacts: s.artifacts,
            };
        }
        let chunks = self.roster.len().div_ceil(50).max(1);
        let needed = 373 + self.reason_bytes.len() + self.roster.len() * 60 + chunks * 8 + 4;
        self.ensure_packet(needed);
        let result = GameOver::new(
            sides,
            Some(Cow::Borrowed(&self.reason_bytes)),
            winner.unwrap_or(-1),
            self.sides.len().min(6) as u8,
            false,
        );
        let mut pos = result
            .encode(&mut self.packet)
            .expect("pre-sized GAME_OVER");
        let mut remaining = self.roster.len();
        loop {
            let count = remaining.min(50);
            remaining -= count;
            let len = 8 + count * 60;
            self.packet[pos..pos + len].fill(0);
            self.packet[pos..pos + 2].copy_from_slice(&(len as u16).to_le_bytes());
            self.packet[pos + 2..pos + 4].copy_from_slice(&63u16.to_le_bytes());
            self.packet[pos + 4..pos + 6].copy_from_slice(&8u16.to_le_bytes());
            self.packet[pos + 6..pos + 8].copy_from_slice(&((count * 60) as u16).to_le_bytes());
            for (j, &i) in self.roster[remaining..remaining + count].iter().enumerate() {
                let p = &self.players[i];
                let s = p.score;
                let played = if p.connected && !self.scores_finalized {
                    s.time_played + (now - p.connect_time).max(0.0) as f32
                } else {
                    s.time_played
                };
                let record = GameOverPlayerEntry {
                    character_name: name(&p.name),
                    side_id: p.side.unwrap(),
                    rank: p.rank,
                    score: s.value,
                    kills: short(s.kills),
                    deaths: short(s.deaths),
                    ejections: short(s.ejections),
                    rescues: short(s.rescues),
                    base_kills: float_short(s.base_kills),
                    base_captures: float_short(s.base_captures),
                    artifacts: short(s.artifacts),
                    flags: short(s.flags),
                    assists: short(s.assists),
                    time_played: played,
                };
                record
                    .encode(&mut self.packet[pos + 8 + j * 60..pos + 8 + (j + 1) * 60])
                    .expect("fixed player record");
            }
            pos += len;
            if remaining == 0 {
                break;
            }
        }
        self.seal(pos)
    }
    /// Side-only results use the same roster and frame; never finalize, flip
    /// stage, rotate or allow an update check (fsmission.cpp:5420-5426).
    pub fn side_only_result(
        &mut self,
        now: f64,
        winner: Option<i16>,
        reason: &str,
        targets: &[u32],
        sink: &mut impl Sink,
    ) {
        let len = self.encode_result(now, winner, reason);
        for &connection in targets {
            sink.emit(Output::Publish {
                connection,
                packet: &self.packet[..len],
            });
        }
    }
}
