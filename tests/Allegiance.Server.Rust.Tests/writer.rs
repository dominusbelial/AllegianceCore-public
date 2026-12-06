use allegiance_server::net::mux::{JoinError, Mux};
use allegiance_server::net::writer::*;
use std::sync::{Arc, Barrier};

fn collect(w: &mut Writer, out: &mut Vec<u8>, max: usize) -> Drain {
    w.drain(0, |segments| {
        let mut left = max;
        for segment in segments {
            let n = left.min(segment.len());
            out.extend_from_slice(&segment[..n]);
            left -= n;
        }
        Outcome::Sent(max - left)
    })
}
#[test]
fn every_partial_boundary_preserves_inflight_and_priority_in_both_modes() {
    for mode in [Mode::Pool, Mode::Legacy] {
        for batch_writes in [false, true] {
            for split in 0..=9 {
                let pool = FramePool::default();
                let mut writer = Writer::new(
                    Settings {
                        mode,
                        batch_writes,
                        ..Settings::default()
                    },
                    pool.clone(),
                    0,
                );
                let sender = writer.sender();
                sender.enqueue_data(&[1, 2, 3, 4], false, 7, 0);
                let mut bytes = Vec::new();
                collect(&mut writer, &mut bytes, split);
                sender.enqueue_data(&[5, 6, 7, 8], false, 7, 0);
                sender.enqueue_data(&[9, 10, 11, 12], false, 7, 0);
                sender.enqueue_data(&[13, 14, 15, 16], true, 0, 0);
                while matches!(collect(&mut writer, &mut bytes, usize::MAX), Drain::Wrote) {}
                let expected: Vec<u8> = [[1, 2, 3, 4], [13, 14, 15, 16], [9, 10, 11, 12]]
                    .iter()
                    .flat_map(|b| pool.data(b).bytes().to_vec())
                    .collect();
                assert_eq!(
                    bytes, expected,
                    "mode={mode:?}, batch={batch_writes}, split={split}"
                );
                assert_eq!(sender.snapshot(0).superseded, 1);
                assert_eq!(sender.snapshot(0).outstanding_bytes, 0);
            }
        }
    }
}
#[test]
fn committed_batch_precedes_new_ordered_and_keyed_frames() {
    let pool = FramePool::default();
    let mut writer = Writer::new(
        Settings {
            batch_writes: true,
            ..Settings::default()
        },
        pool.clone(),
        0,
    );
    let sender = writer.sender();
    for (len, byte, key) in [(100, 1, 0), (200, 2, 1), (300, 3, 2)] {
        sender.enqueue(pool.framed(&vec![byte; len]), key == 0, key, 0);
    }
    let mut bytes = Vec::new();
    collect(&mut writer, &mut bytes, 150);
    assert_eq!(sender.snapshot(0).inflight_bytes, 450);
    sender.enqueue(pool.framed(&[4; 400]), false, 1, 0);
    sender.enqueue(pool.framed(&[5; 50]), true, 0, 0);
    assert_eq!(writer.drain(0, |_| Outcome::Blocked), Drain::Blocked);
    assert_eq!(sender.snapshot(0).inflight_bytes, 900);
    collect(&mut writer, &mut bytes, usize::MAX);
    let expected: Vec<u8> = [(100, 1), (200, 2), (300, 3), (50, 5), (400, 4)]
        .into_iter()
        .flat_map(|(n, b)| vec![b; n])
        .collect();
    assert_eq!(bytes, expected);
}
#[test]
fn close_during_io_preserves_leases_and_does_not_hold_producer_lock() {
    for batch_writes in [false, true] {
        let pool = FramePool::default();
        let mut writer = Writer::new(
            Settings {
                batch_writes,
                ..Settings::default()
            },
            pool.clone(),
            0,
        );
        let sender = writer.sender();
        sender.enqueue_data(&[1; 100], true, 0, 0);
        sender.enqueue_data(&[2; 100], true, 0, 0);
        let barrier = Arc::new(Barrier::new(2));
        let thread = std::thread::spawn({
            let sender = sender.clone();
            let barrier = barrier.clone();
            move || {
                barrier.wait();
                sender.close(Reason::Shutdown);
                barrier.wait();
            }
        });
        assert_eq!(
            writer.drain(0, |segments| {
                let expected: Vec<Vec<u8>> = segments.iter().map(|b| b.to_vec()).collect();
                barrier.wait();
                barrier.wait();
                for (a, b) in segments.iter().zip(expected) {
                    assert_eq!(&**a, b);
                }
                assert!(pool.storage().2 > 0);
                Outcome::Blocked
            }),
            Drain::Dead
        );
        thread.join().unwrap();
        assert_eq!(pool.storage().2, 0);
    }
}
#[test]
fn capacity_sheds_only_best_effort_stream_and_replacement_keeps_position() {
    let pool = FramePool::default();
    let writer = Writer::new(
        Settings {
            capacity_bytes: 20,
            ..Settings::default()
        },
        pool.clone(),
        0,
    );
    let s = writer.sender();
    s.enqueue(pool.framed(&[1; 10]), false, 1, 0);
    s.enqueue(pool.framed(&[2; 10]), true, 2, 0);
    s.enqueue(pool.framed(&[3; 10]), false, 0, 0);
    assert_eq!(s.snapshot(0).shed, 1);
    assert_eq!(s.snapshot(0).ordered, 1);
    s.enqueue(pool.framed(&[4; 11]), true, 2, 0);
    assert_eq!(s.snapshot(0).queued_bytes, 21); // replacement doesn't run shedder
    assert_eq!(s.pending()[2][0].2, [4; 11]);
}
#[test]
fn flush_is_bounded_rejects_later_sends_and_finishes_partial() {
    for mode in [Mode::Pool, Mode::Legacy] {
        let pool = FramePool::default();
        let mut w = Writer::new(
            Settings {
                mode,
                send_timeout_ms: 100,
                ..Settings::default()
            },
            pool,
            0,
        );
        let s = w.sender();
        s.enqueue_data(&[1; 4], true, 0, 0);
        let mut bytes = Vec::new();
        collect(&mut w, &mut bytes, 1);
        s.close_after_flush(10);
        s.enqueue_data(&[2; 4], true, 0, 11);
        assert_eq!(s.snapshot(11).enqueued_bytes, 9);
        assert_eq!(collect(&mut w, &mut bytes, usize::MAX), Drain::Dead);
        assert_eq!(s.snapshot(12).reason, Some(Reason::Shutdown));
        let mut w = Writer::new(
            Settings {
                mode,
                send_timeout_ms: 100,
                ..Settings::default()
            },
            FramePool::default(),
            0,
        );
        let s = w.sender();
        s.enqueue_data(&[1; 4], true, 0, 0);
        s.close_after_flush(10);
        s.poll_time(109);
        assert_eq!(s.snapshot(109).reason, None);
        s.poll_time(110);
        assert_eq!(w.drain(110, |_| panic!("closed")), Drain::Dead);
    }
}
#[test]
fn exact_liveness_boundaries_and_human_exemptions_match_csharp() {
    let pool = FramePool::default();
    let settings = Settings {
        capacity_bytes: 8,
        hard_cap_bytes: 100,
        overflow_ms: 5,
        no_progress_ms: 30,
        human_grace_ms: 60,
        ..Settings::default()
    };
    let w = Writer::new(settings, pool.clone(), 0);
    let s = w.sender();
    s.enqueue(pool.framed(&[1; 9]), true, 0, 0);
    s.enqueue(pool.framed(&[1; 9]), true, 0, 1); // overflow starts only second enqueue
    s.enqueue(pool.framed(&[1; 9]), true, 0, 5);
    assert_eq!(s.snapshot(5).reason, None);
    s.enqueue(pool.framed(&[1; 9]), true, 0, 6);
    assert_eq!(s.snapshot(6).reason, Some(Reason::QueueOverCapacity));
    let w = Writer::new(settings, pool.clone(), 0);
    let s = w.sender();
    s.set_human(true);
    s.enqueue(pool.framed(&[1; 9]), true, 1, 0);
    s.enqueue(pool.framed(&[1; 9]), true, 1, 59);
    assert_eq!(s.snapshot(59).reason, None);
    s.enqueue(pool.framed(&[1; 9]), true, 1, 60);
    assert_eq!(s.snapshot(60).reason, Some(Reason::NoWriteProgress));
    let w = Writer::new(settings, pool.clone(), 0);
    let s = w.sender();
    s.set_human(true);
    s.enqueue(pool.framed(&[1; 101]), true, 0, 0);
    assert_eq!(s.snapshot(0).reason, Some(Reason::QueueHardCap));
}
#[test]
fn unknown_progress_and_hard_errors_close_with_exact_reason() {
    for outcome in [Outcome::Timeout, Outcome::Error] {
        let mut w = Writer::new(Settings::default(), FramePool::default(), 0);
        let s = w.sender();
        s.enqueue_data(&[1; 4], true, 0, 0);
        assert_eq!(w.drain(0, |_| outcome), Drain::Dead);
        assert_eq!(
            s.snapshot(0).reason,
            Some(if outcome == Outcome::Timeout {
                Reason::SendTimeout
            } else {
                Reason::SendError
            })
        );
        s.close(Reason::Shutdown);
        assert_eq!(s.snapshot(0).outstanding_bytes, 0);
    }
}
#[test]
fn batch_limits_are_32_segments_and_16k_bytes_with_oversized_head() {
    for len in [10, 8192, 16385] {
        let pool = FramePool::default();
        let mut w = Writer::new(
            Settings {
                batch_writes: true,
                ..Settings::default()
            },
            pool.clone(),
            0,
        );
        let s = w.sender();
        for _ in 0..40 {
            s.enqueue(pool.framed(&vec![1; len]), true, 0, 0);
        }
        w.drain(0, |segments| {
            assert_eq!(
                segments.len(),
                if len == 10 {
                    32
                } else if len == 8192 {
                    2
                } else {
                    1
                }
            );
            Outcome::Blocked
        });
    }
}
#[test]
fn full_width_collision_retirement_exhaustion_and_shared_fanout() {
    let pool = FramePool::default();
    let mut mux = Mux::default();
    let a = mux.add_listener();
    let b = mux.add_listener();
    let x = mux.joined(a, u32::MAX).unwrap();
    let y = mux.joined(b, u32::MAX).unwrap();
    assert_ne!(x, y);
    assert_eq!(mux.route(y).unwrap().inner, u32::MAX);
    assert_eq!(mux.joined(a, u32::MAX), Err(JoinError::DuplicateInner));
    assert_eq!(mux.cursor(), 3);
    mux.left(a, u32::MAX);
    assert_eq!(mux.joined(a, u32::MAX).unwrap(), 4);
    assert_eq!(mux.route(x), None);
    let mut end = Mux::with_cursor(u32::MAX - 1);
    end.add_listener();
    assert_eq!(end.joined(0, 0).unwrap(), u32::MAX);
    assert_eq!(end.joined(0, 1), Err(JoinError::Exhausted));
    let frame = pool.data(&[1; 4]);
    let frame_copy = frame.clone();
    assert!(frame.shares_storage(&frame_copy));
    let mut writers: Vec<_> = (0..256)
        .map(|_| Writer::new(Settings::default(), pool.clone(), 0))
        .collect();
    let targets: Vec<_> = (0..256)
        .map(|inner| {
            let id = mux.joined(b, inner).unwrap();
            mux.bind_sender(id, writers[inner as usize].sender());
            id
        })
        .collect();
    mux.fan_out(&targets, &frame, true, 0, 0);
    drop(frame_copy);
    drop(frame);
    assert_eq!(pool.storage().0, 1);
    assert_eq!(pool.storage().2, 1);
    for w in &mut writers {
        w.drain(0, |segments| {
            Outcome::Sent(segments.iter().map(|s| s.len()).sum())
        });
    }
    assert_eq!(pool.storage().2, 0);
    pool.trim_idle();
    assert_eq!(pool.storage(), (0, 0, 0));
}

