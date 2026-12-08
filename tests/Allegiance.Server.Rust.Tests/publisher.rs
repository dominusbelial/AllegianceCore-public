//! RS-H60 — publisher behaviour tests: ordered offers, coalescing, freshness,
//! builder abort, send-failure containment, post-publish order, lease reuse
//! and the pending stream index (item 1 of the RS-H60 brief).
use std::sync::atomic::Ordering;
use std::sync::mpsc;
use std::sync::{Arc, Mutex};

use allegiance_server::broadcast::publisher::{
    self, AlreadyBuilding, Category, Offer, Options, Publisher, SendFailure,
};
use allegiance_server::wire::frame::crc;

#[derive(Clone, Debug, PartialEq, Eq)]
struct Record {
    peer: u32,
    packet: u32,
    lease: Option<u32>,
    key: i32,
    guaranteed: bool,
    category: u8,
    hex: String,
}

fn record(offer: &Offer<'_>) -> Record {
    Record {
        peer: offer.delivery.peer,
        packet: offer.delivery.packet.0,
        lease: offer.lease.map(|lease| lease.0),
        key: offer.delivery.key,
        guaranteed: offer.delivery.guaranteed,
        category: offer.delivery.category as u8,
        hex: offer.bytes.iter().map(|b| format!("{b:02x}")).collect(),
    }
}

/// A recording sink with optional rendezvous: when `block_first` is set, the
/// first offer announces itself on `blocked` and waits for `release`.
struct Rendezvous {
    blocked: mpsc::Receiver<()>,
    release: mpsc::Sender<()>,
}

fn recorder(block_first: bool) -> (Arc<Mutex<Vec<Record>>>, publisher::Sink, Option<Rendezvous>) {
    let records = Arc::new(Mutex::new(Vec::new()));
    let (blocked_tx, blocked_rx) = mpsc::channel();
    let (release_tx, release_rx) = mpsc::channel();
    let sink_records = Arc::clone(&records);
    let mut state = (0u32, block_first, Some(blocked_tx), Some(release_rx));
    let sink = Box::new(move |offer: &Offer<'_>| {
        let (count, block_first, blocked_tx, release_rx) = &mut state;
        *count += 1;
        if *block_first && *count == 1 {
            if let Some(tx) = blocked_tx {
                let _ = tx.send(());
            }
            if let Some(rx) = release_rx {
                let _ = rx.recv();
            }
        }
        sink_records.lock().unwrap().push(record(offer));
        Ok(())
    });
    let rendezvous = block_first.then_some(Rendezvous {
        blocked: blocked_rx,
        release: release_tx,
    });
    (records, sink, rendezvous)
}

fn frozen(bytes: &[u8]) -> Vec<u8> {
    bytes.to_vec()
}

fn publisher(sink: publisher::Sink, index: bool) -> Arc<Publisher> {
    Publisher::new(
        sink,
        Options {
            pending_stream_index: index,
        },
    )
}

