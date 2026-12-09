#![forbid(unsafe_code)]
use allegiance_server::session::flight::{PoseReceipt, TrapLimiter};
#[test]
fn cookie_reposition_rebases_travel_without_reopening_replay() {
    let mut p = PoseReceipt {
        cookie: 255,
        has_anchor: true,
        has_client_time: true,
        last_client_time: 7,
        ..PoseReceipt::default()
    };
    assert_eq!(p.next_cookie(true), 0);
    assert!(!p.has_anchor);
    assert!(p.has_client_time);
    assert_eq!(p.last_client_time, 7);
}
#[test]
fn trap_flood_window_preserves_soft_refusal() {
    let mut t = TrapLimiter::default();
    for _ in 0..8 {
        assert!(t.acquire(10));
    }
    for _ in 0..20 {
        assert!(!t.acquire(11));
    }
    assert_eq!(t.take_suppressed(), 20);
    assert_eq!(t.take_suppressed(), 0);
    assert!(t.acquire(1010));
}

// Independent C# dispatch goldens, reached through the actual wire decoder.
#[path = "../../tools/rs-flight-oracle/chain.rs"]
mod chain;
#[path = "../../tools/rs-dock-oracle/driver.rs"]
mod driver;
#[path = "../../tools/rs-jobs-econ-oracle/econ.rs"]
mod econ;
#[path = "../../tools/rs-flight-oracle/flight.rs"]
mod flight;
#[path = "../../tools/rs-orders-oracle/orders.rs"]
#[allow(dead_code)] // Read-only owner adapter also exposes its standalone proof.
mod orders;
#[path = "../../tools/rs-orders-oracle/pure.rs"]
#[allow(dead_code)] // Read-only owner adapter also exposes its standalone proof.
mod pure;
#[path = "../../tools/rs-transit-oracle/transit.rs"]
#[allow(dead_code)] // Read-only owner adapter also exposes its standalone proof.
mod transit;

fn canonical(raw: &str) -> String {
    use std::collections::BTreeMap;
    let mut ticks: BTreeMap<usize, (Vec<&str>, Vec<&str>)> = BTreeMap::new();
    for line in raw.lines() {
        let mut columns = line.split('|');
        let tick = columns.next().unwrap().parse().unwrap();
        let kind = columns.next().unwrap();
        if !matches!(
            kind,
            "receipt"
                | "packet"
                | "rng"
                | "state"
                | "authority"
                | "orders"
                | "part"
                | "cargo"
                | "draw"
                | "single"
                | "trap"
                | "input"
                | "route"
                | "offer"
                | "npc"
                | "owner"
                | "relay"
                | "routing-result"
                | "treasure"
                | "pod-expire"
        ) {
            continue;
        }
        let group = ticks.entry(tick).or_default();
        if kind == "receipt" {
            group.0.push(line);
        } else {
            group.1.push(line);
        }
    }
    let mut out = String::new();
    for (receipts, rest) in ticks.values() {
        for line in receipts.iter().chain(rest) {
            out.push_str(line);
            out.push('\n');
        }
    }
    out
}
#[test]
fn independent_csharp_flight_tapes_match_raw_state_and_packet_bytes() {
    use sha2::{Digest, Sha256};
    macro_rules! tape {
        ($name:literal) => {
            (
                $name,
                include_str!(concat!(
                    "../../tools/rs-flight-oracle/fixtures/",
                    $name,
                    ".script.json"
                )),
                include_str!(concat!(
                    "../../tools/rs-flight-oracle/fixtures/",
                    $name,
                    ".sha256"
                )),
            )
        };
    }
    for (name, json, expected) in [
        tape!("poses"),
        tape!("scripted-echoes"),
        tape!("board-promote"),
        tape!("reloads"),
        tape!("orders"),
        tape!("treasure-ack"),
        tape!("npc-orders"),
        tape!("wing-authority-budget"),
        tape!("turrets"),
        tape!("production-routes"),
    ] {
        let root = serde_json::from_str(json).unwrap();
        let actual = canonical(&flight::run(&root));
        assert_eq!(
            flight::to_hex(Sha256::digest(actual.as_bytes()).as_ref()),
            expected.trim(),
            "C# golden drift: {name}"
        );
        if name == "production-routes" {
            for outcome in [
                "ack",
                "refuse",
                "noack",
                "swapped",
                "dropped",
                "badreq",
                "noop",
                "not-started",
                "not-flying",
                "boarded",
                "refused",
                "no-ship",
            ] {
                assert!(
                    actual.contains(&format!("routing-result|900|{outcome}"))
                        || actual.contains(&format!("routing-result|77|{outcome}")),
                    "missing outcome {outcome}"
                );
            }
        }
    }
}
#[test]
fn decoded_missile_uses_the_authorized_ship_and_reaches_the_h42_owner() {
    use allegiance_server::{
        data::core_parts::Equipment,
        session::flight::Outcome,
        wire::messages_070_112::{FireMissile, FireMissileBody},
    };
    let root: serde_json::Value = serde_json::from_str(include_str!(
        "../../tools/rs-flight-oracle/fixtures/reloads.script.json"
    ))
    .unwrap();
    let mut dock = driver::Driver::new(&root);
    let mut transit = transit::DriverTransit::new(&root, &mut dock);
    let mut session = flight::setup(&root, &dock);
    session.now = 1000.0;
    // H42 owns the subtype metadata; H56 consumes the shared mounted slot.
    let part = &mut dock.world.ship_mut(900).unwrap().equipment.parts[0];
    part.equipment = Equipment::Magazine;
    part.amount = 1;
    let mut resources = flight::Resources::default();
    let mut host = flight::Host {
        production: &mut resources.production,
        treasures: resources.treasures.clone(),
        social: &mut resources.social,
        dock: &mut dock.host,
        random: &mut dock.random,
        next_object: &mut resources.next_object,
        trace: dock.trace.clone(),
        peers: vec![(900, 900), (901, 901)],
        offers: resources.offers.clone(),
        pickup: resources.pickup.clone(),
    };
    let u = FireMissile {
        body: FireMissileBody {
            lock: 0.75,
            time_fired: 999,
            missile_type_id: 777,
            launcher_id: 901,
            cluster_id: 55,
            target_type: 0,
            target_id: 901,
            b_dud: true,
            entries: None,
        },
    };
    let mut bytes = [0u8; 32];
    u.encode(&mut bytes).unwrap();
    assert_eq!(
        session.message(
            900,
            &bytes,
            &mut dock.world,
            &mut transit.transit,
            &mut host
        ),
        Outcome::Refused
    );
    assert!(
        dock.trace
            .borrow()
            .out
            .contains("|owner|900|900|900|missile:3f400000")
    );
    let calls = dock.trace.borrow().out.matches("|owner|").count();
    dock.world.ship_mut(900).unwrap().equipment.parts[0].amount = 0;
    assert_eq!(
        session.message(
            900,
            &bytes,
            &mut dock.world,
            &mut transit.transit,
            &mut host
        ),
        Outcome::Refused
    );
    assert_eq!(dock.trace.borrow().out.matches("|owner|").count(), calls);
    assert!(
        dock.trace
            .borrow()
            .out
            .contains("pmagazine->GetAmount() > 0")
    );
}
