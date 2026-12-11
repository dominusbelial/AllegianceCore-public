//! RS-H42B input/snapshot plumbing; no simulation arithmetic.
use allegiance_server::{
    data::core_parts::Equipment,
    server::live::LiveWorld,
    sim::equipment::{self, PartState},
};
use serde_json::{Value, json};
use std::sync::Arc;
fn equipment(n: i64) -> Equipment {
    match n {
        0 => Equipment::ChaffLauncher,
        1 => Equipment::Weapon,
        2 => Equipment::Magazine,
        3 => Equipment::Dispenser,
        4 => Equipment::Shield,
        5 => Equipment::Cloak,
        6 => Equipment::Pack,
        7 => Equipment::Afterburner,
        _ => panic!("equipment"),
    }
}
pub fn mount(world: &mut LiveWorld, ship: i16, rows: &Value) {
    let core = Arc::clone(&world.state.core);
    for p in rows.as_array().into_iter().flatten() {
        let id = p["part"].as_i64().unwrap() as i16;
        let eq = &mut world.state.ship_mut(ship).unwrap().equipment;
        let amount = p["amount"].as_i64().unwrap() as i32;
        let mount = p["mount"].as_i64().unwrap_or(0) as u8;
        let fraction = p["fraction"].as_i64().unwrap_or(240) as i32;
        if let Some(part) = core.base.parts.get(id) {
            eq.mount_part(part, amount, mount, fraction);
        } else {
            eq.mount_launcher(&core, id, amount, mount, fraction);
        }
    }
}
pub fn step(world: &mut LiveWorld, tick: &Value) -> Value {
    let core = Arc::clone(&world.state.core);
    json!(
        tick["inventory"]
            .as_array()
            .into_iter()
            .flatten()
            .map(|r| {
                let eq = &mut world
                    .state
                    .ship_mut(r["ship"].as_i64().unwrap() as i16)
                    .unwrap()
                    .equipment;
                match r["op"].as_str().unwrap() {
                    "mount" => {
                        let id = r["part"].as_i64().unwrap() as i16;
                        let amount = r["amount"].as_i64().unwrap() as i32;
                        let mount = r["mount"].as_i64().unwrap() as u8;
                        let fraction = r["fraction"].as_i64().unwrap_or(240) as i32;
                        if let Some(part) = core.base.parts.get(id) {
                            eq.mount_part(part, amount, mount, fraction)
                        } else {
                            eq.mount_launcher(&core, id, amount, mount, fraction)
                        }
                    }
                    "reload" => eq.apply_reload_entry(
                        r["mount"].as_i64().unwrap() as i8,
                        r["amount"].as_i64().unwrap() as i16,
                    ),
                    "auto" => {
                        eq.auto_reload_launcher(equipment(r["et"].as_i64().unwrap()))
                            == equipment::ReloadOutcome::Reloaded
                    }
                    "swap" => eq.try_swap_part(
                        equipment(r["et"].as_i64().unwrap()),
                        r["mount"].as_i64().unwrap() as u8,
                        r["to"].as_i64().unwrap() as u8,
                    ),
                    op => panic!("inventory op {op}"),
                }
            })
            .collect::<Vec<_>>()
    )
}
pub fn snapshot(world: &LiveWorld) -> Value {
    let part = |p: &PartState| json!({"part":p.part_id,"amount":p.amount,"mount":p.mount_id,"et":p.equipment as i32,"fraction":p.mounted_fraction.to_bits(),"loaded":format!("{:016x}",p.time_loaded.to_bits())});
    json!(world.state.actors.iter().filter_map(|a|{let eq=&world.state.ships.ship(a.identity)?.equipment;Some(json!({"id":a.wire_id,"lock":eq.missile_lock.to_bits(),"parts":eq.parts.iter().map(&part).collect::<Vec<_>>(),"cargo":eq.cargo.iter().map(|p|p.as_ref().map(&part)).collect::<Vec<_>>()}))}).collect::<Vec<_>>())
}

