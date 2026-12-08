//! RS-H60 — the frozen per-tick broadcast snapshot and its ordered
//! publication: capture-ordered offers per recipient, submit-time
//! coalescing, freshness gating against the pending snapshot, post-publish
//! actions in capture order, send-failure containment, buffer ownership and
//! lease reuse from the pool, and the pending stream index.
//!
//! This is a port of the C# publisher design (`src/Allegiance.Server/
//! BroadcastSnapshot.cs` — `BroadcastPublisher`, `BroadcastSnapshot`,
//! `BroadcastDelivery`; `BroadcastPool.cs`; `PooledPosePacket.cs`; the
//! builder lifecycle in `Server.BroadcastSnapshot.cs`). The frozen snapshot
//! itself is a **C#-port policy**: native Allegiance sends per message with
//! explicit flush flags (`FedSrv/FedSrv.CPP:501` —
//! `g.fm.SendMessages(conn, FM_GUARANTEED, FM_FLUSH)`; side-group sends at
//! `FedSrv/FedSrv.CPP:2316`), and native has no snapshot/publisher split —
//! every rule below cites the C# oracle; native lines are named only where
//! the per-recipient ordered send/flush contract originates.
//!
//! Port policy notes (behaviour-identical, mechanics differ):
//!
//! * C# encodes with `Parallel.For` and offers `ReadOnlyMemory<byte>` slices
//!   of pooled buffers outside every lock. Rust offers from one reusable
//!   scratch slab (grown once at warm-up, then zero steady-state allocation),
//!   so the offer phase holds no store lock and the builder/submit path never
//!   contends with a blocked sink. The bytes on the wire, their order, the
//!   lane, the key and the guarantee are identical.
//! * The publisher runs on its own thread (named `broadcast-publish`, the C#
//!   thread name) with `Mutex`/`Condvar`; there is no async runtime.
//! * The C# `PublishAllocatedBytes`/timing counters are not ported: the
//!   zero-steady-state-allocation claim is proven by a counting allocator in
//!   `tests/Allegiance.Server.Rust.Tests/publisher_alloc.rs` instead.

use std::collections::HashSet;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Arc, Condvar, Mutex, MutexGuard};
use std::thread::JoinHandle;

use crate::wire::frame::crc;

/// Connection identity width (native `Inc/messagecore.h:45`, DWORD), matching
/// the RS-H27 mux.
pub type PeerId = u32;

/// `BroadcastCategory` (`src/Allegiance.Server/BroadcastTelemetry.cs:32-39`).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
#[repr(u8)]
pub enum Category {
    Other = 0,
    HeavyShipUpdates = 1,
    LightRankedPose = 2,
    ReliableKeyed = 3,
    ChatLobby = 4,
}

/// One captured delivery (`BroadcastDelivery`, `BroadcastSnapshot.cs:53-55`).
/// Copyable: the same packet may be delivered to several recipients and the
/// ordering lives only in the snapshot's delivery list.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Delivery {
    pub peer: PeerId,
    pub packet: PacketId,
    pub key: i32,
    pub guaranteed: bool,
    pub category: Category,
    pub split_bytes: i32,
}

/// A packet slot in the publisher's store. Frozen slots own immutable encoded
/// bytes (`BroadcastPacket(byte[])`, `BroadcastSnapshot.cs:37-45`); pooled
/// slots are leases on a bucketed slab whose CRC is sealed lazily at first
/// encode (`PooledPosePacket.EncodeMemory`, `PooledPosePacket.cs:35-45`).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub struct PacketId(pub u32);

/// A leased slab identity. Slab buffers are pooled and reused; an outstanding
/// lease is never handed out again (`PooledPosePacket.Rent`,
/// `PooledPosePacket.cs:23-31`).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub struct LeaseId(pub u32);

/// What the sink sees for one offer: the delivery, the lease identity when the
/// packet is a pooled lease, and the exact offered bytes.
#[derive(Clone, Copy, Debug)]
pub struct Offer<'a> {
    pub delivery: &'a Delivery,
    pub lease: Option<LeaseId>,
    pub bytes: &'a [u8],
}

/// A send refusal. C# contains any sink exception per delivery
/// (`BroadcastSnapshot.cs:270-273`); the message text is harness-only.
#[derive(Clone, Debug)]
pub struct SendFailure(pub String);

