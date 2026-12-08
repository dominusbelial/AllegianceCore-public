//! RS-H47 treasure module rules: the swept-grid completeness reference, the
//! flag gates, the award tree, the motion boundaries and the respawn timer
//! edges. The bit-exact C#/Rust differential lives in
//! tools/rs-treasure-oracle/check.py; these are the in-crate rules.
use allegiance_server::{
    data::{net_random::NetRandom, topology::MapRandom},
    sim::{motion::Vector, treasure::*},
};

struct Rng(NetRandom);
impl MapRandom for Rng {
    fn next(&mut self) -> i32 {
        self.0.next_i32()
    }
    fn next_range(&mut self, min: i32, max: i32) -> i32 {
        NetRandom::next_range(&mut self.0, min, max).unwrap()
    }
    fn next_double(&mut self) -> f64 {
        self.0.next_double()
    }
}
impl TreasureRandom for Rng {
    fn next_max(&mut self, max: i32) -> i32 {
        NetRandom::next_range(&mut self.0, 0, max).unwrap()
    }
}

fn cash(id: i16, x: f32, y: f32, z: f32) -> Treasure {
    Treasure::new(
        TreasureData {
            p0: [x, y, z],
            v0: [0.0; 3],
            lifespan: 300.0,
            time0: 0,
            object_id: id,
            treasure_id: 500,
            cluster_id: 0,
            amount: -1,
            code: CODE_CASH,
            create_now: true,
        },
        0,
        1000.0,
    )
}

fn ship(x: f32, vx: f32) -> ShipScan {
    ShipScan {
        index: 0,
        position: Vector([x, 0.0, 0.0]),
        collision_velocity: Vector([vx, 0.0, 0.0]),
        hull_length: 40.0,
        pilot_type: 10,
        side_id: Some(0),
        dead: false,
        station_docked: false,
        habm_rescue: true,
        flag: None,
    }
}

/// The scalar brute-force reference for the pickup grid: every treasure whose
/// swept relative segment passes within the threshold MUST appear among the
/// grid candidates (completeness), and the candidates must be the sorted,
/// unique original indices.
#[test]
fn grid_candidates_are_complete_and_ordered() {
    let mut rng = Rng(NetRandom::new(47));
    let mut sector = Sector::new(false);
    // 40 treasures: a dense cluster near the origin plus spread fillers.
    for i in 0..16 {
        sector.treasures.push(cash(
            i as i16,
            rng.next_double() as f32 * 200.0 - 100.0,
            rng.next_double() as f32 * 200.0 - 100.0,
            0.0,
        ));
    }
    for i in 16..40 {
        sector
            .treasures
            .push(cash(i as i16, i as f32 * 500.0, 5000.0, 0.0));
    }
    let models: Vec<ModelRef> = (0..sector.treasures.len())
        .map(ModelRef::Treasure)
        .collect();
    let mut ships = [ship(0.0, 100.0)];
    let mut grid = PickupGrid::default();
    let mut out = ScanOut::default();
    let dt = 0.05;
    for round in 0..64 {
        // A fresh sweep origin per round keeps the geometry varied.
        let sx = rng.next_double() as f32 * 400.0 - 200.0;
        ships[0].position = Vector([sx, 0.0, 0.0]);
        scan_pickups(&mut sector, &models, &ships, 1000.0, dt, &mut out);
        // Rebuild the grid the same way the pass did and check Query.
        grid.treasures.clear();
        for t in &sector.treasures {
            grid.treasures.push(GridEntry {
                position: t.position,
                previous_position: t.previous_position,
                code: t.code(),
                treasure_id: t.data.treasure_id,
                index: 0,
            });
        }
        if grid.build() {
            let start = ships[0].position - ships[0].collision_velocity * dt;
            let threshold = PICKUP_RADIUS + 0.5 * ships[0].hull_length;
            if grid.query(start, ships[0].position, threshold) {
                // Sorted, unique.
                let mut sorted = grid.candidates.clone();
                sorted.sort_unstable();
                let unique: Vec<usize> = {
                    let mut u = grid.candidates.clone();
                    u.sort_unstable();
                    u.dedup();
                    u
                };
                assert_eq!(grid.candidates, sorted);
                assert_eq!(grid.candidates, unique);
                // Completeness: brute-force the swept segment for every
                // treasure; any geometric touch inside the threshold must be
                // a candidate.
                for (i, t) in sector.treasures.iter().enumerate() {
                    let end = ships[0].position - t.position;
                    let seg_start =
                        ships[0].position - ships[0].collision_velocity * dt - t.previous_position;
                    let travel = end - seg_start;
                    let length2 = travel.length_squared();
                    let fraction = if length2 == 0.0 {
                        0.0
                    } else {
                        let dot = seg_start.0[0] * travel.0[0]
                            + seg_start.0[1] * travel.0[1]
                            + seg_start.0[2] * travel.0[2];
                        (-dot / length2).clamp(0.0, 1.0)
                    };
                    let closest = seg_start + travel * fraction;
                    if closest.length_squared() <= threshold * threshold {
                        assert!(
                            grid.candidates.contains(&i),
                            "round {round}: treasure {i} touches but is not a candidate"
                        );
                    }
                }
            }
        }
        // Reset the pass queue between rounds.
        sector.pickups.clear();
    }
}

