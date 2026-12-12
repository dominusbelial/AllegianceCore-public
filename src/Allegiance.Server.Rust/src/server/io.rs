//! Socket owner. C# Server.Lifecycle.cs:1010-1088; transport callbacks enqueue
//! into ServerHost before TickWork. Native _Utility/Messages.cpp:313-329.
//! All reads/writes, WS upgrades, ADU2 retries and discovery IO stay off tick.
use super::bootstrap::Settings;
use crate::{
    net::{
        ingress,
        mux::Mux,
        udp_frame as uf, udp_schedule as us,
        writer::{FramePool, Writer},
        ws_peer, ws_upgrade,
    },
    service::directory::discovery,
    transport::tcp_read::{ReadOutcome, Reader},
};
use std::{
    collections::BTreeMap,
    io::{self, Write},
    net::{IpAddr, SocketAddr, SocketAddrV6, TcpListener, TcpStream, UdpSocket},
    sync::{
        Arc, Mutex,
        atomic::{AtomicBool, Ordering},
        mpsc::{self, Receiver, SyncSender},
    },
    thread::{self, JoinHandle},
    time::{Duration, Instant, SystemTime, UNIX_EPOCH},
};

#[derive(Clone, Copy, Debug)]
pub struct Metadata {
    pub address: IpAddr,
    pub web_socket: bool,
}
pub enum Command {
    Send {
        peer: u32,
        bytes: Vec<u8>,
        guaranteed: bool,
        key: i32,
    },
    Authenticate(u32, bool),
    Close(u32),
    Stop,
}
#[derive(Clone, Default)]
pub struct Listing {
    pub name: String,
    pub map: String,
    pub players: i32,
    pub max_players: i32,
    pub version: String,
}
pub struct Network {
    pub data_received: Arc<AtomicBool>,
    pub tx: SyncSender<Command>,
    pub metadata: Arc<Mutex<BTreeMap<u32, Metadata>>>,
    pub listing: Arc<Mutex<Listing>>,
    pub tcp_port: u16,
    pub ws_port: Option<u16>,
    pub udp_port: Option<u16>,
    pub discovery_port: Option<u16>,
    thread: Option<JoinHandle<io::Result<()>>>,
}
struct Tcp {
    id: Option<u32>,
    address: IpAddr,
    reader: Reader,
    socket: TcpStream,
    writer: Writer,
}
struct WebSocket {
    id: u32,
    socket: ws_peer::Peer,
    lease: ws_upgrade::Upgraded,
}
struct Datagram {
    endpoint: SocketAddrV6,
    outer: Option<u32>,
    scheduler: us::Peer,
}
struct Owner {
    data_received: Arc<AtomicBool>,
    settings: Settings,
    tcp: TcpListener,
    ws: Option<ws_upgrade::Server>,
    udp: Option<UdpSocket>,
    host: Option<uf::Host>,
    discovery: Option<discovery::Server>,
    tcp_peers: Vec<Tcp>,
    ws_peers: Vec<WebSocket>,
    udp_peers: Vec<Datagram>,
    producer: ingress::Producer<()>,
    rx: Receiver<Command>,
    metadata: Arc<Mutex<BTreeMap<u32, Metadata>>>,
    listing: Arc<Mutex<Listing>>,
    next_tcp_id: u32,
    mux: Mux,
    start: Instant,
    pool: FramePool,
}
impl Network {
    pub fn start(settings: Settings, producer: ingress::Producer<()>) -> io::Result<Self> {
        let tcp = TcpListener::bind(settings.tcp_address)?;
        tcp.set_nonblocking(true)?;
        let tcp_port = tcp.local_addr()?.port();
        let ws = match settings.ws_address {
            Some(address) => Some(ws_upgrade::Server::bind(
                address,
                settings.ws_upgrade.clone(),
            )?),
            None => None,
        };
        let ws_port = ws
            .as_ref()
            .map(|ws| ws.local_addr().map(|a| a.port()))
            .transpose()?;
        let udp = match settings.udp_address {
            Some(address) => {
                let s = UdpSocket::bind(address)?;
                s.set_nonblocking(true)?;
                Some(s)
            }
            None => None,
        };
        let udp_port = udp
            .as_ref()
            .map(|s| s.local_addr().map(|a| a.port()))
            .transpose()?;
        let host = if udp.is_some() {
            Some(uf::Host::new(
                uf::Settings {
                    max_connections: settings.tcp.max_connections,
                    max_pending: settings.tcp.max_pending,
                    max_per_ip: settings.tcp.max_per_ip,
                    idle_timeout_ms: settings.tcp.idle_ms,
                    ..Default::default()
                },
                clock(0),
                &mut uf::OsEntropy::open()?,
            )?)
        } else {
            None
        };
        let discovery = match settings.discovery_port {
            Some(port) => {
                let socket = UdpSocket::bind(("0.0.0.0", port))?;
                socket.set_nonblocking(true)?;
                let server = discovery::Server::from_socket(socket, settings.discovery_rate, 0);
                if !settings.discovery_group.is_empty() {
                    let _ = server.join_multicast(&settings.discovery_group);
                }
                Some(server)
            }
            None => None,
        };
        let discovery_port = discovery.as_ref().map(|d| d.bound_port() as u16);
        let (tx, rx) = mpsc::sync_channel(8192);
        let metadata = Arc::new(Mutex::new(BTreeMap::new()));
        let listing = Arc::new(Mutex::new(Listing::default()));
        let data_received = Arc::new(AtomicBool::new(false));
        let mut owner = Owner {
            data_received: data_received.clone(),
            settings,
            tcp,
            ws,
            udp,
            host,
            discovery,
            tcp_peers: Vec::new(),
            ws_peers: Vec::new(),
            udp_peers: Vec::new(),
            producer,
            rx,
            metadata: metadata.clone(),
            listing: listing.clone(),
            next_tcp_id: 0,
            mux: {
                let mut mux = Mux::default();
                for _ in 0..3 {
                    mux.add_listener();
                }
                mux
            },
            start: Instant::now(),
            pool: FramePool::default(),
        };
        let thread = Some(
            thread::Builder::new()
                .name("server-io".into())
                .spawn(move || owner.run(tcp_port, udp_port))?,
        );
        Ok(Self {
            data_received,
            tx,
            metadata,
            listing,
            tcp_port,
            ws_port,
            udp_port,
            discovery_port,
            thread,
        })
    }
    pub fn shutdown(&mut self) -> io::Result<()> {
        let _ = self.tx.send(Command::Stop);
        if let Some(thread) = self.thread.take() {
            thread
                .join()
                .map_err(|_| io::Error::other("socket owner panicked"))??;
        }
        Ok(())
    }
    pub fn is_finished(&self) -> bool {
        self.thread.as_ref().is_some_and(JoinHandle::is_finished)
    }
}
impl Drop for Network {
    fn drop(&mut self) {
        let _ = self.shutdown();
    }
}
fn clock(ms: i64) -> uf::Clock {
    uf::Clock {
        monotonic_ms: ms,
        unix_seconds: SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap_or_default()
            .as_secs() as i64,
    }
}
fn endpoint(ep: SocketAddrV6) -> SocketAddr {
    ep.ip().to_ipv4_mapped().map_or(SocketAddr::V6(ep), |ip| {
        SocketAddr::new(ip.into(), ep.port())
    })
}
impl Owner {
    fn joined(
        &mut self,
        listener: usize,
        inner: u32,
        address: IpAddr,
        web_socket: bool,
        name: String,
    ) -> Option<u32> {
        let id = self.mux.joined(listener, inner).ok()?;
        self.metadata
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .insert(
                id,
                Metadata {
                    address,
                    web_socket,
                },
            );
        self.producer.joined(id, name);
        Some(id)
    }
    fn run(&mut self, tcp_port: u16, udp_port: Option<u16>) -> io::Result<()> {
        loop {
            let now = self.start.elapsed().as_millis() as i64;
            for _ in 0..8192 {
                match self.rx.try_recv() {
                    Ok(Command::Stop) | Err(mpsc::TryRecvError::Disconnected) => return Ok(()),
                    Err(mpsc::TryRecvError::Empty) => break,
                    Ok(command) => {
                        self.command(command, now);
                        // Inline publication wakes the C# sender per offer
                        // (TcpTransport.cs:1967-2050,2277-2279). Give each
                        // offered frame its send turn before later ordered
                        // traffic can overtake a ready stream frame. Keep the
                        // fixed writer's coalescing/backpressure laws intact.
                        // Native Messages.cpp:529-543; FedSrv.CPP:3691-3719.
                        if !super::bootstrap::flag(
                            &self.settings.values,
                            "broadcast.immutableSnapshot",
                            true,
                        ) {
                            self.tcp_turn(now)?;
                            self.ws_turn(now)?;
                        }
                    }
                }
            }
            self.accept_tcp(now)?;
            self.tcp_turn(now)?;
            self.ws_turn(now)?;
            self.udp_turn(now)?;
            if let Some(discovery) = self.discovery.as_mut() {
                let listing = self
                    .listing
                    .lock()
                    .unwrap_or_else(|e| e.into_inner())
                    .clone();
                let snapshot = discovery::Snapshot {
                    name: &listing.name,
                    map: &listing.map,
                    players: listing.players,
                    max_players: listing.max_players,
                    version: &listing.version,
                    game_port: i32::from(tcp_port),
                    udp_port: udp_port.map(i32::from),
                    host_link: discovery::HostLink::Unknown,
                };
                for _ in 0..64 {
                    match discovery.serve_once(now, &snapshot) {
                        Ok(true) => {}
                        Ok(false) => break,
                        Err(error) if error.kind() == io::ErrorKind::WouldBlock => break,
                        Err(error) => return Err(error),
                    }
                }
            }
            thread::sleep(Duration::from_millis(1));
        }
    }
    fn accept_tcp(&mut self, now: i64) -> io::Result<()> {
        for _ in 0..256 {
            let (socket, address) = match self.tcp.accept() {
                Ok(pair) => pair,
                Err(e) if e.kind() == io::ErrorKind::WouldBlock => break,
                Err(e) if e.kind() == io::ErrorKind::Interrupted => continue,
                Err(e) => return Err(e),
            };
            // H25 exact-address admission order (TcpTransport.cs:1272-1281).
            if self.tcp_peers.len() >= self.settings.tcp.max_connections
                || self
                    .tcp_peers
                    .iter()
                    .filter(|p| p.address == address.ip())
                    .count()
                    >= self.settings.tcp.max_per_ip
                || self.tcp_peers.iter().filter(|p| p.id.is_none()).count()
                    >= self.settings.tcp.max_pending
            {
                continue;
            }
            socket.set_nonblocking(true)?;
            socket.set_nodelay(true)?;
            let writer = Writer::new(self.settings.writer, self.pool.clone(), now);
            self.tcp_peers.push(Tcp {
                id: None,
                address: address.ip(),
                reader: Reader::new(self.settings.tcp, now),
                socket,
                writer,
            });
        }
        Ok(())
    }
    fn tcp_turn(&mut self, now: i64) -> io::Result<()> {
        let mut i = 0;
        while i < self.tcp_peers.len() {
            let mut closed = false;
            for _ in 0..256 {
                let peer = &mut self.tcp_peers[i];
                match peer.reader.read(&mut peer.socket, || now) {
                    ReadOutcome::Pending => break,
                    ReadOutcome::Closed(_) => {
                        closed = true;
                        break;
                    }
                    ReadOutcome::Complete => {
                        let body = peer.reader.body().to_vec();
                        let greeting = peer.reader.is_greeting();
                        let old = peer.id;
                        let address = peer.address;
                        peer.reader.next_frame(now);
                        if greeting {
                            self.next_tcp_id = self.next_tcp_id.wrapping_add(1);
                            let Some(id) = self.joined(
                                0,
                                self.next_tcp_id,
                                address,
                                false,
                                String::from_utf8_lossy(&body).into_owned(),
                            ) else {
                                closed = true;
                                break;
                            };
                            self.tcp_peers[i].id = Some(id);
                        } else if let Some(id) = old {
                            self.data_received.store(true, Ordering::Release);
                            if self.producer.receive_owned(id, body, |_| ()).is_err() {
                                closed = true;
                                break;
                            }
                        }
                    }
                }
            }
            let peer = &mut self.tcp_peers[i];
            peer.writer.sender().poll_time(now);
            let socket = &mut peer.socket;
            // Drain ready output until the socket would block, as the C#
            // writer does. One-frame-per-poll delays SET_CLUSTER far behind
            // LOGONACK during a large resume burst and breaks live consumers.
            for _ in 0..1024 {
                let outcome =
                    peer.writer
                        .drain(now, |segments| match socket.write_vectored(segments) {
                            Ok(n) => crate::net::writer::Outcome::Sent(n),
                            Err(e) if e.kind() == io::ErrorKind::WouldBlock => {
                                crate::net::writer::Outcome::Blocked
                            }
                            Err(_) => crate::net::writer::Outcome::Error,
                        });
                if outcome != crate::net::writer::Drain::Wrote {
                    break;
                }
            }
            if peer.writer.sender().snapshot(now).reason.is_some() {
                closed = true;
            }
            if closed {
                let p = self.tcp_peers.remove(i);
                if let Some(id) = p.id {
                    if let Some(route) = self.mux.route(id) {
                        self.mux.left(route.listener, route.inner);
                    }
                    self.producer.left(id);
                }
            } else {
                i += 1;
            }
        }
        Ok(())
    }
    fn ws_turn(&mut self, now: i64) -> io::Result<()> {
        let Some(ws) = self.ws.as_mut() else {
            return Ok(());
        };
        ws.accept_ready(|| now, |_| {})?;
        let mut upgraded = Vec::new();
        ws.read_ready(
            || now,
            |event| {
                if let ws_upgrade::Event::Upgraded { token, address, .. } = event {
                    upgraded.push((token, address));
                }
            },
        );
        for (token, address) in upgraded {
            let mut lease = self
                .ws
                .as_mut()
                .unwrap()
                .detach(token)
                .ok_or_else(|| io::Error::other("upgraded socket missing"))?;
            let stream = lease
                .take_stream()
                .ok_or_else(|| io::Error::other("upgraded socket already adopted"))?;
            let socket = ws_peer::Peer::new(stream, self.settings.ws_peer.clone(), now)?;
            if let Some(id) = self.joined(1, lease.id, address, true, String::new()) {
                self.ws_peers.push(WebSocket { id, socket, lease });
            } else {
                self.ws.as_mut().unwrap().release_upgraded(&mut lease);
            }
        }
        let mut i = 0;
        while i < self.ws_peers.len() {
            let p = &mut self.ws_peers[i];
            for _ in 0..256 {
                let mut rejected = false;
                let turn = p.socket.read_ready(
                    || now,
                    |body| {
                        self.data_received.store(true, Ordering::Release);
                        if self.producer.receive_borrowed(p.id, body, |_| ()).is_err() {
                            rejected = true;
                        }
                    },
                );
                if rejected {
                    p.socket.close(ws_peer::Reason::QueueHardCap, None);
                }
                if !matches!(turn, ws_peer::Turn::Message | ws_peer::Turn::Partial) {
                    break;
                }
            }
            p.socket.monitor(now);
            let _ = p.socket.write_ready(now);
            if p.socket.is_closed() {
                let mut p = self.ws_peers.remove(i);
                if let Some(route) = self.mux.route(p.id) {
                    self.mux.left(route.listener, route.inner);
                }
                self.producer.left(p.id);
                self.ws.as_mut().unwrap().release_upgraded(&mut p.lease);
            } else {
                i += 1;
            }
        }
        Ok(())
    }
    fn udp_turn(&mut self, now: i64) -> io::Result<()> {
        let Some(socket) = self.udp.as_ref() else {
            return Ok(());
        };
        let mut buffer = [0u8; uf::MTU + 1];
        let mut pending = Vec::new();
        for _ in 0..256 {
            let (length, remote) = match socket.recv_from(&mut buffer) {
                Ok(p) => p,
                Err(e) if e.kind() == io::ErrorKind::WouldBlock => break,
                Err(e) if e.kind() == io::ErrorKind::Interrupted => continue,
                Err(e) => return Err(e),
            };
            let address = uf::normalize(remote);
            let data = &buffer[..length];
            if data.len() >= 5
                && data[4] > 4
                && let Some(index) = self.udp_peers.iter().position(|p| p.endpoint == address)
            {
                let p = &mut self.udp_peers[index];
                let inner = p.scheduler.id;
                p.scheduler.receive(data, now, &mut |event: us::Event<'_>| {
                    udp_event(socket, p.endpoint, inner, event, &mut pending)
                });
            } else {
                self.host.as_mut().unwrap().receive(
                    data,
                    address,
                    clock(now),
                    true,
                    &mut |event: uf::Event<'_>| {
                        if let uf::Event::Datagram { endpoint, bytes } = event {
                            return socket
                                .send_to(bytes, crate::server::io::endpoint(endpoint))
                                .is_ok();
                        }
                        true
                    },
                );
                if let Some(peer) = self.host.as_ref().unwrap().peer(address)
                    && !self.udp_peers.iter().any(|p| p.endpoint == address)
                {
                    self.udp_peers.push(Datagram {
                        endpoint: address,
                        outer: None,
                        scheduler: us::Peer::new(
                            peer.id,
                            peer.token,
                            false,
                            now,
                            us::Settings {
                                idle_ms: self.settings.tcp.idle_ms,
                                ..Default::default()
                            },
                        ),
                    });
                }
            }
        }
        for p in &mut self.udp_peers {
            let id = p.scheduler.id;
            p.scheduler.tick(now, &mut |event: us::Event<'_>| {
                udp_event(socket, p.endpoint, id, event, &mut pending)
            });
        }
        for event in pending {
            match event {
                UdpEvent::Joined(inner, name) => {
                    if let Some(index) = self.udp_peers.iter().position(|p| p.scheduler.id == inner)
                        && self.udp_peers[index].outer.is_none()
                    {
                        let ip = endpoint(self.udp_peers[index].endpoint).ip();
                        if let Some(id) = self.joined(
                            2,
                            inner,
                            ip,
                            false,
                            String::from_utf8_lossy(&name).into_owned(),
                        ) {
                            self.udp_peers[index].outer = Some(id);
                        } else {
                            self.udp_peers[index].scheduler.active = false;
                        }
                    }
                }
                UdpEvent::Packet(inner, body) => {
                    if let Some(id) = self
                        .udp_peers
                        .iter()
                        .find(|p| p.scheduler.id == inner)
                        .and_then(|p| p.outer)
                    {
                        self.data_received.store(true, Ordering::Release);
                        let _ = self.producer.receive_owned(id, body, |_| ());
                    }
                }
                UdpEvent::Dropped(inner) => {
                    if let Some(p) = self.udp_peers.iter_mut().find(|p| p.scheduler.id == inner) {
                        p.scheduler.active = false;
                    }
                }
            }
        }
        let host = self.host.as_mut().unwrap();
        let mut i = 0;
        while i < self.udp_peers.len() {
            let p = &self.udp_peers[i];
            host.synchronize_scheduled_peer(
                p.endpoint,
                p.scheduler.active,
                p.scheduler.published,
                p.scheduler.last_receive,
                clock(now),
            );
            if !p.scheduler.active {
                let p = self.udp_peers.remove(i);
                if let Some(id) = p.outer {
                    if let Some(route) = self.mux.route(id) {
                        self.mux.left(route.listener, route.inner);
                    }
                    self.producer.left(id);
                }
            } else {
                i += 1;
            }
        }
        host.expire(clock(now), &mut |event: uf::Event<'_>| {
            if let uf::Event::Datagram {
                endpoint: ep,
                bytes,
            } = event
            {
                return self
                    .udp
                    .as_ref()
                    .unwrap()
                    .send_to(bytes, endpoint(ep))
                    .is_ok();
            }
            true
        });
        Ok(())
    }
    fn command(&mut self, command: Command, now: i64) {
        match command {
            Command::Send {
                peer,
                bytes,
                guaranteed,
                key,
            } => {
                if let Some(p) = self.tcp_peers.iter_mut().find(|p| p.id == Some(peer)) {
                    p.writer.sender().enqueue_data(&bytes, guaranteed, key, now);
                } else if let Some(p) = self.ws_peers.iter_mut().find(|p| p.id == peer) {
                    p.socket.enqueue(&bytes, key, guaranteed, now);
                } else if let Some(p) = self.udp_peers.iter_mut().find(|p| p.outer == Some(peer))
                    && let Some(socket) = self.udp.as_ref()
                {
                    let id = p.scheduler.id;
                    let _ = p.scheduler.enqueue(
                        &bytes,
                        guaranteed,
                        key,
                        false,
                        now,
                        &mut |event: us::Event<'_>| {
                            udp_event(socket, p.endpoint, id, event, &mut Vec::new())
                        },
                    );
                    // C# UdpTransport.Enqueue signals the sender on each offer
                    // (UdpTransport.cs:200-202). Give that sender its turn here,
                    // before later keyed periodic traffic joins a large burst.
                    p.scheduler.tick(now, &mut |event: us::Event<'_>| {
                        udp_event(socket, p.endpoint, id, event, &mut Vec::new())
                    });
                }
            }
            Command::Authenticate(peer, human) => {
                // C# Server.Dispatch.cs:344 and ReconnectGrace.cs:318 mark human
                // send queues for transport.humanGraceSeconds.
                if let Some(p) = self.tcp_peers.iter().find(|p| p.id == Some(peer)) {
                    p.writer.sender().set_human(human);
                }
                if let Some(p) = self.ws_peers.iter_mut().find(|p| p.id == peer) {
                    p.socket.mark_authenticated(now);
                    p.socket.set_human(human);
                }
            }
            Command::Close(peer) => {
                if let Some(p) = self.tcp_peers.iter_mut().find(|p| p.id == Some(peer)) {
                    p.writer.sender().close_after_flush(now);
                }
                if let Some(p) = self.ws_peers.iter_mut().find(|p| p.id == peer) {
                    p.socket.close_after_flush(now);
                }
                if let Some(p) = self.udp_peers.iter_mut().find(|p| p.outer == Some(peer)) {
                    p.scheduler.close_after_flush(now);
                }
            }
            Command::Stop => {}
        }
    }
}
enum UdpEvent {
    Joined(u32, Vec<u8>),
    Packet(u32, Vec<u8>),
    Dropped(u32),
}
fn udp_event(
    socket: &UdpSocket,
    address: SocketAddrV6,
    id: u32,
    event: us::Event<'_>,
    pending: &mut Vec<UdpEvent>,
) -> bool {
    match event {
        us::Event::Datagram(bytes) => return socket.send_to(bytes, endpoint(address)).is_ok(),
        us::Event::Joined(name) => pending.push(UdpEvent::Joined(id, name.to_vec())),
        us::Event::Delivered(bytes) => pending.push(UdpEvent::Packet(id, bytes.to_vec())),
        us::Event::Dropped { .. } => pending.push(UdpEvent::Dropped(id)),
    }
    true
}
