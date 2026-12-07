//! P936 STUN subset and same-game-socket introduction state.
//! C#: StunBinding.cs:15-115; UdpTransport.Traversal.cs:34-143;
//! NatTraversalClient.cs:34-101; NatTraversalContracts.cs:6-30.
//! No native analogue. DNS/HTTPS execute outside the sim tick; the owner feeds
//! their results and clock/entropy to this state machine. No public STUN service.
use super::super::udp_frame::{Entropy, normalize};
use super::Slots;
use std::{
    io,
    net::{IpAddr, Ipv4Addr, Ipv6Addr, SocketAddr, SocketAddrV6},
};
pub const COOKIE: u32 = 0x2112a442;
pub const PROBE_MAGIC: u32 = 0x36333950;
pub const ADVICE: &str = "Direct connection not possible on this network. Forward the TCP/UDP game port, or use a Tailscale address in Direct Connect.";
pub const CLOSED: &str = "UDP game socket is closed";
pub const INVALID_INTRODUCTION: &str = "Lobby introduction is invalid or expired";
pub const INVALID_ENDPOINT: &str = "Invalid lobby UDP endpoint";
pub const TIMEOUT: &str = "The operation has timed out.";
fn be16(d: &[u8], i: usize) -> u16 {
    u16::from_be_bytes([d[i], d[i + 1]])
}
fn put16(d: &mut [u8], i: usize, v: u16) {
    d[i..i + 2].copy_from_slice(&v.to_be_bytes());
}
pub fn has_cookie(d: &[u8]) -> bool {
    d.len() >= 8 && d[4..8] == COOKIE.to_be_bytes()
}
fn header(out: &mut [u8], kind: u16) {
    out.fill(0);
    put16(out, 0, kind);
    put16(out, 2, (out.len() - 20) as u16);
    out[4..8].copy_from_slice(&COOKIE.to_be_bytes());
}
pub fn request(entropy: &mut impl Entropy) -> io::Result<[u8; 64]> {
    let mut d = [0; 64];
    header(&mut d, 1);
    entropy.fill(&mut d[8..20])?;
    put16(&mut d, 20, 0x8026);
    put16(&mut d, 22, 40);
    Ok(d)
}
fn valid(d: &[u8], kind: u16) -> bool {
    if d.len() < 20
        || d.len() > 256
        || !has_cookie(d)
        || be16(d, 0) != kind
        || be16(d, 2) as usize != d.len() - 20
        || d.len() & 3 != 0
    {
        return false;
    }
    let mut i = 20;
    while i < d.len() {
        if i + 4 > d.len() {
            return false;
        }
        let len = be16(d, i + 2) as usize;
        if kind == 1 && be16(d, i) < 0x8000 {
            return false;
        }
        i += 4 + ((len + 3) & !3);
        if i > d.len() {
            return false;
        }
    }
    true
}
pub fn is_request(d: &[u8]) -> bool {
    valid(d, 1)
}
pub fn write_success(req: &[u8], observed: SocketAddr, receipt: &[u8], out: &mut [u8]) -> usize {
    if !is_request(req) || receipt.len() != 16 {
        return 0;
    }
    let ip = match observed.ip() {
        IpAddr::V6(v) => v.to_ipv4_mapped().map(IpAddr::V4).unwrap_or(IpAddr::V6(v)),
        v => v,
    };
    let count = if ip.is_ipv4() { 4 } else { 16 };
    let include = req.len() >= 64;
    let size = 28 + count + if include { 20 } else { 0 };
    if size > req.len() || out.len() < size {
        return 0;
    }
    let d = &mut out[..size];
    header(d, 0x0101);
    d[8..20].copy_from_slice(&req[8..20]);
    put16(d, 20, 0x20);
    put16(d, 22, (count + 4) as u16);
    d[25] = if count == 4 { 1 } else { 2 };
    put16(d, 26, observed.port() ^ (COOKIE >> 16) as u16);
    match ip {
        IpAddr::V4(v) => d[28..32].copy_from_slice(&v.octets()),
        IpAddr::V6(v) => d[28..44].copy_from_slice(&v.octets()),
    }
    for i in 0..count {
        d[28 + i] ^= d[4 + i];
    }
    if include {
        put16(d, 28 + count, 0xc936);
        put16(d, 30 + count, 16);
        d[32 + count..48 + count].copy_from_slice(receipt);
    }
    size
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Observation {
    pub endpoint: SocketAddr,
    pub receipt: Option<[u8; 16]>,
}
pub fn read_success(d: &[u8], transaction: &[u8]) -> Option<Observation> {
    if transaction.len() != 12 || !valid(d, 0x0101) || &d[8..20] != transaction {
        return None;
    }
    let mut endpoint = None;
    let mut receipt = None;
    let mut i = 20;
    while i < d.len() {
        let kind = be16(d, i);
        let len = be16(d, i + 2) as usize;
        let v = &d[i + 4..i + 4 + len];
        match kind {
            0x20 => {
                if endpoint.is_some() || len < 4 || v[0] != 0 {
                    return None;
                }
                let count = match v[1] {
                    1 => 4,
                    2 => 16,
                    _ => return None,
                };
                if len != count + 4 {
                    return None;
                }
                let mut address = [0; 16];
                for j in 0..count {
                    address[j] = v[j + 4] ^ d[j + 4];
                }
                let port = be16(v, 2) ^ (COOKIE >> 16) as u16;
                if port == 0 {
                    return None;
                }
                let ip = if count == 4 {
                    IpAddr::V4(Ipv4Addr::from(<[u8; 4]>::try_from(&address[..4]).unwrap()))
                } else {
                    IpAddr::V6(Ipv6Addr::from(address))
                };
                endpoint = Some(SocketAddr::new(ip, port));
            }
            0xc936 => {
                if len != 16 || receipt.is_some() {
                    return None;
                }
                receipt = Some(v.try_into().unwrap());
            }
            kind if kind < 0x8000 => return None,
            _ => {}
        }
        i += 4 + ((len + 3) & !3);
    }
    Some(Observation {
        endpoint: endpoint?,
        receipt,
    })
}
/// Guid N (network textual groups) to .NET Guid bytes used on the probe wire.
pub fn guid_bytes(secret: &str) -> Option<[u8; 16]> {
    let secret = secret.trim();
    let mut raw = [0; 16];
    if secret.len() != 32 || !secret.is_ascii() {
        return None;
    }
    for (i, b) in raw.iter_mut().enumerate() {
        *b = u8::from_str_radix(&secret[i * 2..i * 2 + 2], 16).ok()?;
    }
    raw[..4].reverse();
    raw[4..6].reverse();
    raw[6..8].reverse();
    Some(raw)
}
pub fn endpoint(address: &str, port: i32) -> Result<SocketAddr, &'static str> {
    if !(1..=65535).contains(&port) {
        return Err(INVALID_ENDPOINT);
    }
    Ok(SocketAddr::new(
        address.parse().map_err(|_| INVALID_ENDPOINT)?,
        port as u16,
    ))
}
pub fn global_v6(ip: Ipv6Addr) -> bool {
    ip.octets()[0] & 0xe0 == 0x20
}
pub fn configuration(enabled: bool, primary: i32, secondary: i32) -> Result<(), &'static str> {
    if !enabled {
        return Err(
            "This lobby has playerHostedGames disabled. Ask its administrator to enable player hosting.",
        );
    }
    if !(1..=65535).contains(&primary) || !(1..=65535).contains(&secondary) || primary == secondary
    {
        return Err("Lobby UDP discovery is unavailable");
    }
    Ok(())
}
pub fn stable(primary: Observation, secondary: Observation) -> Result<Observation, &'static str> {
    if primary.endpoint != secondary.endpoint {
        return Err(ADVICE);
    }
    if primary.receipt.is_none() {
        return Err("Lobby did not provide a UDP observation receipt");
    }
    Ok(primary)
}
pub fn check_family(observation: SocketAddr, target: SocketAddr) -> Result<(), &'static str> {
    if observation.is_ipv4() != target.is_ipv4()
        || matches!(target.ip(),IpAddr::V6(v) if !global_v6(v))
    {
        Err(ADVICE)
    } else {
        Ok(())
    }
}
#[derive(Clone, Debug)]
pub struct Introduction {
    pub token: [u8; 16],
    pub expires: i64,
    pub received: bool,
    pub replies: i32,
    pub generation: u64,
}
#[derive(Clone, Debug)]
pub struct Binding {
    pub server: SocketAddrV6,
    pub request: [u8; 64],
    pub attempts: u8,
    pub due: i64,
    pub observation: Option<Observation>,
}
#[derive(Clone, Debug)]
pub struct Punch {
    pub endpoint: SocketAddrV6,
    pub probes: u8,
    pub due: i64,
    pub complete: bool,
    token: [u8; 16],
    expires: i64,
    received: bool,
    generation: u64,
}
pub struct Traversal {
    pub running: bool,
    pub require_introductions: bool,
    pub allow_loopback: bool,
    pub binding: Option<Binding>,
    pub introductions: Slots<SocketAddrV6, Introduction>,
    pub punch: Option<Punch>,
    pub observation: Option<Observation>,
    pub error: Option<&'static str>,
    pub written: i64,
    jobs: Vec<Punch>,
    last_job: Option<u64>,
    generation: u64,
}
impl Default for Traversal {
    fn default() -> Self {
        Self {
            running: false,
            require_introductions: false,
            allow_loopback: true,
            binding: None,
            introductions: Slots::default(),
            punch: None,
            observation: None,
            error: None,
            written: 0,
            jobs: Vec::new(),
            last_job: None,
            generation: 0,
        }
    }
}

