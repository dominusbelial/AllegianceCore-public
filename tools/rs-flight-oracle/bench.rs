use crate::{driver, flight, transit};
use allegiance_server::{
    sim::motion::Vector,
    wire::{
        compact::{ControlAxis, OrientationQ, Percent, TurnRate, Velocity},
        frame,
        messages_001_035::ShipUpdate,
    },
};
use serde_json::Value;
use std::{hint::black_box, io::Write, time::Instant};
pub fn run(root: &Value, ships: usize, rounds: usize, control: bool) {
    let mut dock = driver::Driver::new(root);
    let mut transit = transit::DriverTransit::new(root, &mut dock);
    let mut session = flight::setup(root, &dock);
    dock.trace.borrow_mut().enabled = false;
    let n = ships.min(session.actors.len());
    for s in &mut dock.world.ships {
        s.position = Vector([1000.0, 0.0, 0.0]);
    }
    let mut packets = Vec::with_capacity(rounds + 100);
    for round in 0..rounds + 100 {
        let time = 1_000_000 + round as u32 * 50;
        let msg = ShipUpdate {
            time,
            cookie: 0,
            payload_time: time,
            position: [1000.0, 0.0, 0.0],
            orientation: OrientationQ::from_raw([0; 8]),
            state_m: 0,
            yaw: ControlAxis::from_axis(0.0),
            pitch: ControlAxis::from_axis(0.0),
            roll: ControlAxis::from_axis(0.0),
            throttle: ControlAxis::from_axis(-1.0),
            velocity: Velocity::from_raw([0; 5]),
            yaw_rate: TurnRate::from_raw(0),
            pitch_rate: TurnRate::from_raw(0),
            roll_rate: TurnRate::from_raw(0),
            power: Percent::from_raw(0),
        };
        let mut bytes = [0u8; 48];
        msg.encode(&mut bytes).unwrap();
        let mut packet = [0u8; 52];
        frame::pack_into(&[&bytes], &mut packet).unwrap();
        packets.push(packet);
    }
    let mut next_object = 1500;
    let mut social = flight::new_social();
    let mut production = None;
    let mut host = flight::Host {
        production: &mut production,
        treasures: Default::default(),
        social: &mut social,
        dock: &mut dock.host,
        random: &mut dock.random,
        next_object: &mut next_object,
        trace: dock.trace.clone(),
        peers: session
            .actors
            .iter()
            .filter_map(|a| a.peer.map(|p| (a.ship, p)))
            .collect(),
        offers: std::rc::Rc::default(),
        pickup: std::rc::Rc::default(),
    };
    let mut tick = |r: usize| {
        session.now = (1_000_000 + r as u32 * 50) as f64 / 1000.0;
        dock.world.mission_time = session.now;
        for i in 0..n {
            session.packet(
                900 + i as u32,
                black_box(&packets[r]),
                &mut dock.world,
                &mut transit.transit,
                &mut host,
            );
        }
    };
    for r in 0..100 {
        tick(r);
    }
    let mut err = std::io::stderr();
    err.write_all(b"RS_H56_FLIGHT_BEGIN\n").unwrap();
    let begin = Instant::now();
    for r in 100..rounds + 100 {
        tick(r);
        if control {
            black_box(vec![0u8; 4096]);
        }
    }
    let ns = begin.elapsed().as_nanos();
    err.write_all(b"RS_H56_FLIGHT_END\n").unwrap();
    let accepted: u64 = session.actors.iter().take(n).map(|a| a.pose.accepted).sum();
    let corrected: u64 = session.actors.iter().take(n).map(|a| a.pose.rejected).sum();
    assert_eq!(accepted, (rounds as u64 + 100) * n as u64);
    assert_eq!(corrected, 0);
    let mut state = String::new();
    for a in session.actors.iter().take(n) {
        use std::fmt::Write;
        write!(
            state,
            "{}:{}:{};",
            a.wire_id, a.pose.last_client_time, a.pose.accepted
        )
        .unwrap();
    }
    println!(
        "{}",
        serde_json::json!({"language":"Rust","ships":n,"commands":rounds*n,"nsPerCommand":ns as f64/(rounds*n)as f64,"state":state})
    );
}

/// Warmed request traffic compared with the unchanged H49 allocation baseline.
/// The external glibc meter brackets only dispatch, not fixture construction.
pub fn production(root: &Value, mode: &str, rounds: usize, control: bool) {
    use allegiance_server::{session::flight::ProductionRequest, wire::messages_001_035 as a};
    let mut dock = driver::Driver::new(root);
    let mut transit = transit::DriverTransit::new(root, &mut dock);
    let mut session = flight::setup(root, &dock);
    let mut resources = flight::Resources {
        production: Some(flight::production::State::new(root, &dock)),
        social: flight::social_with_budget(i32::MAX),
        ..Default::default()
    };
    let msg = if mode == "swap" {
        vec![10, 0, 34, 0, 133, 3, 1, 0, 0, 0]
    } else {
        let p = a::ExpandedPartData {
            part_id: 101,
            amount: 1,
            mount_id: 0,
            fraction_mounted: 240,
        };
        let buy = a::BuyLoadoutRequest::from_parts(509, &[p], false, false);
        let mut b = vec![0; 17];
        buy.encode(&mut b).unwrap();
        b
    };
    if mode == "swap" {
        dock.world.ship_mut(900).unwrap().station = None;
    }
    resources.production.as_mut().unwrap().refresh(&dock.world);
    dock.trace.borrow_mut().enabled = false;
    let mut host = flight::Host {
        production: &mut resources.production,
        treasures: resources.treasures.clone(),
        social: &mut resources.social,
        dock: &mut dock.host,
        random: &mut dock.random,
        next_object: &mut resources.next_object,
        trace: dock.trace.clone(),
        peers: session
            .actors
            .iter()
            .filter_map(|a| a.peer.map(|p| (a.ship, p)))
            .collect(),
        offers: resources.offers.clone(),
        pickup: resources.pickup.clone(),
    };
    let direct = mode == "direct-buy";
    let mut tick = |i: usize| {
        session.now = 1000.0 + i as f64;
        session.now_ms = (session.now * 1000.0) as i64;
        if direct {
            let owner =
                <flight::Host<'_> as allegiance_server::session::flight::Site>::route_to_production(
                    &mut host,
                    900,
                    900,
                    ProductionRequest::Buy(a::BuyLoadoutRequest::decode(&msg).unwrap()),
                );
            assert_eq!(
                owner.buy_loadout(0, 509, false, &[(101, 1, 0)]),
                allegiance_server::rules::production::BuyOutcome::Ack
            );
        } else {
            assert_eq!(
                session.message(
                    900,
                    black_box(&msg),
                    &mut dock.world,
                    &mut transit.transit,
                    &mut host,
                ),
                allegiance_server::session::flight::Outcome::RoutedToProduction
            );
        }
    };
    for i in 0..100 {
        tick(i);
    }
    let mut err = std::io::stderr();
    err.write_all(b"RS_H56_FLIGHT_BEGIN\n").unwrap();
    for i in 100..rounds + 100 {
        tick(i);
        if control {
            black_box(vec![0u8; 4096]);
        }
    }
    err.write_all(b"RS_H56_FLIGHT_END\n").unwrap();
    println!("production allocation workload: {mode}, {rounds} commands, control={control}");
}