/// The transport sink. Called once per non-stale delivery, in capture order,
/// outside every publisher lock. Returning `Err` contains the failure exactly
/// like a C# sink exception: the frame is dropped for this snapshot and the
/// pipeline continues — the failed frame itself is never retried, but the next
/// attempt for the same stream may succeed.
pub type Sink = Box<dyn FnMut(&Offer<'_>) -> Result<(), SendFailure> + Send>;

/// The publisher's observable counters (`BroadcastSnapshot.cs:96-99`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Counters {
    pub coalesced_snapshots: u64,
    pub dropped_stream_frames: u64,
    pub published_snapshots: u64,
    pub snapshot_containers_created: u64,
    pub encode_failures: u64,
}

#[derive(Default)]
struct CountersInner {
    coalesced_snapshots: AtomicU64,
    dropped_stream_frames: AtomicU64,
    published_snapshots: AtomicU64,
    snapshot_containers_created: AtomicU64,
    encode_failures: AtomicU64,
}

impl CountersInner {
    fn snapshot(&self) -> Counters {
        Counters {
            coalesced_snapshots: self.coalesced_snapshots.load(Ordering::Relaxed),
            dropped_stream_frames: self.dropped_stream_frames.load(Ordering::Relaxed),
            published_snapshots: self.published_snapshots.load(Ordering::Relaxed),
            snapshot_containers_created: self.snapshot_containers_created.load(Ordering::Relaxed),
            encode_failures: self.encode_failures.load(Ordering::Relaxed),
        }
    }
}

/// `BroadcastSnapshot` (`BroadcastSnapshot.cs:58-68`): one tick's ordered
/// deliveries plus the post-publish actions, reusable through `reset`.
#[derive(Default)]
struct Snapshot {
    tick: i64,
    deliveries: Vec<Delivery>,
    after_publish: Vec<Box<dyn FnMut() + Send>>,
}

impl Snapshot {
    fn reset(&mut self, tick: i64) {
        self.tick = tick;
        self.deliveries.clear();
        self.after_publish.clear();
    }
}

/// A snapshot handed to the builder by [`Publisher::rent`]
/// (`BroadcastPublisher.Rent`, `BroadcastSnapshot.cs:103-111`). Dropping it
/// without [`Publisher::submit`] is the **aborted builder**: nothing is
/// published, and the container and any leased slabs stay checked out (C#
/// leaks them to the GC the same way — the pool never sees them again).
pub struct Rented(Snapshot);

/// Builder options ([`Publisher::new`]).
#[derive(Clone, Copy, Debug, Default)]
pub struct Options {
    /// `broadcast.pendingStreamIndex` (`Server.BroadcastSnapshot.cs:50-55`,
    /// `BroadcastSnapshot.cs:88-90`): rebuild a `(peer, key)` index of the
    /// pending snapshot on every submit and consult it in the freshness gate
    /// instead of the linear scan.
    pub pending_stream_index: bool,
}

/// `BeginBroadcastSnapshot`'s refusal (`Server.BroadcastSnapshot.cs:143-146`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct AlreadyBuilding;

enum Slot {
    /// Immutable owned bytes; never returned to the lease pool
    /// (`BroadcastPacket.Release` is a no-op, `BroadcastSnapshot.cs:44`).
    Frozen(Vec<u8>),
    /// A sealed-on-first-encode lease (`PooledPosePacket`).
    Pooled {
        lease: LeaseId,
        message_len: usize,
        sealed: bool,
    },
}

struct Slab {
    bytes: Vec<u8>,
    bucket: u32,
    free: bool,
}

#[derive(Default)]
struct Store {
    slabs: Vec<Slab>,
    /// LIFO free list per power-of-two bucket (`BroadcastPool<T>`,
    /// `BroadcastPool.cs:8-20`; bucket width per `PooledPosePacket.Rent`,
    /// `PooledPosePacket.cs:23-31`).
    free_buckets: Vec<Vec<u32>>,
    packets: Vec<Slot>,
    /// Reusable dedupe set for the snapshot return (shared packets occur
    /// once per recipient; the slot is freed exactly once).
    returned_scratch: HashSet<u32>,
    /// Typed slot free lists: a frozen slot keeps its byte buffer for the
    /// next frozen build, a pooled slot is metadata-only. C# has no slot
    /// pool at all (packet objects are GC'd); the split keeps the Rust
    /// steady build allocation-free without changing observable behaviour.
    free_frozen_packets: Vec<u32>,
    free_pooled_packets: Vec<u32>,
    /// `_encodedEventPackets` (`Server.BroadcastSnapshot.cs:19,222-236`): the
    /// open snapshot's identical encoded events share one packet. C# keys the
    /// dictionary by the byte **array reference**; Rust keys by `Arc` pointer
    /// identity (`Arc::ptr_eq`), the same rule.
    encoded_events: Vec<(Arc<[u8]>, PacketId)>,
    /// The snapshot container pool (`BroadcastPool<BroadcastSnapshot>(3)`,
    /// `BroadcastSnapshot.cs:84`).
    snapshots: Vec<Snapshot>,
    /// `_buildingBroadcastSnapshot is not null` — the builder facade's open
    /// flag (`Server.BroadcastSnapshot.cs:145`).
    building: bool,
}

