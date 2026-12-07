//! RS-H31: the framing and send-queue half of `WebSocketServerTransport.cs:189-307`
//! (`ReadLoop`, `WriteLoop`, `MonitorPeer`, `Close`) plus `WebSocketSendQueue.cs:5-75`.
//! The upgrade handshake stays in [`crate::net::ws_upgrade`]; TLS, message semantics
//! and handlers are later sessions.
//!
//! Native delivery classes are `_Utility/Messages.cpp:548-563` (guaranteed traffic
//! gets priority/coalesce and never times out; ordinary traffic is best-effort) and
//! `FedSrv/FedSrv.CPP:4178-4196` (heavy/light ship updates coalesce in one send).
//! Every HTTP/WS framing, queue-cap, deadline and close rule below is C# port
//! policy: the DirectPlay-era native clients never speak HTTP (`Inc/messagecore.h`
//! defines DPID only), so those rules cite `WebSocketServerTransport.cs` and
//! `WebSocketSendQueue.cs` themselves.
//!
//! Safe Rust only (`#![forbid(unsafe_code)]` at the crate root), no dependency and
//! no async runtime: one nonblocking socket owner driven by the caller's readiness
//! and timer turns (the same shape as `net::ws_upgrade`). Receive assembly is
//! allocation-free in steady state: the staging and assembly buffers are rented
//! once from a per-peer pool and reused, and a delivered message borrows the
//! assembly buffer.
//!
//! Decision order is C#'s exactly: authenticate/close state, fragment and message
//! deadlines, fragment count, declared-length cap, message type, delivery; on the
//! send side: queue shed/coalesce/caps, in-flight completion, flush-then-close.

use crate::config::ResolvedConfig;
use std::collections::HashMap;
use std::io::{self, Read, Write};
use std::net::{Shutdown, TcpStream};

/// `WebSocketServerTransport.InboundMessageCap` (`WebSocketServerTransport.cs:25`).
pub const INBOUND_MESSAGE_CAP: usize = 64 * 1024;
/// `TcpTransport.ServerInboundMaxFrame` (`TcpTransport.cs:171`).
pub const SERVER_INBOUND_MAX_FRAME: usize = 64 * 1024;
/// `WebSocketConfig.PreLogonMaxMessageBytes` default (`WebSocketConfig.cs:36`).
pub const PRE_LOGON_MAX_MESSAGE_BYTES: usize = 16 * 1024;
/// `WebSocketConfig.MaxFragments` default (`WebSocketConfig.cs:37`).
pub const MAX_FRAGMENTS: usize = 256;
/// `WebSocketConfig.MaxQueuedBytes` default — TCP's hard bound (`WebSocketConfig.cs:39`).
pub const MAX_QUEUED_BYTES: i64 = 32 * 1024 * 1024;
/// `WebSocketConfig.MaxQueuedEntries` default (`WebSocketConfig.cs:40`).
pub const MAX_QUEUED_ENTRIES: usize = 8_192;
/// Largest single socket read this owner issues, mirroring the C# receive window
/// `Math.Min(4096, cap + 1 - used)` (`WebSocketServerTransport.cs:212`).
const RECEIVE_CHUNK: usize = 4096;
/// Close code for the flush-then-close frame: `WebSocketCloseStatus.NormalClosure`.
pub const CLOSE_NORMAL: u16 = 1000;
/// Close code the managed stack sends for a frame/protocol violation
/// (`WebSocketCloseStatus.ProtocolError`, RFC 6455 §7.4.1).
pub const CLOSE_PROTOCOL_ERROR: u16 = 1002;

/// Receive, queue and close limits of `WebSocketConfig.cs:22-43` for one peer.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Settings {
    pub inbound_message_cap: usize,
    pub server_inbound_max_frame: usize,
    pub pre_logon_max_message_bytes: usize,
    pub max_fragments: usize,
    pub idle_timeout_ms: i64,
    pub fragment_progress_timeout_ms: i64,
    pub message_timeout_ms: i64,
    pub authentication_timeout_ms: i64,
    pub max_queued_bytes: i64,
    pub max_queued_entries: usize,
    pub max_guaranteed_age_ms: i64,
    pub send_timeout_ms: i64,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            inbound_message_cap: INBOUND_MESSAGE_CAP,
            server_inbound_max_frame: SERVER_INBOUND_MAX_FRAME,
            pre_logon_max_message_bytes: PRE_LOGON_MAX_MESSAGE_BYTES,
            max_fragments: MAX_FRAGMENTS,
            idle_timeout_ms: 30_000,
            fragment_progress_timeout_ms: 5_000,
            message_timeout_ms: 30_000,
            authentication_timeout_ms: 60_000,
            max_queued_bytes: MAX_QUEUED_BYTES,
            max_queued_entries: MAX_QUEUED_ENTRIES,
            max_guaranteed_age_ms: 60_000,
            send_timeout_ms: 30_000,
        }
    }
}
impl Settings {
    /// Consume H17's resolved `webSocket.*` leaves (precedence already applied).
    /// Missing leaves fall back to the C# defaults.
    pub fn from_config(config: &ResolvedConfig) -> Self {
        let value = |key: &str| config.effective.get(key);
        let number =
            |key: &str, fallback: f64| value(key).and_then(|v| v.as_f64()).unwrap_or(fallback);
        let integer = |key: &str, fallback: usize| number(key, fallback as f64).max(0.0) as usize;
        let millis = |key: &str, fallback: f64| (number(key, fallback) * 1000.0) as i64;
        Self {
            inbound_message_cap: integer("webSocket.inboundMessageCap", 64 * 1024),
            server_inbound_max_frame: integer("webSocket.serverInboundMaxFrame", 64 * 1024),
            pre_logon_max_message_bytes: integer("webSocket.preLogonMaxMessageBytes", 16 * 1024),
            max_fragments: integer("webSocket.maxFragments", 256),
            idle_timeout_ms: millis("webSocket.idleTimeoutSeconds", 30.0),
            fragment_progress_timeout_ms: millis("webSocket.fragmentProgressTimeoutSeconds", 5.0),
            message_timeout_ms: millis("webSocket.messageTimeoutSeconds", 30.0),
            authentication_timeout_ms: millis("webSocket.authenticationTimeoutSeconds", 60.0),
            max_queued_bytes: number("webSocket.maxQueuedBytes", MAX_QUEUED_BYTES as f64) as i64,
            max_queued_entries: integer("webSocket.maxQueuedEntries", 8_192),
            max_guaranteed_age_ms: millis("webSocket.maxGuaranteedAgeSeconds", 60.0),
            send_timeout_ms: millis("webSocket.sendTimeoutSeconds", 30.0),
        }
    }
}

/// `DisconnectReason` (`TcpTransport.cs:37-83`). Only the members a WebSocket peer
/// can reach are ported; the numeric order is C#'s and the name is the receipt.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Reason {
    None,
    QueueOverCapacity,
    NoWriteProgress,
    SendTimeout,
    QueueHardCap,
    SendError,
    ReadErrorOrEof,
    ProtocolError,
    GreetTimeout,
    PreLogonTimeout,
    Shutdown,
}
impl Reason {
    /// The C# enum member name, used verbatim in canonical receipts.
    pub fn name(self) -> &'static str {
        match self {
            Reason::None => "None",
            Reason::QueueOverCapacity => "QueueOverCapacity",
            Reason::NoWriteProgress => "NoWriteProgress",
            Reason::SendTimeout => "SendTimeout",
            Reason::QueueHardCap => "QueueHardCap",
            Reason::SendError => "SendError",
            Reason::ReadErrorOrEof => "ReadErrorOrEof",
            Reason::ProtocolError => "ProtocolError",
            Reason::GreetTimeout => "GreetTimeout",
            Reason::PreLogonTimeout => "PreLogonTimeout",
            Reason::Shutdown => "Shutdown",
        }
    }
}

/// `ReliableClass` (`ReliableTelemetry.cs:17-30`) indexed exactly as C# does.
pub const CLASS_ONE_SHOT: usize = 0;
pub const CLASS_RELIABLE_STREAM: usize = 1;
pub const CLASS_BEST_EFFORT_STREAM: usize = 2;
pub const CLASS_LOOSE_ORDERED: usize = 3;

/// `key == 0 ? OneShot : guaranteed ? ReliableStream : BestEffortStream`
/// (`WebSocketServerTransport.cs:153`).
fn class_of(key: i32, guaranteed: bool) -> usize {
    if key == 0 {
        CLASS_ONE_SHOT
    } else if guaranteed {
        CLASS_RELIABLE_STREAM
    } else {
        CLASS_BEST_EFFORT_STREAM
    }
}

