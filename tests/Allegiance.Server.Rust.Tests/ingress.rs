use allegiance_server::net::ingress::{Event, Ingress, Limits, Refusal, Settings};
use std::sync::{Arc, Barrier};

fn accept(_: &mut Ingress<usize>, _: Event<'_, usize>) -> Result<(), ()> {
    Ok(())
}

#[test]
fn owned_identity_borrowed_copy_and_reserve_rollback() {
    for predecode in [false, true] {
        let mut q = Ingress::new(Settings {
            predecode,
            max_bytes_per_peer: 202,
            max_events_per_peer: 1,
            ..Settings::default()
        });
        let p = q.producer();
        p.joined(1, "p".into());
        let body = vec![1, 2, 3, 4];
        let address = body.as_ptr();
        p.receive_owned(1, body, <[u8]>::len).unwrap();
        assert_eq!(p.charge(1).bytes, 100);
        assert_eq!(
            p.receive_borrowed(1, &[5; 103], <[u8]>::len)
                .unwrap_err()
                .reason,
            Refusal::Bytes
        );
        assert_eq!(p.charge(1).bytes, 100);
        assert_eq!(
            p.receive_borrowed(1, &[5], <[u8]>::len).unwrap_err().reason,
            Refusal::Events
        );
        assert_eq!(p.charge(1).bytes, 100);
        assert_eq!(p.charge(1).events, 1);
        q.drain(Limits::default(), |_, e| {
            if let Event::Packet { body, prepared, .. } = e {
                assert_eq!(address, body.as_ptr());
                assert_eq!(prepared.copied(), predecode.then_some(4));
                assert_eq!(p.charge(1).bytes, 0);
            }
            Ok::<_, ()>(())
        });
        let mut borrowed = [7; 4];
        p.receive_borrowed(1, &borrowed, <[u8]>::len).unwrap();
        borrowed.fill(0);
        q.drain(Limits::default(), |_, e| {
            if let Event::Packet { body, .. } = e {
                assert_eq!(body, &[7; 4]);
            }
            Ok::<_, ()>(())
        });
        p.remove_peer_accounting(1);
        assert_eq!(p.accounting_peers(), 0);
    }
}

#[test]
fn ready_and_arrivals_freeze_at_boundary_and_leave_cannot_overtake() {
    let mut q = Ingress::new(Settings {
        predecode: true,
        ..Settings::default()
    });
    let p = q.producer();
    p.joined(7, "p".into());
    let ticket = p.begin_pending_owned(7, vec![1]).unwrap();
    p.left(7);
    assert_eq!(
        p.receive_borrowed(7, &[2], <[u8]>::len).unwrap_err().reason,
        Refusal::Closed
    );
    let mut trace = Vec::new();
    let result = q.drain_with_boundary(
        Limits::default(),
        |p| {
            ticket.complete(1);
            p.joined(8, "late".into());
        },
        |_, e| {
            trace.push(e.peer());
            Ok::<_, ()>(())
        },
    );
    assert_eq!(trace, [7]);
    assert_eq!(result.deferred, 2);
    assert_eq!(p.arrivals(), 1);
    trace.clear();
    q.drain(Limits::default(), |_, e| {
        trace.push(e.peer());
        Ok::<_, ()>(())
    });
    assert_eq!(trace, [7, 7, 8]);
    assert_eq!(p.charge(7).bytes, 0);
}

#[test]
fn reentry_handler_failure_and_nested_drain_have_distinct_batches() {
    let mut q = Ingress::new(Settings::default());
    let p = q.producer();
    for peer in 1..=3 {
        p.receive_borrowed(peer, &[peer as u8], <[u8]>::len)
            .unwrap();
    }
    let mut trace = Vec::new();
    let result = q.drain(Limits::default(), |q, e| {
        trace.push(e.peer());
        if e.peer() == 1 {
            p.receive_borrowed(4, &[4], <[u8]>::len).unwrap();
            q.drain(Limits::default(), |_, inner| {
                trace.push(inner.peer());
                Ok::<_, ()>(())
            });
            return Err(());
        }
        Ok(())
    });
    assert_eq!(trace, [1, 4, 2, 3]);
    assert_eq!(result.failures, 1);
    assert_eq!(q.totals().drained, 4);
    assert_eq!(p.pooled_bodies(), 4);
    for peer in 1..=4 {
        assert_eq!(p.charge(peer).bytes, 0);
    }
}

#[test]
fn panic_barrier_recycles_body_and_keeps_next_event() {
    let mut q = Ingress::new(Settings::default());
    let p = q.producer();
    p.receive_borrowed(1, &[1], <[u8]>::len).unwrap();
    p.receive_borrowed(1, &[2], <[u8]>::len).unwrap();
    let mut next = false;
    let r = q.drain(Limits::default(), |_, e| {
        if let Event::Packet { body, .. } = e {
            if body == [1] {
                panic!("failure control");
            }
            next = true;
        }
        Ok::<_, ()>(())
    });
    assert!(next);
    assert_eq!(r.failures, 1);
    assert_eq!(p.charge(1).bytes, 0);
    assert_eq!(p.pooled_bodies(), 2);
}

#[test]
fn pending_decode_does_not_hold_publication_lock_or_block_other_peers() {
    let mut q = Ingress::new(Settings {
        predecode: true,
        ..Settings::default()
    });
    let p = q.producer();
    p.joined(1, "slow".into());
    p.joined(2, "fast".into());
    let barrier = Arc::new(Barrier::new(2));
    let slow = p.clone();
    let b = Arc::clone(&barrier);
    let worker = std::thread::spawn(move || {
        slow.receive_owned(1, vec![1], |body| {
            b.wait();
            b.wait();
            body.len()
        })
        .unwrap()
    });
    barrier.wait();
    p.receive_borrowed(2, &[2], <[u8]>::len).unwrap();
    p.left(1);
    let r = q.drain(Limits::default(), accept);
    assert_eq!(r.processed, 3); // two joins and fast packet
    assert_eq!(r.deferred, 2); // slow packet and leave
    barrier.wait();
    worker.join().unwrap();
    assert_eq!(q.drain(Limits::default(), accept).processed, 2);
}

