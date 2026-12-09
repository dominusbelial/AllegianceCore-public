use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering};

use allegiance_server::broadcast::events::*;
use allegiance_server::broadcast::publisher::{Options, Publisher};

struct Counting;
static CALLS: AtomicUsize = AtomicUsize::new(0);

// SAFETY: allocation/deallocation are forwarded with their original arguments.
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn alloc_zeroed(&self, layout: Layout) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc_zeroed(layout) }
    }
    unsafe fn realloc(&self, ptr: *mut u8, layout: Layout, size: usize) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.realloc(ptr, layout, size) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}
#[global_allocator]
static ALLOCATOR: Counting = Counting;

#[test]
fn combat_and_status_fanout_allocate_zero_after_warmup() {
    status_composition();
    let before = CALLS.load(Ordering::SeqCst);
    std::hint::black_box(vec![0; 4096]);
    assert!(CALLS.load(Ordering::SeqCst) > before);
    for sides in [2usize, 4] {
        for batch in [false, true] {
            for cull in [false, true] {
                let world = World {
                    ships: (0..200)
                        .map(|i| {
                            let mut s = Ship::new(i as i16, i as u64 + 1);
                            s.view.side = Some((i % sides) as i16);
                            s.view.pose.position = [i as f32 * 10., 0., 0.];
                            s
                        })
                        .collect(),
                    peers: (0..sides)
                        .map(|i| Peer {
                            id: i as u32 + 1,
                            ship: i,
                            sector: 0,
                            roster_sector: 0,
                            admin: false,
                        })
                        .collect(),
                    missions: vec![0],
                    sectors: vec![(0, 0)],
                    ..World::default()
                };
                let publisher = Publisher::new(Box::new(|_| Ok(())), Options::default());
                let mut events = Events::new(Config { batch, cull });
                let mut tick = |t: u32| {
                    let mut out = publisher.begin(t as i64).unwrap();
                    events.begin(&world, t);
                    for source in 0..world.ships.len() {
                        events.shot(
                            &world,
                            Shot {
                                source: Source::Ship(source),
                                mission: 0,
                                sector: 0,
                                type_id: 3,
                                position: world.ships[source].view.pose.position,
                                forward: [0., 0., 1.],
                                velocity: [0., 0., 100.],
                                lifespan: 2.,
                                type_lifespan: 2.,
                            },
                            t as f64 / 20.,
                            &mut out,
                        );
                    }
                    events.complete_gunfire(&mut out);
                    events.stations(&world, &mut out, |_, _, _, _| {});
                    events.asteroids(&world, &mut out);
                    events.probes(&world, &mut out);
                    events.threats(&world, &mut out);
                    events.warnings(&world, &mut out);
                    events.locks(&world, |_| 1000., &mut out);
                    events.missiles(&world, t as f64 / 20., &mut out);
                    events.mining(&world, &mut out);
                    events.cloak(&world, &mut out);
                    events.track(&world, &mut out);
                    out.complete();
                    publisher.flush();
                };
                for t in 0..100 {
                    tick(t);
                }
                let before = CALLS.load(Ordering::SeqCst);
                for t in 100..200 {
                    tick(t);
                }
                let allocations = CALLS.load(Ordering::SeqCst) - before;
                assert_eq!(allocations, 0, "sides={sides} batch={batch} cull={cull}");
                publisher.shutdown();
            }
        }
    }
}

// Run in the same test function to avoid parallel test-worker allocations.
fn status_composition() {
    for native in [false, true] {
        for gate in [false, true] {
            let mut world = World {
                ships: (0..200)
                    .map(|i| {
                        let mut s = Ship::new(i as i16, i as u64 + 1);
                        s.view.side = Some((i % 4) as i16);
                        s.view.npc = i >= 4;
                        s
                    })
                    .collect(),
                peers: (0..4)
                    .map(|i| Peer {
                        id: i as u32 + 1,
                        ship: i,
                        sector: 0,
                        roster_sector: 0,
                        admin: false,
                    })
                    .collect(),
                missions: vec![0],
                sectors: vec![(0, 0)],
                ..World::default()
            };
            let publisher = Publisher::new(Box::new(|_| Ok(())), Options::default());
            let mut status = ShipStates::new(gate);
            let mut poses = PoseStage::new(
                allegiance_server::broadcast::pose::Config {
                    native,
                    min_hz: 0.,
                    sample_ages: false,
                    ..Default::default()
                },
                200,
                4,
            )
            .unwrap();
            let mut tick = |t: u32| {
                for s in &mut world.ships {
                    s.detected = t.is_multiple_of(2);
                    s.detected_changed = true;
                    s.view.pose.position[0] += 1.;
                    s.view.seen_sides = if t.is_multiple_of(2) { 15 } else { 0 };
                }
                let mut out = publisher.begin(t as i64).unwrap();
                status.cross_side_legacy(&world, t, |_| true, |_| true, &mut out);
                status.scan(&world, |_| true);
                poses
                    .capture(&world, t, t as f64 / 20., 1000., |_| true)
                    .unwrap();
                status.project(&world, &poses, t, |_| true, |_| true, |_| None, &mut out);
                poses.ranked(&mut out);
                out.complete();
                publisher.flush();
            };
            for t in 0..100 {
                tick(t);
            }
            let before = CALLS.load(Ordering::SeqCst);
            for t in 100..200 {
                tick(t);
            }
            assert_eq!(
                CALLS.load(Ordering::SeqCst) - before,
                0,
                "status native={native} gate={gate}"
            );
            publisher.shutdown();
        }
    }
}