/// RFC 6455 opcodes as seen on the wire.
pub const OPCODE_CONTINUATION: u8 = 0x0;
pub const OPCODE_TEXT: u8 = 0x1;
pub const OPCODE_BINARY: u8 = 0x2;
pub const OPCODE_CLOSE: u8 = 0x8;
pub const OPCODE_PING: u8 = 0x9;
pub const OPCODE_PONG: u8 = 0xA;

/// `WebSocketServerTransport.WireLength` (`WebSocketServerTransport.cs:366`):
/// payload plus the server's unmasked frame header.
pub fn wire_length(payload: usize) -> i64 {
    let header = if payload < 126 {
        2
    } else if payload <= u16::MAX as usize {
        4
    } else {
        10
    };
    payload as i64 + header
}

/// One unmasked server frame (`WriteLoop` sends binary/close/pong frames only).
pub fn encode_frame(out: &mut Vec<u8>, fin: bool, opcode: u8, payload: &[u8]) {
    let first = if fin { 0x80 } else { 0x00 } | (opcode & 0x0F);
    out.clear();
    out.push(first);
    match payload.len() {
        n if n < 126 => out.push(n as u8),
        n if n <= u16::MAX as usize => {
            out.push(126);
            out.extend_from_slice(&(n as u16).to_be_bytes());
        }
        n => {
            out.push(127);
            out.extend_from_slice(&(n as u64).to_be_bytes());
        }
    }
    out.extend_from_slice(payload);
}

/// A frame header read from a masked client frame (`ReadLoop` sees binary and
/// control frames only; masking, RSV and fragmentation are RFC 6455 rules the
/// managed WebSocket stack enforces for Kestrel).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Header {
    pub fin: bool,
    pub opcode: u8,
    pub len: u64,
    pub mask: [u8; 4],
    pub header_len: usize,
}

/// Header parse result.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum HeaderRead {
    Complete(Header),
    /// Fewer bytes than the header needs; read more.
    Incomplete,
    /// The client frame was unmasked: Kestrel's header layer aborts the
    /// connection without a WebSocket close frame.
    MaskRequired,
    /// A reserved bit, an unknown opcode, a fragmented or over-long control
    /// frame, or a 64-bit length with the high bit set: the managed stack
    /// answers with a protocol-error close frame (1002) before the abort.
    Invalid,
}

/// Parse one client frame header from `bytes` (RFC 6455 §5.2 plus the server's
/// masking requirement). Reserved opcodes and RSV bits are rejected, which the
/// managed stack reports as a `WebSocketException`.
pub fn parse_header(bytes: &[u8]) -> HeaderRead {
    if bytes.len() < 2 {
        return HeaderRead::Incomplete;
    }
    let first = bytes[0];
    let fin = first & 0x80 != 0;
    let rsv = first & 0x70;
    let opcode = first & 0x0F;
    let second = bytes[1];
    let masked = second & 0x80 != 0;
    let length7 = (second & 0x7F) as u64;
    if !masked {
        return HeaderRead::MaskRequired;
    }
    if rsv != 0 {
        return HeaderRead::Invalid;
    }
    if !matches!(
        opcode,
        OPCODE_CONTINUATION
            | OPCODE_TEXT
            | OPCODE_BINARY
            | OPCODE_CLOSE
            | OPCODE_PING
            | OPCODE_PONG
    ) {
        return HeaderRead::Invalid;
    }
    let extended = match length7 {
        126 => 2,
        127 => 8,
        _ => 0,
    };
    let header_len = 2 + extended + 4;
    if bytes.len() < header_len {
        return HeaderRead::Incomplete;
    }
    let mut len = length7;
    if extended == 2 {
        len = u16::from_be_bytes([bytes[2], bytes[3]]) as u64;
    } else if extended == 8 {
        len = u64::from_be_bytes([
            bytes[2], bytes[3], bytes[4], bytes[5], bytes[6], bytes[7], bytes[8], bytes[9],
        ]);
        if len >> 63 != 0 {
            return HeaderRead::Invalid;
        }
    }
    if opcode >= OPCODE_CLOSE && (!fin || len > 125) {
        // RFC 6455 §5.5: control frames are never fragmented and carry <= 125 bytes.
        return HeaderRead::Invalid;
    }
    let mask_at = 2 + extended;
    let mask = [
        bytes[mask_at],
        bytes[mask_at + 1],
        bytes[mask_at + 2],
        bytes[mask_at + 3],
    ];
    HeaderRead::Complete(Header {
        fin,
        opcode,
        len,
        mask,
        header_len,
    })
}

/// Unmask `payload` in place with `mask` starting at `offset` (`RFC 6455 §5.3`).
pub fn unmask(payload: &mut [u8], mask: [u8; 4], offset: usize) {
    for (index, byte) in payload.iter_mut().enumerate() {
        *byte ^= mask[(offset + index) & 3];
    }
}

/// One queued frame (`WebSocketSendQueue.Frame`), with a pooled payload buffer.
#[derive(Debug)]
pub struct Frame {
    data: Vec<u8>,
    key: i32,
    guaranteed: bool,
    since: i64,
}
impl Frame {
    pub fn bytes(&self) -> &[u8] {
        &self.data
    }
    pub fn key(&self) -> i32 {
        self.key
    }
    pub fn guaranteed(&self) -> bool {
        self.guaranteed
    }
    pub fn since(&self) -> i64 {
        self.since
    }
}

/// `WebSocketSendQueue.Sample` tuple (`WebSocketSendQueue.cs:61-72`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Sample {
    pub ordered: usize,
    pub stream: usize,
    pub bytes: i64,
    pub age_ms: i64,
}

/// Queue receipts: coalesced/shed per [`ReliableClass`] index, and whether the
/// hard cap retired the peer. Mutable counters that the driver drains.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct QueueReceipts {
    pub coalesced: [u64; 4],
    pub shed: [u64; 4],
    /// Frames the queue discarded (`EgressEvent.Dropped`), with their carrier bytes.
    pub dropped_frames: u64,
    pub dropped_bytes: i64,
}

struct Node {
    frame: Frame,
    prev: Option<usize>,
    next: Option<usize>,
}

