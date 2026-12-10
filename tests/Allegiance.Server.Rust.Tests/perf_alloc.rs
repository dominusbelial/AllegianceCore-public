//! RS-H71 counting global allocator (`perf-count-alloc`): allocation counts and
//! bytes per thread, and the zero-allocation tick contract measured with the
//! real counter installed at the crate root.
//!
//! Gated by `cfg` instead of `required-features`: the oracles' mutant-crate copiers drop each
//! `[[test]]` block as a header plus two lines, so a third `required-features` line would be
//! orphaned (and collide with RS-H67B's) in their copied manifests.
#![cfg(feature = "perf-count-alloc")]
use allegiance_server::perf::alloc::{self, Counting};
use allegiance_server::perf::window::{Config, Perf};
use allegiance_server::service::metrics::Output;
use std::cell::Cell;
use std::path::PathBuf;
use std::rc::Rc;

#[global_allocator]
static A: Counting = Counting;

#[test]
fn counting_allocator_reports_own_allocation_and_per_thread_totals() {
    // Register before measuring: registration interns a label (slow path).
    let slot = alloc::register_thread("sim");
    assert_ne!(slot, usize::MAX);
    assert_eq!(alloc::register_thread("sim"), slot, "one slot per thread");

    // The global snapshot covers every test thread; the per-thread totals are
    // the honest comparison for the calling thread.
    let totals = alloc::snapshot().expect("feature on");
    let before = alloc::thread().expect("feature on");
    assert!(totals.allocs >= before.allocs);
    std::hint::black_box(vec![0u8; 4096]);
    let after = alloc::thread().unwrap();
    assert!(after.allocs > before.allocs);
    assert!(after.bytes >= before.bytes + 4096);
    assert!(after.live_bytes() > 0);
    alloc::publish();
    let published = alloc::threads();
    assert_eq!(published.len(), 1);
    assert_eq!(published[0].0, "sim");
    assert!(published[0].1.allocs >= after.allocs);
    println!(
        "counting allocator: allocs={} bytes={} live={} published={:?}",
        after.allocs,
        after.bytes,
        after.live_bytes(),
        published[0].1
    );
}

#[test]
fn disabled_ticks_and_steady_enabled_ticks_allocate_zero() {
    let mut out = Output::default();
    let clock = Rc::new(Cell::new(0i64));
    let sample = clock.clone();
    // Disabled recorder: no arena, no header, no clock read.
    let disabled = Perf::disabled();
    let before = alloc::thread().unwrap().allocs;
    for _ in 0..10_000 {
        disabled.begin_tick();
        drop(disabled.stage("step:drain"));
        disabled.counter("step:drain", "frames", 1);
        disabled.end_tick(&mut out);
    }
    assert_eq!(alloc::thread().unwrap().allocs, before);
    assert!(out.stdout.is_empty());
    drop(disabled);

    // Enabled: warm two ticks so every arena/capacity exists, then one tick must
    // not allocate (the window flush, which formats, is excluded here).
    let config = Config {
        interval_seconds: 1000,
        proc_root: PathBuf::from("/nonexistent-rs-h71"),
        cgroup_root: None,
        stages: 8,
        ticks: 16,
        ..Config::default()
    };
    let perf = Perf::new(
        config,
        move || {
            let ns = sample.get();
            sample.set(ns + 900_000);
            allegiance_server::service::metrics::Clock {
                unix_seconds: 1_796_860_800,
                monotonic_ms: ns as f64 / 1_000_000.,
                monotonic_ns: Some(ns),
                sim_ms: ns as f64 / 1_000_000.,
            }
        },
        &mut out,
    );
    let mut tick = || {
        perf.begin_tick();
        {
            let _drain = perf.stage("step:drain");
            drop(perf.stage("step:update"));
        }
        perf.end_tick(&mut out);
    };
    tick();
    tick();
    let before = alloc::thread().unwrap().allocs;
    for _ in 0..100 {
        tick();
    }
    assert_eq!(
        alloc::thread().unwrap().allocs,
        before,
        "100 enabled ticks allocated"
    );
    println!(
        "disabled 10000 ticks: 0 allocs; enabled 100 steady ticks: 0 allocs; allocs={}",
        before
    );
}