pub fn armament_step(world: &mut LiveWorld, tick: &Value, results: &mut Value) {
    for r in tick["armament"].as_array().into_iter().flatten() {
        let ship = r["ship"].as_i64().unwrap() as i16;
        match r["op"].as_str().unwrap() {
            "target" => assert!(world.set_launcher_target(
                ship,
                r["type"].as_u64().unwrap_or(0) as u8,
                r["target"].as_i64().map(|n| n as i16)
            )),
            "missile" => results
                .as_array_mut()
                .unwrap()
                .push(json!(world.fire_missile(
                    ship,
                    r["now"].as_f64().unwrap(),
                    r["client"].as_bool().unwrap_or(false),
                    r["lock"].as_f64().map(|n| n as f32)
                ))),
            "dispenser" => results
                .as_array_mut()
                .unwrap()
                .push(json!(world.fire_dispenser(
                    ship,
                    equipment(r["et"].as_i64().unwrap()),
                    r["now"].as_f64().unwrap()
                ))),
            op => panic!("armament op {op}"),
        }
    }
}
pub fn bodies(world: &LiveWorld, row: &mut Value) {
    use allegiance_server::sim::expendable::Body;
    let bits = |v: allegiance_server::sim::motion::Vector| v.0.map(f32::to_bits);
    let wire = |id: u64| {
        world
            .state
            .wire_for_identity(id)
            .or_else(|| world.state.armament_wire(id))
            .or_else(|| {
                world
                    .state
                    .static_views()
                    .find(|m| m.identity == id)
                    .map(|m| m.wire_id)
            })
    };
    let models = || {
        world.stages.sectors.iter().flat_map(|s| {
            world
                .state
                .armament
                .iter()
                .filter(move |m| m.sector == s.id && m.value.live())
        })
    };
    row["missiles"]=json!(models().filter_map(|m|if let Body::Missile(v)=m.value {Some(json!({"id":m.wire,"type":v.kind.base.id,"sector":m.sector,"launcher":m.launcher.and_then(wire),"target":v.target.and_then(wire),
        "position":bits(v.position),"velocity":bits(v.velocity),"forward":bits(v.forward()),"lock":v.lock_fraction.to_bits(),"dud":v.dud,"fraction":v.fraction.to_bits(),"clock":format!("{:016x}",v.last_update.to_bits()),"expires":format!("{:016x}",v.expires.to_bits())}))}else{None}).collect::<Vec<_>>());
    row["probes"]=json!(models().filter_map(|m|if let Body::Probe(v)=m.value {Some(json!({"id":m.wire,"type":v.kind.base.id,"sector":m.sector,"launcher":m.launcher.and_then(wire),"side":m.side,
        "position":bits(v.position),"forward":bits(v.orientation.forward()),"fraction":v.fraction.to_bits(),"clock":format!("{:016x}",v.last_update.to_bits()),"born":format!("{:016x}",v.born.to_bits()),"expires":format!("{:016x}",v.expires.to_bits()),"ammo":v.ammo,"nextFire":format!("{:016x}",v.next_fire.to_bits()),"seen":([0,1].map(|s|world.state.visibility[m.visibility].seen_by_side(s))),"eye":([0,1].map(|s|world.state.visibility[m.visibility].get_current_eye(s)))}))}else{None}).collect::<Vec<_>>());
    row["chaff"]=json!(models().filter_map(|m|if let Body::Chaff(v)=m.value {Some(json!({"id":m.wire,"type":v.kind.base.id,"sector":m.sector,"launcher":m.launcher.and_then(wire),
        "position":bits(v.position),"velocity":bits(v.velocity),"radius":v.radius.to_bits(),"clock":format!("{:016x}",v.last_update.to_bits()),"expires":format!("{:016x}",v.expires.to_bits())}))}else{None}).collect::<Vec<_>>());
}
