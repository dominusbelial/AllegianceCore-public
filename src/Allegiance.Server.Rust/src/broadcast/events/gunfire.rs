//! P994 gunfire records and FIFO boundaries (`Server.GunfireBatch.cs:33-177`,
//! `Wire/GunfireBatch.cs:53-131,174-217`). C# port design; native rounds are
//! created locally (Igc/weaponIGC.cpp:290-303); native sends/flushes at
//! FedSrv/FedSrv.CPP:4237-4254.
use super::{Events, Hit, Offers, Shot, World, encode, length_squared};
use crate::wire::frame;

fn vector(out: &mut Vec<u8>, v: [f32; 3]) {
    for x in v {
        out.extend_from_slice(&x.to_le_bytes());
    }
}
fn unit(v: [f32; 3]) -> bool {
    let n = length_squared(v);
    n.is_finite() && (n - 1.).abs() <= 0.000001
}
fn fits(v: [f32; 3], scale: f64, min: f64, max: f64) -> bool {
    v.iter().all(|x| {
        x.is_finite() && {
            let q = (f64::from(*x) * scale).round_ties_even();
            q >= min && q <= max
        }
    })
}
fn fixed(out: &mut Vec<u8>, v: [f32; 3], scale: f64, narrow: bool) {
    for x in v {
        let q = (f64::from(x) * scale).round_ties_even() as i32;
        out.extend_from_slice(&q.to_le_bytes()[..if narrow { 2 } else { 3 }]);
    }
}
fn sign(x: f32) -> f32 {
    if x < 0. { -1. } else { 1. }
}
fn direction(out: &mut Vec<u8>, v: [f32; 3]) {
    let inverse = 1. / (v[0].abs() + v[1].abs() + v[2].abs());
    let (mut x, mut y) = (v[0] * inverse, v[1] * inverse);
    if v[2] < 0. {
        (x, y) = ((1. - y.abs()) * sign(x), (1. - x.abs()) * sign(y));
    }
    for v in [x, y] {
        out.extend_from_slice(&((v * 32767.).round_ties_even() as i16).to_le_bytes());
    }
}
pub(super) fn shot(out: &mut Vec<u8>, world: &World, s: &Shot) {
    let speed = length_squared(s.velocity);
    let stable = speed <= 1e-6 || speed >= 64. * 64.;
    let compact = unit(s.forward)
        && fits(s.velocity, 256., -8388608., 8388607.)
        && stable
        && s.lifespan.is_finite()
        && (0. ..=16.).contains(&s.lifespan);
    let narrow = compact && fits(s.velocity, 256., -32768., 32767.);
    out.clear();
    out.push(if compact {
        if narrow { 0 } else { 1 }
    } else {
        2
    });
    let (id, kind) = encode::launcher(world, s.source);
    for v in [s.type_id, id, kind] {
        out.extend_from_slice(&v.to_le_bytes());
    }
    vector(out, s.position);
    if compact {
        direction(out, s.forward);
        fixed(out, s.velocity, 256., narrow);
    } else {
        vector(out, s.forward);
        vector(out, s.velocity);
    }
    out.extend_from_slice(&s.lifespan.to_le_bytes());
}
pub(super) fn hit(out: &mut Vec<u8>, h: &Hit) {
    let compact = unit(h.normal) && fits(h.position, 64., -8388608., 8388607.);
    out.clear();
    out.push(if compact { 3 } else { 4 });
    for v in [h.target, h.sector, h.source_id] {
        out.extend_from_slice(&v.to_le_bytes());
    }
    out.push(u8::from(h.shield));
    out.extend_from_slice(&h.radius.to_le_bytes());
    if compact {
        fixed(out, h.position, 64., false);
        direction(out, h.normal);
    } else {
        vector(out, h.position);
        vector(out, h.normal);
    }
}
impl Events {
    pub fn is_boundary(fmid: u16) -> bool {
        matches!(
            fmid,
            7 | 37 | 38 | 95 | 124 | 125 | 126 | 105 | 20 | 77 | 166 | 183 | 61
        )
    }
    pub fn has_boundary(packet: &[u8]) -> bool {
        let end = packet.len().saturating_sub(4);
        let mut offset = 0;
        while offset + 4 <= end {
            let size = u16::from_le_bytes([packet[offset], packet[offset + 1]]) as usize;
            if size < 4 || offset + size > end {
                return false;
            }
            if Self::is_boundary(u16::from_le_bytes([packet[offset + 2], packet[offset + 3]])) {
                return true;
            }
            offset += size;
        }
        false
    }
    /// Route lifecycle packets through this adapter so pending gunfire is
    /// sealed before KILL/EJECT/SET_CLUSTER/etc., including mixed packets.
    pub fn send(
        &mut self,
        peer: u32,
        packet: &[u8],
        key: i32,
        guaranteed: bool,
        out: &mut dyn Offers,
    ) {
        if self.config.batch
            && self.open
            && Self::has_boundary(packet)
            && let Some(i) = self.states.iter().position(|s| s.peer.id == peer)
        {
            self.flush_peer(i, out);
        }
        out.offer(peer, packet, key, guaranteed);
    }
    pub(super) fn queue_record(&mut self, index: usize, out: &mut dyn Offers) {
        if self.states[index].batch.len().max(16) + self.effect.len() > 65535 {
            self.flush_peer(index, out);
        }
        let state = &mut self.states[index];
        if state.count == 0 {
            state.batch.resize(16, 0);
        }
        state.batch.extend_from_slice(&self.effect);
        state.count += 1;
        if !self.open {
            self.flush_peer(index, out);
        }
    }
    fn flush_peer(&mut self, index: usize, out: &mut dyn Offers) {
        let state = &mut self.states[index];
        if state.count == 0 {
            return;
        }
        let len = state.batch.len();
        encode::u16_at(&mut state.batch, 0, len as u16);
        encode::u16_at(&mut state.batch, 2, 221);
        encode::u16_at(&mut state.batch, 4, 16);
        encode::u16_at(&mut state.batch, 6, (len - 16) as u16);
        state.batch[8..12].copy_from_slice(&self.tick.to_le_bytes());
        encode::u16_at(&mut state.batch, 12, state.count);
        state.batch[14] = 1;
        state.batch[15] = 0;
        self.scratch.resize(len + 4, 0);
        let used = frame::pack_into(&[&state.batch], &mut self.scratch).expect("bounded gunfire");
        out.offer(state.peer.id, &self.scratch[..used], 0, true);
        state.batch.clear();
        state.count = 0;
    }
    /// Seals combat effects before rotation and the ordinary pose suffix.
    pub fn complete_gunfire(&mut self, out: &mut dyn Offers) {
        if !self.config.batch {
            return;
        }
        for i in 0..self.states.len() {
            self.flush_peer(i, out);
        }
        self.open = false;
    }
}
