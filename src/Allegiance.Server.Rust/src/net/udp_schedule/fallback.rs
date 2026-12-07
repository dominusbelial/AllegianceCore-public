//! TransportFactory.cs:32-71; NatTraversalClient.cs:9,60-101;
//! DualTransport.cs:9-23 composes TCP first / UDP second through H27's Mux.
//! No automatic switch after a session is established; reconnect owns that loss.
use super::super::mux::{JoinError, Mux, Route};
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Failure {
    Timeout,
    Io,
    Socket,
    Cancelled,
    Argument,
    Other,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Decision {
    Tcp,
    Propagate,
    SessionLost,
}
pub fn failed_udp(
    error: Failure,
    cancelled: bool,
    established: bool,
    internet_join: bool,
) -> Decision {
    if established {
        return Decision::SessionLost;
    }
    if internet_join || cancelled {
        return Decision::Propagate;
    }
    match error {
        Failure::Timeout | Failure::Io | Failure::Socket => Decision::Tcp,
        _ => Decision::Propagate,
    }
}
pub fn selected_port(port: u16, explicit: Option<u16>, environment: Option<u16>) -> u16 {
    let selected = explicit.or(environment).unwrap_or(port);
    if selected == 0 { port } else { selected }
}
pub struct Dual {
    pub mux: Mux,
    pub tcp: usize,
    pub udp: usize,
}
impl Default for Dual {
    fn default() -> Self {
        Self::new()
    }
}
impl Dual {
    pub fn new() -> Self {
        let mut mux = Mux::default();
        let tcp = mux.add_listener();
        let udp = mux.add_listener();
        Self { mux, tcp, udp }
    }
    pub fn joined(&mut self, udp: bool, inner: u32) -> Result<u32, JoinError> {
        self.mux
            .joined(if udp { self.udp } else { self.tcp }, inner)
    }
    pub fn source(&self, udp: bool, inner: u32) -> Option<u32> {
        self.mux.outer(if udp { self.udp } else { self.tcp }, inner)
    }
    pub fn route(&self, outer: u32) -> Option<Route> {
        self.mux.route(outer)
    }
}
