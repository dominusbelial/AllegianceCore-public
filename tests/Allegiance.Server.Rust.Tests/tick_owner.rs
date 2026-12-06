use allegiance_server::{
    data::canonical::{self, first_difference},
    world::{
        arena::{Arena, Registry},
        ids::WireIds,
    },
};
use serde_json::Value;
use std::{
    fs,
    path::{Path, PathBuf},
};
#[path = "support/tick_owner_scenario.rs"]
mod scenario;
fn directory() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner")
}
#[test]
fn independent_csharp_lifecycle_bytes() {
    for name in [
        "lifecycle",
        "slow-clock",
        "shutdown-in-work",
        "wrap",
        "exhaustion",
        "callback-batches",
        "phases",
        "shutdown-pending-retirement",
        "visibility",
    ] {
        let p = directory();
        let script: Value =
            serde_json::from_slice(&fs::read(p.join(format!("{name}.script.json"))).unwrap())
                .unwrap();
        let actual = scenario::run(&script, &p);
        let expected_bytes = fs::read(p.join(format!("{name}.golden.json"))).unwrap();
        let expected: Value = serde_json::from_slice(&expected_bytes).unwrap();
        assert_eq!(
            first_difference(&expected, &actual, "owner"),
            None,
            "{name}"
        );
        assert_eq!(
            canonical::bytes(&actual),
            expected_bytes,
            "{name} canonical bytes"
        );
    }
}
#[test]
fn arena_epochs_duplicates_and_first_identity_delete() {
    let mut a = Arena::with_capacity(4);
    let mut r = Registry::with_capacity(4);
    let h = a.insert(3);
    let h2 = a.insert(3);
    r.add(h);
    r.add(h2);
    r.add(h);
    assert!(r.delete(h));
    assert_eq!(r.iter().map(|x| x.0).collect::<Vec<_>>(), [h2, h]);
    assert_eq!(a.remove(h), Some(3));
    assert!(a.get(h).is_none());
    let before = a.insert(4);
    assert_ne!(before.slot, h.slot);
    a.release_quiescent();
    let after = a.insert(5);
    assert_eq!(after.slot, h.slot);
    assert_ne!(after.generation, h.generation);
    assert!(a.get(h).is_none());
}
#[test]
fn full_id_space_and_unreserved_return_match_csharp_policy() {
    let mut ids = WireIds::new(8096);
    for n in 0..65536 {
        ids.retain(n as i16);
    }
    assert_eq!(ids.allocate(), 8095);
    assert_eq!(ids.counter(), 73632);
    ids.release(8096);
    assert_eq!(ids.allocate(), 8096);
    ids.retain(8096);
    ids.retain(8096);
    ids.release(8096);
    assert!(ids.is_live(8096));
    ids.set_counter(i32::MAX);
    ids.release(-1);
    assert_eq!(ids.allocate(), -1);
    assert_eq!(ids.counter(), i32::MIN);
}

#[test]
fn swapped_membership_and_wrong_reuse_name_first_step_and_field() {
    let p = directory();
    let script: Value =
        serde_json::from_slice(&fs::read(p.join("lifecycle.script.json")).unwrap()).unwrap();
    let actual = scenario::run(&script, &p);
    let expected: Value =
        serde_json::from_slice(&fs::read(p.join("lifecycle.golden.json")).unwrap()).unwrap();
    let mut swapped = actual.clone();
    swapped["Steps"][4]["Worlds"][0]["Ships"]
        .as_array_mut()
        .unwrap()
        .swap(0, 1);
    let order = first_difference(&expected, &swapped, "owner").unwrap();
    assert!(
        order.starts_with("owner.Steps[4].Worlds[0].Ships[0]:"),
        "{order}"
    );
    let mut reused = actual;
    reused["Steps"][11]["Allocations"][0]["Id"] = serde_json::json!(8097);
    let reuse = first_difference(&expected, &reused, "owner").unwrap();
    assert!(
        reuse.starts_with("owner.Steps[11].Allocations[0].Id:"),
        "{reuse}"
    );
    println!("negative controls: {order}; {reuse}");
}

fn boot_inputs() -> (
    allegiance_server::data::catalog::StaticCore,
    allegiance_server::data::catalog::MissionMap,
    allegiance_server::data::file_map::BootOptions,
) {
    use allegiance_server::data::{
        catalog::{MissionMap, StaticCore},
        file_map::BootOptions,
        igc::File,
    };
    let p = directory();
    let script: Value =
        serde_json::from_slice(&fs::read(p.join("lifecycle.script.json")).unwrap()).unwrap();
    let w = &script["worlds"][0];
    let c = fs::read(p.join(w["core"].as_str().unwrap())).unwrap();
    let m = fs::read(p.join(w["map"].as_str().unwrap())).unwrap();
    (
        StaticCore::load(&File::parse(&c, false).unwrap()).unwrap(),
        MissionMap::load(&File::parse(&m, false).unwrap()).unwrap(),
        BootOptions::from_value(&w["options"]).unwrap(),
    )
}