#[test]
fn release_never_recreates_retired_account_and_tiny_events_are_charged() {
    let mut q = Ingress::new(Settings::default());
    let p = q.producer();
    for n in 0..4 {
        p.receive_borrowed(1, &vec![0; n], <[u8]>::len).unwrap();
    }
    assert_eq!(p.charge(1).bytes, 390);
    p.remove_peer_accounting(1);
    assert_eq!(q.drain(Limits::default(), accept).processed, 4);
    assert_eq!(p.accounting_peers(), 0);
}

#[path = "support/ingress_scenario.rs"]
mod scenario;

#[test]
fn independent_csharp_goldens_are_byte_equal_in_both_decoder_modes() {
    let directory = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/ingress");
    let mut count = 0;
    for entry in std::fs::read_dir(&directory).unwrap() {
        let path = entry.unwrap().path();
        let name = path.file_name().unwrap().to_str().unwrap();
        if !name.ends_with(".script.json") {
            continue;
        }
        let input: serde_json::Value =
            serde_json::from_slice(&std::fs::read(&path).unwrap()).unwrap();
        let golden = directory.join(name.replace(".script.", ".golden."));
        let actual = serde_json::to_string_pretty(&scenario::run(&input)).unwrap() + "\n";
        assert_eq!(actual.as_bytes(), std::fs::read(golden).unwrap(), "{name}");
        count += 1;
    }
    assert_eq!(count, 26);
}

#[test]
fn mass_departure_releases_events_and_bounds_lane_scratch() {
    for predecode in [false, true] {
        let mut q = Ingress::new(Settings {
            predecode,
            ..Settings::default()
        });
        let p = q.producer();
        for peer in 1..=1600 {
            p.joined(peer, "p".into());
            for _ in 0..if peer == 1 { 64 } else { 6 } {
                p.receive_borrowed(peer, &[1; 20], <[u8]>::len).unwrap();
            }
            p.left(peer);
        }
        let r = q.drain(
            Limits {
                events: 20000,
                per_peer: 256,
            },
            |_, e| {
                if let Event::Left { peer } = e {
                    p.remove_peer_accounting(peer);
                }
                Ok::<_, ()>(())
            },
        );
        assert_eq!(r.deferred, 0);
        assert_eq!(p.accounting_peers(), 0);
        let stats = q.storage();
        assert_eq!(stats.live_events, 0);
        assert_eq!(stats.active_lanes, 0);
        assert!(stats.spare_lanes <= 512);
        assert!(stats.spare_lane_slots <= 512 * 32);
        // Vec may round the 8192-slot shrink request up, but never retains
        // references to handled events. The next warm workload reuses bodies.
        assert!(stats.reusable_batch_slots <= 8192);
        assert_eq!(stats.pooled_bodies, 64 + 1599 * 6);
        q.trim_body_pool(512, 64 * 1024);
        assert_eq!(p.pooled_bodies(), 512);
    }
}

#[test]
fn concurrent_producers_preserve_each_peer_fifo_and_reservations() {
    for predecode in [false, true] {
        let mut queue = Ingress::new(Settings {
            predecode,
            max_events_per_peer: 16,
            ..Settings::default()
        });
        let producer = queue.producer();
        let mut workers = Vec::new();
        for peer in 1..=256 {
            let producer = producer.clone();
            workers.push(std::thread::spawn(move || {
                producer.joined(peer, "p".into());
                for i in 0..16 {
                    producer.receive_borrowed(peer, &[i], <[u8]>::len).unwrap();
                }
                producer.left(peer);
            }));
        }
        for worker in workers {
            worker.join().unwrap();
        }
        let mut last = [0; 256];
        let r = queue.drain(Limits::default(), |_, event| {
            let peer = event.peer() as usize - 1;
            if let Event::Packet { body, .. } = event {
                assert_eq!(body[0], last[peer]);
                last[peer] += 1;
            }
            if let Event::Left { peer } = event {
                producer.remove_peer_accounting(peer);
            }
            Ok::<_, ()>(())
        });
        assert_eq!(r.processed, 256 * 18);
        assert_eq!(last, [16; 256]);
        assert_eq!(producer.accounting_peers(), 0);
        assert_eq!(queue.storage().live_events, 0);
    }
}

#[test]
fn sequential_owned_packets_do_not_grow_the_idle_body_pool() {
    for predecode in [false, true] {
        let mut queue = Ingress::new(Settings {
            predecode,
            ..Settings::default()
        });
        let producer = queue.producer();
        producer.joined(1, "p".into());
        queue.drain(Limits::default(), accept);
        for _ in 0..1000 {
            let body = vec![1u8; 20];
            let address = body.as_ptr();
            producer.receive_owned(1, body, <[u8]>::len).unwrap();
            queue.drain(Limits::default(), |_, e| {
                if let Event::Packet { body, .. } = e {
                    assert_eq!(body.as_ptr(), address);
                }
                Ok::<_, ()>(())
            });
            assert_eq!(producer.pooled_bodies(), 1);
        }
        queue.trim_body_pool(0, 0);
        assert_eq!(producer.pooled_bodies(), 0);
        producer.receive_borrowed(1, &[2; 20], <[u8]>::len).unwrap();
        queue.drain(Limits::default(), accept);
        assert_eq!(producer.pooled_bodies(), 1); // a real new peak may grow again
    }
}