// NOTE: the reusable offer scratch lives on the publish thread as a local of
// `run` (port policy: see the module notes) — never behind the store lock,
// so no lock is ever held across the sink.

impl Store {
    /// `PooledPosePacket.Rent`'s bucket: `max(6, floor(log2(cap-1))+1)`,
    /// with capacity over the 18-bucket pool refused
    /// (`PooledPosePacket.cs:23-31`).
    fn bucket_of(capacity: usize) -> Option<u32> {
        let n = u64::try_from(capacity.saturating_sub(1)).ok()?;
        let floor_log2 = if n == 0 {
            0
        } else {
            64 - n.leading_zeros() - 1
        };
        let bucket = floor_log2 + 1;
        let bucket = bucket.max(6);
        if bucket >= 18 { None } else { Some(bucket) }
    }
}

struct Gate {
    pending: Option<Snapshot>,
    active: bool,
    /// The pending stream index; `None` when disabled, and cleared on
    /// acquisition exactly as C# clears `_pendingStreams`
    /// (`BroadcastSnapshot.cs:260`).
    streams: Option<HashSet<(PeerId, i32)>>,
    /// Reusable scratch for the index rebuild (zero steady-state allocation).
    keyed_scratch: Vec<(PeerId, i32)>,
    stopping: bool,
}

type EncodeHook = dyn Fn() + Send;
type ErrorHook = dyn Fn(&str) + Send;

struct Shared {
    gate: Mutex<Gate>,
    cond: Condvar,
    store: Mutex<Store>,
    counters: CountersInner,
    sink: Mutex<Sink>,
    before_encode: Mutex<Option<Box<EncodeHook>>>,
    on_error: Mutex<Option<Box<ErrorHook>>>,
    stopping: AtomicBool,
}

fn lock<T>(mutex: &Mutex<T>) -> MutexGuard<'_, T> {
    mutex.lock().expect("publisher mutex")
}

/// The publisher: one active snapshot, at most one pending snapshot, and the
/// bounded container/lease pools that make steady-state publication allocate
/// nothing (`BroadcastPublisher`, `BroadcastSnapshot.cs:80-296`). Clones share
/// the same publisher; only the original owns the join handle.
pub struct Publisher {
    shared: Arc<Shared>,
    handle: Mutex<Option<JoinHandle<()>>>,
}

impl Clone for Publisher {
    fn clone(&self) -> Self {
        Self {
            shared: Arc::clone(&self.shared),
            handle: Mutex::new(None),
        }
    }
}

impl Publisher {
    /// Construct and start the publisher thread. The C# constructor starts
    /// `broadcast-publish` and pre-fills the container pool with three
    /// counted containers (`BroadcastSnapshot.cs:100-102`).
    pub fn new(sink: Sink, options: Options) -> Arc<Self> {
        let shared = Arc::new(Shared {
            gate: Mutex::new(Gate {
                pending: None,
                active: false,
                streams: options.pending_stream_index.then(HashSet::new),
                keyed_scratch: Vec::new(),
                stopping: false,
            }),
            cond: Condvar::new(),
            store: Mutex::new(Store {
                free_buckets: (0..18).map(|_| Vec::new()).collect(),
                ..Store::default()
            }),
            counters: CountersInner::default(),
            sink: Mutex::new(sink),
            before_encode: Mutex::new(None),
            on_error: Mutex::new(None),
            stopping: AtomicBool::new(false),
        });
        {
            let mut store = lock(&shared.store);
            for _ in 0..3 {
                store.snapshots.push(Snapshot::default());
                shared
                    .counters
                    .snapshot_containers_created
                    .fetch_add(1, Ordering::Relaxed);
            }
        }
        let worker = Arc::clone(&shared);
        let handle = std::thread::Builder::new()
            .name("broadcast-publish".into())
            .spawn(move || run(worker))
            .expect("spawn broadcast-publish");
        Arc::new(Self {
            shared,
            handle: Mutex::new(Some(handle)),
        })
    }