/// `WebSocketSendQueue` (`WebSocketSendQueue.cs:9-75`): one socket writer, bounded
/// queued + in-flight storage. Key zero is FIFO; keyed entries replace in place —
/// while pending, not once they are in flight — and replacing guaranteed data never
/// resets its age. Shedding drops only non-guaranteed, unsent entries; guaranteed
/// traffic either survives or retires the peer.
pub struct SendQueue {
    max_bytes: i64,
    max_entries: usize,
    slots: Vec<Option<Node>>,
    free: Vec<usize>,
    head: Option<usize>,
    tail: Option<usize>,
    count: usize,
    keys: HashMap<i32, usize>,
    inflight: Option<Frame>,
    bytes: i64,
    closed: bool,
    receipts: QueueReceipts,
    memory: Vec<Vec<u8>>,
}
impl SendQueue {
    pub fn new(settings: &Settings) -> Self {
        Self {
            max_bytes: settings.max_queued_bytes,
            max_entries: settings.max_queued_entries,
            slots: Vec::new(),
            free: Vec::new(),
            head: None,
            tail: None,
            count: 0,
            keys: HashMap::new(),
            inflight: None,
            bytes: 0,
            closed: false,
            receipts: QueueReceipts::default(),
            memory: Vec::new(),
        }
    }
    /// Rent a payload buffer for `len` bytes (pooled: a released buffer is reused).
    fn rent(&mut self, len: usize) -> Vec<u8> {
        while let Some(buffer) = self.memory.pop() {
            if buffer.capacity() >= len {
                return buffer;
            }
        }
        Vec::with_capacity(len)
    }
    fn release(&mut self, mut buffer: Vec<u8>) {
        if self.memory.len() < 64 {
            buffer.clear();
            self.memory.push(buffer);
        }
    }
    fn push_back(&mut self, frame: Frame) -> usize {
        let index = match self.free.pop() {
            Some(slot) => slot,
            None => {
                self.slots.push(None);
                self.slots.len() - 1
            }
        };
        self.slots[index] = Some(Node {
            frame,
            prev: self.tail,
            next: None,
        });
        match self.tail {
            Some(tail) => {
                if let Some(node) = self.slots[tail].as_mut() {
                    node.next = Some(index);
                }
            }
            None => self.head = Some(index),
        }
        self.tail = Some(index);
        self.count += 1;
        index
    }
    /// Unlink one node and return its frame (`LinkedList.Remove` + node reuse).
    fn unlink(&mut self, index: usize) -> Frame {
        let Some(node) = self.slots[index].take() else {
            panic!("queue slot {index} is empty");
        };
        match node.prev {
            Some(prev) => {
                if let Some(n) = self.slots[prev].as_mut() {
                    n.next = node.next;
                }
            }
            None => self.head = node.next,
        }
        match node.next {
            Some(next) => {
                if let Some(n) = self.slots[next].as_mut() {
                    n.prev = node.prev;
                }
            }
            None => self.tail = node.prev,
        }
        self.count -= 1;
        self.free.push(index);
        node.frame
    }
    /// `WebSocketSendQueue.Enqueue` (`WebSocketSendQueue.cs:19-53`).
    pub fn enqueue(&mut self, data: &[u8], key: i32, guaranteed: bool, now_ms: i64) -> Reason {
        if self.closed {
            return Reason::None;
        }
        let guaranteed = guaranteed || key == 0;
        let replace = self.keys.get(&key).copied();
        let guaranteed = guaranteed
            || replace.is_some_and(|index| {
                self.slots[index]
                    .as_ref()
                    .is_some_and(|node| node.frame.guaranteed)
            });
        let replaced_len = replace
            .map(|index| self.slots[index].as_ref().map_or(0, |n| n.frame.data.len()))
            .unwrap_or(0);
        let in_flight = usize::from(self.inflight.is_some());
        let mut next_bytes = self.bytes - replaced_len as i64 + data.len() as i64;
        let mut next_count = self.count + in_flight + usize::from(replace.is_none());
        // Shed only non-guaranteed, unsent entries. Guaranteed traffic either
        // survives or retires the peer; it is never silently discarded.
        while next_bytes > self.max_bytes || next_count > self.max_entries {
            let mut drop = self.head;
            while let Some(index) = drop {
                let node = self.slots[index].as_ref().expect("linked slot");
                if Some(index) == replace || node.frame.guaranteed {
                    drop = node.next;
                } else {
                    break;
                }
            }
            let Some(index) = drop else {
                if !guaranteed {
                    let class = class_of(key, false);
                    self.receipts.shed[class] += 1;
                    self.receipts.dropped_frames += 1;
                    self.receipts.dropped_bytes += wire_length(data.len());
                }
                return if guaranteed {
                    Reason::QueueHardCap
                } else {
                    Reason::None
                };
            };
            let frame = self.unlink(index);
            if frame.key != 0 {
                self.keys.remove(&frame.key);
            }
            let class = class_of(frame.key, frame.guaranteed);
            self.receipts.shed[class] += 1;
            self.receipts.dropped_frames += 1;
            self.receipts.dropped_bytes += wire_length(frame.data.len());
            self.bytes -= frame.data.len() as i64;
            next_bytes -= frame.data.len() as i64;
            next_count -= 1;
            let mut buffer = frame.data;
            buffer.clear();
            self.release(buffer);
        }
        let since = replace
            .and_then(|index| self.slots[index].as_ref().map(|node| node.frame.since))
            .unwrap_or(now_ms);
        let mut buffer = self.rent(data.len());
        buffer.extend_from_slice(data);
        let frame = Frame {
            data: buffer,
            key,
            guaranteed,
            since,
        };
        if let Some(index) = replace {
            let class = class_of(
                key,
                self.slots[index]
                    .as_ref()
                    .expect("replace slot")
                    .frame
                    .guaranteed,
            );
            self.receipts.coalesced[class] += 1;
            let old = &mut self.slots[index].as_mut().expect("replace slot").frame;
            let mut previous = std::mem::replace(old, frame);
            previous.data.clear();
            self.release(previous.data);
        } else {
            let index = self.push_back(frame);
            if key != 0 {
                self.keys.insert(key, index);
            }
        }
        self.bytes = next_bytes;
        Reason::None
    }
    /// `WebSocketSendQueue.Take` (`WebSocketSendQueue.cs:54-59`): move the head
    /// frame into the single in-flight slot. Returns false when closed or empty.
    pub fn take(&mut self) -> bool {
        if self.closed {
            return false;
        }
        let Some(index) = self.head else {
            return false;
        };
        let frame = self.unlink(index);
        if frame.key != 0 {
            self.keys.remove(&frame.key);
        }
        self.inflight = Some(frame);
        true
    }
    /// The in-flight frame's payload, key and guarantee (the writer's borrow).
    pub fn inflight(&self) -> Option<(&[u8], i32, bool)> {
        self.inflight
            .as_ref()
            .map(|f| (f.data.as_slice(), f.key, f.guaranteed))
    }
    /// `WebSocketSendQueue.Complete` (`WebSocketSendQueue.cs:60`).
    pub fn complete(&mut self) {
        if let Some(frame) = self.inflight.take() {
            self.bytes -= frame.data.len() as i64;
            let mut buffer = frame.data;
            buffer.clear();
            self.release(buffer);
        }
    }
    /// `WebSocketSendQueue.Sample` (`WebSocketSendQueue.cs:61-72`).
    pub fn sample(&self, now_ms: i64) -> Sample {
        let mut ordered = 0;
        let mut stream = 0;
        let mut age = 0;
        let mut index = self.head;
        while let Some(at) = index {
            let node = self.slots[at].as_ref().expect("linked slot");
            observe(&node.frame, &mut ordered, &mut stream, &mut age, now_ms);
            index = node.next;
        }
        if let Some(frame) = self.inflight.as_ref() {
            observe(frame, &mut ordered, &mut stream, &mut age, now_ms);
        }
        Sample {
            ordered,
            stream,
            bytes: self.bytes,
            age_ms: age,
        }
    }
    /// `WebSocketSendQueue.Storage` (`WebSocketSendQueue.cs:73`).
    pub fn storage(&self) -> (i64, usize) {
        (
            self.bytes,
            self.count + usize::from(self.inflight.is_some()),
        )
    }
    /// `WebSocketSendQueue.Close` (`WebSocketSendQueue.cs:74`).
    pub fn close(&mut self) {
        self.closed = true;
        let mut index = self.head;
        while let Some(at) = index {
            let node = self.slots[at].take().expect("linked slot");
            index = node.next;
            let mut buffer = node.frame.data;
            buffer.clear();
            self.release(buffer);
        }
        self.slots.clear();
        self.free.clear();
        self.head = None;
        self.tail = None;
        self.count = 0;
        self.keys.clear();
        if let Some(frame) = self.inflight.take() {
            let mut buffer = frame.data;
            buffer.clear();
            self.release(buffer);
        }
        self.bytes = 0;
    }
    pub fn is_closed(&self) -> bool {
        self.closed
    }
    pub fn receipts(&self) -> QueueReceipts {
        self.receipts
    }
}
fn observe(frame: &Frame, ordered: &mut usize, stream: &mut usize, age: &mut i64, now_ms: i64) {
    if frame.key == 0 {
        *ordered += 1;
    } else {
        *stream += 1;
    }
    if frame.guaranteed {
        *age = (*age).max(now_ms - frame.since);
    }
}

/// What one receive turn produced (`ReadLoop`'s inner loop, one receive).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Turn {
    /// A capped message was assembled and is ready to deliver.
    Message,
    /// A chunk of a not-yet-final message was consumed (C# calls receive again).
    Partial,
    /// No bytes are ready now; the caller returns to its readiness poll.
    Waiting,
    /// The peer closed during the turn; [`Peer::reason`] names why.
    Closed,
}

/// One frame-parse step inside a receive.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Step {
    NeedBytes,
    /// Unmasked client frame: abort without a WebSocket close frame.
    MaskViolation,
    /// Protocol violation: answer with a 1002 close frame, then abort.
    ProtocolViolation,
    Control,
    PeerClose {
        code: Option<u16>,
        length: usize,
    },
    Chunk {
        first: bool,
        last: bool,
        text: bool,
    },
}

/// The peer's own close frame contents (recorded for receipts: C# aborts the
/// socket instead of echoing it, `WebSocketServerTransport.cs:223`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct CloseFrame {
    pub code: Option<u16>,
    pub payload_len: usize,
}

/// What the writer did in one call (`WriteLoop`, `WebSocketServerTransport.cs:236-272`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum WriteOutcome {
    /// The queue is empty: the writer waits for the ready signal.
    Idle,
    /// One frame completed on the wire ([`Peer::written`] advanced).
    Sent,
    /// The socket did not accept the rest of the current frame; retry next turn.
    Pending,
    /// Flush-then-close wrote the final close frame and shut the peer down.
    FlushClosed,
    /// The peer closed during the write ([`Peer::reason`] names why).
    Closed,
}