#[test]
fn flag_gates_refuse_second_and_own_side() {
    let cash_t = cash(2, 0.0, 0.0, 0.0);
    // Non-flag: always accepted.
    assert!(hit_gate(
        None,
        Some(0),
        cash_t.code(),
        cash_t.data.treasure_id
    ));
    // Enemy flag, empty hand: accepted.
    assert!(hit_gate(None, Some(0), CODE_FLAG, 1));
    // Own-side flag: refused (FedSrv.CPP:13565).
    assert!(!hit_gate(None, Some(1), CODE_FLAG, 1));
    // Already carrying: refused.
    assert!(!hit_gate(Some(0), Some(0), CODE_FLAG, 1));
    // The artifact sentinel is a carryable value, not a side.
    assert!(hit_gate(None, Some(0), CODE_FLAG, ARTIFACT_SENTINEL_FLAG));
}

#[test]
fn secure_counts_artifact_and_flag_separately() {
    let mut counters = [SideCounters::default(); 2];
    // Wrong station side: refused.
    assert!(secure_flag(Some(1), Some(0), Some(1), &mut counters[0]).is_none());
    // Empty hand: refused.
    assert!(secure_flag(None, Some(0), Some(0), &mut counters[0]).is_none());
    // Real enemy flag.
    assert_eq!(
        secure_flag(Some(1), Some(0), Some(0), &mut counters[0]),
        Some("flag")
    );
    // Neutral artifact sentinel.
    assert_eq!(
        secure_flag(
            Some(ARTIFACT_SENTINEL_FLAG),
            Some(0),
            Some(0),
            &mut counters[0]
        ),
        Some("artifact")
    );
    assert_eq!(counters[0].flags, 1);
    assert_eq!(counters[0].artifacts, 1);
}

#[test]
fn motion_stops_at_the_deceleration_boundary() {
    let v = Vector([10.0, 0.0, 0.0]);
    // speed/Deceleration = 1.0 s: the drift is exactly v*0.5 there.
    let stopped = position_at(Vector::ZERO, v, 1.0);
    assert_eq!(stopped, Vector([5.0, 0.0, 0.0]));
    // Beyond the boundary the position holds.
    assert_eq!(position_at(Vector::ZERO, v, 59.95), stopped);
    // Velocity hits zero at the same instant and stays.
    assert_eq!(velocity_at(v, 1.0), Vector::ZERO);
    assert_eq!(velocity_at(v, 59.95), Vector::ZERO);
    // Zero velocity is the origin, always.
    assert_eq!(
        position_at(Vector([3.0; 3]), Vector::ZERO, 12.0),
        Vector([3.0; 3])
    );
    assert_eq!(velocity_at(Vector::ZERO, 12.0), Vector::ZERO);
}

