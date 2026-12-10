//! Safe process signal adapter. C# Server.Lifecycle.cs:2916-2945.
use crate::service::admin::drain::Trigger;
use signal_hook::{
    SigId,
    consts::signal::{SIGINT, SIGTERM},
    flag, low_level,
};
use std::{
    io,
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
    },
};

/// Registrations are held until orderly teardown completes. No signal handler
/// touches a socket, world, allocator, console, mutex or directory client.
pub struct Signals {
    interrupt: Arc<AtomicBool>,
    terminate: Arc<AtomicBool>,
    registrations: Vec<SigId>,
}
impl Signals {
    pub fn install() -> io::Result<Self> {
        let mut result = Self {
            interrupt: Arc::new(AtomicBool::new(false)),
            terminate: Arc::new(AtomicBool::new(false)),
            registrations: Vec::with_capacity(2),
        };
        result
            .registrations
            .push(flag::register(SIGINT, result.interrupt.clone())?);
        result
            .registrations
            .push(flag::register(SIGTERM, result.terminate.clone())?);
        Ok(result)
    }
    pub fn trigger(&self) -> Option<Trigger> {
        if self.interrupt.load(Ordering::Relaxed) {
            Some(Trigger::Sigint)
        } else if self.terminate.load(Ordering::Relaxed) {
            Some(Trigger::Sigterm)
        } else {
            None
        }
    }
}
impl Drop for Signals {
    fn drop(&mut self) {
        for registration in self.registrations.drain(..) {
            low_level::unregister(registration);
        }
    }
}
