//! P745B authoritative last-base objectives. `Server.LastBase.cs:11-53`,
//! native elimination `FedSrv/fsmission.cpp:3698-3713,5318-5378`. These
//! notices deliberately bypass scanner discovery; targeting remains unchanged.

use super::Finale;
use crate::{
    rules::matchplay::Match,
    wire::{extensions::LastBaseNotice, frame},
    world::Stage,
};

const NOTICE_SIZE: usize = 310;
/// H51/H43 station instance identity with its immutable presentation geometry.
#[derive(Clone, Debug)]
pub struct Geometry {
    pub instance: u64,
    pub cluster: i16,
    pub position: [f32; 3],
}
/// Add/remove peers at admission/release, outside the steady-state tick.
#[derive(Clone, Debug)]
pub struct Peer {
    pub connection: u32,
    notice: [u8; NOTICE_SIZE],
    len: usize,
}
impl Peer {
    /// Borrow the last delivered complete message for diagnostics/join state.
    pub fn notice(&self) -> &[u8] {
        &self.notice[..self.len]
    }
    pub fn new(connection: u32) -> Self {
        Self {
            connection,
            notice: [0; NOTICE_SIZE],
            len: 0,
        }
    }
}
#[derive(Debug, Default)]
pub struct Objectives {
    peak: [usize; 6],
    pub peers: Vec<Peer>,
    pub geometry: Vec<Geometry>,
}
impl Objectives {
    pub fn release(&mut self, connection: u32) {
        self.peers.retain(|p| p.connection != connection);
    }
    pub fn peaks(&self) -> &[usize; 6] {
        &self.peak
    }
    /// Mission migration/rebuild changes notice scope, even for identical bytes.
    pub fn reset(&mut self) {
        self.peak = [0; 6];
        for p in &mut self.peers {
            p.len = 0;
        }
    }
    /// Complete changed snapshots per peer, retaining insertion order; a new
    /// peer gets the full notice without waiting for a world change. Empty
    /// snapshots clear objectives at game over. Native last-base selection is
    /// called through H52 rather than reproduced here.
    pub fn advance(
        &mut self,
        game: &Match,
        finale: Option<Finale>,
        now: f64,
        mut send: impl FnMut(u32, &[u8]),
    ) {
        if game.stage != Stage::Started {
            self.peak = [0; 6];
        } else {
            let mut counts = [0; 6];
            for st in &game.stations {
                if st.registered && !st.dead && st.restart && (0..6).contains(&st.side) {
                    counts[st.side as usize] += 1;
                }
            }
            for (peak, count) in self.peak.iter_mut().zip(counts) {
                *peak = (*peak).max(count);
            }
        }
        let mut records = [0u8; 300];
        let mut count = 0;
        for id in game.last_restart_bases() {
            let station = game
                .stations
                .iter()
                .find(|s| s.registered && s.id == id)
                .expect("registered last base");
            if finale.is_none() && self.peak[station.side as usize] <= 1 {
                continue;
            }
            let geometry = self
                .geometry
                .iter()
                .find(|g| g.instance == station.instance)
                .expect("station presentation geometry admitted");
            let rec = &mut records[count * 50..(count + 1) * 50];
            rec[0..2].copy_from_slice(&station.side.to_le_bytes());
            rec[2..4].copy_from_slice(&station.id.to_le_bytes());
            rec[4..6].copy_from_slice(&geometry.cluster.to_le_bytes());
            for (i, position) in geometry.position.iter().enumerate() {
                rec[6 + i * 4..10 + i * 4].copy_from_slice(&position.to_bits().to_le_bytes());
            }
            let mut end = station.name.len().min(31);
            while !station.name.is_char_boundary(end) {
                end -= 1;
            }
            rec[18..18 + end].copy_from_slice(&station.name.as_bytes()[..end]);
            count += 1;
        }
        let remaining = finale.map_or(-1.0, |f| (f.deadline - now).max(0.0).ceil() as f32);
        let notice = LastBaseNotice {
            finale_seconds_remaining: remaining,
            blob: &records[..count * 50],
        };
        let mut message = [0u8; NOTICE_SIZE];
        let len = notice
            .encode(&mut message)
            .expect("six-side objective fits");
        let mut packet = [0u8; NOTICE_SIZE + 4];
        let packet_len =
            frame::pack_into(&[&message[..len]], &mut packet).expect("objective frame fits");
        for p in &mut self.peers {
            if p.len == len && p.notice[..len] == message[..len] {
                continue;
            }
            send(p.connection, &packet[..packet_len]);
            p.notice[..len].copy_from_slice(&message[..len]);
            p.len = len;
        }
    }
}
