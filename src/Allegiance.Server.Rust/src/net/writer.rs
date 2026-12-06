//! TCP output, ported from `TcpTransport.cs:1950-2131,2164-2659`.
//! Native delivery classes: `_Utility/Messages.cpp:548-563`,
//! `FedSrv/FedSrv.CPP:4178-4196`; TCP queues/limits are C# port policy.
//!
//! Cloneable producers never perform IO. Exactly one Writer owns completion;
//! its socket callback runs without the queue lock. Immutable frame leases
//! survive concurrent replacement, close and partial writes. No IO runtime or
//! production listener is installed by this module.
use std::collections::{HashMap, VecDeque};
use std::io::{self, IoSlice, Write};
use std::net::{Shutdown, TcpStream};
use std::sync::{Arc, Mutex, MutexGuard};

fn lock<T>(m: &Mutex<T>) -> MutexGuard<'_, T> {
    m.lock().unwrap_or_else(|e| e.into_inner())
}

/// Slabs retain one Arc in the pool; only an exclusively idle slab is mutable.
/// Cloning a lease (including fan-out) copies no bytes and allocates nothing.
#[derive(Clone, Default)]
pub struct FramePool(Arc<Mutex<Buffers>>);
#[derive(Default)]
struct Buffers {
    slabs: Vec<Arc<Vec<u8>>>,
    next: usize,
}
#[derive(Clone, Debug)]
pub struct Frame(Arc<Vec<u8>>);
impl Frame {
    pub fn bytes(&self) -> &[u8] {
        &self.0
    }
    pub fn shares_storage(&self, other: &Self) -> bool {
        Arc::ptr_eq(&self.0, &other.0)
    }
}
impl FramePool {
    fn rent(&self, body: &[u8], framed: bool) -> Frame {
        let mut buffers = lock(&self.0);
        let count = buffers.slabs.len();
        let idle = (0..count)
            .map(|i| (i + buffers.next) % count)
            .find(|&i| Arc::strong_count(&buffers.slabs[i]) == 1);
        let index = idle.unwrap_or_else(|| {
            buffers.slabs.push(Arc::new(Vec::new()));
            count
        });
        let slab = Arc::get_mut(&mut buffers.slabs[index]).expect("idle slab has no leases");
        slab.clear();
        if framed {
            let len = u32::try_from(body.len()).expect("TCP body fits uint32");
            slab.push(2);
            slab.extend_from_slice(&len.to_le_bytes());
        }
        slab.extend_from_slice(body);
        let frame = Frame(buffers.slabs[index].clone());
        buffers.next = (index + 1) % buffers.slabs.len();
        frame
    }
    /// Five-byte Data header, unchanged body (`TcpTransport.cs:1955-1964`).
    pub fn data(&self, body: &[u8]) -> Frame {
        self.rent(body, true)
    }
    /// Already framed bytes (also useful for independent fake-socket scripts).
    pub fn framed(&self, bytes: &[u8]) -> Frame {
        self.rent(bytes, false)
    }
    pub fn storage(&self) -> (usize, usize, usize) {
        let buffers = lock(&self.0);
        (
            buffers.slabs.len(),
            buffers.slabs.iter().map(|b| b.capacity()).sum(),
            buffers
                .slabs
                .iter()
                .filter(|b| Arc::strong_count(b) > 1)
                .count(),
        )
    }
    /// Safe boundary trim: retains all live leases, never drops offered work.
    pub fn trim_idle(&self) {
        let mut buffers = lock(&self.0);
        buffers.slabs.retain(|b| Arc::strong_count(b) > 1);
        buffers.next = 0;
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Mode {
    Pool,
    Legacy,
}
#[derive(Clone, Copy, Debug)]
pub struct Settings {
    pub mode: Mode,
    pub batch_writes: bool,
    pub reliable_park: bool,
    pub capacity_bytes: usize,
    pub hard_cap_bytes: usize,
    pub overflow_ms: i64,
    pub no_progress_ms: i64,
    pub human_grace_ms: i64,
    pub send_timeout_ms: i64,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            mode: Mode::Pool,
            batch_writes: false,
            reliable_park: false,
            capacity_bytes: 8 * 1024 * 1024,
            hard_cap_bytes: 32 * 1024 * 1024,
            overflow_ms: 5000,
            no_progress_ms: 30000,
            human_grace_ms: 60000,
            send_timeout_ms: 10000,
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Reason {
    NoWriteProgress,
    QueueOverCapacity,
    QueueHardCap,
    SendTimeout,
    SendError,
    Shutdown,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Outcome {
    Sent(usize),
    Blocked,
    Timeout,
    Error,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Drain {
    Idle,
    Wrote,
    Blocked,
    Dead,
}
#[derive(Clone, Debug)]
struct Queued {
    frame: Frame,
    key: i32,
    guaranteed: bool,
    enqueued_ms: i64,
}
#[derive(Default, Clone, Copy)]
struct Lane {
    first: Option<usize>,
    last: Option<usize>,
    len: usize,
}
struct Node {
    value: Option<Queued>,
    prev: Option<usize>,
    next: Option<usize>,
}
struct State {
    settings: Settings,
    lanes: [Lane; 3], // park, ordered, stream
    nodes: Vec<Node>,
    free: Vec<usize>,
    keys: HashMap<i32, usize>,
    inflight: Option<Queued>,
    offset: usize,
    batch: VecDeque<Queued>,
    batch_bytes: usize,
    active_segments: usize,
    queued: usize,
    enqueued: u64,
    written: u64,
    superseded: u64,
    shed: u64,
    high_bytes: usize,
    high_entries: usize,
    last_progress: i64,
    overflow_since: Option<i64>,
    human: bool,
    flush_deadline: Option<i64>,
    reason: Option<Reason>,
}
impl State {
    fn remaining(&self) -> usize {
        self.inflight
            .as_ref()
            .map_or(0, |q| q.frame.bytes().len() - self.offset)
    }
    fn push(&mut self, lane: usize, value: Queued) {
        let prev = self.lanes[lane].last;
        let node = Node {
            value: Some(value),
            prev,
            next: None,
        };
        let index = if let Some(i) = self.free.pop() {
            self.nodes[i] = node;
            i
        } else {
            self.nodes.push(node);
            self.nodes.len() - 1
        };
        if let Some(i) = prev {
            self.nodes[i].next = Some(index);
        } else {
            self.lanes[lane].first = Some(index);
        }
        self.lanes[lane].last = Some(index);
        self.lanes[lane].len += 1;
        let key = self.nodes[index].value.as_ref().unwrap().key;
        if key != 0 {
            self.keys.insert(key, index);
        }
    }
    fn remove(&mut self, lane: usize, index: usize) -> Queued {
        let node = &mut self.nodes[index];
        let (prev, next) = (node.prev, node.next);
        let value = node.value.take().unwrap();
        if let Some(i) = prev {
            self.nodes[i].next = next;
        } else {
            self.lanes[lane].first = next;
        }
        if let Some(i) = next {
            self.nodes[i].prev = prev;
        } else {
            self.lanes[lane].last = prev;
        }
        self.lanes[lane].len -= 1;
        self.queued -= value.frame.bytes().len();
        if value.key != 0 {
            self.keys.remove(&value.key);
        }
        self.free.push(index);
        value
    }
    fn pop(&mut self) -> Option<Queued> {
        for lane in 0..3 {
            if let Some(index) = self.lanes[lane].first {
                return Some(self.remove(lane, index));
            }
        }
        None
    }
    fn shed_oldest(&mut self) -> bool {
        let mut next = self.lanes[2].first;
        while let Some(i) = next {
            if !self.nodes[i].value.as_ref().unwrap().guaranteed {
                self.remove(2, i);
                self.shed += 1;
                return true;
            }
            next = self.nodes[i].next;
        }
        false
    }
    fn promote(&mut self) -> bool {
        if self.inflight.is_some() {
            return true;
        }
        if let Some(q) = self.batch.pop_front() {
            self.batch_bytes -= q.frame.bytes().len();
            self.inflight = Some(q);
            self.offset = 0;
            return true;
        }
        self.inflight = self.pop();
        self.offset = 0;
        if self.lanes.iter().all(|l| l.len == 0)
            || self.queued + self.batch_bytes <= self.settings.capacity_bytes
        {
            self.overflow_since = None;
        }
        self.inflight.is_some()
    }
    fn pending_entries(&self) -> usize {
        self.lanes.iter().map(|l| l.len).sum()
    }
}

/// Producers may enqueue/close while the sole writer is inside a socket call.
#[derive(Clone)]
pub struct Sender {
    state: Arc<Mutex<State>>,
    pool: FramePool,
}
pub struct Writer {
    sender: Sender,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Snapshot {
    pub park: usize,
    pub ordered: usize,
    pub stream: usize,
    pub queued_bytes: usize,
    pub inflight_bytes: usize,
    pub outstanding_bytes: usize,
    pub offset: usize,
    pub enqueued_bytes: u64,
    pub written_bytes: u64,
    pub superseded: u64,
    pub shed: u64,
    pub high_bytes: usize,
    pub high_entries: usize,
    pub oldest_guaranteed_ms: i64,
    pub reason: Option<Reason>,
    pub closing: bool,
}
impl Writer {
    pub fn new(settings: Settings, pool: FramePool, now_ms: i64) -> Self {
        Self {
            sender: Sender {
                pool,
                state: Arc::new(Mutex::new(State {
                    settings,
                    lanes: [Lane::default(); 3],
                    nodes: Vec::new(),
                    free: Vec::new(),
                    keys: HashMap::new(),
                    inflight: None,
                    offset: 0,
                    batch: VecDeque::new(),
                    batch_bytes: 0,
                    active_segments: 0,
                    queued: 0,
                    enqueued: 0,
                    written: 0,
                    superseded: 0,
                    shed: 0,
                    high_bytes: 0,
                    high_entries: 0,
                    last_progress: now_ms,
                    overflow_since: None,
                    human: false,
                    flush_deadline: None,
                    reason: None,
                })),
            },
        }
    }
    pub fn sender(&self) -> Sender {
        self.sender.clone()
    }
    /// One worker turn. Sink must report known accepted bytes or unknown-progress
    /// timeout/error. No live lease is released before the sink returns.
    pub fn drain(&mut self, now_ms: i64, mut sink: impl FnMut(&[IoSlice<'_>]) -> Outcome) -> Drain {
        let mut frames: [Option<Frame>; 32] = std::array::from_fn(|_| None);
        let (count, offset, batch_mode) = {
            let mut s = lock(&self.sender.state);
            if s.reason.is_some() {
                return Drain::Dead;
            }
            if !s.promote() {
                return Drain::Idle;
            }
            let batch_mode = s.settings.mode == Mode::Pool && s.settings.batch_writes;
            if batch_mode {
                let mut bytes = s.remaining() + s.batch_bytes;
                while 1 + s.batch.len() < 32 && bytes < 16 * 1024 {
                    let candidate = (0..3).find_map(|l| s.lanes[l].first);
                    let Some(index) = candidate else {
                        break;
                    };
                    let len = s.nodes[index].value.as_ref().unwrap().frame.bytes().len();
                    if bytes + len > 16 * 1024 {
                        break;
                    }
                    let q = s.pop().unwrap();
                    s.batch_bytes += len;
                    s.batch.push_back(q);
                    bytes += len;
                }
            }
            frames[0] = Some(s.inflight.as_ref().unwrap().frame.clone());
            let count = if batch_mode { 1 + s.batch.len() } else { 1 };
            for (slot, q) in frames
                .iter_mut()
                .skip(1)
                .zip(s.batch.iter())
                .take(count - 1)
            {
                *slot = Some(q.frame.clone());
            }
            s.active_segments = if batch_mode { count } else { 0 };
            (count, s.offset, batch_mode)
        };
        let mut segments = [IoSlice::new(&[]); 32];
        for i in 0..count {
            let bytes = frames[i].as_ref().unwrap().bytes();
            segments[i] = IoSlice::new(&bytes[if i == 0 { offset } else { 0 }..]);
        }
        let offered: usize = segments[..count].iter().map(|s| s.len()).sum();
        let outcome = sink(&segments[..count]);
        let mut s = lock(&self.sender.state);
        s.active_segments = 0;
        if s.reason.is_some() {
            s.inflight = None;
            s.batch.clear();
            s.batch_bytes = 0;
            s.offset = 0;
            return Drain::Dead;
        }
        match outcome {
            Outcome::Blocked | Outcome::Sent(0) => Drain::Blocked,
            Outcome::Timeout | Outcome::Error => {
                s.reason = Some(if outcome == Outcome::Timeout {
                    Reason::SendTimeout
                } else {
                    Reason::SendError
                });
                // The owner observes Dead and closes/reaps the connection. Keep
                // diagnostic accounting until close, as C# FailAndClose does.
                if batch_mode {
                    s.inflight = None;
                    s.batch.clear();
                    s.batch_bytes = 0;
                }
                Drain::Dead
            }
            Outcome::Sent(mut sent) => {
                assert!(
                    sent <= offered,
                    "sink cannot accept bytes it was not offered"
                );
                s.last_progress = now_ms;
                s.written += sent as u64;
                while sent > 0 {
                    let n = sent.min(s.remaining());
                    s.offset += n;
                    sent -= n;
                    if s.remaining() != 0 {
                        break;
                    }
                    s.inflight = None;
                    s.offset = 0;
                    if s.flush_deadline.is_some() && s.pending_entries() == 0 && s.batch.is_empty()
                    {
                        s.reason = Some(Reason::Shutdown);
                        return Drain::Dead;
                    }
                    // C# eagerly promotes the committed batch even when this
                    // call ended exactly on a frame boundary.
                    if batch_mode && !s.batch.is_empty() {
                        s.promote();
                    }
                }
                Drain::Wrote
            }
        }
    }
    /// Bind this connection's socket once, applying C# mode/timeout options
    /// outside the steady write loop. The adapter owns both writer and socket.
    pub fn into_tcp(self, socket: TcpStream) -> io::Result<TcpWriter> {
        let settings = lock(&self.sender.state).settings;
        socket.set_nonblocking(settings.mode == Mode::Pool)?;
        let timeout = if settings.mode == Mode::Pool {
            250
        } else {
            settings.send_timeout_ms.max(1) as u64
        };
        socket.set_write_timeout(Some(std::time::Duration::from_millis(timeout)))?;
        Ok(TcpWriter {
            writer: self,
            socket,
            mode: settings.mode,
        })
    }
}

/// Sole IO owner for one connection; construction configures the socket once.
/// Caller services readiness/timers off the simulation thread. Legacy writes
/// block up to the per-write timeout; pool writes always yield on would-block.
pub struct TcpWriter {
    writer: Writer,
    socket: TcpStream,
    mode: Mode,
}
impl TcpWriter {
    pub fn sender(&self) -> Sender {
        self.writer.sender()
    }
    pub fn write(&mut self, now_ms: i64) -> Drain {
        self.writer.sender.poll_time(now_ms);
        let socket = &mut self.socket;
        let mode = self.mode;
        let result = self.writer.drain(now_ms, |segments| {
            let result = if mode == Mode::Legacy {
                socket.write_all(&segments[0]).map(|()| segments[0].len())
            } else {
                socket.write_vectored(segments)
            };
            match result {
                Ok(n) => Outcome::Sent(n),
                Err(e) if e.kind() == io::ErrorKind::WouldBlock && mode == Mode::Pool => {
                    Outcome::Blocked
                }
                Err(e)
                    if matches!(
                        e.kind(),
                        io::ErrorKind::TimedOut | io::ErrorKind::WouldBlock
                    ) =>
                {
                    Outcome::Timeout
                }
                Err(_) => Outcome::Error,
            }
        });
        if result == Drain::Dead {
            let _ = self.socket.shutdown(Shutdown::Both);
            let reason = self
                .writer
                .sender
                .snapshot(now_ms)
                .reason
                .unwrap_or(Reason::Shutdown);
            self.writer.sender.close(reason);
        }
        result
    }
}
impl Drop for Writer {
    fn drop(&mut self) {
        self.sender.close(Reason::Shutdown);
    }
}
impl Drop for TcpWriter {
    fn drop(&mut self) {
        let _ = self.socket.shutdown(Shutdown::Both);
    }
}

impl Sender {
    pub fn enqueue_data(&self, body: &[u8], guaranteed: bool, key: i32, now_ms: i64) {
        {
            let s = lock(&self.state);
            if s.reason.is_some() || s.flush_deadline.is_some() {
                return;
            }
        }
        self.enqueue(self.pool.data(body), guaranteed, key, now_ms);
    }
    pub fn enqueue(&self, frame: Frame, guaranteed: bool, key: i32, now_ms: i64) {
        let mut s = lock(&self.state);
        if s.reason.is_some() || s.flush_deadline.is_some() {
            return;
        }
        let len = frame.bytes().len();
        // Empty raw frames aren't produced by TCP (minimum outer header is 5).
        assert!(len > 0);
        s.enqueued += len as u64;
        let was_empty = s.pending_entries() == 0 && s.inflight.is_none() && s.batch_bytes == 0;
        let q = Queued {
            frame,
            key,
            guaranteed,
            enqueued_ms: now_ms,
        };
        if let Some(&index) = s.keys.get(&key) {
            s.queued -= s.nodes[index].value.as_ref().unwrap().frame.bytes().len();
            s.nodes[index].value = Some(q);
            s.superseded += 1;
            s.queued += len;
        } else {
            let park = key == 0 && guaranteed && s.settings.reliable_park;
            if !park {
                while s.queued + s.batch_bytes + len > s.settings.capacity_bytes && s.shed_oldest()
                {
                }
            }
            s.queued += len;
            s.push(
                if key != 0 {
                    2
                } else if park {
                    0
                } else {
                    1
                },
                q,
            );
        }
        s.high_bytes = s.high_bytes.max(s.queued + s.batch_bytes + s.remaining());
        // Matches C#'s instrumentation, including active gather segments.
        s.high_entries = s
            .high_entries
            .max(s.pending_entries() + s.active_segments + usize::from(s.inflight.is_some()));
        if was_empty {
            s.last_progress = now_ms;
            s.overflow_since = None;
        } else {
            s.overflow_since = if s.queued + s.batch_bytes > s.settings.capacity_bytes {
                Some(s.overflow_since.unwrap_or(now_ms))
            } else {
                None
            };
            if now_ms - s.last_progress
                >= if s.human {
                    s.settings.human_grace_ms
                } else {
                    s.settings.no_progress_ms
                }
            {
                s.reason = Some(Reason::NoWriteProgress);
            } else if !s.human
                && s.overflow_since
                    .is_some_and(|t| now_ms - t >= s.settings.overflow_ms)
            {
                s.reason = Some(Reason::QueueOverCapacity);
            }
        }
        if s.queued + s.batch_bytes > s.settings.hard_cap_bytes {
            s.reason = Some(Reason::QueueHardCap);
        }
    }
    pub fn set_human(&self, human: bool) {
        lock(&self.state).human = human;
    }
    /// Bounded close-after-drain barrier. New enqueues are ignored immediately.
    /// `poll_time` services its timer on the IO owner, without sleeping the tick.
    pub fn close_after_flush(&self, now_ms: i64) {
        let mut s = lock(&self.state);
        if s.reason.is_some() || s.flush_deadline.is_some() {
            return;
        }
        s.flush_deadline = Some(now_ms.saturating_add(s.settings.send_timeout_ms));
        if s.inflight.is_none() && s.batch_bytes == 0 && s.pending_entries() == 0 {
            s.reason = Some(Reason::Shutdown);
        }
    }
    pub fn poll_time(&self, now_ms: i64) {
        let mut s = lock(&self.state);
        if s.reason.is_none() && s.flush_deadline.is_some_and(|t| now_ms >= t) {
            s.reason = Some(Reason::Shutdown);
        }
    }
    /// Cancellation releases pending ownership immediately. A running sink's
    /// independent leases remain valid until its call returns.
    pub fn close(&self, reason: Reason) {
        let mut s = lock(&self.state);
        if s.reason.is_none() {
            s.reason = Some(reason);
        }
        while s.pop().is_some() {}
        // No callback accesses State's bytes: its leases own separate Arcs.
        s.inflight = None;
        s.batch.clear();
        s.batch_bytes = 0;
        s.offset = 0;
    }
    pub fn snapshot(&self, now_ms: i64) -> Snapshot {
        let s = lock(&self.state);
        let oldest = s
            .nodes
            .iter()
            .filter_map(|n| n.value.as_ref())
            .filter(|q| q.guaranteed)
            .map(|q| q.enqueued_ms)
            .min();
        Snapshot {
            park: s.lanes[0].len,
            ordered: s.lanes[1].len,
            stream: s.lanes[2].len,
            queued_bytes: s.queued,
            inflight_bytes: s.batch_bytes + s.remaining(),
            outstanding_bytes: s.queued + s.batch_bytes + s.remaining(),
            offset: s.offset,
            enqueued_bytes: s.enqueued,
            written_bytes: s.written,
            superseded: s.superseded,
            shed: s.shed,
            high_bytes: s.high_bytes,
            high_entries: s.high_entries,
            oldest_guaranteed_ms: oldest.map_or(0, |t| now_ms - t),
            reason: s.reason,
            closing: s.flush_deadline.is_some(),
        }
    }
    /// Allocating diagnostic view, never used in the steady write path.
    pub fn pending(&self) -> [Vec<(i32, bool, Vec<u8>)>; 3] {
        let s = lock(&self.state);
        std::array::from_fn(|lane| {
            let mut entries = Vec::new();
            let mut next = s.lanes[lane].first;
            while let Some(i) = next {
                let q = s.nodes[i].value.as_ref().unwrap();
                entries.push((q.key, q.guaranteed, q.frame.bytes().to_vec()));
                next = s.nodes[i].next;
            }
            entries
        })
    }
}
