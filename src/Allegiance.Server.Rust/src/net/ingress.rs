//! RS-H26: the ordering/ownership half of `ServerHost.cs:2290-2686`.
//!
//! Native serial message ownership: `_Utility/Messages.cpp:313-329,916-935,
//! 1012-1022`; the bounded rotating scheduler is C# port policy (P646/P673/
//! P1023/P1101), not an invented native rule. Selection is round-robin, delivery
//! is `(peer, FIFO)`. A drain freezes arrivals AND decoder-ready sequence.
//!
//! Producers clone a short-publication-lock handle. Decode runs outside that
//! lock and cannot access world state. `P` is the consumer's state-independent
//! predecode result, including errors (`InboundPacket.cs:9-25`); H34 supplies
//! handler-specific codecs. No decode error changes admission or charges.
//! A borrowed body is copied only AFTER admission. Owned Vecs transfer intact.
//! All retained bytes live until their handler returns, including failures and
//! nested drains. Queues, event slots, batches and borrowed bodies are reused.

use std::collections::{HashMap, HashSet, VecDeque};
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::sync::{Arc, Mutex, MutexGuard};

#[derive(Clone, Copy, Debug)]
pub struct Settings {
    pub predecode: bool,
    pub max_bytes_per_peer: i64,
    pub overhead_bytes: i64,
    pub max_events_per_peer: i32,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            predecode: false,
            max_bytes_per_peer: 4 * 1024 * 1024,
            overhead_bytes: 96,
            max_events_per_peer: 2048,
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Limits {
    pub events: i64,
    pub per_peer: i32,
}
impl Default for Limits {
    fn default() -> Self {
        Self {
            events: 8192,
            per_peer: 256,
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Refusal {
    Bytes,
    Events,
    /// Predecode publication was closed (or no join was published).
    Closed,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Rejected {
    pub reason: Refusal,
    pub charge: i64,
}
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Charge {
    pub bytes: i64,
    pub events: i32,
}
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Totals {
    pub drained: u64,
    pub deferred: u64,
    pub packets_received: u64,
}
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct DrainResult {
    pub processed: usize,
    pub deferred: usize,
    pub failures: usize,
}

/// Storage observations distinguish reusable capacity from live event bodies.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Storage {
    pub live_events: usize,
    pub event_slots: usize,
    pub pooled_bodies: usize,
    pub pooled_body_bytes: usize,
    pub active_lanes: usize,
    pub spare_lanes: usize,
    pub spare_lane_slots: usize,
    pub reusable_batch_slots: usize,
}

/// A view is valid only for the handler invocation. Copying it cannot extend
/// the body lifetime; retaining bytes explicitly requires a consumer-owned copy.
#[derive(Debug)]
pub enum Event<'a, P> {
    Joined {
        peer: u32,
        name: &'a str,
    },
    Packet {
        peer: u32,
        body: &'a [u8],
        prepared: Option<&'a P>,
    },
    Left {
        peer: u32,
    },
    SessionLost,
}
impl<P> Event<'_, P> {
    pub fn peer(&self) -> u32 {
        match *self {
            Self::Joined { peer, .. } | Self::Packet { peer, .. } | Self::Left { peer } => peer,
            Self::SessionLost => u32::MAX,
        }
    }
}

enum Stored<P> {
    Joined(u32, String),
    Packet {
        peer: u32,
        body: Option<Vec<u8>>,
        len: usize,
        prepared: Option<P>,
        ready: u64,
    },
    Left(u32),
    SessionLost,
}
impl<P> Stored<P> {
    fn peer(&self) -> u32 {
        match *self {
            Self::Joined(peer, _) | Self::Packet { peer, .. } | Self::Left(peer) => peer,
            Self::SessionLost => u32::MAX,
        }
    }
    fn view(&self) -> Event<'_, P> {
        match self {
            Self::Joined(peer, name) => Event::Joined { peer: *peer, name },
            Self::Packet {
                peer,
                body,
                prepared,
                ..
            } => Event::Packet {
                peer: *peer,
                body: body.as_ref().expect("only ready packets are selected"),
                prepared: prepared.as_ref(),
            },
            Self::Left(peer) => Event::Left { peer: *peer },
            Self::SessionLost => Event::SessionLost,
        }
    }
}
struct Slot<P> {
    generation: u64,
    event: Option<Stored<P>>,
}
struct Shared<P> {
    settings: Settings,
    arrivals: VecDeque<usize>,
    slots: Vec<Slot<P>>,
    free: Vec<usize>,
    bodies: Vec<Vec<u8>>,
    active_bodies: usize,
    body_pool_limit: usize,
    accounts: HashMap<u32, Charge>,
    publications: HashSet<u32>,
    ready_sequence: u64,
    packets_received: u64,
}
impl<P> Shared<P> {
    fn enqueue(&mut self, event: Stored<P>) -> (usize, u64) {
        let index = self.free.pop().unwrap_or_else(|| {
            self.slots.push(Slot {
                generation: 0,
                event: None,
            });
            self.slots.len() - 1
        });
        let slot = &mut self.slots[index];
        slot.generation = slot
            .generation
            .checked_add(1)
            .expect("event generation exhausted");
        slot.event = Some(event);
        self.arrivals.push_back(index);
        (index, slot.generation)
    }
    fn reserve(&mut self, peer: u32, len: usize) -> Result<i64, Rejected> {
        let charge = i64::try_from(len).expect("body fits i64") + self.settings.overhead_bytes;
        let account = self.accounts.entry(peer).or_default();
        account.bytes += charge;
        if account.bytes > self.settings.max_bytes_per_peer {
            account.bytes = (account.bytes - charge).max(0);
            return Err(Rejected {
                reason: Refusal::Bytes,
                charge,
            });
        }
        account.events += 1;
        if account.events > self.settings.max_events_per_peer {
            account.events = (account.events - 1).max(0);
            account.bytes = (account.bytes - charge).max(0);
            return Err(Rejected {
                reason: Refusal::Events,
                charge,
            });
        }
        self.active_bodies += 1;
        self.body_pool_limit = self.body_pool_limit.max(self.active_bodies);
        Ok(charge)
    }
    fn reserve_receive(&mut self, peer: u32, len: usize) -> Result<i64, Rejected> {
        // Receive checks publication membership, but the existing RS-H05
        // TestQueuePendingReceive seam calls EnqueueReceive directly.
        if self.settings.predecode && !self.publications.contains(&peer) {
            return Err(Rejected {
                reason: Refusal::Closed,
                charge: len as i64 + self.settings.overhead_bytes,
            });
        }
        self.reserve(peer, len)
    }
    fn release(&mut self, peer: u32, len: usize) {
        // ServerHost.cs:2650-2686: never insert a retired peer's account.
        if let Some(account) = self.accounts.get_mut(&peer) {
            account.bytes = (account.bytes - len as i64 - self.settings.overhead_bytes).max(0);
            account.events = (account.events - 1).max(0);
        }
    }
    fn recycle_body(&mut self, mut body: Vec<u8>) {
        self.active_bodies -= 1;
        body.clear();
        // Owned-only producers transfer fresh allocations. Retain at most the
        // observed simultaneous-body peak, not one buffer per historical event.
        if self.bodies.len() < self.body_pool_limit {
            self.bodies.push(body);
        }
    }
}

/// Cloneable producer endpoint. IO threads publish; the tick never waits for a
/// decoder. The mutex protects publication/accounting, never handler execution.
pub struct Producer<P> {
    shared: Arc<Mutex<Shared<P>>>,
}
impl<P> Clone for Producer<P> {
    fn clone(&self) -> Self {
        Self {
            shared: Arc::clone(&self.shared),
        }
    }
}
impl<P> Producer<P> {
    fn lock(&self) -> MutexGuard<'_, Shared<P>> {
        self.shared
            .lock()
            .expect("ingress publication lock poisoned")
    }
    pub fn joined(&self, peer: u32, name: String) {
        let mut s = self.lock();
        if s.settings.predecode {
            s.publications.insert(peer);
        }
        s.enqueue(Stored::Joined(peer, name));
    }
    pub fn left(&self, peer: u32) {
        let mut s = self.lock();
        s.publications.remove(&peer);
        s.enqueue(Stored::Left(peer));
    }
    pub fn session_lost(&self) {
        self.lock().enqueue(Stored::SessionLost);
    }
    pub fn charge(&self, peer: u32) -> Charge {
        self.lock().accounts.get(&peer).copied().unwrap_or_default()
    }
    pub fn accounting_peers(&self) -> usize {
        self.lock().accounts.len()
    }
    /// Called by the ordered leave handler, as by C# ReleasePeer. It is NOT a
    /// receive-worker operation: a pending head must carry its leave with it.
    pub fn remove_peer_accounting(&self, peer: u32) {
        self.lock().accounts.remove(&peer);
    }
    pub fn arrivals(&self) -> usize {
        self.lock().arrivals.len()
    }
    pub fn pooled_bodies(&self) -> usize {
        self.lock().bodies.len()
    }

