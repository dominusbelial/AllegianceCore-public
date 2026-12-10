use allegiance_server::service::metrics::{Metrics, capture, console, scheduling};
#[test]
fn disabled_does_not_evaluate_clock_or_format() {
    let mut m = Metrics::default();
    m.tick(|| panic!("disabled clock"));
    m.capture(true, &[1, 2, 3]);
    assert!(m.capture.is_none());
    let mut c = console::Console::new(false);
    c.verbose(|| panic!("disabled format"));
    assert_eq!(c.counts.attempts, 1);
    assert_eq!(c.counts.emitted, 0);
}
#[test]
fn capture_preserves_payload_and_reports_truncation() {
    let mut out = Vec::new();
    capture::append(&mut out, true, &[0, 0xff, 1]);
    assert_eq!(&out[..5], b"S\x03\0\0\0");
    let p = capture::read(&out, 0, out.len());
    assert_eq!(p.records[0].packet, &[0, 0xff, 1]);
    assert!(!p.truncated);
    out.pop();
    let p = capture::read(&out, 0, out.len());
    assert_eq!(p.offset, 0);
    assert!(p.truncated);
}
#[test]
fn rate_gate_rollover_remove_and_suppression_are_exact() {
    let mut r = console::RateLimiter::default();
    for _ in 0..5 {
        assert!(r.ticket(1, 0).emit);
    }
    for i in 1..=201 {
        let t = r.ticket(1, 1);
        assert!(!t.emit);
        assert_eq!(t.suppressed, i);
        assert_eq!(t.summarize, i % 100 == 0);
    }
    assert!(r.ticket(1, 5000).emit);
    r.remove(1);
    assert!(r.ticket(1, 5000).emit);
}
#[test]
fn histogram_uses_power_of_two_upper_bounds_and_resets() {
    let mut h = scheduling::Histogram::new(1_000_000_000);
    for i in 1..=100 {
        h.record(i * 1_000_000);
    }
    let w = h.drain();
    assert_eq!(w.samples, 100);
    assert_eq!(w.mean_ms, 50.5);
    assert_eq!(w.max_ms, 100.);
    assert_eq!(w.p95_upper_ms, 100.);
    assert_eq!(h.drain(), scheduling::Delay::default());
}

#[test]
fn csharp_decimal_midpoints_and_signed_zero_are_preserved() {
    use allegiance_server::service::metrics::{json, number};
    assert_eq!(number(1.005, 2, false), "1.01");
    assert_eq!(number(-1.015, 2, false), "-1.02");
    assert_eq!(number(-0.0, 3, true), "-0");
    assert_eq!(number(-0.000001, 2, false), "-0.00");
    assert_eq!(json::single(-0.0), "-0");
    assert_eq!(json::float(1e17), "1E+17");
}

#[test]
fn telemetry_retirement_keeps_host_viewers_and_unexpired_lane_totals() {
    use allegiance_server::service::metrics::{Output, broadcast::*};
    let mut t = Broadcast::new();
    t.advance(100);
    t.set_viewer(
        7,
        Viewer {
            tracked: Some(vec![4, 5]),
            ..Viewer::default()
        },
    );
    t.record(7, 0, Category::Other, 8, &[4, 0, 90, 0, 0, 0, 0, 0], 0);
    assert_eq!(t.window_bytes(Category::Other, 100), 8);
    t.retire_peer(7);
    assert_eq!(t.window_bytes(Category::Other, 100), 0);
    let mut out = Output::default();
    t.report(
        Report {
            now_seconds: 100.,
            window_seconds: 5.,
            unix: 0,
            subjects: &[],
            queues: Queues::default(),
            csv: false,
        },
        &mut out,
    );
    assert!(out.stdout.contains("ids=1 attributedBytes=8"));
    assert!(out.stdout.contains("visiblePairs=2 ships=0"));
    t.advance(105);
    let mut out = Output::default();
    t.report(
        Report {
            now_seconds: 105.,
            window_seconds: 5.,
            unix: 0,
            subjects: &[],
            queues: Queues::default(),
            csv: false,
        },
        &mut out,
    );
    assert!(out.stdout.contains("ids=0 attributedBytes=0"));
}