/// One WebSocket peer: the framing/queue slice owned by a single writer.
pub struct Peer {
    stream: TcpStream,
    settings: Settings,
    queue: SendQueue,
    attached_ms: i64,
    authenticated: bool,
    human: bool,
    closed: bool,
    flush: bool,
    stop: bool,
    reason: Reason,
    cause: Option<&'static str>,
    /// Staging bytes read from the socket but not yet framed.
    rx: Vec<u8>,
    rx_at: usize,
    /// Assembly buffer (`ArrayPool<byte>.Shared.Rent(maximum + 1)` in C#).
    asm: Vec<u8>,
    used: usize,
    header: Option<Header>,
    remaining: u64,
    payload_at: usize,
    control: [u8; 125],
    control_len: usize,
    fragments: usize,
    in_message: bool,
    start_ms: i64,
    receive_deadline_ms: Option<i64>,
    /// The current receive's deadline is armed (a wait is in progress).
    armed: bool,
    fragment_pending: bool,
    deadline_fired: bool,
    close_frame: Option<CloseFrame>,
    /// The frame currently being written, framed in place (reused buffer).
    outgoing: Vec<u8>,
    outgoing_at: usize,
    outgoing_payload: usize,
    outgoing_key: i32,
    outgoing_since_ms: i64,
    /// `Stop.CancelAfter(min(2, sendTimeout))` after the final close frame
    /// (`WebSocketServerTransport.cs:257`): the peer is retired at this deadline.
    flush_deadline_ms: Option<i64>,
    writer_finished: bool,
    written: i64,
    enqueued: i64,
    delivered: usize,
    messages: usize,
    sends: u64,
    queue_bytes_high_water: i64,
    queue_entries_high_water: usize,
}