    /// The deterministic stalled-worker seam (`BeforeEncode`,
    /// `BroadcastSnapshot.cs:99`): invoked (outside every lock) at the start
    /// of every publish cycle, before encoding. Set it before the first
    /// submit; C#'s byte-identity harness uses the same seam to stall a
    /// worker deterministically.
    pub fn set_before_encode(&self, hook: Box<EncodeHook>) {
        *lock(&self.shared.before_encode) = Some(hook);
    }

    /// The error hook (`OnError`, `BroadcastSnapshot.cs:101`): invoked with
    /// the contained failure's text. A throwing hook cannot stop the thread.
    pub fn set_on_error(&self, hook: Box<ErrorHook>) {
        *lock(&self.shared.on_error) = Some(hook);
    }

    // `Rent` is not exposed: the builder facade (`begin`) owns the rent and
    // the open-snapshot flag together, exactly as `BeginBroadcastSnapshot`
    // rents and tracks `_buildingBroadcastSnapshot` in C#.

    /// `Submit` (`BroadcastSnapshot.cs:113-162`): queue the snapshot for
    /// publication, coalescing it into the pending one when one exists.
    pub fn submit(&self, Rented(snapshot): Rented) {
        let mut gate = lock(&self.shared.gate);
        if gate.stopping {
            // C# throws ObjectDisposedException (`BroadcastSnapshot.cs:117`).
            fail(&self.shared, "ObjectDisposedException: BroadcastPublisher");
            return;
        }
        if let Some(mut previous) = gate.pending.take() {
            coalesce(&self.shared, &mut previous, snapshot);
            gate.pending = Some(previous);
        } else {
            gate.pending = Some(snapshot);
        }
        let Gate {
            pending,
            streams,
            keyed_scratch,
            ..
        } = &mut *gate;
        if streams.is_some() {
            keyed_scratch.clear();
            if let Some(pending) = pending.as_ref() {
                for delivery in &pending.deliveries {
                    if delivery.key != 0 {
                        keyed_scratch.push((delivery.peer, delivery.key));
                    }
                }
            }
            if let Some(streams) = streams.as_mut() {
                streams.clear();
                streams.extend(keyed_scratch.drain(..));
            }
        }
        self.shared.cond.notify_all();
    }

    /// Open the builder facade (`BeginBroadcastSnapshot`,
    /// `Server.BroadcastSnapshot.cs:143-152`): one snapshot at a time, and a
    /// second `begin` before the first completes is the refusal.
    pub fn begin(&self, tick: i64) -> Result<Builder, AlreadyBuilding> {
        let mut store = lock(&self.shared.store);
        if store.building {
            return Err(AlreadyBuilding);
        }
        store.building = true;
        store.encoded_events.clear();
        let snapshot = match store.snapshots.pop() {
            Some(mut snapshot) => {
                snapshot.reset(tick);
                snapshot
            }
            None => {
                drop(store);
                self.shared
                    .counters
                    .snapshot_containers_created
                    .fetch_add(1, Ordering::Relaxed);
                let mut snapshot = Snapshot::default();
                snapshot.reset(tick);
                snapshot
            }
        };
        Ok(Builder {
            publisher: self.clone(),
            snapshot: Some(snapshot),
        })
    }

    /// `Flush` (`BroadcastSnapshot.cs:299-302`): wait until the active and
    /// pending snapshots have both been published.
    pub fn flush(&self) {
        let mut gate = lock(&self.shared.gate);
        while gate.active || gate.pending.is_some() {
            gate = self.shared.cond.wait(gate).expect("publisher gate");
        }
    }

    /// `Dispose` (`BroadcastSnapshot.cs:304-308`): stop admitting, drain the
    /// active and pending snapshots, then join the thread.
    pub fn shutdown(&self) {
        self.shared.stopping.store(true, Ordering::SeqCst);
        {
            let mut gate = lock(&self.shared.gate);
            gate.stopping = true;
            self.shared.cond.notify_all();
        }
        if let Some(handle) = lock(&self.handle).take() {
            let _ = handle.join();
        }
    }

    pub fn counters(&self) -> Counters {
        self.shared.counters.snapshot()
    }

    /// Whether the pending stream index is enabled
    /// (`PendingStreamIndexEnabled`, `BroadcastSnapshot.cs:90`).
    pub fn pending_stream_index_enabled(&self) -> bool {
        lock(&self.shared.gate).streams.is_some()
    }

    /// The pending snapshot's tick, for harness inspection (C# keeps this
    /// under `_gate` too).
    pub fn pending_tick(&self) -> Option<i64> {
        lock(&self.shared.gate)
            .pending
            .as_ref()
            .map(|snapshot| snapshot.tick)
    }

