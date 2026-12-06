//! C# TcpTransport.cs:747-1029,1436-1689. Native admission notification:
//! FedSrv.CPP:4536-4546; short packet deletion: FedSrv.CPP:4591-4603.
use crate::config::ResolvedConfig;
use crate::wire::frame::{Frame, FrameError};
use std::collections::HashMap;
use std::io::{self, Read};
use std::net::{IpAddr, Shutdown, SocketAddr, TcpListener, TcpStream};

#[derive(Clone, Copy, Debug)]
pub struct Settings {
    pub max_connections: usize,
    pub max_per_ip: usize,
    pub max_pending: usize,
    pub max_frame: u32,
    pub greet_ms: i64,
    pub frame_ms: i64,
    pub idle_ms: i64,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            max_connections: 1024,
            max_per_ip: 64,
            max_pending: 256,
            max_frame: 65536,
            greet_ms: 10000,
            frame_ms: 30000,
            idle_ms: 30000,
        }
    }
}
impl Settings {
    /// Consume H17's already resolved CLI/env/default precedence. The pre-logon
    /// auth timeout belongs to Server.Lifecycle.cs:2271, not TCP's first frame.
    pub fn from_config(config: &ResolvedConfig) -> Self {
        let n = |key: &str| {
            config.effective[&format!("transport.{key}")]
                .as_i64()
                .expect("H17 resolved integer")
        };
        Self {
            max_connections: n("maxConnections") as usize,
            max_per_ip: n("maxConnectionsPerIp") as usize,
            max_pending: n("maxPendingHandshake") as usize,
            max_frame: n("maxFrameBytes") as u32,
            frame_ms: n("dataFrameReadTimeoutSeconds") * 1000,
            idle_ms: n("dataLinkIdleTimeoutSeconds") * 1000,
            ..Self::default()
        }
    }
}

