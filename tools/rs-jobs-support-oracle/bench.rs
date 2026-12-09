//! RS-H46B support-job tick benchmark: many support drones, steady state.
//! Rust arm of the paired C#/Rust performance note (brief item 5) — the same
//! per-tick workload the C# bench drives through the production methods:
//! a wingman travel scan, a nanite repair plot and a resupply trigger ask.
#![forbid(unsafe_code)]
use allegiance_server::sim::{
    jobs_support::{
        Goto, GotoKind, Support,
        repair::{self, Input, Target, Weapon},
        resupply::{self, CarrierFact, Facts, StationFact},
        wingman::{self, Kind, Own, Seen},
    },
    motion::{Controls, Orientation, Vector},
    orders::{
        native::Mover,
        slots::{Reference, Slots, Type},
    },
    transit::Warp,
};
use serde_json::{Value, json};
use std::hint::black_box;
use std::time::Instant;

fn mover() -> Mover {
    Mover {
        position: Vector::ZERO,
        velocity: Vector::ZERO,
        orientation: Orientation::default(),
        radius: 5.0,
        turn: allegiance_server::sim::dock::approach::Turn {
            mass: 2.5,
            max_speed: 120.0,
            max_yaw: 4.666,
            max_pitch: 4.666,
            torque_yaw: 5000.0,
            torque_pitch: 5000.0,
            rate_yaw: 0.7712,
            rate_pitch: -0.4921,
            thrust: 0.0,
        },
        max_roll: 2.0,
        torque_roll: 0.0,
        rate_roll: 0.0,
        experimental: false,
    }
}

pub fn run(root: &Value, n: usize, ticks: usize) -> String {
    let _ = root;
    let warps: Vec<Warp> = Vec::new();
    let enemy = Seen {
        handle: 901,
        kind: Kind::Ship,
        present: true,
        side: Some(1),
        side_known: false,
        flag: true,
        signature: 1.0,
        signature_scale: 1.0,
        radius: 5.0,
        position: Vector([300.0, 0.0, 0.0]),
        sector: Some(0),
        dead: false,
        docked: false,
        damageable: true,
    };
    let enemy_ref = Reference {
        handle: 901,
        kind: Type::Ship,
        wire_id: 901,
    };
    let own = Own {
        sector: Some(0),
        side: Some(0),
        position: Vector::ZERO,
        radius: 5.0,
        scanner: 10_000.0,
    };
    let weapon = Weapon {
        power: -20.0,
        speed: 300.0,
        lifespan: 3.0,
        ammo: false,
        speed_ammo: 1.0,
        absolute: false,
    };
    let target = Target {
        station: false,
        dead: false,
        docked: false,
        sector: Some(0),
        friendly: true,
        live: true,
        present: true,
        position: Vector([0.0, 0.0, -100.0]),
        velocity: Vector::ZERO,
        radius: 5.0,
        fraction: 0.5,
    };
    let stations: Vec<StationFact> = vec![StationFact {
        reference: Reference {
            handle: 100,
            kind: Type::Station,
            wire_id: 100,
        },
        friendly: true,
        reload: true,
        position: Vector([100.0, 0.0, 0.0]),
    }];
    let carriers: Vec<CarrierFact> = Vec::new();
    let nw = n / 2;
    let nr = n / 4;
    let ns = n - nw - nr;
    let mut wingmen: Vec<(Support, Slots, i32)> = (0..nw)
        .map(|i| {
            let mut s = Support::default();
            let mut slots = Slots::default();
            slots.npc = true;
            slots.pilot = wingman::PILOT_WINGMAN;
            slots.last_update = 1000.0;
            wingman::set_attack_order(&mut s, &mut slots, enemy_ref, &mut ());
            s.goto = Some(Goto {
                kind: GotoKind::Waypoint,
                cluster: 0,
                position: Vector::ZERO,
            });
            (s, slots, 0x22 | (i as i32 & 0x18))
        })
        .collect();
    let mut repairers: Vec<(Support, Slots)> = (0..nr)
        .map(|i| {
            let mut s = Support::default();
            let mut slots = Slots::default();
            slots.npc = true;
            slots.pilot = wingman::PILOT_WINGMAN;
            slots.last_update = 1000.0;
            repair::set_order(
                &mut s,
                &mut slots,
                Some(repair::Order::Ship(Reference {
                    handle: 902 + i as u64,
                    kind: Type::Ship,
                    wire_id: (902 + i) as i16,
                })),
                &mut (),
            );
            (s, slots)
        })
        .collect();
    let mut resuppliers: Vec<(Support, Slots)> = (0..ns)
        .map(|i| {
            let s = Support::default();
            let mut slots = Slots::default();
            slots.npc = true;
            slots.pilot = wingman::PILOT_WINGMAN;
            slots.last_update = 1000.0;
            slots.fraction = 1.0 - i as f32 * 0.0;
            (s, slots)
        })
        .collect();
    // Warmup.
    let mut now = 1000.0;
    for _ in 0..100 {
        step(
            &mut wingmen,
            &mut repairers,
            &mut resuppliers,
            now,
            &own,
            &enemy,
            &enemy_ref,
            &warps,
            &weapon,
            &target,
            &stations,
            &carriers,
            &mover(),
        );
        now += 0.05;
    }
    // Bracket the measured loop for the external glibc allocation meter.
    eprintln!("RS_H45_ORDERS_BEGIN");
    let start = Instant::now();
    for _ in 0..ticks {
        step(
            &mut wingmen,
            &mut repairers,
            &mut resuppliers,
            now,
            &own,
            &enemy,
            &enemy_ref,
            &warps,
            &weapon,
            &target,
            &stations,
            &carriers,
            &mover(),
        );
        now += 0.05;
    }
    let elapsed = start.elapsed();
    eprintln!("RS_H45_ORDERS_END");
    black_box((&wingmen, &repairers, &resuppliers));
    let ns_per_tick = elapsed.as_nanos() as f64 / ticks as f64;
    json!({
        "rust": {
            "ships": n, "ticks": ticks,
            "nsPerTick": ns_per_tick,
            "nsPerDroneTick": ns_per_tick / n as f64,
        }
    })
    .to_string()
}

