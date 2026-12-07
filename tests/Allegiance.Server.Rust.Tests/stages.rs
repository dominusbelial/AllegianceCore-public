#[path = "../../tools/rs-stage-oracle/driver.rs"]
mod driver;
use allegiance_server::{
    data::canonical::sha256,
    sim::stages::{Event, Mission, Model, Sector, Timer},
};

#[test]
fn independent_csharp_goldens_cover_every_ordered_stage_clock_and_motion_bit() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/stages");
    let digests: serde_json::Value =
        serde_json::from_slice(&std::fs::read(root.join("digests.json")).unwrap()).unwrap();
    assert!(digests.as_object().unwrap().len() >= 14);
    for (name, expected) in digests.as_object().unwrap() {
        let script = serde_json::from_slice(
            &std::fs::read(root.join(format!("{name}.script.json"))).unwrap(),
        )
        .unwrap();
        let actual = driver::trace(&script);
        assert_eq!(sha256(actual.as_bytes()), expected["sha256"], "{name}");
        assert_eq!(actual.lines().count() as u64, expected["rows"], "{name}");
    }
}

#[test]
fn retired_slot_generation_cannot_alias_a_captured_successor() {
    let mut m = Mission::new(0.0, 4);
    m.sectors.push(Sector::new(0, 0.0, 4));
    let a = m.insert(Model::new(1, 0.0), 0);
    let b = m.insert(Model::new(2, 0.0), 0);
    let mut visited = Vec::new();
    let mut replacement = None;
    m.update(0.05, &mut |m: &mut Mission, e: Event| {
        if e.stage == "model" {
            visited.push(e.object);
            if e.object == 1 {
                assert!(m.destroy(b));
                replacement = Some(m.insert(Model::new(2, e.time), 0));
            }
        }
    })
    .unwrap();
    assert_eq!(visited, [1]);
    assert!(m.model(b).is_none());
    assert!(m.model(a).is_some());
    assert_ne!(replacement.unwrap(), b);
    assert_eq!(m.sectors[0].members(), &[a, replacement.unwrap()]);
}

#[test]
fn due_timer_is_removed_before_a_callback_reenters_the_same_sector() {
    let mut m = Mission::new(0.0, 4);
    m.sectors.push(Sector::new(0, 0.0, 4));
    m.sectors[0].schedule(Timer {
        deadline: 0.05,
        token: 1,
    });
    let mut calls = 0;
    m.update(0.05, &mut |m: &mut Mission, e: Event| {
        if e.stage == "timer" {
            calls += 1;
            assert!(m.sectors[0].pending_timers().is_empty());
            // Non-increasing nested update cannot dispatch the same timer again.
            m.update_sector(0, 0.05, &mut |_: &mut Mission, _: Event| {
                panic!("reentered")
            });
        }
    })
    .unwrap();
    assert_eq!(calls, 1);
}

#[test]
fn callback_unwind_releases_scratch_before_owner_reuses_retired_slots() {
    let mut m = Mission::new(0.0, 4);
    m.sectors.push(Sector::new(0, 0.0, 4));
    let h = m.insert(Model::new(1, 0.0), 0);
    let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        m.update(0.05, &mut |_: &mut Mission, e: Event| {
            if e.stage == "model" {
                panic!("synchronous callback failure");
            }
        })
        .unwrap();
    }));
    assert!(result.is_err());
    assert_eq!(m.model(h).unwrap().last_update, 0.0);
    assert!(m.destroy(h));
    m.release_quiescent();
    let next = m.insert(Model::new(2, 0.05), 0);
    assert_eq!(next.slot, h.slot);
    assert_ne!(next.generation, h.generation);
    assert!(m.model(h).is_none());
    m.update(0.1, &mut |_: &mut Mission, _: Event| {}).unwrap();
    assert_eq!(m.model(next).unwrap().last_update, 0.1);
}

#[test]
fn live_recording_matches_csharp_at_all_four_phase_flag_combinations() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/stages");
    let mut script: serde_json::Value =
        serde_json::from_slice(&std::fs::read(root.join("live.script.json")).unwrap()).unwrap();
    let expected: serde_json::Value =
        serde_json::from_slice(&std::fs::read(root.join("live.variants.json")).unwrap()).unwrap();
    for native in [false, true] {
        for queue in [false, true] {
            script["native"] = native.into();
            script["queue"] = queue.into();
            let name = format!("live-{}-{}", u8::from(native), u8::from(queue));
            let actual = driver::trace(&script);
            assert_eq!(
                sha256(actual.as_bytes()),
                expected[&name]["sha256"],
                "{name}"
            );
            assert_eq!(
                actual.lines().count() as u64,
                expected[&name]["rows"],
                "{name}"
            );
        }
    }
}
