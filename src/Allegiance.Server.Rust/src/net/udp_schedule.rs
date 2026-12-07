//! Single-IO-owner ADU2 scheduler. Explicit millisecond clocks; no worker/tick IO.
//! Native intent: `_Utility/Messages.cpp:558-563,666-674`; all ADU2 ACK,
//! congestion, pacing and timeout policy is C# port infrastructure:
//! `UdpTransport.cs:193-232,553-748`, `UdpTransport.Scheduling.cs:140-219`.
//! Pass admitted H28 identity/token to Peer::new; enqueue its reserved client
//! greeting before application sends. Borrowed callbacks follow H26 ownership.
pub mod client;
pub mod deadlines;
pub mod fallback;
mod storage;
pub mod telemetry;
pub mod traversal;
use super::udp_frame::*;
use std::collections::VecDeque;
pub use storage::Slots;

#[derive(Clone, Debug)]
pub struct Settings {
    pub host: bool,
    pub max_buffered_bytes: usize,
    pub max_bytes_per_second: u32,
    pub idle_ms: i64,
    pub handshake_ms: i64,
    pub keepalive_ms: i64,
    pub receive: ReceiveSettings,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            host: true,
            max_buffered_bytes: 32 * 1024 * 1024,
            max_bytes_per_second: 2 * 1024 * 1024,
            idle_ms: 30000,
            handshake_ms: 3000,
            keepalive_ms: 2000,
            receive: ReceiveSettings::host(),
        }
    }
}
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Statistics {
    pub packet_counts: [i64; 10],
    pub packet_bytes: [i64; 10],
    pub written: i64,
    pub enqueued: i64,
    pub received: i64,
    pub worker_turns: i64,
    pub empty_receives: i64,
    pub receive_signals: i64,
    pub enqueue_signals: i64,
    pub timer_wakes: i64,
    pub retransmits: i64,
    pub data_records: i64,
    pub data_headers: i64,
    pub ack_bytes: i64,
    pub retransmit_bytes: i64,
    pub send_wait_count: i64,
    pub send_wait_ms: i64,
    pub send_wait_over_1ms: i64,
}
impl Statistics {
    /// UdpTransportStatistics.Since; fixed arrays keep snapshots allocation-free.
    pub fn since(&self, before: &Self) -> Self {
        Self {
            packet_counts: std::array::from_fn(|i| self.packet_counts[i] - before.packet_counts[i]),
            packet_bytes: std::array::from_fn(|i| self.packet_bytes[i] - before.packet_bytes[i]),
            written: self.written - before.written,
            enqueued: self.enqueued - before.enqueued,
            received: self.received - before.received,
            worker_turns: self.worker_turns - before.worker_turns,
            empty_receives: self.empty_receives - before.empty_receives,
            receive_signals: self.receive_signals - before.receive_signals,
            enqueue_signals: self.enqueue_signals - before.enqueue_signals,
            timer_wakes: self.timer_wakes - before.timer_wakes,
            retransmits: self.retransmits - before.retransmits,
            data_records: self.data_records - before.data_records,
            data_headers: self.data_headers - before.data_headers,
            ack_bytes: self.ack_bytes - before.ack_bytes,
            retransmit_bytes: self.retransmit_bytes - before.retransmit_bytes,
            send_wait_count: self.send_wait_count - before.send_wait_count,
            send_wait_ms: self.send_wait_ms - before.send_wait_ms,
            send_wait_over_1ms: self.send_wait_over_1ms - before.send_wait_over_1ms,
        }
    }
}

