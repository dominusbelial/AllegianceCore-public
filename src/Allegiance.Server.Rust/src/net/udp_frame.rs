//! RS-H28: single IO-owner ADU2 handshake, packet framing and record assembly.
//! C# UdpTransport.cs:295-549. No sim callbacks, socket worker, retry scheduler,
//! NAT policy or runnable backend. H29 consumes the ACK hooks and peer identity.
//! Native _Utility/Messages.cpp:558-563 supplies guaranteed/nonsequential intent
//! and the 500 ms lifetime; ADU2 cookies and bounds are C# port infrastructure.
mod cookie;
mod records;
pub use records::*;
use std::collections::HashMap;
use std::io::{self, Read};
use std::net::{SocketAddr, SocketAddrV6};

pub const HANDSHAKE_SIZE: usize = 64;
#[derive(Clone, Copy, Debug)]
pub struct Clock {
    pub monotonic_ms: i64,
    pub unix_seconds: i64,
}
/// Entropy is requested only at construction/client hello. Production callers
/// must use an OS source; deterministic providers are an explicit proof seam.
pub trait Entropy {
    fn fill(&mut self, bytes: &mut [u8]) -> io::Result<()>;
}
impl<F: FnMut(&mut [u8]) -> io::Result<()>> Entropy for F {
    fn fill(&mut self, bytes: &mut [u8]) -> io::Result<()> {
        self(bytes)
    }
}
/// Linux OS CSPRNG; no seeded simulation RNG is used for security tokens.
pub struct OsEntropy(std::fs::File);
impl OsEntropy {
    pub fn open() -> io::Result<Self> {
        Ok(Self(std::fs::File::open("/dev/urandom")?))
    }
}
impl Entropy for OsEntropy {
    fn fill(&mut self, bytes: &mut [u8]) -> io::Result<()> {
        self.0.read_exact(bytes)
    }
}
pub fn normalize(ep: SocketAddr) -> SocketAddrV6 {
    match ep {
        SocketAddr::V4(v) => SocketAddrV6::new(v.ip().to_ipv6_mapped(), v.port(), 0, 0),
        SocketAddr::V6(v) => SocketAddrV6::new(*v.ip(), v.port(), 0, v.scope_id()),
    }
}
#[derive(Clone, Debug)]
pub struct Settings {
    pub receive: ReceiveSettings,
    pub max_connections: usize,
    pub max_pending: usize,
    pub max_per_ip: usize,
    pub handshake_timeout_ms: i64,
    pub idle_timeout_ms: i64,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            receive: ReceiveSettings::host(),
            max_connections: 1024,
            max_pending: 256,
            max_per_ip: 64,
            handshake_timeout_ms: 3000,
            idle_timeout_ms: 30000,
        }
    }
}
#[derive(Debug)]
pub enum Event<'a> {
    /// Mark this peer ready on H29's IO owner; the scheduler deduplicates peers.
    Ready {
        peer: u32,
        now: i64,
    },
    Datagram {
        endpoint: SocketAddrV6,
        bytes: &'a [u8],
    },
    Joined {
        peer: u32,
        name: &'a [u8],
    },
    Delivered {
        peer: u32,
        bytes: &'a [u8],
    },
    Dropped {
        peer: u32,
        reason: Refusal,
        code: &'static str,
    },
    /// H29 must process received ACKs before data, as C# Receive does.
    Acknowledged {
        peer: u32,
        packets: &'a [u64],
        now: i64,
    },
    /// H29 owns ACK/retry clocks. A record-complete datagram is eligible here.
    Retained {
        peer: u32,
        packet: u64,
        now: i64,
    },
}
/// Return value is used only for Datagram: false retains piggyback ACKs.
pub trait Sink {
    fn event(&mut self, event: Event<'_>) -> bool;
}
impl<F: FnMut(Event<'_>) -> bool> Sink for F {
    fn event(&mut self, event: Event<'_>) -> bool {
        self(event)
    }
}
/// Mirrors HashSet<ulong>'s bounded slot iteration (deleted slots are reused
/// LIFO). It preserves C# ACK wire order even after a partial drain.
#[derive(Default)]
struct Pending {
    slots: Vec<Option<u64>>,
    free: Vec<usize>,
}
impl Pending {
    fn len(&self) -> usize {
        self.slots.len() - self.free.len()
    }
    fn add(&mut self, id: u64) {
        if self.slots.contains(&Some(id)) {
            return;
        }
        if let Some(i) = self.free.pop() {
            self.slots[i] = Some(id);
        } else {
            self.slots.push(Some(id));
        }
    }
    fn fill(&self, ids: &mut [u64; 64]) -> usize {
        let mut n = 0;
        for id in self.slots.iter().flatten().take(64) {
            ids[n] = *id;
            n += 1;
        }
        n
    }
    fn consume(&mut self, ids: &[u64]) {
        for id in ids {
            if let Some(i) = self.slots.iter().position(|v| *v == Some(*id)) {
                self.slots[i] = None;
                self.free.push(i);
            }
        }
    }
}
pub struct Peer {
    pub id: u32,
    pub endpoint: SocketAddrV6,
    pub token: [u8; 16],
    pub published: bool,
    pub created: i64,
    pub last_receive: i64,
    pub receiver: Receiver,
    pending: Pending,
}
impl Peer {
    pub fn pending_acks(&self) -> impl Iterator<Item = u64> + '_ {
        self.pending.slots.iter().flatten().copied()
    }
}
/// Stateless until a valid confirm. Peer and retired-token limits match C#.
pub struct Host {
    pub settings: Settings,
    secret: [u8; 32],
    peers: Vec<Option<Peer>>,
    free: Vec<usize>,
    endpoints: HashMap<SocketAddrV6, usize>,
    retired: HashMap<[u8; 16], i64>,
    next_id: u32,
    challenge_budget: f64,
    challenge_clock: i64,
    last_sweep: i64,
    send: [u8; MTU],
}
impl Host {
    pub fn new(settings: Settings, clock: Clock, entropy: &mut impl Entropy) -> io::Result<Self> {
        let mut secret = [0; 32];
        entropy.fill(&mut secret)?;
        Ok(Self {
            settings,
            secret,
            peers: Vec::new(),
            free: Vec::new(),
            endpoints: HashMap::new(),
            retired: HashMap::new(),
            next_id: 0,
            challenge_budget: 64.0,
            challenge_clock: clock.monotonic_ms,
            last_sweep: 0,
            send: [0; MTU],
        })
    }
    pub fn peers(&self) -> impl Iterator<Item = &Peer> {
        self.peers.iter().flatten()
    }
    pub fn retired(&self) -> &HashMap<[u8; 16], i64> {
        &self.retired
    }
    pub fn challenge_budget(&self) -> f64 {
        self.challenge_budget
    }
    pub fn next_id(&self) -> u32 {
        self.next_id
    }
    pub fn peer(&self, endpoint: SocketAddrV6) -> Option<&Peer> {
        self.endpoints
            .get(&endpoint)
            .and_then(|i| self.peers[*i].as_ref())
    }
    /// H29 hands established datagrams to its scheduler after admission. Keep
    /// this endpoint/admission registry in step with that owner's publication,
    /// receive clock and retirement; the scheduler already emitted any close and
    /// drop callback. No second ACK queue, delivery or close is generated here.
    pub fn synchronize_scheduled_peer(
        &mut self,
        endpoint: SocketAddrV6,
        active: bool,
        published: bool,
        last_receive: i64,
        clock: Clock,
    ) -> bool {
        let Some(&slot) = self.endpoints.get(&endpoint) else {
            return false;
        };
        if active {
            let p = self.peers[slot].as_mut().unwrap();
            p.published = published;
            p.last_receive = last_receive;
        } else {
            let p = self.peers[slot].take().unwrap();
            self.endpoints.remove(&endpoint);
            self.free.push(slot);
            self.retired.insert(p.token, clock.monotonic_ms + 30000);
        }
        true
    }
    /// H29 supplies unknown-peer introduction/loopback permission. Known peers
    /// bypass that gate as C# CanIntroduce does; established records are ungated.
    pub fn receive(
        &mut self,
        d: &[u8],
        endpoint: SocketAddrV6,
        clock: Clock,
        can_introduce: bool,
        sink: &mut impl Sink,
    ) {
        if d.len() > MTU || d.len() < 8 || d[..4] != MAGIC.to_le_bytes() {
            return;
        }
        let kind = d[4];
        if kind <= 4 {
            if can_introduce || self.endpoints.contains_key(&endpoint) {
                self.handshake(d, endpoint, clock, sink);
            }
            return;
        }
        let Some(&slot) = self.endpoints.get(&endpoint) else {
            return;
        };
        let p = self.peers[slot].as_mut().unwrap();
        if d.len() < HEADER || d[8..24] != p.token {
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
        p.last_receive = clock.monotonic_ms;
        sink.event(Event::Ready {
            peer: p.id,
            now: clock.monotonic_ms,
        });
        sink.event(Event::Acknowledged {
            peer: p.id,
            packets: &acks[..d[5] as usize],
            now: clock.monotonic_ms,
        });
        match kind {
            7 => self.control(slot, 8, sink),
            9 => self.drop_peer(slot, "UDP peer closed", clock, sink),
            5 => {
                let packet = u64::from_le_bytes(d[24..32].try_into().unwrap());
                if packet == 0 || d[6] == 0 {
                    self.drop_peer(slot, "UDP invalid packet", clock, sink);
                    return;
                }
                for _ in 0..d[6] {
                    let Some(record) = Record::read(d, &mut offset) else {
                        self.drop_peer(slot, "UDP invalid record", clock, sink);
                        return;
                    };
                    let Some(length) = record.fragment_length().filter(|n| *n <= d.len() - offset)
                    else {
                        self.drop_peer(slot, "UDP invalid fragment length", clock, sink);
                        return;
                    };
                    let p = self.peers[slot].as_mut().unwrap();
                    let result = p.receiver.receive(
                        record,
                        &d[offset..offset + length],
                        true,
                        clock.monotonic_ms,
                        |bytes, greet| {
                            if !p.published {
                                if !greet {
                                    return Err("UDP missing greeting");
                                }
                                p.published = true;
                                sink.event(Event::Joined {
                                    peer: p.id,
                                    name: bytes,
                                });
                            } else if !greet {
                                sink.event(Event::Delivered { peer: p.id, bytes });
                            }
                            Ok(())
                        },
                    );
                    if let Err(reason) = result {
                        self.drop_peer(slot, reason, clock, sink);
                        return;
                    }
                    offset += length;
                }
                if offset != d.len() {
                    self.drop_peer(slot, "UDP invalid trailing data", clock, sink);
                    return;
                }
                let p = self.peers[slot].as_mut().unwrap();
                sink.event(Event::Retained {
                    peer: p.id,
                    packet,
                    now: clock.monotonic_ms,
                });
                if p.pending.len() < 128 {
                    p.pending.add(packet);
                }
                // Framing of a full immediate ACK is included; timers/retries are H29.
                if p.pending.len() >= 64 {
                    self.control(slot, 6, sink);
                }
            }
            _ => {}
        }
    }
    fn handshake(&mut self, d: &[u8], endpoint: SocketAddrV6, clock: Clock, sink: &mut impl Sink) {
        if d.len() != HANDSHAKE_SIZE {
            return;
        }
        if d[4] == 1 {
            self.challenge_budget = (self.challenge_budget
                + (clock.monotonic_ms - self.challenge_clock) as f64 * 0.064)
                .min(64.0);
            self.challenge_clock = clock.monotonic_ms;
            if self.challenge_budget < 1.0 {
                return;
            }
            self.challenge_budget -= 1.0;
            self.send[..HANDSHAKE_SIZE].copy_from_slice(d);
            self.send[4] = 2;
            let bucket = clock.unix_seconds / 10;
            self.send[24..32].copy_from_slice(&bucket.to_le_bytes());
            let nonce = d[8..24].try_into().unwrap();
            self.send[32..48].copy_from_slice(&cookie::cookie(
                &self.secret,
                endpoint,
                &nonce,
                bucket,
            ));
            sink.event(Event::Datagram {
                endpoint,
                bytes: &self.send[..HANDSHAKE_SIZE],
            });
        } else if d[4] == 3 {
            let bucket = i64::from_le_bytes(d[24..32].try_into().unwrap());
            let current = clock.unix_seconds / 10;
            if bucket < current - 1 || bucket > current {
                return;
            }
            let token = cookie::cookie(
                &self.secret,
                endpoint,
                &d[8..24].try_into().unwrap(),
                bucket,
            );
            // Constant-work comparison for the full cookie.
            let different = token
                .iter()
                .zip(&d[32..48])
                .fold(0u8, |v, (a, b)| v | (a ^ b));
            if different != 0 || self.retired.contains_key(&token) {
                return;
            }
            let slot = if let Some(&slot) = self.endpoints.get(&endpoint) {
                slot
            } else {
                let peers = self.endpoints.len();
                if peers >= self.settings.max_connections
                    || self.peers().filter(|p| !p.published).count() >= self.settings.max_pending
                    || self.retired.len() >= 4096
                    || self
                        .peers()
                        .filter(|p| {
                            p.endpoint.ip() == endpoint.ip()
                                && p.endpoint.scope_id() == endpoint.scope_id()
                        })
                        .count()
                        >= self.settings.max_per_ip
                {
                    return;
                }
                self.next_id = self.next_id.wrapping_add(1);
                let peer = Peer {
                    id: self.next_id,
                    endpoint,
                    token,
                    published: false,
                    created: clock.monotonic_ms,
                    last_receive: clock.monotonic_ms,
                    receiver: Receiver::new(self.settings.receive.clone()),
                    pending: Pending::default(),
                };
                let slot = if let Some(slot) = self.free.pop() {
                    self.peers[slot] = Some(peer);
                    slot
                } else {
                    self.peers.push(Some(peer));
                    self.peers.len() - 1
                };
                self.endpoints.insert(endpoint, slot);
                slot
            };
            sink.event(Event::Ready {
                peer: self.peers[slot].as_ref().unwrap().id,
                now: clock.monotonic_ms,
            });
            if self.peers[slot].as_ref().unwrap().token != token {
                return;
            }
            self.send[..HANDSHAKE_SIZE].copy_from_slice(d);
            self.send[4] = 4;
            sink.event(Event::Datagram {
                endpoint,
                bytes: &self.send[..HANDSHAKE_SIZE],
            });
        }
    }
    fn control(&mut self, slot: usize, kind: u8, sink: &mut impl Sink) {
        let p = self.peers[slot].as_mut().unwrap();
        let mut ids = [0; 64];
        let n = p.pending.fill(&mut ids);
        let mut builder = PacketBuilder::new(&mut self.send, p.token, 0, &ids[..n], MTU).unwrap();
        builder.out_kind(kind);
        if sink.event(Event::Datagram {
            endpoint: p.endpoint,
            bytes: builder.bytes(),
        }) {
            p.pending.consume(&ids[..n]);
        }
    }
    fn drop_peer(&mut self, slot: usize, reason: Refusal, clock: Clock, sink: &mut impl Sink) {
        if reason != "UDP peer closed" {
            self.control(slot, 9, sink);
        }
        let p = self.peers[slot].take().unwrap();
        self.endpoints.remove(&p.endpoint);
        self.free.push(slot);
        self.retired.insert(p.token, clock.monotonic_ms + 30000);
        sink.event(Event::Dropped {
            peer: p.id,
            reason,
            code: disconnect_code(reason),
        });
    }
    /// Only admission/receive expiry, no keepalive, pacing, retry or ACK timers.
    pub fn expire(&mut self, clock: Clock, sink: &mut impl Sink) {
        for slot in 0..self.peers.len() {
            let Some(p) = self.peers[slot].as_mut() else {
                continue;
            };
            if clock.monotonic_ms - p.last_receive > self.settings.idle_timeout_ms
                || (!p.published
                    && clock.monotonic_ms - p.created > self.settings.handshake_timeout_ms)
            {
                self.drop_peer(slot, "UDP receive timeout", clock, sink);
            } else {
                p.receiver.expire(clock.monotonic_ms);
            }
        }
        if clock.monotonic_ms - self.last_sweep >= 1000 {
            self.last_sweep = clock.monotonic_ms;
            self.retired
                .retain(|_, expiry| *expiry >= clock.monotonic_ms);
        }
    }
}
pub fn disconnect_code(reason: &str) -> &'static str {
    if reason.contains("timeout") {
        "NoWriteProgress"
    } else if reason.contains("cap") {
        "QueueHardCap"
    } else if reason.contains("invalid") {
        "ProtocolError"
    } else {
        "ReadErrorOrEof"
    }
}
/// Observable handshake transition for the H29 IO scheduler.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum HandshakeProgress {
    Ignored,
    /// C# resets _lastHandshake to zero, including a repeated valid challenge.
    ConfirmReady,
    Accepted,
}
/// Client handshake half, with explicit retransmit ownership for H29. Hello and
/// confirm are retained for its 200 ms service cadence. Reserved greeting seq=0
/// is exposed only after Accept; the caller enqueues it before publishing join.
pub struct ClientHandshake {
    endpoint: SocketAddrV6,
    hello: Option<[u8; HANDSHAKE_SIZE]>,
    token: Option<[u8; 16]>,
    greeting: Option<Vec<u8>>,
    reserved_greeting: Option<Vec<u8>>,
    next_ordered: u64,
}
impl ClientHandshake {
    pub fn new(
        endpoint: SocketAddrV6,
        greeting: &[u8],
        entropy: &mut impl Entropy,
    ) -> io::Result<Self> {
        if greeting.len() > 128 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "UDP name exceeds 128 bytes",
            ));
        }
        let mut hello = [0; HANDSHAKE_SIZE];
        hello[..4].copy_from_slice(&MAGIC.to_le_bytes());
        hello[4] = 1;
        entropy.fill(&mut hello[8..24])?;
        Ok(Self {
            endpoint,
            hello: Some(hello),
            token: None,
            greeting: Some(greeting.to_vec()),
            reserved_greeting: None,
            next_ordered: 0,
        })
    }
    pub fn pending(&self) -> Option<&[u8; HANDSHAKE_SIZE]> {
        self.hello.as_ref()
    }
    pub fn token(&self) -> Option<[u8; 16]> {
        self.token
    }
    pub fn next_ordered(&self) -> u64 {
        self.next_ordered
    }
    pub fn reserved_greeting(&self) -> Option<&[u8]> {
        self.reserved_greeting.as_deref()
    }
    /// Transfer reserved ordered seq 0 to the IO scheduler before application sends.
    pub fn take_reserved_greeting(&mut self) -> Option<Vec<u8>> {
        self.reserved_greeting.take()
    }
    pub fn check_timeout(&self, elapsed_ms: i64, timeout_ms: i64) -> Result<(), Refusal> {
        if self.token.is_none() && elapsed_ms >= timeout_ms {
            Err("UDP address-validation handshake timed out")
        } else {
            Ok(())
        }
    }
    pub fn receive(&mut self, d: &[u8], endpoint: SocketAddrV6) -> HandshakeProgress {
        if endpoint != self.endpoint || d.len() != HANDSHAKE_SIZE || d[..4] != MAGIC.to_le_bytes() {
            return HandshakeProgress::Ignored;
        }
        let Some(hello) = self.hello.as_mut() else {
            return HandshakeProgress::Ignored;
        };
        if d[8..24] != hello[8..24] {
            return HandshakeProgress::Ignored;
        }
        if d[4] == 2 {
            hello.copy_from_slice(d);
            hello[4] = 3;
            return HandshakeProgress::ConfirmReady;
        } else if d[4] == 4 && hello[4] == 3 && d[32..48] == hello[32..48] {
            self.reserved_greeting = self.greeting.take();
            self.next_ordered = 1;
            self.token = Some(d[32..48].try_into().unwrap());
            self.hello = None;
            return HandshakeProgress::Accepted;
        }
        HandshakeProgress::Ignored
    }
}
