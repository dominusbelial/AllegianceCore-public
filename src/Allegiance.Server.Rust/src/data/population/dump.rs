//! Full boot and independent map/mission draw transcripts; raw IEEE fields.
use super::*;
use crate::data::{
    canonical::{self, Canonical},
    net_random::NetRandom,
    topology::{Draw, RecordingRandom},
};
use serde_json::{Value, json};
pub fn draws(draws: &[Draw]) -> Value {
    Value::Array(
        draws
            .iter()
            .map(|d| match *d {
                Draw::Next(v) => {
                    json!({"Operation":"Next","Arg0":0,"Arg1":0,"Value":u64::from(v as u32)})
                }
                Draw::Range(a, b, v) => {
                    json!({"Operation":"NextRange","Arg0":a,"Arg1":b,"Value":u64::from(v as u32)})
                }
                Draw::Double(v) => json!({"Operation":"NextDouble","Arg0":0,"Arg1":0,"Value":v}),
            })
            .collect(),
    )
}
pub fn world(world: &BootWorld<'_>) -> Result<Value> {
    let mut value = world.bootstrap_snapshot()?;
    let pop = world.population.as_ref().expect("complete boot");
    let o = value.as_object_mut().expect("object");
    o.remove("PopulationDeferred");
    o.insert(
        "Kind".into(),
        json!(if world.options.generated {
            "generated map"
        } else {
            "authored file map"
        }),
    );
    o.insert(
        "Rocks".into(),
        Value::Array(
            pop.rock_registry
                .iter()
                .map(|&i| {
                    let a = &world.map.asteroids[i];
                    json!({"Data":a.canonical(),"OreRemaining":a.ore.canonical()})
                })
                .collect(),
        ),
    );
    o.insert(
        "Treasures".into(),
        Value::Array(
            pop.treasures
                .iter()
                .map(|t| json!({"Data":t.data.canonical()}))
                .collect(),
        ),
    );
    let sectors = o["Sectors"].as_array_mut().expect("sectors");
    for (si, s) in sectors.iter_mut().enumerate() {
        s["Treasures"] = json!(
            pop.sector_treasures[si]
                .iter()
                .map(|&i| pop.treasures[i].data.object_id)
                .collect::<Vec<_>>()
        );
    }
    o.insert(
        "Rankings".into(),
        json!({"Conquest":pop.conquest,"Territory":pop.territory}),
    );
    o.insert("NextObjectId".into(), json!(pop.next_object_id));
    o.insert("NextStationId".into(), json!(pop.next_station_id));
    Ok(value)
}
pub fn outcome(
    core: &StaticCore,
    map: &MissionMap,
    options: &BootOptions,
    skip_map_draw: bool,
) -> Value {
    let mut mission = RecordingRandom::new(NetRandom::new(options.population.mission_seed));
    let seed = topology::select_seed(
        options.population.rotation_seed,
        options.population.seed,
        Some(&mut mission),
        || unreachable!("mission stream supplied"),
    );
    let mut map_rng = RecordingRandom::new(NetRandom::new(seed));
    if skip_map_draw {
        map_rng.inner.next_i32();
    }
    let result = boot_with(core, map, options, &mut map_rng, &mut mission).and_then(|w| world(&w));
    let (outcome, error) = match result {
        Ok(v) => (v, Value::Null),
        Err(e) => (Value::Null, json!({"Class":e.class,"Message":e.message})),
    };
    json!({"Schema":"rs-decoded-tables/1","BootVersion":"rs-populated-boot/1","Seed":seed,"Outcome":outcome,"Error":error,"MapDraws":draws(&map_rng.draws),"MissionDraws":draws(&mission.draws)})
}
pub fn from_bytes(core: &[u8], map: &[u8], options: &BootOptions) -> Value {
    let result: Result<Value> = (|| {
        let core = StaticCore::load(&crate::data::igc::File::parse(core, false)?)?;
        let map = if options.generated {
            MissionMap::default()
        } else {
            MissionMap::load(&crate::data::igc::File::parse(map, false)?)?
        };
        Ok(outcome(&core, &map, options, false))
    })();
    match result {
        Ok(v) => v,
        Err(e) => {
            json!({"Schema":"rs-decoded-tables/1","BootVersion":"rs-populated-boot/1","Seed":null,"Outcome":null,"Error":{"Class":e.class,"Message":e.message},"MapDraws":[],"MissionDraws":[]})
        }
    }
}
pub fn bytes(core: &[u8], map: &[u8], options: &BootOptions) -> Vec<u8> {
    canonical::bytes(&from_bytes(core, map, options))
}
