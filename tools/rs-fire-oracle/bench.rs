//! Benchmark plumbing only; original library fire cycle, collision and damage.
use allegiance_server::{
    collision::broadphase::{Collider, Kind},
    data::{
        core_parts::{Hull, Part, PartTail},
        net_random::NetRandom,
        records,
    },
    sim::{equipment, fire::*, motion::Vector},
};
use serde_json::Value;
use sha2::{Digest, Sha256};
use std::io::Write;
fn hex(v: &Value) -> Vec<u8> {
    let s = v.as_str().unwrap();
    (0..s.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
        .collect()
}
struct Sink<'a> {
    fire: &'a mut FireSystem,
    launcher: u64,
    next: &'a mut u64,
}
impl ShotSink for Sink<'_> {
    fn spawn(&mut self, s: Shot) {
        self.fire
            .insert(Projectile::from_shot(*self.next, Some(self.launcher), s));
        *self.next += 1;
    }
}
struct Targets {
    health: Vec<Health>,
    shield: Vec<f32>,
    count: usize,
    matrix: [[f32; 20]; 20],
}
struct Noop;
impl DamageSite for Noop {
    fn dealer(&self, _: u64) -> Option<Dealer> {
        None
    }
}
impl CombatSite for Targets {
    fn dealer(&self, id: u64) -> Option<Dealer> {
        Some(Dealer {
            id,
            mission: 1,
            side: Some(if id < self.count as u64 { 0 } else { 1 }),
            kind: DealerKind::Ship,
            player: false,
            experience: 1.0,
        })
    }
    fn live(&self, _id: u64) -> bool {
        true
    }
    fn receive(&mut self, id: u64, hit: Hit) -> DamageResult {
        let i = id as usize - self.count;
        self.health[i].receive(
            &mut self.shield[i],
            Victim {
                id,
                mission: 1,
                side: Some(1),
            },
            hit,
            DamageRules {
                matrix: Some(&self.matrix),
                shield_down: 0.1,
                friendly_fire: false,
                clock: Some(DamageClock::new(1000.0)),
            },
            &mut Noop,
        )
    }
    fn explosion(&mut self, _: Explosion) {}
}
pub fn run(script: &Value, count: usize, iterations: usize, positive: bool) {
    let raw = hex(&script["constants"]);
    let read = |offset: usize| f32::from_le_bytes(raw[offset..offset + 4].try_into().unwrap());
    let hull = Hull::decode(&hex(&script["ships"][0]["hull"])).unwrap();
    let weapon = Part::decode(&hex(&script["ships"][0]["parts"][0]["part"])).unwrap();
    let shield = Part::decode(&hex(&script["ships"][1]["parts"][0]["part"])).unwrap();
    let PartTail::Shield(st) = shield.type_ else {
        panic!("shield")
    };
    let pt = records::Projectile::decode(&hex(&script["projectiles"][0])).unwrap();
    let mut ships: Vec<_> = (0..count)
        .map(|_| {
            let mut s = equipment::Ship::new(hull.clone(), equipment::Env::identity(0.5), 1000.0);
            s.state_m = 32768;
            s.mount_part(&weapon, 1, 0, 240);
            s
        })
        .collect();
    let mut targets = Targets {
        health: (0..count)
            .map(|_| Health {
                fraction: 1.0,
                max_hp: hull.hit_points.value(),
                defense: hull.defense_type,
                shield: Some(Shield {
                    max_strength: st.max_strength.value(),
                    defense: st.defense_type,
                }),
                threat_to_station: false,
                track: DamageTrack::new(1000.0, count),
            })
            .collect(),
        shield: vec![0.2; count],
        count,
        matrix: std::array::from_fn(|i| std::array::from_fn(|j| read(160 + (i * 20 + j) * 4))),
    };
    let mut fire = FireSystem::new(count * 2, count * 4);
    let mut colliders = Vec::with_capacity(count * 4);
    for i in 0..count {
        for (id, z) in [(i, 0.0), (count + i, -20.0)] {
            let mut c = Collider::new(
                id as u64,
                Kind::Ship,
                Vector([0.0, i as f32 * 20.0, z]),
                Vector::ZERO,
                None,
                5.0,
                false,
            );
            c.ordinal = colliders.len();
            c.set_step(0.0, 0.05);
            colliders.push(c);
        }
    }
    let mut rng = NetRandom::new(410041);
    let mut next = 10000;
    let mut now = 1000.0;
    let mut step = || {
        now += 0.25;
        for (i, s) in ships.iter_mut().enumerate() {
            s.energy = 120.0;
            s.ammo = 180;
            targets.health[i].fraction = 1.0;
            targets.shield[i] = 0.2;
            let m = Mount {
                mount: 0,
                projectile: (&pt).into(),
                dispersion: 0.0,
                muzzle: Vector::ZERO,
                carrier_position: Vector([0.0, i as f32 * 20.0, 0.0]),
                gunner: None,
                gunner_firing: false,
                target: None,
                speed_ammo: 1.0,
                lifespan_energy: 1.0,
            };
            update_weapon(
                s,
                0,
                m,
                now,
                &mut rng,
                &mut Sink {
                    fire: &mut fire,
                    launcher: i as u64,
                    next: &mut next,
                },
            );
        }
        colliders.truncate(count * 2);
        fire.append_colliders(&mut colliders, 0.05);
        fire.detect_and_resolve(&colliders, &[], 0.05, now, &mut targets)
            .unwrap();
    };
    for _ in 0..100 {
        step();
    }
    let _ = std::io::stderr().write_all(b"RS_H41_FIRE_BEGIN\n");
    let start = std::time::Instant::now();
    for _ in 0..iterations {
        step();
    }
    if positive {
        std::hint::black_box(vec![9u8; 4096]);
    }
    let elapsed = start.elapsed();
    let _ = std::io::stderr().write_all(b"RS_H41_FIRE_END\n");
    let mut hash = Sha256::new();
    for (i, s) in ships.iter().enumerate() {
        hash.update(s.energy.to_bits().to_le_bytes());
        hash.update(s.ammo.to_le_bytes());
        hash.update(targets.health[i].fraction.to_bits().to_le_bytes());
        hash.update(targets.shield[i].to_bits().to_le_bytes());
        let w = s.parts[0].weapon.unwrap();
        hash.update(w.next_fire.to_bits().to_le_bytes());
        hash.update([
            u8::from(w.active),
            u8::from(w.firing_shot),
            u8::from(w.firing_burst),
        ]);
        for b in targets.health[i].track.buckets() {
            hash.update(b.dealer.to_le_bytes());
            hash.update(b.total.to_bits().to_le_bytes());
            for value in b.slots {
                hash.update(value.to_bits().to_le_bytes());
            }
        }
    }
    let state: String = hash.finalize().iter().map(|b| format!("{b:02x}")).collect();
    println!(
        "{}",
        serde_json::json!({"ships":count*2,"roundsPerStep":count*2,"iterations":iterations,"nsPerStep":elapsed.as_secs_f64()*1e9/iterations as f64,"stateSha256":state,"remainingModels":count*2+fire.projectiles().count()})
    );
}