/// Kept separately for H30's subscriber budget. TCP uses the exact remote IP
/// (TcpTransport.cs:1272-1281), NOT this /64 key. SourceAddressBudget.cs:13-20.
pub fn source_budget_key(ip: IpAddr) -> IpAddr {
    match ip {
        IpAddr::V6(v6) => {
            if let Some(v4) = v6.to_ipv4_mapped() {
                return IpAddr::V4(v4);
            }
            let mut octets = v6.octets();
            octets[8..].fill(0);
            IpAddr::V6(octets.into())
        }
        _ => ip,
    }
}
/// Exact C# IPAddress identity includes IPv6 scope, but not a TCP port or
/// IPv6 flow label. Keep mapped IPv6 distinct here; only source_budget_key folds.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub struct SourceIp {
    address: IpAddr,
    scope_id: u32,
}
impl From<SocketAddr> for SourceIp {
    fn from(endpoint: SocketAddr) -> Self {
        Self {
            address: endpoint.ip(),
            scope_id: match endpoint {
                SocketAddr::V6(v6) => v6.scope_id(),
                _ => 0,
            },
        }
    }
}
impl From<IpAddr> for SourceIp {
    fn from(address: IpAddr) -> Self {
        Self {
            address,
            scope_id: 0,
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CloseReason {
    ReadErrorOrEof,
    ProtocolError,
    BadCrc,
    GreetTimeout,
    Shutdown,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Cause {
    Idle,
    Fragment,
    Eof,
    Length,
    Type,
    ShortPacket,
    Io,
    Shutdown,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Closed {
    pub reason: CloseReason,
    pub cause: Cause,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Phase {
    Greeting,
    Idle,
    Header,
    Body,
    Closed,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ReadOutcome {
    Pending,
    Complete,
    Closed(Closed),
}

/// Reusable frame scratch. Grows only at real body-arrival boundaries, from at
/// most 4096 bytes, doubling up to the declared cap. Capacity survives frames.
/// A body borrow expires at the next read/reset; H26 owns any longer lease.
pub struct Reader {
    settings: Settings,
    greeting: bool,
    header: [u8; 5],
    header_used: usize,
    body: Vec<u8>,
    filled: usize,
    length: usize,
    deadline: i64,
    closed: Option<Closed>,
}
impl Reader {
    pub fn new(settings: Settings, now_ms: i64) -> Self {
        Self {
            settings,
            greeting: true,
            header: [0; 5],
            header_used: 0,
            body: Vec::new(),
            filled: 0,
            length: 0,
            deadline: now_ms + settings.greet_ms,
            closed: None,
        }
    }
    pub fn phase(&self) -> Phase {
        if self.closed.is_some() {
            Phase::Closed
        } else if self.greeting {
            Phase::Greeting
        } else if self.header_used == 0 {
            Phase::Idle
        } else if self.header_used < 5 {
            Phase::Header
        } else {
            Phase::Body
        }
    }
    /// Caller schedules a timer as well as socket readiness. Equality remains
    /// admissible; service the timer after this millisecond (strict C# `>`).
    pub fn deadline_ms(&self) -> Option<i64> {
        (self.closed.is_none() && self.deadline != 0).then_some(self.deadline)
    }
    pub fn capacity(&self) -> usize {
        self.body.capacity()
    }
    pub fn body(&self) -> &[u8] {
        &self.body[..self.filled]
    }
    /// Validation is deliberately the consumer's choice. C# only checks the
    /// 4-byte minimum here; full CRC/cbmsg validation is deferred to ingress.
    pub fn frame(&self) -> Result<Frame<'_>, FrameError> {
        Frame::unpack(self.body())
    }
    pub fn is_greeting(&self) -> bool {
        self.greeting
    }
    pub fn next_frame(&mut self, now_ms: i64) {
        assert!(self.closed.is_none() && self.header_used == 5 && self.filled == self.length);
        self.greeting = false;
        self.header_used = 0;
        self.filled = 0;
        self.length = 0;
        self.deadline = now_ms + self.settings.idle_ms;
    }
    fn grow_body(&mut self, length: usize) {
        // Vec's default geometric reserve can exceed a non-power-of-two wire
        // cap. Keep fresh growth at the C# declared limit, retaining old peaks.
        if length > self.body.capacity() {
            self.body.reserve_exact(length - self.body.len());
        }
        self.body.resize(length, 0);
    }
    fn fail(&mut self, reason: CloseReason, cause: Cause) -> ReadOutcome {
        let closed = Closed { reason, cause };
        self.closed = Some(closed);
        ReadOutcome::Closed(closed)
    }
    /// Drive on readiness or a timer. `clock` is monotonic milliseconds, sampled
    /// before EVERY read, and after the first header byte. C# uses strict `>`
    /// (not >=), and zero means no active deadline (ReadSome:1636).
    pub fn read<R: Read>(&mut self, input: &mut R, mut clock: impl FnMut() -> i64) -> ReadOutcome {
        if let Some(c) = self.closed {
            return ReadOutcome::Closed(c);
        }
        loop {
            if self.header_used == 5 && self.filled == self.length {
                let expected = if self.greeting { 1 } else { 2 };
                if self.header[0] != expected {
                    return self.fail(
                        if self.greeting {
                            CloseReason::ProtocolError
                        } else {
                            CloseReason::ReadErrorOrEof
                        },
                        Cause::Type,
                    );
                }
                if !self.greeting && self.length < 4 {
                    return self.fail(CloseReason::BadCrc, Cause::ShortPacket);
                }
                return ReadOutcome::Complete;
            }
            if self.deadline != 0 && clock() > self.deadline {
                return self.fail(
                    if self.greeting {
                        CloseReason::GreetTimeout
                    } else {
                        CloseReason::ReadErrorOrEof
                    },
                    if self.header_used == 0 {
                        Cause::Idle
                    } else {
                        Cause::Fragment
                    },
                );
            }
            let result = if self.header_used < 5 {
                let end = if self.header_used == 0 { 1 } else { 5 };
                input.read(&mut self.header[self.header_used..end])
            } else {
                if self.filled == self.body.len() {
                    let grow = if self.body.is_empty() {
                        4096
                    } else {
                        self.body.len().saturating_mul(2)
                    };
                    self.grow_body(self.length.min(grow));
                }
                let end = self.length.min(self.body.len());
                input.read(&mut self.body[self.filled..end])
            };
            match result {
                Ok(0) => return self.fail(CloseReason::ReadErrorOrEof, Cause::Eof),
                Ok(n) => {
                    if self.header_used < 5 {
                        if self.header_used == 0 && !self.greeting {
                            self.deadline = if self.settings.frame_ms > 0 {
                                clock() + self.settings.frame_ms
                            } else {
                                0
                            };
                        }
                        self.header_used += n;
                        if self.header_used == 5 {
                            self.length =
                                u32::from_le_bytes(self.header[1..5].try_into().unwrap()) as usize;
                            let cap = if self.greeting {
                                4096
                            } else {
                                self.settings.max_frame
                            };
                            if self.length > cap as usize {
                                return self.fail(
                                    if self.greeting {
                                        CloseReason::ProtocolError
                                    } else {
                                        CloseReason::ReadErrorOrEof
                                    },
                                    Cause::Length,
                                );
                            }
                            // Do not allocate an attacker-declared large body.
                            if self.body.len() < self.length.min(4096) {
                                self.grow_body(self.length.min(4096));
                            }
                        }
                    } else {
                        self.filled += n;
                    }
                }
                Err(e) if e.kind() == io::ErrorKind::WouldBlock => return ReadOutcome::Pending,
                Err(e) if e.kind() == io::ErrorKind::Interrupted => continue,
                Err(_) => {
                    return self.fail(
                        if self.greeting {
                            CloseReason::ProtocolError
                        } else {
                            CloseReason::ReadErrorOrEof
                        },
                        Cause::Io,
                    );
                }
            }
        }
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Counters {
    pub pending: usize,
    pub established: usize,
    pub sources: usize,
}
impl Counters {
    pub fn live(self) -> usize {
        self.pending + self.established
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Refusal {
    Total,
    PerIp,
    Pending,
}
struct Peer {
    stream: TcpStream,
    reader: Reader,
    source: SourceIp,
    id: Option<u32>,
    token: u64,
}
/// Callbacks run in socket-adoption order per turn; a join precedes its packets.
/// The admission token is test/IO identity. The C# uint32 peer id is minted only
/// after a successful greeting, with wrapping increment, never on refusal.
pub enum Event<'a> {
    Accepted {
        token: u64,
    },
    Refused {
        token: u64,
        reason: Refusal,
    },
    Joined {
        token: u64,
        id: u32,
        name: &'a str,
    },
    Packet {
        token: u64,
        id: u32,
        bytes: &'a [u8],
    },
    Closed {
        token: u64,
        id: Option<u32>,
        closed: Closed,
    },
}
pub struct Listener {
    socket: Option<TcpListener>,
    settings: Settings,
    peers: Vec<Peer>,
    sources: HashMap<SourceIp, usize>,
    pending: usize,
    established: usize,
    next_id: u32,
    next_token: u64,
}
impl Listener {
    pub fn bind(address: SocketAddr, settings: Settings) -> io::Result<Self> {
        let socket = TcpListener::bind(address)?;
        socket.set_nonblocking(true)?;
        Ok(Self {
            socket: Some(socket),
            settings,
            peers: Vec::new(),
            sources: HashMap::new(),
            pending: 0,
            established: 0,
            next_id: 0,
            next_token: 0,
        })
    }
    pub fn local_addr(&self) -> io::Result<SocketAddr> {
        self.socket
            .as_ref()
            .ok_or_else(|| io::Error::new(io::ErrorKind::NotConnected, "listener stopped"))?
            .local_addr()
    }
    pub fn counters(&self) -> Counters {
        Counters {
            pending: self.pending,
            established: self.established,
            sources: self.sources.len(),
        }
    }
    pub fn next_deadline_ms(&self) -> Option<i64> {
        self.peers
            .iter()
            .filter_map(|peer| peer.reader.deadline_ms())
            .min()
    }
    pub fn source_count(&self, ip: IpAddr) -> usize {
        self.sources.get(&SourceIp::from(ip)).copied().unwrap_or(0)
    }
    pub fn source_endpoint_count(&self, endpoint: SocketAddr) -> usize {
        self.sources
            .get(&SourceIp::from(endpoint))
            .copied()
            .unwrap_or(0)
    }
    /// Nonblocking accept only. Caps are tested total → exact IP → pending.
    /// Refusal sends nothing, consumes no peer id/slot and records no disconnect.
    pub fn accept_ready(
        &mut self,
        mut clock: impl FnMut() -> i64,
        mut emit: impl FnMut(Event<'_>),
    ) -> io::Result<()> {
        let Some(socket) = self.socket.as_ref() else {
            return Ok(());
        };
        loop {
            let (stream, addr) = match socket.accept() {
                Ok(p) => p,
                Err(e) if e.kind() == io::ErrorKind::WouldBlock => return Ok(()),
                Err(e) if e.kind() == io::ErrorKind::Interrupted => continue,
                Err(e) => return Err(e),
            };
            let accepted_ms = clock();
            stream.set_nodelay(true)?;
            stream.set_nonblocking(true)?;
            self.next_token += 1;
            let token = self.next_token;
            let source = SourceIp::from(addr);
            let reason = if self.counters().live() >= self.settings.max_connections {
                Some(Refusal::Total)
            } else if self.source_endpoint_count(addr) >= self.settings.max_per_ip {
                Some(Refusal::PerIp)
            } else if self.pending >= self.settings.max_pending {
                Some(Refusal::Pending)
            } else {
                None
            };
            if let Some(reason) = reason {
                let _ = stream.shutdown(Shutdown::Both);
                emit(Event::Refused { token, reason });
                continue;
            }
            self.pending += 1;
            *self.sources.entry(source).or_default() += 1;
            self.peers.push(Peer {
                stream,
                reader: Reader::new(self.settings, accepted_ms),
                source,
                id: None,
                token,
            });
            emit(Event::Accepted { token });
        }
    }
    /// Read/timer turn, caller supplies readiness scheduling. Stops each peer on
    /// WouldBlock; a hot peer can be bounded by `frame_budget` for H26 fairness.
    /// This is a test/IO-pool surface, never call it from the simulation owner.
    pub fn read_ready(
        &mut self,
        mut clock: impl FnMut() -> i64,
        frame_budget: usize,
        mut emit: impl FnMut(Event<'_>),
    ) {
        let mut index = 0;
        while index < self.peers.len() {
            let peer = &mut self.peers[index];
            let mut ended = None;
            for _ in 0..frame_budget {
                match peer.reader.read(&mut peer.stream, &mut clock) {
                    ReadOutcome::Pending => break,
                    ReadOutcome::Complete => {
                        if let Some(id) = peer.id {
                            emit(Event::Packet {
                                token: peer.token,
                                id,
                                bytes: peer.reader.body(),
                            });
                        } else {
                            self.next_id = self.next_id.wrapping_add(1);
                            peer.id = Some(self.next_id);
                            self.established += 1;
                            emit(Event::Joined {
                                token: peer.token,
                                id: self.next_id,
                                name: &String::from_utf8_lossy(peer.reader.body()),
                            });
                            self.pending -= 1;
                        }
                        peer.reader.next_frame(clock());
                    }
                    ReadOutcome::Closed(closed) => {
                        ended = Some((peer.token, peer.id, closed));
                        break;
                    }
                }
            }
            if let Some((token, id, closed)) = ended {
                self.release(index);
                emit(Event::Closed { token, id, closed });
            } else {
                index += 1;
            }
        }
    }
    fn release(&mut self, index: usize) {
        let peer = self.peers.remove(index); // preserve adoption order
        if peer.id.is_none() {
            self.pending -= 1;
        } else {
            self.established -= 1;
        }
        let count = self.sources.get_mut(&peer.source).expect("adopted source");
        *count -= 1;
        if *count == 0 {
            self.sources.remove(&peer.source);
        }
        let _ = peer.stream.shutdown(Shutdown::Both);
    }
    pub fn shutdown(&mut self, mut emit: impl FnMut(Event<'_>)) {
        self.socket.take();
        for peer in &self.peers {
            emit(Event::Closed {
                token: peer.token,
                id: peer.id,
                closed: Closed {
                    reason: CloseReason::Shutdown,
                    cause: Cause::Shutdown,
                },
            });
            let _ = peer.stream.shutdown(Shutdown::Both);
        }
        self.peers.clear();
        self.sources.clear();
        self.pending = 0;
        self.established = 0;
    }
}
impl Drop for Listener {
    fn drop(&mut self) {
        self.shutdown(|_| {});
    }
}
