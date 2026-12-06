//! Host-only opaque connection routing (`ServerTransportMux.cs:5-193`).
//! Native identity width: `Inc/messagecore.h:45` (DWORD). Listener IDs are
//! never packed into bits of the inner uint32; retired outer IDs never recur.
use super::writer::{Frame, Reason, Sender};
use std::collections::HashMap;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Route {
    pub listener: usize,
    pub inner: u32,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum JoinError {
    Exhausted,
    DuplicateInner,
    UnknownListener,
}
#[derive(Default)]
pub struct Mux {
    next_id: u32,
    listeners: Vec<HashMap<u32, u32>>,
    routes: HashMap<u32, Route>,
    senders: HashMap<u32, Sender>,
}
impl Mux {
    /// A retained allocation cursor is also the deterministic exhaustion seam.
    pub fn with_cursor(next_id: u32) -> Self {
        Self {
            next_id,
            ..Self::default()
        }
    }
    pub fn add_listener(&mut self) -> usize {
        let index = self.listeners.len();
        self.listeners.push(HashMap::new());
        index
    }
    /// C# increments the cursor before Dictionary.Add, so duplicate inner IDs
    /// consume an outer value even though the join fails. Exhaustion fails closed.
    pub fn joined(&mut self, listener: usize, inner: u32) -> Result<u32, JoinError> {
        let entries = self
            .listeners
            .get_mut(listener)
            .ok_or(JoinError::UnknownListener)?;
        self.next_id = self.next_id.checked_add(1).ok_or(JoinError::Exhausted)?;
        if entries.contains_key(&inner) {
            return Err(JoinError::DuplicateInner);
        }
        let outer = self.next_id;
        entries.insert(inner, outer);
        self.routes.insert(outer, Route { listener, inner });
        Ok(outer)
    }
    pub fn bind_sender(&mut self, outer: u32, sender: Sender) -> bool {
        if !self.routes.contains_key(&outer) {
            return false;
        }
        self.senders.insert(outer, sender);
        true
    }
    pub fn outer(&self, listener: usize, inner: u32) -> Option<u32> {
        self.listeners.get(listener)?.get(&inner).copied()
    }
    pub fn route(&self, outer: u32) -> Option<Route> {
        self.routes.get(&outer).copied()
    }
    pub fn left(&mut self, listener: usize, inner: u32) -> Option<u32> {
        let outer = self.listeners.get_mut(listener)?.remove(&inner)?;
        self.routes.remove(&outer);
        self.senders.remove(&outer);
        Some(outer)
    }
    pub fn cursor(&self) -> u32 {
        self.next_id
    }
    pub fn send(&self, outer: u32, frame: &Frame, guaranteed: bool, key: i32, now_ms: i64) {
        if let Some(sender) = self.senders.get(&outer) {
            sender.enqueue(frame.clone(), guaranteed, key, now_ms);
        }
    }
    /// `ServerTransportMux` routes individual sends; it has no C# fan-out API.
    /// This convenience preserves that call order, sharing the immutable lease
    /// once framed by the caller (C# currently copies EnqueueData per peer).
    pub fn fan_out(&self, targets: &[u32], frame: &Frame, guaranteed: bool, key: i32, now_ms: i64) {
        for &outer in targets {
            self.send(outer, frame, guaranteed, key, now_ms);
        }
    }
    pub fn close_after_flush(&self, outer: u32, now_ms: i64) {
        if let Some(sender) = self.senders.get(&outer) {
            sender.close_after_flush(now_ms);
        }
    }
    pub fn close(&self, outer: u32, reason: Reason) {
        if let Some(sender) = self.senders.get(&outer) {
            sender.close(reason);
        }
    }
}