pub trait Send {
    fn send(&mut self, packet: &[u8], endpoint: SocketAddrV6) -> bool;
}
impl<F: FnMut(&[u8], SocketAddrV6) -> bool> Send for F {
    fn send(&mut self, p: &[u8], e: SocketAddrV6) -> bool {
        self(p, e)
    }
}
impl Traversal {
    /// Cancel the owner's outstanding discovery/probe calls, releasing binding
    /// serialization. Cancellation propagates; it is never a direct-path failure.
    pub fn cancel_all(&mut self) {
        self.binding = None;
        self.jobs.clear();
        self.error = None;
        if let Some(p) = self.punch.as_mut() {
            p.complete = true;
        }
    }
    pub fn new(running: bool, require_introductions: bool, allow_loopback: bool) -> Self {
        Self {
            running,
            require_introductions,
            allow_loopback,
            ..Self::default()
        }
    }
    fn send(&mut self, d: &[u8], e: SocketAddrV6, sink: &mut impl Send) {
        if sink.send(d, e) {
            self.written += d.len() as i64;
        }
    }
    pub fn discover(
        &mut self,
        server: SocketAddrV6,
        now: i64,
        entropy: &mut impl Entropy,
        sink: &mut impl Send,
    ) -> Result<(), io::Error> {
        if !self.running {
            self.error = Some(CLOSED);
            return Ok(());
        }
        // The owner serializes discovery calls, matching _bindingGate.
        if self.binding.is_some() {
            return Err(io::Error::new(
                io::ErrorKind::WouldBlock,
                "binding gate busy",
            ));
        }
        let request = request(entropy)?;
        self.send(&request, server, sink);
        self.observation = None;
        self.error = None;
        self.binding = Some(Binding {
            server,
            request,
            attempts: 1,
            due: now + 500,
            observation: None,
        });
        Ok(())
    }
    pub fn start_punch(
        &mut self,
        target: SocketAddr,
        secret: &str,
        remaining_ms: f64,
        now: i64,
        sink: &mut impl Send,
    ) {
        self.error = None;
        self.last_job = None;
        self.punch = None;
        let Some(token) =
            guid_bytes(secret).filter(|_| remaining_ms > 0.0 && remaining_ms <= 11000.0)
        else {
            self.error = Some(INVALID_INTRODUCTION);
            return;
        };
        if !self.running {
            self.error = Some(CLOSED);
            return;
        }
        for i in 0..self.introductions.entries.len() {
            if let Some((ep, v)) = self.introductions.entries[i].as_ref()
                && v.expires < now
            {
                let ep = *ep;
                self.introductions.remove(ep);
            }
        }
        if self.introductions.len() >= 32 {
            self.error = Some("Too many pending introductions");
            return;
        }
        let ep = normalize(target);
        self.generation = self.generation.wrapping_add(1);
        let generation = self.generation;
        self.introductions.insert(
            ep,
            Introduction {
                token,
                expires: now + remaining_ms as i64,
                received: false,
                replies: 0,
                generation,
            },
        );
        self.last_job = Some(generation);
        self.jobs.push(Punch {
            endpoint: ep,
            probes: 0,
            due: now,
            complete: false,
            token,
            expires: now + remaining_ms as i64,
            received: false,
            generation,
        });
        self.service(now, sink);
    }
    pub fn service(&mut self, now: i64, sink: &mut impl Send) {
        if let Some(b) = self.binding.as_ref() {
            if let Some(observation) = b.observation.clone() {
                self.observation = Some(observation);
                self.binding = None;
            } else if now >= b.due {
                if b.attempts >= 4 {
                    self.error = Some(TIMEOUT);
                    self.binding = None;
                } else if !self.running {
                    self.error = Some(CLOSED);
                    self.binding = None;
                } else {
                    let (request, server) = (b.request, b.server);
                    self.send(&request, server, sink);
                    let b = self.binding.as_mut().unwrap();
                    b.attempts += 1;
                    b.due = now + 500;
                }
            }
        }
        for i in 0..self.jobs.len() {
            let p = &self.jobs[i];
            if p.complete || now < p.due {
                continue;
            }
            let ep = p.endpoint;
            if p.probes >= 5 && p.received || p.probes >= 25 || now >= p.expires {
                if !p.received && self.last_job == Some(p.generation) {
                    self.error = Some(ADVICE);
                }
                self.jobs[i].complete = true;
                continue;
            }
            if !self.running {
                if self.last_job == Some(p.generation) {
                    self.error = Some(CLOSED);
                }
                self.jobs[i].complete = true;
                continue;
            }
            let mut d = [0; 32];
            d[..4].copy_from_slice(&PROBE_MAGIC.to_le_bytes());
            d[4] = 1;
            d[5] = 1;
            d[8..24].copy_from_slice(&p.token);
            self.send(&d, ep, sink);
            let p = &mut self.jobs[i];
            p.probes += 1;
            p.due = now + 100;
        }
        if let Some(job) = self
            .jobs
            .iter()
            .find(|p| Some(p.generation) == self.last_job)
        {
            self.punch = Some(job.clone());
        }
        self.jobs.retain(|p| !p.complete);
    }

