//! Client half of UdpTransport.Scheduling.cs:59-76,175-190; H28 owns the
//! handshake validation. The join observer separately checks its absolute
//! inclusive deadline (UdpTransport.cs:153-164); service can run on any IO turn.
use super::{Event, Peer, Settings, Sink};
use crate::net::udp_frame::{ClientHandshake, Entropy, HandshakeProgress, Refusal};
use std::{io, net::SocketAddrV6};
pub struct Client {
    pub handshake: ClientHandshake,
    pub peer: Option<Peer>,
    pub last_handshake: i64,
    endpoint: SocketAddrV6,
    settings: Settings,
    pub running: bool,
    pub established: bool,
}
impl Client {
    pub fn new(
        endpoint: SocketAddrV6,
        greeting: &[u8],
        entropy: &mut impl Entropy,
        mut settings: Settings,
    ) -> io::Result<Self> {
        settings.host = false;
        Ok(Self {
            handshake: ClientHandshake::new(endpoint, greeting, entropy)?,
            peer: None,
            last_handshake: 0,
            endpoint,
            settings,
            running: true,
            established: false,
        })
    }
    pub fn service(&mut self, now: i64, sink: &mut impl Sink) {
        if !self.running {
            return;
        }
        if let Some(p) = self.peer.as_mut() {
            p.tick(now, sink);
        } else if let Some(hello) = self
            .handshake
            .pending()
            .filter(|_| now - self.last_handshake >= 200)
        {
            sink.event(Event::Datagram(hello));
            self.last_handshake = now;
        }
    }
    pub fn receive(
        &mut self,
        data: &[u8],
        endpoint: SocketAddrV6,
        now: i64,
        sink: &mut impl Sink,
    ) -> HandshakeProgress {
        if endpoint != self.endpoint {
            return HandshakeProgress::Ignored;
        }
        if let Some(p) = self.peer.as_mut() {
            p.receive(data, now, sink);
            return HandshakeProgress::Ignored;
        }
        let progress = self.handshake.receive(data, endpoint);
        match progress {
            HandshakeProgress::ConfirmReady => self.last_handshake = 0,
            HandshakeProgress::Accepted => {
                let mut p = Peer::new(
                    1,
                    self.handshake.token().unwrap(),
                    true,
                    now,
                    self.settings.clone(),
                );
                let greeting = self.handshake.take_reserved_greeting().unwrap();
                // Reservation precedes exposing the accepted peer to application sends.
                p.enqueue(&greeting, true, 0, true, now, sink)
                    .expect("H28 bounded greeting");
                self.peer = Some(p);
            }
            HandshakeProgress::Ignored => {}
        }
        progress
    }
    pub fn next_wait(&self, now: i64) -> Option<i32> {
        if !self.running {
            return None;
        }
        let due = if let Some(p) = self.peer.as_ref().filter(|p| p.active) {
            p.next_due(now)
        } else if self.handshake.pending().is_some() {
            self.last_handshake + 200
        } else {
            return None;
        };
        Some((due - now).clamp(0, i32::MAX as i64) as i32)
    }
    /// Called by the join observer after H28 acceptance, under the same IO
    /// ownership as receive. Loss before this point permits the factory's IO
    /// fallback and suppresses the established-session lost callback.
    pub fn complete_join(&mut self) -> Result<(), Refusal> {
        if self.peer.as_ref().is_none_or(|p| !p.active) {
            return Err("UDP connection closed during handshake");
        }
        self.established = true;
        Ok(())
    }
    pub fn check_join_timeout(&self, elapsed: i64) -> Result<(), Refusal> {
        self.handshake
            .check_timeout(elapsed, self.settings.handshake_ms)
    }
}