/// Receive/queue/send counters of one peer (`EgressAccounting`'s ws window plus
/// `ReliableTelemetry`'s coalesced/shed classes).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Counters {
    pub sends: u64,
    pub sent_bytes: i64,
    pub drops: u64,
    pub dropped_bytes: i64,
    pub coalesced: [u64; 4],
    pub shed: [u64; 4],
}
impl Peer {
    /// Adopt an upgraded socket. `attached_ms` is the C# `Peer.Accepted` stamp
    /// (`WebSocketServerTransport.cs:149`) that bounds the pre-logon timeout.
    pub fn new(stream: TcpStream, settings: Settings, attached_ms: i64) -> io::Result<Self> {
        stream.set_nonblocking(true)?;
        let cap = settings
            .inbound_message_cap
            .min(settings.server_inbound_max_frame);
        Ok(Self {
            stream,
            queue: SendQueue::new(&settings),
            settings,
            attached_ms,
            authenticated: false,
            human: false,
            closed: false,
            flush: false,
            stop: false,
            reason: Reason::None,
            cause: None,
            rx: Vec::with_capacity(RECEIVE_CHUNK),
            rx_at: 0,
            asm: vec![0u8; cap + 1],
            used: 0,
            header: None,
            remaining: 0,
            payload_at: 0,
            control: [0u8; 125],
            control_len: 0,
            fragments: 0,
            in_message: false,
            start_ms: 0,
            receive_deadline_ms: None,
            armed: false,
            fragment_pending: false,
            deadline_fired: false,
            close_frame: None,
            outgoing: Vec::with_capacity(64),
            outgoing_at: 0,
            outgoing_payload: 0,
            outgoing_key: 0,
            outgoing_since_ms: 0,
            flush_deadline_ms: None,
            writer_finished: false,
            written: 0,
            enqueued: 0,
            delivered: 0,
            messages: 0,
            sends: 0,
            queue_bytes_high_water: 0,
            queue_entries_high_water: 0,
        })
    }
    pub fn is_closed(&self) -> bool {
        self.closed
    }
    pub fn reason(&self) -> Reason {
        self.reason
    }
    /// `Egress.RecordTransportDisconnect(..., metricCause)` (`:304`).
    pub fn cause(&self) -> Option<&'static str> {
        self.cause
    }
    pub fn is_flushing(&self) -> bool {
        self.flush
    }
    pub fn close_frame(&self) -> Option<CloseFrame> {
        self.close_frame
    }
    pub fn total_written(&self) -> i64 {
        self.written
    }
    pub fn total_enqueued(&self) -> i64 {
        self.enqueued
    }
    pub fn messages(&self) -> usize {
        self.messages
    }
    /// Messages delivered by this peer (`_site.OnReceive` count).
    pub fn delivered(&self) -> usize {
        self.delivered
    }
    pub fn is_human(&self) -> bool {
        self.human
    }
    pub fn receipts(&self) -> QueueReceipts {
        self.queue.receipts()
    }
    /// `EgressAccounting`'s ws window plus the reliable-class receipts.
    pub fn counters(&self) -> Counters {
        let receipts = self.queue.receipts();
        Counters {
            sends: self.sends,
            sent_bytes: self.written,
            drops: receipts.dropped_frames,
            dropped_bytes: receipts.dropped_bytes,
            coalesced: receipts.coalesced,
            shed: receipts.shed,
        }
    }
    /// `EgressAccounting.ObserveTransportQueue` high-water since the last drain.
    pub fn take_high_water(&mut self) -> (i64, usize) {
        let water = (self.queue_bytes_high_water, self.queue_entries_high_water);
        self.queue_bytes_high_water = 0;
        self.queue_entries_high_water = 0;
        water
    }
    /// The peer's disconnect receipt (`DrainTransportWindows` naming: a deadline
    /// cause becomes `IdleTimeout`/`FragmentTimeout`, else the reason name).
    pub fn disconnect(&self) -> Option<(&'static str, u64)> {
        if !self.closed || self.reason == Reason::None {
            return None;
        }
        let name = match self.cause {
            Some("fragment") => "FragmentTimeout",
            Some("idle") => "IdleTimeout",
            _ => self.reason.name(),
        };
        Some((name, 1))
    }
    pub fn storage(&self) -> (i64, usize) {
        self.queue.storage()
    }
    pub fn sample(&self, now_ms: i64) -> Sample {
        self.queue.sample(now_ms)
    }
    /// `SetPeerHuman` (`:324`).
    pub fn set_human(&mut self, human: bool) {
        self.human = human;
    }
    /// `MarkPeerAuthenticated` (`:325-335`): an expired peer is retired instead.
    pub fn mark_authenticated(&mut self, now_ms: i64) {
        if self.closed {
            return;
        }
        if !self.authenticated
            && now_ms - self.attached_ms >= self.settings.authentication_timeout_ms
        {
            self.close(Reason::PreLogonTimeout, None);
            return;
        }
        self.authenticated = true;
    }
    fn cap(&self) -> usize {
        let maximum = self
            .settings
            .inbound_message_cap
            .min(self.settings.server_inbound_max_frame);
        if self.authenticated {
            maximum
        } else {
            maximum.min(self.settings.pre_logon_max_message_bytes)
        }
    }
    /// `WebSocketServerTransport.Enqueue` (`:350-365`): an enqueue that hits the
    /// guaranteed hard cap retires the peer; `_enqueued` counts offered bytes.
    pub fn enqueue(&mut self, data: &[u8], key: i32, guaranteed: bool, now_ms: i64) -> Reason {
        if self.closed || self.flush {
            return Reason::None;
        }
        self.enqueued += wire_length(data.len());
        let reason = self.queue.enqueue(data, key, guaranteed, now_ms);
        // `Egress?.ObserveTransportQueue("ws", storage.Bytes, storage.Entries)`.
        let (bytes, entries) = self.queue.storage();
        self.queue_bytes_high_water = self.queue_bytes_high_water.max(bytes);
        self.queue_entries_high_water = self.queue_entries_high_water.max(entries);
        if reason != Reason::None {
            self.close(reason, None);
        }
        reason
    }
    /// `IServerTransport.Send` (`:347`): ordered guaranteed one-shot.
    pub fn send(&mut self, data: &[u8], now_ms: i64) -> Reason {
        self.enqueue(data, 0, true, now_ms)
    }
    /// `SendCoalescing` (`:348`).
    pub fn send_coalescing(&mut self, data: &[u8], key: i32, now_ms: i64) -> Reason {
        self.enqueue(data, key, false, now_ms)
    }
    /// `SendGuaranteedCoalescing` (`:349`).
    pub fn send_guaranteed_coalescing(&mut self, data: &[u8], key: i32, now_ms: i64) -> Reason {
        self.enqueue(data, key, true, now_ms)
    }
    /// `ClosePeerAfterFlush` (`:337-346`): the same writer sends the final close
    /// frame after every queued data frame.
    pub fn close_after_flush(&mut self, now_ms: i64) {
        let _ = now_ms;
        if self.closed {
            return;
        }
        self.flush = true;
    }
    /// `Close` (`:294-307`): first close wins; flush turns a read error into a
    /// clean shutdown; the socket is aborted without a close frame.
    pub fn close(&mut self, reason: Reason, cause: Option<&'static str>) {
        self.finish(reason, cause, true);
    }
    /// The managed stack's protocol-error answer: a 1002 close frame is on the
    /// wire, the peer is retired, and the descriptor stays open until the client
    /// closes (Kestrel aborts the pipe, not the readable socket).
    fn protocol_violation(&mut self) {
        let mut close = [0u8; 4];
        close[0] = 0x80 | OPCODE_CLOSE;
        close[1] = 2;
        close[2..4].copy_from_slice(&CLOSE_PROTOCOL_ERROR.to_be_bytes());
        let _ = self.stream.write_all(&close);
        self.finish(Reason::ReadErrorOrEof, None, false);
    }
    fn finish(&mut self, reason: Reason, cause: Option<&'static str>, shutdown: bool) {
        if self.closed {
            return;
        }
        let cause = cause.or_else(|| {
            if reason == Reason::ReadErrorOrEof
                && self.deadline_fired
                && !self.stop
                && self.fragment_pending
            {
                Some("fragment")
            } else if reason == Reason::ReadErrorOrEof && self.deadline_fired && !self.stop {
                Some("idle")
            } else {
                None
            }
        });
        self.closed = true;
        self.queue.close();
        let reason = if self.flush && reason == Reason::ReadErrorOrEof {
            Reason::Shutdown
        } else {
            reason
        };
        self.reason = reason;
        self.cause = cause;
        self.stop = true;
        if shutdown {
            let _ = self.stream.shutdown(Shutdown::Both);
        }
    }
    /// `MonitorPeer` interval (`:279`): `clamp(min(auth, age)/4, .05, 1)` seconds.
    pub fn monitor_interval_ms(&self) -> i64 {
        let base = self
            .settings
            .authentication_timeout_ms
            .min(self.settings.max_guaranteed_age_ms);
        ((base as f64 / 4.0).clamp(50.0, 1_000.0)) as i64
    }
    /// `MonitorPeer` (`:273-293`): pre-logon expiry, then the guaranteed-age floor.
    pub fn monitor(&mut self, now_ms: i64) {
        if self.closed {
            return;
        }
        // After the final close frame the writer stopped; `Stop.CancelAfter`
        // retires the peer at the flush deadline (`:257`).
        if let Some(deadline) = self.flush_deadline_ms
            && now_ms >= deadline
        {
            self.close(Reason::ReadErrorOrEof, None);
            return;
        }
        if self.flush {
            return;
        }
        if !self.authenticated
            && now_ms - self.attached_ms >= self.settings.authentication_timeout_ms
        {
            self.close(Reason::PreLogonTimeout, None);
            return;
        }
        if self.queue.sample(now_ms).age_ms >= self.settings.max_guaranteed_age_ms {
            self.close(Reason::NoWriteProgress, None);
        }
    }
    /// The next deadline the caller's timer turn must service.
    pub fn next_deadline_ms(&self) -> Option<i64> {
        if self.closed {
            return None;
        }
        self.receive_deadline_ms
    }
    /// Receive deadline expiry (`OperationCanceledException` at
    /// `WebSocketServerTransport.cs:214-215`): the cause names the wait.
    pub fn receive_timed_out(&mut self, now_ms: i64) {
        if self.closed || !self.armed {
            return;
        }
        let Some(deadline) = self.receive_deadline_ms else {
            return;
        };
        if now_ms < deadline {
            return;
        }
        self.deadline_fired = true;
        self.close(Reason::ReadErrorOrEof, None);
    }
    /// One readiness turn: service receives until a message is delivered, a
    /// fragment chunk is consumed, or the socket has nothing ready.
    pub fn read_ready(
        &mut self,
        mut clock: impl FnMut() -> i64,
        mut deliver: impl FnMut(&[u8]),
    ) -> Turn {
        if self.closed || self.stop {
            return Turn::Closed;
        }
        loop {
            match self.receive_turn(&mut clock) {
                Turn::Partial => continue,
                Turn::Message => {
                    let now = clock();
                    // `if (!IsPeerClosed(peer.Id)) _site.OnReceive(...)` (`:230`):
                    // a flushing or expired peer never delivers.
                    if !self.authenticated
                        && now - self.attached_ms >= self.settings.authentication_timeout_ms
                    {
                        self.close(Reason::PreLogonTimeout, None);
                        return Turn::Closed;
                    }
                    if !self.flush {
                        deliver(&self.asm[..self.used]);
                        self.delivered += 1;
                        self.messages += 1;
                    }
                    self.used = 0;
                    self.fragments = 0;
                    self.in_message = false;
                    self.arm(now);
                    return Turn::Message;
                }
                other => return other,
            }
        }
    }
    fn arm(&mut self, now_ms: i64) {
        let limit = self.settings.idle_timeout_ms;
        self.fragment_pending = false;
        self.receive_deadline_ms = Some(now_ms + limit);
        self.armed = true;
    }
    /// One receive: arm the deadline, then consume exactly one data chunk (or a
    /// complete message), mirroring the C# inner loop body. The deadline is armed
    /// once per receive (`CancellationTokenSource.CancelAfter`); a waiting poll
    /// that has not consumed a chunk keeps the same absolute deadline.
    fn receive_turn(&mut self, clock: &mut impl FnMut() -> i64) -> Turn {
        let now = clock();
        let cap = self.cap();
        if !self.armed {
            let limit = if self.fragments == 0 {
                self.settings.idle_timeout_ms
            } else {
                self.settings
                    .fragment_progress_timeout_ms
                    .min(self.settings.message_timeout_ms - (now - self.start_ms))
            };
            if limit <= 0 {
                // `seconds <= 0` (`:205`): the whole-message deadline elapsed.
                self.close(Reason::ProtocolError, Some("fragment"));
                return Turn::Closed;
            }
            self.fragment_pending = self.fragments != 0;
            self.receive_deadline_ms = Some(now + limit);
            self.armed = true;
        }
        loop {
            match self.step(cap) {
                Step::NeedBytes => match self.fill() {
                    Ok(0) => {
                        // EOF ends the read loop; the default cause applies.
                        self.close(Reason::ReadErrorOrEof, None);
                        return Turn::Closed;
                    }
                    Ok(_) => continue,
                    Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                        return Turn::Waiting;
                    }
                    Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                    Err(_) => {
                        self.close(Reason::ReadErrorOrEof, None);
                        return Turn::Closed;
                    }
                },
                Step::MaskViolation => {
                    // Kestrel's managed WebSocket surfaces an unmasked client
                    // frame as a protocol error once the following bytes arrive;
                    // it answers with the same 1002 close frame and ReadErrorOrEof
                    // (unit-tested; the frame's surfacing is data-dependent).
                    self.protocol_violation();
                    return Turn::Closed;
                }
                Step::ProtocolViolation => {
                    self.protocol_violation();
                    return Turn::Closed;
                }
                Step::Control => continue,
                Step::PeerClose { code, length } => {
                    self.close_frame = Some(CloseFrame {
                        code,
                        payload_len: length,
                    });
                    self.close(Reason::ReadErrorOrEof, None);
                    return Turn::Closed;
                }
                Step::Chunk { first, last, text } => {
                    // A chunk ends this receive: the next one arms a fresh deadline.
                    self.armed = false;
                    let now_ms = clock();
                    if !self.authenticated
                        && now_ms - self.attached_ms >= self.settings.authentication_timeout_ms
                    {
                        self.close(Reason::PreLogonTimeout, None);
                        return Turn::Closed;
                    }
                    if !first && now_ms - self.start_ms >= self.settings.message_timeout_ms {
                        self.close(Reason::ProtocolError, Some("fragment"));
                        return Turn::Closed;
                    }
                    if first {
                        self.start_ms = now_ms;
                    }
                    if text {
                        self.close(Reason::ProtocolError, None);
                        return Turn::Closed;
                    }
                    self.fragments += 1;
                    if self.fragments > self.settings.max_fragments {
                        self.close(Reason::ProtocolError, None);
                        return Turn::Closed;
                    }
                    if self.used > cap {
                        self.close(Reason::ProtocolError, None);
                        return Turn::Closed;
                    }
                    if last {
                        if self.header.is_none() {
                            self.in_message = false;
                        }
                        return Turn::Message;
                    }
                    self.in_message = true;
                    return Turn::Partial;
                }
            }
        }
    }
    /// Read more bytes from the socket into the staging buffer.
    fn fill(&mut self) -> io::Result<usize> {
        let mut buffer = [0u8; RECEIVE_CHUNK];
        let count = self.stream.read(&mut buffer)?;
        if count == 0 {
            return Ok(0);
        }
        self.rx.extend_from_slice(&buffer[..count]);
        Ok(count)
    }
    fn compact(&mut self) {
        if self.rx_at == self.rx.len() {
            self.rx.clear();
            self.rx_at = 0;
        } else if self.rx_at >= RECEIVE_CHUNK {
            self.rx.drain(..self.rx_at);
            self.rx_at = 0;
        }
    }
    /// Consume the next parse step: header, control payload or one data chunk
    /// bounded by `Math.Min(4096, cap + 1 - used)` (`:212`).
    fn step(&mut self, cap: usize) -> Step {
        if self.header.is_none() {
            let available = &self.rx[self.rx_at..];
            match parse_header(available) {
                HeaderRead::Incomplete => return Step::NeedBytes,
                HeaderRead::MaskRequired => return Step::MaskViolation,
                HeaderRead::Invalid => return Step::ProtocolViolation,
                HeaderRead::Complete(header) => {
                    // RFC 6455 fragmentation sequencing; the managed stack throws
                    // on a continuation without a message or a new data frame inside one.
                    if header.opcode == OPCODE_CONTINUATION && !self.in_message {
                        return Step::ProtocolViolation;
                    }
                    if (header.opcode == OPCODE_TEXT || header.opcode == OPCODE_BINARY)
                        && self.in_message
                    {
                        return Step::ProtocolViolation;
                    }
                    self.rx_at += header.header_len;
                    self.remaining = header.len;
                    self.payload_at = 0;
                    if header.opcode >= OPCODE_CLOSE {
                        self.control_len = 0;
                    }
                    self.header = Some(header);
                }
            }
        }
        let header = self.header.expect("header parsed");
        let available = self.rx.len() - self.rx_at;
        if header.opcode >= OPCODE_CLOSE {
            let need = header.len as usize - self.control_len;
            let take = need.min(available);
            let start = self.control_len;
            self.control[start..start + take]
                .copy_from_slice(&self.rx[self.rx_at..self.rx_at + take]);
            unmask(
                &mut self.control[start..start + take],
                header.mask,
                self.payload_at,
            );
            self.control_len += take;
            self.payload_at += take;
            self.rx_at += take;
            self.compact();
            if self.control_len < need {
                return Step::NeedBytes;
            }
            self.header = None;
            return match header.opcode {
                OPCODE_PING => {
                    let mut pong = [0u8; 2 + 125];
                    let length = self.control_len;
                    pong[0] = 0x80 | OPCODE_PONG;
                    pong[1] = length as u8;
                    pong[2..2 + length].copy_from_slice(&self.control[..length]);
                    // The managed server stack answers a ping immediately, outside
                    // the application queue; a failed write ends the peer.
                    if self.stream.write_all(&pong[..2 + length]).is_err() {
                        self.close(Reason::SendError, None);
                    }
                    Step::Control
                }
                OPCODE_PONG => Step::Control,
                _ => {
                    let code = if self.control_len >= 2 {
                        Some(u16::from_be_bytes([self.control[0], self.control[1]]))
                    } else {
                        None
                    };
                    Step::PeerClose {
                        code,
                        length: self.control_len,
                    }
                }
            };
        }
        let remaining = self.remaining as usize;
        if remaining == 0 {
            self.header = None;
            self.compact();
            return Step::Chunk {
                first: self.fragments == 0,
                last: header.fin,
                text: header.opcode == OPCODE_TEXT,
            };
        }
        let wanted = (cap + 1 - self.used).clamp(1, RECEIVE_CHUNK);
        let take = remaining.min(wanted).min(available);
        if take == 0 {
            return Step::NeedBytes;
        }
        let at = self.rx_at;
        let used = self.used;
        self.asm[used..used + take].copy_from_slice(&self.rx[at..at + take]);
        unmask(
            &mut self.asm[used..used + take],
            header.mask,
            self.payload_at,
        );
        self.used += take;
        self.payload_at += take;
        self.remaining -= take as u64;
        self.rx_at += take;
        let frame_done = self.remaining == 0;
        if frame_done {
            self.header = None;
        }
        self.compact();
        Step::Chunk {
            first: self.fragments == 0,
            last: frame_done && header.fin,
            text: header.opcode == OPCODE_TEXT,
        }
    }
    /// One writer turn (`WriteLoop`, `:236-272`): complete the frame already in
    /// flight, else take one, send it, count it and complete it.
    pub fn write_ready(&mut self, now_ms: i64) -> WriteOutcome {
        if self.closed || self.stop {
            return WriteOutcome::Closed;
        }
        if self.writer_finished {
            return WriteOutcome::Idle;
        }
        loop {
            if self.outgoing_at < self.outgoing.len() {
                match self.flush_outgoing(now_ms) {
                    Ok(true) => {}
                    Ok(false) => return WriteOutcome::Pending,
                    Err(WriteError::Timeout) => {
                        self.close(Reason::SendTimeout, None);
                        return WriteOutcome::Closed;
                    }
                    Err(WriteError::Socket) => {
                        self.close(Reason::SendError, None);
                        return WriteOutcome::Closed;
                    }
                }
                let flush_was_close = self.outgoing_key == i32::MIN;
                if !flush_was_close {
                    // `Egress?.RecordFedPacket(..., Sent)` + `_written` (`:264-265`):
                    // the flush-then-close frame is not egress traffic.
                    self.written += wire_length(self.outgoing_payload);
                    self.sends += 1;
                }
                self.queue.complete();
                self.outgoing.clear();
                self.outgoing_at = 0;
                if flush_was_close {
                    // `Stop.CancelAfter(min(2, SendTimeoutSeconds))`; the handler's
                    // finally turns the read cancellation into `Shutdown`
                    // (`WebSocketServerTransport.cs:254-258,302`). The socket stays
                    // open until that deadline, and deliveries are already gated by
                    // `IsPeerClosed` because `Flush` is set.
                    self.flush_deadline_ms =
                        Some(now_ms + 2_000.min(self.settings.send_timeout_ms));
                    self.writer_finished = true;
                    return WriteOutcome::FlushClosed;
                }
                return WriteOutcome::Sent;
            }
            if !self.queue.take() {
                if !self.flush {
                    return WriteOutcome::Idle;
                }
                // Flush-then-close sends the final close frame on the same writer.
                encode_frame(
                    &mut self.outgoing,
                    true,
                    OPCODE_CLOSE,
                    &[(CLOSE_NORMAL >> 8) as u8, (CLOSE_NORMAL & 0xFF) as u8],
                );
                self.outgoing_at = 0;
                self.outgoing_payload = 2;
                self.outgoing_key = i32::MIN;
                continue;
            }
            let (key, _guaranteed) = {
                let (payload, key, guaranteed) = self.queue.inflight().expect("taken frame");
                encode_frame(&mut self.outgoing, true, OPCODE_BINARY, payload);
                (key, guaranteed)
            };
            self.outgoing_at = 0;
            self.outgoing_payload = self.outgoing.len() - self.header_overhead();
            self.outgoing_key = key;
            self.outgoing_since_ms = now_ms;
        }
    }
    fn header_overhead(&self) -> usize {
        match self.outgoing[1] {
            126 => 4,
            127 => 10,
            _ => 2,
        }
    }
    fn flush_outgoing(&mut self, now_ms: i64) -> Result<bool, WriteError> {
        if now_ms - self.outgoing_since_ms >= self.settings.send_timeout_ms {
            // `SendAsync(..., timeout.Token)` (`WebSocketServerTransport.cs:260-263`).
            return Err(WriteError::Timeout);
        }
        while self.outgoing_at < self.outgoing.len() {
            match self.stream.write(&self.outgoing[self.outgoing_at..]) {
                Ok(0) => return Err(WriteError::Socket),
                Ok(count) => self.outgoing_at += count,
                Err(error) if error.kind() == io::ErrorKind::WouldBlock => return Ok(false),
                Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                Err(_) => return Err(WriteError::Socket),
            }
        }
        Ok(true)
    }
    /// Test seam mirroring the C# `BeforeWriteForTesting` gate
    /// (`WebSocketServerTransport.cs:34-36`): move the head frame into the
    /// in-flight slot and frame it, but put no byte on the wire.
    pub fn hold(&mut self, now_ms: i64) -> bool {
        if self.closed || self.stop || self.outgoing_at < self.outgoing.len() {
            return false;
        }
        if !self.queue.take() {
            return false;
        }
        let (key, _guaranteed) = {
            let (payload, key, guaranteed) = self.queue.inflight().expect("taken frame");
            encode_frame(&mut self.outgoing, true, OPCODE_BINARY, payload);
            (key, guaranteed)
        };
        self.outgoing_at = 0;
        self.outgoing_payload = self.outgoing.len() - self.header_overhead();
        self.outgoing_key = key;
        self.outgoing_since_ms = now_ms;
        true
    }
    /// Release the seam: send the held frame and then continue until idle.
    pub fn resume(&mut self, now_ms: i64) -> WriteOutcome {
        let mut outcome = self.write_ready(now_ms);
        if outcome == WriteOutcome::Idle {
            outcome = WriteOutcome::Sent;
        }
        outcome
    }
}