    pub fn receive(&mut self, d: &[u8], ep: SocketAddrV6, now: i64, sink: &mut impl Send) -> bool {
        if has_cookie(d) {
            if let Some(b) = self.binding.as_mut()
                && ep == b.server
                && let Some(o) = read_success(d, &b.request[8..20])
            {
                b.observation = Some(o);
            }
            return true;
        }
        if d.len() < 4 || d[..4] != PROBE_MAGIC.to_le_bytes() {
            return false;
        }
        if d.len() != 32
            || d[4] != 1
            || !(1..=2).contains(&d[5])
            || d[6] != 0
            || d[7] != 0
            || d[24..] != [0; 8]
        {
            return true;
        }
        let Some(intro) = self.introductions.get_mut(ep) else {
            return true;
        };
        if intro.expires < now || d[8..24] != intro.token {
            return true;
        }
        intro.received = true;
        for job in &mut self.jobs {
            if job.endpoint == ep && job.generation == intro.generation {
                job.received = true;
            }
        }
        if d[5] == 1 {
            let replies = intro.replies;
            intro.replies = intro.replies.wrapping_add(1);
            if replies < 32 {
                let mut reply = [0; 32];
                reply.copy_from_slice(d);
                reply[5] = 2;
                self.send(&reply, ep, sink);
            }
        }
        true
    }
    pub fn can_introduce(&self, ep: SocketAddrV6, known: bool, now: i64) -> bool {
        !self.require_introductions
            || self.allow_loopback
                && (ep.ip().is_loopback()
                    || ep.ip().to_ipv4_mapped().is_some_and(|ip| ip.is_loopback()))
            || known
            || self
                .introductions
                .get(ep)
                .is_some_and(|i| i.expires >= now && i.received)
    }
}