    /// The number of free (unleased) slabs in a bucket — a harness probe for
    /// the pool state after a cycle returned.
    pub fn free_leases(&self) -> Vec<(u32, usize)> {
        let store = lock(&self.shared.store);
        store
            .free_buckets
            .iter()
            .enumerate()
            .map(|(bucket, free)| (bucket as u32, free.len()))
            .collect()
    }
}

/// The submit-time coalescing pass (`BroadcastSnapshot.cs:120-152`): never
/// discard ordered (key-zero) or guaranteed traffic; a later tick sheds
/// unsuperseded keyed streams the incoming snapshot replaces, while a
/// same-tick resubmit keeps them (P788c — pre/post-update phases of ONE tick
/// are complementary). The incoming container's ownership is transferred and
/// the emptied container returns to the pool.
fn coalesce(shared: &Shared, previous: &mut Snapshot, mut incoming: Snapshot) {
    let same_tick = previous.tick == incoming.tick;
    let replaced: HashSet<(PeerId, i32)> = incoming
        .deliveries
        .iter()
        .filter(|delivery| delivery.key != 0)
        .map(|delivery| (delivery.peer, delivery.key))
        .collect();
    let mut keep = 0usize;
    for index in 0..previous.deliveries.len() {
        let delivery = previous.deliveries[index];
        let retain = delivery.key == 0
            || ((delivery.guaranteed || same_tick)
                && !replaced.contains(&(delivery.peer, delivery.key)));
        if retain {
            previous.deliveries[keep] = delivery;
            keep += 1;
        } else {
            release_packet(shared, delivery.packet);
            shared
                .counters
                .dropped_stream_frames
                .fetch_add(1, Ordering::Relaxed);
        }
    }
    previous.deliveries.truncate(keep);
    previous.deliveries.append(&mut incoming.deliveries);
    previous.after_publish.append(&mut incoming.after_publish);
    previous.tick = incoming.tick;
    return_snapshot(shared, incoming);
    shared
        .counters
        .coalesced_snapshots
        .fetch_add(1, Ordering::Relaxed);
}

/// Release one packet's lease back to its bucket, once
/// (`Return`/`Release`, `BroadcastSnapshot.cs:184-206`). A release of an
/// already-free lease is contained, never doubled: C# warns that retrying a
/// failed release "could create two leases on the same buffer"
/// (`BroadcastSnapshot.cs:190-196`).
fn release_packet(shared: &Shared, packet: PacketId) {
    let mut store = lock(&shared.store);
    let lease = match store.packets.get(packet.0 as usize) {
        Some(Slot::Pooled { lease, .. }) => Some(*lease),
        _ => None,
    };
    if let Some(lease) = lease {
        // Contain a double release: C# warns that a second release "could
        // create two leases on the same buffer" (`BroadcastSnapshot.cs:190-196`).
        if !store.slabs[lease.0 as usize].free {
            let bucket = store.slabs[lease.0 as usize].bucket;
            store.slabs[lease.0 as usize].free = true;
            store.free_buckets[bucket as usize].push(lease.0);
        }
    }
}

/// Return one snapshot's packets and container to the pools
/// (`Return`, `BroadcastSnapshot.cs:184-203`): release every delivery's
/// packet (once per delivery occurrence, as C# does), recycle the slots
/// (frozen slots keep their buffer capacity), clear the lists and push the
/// container back.
fn return_snapshot(shared: &Shared, mut snapshot: Snapshot) {
    {
        let mut store = lock(&shared.store);
        // A shared packet appears once per delivery occurrence; C#'s
        // `Release()` is a no-op for frozen packets, so the extra occurrences
        // are harmless there. The slot free lists must therefore see each
        // packet exactly once per return, or two later builds would alias the
        // same slot.
        store.returned_scratch.clear();
        for delivery in &snapshot.deliveries {
            // Release inline: the store guard is already held here (the C#
            // `Return` walks every delivery under one pool acquisition).
            let lease = match store.packets.get(delivery.packet.0 as usize) {
                Some(Slot::Pooled { lease, .. }) => Some(*lease),
                _ => None,
            };
            if let Some(lease) = lease.filter(|lease| !store.slabs[lease.0 as usize].free) {
                let bucket = store.slabs[lease.0 as usize].bucket;
                store.slabs[lease.0 as usize].free = true;
                store.free_buckets[bucket as usize].push(lease.0);
            }
            if !store.returned_scratch.insert(delivery.packet.0) {
                continue;
            }
            if let Some(slot) = store.packets.get_mut(delivery.packet.0 as usize) {
                match slot {
                    Slot::Frozen(bytes) => bytes.clear(),
                    Slot::Pooled {
                        message_len,
                        sealed,
                        ..
                    } => {
                        *message_len = 0;
                        *sealed = false;
                    }
                }
                match *slot {
                    Slot::Frozen(_) => store.free_frozen_packets.push(delivery.packet.0),
                    Slot::Pooled { .. } => store.free_pooled_packets.push(delivery.packet.0),
                }
            }
        }
        snapshot.deliveries.clear();
        snapshot.after_publish.clear();
    }
    lock(&shared.store).snapshots.push(snapshot);
}