enum WriteError {
    Timeout,
    Socket,
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::net::TcpListener;
    use std::time::Duration;

    /// Masked client frame (`RFC 6455 §5.3`), fixed mask for determinism.
    fn frame(fin: bool, opcode: u8, payload: &[u8]) -> Vec<u8> {
        let mask = [0x12u8, 0x34, 0x56, 0x78];
        let mut out = Vec::new();
        out.push(if fin { 0x80 } else { 0 } | opcode);
        match payload.len() {
            n if n < 126 => out.push(0x80 | n as u8),
            n if n <= u16::MAX as usize => {
                out.push(0x80 | 126);
                out.extend_from_slice(&(n as u16).to_be_bytes());
            }
            n => {
                out.push(0x80 | 127);
                out.extend_from_slice(&(n as u64).to_be_bytes());
            }
        }
        out.extend_from_slice(&mask);
        for (index, byte) in payload.iter().enumerate() {
            out.push(byte ^ mask[index & 3]);
        }
        out
    }

    /// One loopback peer plus the client end of the socket.
    fn pair(settings: Settings) -> (Peer, TcpStream) {
        let listener = TcpListener::bind(("127.0.0.1", 0)).expect("bind");
        let client = TcpStream::connect(listener.local_addr().expect("addr")).expect("connect");
        let (server, _) = listener.accept().expect("accept");
        client
            .set_read_timeout(Some(Duration::from_millis(2000)))
            .ok();
        (Peer::new(server, settings, 0).expect("peer"), client)
    }