    /// Reserve before copying H25's borrowed scratch. The decoder receives only
    /// immutable owned bytes, outside the publication lock.
    pub fn receive_borrowed(
        &self,
        peer: u32,
        bytes: &[u8],
        prepare: impl FnOnce(&[u8]) -> P,
    ) -> Result<(), Rejected> {
        let (body, ticket) = {
            let mut s = self.lock();
            s.reserve_receive(peer, bytes.len())?;
            let mut body = s.bodies.pop().unwrap_or_default();
            body.clear();
            body.extend_from_slice(bytes);
            let ticket = s.settings.predecode.then(|| {
                s.enqueue(Stored::Packet {
                    peer,
                    body: None,
                    len: bytes.len(),
                    prepared: None,
                    ready: u64::MAX,
                })
            });
            if ticket.is_none() {
                s.enqueue(Stored::Packet {
                    peer,
                    len: body.len(),
                    body: Some(body),
                    prepared: None,
                    ready: 0,
                });
                s.packets_received += 1;
                return Ok(());
            }
            (body, ticket.expect("predecode placeholder"))
        };
        let prepared = prepare(&body);
        self.complete(ticket, body, prepared, true);
        Ok(())
    }
    /// Transfers the exact allocation. Rejected owned bodies are dropped;
    /// borrowed refusals allocate/copy nothing, matching the C# body paths.
    pub fn receive_owned(
        &self,
        peer: u32,
        body: Vec<u8>,
        prepare: impl FnOnce(&[u8]) -> P,
    ) -> Result<(), Rejected> {
        let ticket = {
            let mut s = self.lock();
            s.reserve_receive(peer, body.len())?;
            if !s.settings.predecode {
                s.enqueue(Stored::Packet {
                    peer,
                    len: body.len(),
                    body: Some(body),
                    prepared: None,
                    ready: 0,
                });
                s.packets_received += 1;
                return Ok(());
            }
            s.enqueue(Stored::Packet {
                peer,
                body: None,
                len: body.len(),
                prepared: None,
                ready: u64::MAX,
            })
        };
        let prepared = prepare(&body);
        self.complete(ticket, body, prepared, true);
        Ok(())
    }
    /// Existing RS-H05 late-ready seam, also useful to split worker decoding
    /// from publication. Complete exactly once; a pending ticket keeps its lane
    /// and reservation indefinitely, as does an unfinished C# receive worker.
    pub fn begin_pending_owned(&self, peer: u32, body: Vec<u8>) -> Result<Pending<P>, Rejected> {
        let mut s = self.lock();
        s.reserve(peer, body.len())?;
        let ticket = s.enqueue(Stored::Packet {
            peer,
            body: None,
            len: body.len(),
            prepared: None,
            ready: u64::MAX,
        });
        Ok(Pending {
            producer: self.clone(),
            ticket,
            body,
        })
    }
    fn complete(&self, ticket: (usize, u64), body: Vec<u8>, prepared: P, count_receive: bool) {
        let mut s = self.lock();
        let sequence = s
            .ready_sequence
            .checked_add(1)
            .expect("decode sequence exhausted");
        let slot = &mut s.slots[ticket.0];
        assert_eq!(slot.generation, ticket.1, "stale decode completion");
        let Some(Stored::Packet {
            body: target,
            prepared: result,
            ready,
            ..
        }) = &mut slot.event
        else {
            panic!("pending decode slot retired");
        };
        assert!(target.is_none(), "decode completion published twice");
        *target = Some(body);
        *result = Some(prepared);
        *ready = sequence;
        s.ready_sequence = sequence;
        if count_receive {
            s.packets_received += 1;
        }
    }
}
#[must_use = "a pending decode must be completed to unblock its peer lane"]
pub struct Pending<P> {
    producer: Producer<P>,
    ticket: (usize, u64),
    body: Vec<u8>,
}
impl<P> Pending<P> {
    pub fn body(&self) -> &[u8] {
        &self.body
    }
    pub fn complete(self, prepared: P) {
        self.producer
            .complete(self.ticket, self.body, prepared, false);
    }
}