/// The open builder (`_buildingBroadcastSnapshot`): queue frozen or pooled
/// deliveries and post-publish actions, then `complete` (submit) — or drop
/// without completing to **abort** the build. C# never clears
/// `_buildingBroadcastSnapshot` except in `CompleteBroadcastSnapshot`, so an
/// aborted builder keeps the open flag set and the next `begin` refuses
/// (`Server.BroadcastSnapshot.cs:145`).
pub struct Builder {
    publisher: Publisher,
    snapshot: Option<Snapshot>,
}

impl Builder {
    /// `QueueBroadcast`/`SendPeer` (`Server.BroadcastSnapshot.cs:210-247,
    /// 249-253`): queue owned immutable bytes for one recipient. Each call
    /// makes its own packet (only `QueueEncodedEvent` memoizes); a recycled
    /// slot keeps its buffer capacity, so a steady build does not allocate.
    pub fn queue_frozen(
        &mut self,
        peer: PeerId,
        bytes: &[u8],
        key: i32,
        guaranteed: bool,
        category: Category,
    ) -> PacketId {
        let mut store = lock(&self.publisher.shared.store);
        let packet = allocate_frozen(&mut store, bytes);
        self.snapshot
            .as_mut()
            .expect("open builder")
            .deliveries
            .push(Delivery {
                peer,
                packet,
                key,
                guaranteed,
                category,
                split_bytes: 0,
            });
        packet
    }

    /// `QueueEncodedEvent` (`Server.BroadcastSnapshot.cs:222-236`): queue an
    /// already-encoded event, sharing one packet across the same byte buffer
    /// (Arc identity, like C#'s array-reference dictionary key) within the
    /// open snapshot; delivery order and lanes are preserved.
    pub fn queue_shared_event(
        &mut self,
        peer: PeerId,
        bytes: Arc<[u8]>,
        key: i32,
        guaranteed: bool,
        category: Category,
    ) -> PacketId {
        let mut store = lock(&self.publisher.shared.store);
        let packet = match store
            .encoded_events
            .iter()
            .find(|(existing, _)| Arc::ptr_eq(existing, &bytes))
        {
            Some(&(_, packet)) => packet,
            None => {
                let packet = allocate_frozen(&mut store, &bytes);
                store.encoded_events.push((Arc::clone(&bytes), packet));
                packet
            }
        };
        self.snapshot
            .as_mut()
            .expect("open builder")
            .deliveries
            .push(Delivery {
                peer,
                packet,
                key,
                guaranteed,
                category,
                split_bytes: 0,
            });
        packet
    }

    /// Rent a pooled pose lease (`PooledPosePacket.Rent`,
    /// `PooledPosePacket.cs:23-31`): a zeroed slab of at least `capacity`
    /// bytes, reused from the bucket pool when one is free.
    pub fn rent_lease(&mut self, capacity: usize) -> LeaseId {
        let mut store = lock(&self.publisher.shared.store);
        let bucket = Store::bucket_of(capacity).expect("capacity over the 18-bucket pool");
        match store.free_buckets[bucket as usize].pop() {
            Some(lease) => {
                let slab = &mut store.slabs[lease as usize];
                slab.free = false;
                slab.bytes.clear();
                slab.bytes
                    .resize(usize::try_from(1u32 << bucket).expect("bucket width"), 0);
                LeaseId(lease)
            }
            None => {
                let id = store.slabs.len() as u32;
                store.slabs.push(Slab {
                    bytes: vec![0u8; usize::try_from(1u32 << bucket).expect("bucket width")],
                    bucket,
                    free: false,
                });
                LeaseId(id)
            }
        }
    }