#[test]
fn award_tree_gates_offers_and_applies_powerups() {
    let mut part = cash(1, 0.0, 0.0, 0.0);
    part.data.code = CODE_PART;
    part.data.treasure_id = 701;
    part.data.amount = 5;
    let mut ship = ShipAward::default();
    assert_eq!(
        apply_award(&mut ship, None, &part),
        Award::Part {
            part_id: 701,
            amount: 5,
            offered: true
        }
    );
    // A second touch is silently not offered (FedSrv.CPP:13604-13607)...
    assert_eq!(
        apply_award(&mut ship, None, &part),
        Award::Part {
            part_id: 701,
            amount: 5,
            offered: false
        }
    );
    // ...but the treasure is destroyed either way (the host's leg).
    // Powerups top every pool (shipIGC.h:1326-1346).
    let mut power = cash(2, 0.0, 0.0, 0.0);
    power.data.code = CODE_POWERUP;
    power.data.treasure_id = 0b11111;
    let mut res = PowerupResources {
        hull_fraction: 0.2,
        shield_fraction: 0.0,
        has_shield: true,
        energy: 10.0,
        max_energy: 120.0,
        fuel: 5.0,
        max_fuel: 1000.0,
        ammo: 3,
        max_ammo: 180,
    };
    assert_eq!(
        apply_award(&mut ship, Some(&mut res), &power),
        Award::Powerup { bits: 0b11111 }
    );
    assert_eq!(res.hull_fraction, 1.0);
    assert_eq!(res.shield_fraction, 1.0);
    assert_eq!(res.energy, 120.0);
    assert_eq!(res.fuel, 1000.0);
    assert_eq!(res.ammo, 180);
    // The shield leg is gated on a mounted shield (Ship.cs:537-540).
    let mut no_shield = res;
    no_shield.has_shield = false;
    no_shield.shield_fraction = 0.0;
    no_shield.apply(POWERUP_SHIELD);
    assert_eq!(no_shield.shield_fraction, 0.0);
    // Flags attribute the ORIGINAL side.
    let mut flag = cash(3, 0.0, 0.0, 0.0);
    flag.data.code = CODE_FLAG;
    flag.data.treasure_id = 1;
    assert_eq!(apply_award(&mut ship, None, &flag), Award::Flag { side: 1 });
    assert_eq!(ship.flag, Some(1));
}

#[test]
fn cash_credit_clamps_like_the_host_wallet() {
    // (int)Math.Clamp((long)money + amount, 0, int.MaxValue) — FedSrv.CPP:13609.
    assert_eq!(credit_wallet(2147483640, 100), i32::MAX);
    assert_eq!(credit_wallet(-5, -1), 0);
    assert_eq!(credit_wallet(10000, -1), 9999);
}

#[test]
fn regenerate_accumulates_fractionally() {
    let mut mission = Mission::new(&[true, false]);
    let entries = [(500u16, CODE_CASH, 1u8)];
    let tables = Tables {
        sets: &[(1, entries.as_slice())],
        launchers: &[],
        packs: &[],
    };
    let mut rng = Rng(NetRandom::new(9));
    // The neutral rate is 0.5/60 per second: 60 s accrue half a treasure.
    mission.regenerate(1000.0, 60.0, &mut rng, &tables);
    assert!(mission.all.is_empty());
    assert!((mission.sectors[1].pending - 0.5).abs() < 1e-3);
    mission.regenerate(1060.0, 60.0, &mut rng, &tables);
    assert_eq!(mission.all.len(), 1);
    assert!(mission.sectors[1].pending < 1e-3);
    // The home sector runs at its own slower rate; the third call accrues
    // 300 s on both: home 0.4+1.0 -> one, neutral 0+2.5 -> two more.
    mission.regenerate(1120.0, 300.0, &mut rng, &tables);
    assert_eq!(mission.sectors[0].treasures.len(), 1);
    assert_eq!(mission.sectors[1].treasures.len(), 3);
}

#[test]
fn drop_amount_rule_refuses_empty_consumables() {
    assert_eq!(DropAmount::Magazine(0).resolve(), None); // FedSrv.CPP:4385-4387
    assert_eq!(DropAmount::Pack(3).resolve(), Some(3));
    assert_eq!(DropAmount::Other.resolve(), Some(0));
    // The native-order contact dispatch gates (Sector.TickOrder.cs:228-235).
    assert!(native_contact_pick(&[], 0, 10, true, CODE_CASH));
    assert!(!native_contact_pick(&[0], 0, 10, true, CODE_CASH)); // picked dedupe
    assert!(!native_contact_pick(&[], 0, 9, true, CODE_CASH)); // NPC pilot
    assert!(!native_contact_pick(&[], 0, 10, false, CODE_CASH)); // no HabmRescue
    assert!(!native_contact_pick(&[], 0, 10, true, CODE_DEVELOPMENT)); // unpickable code
}

#[test]
fn validate_rejects_out_of_range_rates() {
    let mut p = Params::default();
    assert!(validate_params(&p));
    p.neutral_sector_rate = 1.0 / 60.0 + 1e-7;
    assert!(!validate_params(&p)); // igc.h:1384-1390
    p.neutral_sector_rate = -0.1;
    assert!(!validate_params(&p));
}