#[test]
fn offers_follow_capture_order_per_recipient() {
    let (records, sink, _) = recorder(false);
    let server = publisher(sink, false);
    let mut builder = server.begin(1).unwrap();
    let a = builder.queue_frozen(1, &frozen(b"aa"), 0, true, Category::Other);
    let b = builder.queue_frozen(2, &frozen(b"bb"), 5, false, Category::ReliableKeyed);
    let c = builder.queue_frozen(1, &frozen(b"cc"), 0, true, Category::Other);
    let _ = (a, b, c);
    builder.complete();
    server.flush();
    let records = records.lock().unwrap();
    assert_eq!(records.len(), 3);
    assert_eq!(records[0].peer, 1);
    assert_eq!(records[0].hex, hex(b"aa"));
    assert_eq!(records[1].peer, 2);
    assert_eq!(records[1].key, 5);
    assert!(!records[1].guaranteed);
    assert_eq!(records[1].category, Category::ReliableKeyed as u8);
    assert_eq!(records[2].peer, 1);
    assert_eq!(records[2].hex, hex(b"cc"));
    let counters = server.counters();
    assert_eq!(counters.published_snapshots, 1);
    assert_eq!(counters.snapshot_containers_created, 3);
    server.shutdown();
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

#[test]
fn two_ticks_same_key_coalesce_latest_wins() {
    // The sink stalls inside the first offer while the driver submits two
    // more snapshots: the second parks as pending, the third coalesces into
    // it and sheds the superseded keyed stream of the same tick (P788c).
    let (records, sink, rendezvous) = recorder(true);
    let server = publisher(sink, true);
    let mut builder = server.begin(1).unwrap();
    builder.queue_frozen(1, &frozen(b"A"), 0, true, Category::Other);
    builder.complete();
    rendezvous.as_ref().unwrap().blocked.recv().unwrap(); // stalled inside the first offer
    let mut builder = server.begin(2).unwrap();
    builder.queue_frozen(1, &frozen(b"B"), 7, false, Category::Other);
    builder.complete(); // parks as pending
    let mut builder = server.begin(2).unwrap();
    builder.queue_frozen(1, &frozen(b"C"), 7, false, Category::Other);
    builder.complete(); // coalesces into pending: B's stream is shed
    rendezvous.unwrap().release.send(()).unwrap();
    server.flush();
    let records = records.lock().unwrap();
    assert_eq!(
        records.iter().map(|r| r.hex.as_str()).collect::<Vec<_>>(),
        vec![hex(b"A"), hex(b"C")]
    );
    let counters = server.counters();
    assert_eq!(counters.coalesced_snapshots, 1);
    assert_eq!(counters.dropped_stream_frames, 1);
    assert_eq!(counters.published_snapshots, 2);
    server.shutdown();
}

#[test]
fn guaranteed_streams_survive_same_tick_coalesce() {
    // Same-tick resubmits keep guaranteed streams even when the new snapshot
    // carries the same key (P788c: complementary phases of ONE tick).
    let (records, sink, _) = recorder(false);
    let server = publisher(sink, false);
    let (gate_tx, gate_rx) = mpsc::channel::<()>();
    let (proceed_tx, proceed_rx) = mpsc::channel::<()>();
    let stalls = std::sync::atomic::AtomicU32::new(0);
    server.set_before_encode(Box::new(move || {
        if stalls.fetch_add(1, Ordering::Relaxed) == 0 {
            let _ = gate_tx.send(());
            let _ = proceed_rx.recv();
        }
    }));
    let mut builder = server.begin(5).unwrap();
    builder.queue_frozen(1, &frozen(b"G"), 9, true, Category::ReliableKeyed);
    builder.complete();
    gate_rx.recv().unwrap();
    let mut builder = server.begin(5).unwrap();
    builder.queue_frozen(1, &frozen(b"G2"), 9, true, Category::ReliableKeyed);
    builder.complete();
    drop(proceed_tx);
    server.flush();
    let records = records.lock().unwrap();
    // Guaranteed + same tick: both offers survive, in capture order.
    assert_eq!(
        records.iter().map(|r| r.hex.as_str()).collect::<Vec<_>>(),
        vec![hex(b"G"), hex(b"G2")]
    );
    assert_eq!(server.counters().dropped_stream_frames, 0);
    server.shutdown();
}

#[test]
fn slow_send_spanning_a_tick_sheds_stale_streams() {
    // The sink stalls mid-snapshot; a newer pending snapshot arrives; the
    // stale keyed delivery is shed at its freshness gate, key-zero traffic is
    // never stale, and the pending snapshot publishes after.
    for index in [true, false] {
        let (records, sink, rendezvous) = recorder(true);
        let server = publisher(sink, index);
        let mut builder = server.begin(1).unwrap();
        builder.queue_frozen(1, &frozen(b"B"), 0, true, Category::Other);
        builder.queue_frozen(1, &frozen(b"A"), 9, false, Category::Other);
        builder.complete();
        rendezvous.as_ref().unwrap().blocked.recv().unwrap(); // stalled inside the first offer
        let mut builder = server.begin(3).unwrap();
        builder.queue_frozen(1, &frozen(b"C"), 9, false, Category::Other);
        builder.complete();
        rendezvous.unwrap().release.send(()).unwrap();
        server.flush();
        let records = records.lock().unwrap();
        assert_eq!(
            records.iter().map(|r| r.hex.as_str()).collect::<Vec<_>>(),
            vec![hex(b"B"), hex(b"C")],
            "pending stream index = {index}"
        );
        assert_eq!(
            server.counters().dropped_stream_frames,
            1,
            "index = {index}"
        );
        server.shutdown();
    }
}

#[test]
fn guaranteed_stream_is_kept_when_not_superseded() {
    // A guaranteed keyed delivery is stale only when the pending snapshot
    // actually carries the same (peer, key) stream.
    let (records, sink, rendezvous) = recorder(true);
    let server = publisher(sink, true);
    let mut builder = server.begin(1).unwrap();
    builder.queue_frozen(1, &frozen(b"G"), 9, true, Category::ReliableKeyed);
    builder.complete();
    rendezvous.as_ref().unwrap().blocked.recv().unwrap();
    let mut builder = server.begin(3).unwrap();
    builder.queue_frozen(1, &frozen(b"C"), 8, false, Category::Other);
    builder.complete();
    rendezvous.unwrap().release.send(()).unwrap();
    server.flush();
    let records = records.lock().unwrap();
    assert_eq!(
        records.iter().map(|r| r.hex.as_str()).collect::<Vec<_>>(),
        vec![hex(b"G"), hex(b"C")]
    );
    assert_eq!(server.counters().dropped_stream_frames, 0);
    server.shutdown();
}

#[test]
fn aborted_builder_publishes_nothing_and_blocks_the_next_begin() {
    let (records, sink, _) = recorder(false);
    let server = publisher(sink, false);
    {
        let mut builder = server.begin(1).unwrap();
        builder.queue_frozen(1, &frozen(b"X"), 0, true, Category::Other);
        // Dropped without `complete`: the aborted builder.
    }
    server.flush();
    assert!(records.lock().unwrap().is_empty());
    assert_eq!(server.counters().published_snapshots, 0);
    // C# never clears `_buildingBroadcastSnapshot` except on complete, so the
    // next begin refuses (`Server.BroadcastSnapshot.cs:145`).
    assert!(matches!(server.begin(2), Err(AlreadyBuilding)));
    server.shutdown();
}

#[test]
fn send_failure_is_contained_and_the_next_attempt_succeeds() {
    // The sink fails the first offer and recovers afterwards. The first
    // offer is pinned with a rendezvous so the second snapshot parks as
    // pending instead of coalescing into the first.
    let records = Arc::new(Mutex::new(Vec::<Record>::new()));
    let sink_records = Arc::clone(&records);
    let (blocked_tx, blocked_rx) = mpsc::channel::<()>();
    let (release_tx, release_rx) = mpsc::channel::<()>();
    let mut state = (0u32, Some(blocked_tx), Some(release_rx));
    let sink = Box::new(move |offer: &Offer<'_>| {
        let (count, blocked_tx, release_rx) = &mut state;
        *count += 1;
        if *count == 1 {
            if let Some(tx) = blocked_tx {
                let _ = tx.send(());
            }
            if let Some(rx) = release_rx {
                let _ = rx.recv();
            }
            return Err(SendFailure("injected".into()));
        }
        sink_records.lock().unwrap().push(record(offer));
        Ok(())
    });
    let server = publisher(sink, true);
    let mut builder = server.begin(1).unwrap();
    builder.queue_frozen(1, &frozen(b"A"), 5, true, Category::ReliableKeyed);
    builder.queue_frozen(2, &frozen(b"B"), 0, true, Category::Other);
    builder.complete();
    blocked_rx.recv().unwrap(); // stalled inside the first offer (A)
    let mut builder = server.begin(2).unwrap();
    builder.queue_frozen(1, &frozen(b"A2"), 5, true, Category::ReliableKeyed);
    builder.complete();
    release_tx.send(()).unwrap();
    server.flush();
    let records = records.lock().unwrap();
    // The failed frame is dropped for this snapshot; the pipeline continues
    // and the next attempt for the same stream succeeds (no retry of the
    // failed frame itself — `BroadcastSnapshot.cs:270-273`).
    assert_eq!(
        records.iter().map(|r| r.hex.as_str()).collect::<Vec<_>>(),
        vec![hex(b"B"), hex(b"A2")]
    );
    let counters = server.counters();
    assert_eq!(counters.encode_failures, 1);
    assert_eq!(counters.published_snapshots, 2);
    server.shutdown();
}