#[test]
fn actual_nonblocking_backpressure_resumes_and_neighbor_writes() {
    use std::io::Read;
    use std::net::{TcpListener, TcpStream};
    use std::time::{Duration, Instant};
    let listener = TcpListener::bind(("127.0.0.1", 0)).unwrap();
    let mut client = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
    let (socket, _) = listener.accept().unwrap();
    client
        .set_read_timeout(Some(Duration::from_secs(10)))
        .unwrap();
    let pool = FramePool::default();
    let writer = Writer::new(
        Settings {
            batch_writes: true,
            capacity_bytes: 64 * 1024 * 1024,
            hard_cap_bytes: 64 * 1024 * 1024,
            ..Settings::default()
        },
        pool.clone(),
        0,
    );
    let mut writer = writer.into_tcp(socket).unwrap();
    let sender = writer.sender();
    // One immutable 1 MiB slab, leased sixteen times. No reader until EAGAIN.
    let body = vec![17u8; 1024 * 1024];
    let frame = pool.data(&body);
    for _ in 0..16 {
        sender.enqueue(frame.clone(), true, 0, 0);
    }
    let start = Instant::now();
    loop {
        assert!(
            start.elapsed() < Duration::from_secs(5),
            "nonblocking peer must yield"
        );
        match writer.write(0) {
            Drain::Blocked => break,
            Drain::Wrote => {}
            other => panic!("expected natural backpressure: {other:?}"),
        }
    }
    assert!(sender.snapshot(0).outstanding_bytes > 0);
    // A healthy neighboring connection on this same caller turn still drains.
    let mut neighbor = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
    let (neighbor_socket, _) = listener.accept().unwrap();
    let mut other = Writer::new(Settings::default(), pool.clone(), 0)
        .into_tcp(neighbor_socket)
        .unwrap();
    other.sender().enqueue_data(&[2; 4], true, 0, 0);
    assert_eq!(other.write(0), Drain::Wrote);
    let mut reply = [0; 9];
    neighbor.read_exact(&mut reply).unwrap();
    assert_eq!(reply, [2, 4, 0, 0, 0, 2, 2, 2, 2]);
    let reader = std::thread::spawn(move || {
        let mut header = [0; 5];
        let mut scratch = [0; 8192];
        for _ in 0..16 {
            client.read_exact(&mut header).unwrap();
            assert_eq!(header, [2, 0, 0, 16, 0]);
            for _ in 0..128 {
                client.read_exact(&mut scratch).unwrap();
                assert!(scratch.iter().all(|b| *b == 17));
                std::thread::sleep(Duration::from_micros(50));
            }
        }
    });
    while sender.snapshot(0).outstanding_bytes > 0 {
        assert!(start.elapsed() < Duration::from_secs(10));
        let result = writer.write(1);
        assert!(matches!(result, Drain::Wrote | Drain::Blocked));
        if result == Drain::Blocked {
            std::thread::yield_now();
        }
    }
    reader.join().unwrap();
    assert_eq!(sender.snapshot(0).written_bytes, 16 * (1024 * 1024 + 5));
}