/// Single tick owner. Callbacks may enqueue and may recursively drain; each
/// live batch owns independent storage. A Result error or unwinding panic costs
/// only that event; charge release precedes the callback, body recycling follows.
pub struct Ingress<P> {
    producer: Producer<P>,
    lanes: HashMap<u32, VecDeque<usize>>,
    order: Vec<u32>,
    spare_lanes: Vec<VecDeque<usize>>,
    batches: Vec<Vec<(u32, usize, Stored<P>)>>,
    handled: HashMap<u32, i32>,
    last_selected_peer: u32,
    totals: Totals,
}
impl<P> Ingress<P> {
    pub fn new(settings: Settings) -> Self {
        Self {
            producer: Producer {
                shared: Arc::new(Mutex::new(Shared {
                    settings,
                    arrivals: VecDeque::new(),
                    slots: Vec::new(),
                    free: Vec::new(),
                    bodies: Vec::new(),
                    active_bodies: 0,
                    body_pool_limit: 0,
                    accounts: HashMap::new(),
                    publications: HashSet::new(),
                    ready_sequence: 0,
                    packets_received: 0,
                })),
            },
            lanes: HashMap::new(),
            order: Vec::new(),
            spare_lanes: Vec::new(),
            batches: Vec::new(),
            handled: HashMap::new(),
            last_selected_peer: 0,
            totals: Totals::default(),
        }
    }
    pub fn producer(&self) -> Producer<P> {
        self.producer.clone()
    }
    pub fn totals(&self) -> Totals {
        Totals {
            packets_received: self.producer.lock().packets_received,
            ..self.totals
        }
    }
    pub fn storage(&self) -> Storage {
        let shared = self.producer.lock();
        Storage {
            live_events: shared.slots.iter().filter(|s| s.event.is_some()).count(),
            event_slots: shared.slots.len(),
            pooled_bodies: shared.bodies.len(),
            pooled_body_bytes: shared.bodies.iter().map(Vec::capacity).sum(),
            active_lanes: self.lanes.len(),
            spare_lanes: self.spare_lanes.len(),
            spare_lane_slots: self.spare_lanes.iter().map(VecDeque::capacity).sum(),
            reusable_batch_slots: self.batches.iter().map(Vec::capacity).sum(),
        }
    }
    /// Explicit safe match-boundary retirement of excess BODY capacity. Live
    /// events/decoders/handlers retain their own bytes. No gameplay admission
    /// cap is introduced; the next genuine peak may grow storage again.
    pub fn trim_body_pool(&mut self, max_bodies: usize, max_body_capacity: usize) {
        let mut shared = self.producer.lock();
        shared.bodies.retain(|b| b.capacity() <= max_body_capacity);
        shared.bodies.truncate(max_bodies);
        shared.body_pool_limit = max_bodies.max(shared.active_bodies);
        shared.bodies.shrink_to_fit();
    }
    /// Canonical diagnostic view of carried lanes, sorted by peer then FIFO.
    /// This allocating observation is outside steady-state ingress costs.
    pub fn visit_carried(&self, mut visit: impl FnMut(u32, Event<'_, P>, bool, usize)) {
        let s = self.producer.lock();
        for peer in &self.order {
            for index in &self.lanes[peer] {
                let event = s.slots[*index].event.as_ref().expect("live lane slot");
                // Pending bodies are owned by the decoder, so use a separate
                // readiness indicator rather than expose a nonexistent view.
                match event {
                    Stored::Packet {
                        peer,
                        body: None,
                        len,
                        ..
                    } => visit(
                        *peer,
                        Event::Packet {
                            peer: *peer,
                            body: &[],
                            prepared: None,
                        },
                        false,
                        *len,
                    ),
                    _ => visit(
                        *peer,
                        event.view(),
                        true,
                        match event {
                            Stored::Packet { len, .. } => *len,
                            _ => 0,
                        },
                    ),
                }
            }
        }
    }
    pub fn drain<E>(
        &mut self,
        limits: Limits,
        mut handle: impl FnMut(&mut Self, Event<'_, P>) -> Result<(), E>,
    ) -> DrainResult {
        self.drain_with_boundary(limits, |_| {}, &mut handle)
    }
    /// Boundary observer is a test-only scheduler seam: invoked after freezing
    /// ready-through and FIFO count, before pulling. It can publish a late-ready
    /// or arrival without racing wall time; neither becomes eligible this drain.
    pub fn drain_with_boundary<E>(
        &mut self,
        limits: Limits,
        boundary: impl FnOnce(&Producer<P>),
        mut handle: impl FnMut(&mut Self, Event<'_, P>) -> Result<(), E>,
    ) -> DrainResult {
        let (ready_through, snapshot) = {
            let s = self.producer.lock();
            (s.ready_sequence, s.arrivals.len())
        };
        boundary(&self.producer);
        let mut selected = self.batches.pop().unwrap_or_default();
        {
            let mut s = self.producer.lock();
            for _ in 0..snapshot {
                let Some(index) = s.arrivals.pop_front() else {
                    break;
                };
                let peer = s.slots[index].event.as_ref().expect("queued slot").peer();
                let lane = self.lanes.entry(peer).or_insert_with(|| {
                    self.order.push(peer);
                    self.spare_lanes.pop().unwrap_or_default()
                });
                lane.push_back(index);
            }
            self.order.sort_unstable();
            let mut idx = self
                .order
                .iter()
                .position(|p| *p > self.last_selected_peer)
                .unwrap_or(0);
            let mut skips = 0;
            while !self.order.is_empty() && (selected.len() as i64) < limits.events {
                let peer = self.order[idx];
                let done = self.handled.get(&peer).copied().unwrap_or(0);
                let lane = self.lanes.get_mut(&peer).expect("ordered lane");
                let index = lane[0];
                let pending = matches!(s.slots[index].event, Some(Stored::Packet { ready, .. }) if ready > ready_through);
                // C# checks done >= fairShare only when the dictionary entry
                // exists: zero/negative shares still select one event per peer.
                if (self.handled.contains_key(&peer) && done >= limits.per_peer) || pending {
                    skips += 1;
                    if skips >= self.order.len() {
                        break;
                    }
                    idx = (idx + 1) % self.order.len();
                    continue;
                }
                skips = 0;
                lane.pop_front();
                let event = s.slots[index].event.take().expect("selected slot");
                s.free.push(index);
                selected.push((peer, selected.len(), event));
                self.last_selected_peer = peer;
                self.handled.insert(peer, done + 1);
                if lane.is_empty() {
                    let lane = self.lanes.remove(&peer).expect("empty lane");
                    if self.spare_lanes.len() < 512 && lane.capacity() <= 32 {
                        self.spare_lanes.push(lane);
                    }
                    self.order.remove(idx);
                    if self.order.is_empty() {
                        break;
                    }
                    if idx == self.order.len() {
                        idx = 0;
                    }
                    skips = 0;
                } else {
                    idx = (idx + 1) % self.order.len();
                }
            }
        }
        selected.sort_unstable_by_key(|(peer, sequence, _)| (*peer, *sequence));
        self.handled.clear();
        if self.handled.capacity() > 1024 {
            self.handled.shrink_to_fit();
        }
        let mut result = DrainResult {
            processed: selected.len(),
            ..DrainResult::default()
        };
        for (_, _, event) in selected.drain(..) {
            if let Stored::Packet {
                peer,
                body: Some(body),
                ..
            } = &event
            {
                self.producer.lock().release(*peer, body.len());
            }
            if !matches!(
                catch_unwind(AssertUnwindSafe(|| handle(self, event.view()))),
                Ok(Ok(()))
            ) {
                result.failures += 1;
            }
            if let Stored::Packet {
                body: Some(body), ..
            } = event
            {
                self.producer.lock().recycle_body(body);
            }
        }
        if selected.capacity() > 8192 {
            selected.shrink_to(8192);
        }
        self.batches.push(selected);
        if self.order.capacity() > 1024 && self.order.len() <= 512 {
            self.order.shrink_to_fit();
        }
        if self.lanes.capacity() > 1024 && self.lanes.len() <= 512 {
            self.lanes.shrink_to_fit();
        }
        result.deferred = self.lanes.values().map(VecDeque::len).sum();
        self.totals.drained += result.processed as u64;
        self.totals.deferred += result.deferred as u64;
        result
    }
}