    /// Write the message body into a leased slab (`PooledPosePacket.Buffer`,
    /// `PooledPosePacket.cs:33`). The CRC is computed lazily at the first
    /// encode, exactly as C# (`PooledPosePacket.cs:35-45`).
    pub fn write_lease(&mut self, lease: LeaseId, message: &[u8]) {
        let mut store = lock(&self.publisher.shared.store);
        let slab = &mut store.slabs[lease.0 as usize];
        assert!(slab.bytes.len() >= message.len(), "lease overflow");
        slab.bytes.clear();
        slab.bytes.extend_from_slice(message);
    }

    /// Queue a lease as a sealed-at-first-encode packet for one recipient
    /// (`PackOwnPose`'s `Seal(SingleShipUpdate.FixedSize)` call site,
    /// `Server.BroadcastSnapshot.cs:99-104`).
    pub fn queue_lease(
        &mut self,
        peer: PeerId,
        lease: LeaseId,
        message_len: usize,
        key: i32,
        guaranteed: bool,
        category: Category,
    ) -> PacketId {
        let mut store = lock(&self.publisher.shared.store);
        let packet = allocate_pooled(&mut store, lease, message_len);
        self.snapshot
            .as_mut()
            .expect("open builder")
            .deliveries
            .push(Delivery {
                peer,
                packet,
                key,
                guaranteed,
                category,
                split_bytes: 0,
            });
        packet
    }

    /// `snapshot.AfterPublish.Add(action)` (`BroadcastSnapshot.cs:63-66`):
    /// run after every delivery of this snapshot was handed to the transport,
    /// in capture order, each contained — so a socket close can never overtake
    /// a message captured before it in the same tick.
    pub fn add_after_publish(&mut self, action: impl Fn() + Send + 'static) {
        self.snapshot
            .as_mut()
            .expect("open builder")
            .after_publish
            .push(Box::new(action));
    }

    /// `CompleteBroadcastSnapshot` (`Server.BroadcastSnapshot.cs:154-183`):
    /// hand the open snapshot to the publisher. RS-H04's pre-publish offer
    /// hashing belongs to the projection sessions (RS-H61+), not here.
    pub fn complete(mut self) {
        let snapshot = self.snapshot.take().expect("open builder");
        {
            let mut store = lock(&self.publisher.shared.store);
            store.building = false;
            store.encoded_events.clear();
        }
        self.publisher.submit(Rented(snapshot));
    }
}

impl Drop for Builder {
    fn drop(&mut self) {
        // The aborted builder: the container and its leases stay checked out
        // and the open flag stays set (C# leaks the same way).
        self.snapshot = None;
    }
}

fn allocate_pooled(store: &mut Store, lease: LeaseId, message_len: usize) -> PacketId {
    match store.free_pooled_packets.pop() {
        Some(packet) => {
            store.packets[packet as usize] = Slot::Pooled {
                lease,
                message_len,
                sealed: false,
            };
            PacketId(packet)
        }
        None => {
            let packet = store.packets.len() as u32;
            store.packets.push(Slot::Pooled {
                lease,
                message_len,
                sealed: false,
            });
            PacketId(packet)
        }
    }
}

fn allocate_frozen(store: &mut Store, bytes: &[u8]) -> PacketId {
    match store.free_frozen_packets.pop() {
        Some(packet) => {
            // A recycled frozen slot keeps its buffer capacity: a steady
            // build does not reallocate.
            match &mut store.packets[packet as usize] {
                Slot::Frozen(existing) => {
                    existing.clear();
                    existing.extend_from_slice(bytes);
                }
                target => *target = Slot::Frozen(bytes.to_vec()),
            }
            PacketId(packet)
        }
        None => {
            let packet = store.packets.len() as u32;
            store.packets.push(Slot::Frozen(bytes.to_vec()));
            PacketId(packet)
        }
    }
}

fn fail(shared: &Shared, message: &str) {
    shared
        .counters
        .encode_failures
        .fetch_add(1, Ordering::Relaxed);
    if let Some(hook) = lock(&shared.on_error).as_ref() {
        hook(message);
    }
}