#[allow(clippy::too_many_arguments)]
fn step(
    wingmen: &mut [(Support, Slots, i32)],
    repairers: &mut [(Support, Slots)],
    resuppliers: &mut [(Support, Slots)],
    now: f64,
    own: &Own,
    enemy: &Seen,
    enemy_ref: &Reference,
    warps: &[Warp],
    weapon: &Weapon,
    target: &Target,
    stations: &[StationFact],
    carriers: &[CarrierFact],
    mover: &Mover,
) {
    for (s, slots, behaviour) in wingmen.iter_mut() {
        slots.check_cooldown = 0;
        let mut behaviour = *behaviour;
        black_box(wingman::travel_tick(
            s,
            slots,
            &mut behaviour,
            &mut (),
            own,
            Some(enemy),
            Some(*enemy_ref),
            false,
            warps,
            None,
            now,
        ));
    }
    for (s, slots) in repairers.iter_mut() {
        let input = Input {
            controls: Controls {
                axes: [0.0; 3],
                throttle: -1.0,
            },
            state: 0,
            dt: 0.05,
            dodged: false,
            mine_launcher: false,
            mine_threat: false,
            dead: false,
            own_docked: false,
            parent: false,
        };
        black_box(repair::plot_repair(
            s,
            slots,
            &mut (),
            mover,
            Some(0),
            0x22,
            Some(*weapon),
            Some(*target),
            input,
        ));
    }
    for (s, slots) in resuppliers.iter_mut() {
        slots.getting_ammo = false;
        let facts = Facts {
            gate: true,
            npc: true,
            pilot: wingman::PILOT_WINGMAN,
            dead: false,
            docked: false,
            parent: false,
            land_on_carrier: false,
            own: 957,
            position: Vector([4000.0, 0.0, 0.0]),
            stations,
            carriers,
            fallback: None,
        };
        black_box(resupply::try_start(s, slots, facts, &mut ()));
    }
}