    fn read_all(peer: &mut Peer, clock: &mut impl FnMut() -> i64) -> Vec<Vec<u8>> {
        let mut delivered = Vec::new();
        for _ in 0..8 {
            let turn = peer.read_ready(&mut *clock, |message| delivered.push(message.to_vec()));
            if turn != Turn::Message {
                break;
            }
        }
        delivered
    }

    fn drain(client: &mut TcpStream) -> Vec<u8> {
        let mut all = Vec::new();
        let mut buffer = [0u8; 512];
        loop {
            match client.read(&mut buffer) {
                Ok(0) => break,
                Ok(count) => all.extend_from_slice(&buffer[..count]),
                Err(_) => break,
            }
        }
        all
    }

    #[test]
    fn header_accepts_masked_binary_and_rejects_violations() {
        let bytes = frame(true, OPCODE_BINARY, b"abc");
        match parse_header(&bytes) {
            HeaderRead::Complete(header) => {
                assert_eq!(header.opcode, OPCODE_BINARY);
                assert_eq!(header.len, 3);
                assert!(header.fin);
            }
            other => panic!("unexpected {other:?}"),
        }
        // An unmasked client frame is a mask violation (abort, no close frame).
        assert_eq!(
            parse_header(&[0x82, 0x03, b'a', b'b', b'c']),
            HeaderRead::MaskRequired
        );
        // Reserved bits and unknown opcodes are violations.
        assert_eq!(parse_header(&[0x92, 0x80, 0, 0, 0, 0]), HeaderRead::Invalid);
        assert_eq!(parse_header(&[0x8B, 0x80, 0, 0, 0, 0]), HeaderRead::Invalid);
        // Control frames are never fragmented and stay at 125 bytes.
        assert_eq!(parse_header(&[0x09, 0x80, 0, 0, 0, 0]), HeaderRead::Invalid);
        assert_eq!(
            parse_header(&[0x89, 0xFE, 0x01, 0x00, 0, 0, 0, 0]),
            HeaderRead::Invalid
        );
        // A 64-bit length with the high bit set is invalid.
        let mut huge = vec![0x82, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0];
        huge[2] = 0x80;
        huge.extend_from_slice(&[0, 0, 0, 0]);
        assert_eq!(parse_header(&huge), HeaderRead::Invalid);
        // Short buffers are incomplete, not invalid.
        assert_eq!(parse_header(&[0x82]), HeaderRead::Incomplete);
        assert_eq!(parse_header(&[0x82, 0xFE, 0x00]), HeaderRead::Incomplete);
    }

    #[test]
    fn send_queue_is_fifo_for_zero_and_replaces_keyed_in_place() {
        let settings = Settings::default();
        let mut queue = SendQueue::new(&settings);
        assert_eq!(queue.enqueue(b"a", 0, false, 10), Reason::None);
        assert_eq!(queue.enqueue(b"b", 5, false, 11), Reason::None);
        assert_eq!(queue.enqueue(b"c", 6, false, 12), Reason::None);
        // Replacing key 5 keeps its queue position (second) and its age.
        assert_eq!(queue.enqueue(b"wide", 5, false, 99), Reason::None);
        let sample = queue.sample(99);
        assert_eq!(sample.ordered, 1);
        assert_eq!(sample.stream, 2);
        assert_eq!(sample.bytes, 1 + 4 + 1);
        assert!(queue.take());
        assert_eq!(queue.inflight().map(|f| f.0.to_vec()), Some(b"a".to_vec()));
        queue.complete();
        assert!(queue.take());
        assert_eq!(
            queue.inflight().map(|f| f.0.to_vec()),
            Some(b"wide".to_vec())
        );
        queue.complete();
        assert!(queue.take());
        assert_eq!(queue.inflight().map(|f| f.0.to_vec()), Some(b"c".to_vec()));
        queue.complete();
        assert!(!queue.take());
        assert_eq!(queue.receipts().coalesced[CLASS_BEST_EFFORT_STREAM], 1);
    }

    #[test]
    fn replacing_guaranteed_data_never_resets_its_age() {
        let settings = Settings::default();
        let mut queue = SendQueue::new(&settings);
        queue.enqueue(b"old", 7, true, 1_000);
        // Inherits both the guarantee and the original enqueue stamp.
        queue.enqueue(b"new", 7, false, 9_000);
        assert!(queue.take());
        let (payload, key, guaranteed) = queue.inflight().expect("frame");
        assert_eq!(payload, b"new".as_slice());
        assert_eq!(key, 7);
        assert!(guaranteed);
        assert_eq!(queue.sample(9_500).age_ms, 8_500);
        queue.complete();
    }

    #[test]
    fn shed_drops_best_effort_first_and_hard_caps_guaranteed() {
        let settings = Settings {
            max_queued_entries: 2,
            max_queued_bytes: 1_000,
            ..Settings::default()
        };
        let mut queue = SendQueue::new(&settings);
        // One ordered guaranteed one-shot and one best-effort stream entry.
        queue.enqueue(b"g", 0, true, 1);
        queue.enqueue(b"b", 3, false, 2);
        // A third entry (a new key) sheds the best-effort stream frame first,
        // never the ordered one-shot.
        queue.enqueue(b"n", 4, false, 3);
        assert_eq!(queue.receipts().shed[CLASS_BEST_EFFORT_STREAM], 1);
        assert_eq!(queue.storage().1, 2);
        // A guaranteed entry sheds the remaining best-effort stream entry.
        queue.enqueue(b"x", 0, true, 4);
        assert_eq!(queue.receipts().shed[CLASS_BEST_EFFORT_STREAM], 2);
        assert_eq!(queue.storage().1, 2);
        // With only guaranteed entries left, the peer is retired instead.
        assert_eq!(queue.enqueue(b"y", 0, true, 5), Reason::QueueHardCap);
        assert_eq!(queue.receipts().shed, [0, 0, 2, 0]);
        // A best-effort overflow with nothing droppable is silently refused.
        let settings = Settings {
            max_queued_entries: 1,
            ..Settings::default()
        };
        let mut queue = SendQueue::new(&settings);
        queue.enqueue(b"g", 0, true, 1);
        assert_eq!(queue.enqueue(b"s", 9, false, 2), Reason::None);
        assert_eq!(queue.receipts().shed[CLASS_BEST_EFFORT_STREAM], 1);
    }