/// The publish cycle (`Run`, `BroadcastSnapshot.cs:227-311`): acquire the
/// pending snapshot, encode, offer in capture order under the freshness gate,
/// run the post-publish actions, then return everything to the pools.
fn run(shared: Arc<Shared>) {
    // The reusable offer scratch: grown once on this thread, then reused by
    // every cycle (zero steady-state allocation).
    let mut scratch: Vec<u8> = Vec::new();
    loop {
        let mut snapshot = {
            let mut gate = lock(&shared.gate);
            while gate.pending.is_none() && !gate.stopping {
                gate = shared.cond.wait(gate).expect("publisher gate");
            }
            let Some(pending) = gate.pending.take() else {
                // Stopping with nothing pending: drain complete.
                return;
            };
            gate.active = true;
            // C# clears the stream index on acquisition: during the active
            // publish, membership comes only from a later submit's rebuild
            // (`BroadcastSnapshot.cs:260` — `_pendingStreams?.Clear()`).
            if let Some(streams) = gate.streams.as_mut() {
                streams.clear();
            }
            pending
        };
        if let Some(hook) = lock(&shared.before_encode).as_ref() {
            hook();
        }
        // Encode phase: seal every pooled lease once (the C# `Parallel.For`
        // over `EncodeMemory`, `BroadcastSnapshot.cs:262-276`; memoized, so
        // duplicate references encode once and the order is unobservable).
        {
            let mut store = lock(&shared.store);
            for delivery in &snapshot.deliveries {
                let target = match store.packets.get(delivery.packet.0 as usize) {
                    Some(Slot::Pooled { lease, sealed, .. }) if !*sealed => Some(*lease),
                    _ => None,
                };
                let Some(lease) = target else { continue };
                let message_len = match store.packets.get(delivery.packet.0 as usize) {
                    Some(Slot::Pooled { message_len, .. }) => *message_len,
                    _ => continue,
                };
                let value = crc(&store.slabs[lease.0 as usize].bytes[..message_len]);
                store.slabs[lease.0 as usize].bytes.truncate(message_len);
                store.slabs[lease.0 as usize]
                    .bytes
                    .extend_from_slice(&value.to_le_bytes());
                if let Some(Slot::Pooled { sealed, .. }) =
                    store.packets.get_mut(delivery.packet.0 as usize)
                {
                    *sealed = true;
                }
            }
        }
        // Offer phase: capture order, per-delivery freshness gate, contained
        // failures. The offered bytes come from the reusable scratch so no
        // store lock is held across the sink.
        for index in 0..snapshot.deliveries.len() {
            let delivery = snapshot.deliveries[index];
            let lease = {
                let store = lock(&shared.store);
                let lease = match store.packets.get(delivery.packet.0 as usize) {
                    Some(Slot::Frozen(_)) => None,
                    Some(Slot::Pooled { lease, .. }) => Some(*lease),
                    None => None,
                };
                scratch.clear();
                match store.packets.get(delivery.packet.0 as usize) {
                    Some(Slot::Frozen(bytes)) => scratch.extend_from_slice(bytes),
                    Some(Slot::Pooled { lease, .. }) => {
                        scratch.extend_from_slice(&store.slabs[lease.0 as usize].bytes)
                    }
                    None => {}
                }
                lease
            };
            let mut stale = false;
            {
                let index_enabled = lock(&shared.gate).streams.is_some();
                // Key-zero traffic is ordered and can never be stale; with
                // the index enabled, key-zero deliveries skip the gate
                // entirely (`BroadcastSnapshot.cs:264-266`).
                if !index_enabled || delivery.key != 0 {
                    let gate = lock(&shared.gate);
                    if let Some(pending) = gate
                        .pending
                        .as_ref()
                        .filter(|pending| pending.tick > snapshot.tick + 1)
                    {
                        let newer = match gate.streams.as_ref() {
                            Some(streams) => streams.contains(&(delivery.peer, delivery.key)),
                            None => pending.deliveries.iter().any(|other| {
                                other.peer == delivery.peer && other.key == delivery.key
                            }),
                        };
                        stale = !delivery.guaranteed || newer;
                    }
                }
            }
            if stale && delivery.key != 0 {
                shared
                    .counters
                    .dropped_stream_frames
                    .fetch_add(1, Ordering::Relaxed);
                continue;
            }
            let result = {
                let offer = Offer {
                    delivery: &delivery,
                    lease,
                    bytes: &scratch,
                };
                let mut sink = lock(&shared.sink);
                sink(&offer)
            };
            if let Err(error) = result {
                fail(&shared, &format!("send failed: {}", error.0));
            }
        }
        // Post-publish actions in capture order, each contained
        // (`BroadcastSnapshot.cs:278-282`).
        for action in snapshot.after_publish.iter_mut() {
            let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(action));
            if result.is_err() {
                fail(&shared, "after-publish action panicked");
            }
        }
        shared
            .counters
            .published_snapshots
            .fetch_add(1, Ordering::Relaxed);
        // Return the snapshot to the pools, then complete the cycle — the
        // completion signal runs even when cleanup fails
        // (`BroadcastSnapshot.cs:284-311`).
        return_snapshot(&shared, snapshot);
        let mut gate = lock(&shared.gate);
        gate.active = false;
        shared.cond.notify_all();
    }
}