#[test]
fn pose_stamps_update_in_place_and_compaction_retains_identity_index() {
    use allegiance_server::service::metrics::broadcast::*;
    let mut t = Broadcast::new();
    for ship in [10, 3, 8] {
        t.peer(1).mark(Stamp {
            ship,
            sim_ms: 1.,
            position: None,
        });
    }
    t.peer(1).mark(Stamp {
        ship: 3,
        sim_ms: 5.,
        position: None,
    });
    assert_eq!(
        t.peer(1)
            .stamps()
            .iter()
            .map(|s| s.ship)
            .collect::<Vec<_>>(),
        [10, 3, 8]
    );
    t.retire_ships(&[3, 8]);
    t.peer(1).mark(Stamp {
        ship: 8,
        sim_ms: 7.,
        position: None,
    });
    assert_eq!(t.peer(1).stamps()[1].sim_ms, 7.);
}

#[test]
fn reusable_pool_probe_never_overlaps_and_disposal_does_not_harvest() {
    use allegiance_server::service::metrics::scheduling::*;
    let mut p = Probe::new(0, 0, 1_000_000_000);
    assert!(p.sample(1_000_000_000));
    assert!(!p.sample(1_100_000_000));
    p.complete(1_250_000_000);
    let (w, queued) = p.drain(
        1_500_000_000,
        PoolFacts {
            threads: 2,
            pending: 0,
            completed: 3,
        },
    );
    assert!(!queued);
    assert_eq!(w.delay.samples, 1);
    assert_eq!(w.delay.max_ms, 250.);
    assert!(p.sample(2_000_000_000));
    p.dispose();
    p.complete(3_000_000_000);
    assert_eq!(
        p.drain(4_000_000_000, PoolFacts::default()).0.delay.samples,
        0
    );
}

#[test]
fn pod_lifetimes_use_instance_identity_even_when_wire_ids_repeat() {
    use allegiance_server::service::metrics::receipts::*;
    let mut pods = Pods::default();
    let mut out = String::new();
    let a = Pod {
        instance: 1,
        ship: 7,
        sector: Some(0),
        ..Pod::default()
    };
    let b = Pod {
        instance: 2,
        ..a.clone()
    };
    pods.begin(&a, 1., None, &mut out);
    pods.begin(&b, 2., None, &mut out);
    assert_eq!(pods.active_count(), 2);
    assert_eq!(pods.end(&a, 3., "removed", &mut out).unwrap().seconds, 2.);
    assert_eq!(pods.active_count(), 1);
    assert!(pods.end(&a, 4., "removed", &mut out).is_none());
    assert_eq!(pods.end(&b, 5., "oxygen", &mut out).unwrap().seconds, 3.);
}

#[test]
fn monthly_sender_is_bounded_and_only_the_drain_touches_disk() {
    use allegiance_server::service::metrics::{Output, receipts::playlog::*, rotated};
    let dir = std::env::temp_dir().join(format!("allegiance-rs-h66-{}", std::process::id()));
    if dir.exists() {
        std::fs::remove_dir_all(&dir).unwrap();
    }
    let config = Config {
        path: dir.join("plays.jsonl").to_str().unwrap().into(),
        queue_capacity: 1,
        ..Config::default()
    };
    let entry = Entry::Match(MatchEntry {
        match_id: "synthetic".into(),
        start: Time {
            millis: 1796083200000,
        },
        end: Time {
            millis: 1796169600000,
        },
        civs: vec![],
        map: "test".into(),
        humans: 1,
        bots: 0,
        winner: None,
    });
    let (mut sender, mut drain) = rotated::channel(&config).unwrap();
    assert!(sender.try_write(entry.clone()));
    assert!(!sender.try_write(entry.clone()));
    assert!(!dir.exists());
    sender.close();
    assert!(!sender.try_write(entry));
    let mut out = Output::default();
    drain.drain(
        Time {
            millis: 1796864400000,
        },
        &mut out,
    );
    drain.close_receipt(&mut out);
    drain.close_receipt(&mut out);
    assert_eq!(
        out.stdout,
        "[playlog] written=1 dropped=2 writeFailures=0\n"
    );
    let files: Vec<_> = std::fs::read_dir(&dir).unwrap().collect();
    assert_eq!(files.len(), 1);
    std::fs::remove_dir_all(dir).unwrap();
}

#[test]
fn installed_console_and_capture_do_not_request_an_unused_tick_clock() {
    let mut m = Metrics {
        console: Some(console::Console::new(false)),
        capture: Some(Vec::new()),
        ..Metrics::default()
    };
    m.tick(|| panic!("no clock consumer is enabled"));
    m.console
        .as_mut()
        .unwrap()
        .verbose(|| panic!("verbosity disabled"));
    m.capture(true, &[1, 2]);
    assert_eq!(m.capture.as_deref().unwrap(), b"S\x02\0\0\0\x01\x02");
}