#[test]
fn generations_and_publication_epoch_survive_churn_and_cookie_preserving_rotation() {
    use allegiance_server::{
        data::population,
        tick::Owner,
        world::{Entity, Kind},
    };
    let (core, map, options) = boot_inputs();
    let mut owner = Owner::new(20);
    let first = owner.bring_up(population::boot(&core, &map, &options).unwrap());
    let old = owner.join(first, u32::MAX, None).unwrap();
    let publication = owner.begin_publication();
    assert!(owner.leave(old));
    assert!(owner.resolve(old).is_none());
    owner.step(&mut |_, _| Ok(()));
    let during = owner.join(first, 0, None).unwrap();
    assert_ne!(
        old.entity.slot, during.entity.slot,
        "a publication still holds the old epoch"
    );
    owner.release_publication(publication);
    owner.step(&mut |_, _| Ok(()));
    let after = owner.join(first, 1, None).unwrap();
    assert_eq!(old.entity.slot, after.entity.slot);
    assert_ne!(old.entity.generation, after.entity.generation);
    assert!(owner.leave(during));
    assert!(owner.leave(after));
    let stale = owner.world_mut(first).unwrap().insert(
        Kind::Buoy,
        Entity {
            id: 42,
            sector: None,
            peer: None,
        },
    );
    let publication = owner.begin_publication();
    let next = owner
        .rotate(first, population::boot(&core, &map, &options).unwrap())
        .unwrap();
    assert_eq!(next.cookie, first.cookie);
    assert_ne!(next.incarnation, first.incarnation);
    assert!(owner.resolve(stale).is_none());
    owner.step(&mut |_, _| Ok(()));
    assert!(owner.world(first).is_none());
    let replacement = owner.world_mut(next).unwrap().insert(
        Kind::Buoy,
        Entity {
            id: 42,
            sector: None,
            peer: None,
        },
    );
    assert_eq!(
        replacement.entity, stale.entity,
        "slot/generation may match across worlds"
    );
    assert!(owner.resolve(stale).is_none());
    assert_eq!(owner.resolve(replacement).unwrap().id, 42);
    owner.release_publication(publication);
    owner.step(&mut |_, _| Ok(()));
    owner.shutdown(&mut |_, _| Ok(()));
    owner.shutdown(&mut |_, _| Ok(()));
    assert!(owner.resolve(replacement).is_none());
}

#[test]
fn panicking_callback_is_isolated_and_frozen_batch_scratch_is_returned() {
    use allegiance_server::tick::{Event, Owner};
    let mut owner = Owner::new(20);
    for token in [1, 2, 3] {
        owner.callbacks.enqueue(token);
    }
    let mut events = Vec::new();
    owner.step(&mut |_, event| {
        match event {
            Event::Callback(n) => {
                events.push((false, n));
                if n == 1 {
                    panic!("handler failure control");
                }
            }
            Event::CallbackFailed(n) => events.push((true, n)),
            _ => (),
        }
        Ok(())
    });
    assert_eq!(events, [(false, 1), (true, 1), (false, 2), (false, 3)]);
    assert_eq!(owner.callbacks.pending(), 0);
    owner.callbacks.enqueue(4);
    owner.step(&mut |_, event| {
        if let Event::Callback(n) = event {
            events.push((false, n));
        }
        Ok(())
    });
    assert_eq!(events.last(), Some(&(false, 4)));
    assert_eq!(owner.ticks, 2);
}

#[test]
fn oracle_manifest_binds_production_sources_synthetic_inputs_scripts_and_goldens() {
    let p = directory();
    let manifest: Value =
        serde_json::from_slice(&fs::read(p.join("manifest.json")).unwrap()).unwrap();
    assert_eq!(manifest["Schema"], "rs-tick-owner-fixtures/1");
    assert_eq!(
        manifest["OracleSha"],
        "85ec8623c1cb4c50a5293a970bb340ddee1530ec"
    );
    assert_eq!(manifest["Cases"].as_array().unwrap().len(), 9);
    for case in manifest["Cases"].as_array().unwrap() {
        for (file, hash) in [("Script", "ScriptSha256"), ("Golden", "GoldenSha256")] {
            let bytes = fs::read(p.join(case[file].as_str().unwrap())).unwrap();
            assert_eq!(canonical::sha256(&bytes), case[hash], "{file} hash drift");
        }
    }
    for (collection, root) in [
        ("Inputs", p),
        (
            "Sources",
            Path::new(env!("CARGO_MANIFEST_DIR")).join("../.."),
        ),
    ] {
        for item in manifest[collection].as_array().unwrap() {
            let bytes = fs::read(root.join(item["Path"].as_str().unwrap())).unwrap();
            assert_eq!(
                canonical::sha256(&bytes),
                item["Sha256"],
                "{collection} hash drift"
            );
        }
    }
}

#[test]
fn termination_callback_observes_old_membership_and_retirement_follows_encode() {
    use allegiance_server::{
        data::population,
        tick::{Event, Owner},
        world::Kind,
    };
    let (core, map, options) = boot_inputs();
    let mut owner = Owner::new(20);
    let first = owner.bring_up(population::boot(&core, &map, &options).unwrap());
    let station = owner
        .world(first)
        .unwrap()
        .members(Kind::Station)
        .next()
        .unwrap()
        .0;
    let cookie_counter = owner.next_cookie();
    let mut events = Vec::new();
    let lease = owner.begin_publication();
    let next = owner
        .rotate_with_hook(
            first,
            population::boot(&core, &map, &options).unwrap(),
            &mut |o, event| {
                if let Event::Terminating(key) = event {
                    assert_eq!(key, first);
                    assert_eq!(o.next_cookie(), cookie_counter);
                    assert!(o.resolve(station).is_some());
                    events.push("terminate");
                }
                Ok(())
            },
        )
        .unwrap();
    assert_eq!(next.cookie, first.cookie);
    assert!(owner.resolve(station).is_none());
    owner.step(&mut |_, event| {
        match event {
            Event::Encode => events.push("encode"),
            Event::Disposed(k) => {
                assert_eq!(k, first);
                events.push("dispose");
            }
            _ => (),
        }
        Ok(())
    });
    assert_eq!(events, ["terminate", "encode", "dispose"]);
    owner.release_publication(lease);
    owner.barrier(&mut |_, event| {
        assert!(!matches!(event, Event::Disposed(_)));
        Ok(())
    });
}