#[test]
fn post_publish_actions_run_in_order_and_are_contained() {
    let order = Arc::new(Mutex::new(Vec::<String>::new()));
    let sink = Box::new(|_: &Offer<'_>| Ok(()));
    let server = publisher(sink, false);
    let mut builder = server.begin(1).unwrap();
    builder.queue_frozen(1, &frozen(b"A"), 0, true, Category::Other);
    let first = Arc::clone(&order);
    builder.add_after_publish(move || first.lock().unwrap().push("first".into()));
    let second = Arc::clone(&order);
    builder.add_after_publish(move || {
        second.lock().unwrap().push("second".into());
        panic!("contained action failure");
    });
    let third = Arc::clone(&order);
    builder.add_after_publish(move || third.lock().unwrap().push("third".into()));
    builder.complete();
    server.flush();
    assert_eq!(*order.lock().unwrap(), vec!["first", "second", "third"]);
    assert_eq!(server.counters().encode_failures, 1);
    assert_eq!(server.counters().published_snapshots, 1);
    server.shutdown();
}

#[test]
fn pooled_leases_are_reused_after_completion() {
    let (records, sink, _) = recorder(false);
    let server = publisher(sink, false);
    let message = vec![0xABu8; 20];
    let mut builder = server.begin(1).unwrap();
    let lease = builder.rent_lease(64);
    builder.write_lease(lease, &message);
    builder.queue_lease(1, lease, message.len(), 0, true, Category::LightRankedPose);
    builder.complete();
    server.flush();
    {
        let records = records.lock().unwrap();
        assert_eq!(records.len(), 1);
        assert_eq!(records[0].lease, Some(lease.0));
        // The offered bytes are the message plus the wire CRC
        // (`PooledPosePacket.EncodeMemory`, `PooledPosePacket.cs:35-45`).
        let mut expected = message.clone();
        expected.extend_from_slice(&crc(&message).to_le_bytes());
        assert_eq!(records[0].hex, hex(&expected));
    }
    // The next cycle rents the same slab back (LIFO pool, one free lease).
    let mut builder = server.begin(2).unwrap();
    let lease2 = builder.rent_lease(64);
    assert_eq!(lease, lease2, "lease reuse after completion");
    builder.write_lease(lease2, &message);
    builder.queue_lease(2, lease2, message.len(), 0, true, Category::LightRankedPose);
    builder.complete();
    server.flush();
    let records = records.lock().unwrap();
    assert_eq!(records[1].lease, Some(lease.0));
    assert_eq!(
        server.free_leases()[6],
        (6, 1),
        "the lease returned to its bucket"
    );
    server.shutdown();
}

#[test]
fn shared_events_share_one_packet_by_buffer_identity() {
    let (records, sink, _) = recorder(false);
    let server = publisher(sink, false);
    let shared: Arc<[u8]> = Arc::from(frozen(b"E").as_slice());
    let mut builder = server.begin(1).unwrap();
    let p1 = builder.queue_shared_event(1, Arc::clone(&shared), 3, false, Category::Other);
    let p2 = builder.queue_shared_event(2, Arc::clone(&shared), 3, false, Category::Other);
    let distinct: Arc<[u8]> = Arc::from(frozen(b"E").as_slice());
    let p3 = builder.queue_shared_event(3, distinct, 3, false, Category::Other);
    assert_eq!(p1, p2, "the same buffer shares one packet");
    assert_ne!(p1, p3, "C# keys the memo by array reference, not by value");
    builder.complete();
    server.flush();
    let records = records.lock().unwrap();
    assert_eq!(records.len(), 3);
    assert_eq!(records[0].packet, records[1].packet);
    assert_ne!(records[0].packet, records[2].packet);
    server.shutdown();
}

#[test]
fn shared_event_occurrences_return_one_slot_and_later_builds_do_not_alias() {
    // A shared packet occurs once per recipient in the snapshot; the return
    // must free its slot exactly once (C#'s frozen Release() is a no-op, so
    // the extra occurrences are harmless there). If the slot were freed
    // twice, the next cycle's two frozen builds would alias it and the
    // second would overwrite the first.
    let (records, sink, _) = recorder(false);
    let server = publisher(sink, false);
    let shared: Arc<[u8]> = Arc::from(frozen(b"EV").as_slice());
    let mut builder = server.begin(1).unwrap();
    builder.queue_shared_event(1, Arc::clone(&shared), 0, true, Category::Other);
    builder.queue_shared_event(2, Arc::clone(&shared), 0, true, Category::Other);
    builder.complete();
    server.flush();
    let mut builder = server.begin(2).unwrap();
    builder.queue_frozen(1, &frozen(b"AA"), 0, true, Category::Other);
    builder.queue_frozen(2, &frozen(b"BB"), 0, true, Category::Other);
    builder.complete();
    server.flush();
    let records = records.lock().unwrap();
    assert_eq!(
        records.iter().map(|r| r.hex.as_str()).collect::<Vec<_>>(),
        vec![hex(b"EV"), hex(b"EV"), hex(b"AA"), hex(b"BB")]
    );
    server.shutdown();
}

#[test]
fn shutdown_drains_active_and_pending() {
    // Dispose joins after draining: the active snapshot finishes and the
    // pending one is still published (`BroadcastSnapshot.cs:304-308`).
    let (records, sink, rendezvous) = recorder(true);
    let server = publisher(sink, false);
    let mut builder = server.begin(1).unwrap();
    builder.queue_frozen(1, &frozen(b"T"), 0, true, Category::Other);
    builder.complete();
    rendezvous.as_ref().unwrap().blocked.recv().unwrap(); // the first offer of the active cycle
    let mut builder = server.begin(2).unwrap();
    builder.queue_frozen(1, &frozen(b"U"), 0, true, Category::Other);
    builder.complete(); // parks as pending
    rendezvous.unwrap().release.send(()).unwrap();
    server.shutdown(); // joins only after both cycles ran
    let records = records.lock().unwrap();
    assert_eq!(
        records.iter().map(|r| r.hex.as_str()).collect::<Vec<_>>(),
        vec![hex(b"T"), hex(b"U")]
    );
    assert_eq!(server.counters().published_snapshots, 2);
}