#[test]
fn utc_json_tokens_keep_all_seven_date_time_offset_digits() {
    use allegiance_server::service::metrics::json::utc_ticks;
    assert_eq!(utc_ticks(1), "\"1970-01-01T00:00:00.0000001+00:00\"");
    assert_eq!(utc_ticks(-1), "\"1969-12-31T23:59:59.9999999+00:00\"");
    assert_eq!(utc_ticks(1_230_000), "\"1970-01-01T00:00:00.123+00:00\"");
}

#[test]
fn pod_home_prefers_fewer_directed_hops_then_distance_and_registration_order() {
    use allegiance_server::service::metrics::receipts::*;
    let pod = Pod {
        side: Some(0),
        sector: Some(0),
        ..Pod::default()
    };
    let sectors = [
        PodSector {
            id: 0,
            destinations: vec![1],
        },
        PodSector {
            id: 1,
            destinations: vec![2],
        },
        PodSector {
            id: 2,
            destinations: vec![],
        },
        PodSector {
            id: 3,
            destinations: vec![0],
        },
    ];
    let candidate = |sector, station, x| HomeCandidate {
        home: Home {
            sector,
            station,
            station_type: 1,
            model: String::new(),
            radius: 1.,
            position: [x, 0., 0.],
            forward: [0., 0., 1.],
            up: [0., 1., 0.],
        },
        side: 0,
        dead: false,
        restart: true,
    };
    let mut homes = vec![
        candidate(2, 20, 1.),
        candidate(1, 10, 1000.),
        candidate(1, 11, 10.),
        candidate(1, 12, 10.),
        candidate(3, 30, 0.),
    ];
    assert_eq!(choose_pod_home(&pod, &sectors, &homes).unwrap().station, 11);
    homes[2].dead = true;
    assert_eq!(choose_pod_home(&pod, &sectors, &homes).unwrap().station, 12);
    homes[3].side = 1;
    homes[1].restart = false;
    assert_eq!(choose_pod_home(&pod, &sectors, &homes).unwrap().station, 20);
    assert!(choose_pod_home(&Pod { side: None, ..pod }, &sectors, &homes).is_none());
}

#[test]
fn csv_peer_ties_follow_clr_chains_after_retirement_and_reinsertion() {
    use allegiance_server::service::metrics::{Output, broadcast::*};
    let mut t = Broadcast::with_concurrency(4);
    t.advance(100);
    for id in [7, 44, 81] {
        t.record(id, 0, Category::Other, 8, &[4, 0, 90, 0, 0, 0, 0, 0], 0);
    }
    assert_eq!(t.registry_trace(), "37|4|9|81,44,7");
    let mut out = Output::default();
    t.report(
        Report {
            now_seconds: 100.,
            window_seconds: 5.,
            unix: 0,
            subjects: &[],
            queues: Queues::default(),
            csv: true,
        },
        &mut out,
    );
    let rows: Vec<_> = out
        .csv
        .lines()
        .filter(|line| line.contains(",bb-peer,"))
        .map(|line| line.split(',').nth(3).unwrap())
        .collect();
    assert_eq!(rows, ["peer=81", "peer=44", "peer=7"]);
    t.retire_peer(44);
    t.peer(44);
    assert_eq!(t.registry_trace(), "37|4|9|44,81,7");
}

#[test]
fn stopwatch_time_span_quantization_precedes_histograms_and_rates() {
    use allegiance_server::service::metrics::{Clock, Output, profiler, scheduling};
    let start = Clock {
        monotonic_ns: Some(1_000_000_000_000_000_000),
        ..Clock::default()
    };
    let end = Clock {
        unix_seconds: 5,
        monotonic_ns: Some(1_000_000_000_001_234_560),
        ..Clock::default()
    };
    let mut out = Output::default();
    let mut p = profiler::Profiler::new(
        profiler::Config {
            quantiles: true,
            ..profiler::Config::default()
        },
        start,
        profiler::Runtime::default(),
        &mut out,
    );
    p.begin_tick(start, profiler::Runtime::default());
    p.end_tick(end, profiler::Runtime::default(), &mut out);
    assert!(out.stdout.contains("histogramUs=1234:1"));
    let mut probe = scheduling::Probe::new(0, 0, 1_000_000_000);
    let w = probe
        .drain(
            160,
            scheduling::PoolFacts {
                completed: 1,
                ..scheduling::PoolFacts::default()
            },
        )
        .0;
    assert_eq!(w.seconds, 0.0000001);
    assert_eq!(w.completed_per_second, 10_000_000.);
}