#[path = "support/output_scenario.rs"]
mod scenario;
#[test]
fn every_saved_step_matches_independent_csharp_goldens() {
    let directory = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/output");
    let mut count = 0;
    for entry in std::fs::read_dir(&directory).unwrap() {
        let path = entry.unwrap().path();
        let name = path.file_name().unwrap().to_str().unwrap();
        if !name.ends_with(".script.json") {
            continue;
        }
        let script = serde_json::from_slice(&std::fs::read(&path).unwrap()).unwrap();
        let expected =
            std::fs::read_to_string(directory.join(name.replace(".script.", ".golden."))).unwrap();
        let actual = serde_json::to_string_pretty(&scenario::run(&script, false)).unwrap() + "\n";
        assert_eq!(actual, expected, "{name}");
        count += 1;
    }
    assert!(count >= 102);
}

#[test]
fn bound_socket_flush_and_owner_drop_close_and_release_producers() {
    use std::io::Read;
    use std::net::{TcpListener, TcpStream};
    use std::time::Duration;
    for mode in [Mode::Pool, Mode::Legacy] {
        let listener = TcpListener::bind(("127.0.0.1", 0)).unwrap();
        let mut client = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
        client
            .set_read_timeout(Some(Duration::from_secs(2)))
            .unwrap();
        let (socket, _) = listener.accept().unwrap();
        let writer = Writer::new(
            Settings {
                mode,
                ..Settings::default()
            },
            FramePool::default(),
            0,
        );
        let sender = writer.sender();
        sender.enqueue_data(&[1, 2, 3, 4], true, 0, 0);
        sender.close_after_flush(0);
        let mut tcp = writer.into_tcp(socket).unwrap();
        assert_eq!(tcp.write(1), Drain::Dead);
        let mut received = Vec::new();
        client.read_to_end(&mut received).unwrap();
        assert_eq!(received, [2, 4, 0, 0, 0, 1, 2, 3, 4]);
        assert_eq!(sender.snapshot(1).reason, Some(Reason::Shutdown));
        assert_eq!(sender.snapshot(1).outstanding_bytes, 0);
        let writer = Writer::new(
            Settings {
                mode,
                ..Settings::default()
            },
            FramePool::default(),
            0,
        );
        let sender = writer.sender();
        sender.enqueue_data(&[1; 4], true, 0, 0);
        drop(writer);
        sender.enqueue_data(&[2; 4], true, 0, 0);
        assert_eq!(sender.snapshot(0).outstanding_bytes, 0);
        assert_eq!(sender.snapshot(0).reason, Some(Reason::Shutdown));
    }
}