    #[test]
    fn an_in_flight_frame_is_never_replaced() {
        let settings = Settings {
            max_queued_entries: 8,
            ..Settings::default()
        };
        let mut queue = SendQueue::new(&settings);
        queue.enqueue(b"first", 4, false, 1);
        assert!(queue.take());
        // Key 4 has left the keyed index, so the new frame appends (both send).
        queue.enqueue(b"second", 4, false, 2);
        assert_eq!(queue.receipts().coalesced[CLASS_BEST_EFFORT_STREAM], 0);
        assert_eq!(queue.storage().1, 2);
        assert_eq!(queue.sample(2).stream, 2);
        queue.complete();
        assert!(queue.take());
        assert_eq!(
            queue.inflight().map(|f| f.0.to_vec()),
            Some(b"second".to_vec())
        );
        queue.complete();
        assert_eq!(queue.storage(), (0, 0));
    }

    #[test]
    fn close_empties_the_queue_and_refuses_takes() {
        let settings = Settings::default();
        let mut queue = SendQueue::new(&settings);
        queue.enqueue(b"one", 0, true, 1);
        queue.close();
        assert!(queue.is_closed());
        assert_eq!(queue.storage(), (0, 0));
        assert!(!queue.take());
        assert_eq!(queue.enqueue(b"two", 0, true, 2), Reason::None);
    }

    #[test]
    fn receive_assembles_fragmented_and_ignores_pong() {
        let settings = Settings::default();
        let (mut peer, mut client) = pair(settings);
        client
            .write_all(&frame(false, OPCODE_BINARY, b"abc"))
            .unwrap();
        client.write_all(&frame(true, OPCODE_PONG, b"p")).unwrap();
        client
            .write_all(&frame(true, OPCODE_CONTINUATION, b"def"))
            .unwrap();
        let mut clock = || 1_000;
        assert_eq!(read_all(&mut peer, &mut clock), vec![b"abcdef".to_vec()]);
        assert_eq!(peer.messages(), 1);
    }

    #[test]
    fn ping_during_a_fragmented_message_is_answered_and_assembly_continues() {
        let settings = Settings::default();
        let (mut peer, mut client) = pair(settings);
        client
            .write_all(&frame(false, OPCODE_BINARY, b"head"))
            .unwrap();
        client.write_all(&frame(true, OPCODE_PING, b"pi")).unwrap();
        client
            .write_all(&frame(true, OPCODE_CONTINUATION, b"-tail"))
            .unwrap();
        let mut clock = || 2_000;
        assert_eq!(read_all(&mut peer, &mut clock), vec![b"head-tail".to_vec()]);
        // The managed stack answers the ping outside the application queue.
        assert_eq!(drain(&mut client), vec![0x8A, 0x02, b'p', b'i']);
        assert_eq!(peer.total_written(), 0);
    }

    #[test]
    fn pre_logon_cap_and_authenticated_cap_match_the_oracle() {
        let settings = Settings::default();
        let (mut peer, mut client) = pair(settings);
        // 16 KiB is the pre-logon cap; one more byte is a protocol error.
        let over = vec![0x5Au8; PRE_LOGON_MAX_MESSAGE_BYTES + 1];
        client
            .write_all(&frame(true, OPCODE_BINARY, &over))
            .unwrap();
        let mut clock = || 1_000;
        assert!(read_all(&mut peer, &mut clock).is_empty());
        assert!(peer.is_closed());
        assert_eq!(peer.reason(), Reason::ProtocolError);

        let (mut peer, mut client) = pair(Settings::default());
        peer.mark_authenticated(0);
        let big = vec![0x11u8; 32 * 1024];
        client.write_all(&frame(true, OPCODE_BINARY, &big)).unwrap();
        let mut clock = || 1_000;
        let delivered = read_all(&mut peer, &mut clock);
        assert_eq!(delivered.len(), 1);
        assert_eq!(delivered[0].len(), 32 * 1024);
        assert!(delivered[0].iter().all(|byte| *byte == 0x11));
    }

    #[test]
    fn text_frame_and_unmasked_frame_end_the_peer_with_c_sharp_reasons() {
        let (mut peer, mut client) = pair(Settings::default());
        client.write_all(&frame(true, OPCODE_TEXT, b"hi")).unwrap();
        let mut clock = || 1_000;
        assert!(read_all(&mut peer, &mut clock).is_empty());
        assert_eq!(peer.reason(), Reason::ProtocolError);
        assert_eq!(peer.cause(), None);

        // An unmasked client frame is a protocol violation: the managed stack's
        // 1002 close frame is written and the peer retires with ReadErrorOrEof.
        let (mut peer, mut client) = pair(Settings::default());
        client.write_all(&[0x82, 0x03, b'a', b'b', b'c']).unwrap();
        let mut clock = || 1_000;
        assert!(read_all(&mut peer, &mut clock).is_empty());
        assert_eq!(peer.reason(), Reason::ReadErrorOrEof);
        assert_eq!(peer.cause(), None);
        assert_eq!(drain(&mut client), vec![0x88, 0x02, 0x03, 0xEA]);
    }

    #[test]
    fn fragment_deadline_closes_with_the_fragment_cause() {
        let settings = Settings::default();
        let (mut peer, mut client) = pair(settings);
        client
            .write_all(&frame(false, OPCODE_BINARY, b"part"))
            .unwrap();
        let mut clock = || 1_000;
        peer.read_ready(&mut clock, |_| {});
        let deadline = peer.next_deadline_ms().expect("deadline");
        // A consumed non-final fragment re-arms the fragment-progress deadline
        // `min(FragmentProgressTimeoutSeconds, MessageTimeoutSeconds - elapsed)`.
        assert_eq!(deadline, 1_000 + 5_000);
        client
            .write_all(&frame(false, OPCODE_CONTINUATION, b"half"))
            .unwrap();
        peer.read_ready(&mut clock, |_| {});
        assert_eq!(peer.next_deadline_ms(), Some(1_000 + 5_000));
        peer.receive_timed_out(6_500);
        assert_eq!(peer.reason(), Reason::ReadErrorOrEof);
        assert_eq!(peer.cause(), Some("fragment"));
    }

    #[test]
    fn idle_deadline_names_the_idle_wait() {
        let settings = Settings::default();
        let (mut peer, _client) = pair(settings);
        let mut clock = || 0;
        peer.read_ready(&mut clock, |_| {});
        peer.receive_timed_out(30_000);
        assert_eq!(peer.reason(), Reason::ReadErrorOrEof);
        assert_eq!(peer.cause(), Some("idle"));
    }

    #[test]
    fn whole_message_timeout_is_a_protocol_error_with_the_fragment_cause() {
        let settings = Settings::default();
        let (mut peer, mut client) = pair(settings);
        client
            .write_all(&frame(false, OPCODE_BINARY, b"start"))
            .unwrap();
        let mut clock = || 1_000;
        peer.read_ready(&mut clock, |_| {});
        client
            .write_all(&frame(true, OPCODE_CONTINUATION, b"late"))
            .unwrap();
        let mut clock = || 31_000;
        peer.read_ready(&mut clock, |_| {});
        assert_eq!(peer.reason(), Reason::ProtocolError);
        assert_eq!(peer.cause(), Some("fragment"));
    }

    #[test]
    fn flush_then_close_writes_one_normal_closure_frame_after_the_data() {
        let settings = Settings::default();
        let (mut peer, mut client) = pair(settings);
        peer.send(b"reply", 5);
        assert_eq!(peer.write_ready(5), WriteOutcome::Sent);
        peer.close_after_flush(5);
        assert_eq!(peer.write_ready(5), WriteOutcome::FlushClosed);
        // The final close frame is on the wire; the peer retires at the
        // `Stop.CancelAfter(min(2 s, send timeout))` deadline.
        assert!(!peer.is_closed());
        peer.monitor(5 + 2_000);
        assert_eq!(peer.reason(), Reason::Shutdown);
        // The flush-then-close frame is not egress traffic in C#'s accounting.
        assert_eq!(peer.total_written(), wire_length(5));
        let bytes = drain(&mut client);
        assert_eq!(&bytes[..7], &[0x82, 0x05, b'r', b'e', b'p', b'l', b'y']);
        assert_eq!(&bytes[7..], &[0x88, 0x02, 0x03, 0xE8]);
    }
}