/// NatTraversalClient.cs:44-101, with DNS/HTTP results supplied by the IO owner.
/// The owner reuses Traversal's socket throughout discovery, probing and H28 join.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DirectStage {
    Configuration,
    DiscoverPrimary,
    DiscoverSecondary,
    Introduction,
    Punch,
    Join,
    Connected,
    Failed,
}
pub struct DirectPath {
    pub stage: DirectStage,
    pub error: Option<String>,
    pub shutdown: bool,
    primary: Option<Observation>,
    pub mapped: Option<Observation>,
}
impl Default for DirectPath {
    fn default() -> Self {
        Self {
            stage: DirectStage::Configuration,
            error: None,
            shutdown: false,
            primary: None,
            mapped: None,
        }
    }
}
impl DirectPath {
    pub fn configure(&mut self, enabled: bool, primary: i32, secondary: i32) -> bool {
        match configuration(enabled, primary, secondary) {
            Ok(()) => {
                self.stage = DirectStage::DiscoverPrimary;
                true
            }
            Err(error) => {
                self.fail(error);
                false
            }
        }
    }
    pub fn observe(&mut self, observation: Observation) -> bool {
        if self.stage == DirectStage::DiscoverPrimary {
            self.primary = Some(observation);
            self.stage = DirectStage::DiscoverSecondary;
            return true;
        }
        assert_eq!(self.stage, DirectStage::DiscoverSecondary);
        match stable(self.primary.take().unwrap(), observation) {
            Ok(mapped) => {
                self.mapped = Some(mapped);
                self.stage = DirectStage::Introduction;
                true
            }
            Err(error) => {
                self.fail(error);
                false
            }
        }
    }
    pub fn introduce(&mut self, target: Option<SocketAddr>) -> bool {
        let Some(target) = target else {
            self.fail("Empty lobby introduction");
            return false;
        };
        match check_family(self.mapped.as_ref().unwrap().endpoint, target) {
            Ok(()) => {
                self.stage = DirectStage::Punch;
                true
            }
            Err(error) => {
                self.fail(error);
                false
            }
        }
    }
    pub fn punched(&mut self) {
        self.stage = DirectStage::Join;
    }
    pub fn joined(&mut self) {
        self.stage = DirectStage::Connected;
    }
    pub fn fail(&mut self, error: &str) {
        self.stage = DirectStage::Failed;
        self.error = Some(error.to_owned());
        self.shutdown = true;
    }
    /// Only timeout/socket failures are wrapped by ConnectAsync; IOException,
    /// cancellation and HTTP errors propagate after closing the prepared socket.
    pub fn network_failure(&mut self, failure: super::fallback::Failure, message: &str) {
        self.fail(
            if matches!(
                failure,
                super::fallback::Failure::Timeout | super::fallback::Failure::Socket
            ) {
                ADVICE
            } else {
                message
            },
        );
    }
}