pub enum Event<'a> {
    Datagram(&'a [u8]),
    Joined(&'a [u8]),
    Delivered(&'a [u8]),
    Dropped { reason: Refusal, code: &'static str },
}
pub trait Sink {
    fn event(&mut self, event: Event<'_>) -> bool;
}
impl<F: FnMut(Event<'_>) -> bool> Sink for F {
    fn event(&mut self, event: Event<'_>) -> bool {
        self(event)
    }
}
#[derive(Debug)]
pub struct Frame {
    pub data: Vec<u8>,
    pub key: i32,
    pub sequence: u64,
    pub reliable: bool,
    pub guaranteed: bool,
    pub greet: bool,
    pub created: i64,
    pub count: usize,
    pub next_fragment: usize,
    pub acked: usize,
}
impl Frame {
    fn record(&self, index: usize) -> Record {
        Record {
            flags: u8::from(self.reliable) | (u8::from(self.greet) << 1),
            key: self.key,
            sequence: self.sequence,
            size: self.data.len(),
            index,
        }
    }
    fn size(&self, index: usize) -> usize {
        let r = self.record(index);
        r.encoded_size() + r.fragment_length().unwrap()
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Fragment {
    pub frame: Option<usize>,
    pub index: usize,
}
#[derive(Debug, Default)]
pub struct Sent {
    pub id: u64,
    pub fragments: Vec<Fragment>,
    pub length: usize,
    pub last_wire_length: usize,
    pub last_sent: i64,
    pub retries: u32,
}
pub struct Peer {
    pub id: u32,
    pub token: [u8; 16],
    pub settings: Settings,
    pub published: bool,
    pub active: bool,
    pub created: i64,
    pub last_receive: i64,
    pub last_send: i64,
    pub last_pace: i64,
    pub recovery_until: i64,
    pub ack_due: i64,
    pub closing: bool,
    pub close_deadline: i64,
    pub next_close: i64,
    pub close_sent: i32,
    pub cwnd: f64,
    pub srtt: f64,
    pub variance: f64,
    pub rto: f64,
    pub budget: f64,
    pub next_ordered: u64,
    pub next_packet: u64,
    pub stream_cursor: u32,
    pub stream_turn: bool,
    pub buffered: usize,
    pub in_flight: usize,
    pub stats: Statistics,
    pub receiver: Receiver,
    pub pending_acks: Slots<u64, ()>,
    pub send_sequence: Slots<i32, u64>,
    pub streams: Slots<i32, usize>,
    pub ordered: VecDeque<usize>,
    pub frames: Vec<Option<Frame>>,
    pub flight: Slots<u64, Sent>,
    frame_pool: Vec<Frame>,
    frame_pool_bytes: usize,
    frame_free: Vec<usize>,
    sent_pool: Vec<Sent>,
    send: [u8; MTU],
}
impl Peer {
    pub fn new(
        id: u32,
        token: [u8; 16],
        published: bool,
        now: i64,
        mut settings: Settings,
    ) -> Self {
        if !settings.host {
            settings.receive.frame_cap = MAX_FRAME;
            settings.receive.byte_cap = settings.max_buffered_bytes;
        }
        assert!(settings.max_bytes_per_second > 0);
        Self {
            id,
            token,
            published,
            active: true,
            created: now,
            last_receive: now,
            last_send: now,
            last_pace: now,
            recovery_until: 0,
            ack_due: 0,
            closing: false,
            close_deadline: 0,
            next_close: 0,
            close_sent: 0,
            cwnd: (10 * MTU) as f64,
            srtt: 100.0,
            variance: 50.0,
            rto: 300.0,
            budget: (2 * MTU) as f64,
            next_ordered: 0,
            next_packet: 0,
            stream_cursor: 0,
            stream_turn: false,
            buffered: 0,
            in_flight: 0,
            stats: Statistics::default(),
            receiver: Receiver::new(settings.receive.clone()),
            settings,
            pending_acks: Slots::default(),
            send_sequence: Slots::default(),
            streams: Slots::default(),
            ordered: VecDeque::new(),
            frames: Vec::new(),
            flight: Slots::default(),
            frame_pool: Vec::new(),
            frame_pool_bytes: 0,
            frame_free: Vec::new(),
            sent_pool: Vec::new(),
            send: [0; MTU],
        }
    }
    /// Enqueue copies into reusable owner storage; new shapes/peaks may grow.
    pub fn enqueue(
        &mut self,
        data: &[u8],
        guaranteed: bool,
        key: i32,
        greet: bool,
        now: i64,
        sink: &mut impl Sink,
    ) -> Result<(), Refusal> {
        if data.len() > MAX_FRAME {
            return Err("data exceeds MaxFrame");
        }
        if !self.active || self.closing {
            return Ok(());
        }
        let reliable = guaranteed || key == 0;
        if key != 0 && self.send_sequence.get(key).is_none() && self.send_sequence.len() >= 256 {
            self.drop("too many UDP stream keys", now, sink);
            return Ok(());
        }
        if key != 0
            && let Some(old) = self.streams.remove(key)
        {
            self.retire_frame(old);
        }
        if self.buffered + data.len() > self.settings.max_buffered_bytes {
            if reliable {
                self.drop("UDP reliable queue hard cap", now, sink);
            }
            return Ok(());
        }
        let sequence = if key == 0 {
            let seq = self.next_ordered;
            self.next_ordered = seq.wrapping_add(1);
            seq
        } else {
            let seq = self
                .send_sequence
                .get(key)
                .copied()
                .unwrap_or(0)
                .wrapping_add(1);
            self.send_sequence.insert(key, seq);
            seq
        };
        let mut f = self.frame_pool.pop().unwrap_or_else(|| Frame {
            data: Vec::new(),
            key: 0,
            sequence: 0,
            reliable: false,
            guaranteed: false,
            greet: false,
            created: 0,
            count: 0,
            next_fragment: 0,
            acked: 0,
        });
        self.frame_pool_bytes -= f.data.capacity();
        f.data.clear();
        f.data.extend_from_slice(data);
        f.key = key;
        f.sequence = sequence;
        f.reliable = reliable;
        f.guaranteed = guaranteed;
        f.greet = greet;
        f.created = now;
        f.count = data.len().div_ceil(PAYLOAD).max(1);
        f.next_fragment = 0;
        f.acked = 0;
        let index = if let Some(index) = self.frame_free.pop() {
            self.frames[index] = Some(f);
            index
        } else {
            self.frames.push(Some(f));
            self.frames.len() - 1
        };
        self.buffered += data.len();
        self.stats.enqueued += data.len() as i64;
        if key == 0 {
            self.ordered.push_back(index);
        } else {
            self.streams.insert(key, index);
        }
        Ok(())
    }
    fn release_frame(&mut self, index: usize) {
        if let Some(mut f) = self.frames[index].take() {
            self.buffered -= f.data.len();
            self.frame_free.push(index);
            if f.data.capacity()
                > self
                    .settings
                    .max_buffered_bytes
                    .saturating_sub(self.frame_pool_bytes)
            {
                f.data = Vec::new();
            }
            self.frame_pool_bytes += f.data.capacity();
            self.frame_pool.push(f);
        }
    }
    fn retire_frame(&mut self, index: usize) {
        for entry in self.flight.entries.iter_mut().flatten() {
            for fragment in &mut entry.1.fragments {
                if fragment.frame == Some(index) {
                    fragment.frame = None;
                }
            }
        }
        self.release_frame(index);
    }
    fn remove_flight(&mut self, id: u64) -> Option<Sent> {
        let sent = self.flight.remove(id)?;
        self.in_flight -= sent.length;
        Some(sent)
    }
    /// ACKs precede record processing. Unknown/duplicate ACKs do nothing; Karn's rule.
    pub fn ack(&mut self, id: u64, now: i64) {
        let Some(mut sent) = self.remove_flight(id) else {
            return;
        };
        if sent.retries == 0 {
            let sample = (now - sent.last_sent).max(1) as f64;
            self.variance = 0.75 * self.variance + 0.25 * (self.srtt - sample).abs();
            self.srtt = 0.875 * self.srtt + 0.125 * sample;
            self.rto = (self.srtt + 4.0 * self.variance).clamp(100.0, 3000.0);
        }
        // C# Mtu * sent.Length is integer multiplication, then double division.
        self.cwnd = ((256 * MTU) as f64).min(self.cwnd + (MTU * sent.length) as f64 / self.cwnd);
        for fragment in &sent.fragments {
            let Some(index) = fragment.frame else {
                continue;
            };
            let Some(f) = self.frames[index].as_mut() else {
                continue;
            };
            f.acked += 1;
            if f.acked != f.count {
                continue;
            }
            if f.key != 0 && self.streams.get(f.key) == Some(&index) {
                self.streams.remove(f.key);
            }
            self.release_frame(index);
        }
        sent.fragments.clear();
        self.sent_pool.push(sent);
    }
    pub fn queue_ack(&mut self, id: u64, now: i64, sink: &mut impl Sink) {
        if self.pending_acks.is_empty() {
            self.ack_due = now + 20;
        }
        if self.pending_acks.len() < 128 && self.pending_acks.get(id).is_none() {
            self.pending_acks.insert(id, ());
        }
        if self.pending_acks.len() >= 64 {
            self.control(6, now, sink);
        }
    }
    fn raw_send(&mut self, len: usize, now: i64, sink: &mut impl Sink) -> bool {
        let success = sink.event(Event::Datagram(&self.send[..len]));
        if success {
            self.stats.written += len as i64;
            let kind = self.send[4] as usize;
            self.stats.packet_counts[kind] += 1;
            self.stats.packet_bytes[kind] += len as i64;
            let mut offset = HEADER;
            for _ in 0..self.send[5] {
                read_var(&self.send[..len], &mut offset);
            }
            self.stats.ack_bytes += (offset - HEADER) as i64;
            self.last_send = now;
        }
        success
    }
    fn begin_packet(&mut self, kind: u8, count: usize) -> usize {
        self.send[..HEADER].fill(0);
        self.send[..4].copy_from_slice(&MAGIC.to_le_bytes());
        self.send[4] = kind;
        self.send[5] = count as u8;
        self.send[8..24].copy_from_slice(&self.token);
        let mut offset = HEADER;
        for (id, _) in self.pending_acks.iter().take(count) {
            write_var(&mut self.send, &mut offset, id);
        }
        offset
    }
    fn consume_acks(&mut self, count: usize, now: i64) {
        let mut offset = HEADER;
        for _ in 0..count {
            let id = read_var(&self.send, &mut offset).unwrap();
            self.pending_acks.remove(id);
        }
        if !self.pending_acks.is_empty() {
            self.ack_due = now + 20;
        }
    }
    fn control(&mut self, kind: u8, now: i64, sink: &mut impl Sink) {
        let count = self.pending_acks.len().min(64);
        let length = self.begin_packet(kind, count);
        if self.raw_send(length, now, sink) {
            self.consume_acks(count, now);
        } else {
            self.ack_due = now + 20;
        }
    }
    fn transmit(&mut self, sent: &mut Sent, retry: bool, now: i64, sink: &mut impl Sink) -> bool {
        let mut length = HEADER;
        let mut records = 0;
        let mut headers = 0;
        for fragment in &sent.fragments {
            if let Some(f) = fragment
                .frame
                .and_then(|i| self.frames[i].as_ref())
                .filter(|f| !retry || f.reliable)
            {
                let h = f.record(fragment.index).encoded_size();
                length += f.size(fragment.index);
                headers += h;
                records += 1;
            }
        }
        let allowance = (MTU as f64).min(self.budget).min(if retry {
            MTU as f64
        } else {
            self.cwnd - self.in_flight as f64
        }) as i64;
        let mut room = allowance - length as i64;
        let mut acks = 0;
        for (id, _) in self.pending_acks.iter() {
            let size = var_size(id) as i64;
            if acks == 64 || room < size {
                break;
            }
            acks += 1;
            room -= size;
        }
        let mut offset = self.begin_packet(5, acks);
        self.send[6] = records as u8;
        self.send[24..32].copy_from_slice(&sent.id.to_le_bytes());
        for fragment in &sent.fragments {
            if let Some(f) = fragment
                .frame
                .and_then(|i| self.frames[i].as_ref())
                .filter(|f| !retry || f.reliable)
            {
                let record = f.record(fragment.index);
                record.write(&mut self.send, &mut offset);
                let n = record.fragment_length().unwrap();
                let start = fragment.index * PAYLOAD;
                self.send[offset..offset + n].copy_from_slice(&f.data[start..start + n]);
                offset += n;
            }
        }
        if !retry {
            sent.length = offset;
        }
        sent.last_wire_length = offset;
        let success = self.raw_send(offset, now, sink);
        if success {
            self.consume_acks(acks, now);
            self.stats.data_records += records;
            self.stats.data_headers += (HEADER + headers) as i64;
            if retry {
                self.stats.retransmit_bytes += offset as i64;
            }
        }
        success
    }
    fn next_frame(&mut self, space: usize) -> Option<usize> {
        let mut ordered = self.ordered.front().copied();
        let mut stream = None;
        let count = self.streams.len();
        if count > 0 {
            let start = self.stream_cursor as usize % count;
            self.stream_cursor = self.stream_cursor.wrapping_add(1);
            for j in 0..count {
                let index = *self.streams.iter().nth((start + j) % count).unwrap().1;
                let f = self.frames[index].as_ref().unwrap();
                if f.next_fragment < f.count && f.size(f.next_fragment) <= space {
                    stream = Some(index);
                    break;
                }
            }
        }
        if ordered.is_some_and(|i| {
            let f = self.frames[i].as_ref().unwrap();
            f.size(f.next_fragment) > space
        }) {
            ordered = None;
        }
        let result = if self.stream_turn {
            stream.or(ordered)
        } else {
            ordered.or(stream)
        };
        self.stream_turn = !self.stream_turn;
        result
    }
    fn rate(&self) -> f64 {
        (self.settings.max_bytes_per_second as f64 / 1000.0).min(self.cwnd / self.srtt.max(10.0))
    }
    pub fn close_after_flush(&mut self, now: i64) {
        if self.active {
            self.closing = true;
            self.close_deadline = now + 5000;
        }
    }
    fn flush_empty(&self) -> bool {
        self.ordered.is_empty()
            && !self
                .streams
                .iter()
                .any(|(_, i)| self.frames[*i].as_ref().unwrap().reliable)
            && self.flight.is_empty()
    }
    pub fn drop(&mut self, reason: Refusal, now: i64, sink: &mut impl Sink) {
        if !self.active {
            return;
        }
        self.active = false;
        if reason != "UDP peer closed" {
            self.control(9, now, sink);
        }
        self.ordered.clear();
        self.streams.clear();
        self.flight.clear();
        self.pending_acks.clear();
        for i in 0..self.frames.len() {
            if self.frames[i].is_some() {
                self.release_frame(i);
            }
        }
        self.receiver = Receiver::new(self.settings.receive.clone());
        self.buffered = 0;
        self.in_flight = 0;
        sink.event(Event::Dropped {
            reason,
            code: disconnect_code(reason),
        });
    }
    pub fn tick(&mut self, now: i64, sink: &mut impl Sink) {
        if !self.active {
            return;
        }
        if now - self.last_receive > self.settings.idle_ms
            || (!self.settings.host && self.closing && now > self.close_deadline)
            || (self.settings.host
                && !self.published
                && now - self.created > self.settings.handshake_ms)
        {
            self.drop("UDP receive timeout", now, sink);
            return;
        }
        if self.closing && (self.flush_empty() || now > self.close_deadline) {
            if now < self.next_close {
                return;
            }
            let sent = self.close_sent;
            self.close_sent += 1;
            if sent < 5 {
                self.control(9, now, sink);
                self.next_close = now + 20;
                return;
            }
            self.drop("UDP graceful close", now, sink);
            return;
        }
        if now - self.last_send >= self.settings.keepalive_ms {
            self.control(7, now, sink);
            self.last_send = now;
        }
        self.receiver.expire(now);
        for slot in 0..self.streams.entries.len() {
            if let Some((key, index)) = self.streams.entries[slot] {
                let f = self.frames[index].as_ref().unwrap();
                if !f.reliable && now - f.created > 500 {
                    self.streams.remove(key);
                    self.retire_frame(index);
                }
            }
        }
        let elapsed = (now - self.last_pace).max(0) as f64;
        self.last_pace = now;
        self.budget = ((2 * MTU) as f64).min(self.budget + elapsed * self.rate());
        for slot in 0..self.flight.entries.len() {
            let Some((_, sent)) = self.flight.entries[slot].as_ref() else {
                continue;
            };
            if ((now - sent.last_sent) as f64) < self.rto {
                continue;
            }
            if now >= self.recovery_until {
                self.cwnd = ((2 * MTU) as f64).max(self.cwnd / 2.0);
                self.rto = (self.rto * 2.0).min(3000.0);
                self.recovery_until = now + self.rto as i64;
            }
            if !sent.fragments.iter().any(|f| {
                f.frame
                    .is_some_and(|i| self.frames[i].as_ref().is_some_and(|f| f.reliable))
            }) {
                let id = sent.id;
                let mut sent = self.remove_flight(id).unwrap();
                sent.fragments.clear();
                self.sent_pool.push(sent);
                continue;
            }
            if self.budget < (sent.length as f64) {
                break;
            }
            // Keep the dictionary entry/iteration slot while borrowing owned data.
            let (_, mut sent) = self.flight.entries[slot].take().unwrap();
            let success = self.transmit(&mut sent, true, now, sink);
            sent.last_sent = now;
            sent.retries += 1;
            if success {
                self.stats.retransmits += 1;
                self.budget -= sent.last_wire_length as f64;
            }
            let id = sent.id;
            self.flight.entries[slot] = Some((id, sent));
        }
        for _ in 0..32 {
            if self.budget < (HEADER + 4) as f64 || self.in_flight as f64 >= self.cwnd {
                break;
            }
            let limit = (MTU as f64)
                .min(self.budget)
                .min(self.cwnd - self.in_flight as f64) as usize;
            let mut length = HEADER;
            let mut sent = self.sent_pool.pop().unwrap_or_default();
            sent.fragments.clear();
            while sent.fragments.len() < 255 {
                let Some(index) = self.next_frame(limit.saturating_sub(length)) else {
                    break;
                };
                let f = self.frames[index].as_mut().unwrap();
                let fragment = f.next_fragment;
                f.next_fragment += 1;
                sent.fragments.push(Fragment {
                    frame: Some(index),
                    index: fragment,
                });
                length += f.size(fragment);
                if fragment == 0 {
                    let wait = now - f.created;
                    self.stats.send_wait_count += 1;
                    self.stats.send_wait_ms += wait;
                    if wait > 1 {
                        self.stats.send_wait_over_1ms += 1;
                    }
                }
                if f.key == 0 && f.next_fragment == f.count {
                    self.ordered.pop_front();
                }
            }
            if sent.fragments.is_empty() {
                self.sent_pool.push(sent);
                break;
            }
            self.next_packet = self.next_packet.wrapping_add(1);
            sent.id = self.next_packet;
            sent.length = length;
            sent.last_sent = now;
            sent.retries = 0;
            self.transmit(&mut sent, false, now, sink);
            self.budget -= sent.length as f64;
            self.in_flight += sent.length;
            self.flight.insert(sent.id, sent);
        }
        if !self.pending_acks.is_empty() && now >= self.ack_due {
            self.control(6, now, sink);
        }
    }
    pub fn next_due(&self, now: i64) -> i64 {
        let mut due = self.last_receive + self.settings.idle_ms + 1;
        due = due.min(self.last_send + self.settings.keepalive_ms.max(1));
        if self.settings.host && !self.published {
            due = due.min(self.created + self.settings.handshake_ms + 1);
        }
        if self.closing {
            due = due.min(self.close_deadline + 1);
            if self.flush_empty() {
                due = due.min(self.next_close);
            }
        }
        if !self.pending_acks.is_empty() {
            due = due.min(self.ack_due);
        }
        let rate = self.rate();
        let budget =
            ((2 * MTU) as f64).min(self.budget + (now - self.last_pace).max(0) as f64 * rate);
        for (_, sent) in self.flight.iter() {
            let mut retry = sent.last_sent + self.rto.ceil() as i64;
            if retry <= now
                && sent.fragments.iter().any(|f| {
                    f.frame
                        .is_some_and(|i| self.frames[i].as_ref().unwrap().reliable)
                })
            {
                retry = now + (((sent.length as f64 - budget) / rate).ceil() as i64).max(1);
            }
            due = due.min(retry);
        }
        let mut length = usize::MAX;
        if let Some(i) = self.ordered.front() {
            let f = self.frames[*i].as_ref().unwrap();
            length = HEADER + f.size(f.next_fragment);
        }
        for (_, i) in self.streams.iter() {
            let f = self.frames[*i].as_ref().unwrap();
            if !f.reliable {
                due = due.min(f.created + 501);
            }
            if f.next_fragment < f.count {
                length = length.min(HEADER + f.size(f.next_fragment));
            }
        }
        for a in self.receiver.assemblies() {
            due = due.min(if a.reliable {
                a.last_progress + self.settings.receive.reliable_timeout_ms + 1
            } else {
                a.created + 501
            });
        }
        if length != usize::MAX && (self.in_flight + length) as f64 <= self.cwnd {
            due = due.min(now + (((length as f64 - budget) / rate).ceil() as i64).max(0));
        }
        due
    }
    /// Endpoint/token routing belongs to the H28 IO owner. This method enforces
    /// the exact established-packet framing again and processes ACKs before data.
    pub fn receive(&mut self, d: &[u8], now: i64, sink: &mut impl Sink) {
        if !self.active {
            return;
        }
        self.stats.received += d.len() as i64;
        if d.len() > MTU
            || d.len() < HEADER
            || d[..4] != MAGIC.to_le_bytes()
            || d[8..24] != self.token
        {
            return;
        }
        let kind = d[4];
        if kind <= 4 {
            return;
        }
        let mut offset = HEADER;
        let mut acks = [0; 64];
        if d[5] > 64 {
            return;
        }
        for ack in &mut acks[..d[5] as usize] {
            let Some(id) = read_var(d, &mut offset) else {
                return;
            };
            *ack = id;
        }
        if kind != 5 && (d[6] != 0 || offset != d.len()) {
            return;
        }
        self.last_receive = now;
        for id in &acks[..d[5] as usize] {
            self.ack(*id, now);
        }
        match kind {
            7 => self.control(8, now, sink),
            9 => self.drop("UDP peer closed", now, sink),
            5 => {
                let packet = u64::from_le_bytes(d[24..32].try_into().unwrap());
                if packet == 0 || d[6] == 0 {
                    self.drop("UDP invalid packet", now, sink);
                    return;
                }
                for _ in 0..d[6] {
                    let Some(record) = Record::read(d, &mut offset) else {
                        self.drop("UDP invalid record", now, sink);
                        return;
                    };
                    let Some(n) = record.fragment_length().filter(|n| *n <= d.len() - offset)
                    else {
                        self.drop("UDP invalid fragment length", now, sink);
                        return;
                    };
                    let result = self.receiver.receive(
                        record,
                        &d[offset..offset + n],
                        self.settings.host,
                        now,
                        |bytes, greet| {
                            if self.settings.host && !self.published {
                                if !greet {
                                    return Err("UDP missing greeting");
                                }
                                self.published = true;
                                sink.event(Event::Joined(bytes));
                            } else if !greet {
                                sink.event(Event::Delivered(bytes));
                            }
                            Ok(())
                        },
                    );
                    if let Err(reason) = result {
                        self.drop(reason, now, sink);
                        return;
                    }
                    offset += n;
                }
                if offset != d.len() {
                    self.drop("UDP invalid trailing data", now, sink);
                    return;
                }
                self.queue_ack(packet, now, sink);
            }
            _ => {}
        }
    }
}
fn var_size(mut n: u64) -> usize {
    let mut size = 1;
    while n >= 128 {
        size += 1;
        n >>= 7;
    }
    size
}
