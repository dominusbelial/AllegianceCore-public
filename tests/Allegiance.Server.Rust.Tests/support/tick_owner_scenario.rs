//! Offline scenario adapter. Scripts contain inputs only; goldens are C# output.
use allegiance_server::{
    data::{
        catalog::{MissionMap, StaticCore},
        file_map::BootOptions,
        igc::File,
        population,
    },
    tick::{CallbackError, Event, Owner},
    world::{Kind, Stage, WorldHandle},
};
use serde_json::{Value, json};
use std::{collections::BTreeMap, fs, path::Path};

pub struct Inputs {
    core: StaticCore,
    map: MissionMap,
    options: BootOptions,
}
impl Inputs {
    fn load(spec: &Value, path: &Path) -> Self {
        let core = fs::read(path.join(spec["core"].as_str().unwrap())).unwrap();
        let map = fs::read(path.join(spec["map"].as_str().unwrap())).unwrap();
        Self {
            core: StaticCore::load(&File::parse(&core, false).unwrap()).unwrap(),
            map: MissionMap::load(&File::parse(&map, false).unwrap()).unwrap(),
            options: BootOptions::from_value(&spec["options"]).unwrap(),
        }
    }
}
fn record_callback(
    owner: &mut Owner<'_>,
    trace: &mut Vec<String>,
    event: Event,
) -> Result<(), CallbackError> {
    match event {
        Event::Callback(token) => {
            trace.push(format!("callback:{token}"));
            match token {
                10 => owner.callbacks.enqueue(11),
                20 => {
                    owner.callbacks.enqueue(21);
                    owner.drain_callbacks(&mut |o, e| record_callback(o, trace, e));
                }
                30 => return Err(CallbackError),
                _ => (),
            }
        }
        Event::CallbackFailed(token) => trace.push(format!("failed:{token}")),
        _ => (),
    }
    Ok(())
}
fn snapshot(
    owner: &Owner<'_>,
    step: usize,
    op: &str,
    trace: &[String],
    phases: &[String],
    disposals: &[String],
    allocations: &[Value],
) -> Value {
    let worlds: Vec<_> = owner.missions().iter().map(|w| {
        let ids = |kind| w.members(kind).map(|(_, e, _)| e.id).collect::<Vec<_>>();
        let sectors: Vec<_> = w.sectors.iter().map(|s|json!({"Id":s.id,"LastUpdate":s.last_update.to_bits(),"Updates":s.updates,"Active":s.active})).collect();
        json!({"Cookie":w.key.cookie,"Incarnation":w.key.incarnation,"Stage":match w.stage {Stage::NotStarted=>"NotStarted",Stage::Starting=>"Starting",Stage::Started=>"Started",Stage::Over=>"Over"},
            "LastUpdate":w.last_update.to_bits(),"NextObject":w.object_ids.counter(),"NextStation":w.station_counter(),"NextBuoy":w.buoy_counter(),
            "Ships":ids(Kind::Ship),"Stations":ids(Kind::Station),"Rocks":ids(Kind::Rock),"Warps":ids(Kind::Warp),"Treasures":ids(Kind::Treasure),"Sides":ids(Kind::Side),"Sectors":sectors})
    }).collect();
    json!({"Step":step,"Operation":op,"Now":owner.now.to_bits(),"Ticks":owner.ticks,"Overruns":owner.overruns,
        "NextCookie":owner.next_cookie(),"NextShip":owner.ship_ids.counter(),"Shutdown":owner.shutdown,"Worlds":worlds,
        "Trace":trace,"Phases":phases,"Disposals":disposals,"Allocations":allocations})
}
pub fn run(script: &Value, path: &Path) -> Value {
    let inputs: Vec<_> = script["worlds"]
        .as_array()
        .unwrap()
        .iter()
        .map(|spec| Inputs::load(spec, path))
        .collect();
    run_inputs(script, &inputs)
}
fn run_inputs<'a>(script: &Value, inputs: &'a [Inputs]) -> Value {
    let mut owner = Owner::new(script["ups"].as_u64().unwrap() as u32);
    owner.time_scale = script["scale"].as_f64().unwrap_or(1.);
    for input in inputs {
        owner.bring_up(population::boot(&input.core, &input.map, &input.options).unwrap());
    }
    let mut ships: BTreeMap<String, WorldHandle> = BTreeMap::new();
    let mut steps = vec![snapshot(&owner, 0, "boot", &[], &[], &[], &[])];
    let mut phase_hook: Option<(usize, String, String)> = None;
    for (step, cmd) in script["commands"].as_array().unwrap().iter().enumerate() {
        let op = cmd["op"].as_str().unwrap();
        let index = cmd["world"].as_u64().unwrap_or(0) as usize;
        let key = owner.missions().get(index).map(|w| w.key);
        let mut trace = Vec::new();
        let mut phases = Vec::new();
        let mut disposals = Vec::new();
        let mut allocations = Vec::new();
        let mut stage_trace = Vec::new();
        let mut hook = |o: &mut Owner<'a>, e| {
            match e {
                Event::Step(name) if !o.shutdown => stage_trace.push(name.to_string()),
                Event::WorkComplete => {
                    stage_trace.push("work".into());
                    if op == "shutdown-in-work" {
                        o.shutdown(&mut |_, event| {
                            if let Event::Disposed(k) = event {
                                disposals.push(format!("{}:{}", k.cookie, k.incarnation));
                            }
                            Ok(())
                        });
                    }
                }
                Event::Cadence => stage_trace.push("cadence".into()),
                Event::Disposed(k) => disposals.push(format!("{}:{}", k.cookie, k.incarnation)),
                _ => (),
            }
            let phase = match e {
                Event::Side(k, id) => Some(("side", k, Some(id))),
                Event::Rules(k) => Some(("rules", k, None)),
                Event::Model(k, id) => Some(("model", k, Some(id))),
                Event::Resolution(k, id) => Some(("resolution", k, Some(id))),
                Event::Cluster(k, id) => Some(("cluster", k, Some(id))),
                Event::Terminating(k) => Some(("terminate", k, None)),
                _ => None,
            };
            if let Some((phase, key, id)) = phase {
                phases.push(format!(
                    "{phase}:{}:{}{}",
                    key.cookie,
                    key.incarnation,
                    id.map_or(String::new(), |id| format!(":{id}"))
                ));
                if phase_hook.as_ref().is_some_and(|(index, name, _)| {
                    name == phase && o.missions().get(*index).is_some_and(|w| w.key == key)
                }) {
                    let (index, _, action) = phase_hook.take().unwrap();
                    match action.as_str() {
                        "throw" => return Err(CallbackError),
                        "rotate" => {
                            let i = &inputs[index];
                            o.rotate_with_hook(
                                key,
                                population::boot(&i.core, &i.map, &i.options).unwrap(),
                                &mut |_, event| {
                                    if let Event::Terminating(k) = event {
                                        phases.push(format!(
                                            "terminate:{}:{}",
                                            k.cookie, k.incarnation
                                        ));
                                    }
                                    Ok(())
                                },
                            )
                            .unwrap();
                        }
                        "shutdown" => o.shutdown(&mut |_, event| {
                            if let Event::Disposed(k) = event {
                                disposals.push(format!("{}:{}", k.cookie, k.incarnation));
                            }
                            Ok(())
                        }),
                        _ => panic!("unknown hook action"),
                    }
                }
            }
            record_callback(o, &mut trace, e)
        };
        match op {
            "step" => {
                owner.step(&mut hook);
                if cmd["cadence"].as_bool().unwrap_or(false) {
                    owner.cadence(1., &mut hook);
                }
            }
            "queue" => {
                for token in cmd["tokens"].as_array().unwrap() {
                    owner.callbacks.enqueue(token.as_u64().unwrap() as u32);
                }
            }
            "counter" => owner
                .ship_ids
                .set_counter(cmd["value"].as_i64().unwrap() as i32),
            "object-counter" => owner
                .world_mut(key.unwrap())
                .unwrap()
                .object_ids
                .set_counter(cmd["value"].as_i64().unwrap() as i32),
            "cookie-counter" => owner.set_cookie_counter(cmd["value"].as_u64().unwrap() as u32),
            "join" => {
                let h = owner
                    .join(
                        key.unwrap(),
                        cmd["peer"].as_u64().unwrap() as u32,
                        cmd["sector"].as_bool().unwrap_or(false).then_some(0),
                    )
                    .unwrap();
                allocations.push(json!({"Kind":"ship","Id":owner.resolve(h).unwrap().id}));
                ships.insert(cmd["name"].as_str().unwrap().into(), h);
            }
            "leave" => {
                assert!(owner.leave(ships.remove(cmd["name"].as_str().unwrap()).unwrap()));
            }
            "register" => {
                let h = ships[cmd["name"].as_str().unwrap()];
                assert!(owner.world_mut(h.world).unwrap().register(h));
            }
            "unregister" => {
                let h = ships[cmd["name"].as_str().unwrap()];
                assert!(owner.world_mut(h.world).unwrap().unregister(h));
            }
            "allocate" => {
                let kind = cmd["kind"].as_str().unwrap();
                let id = match kind {
                    "object" => owner.world_mut(key.unwrap()).unwrap().object_ids.allocate(),
                    "station" => owner.world_mut(key.unwrap()).unwrap().next_station_id(),
                    "buoy" => owner.world_mut(key.unwrap()).unwrap().next_buoy_id(),
                    _ => owner.ship_ids.allocate(),
                };
                allocations.push(json!({"Kind":kind,"Id":id}));
            }
            "rotate" => {
                let i = &inputs[index];
                owner
                    .rotate_with_hook(
                        key.unwrap(),
                        population::boot(&i.core, &i.map, &i.options).unwrap(),
                        &mut hook,
                    )
                    .unwrap();
            }
            "clock" => owner.now = cmd["value"].as_f64().unwrap(),
            "sector-active" => {
                owner.world_mut(key.unwrap()).unwrap().sectors
                    [cmd["sector"].as_u64().unwrap() as usize]
                    .active = cmd["value"].as_bool().unwrap()
            }
            "stage" => {
                owner.world_mut(key.unwrap()).unwrap().stage = match cmd["value"].as_str().unwrap()
                {
                    "Starting" => Stage::Starting,
                    "Started" => Stage::Started,
                    _ => Stage::NotStarted,
                }
            }
            "hook" => {
                phase_hook = Some((
                    index,
                    cmd["phase"].as_str().unwrap().into(),
                    cmd["action"].as_str().unwrap().into(),
                ))
            }
            "station-counter" => owner
                .world_mut(key.unwrap())
                .unwrap()
                .set_station_counter(cmd["value"].as_i64().unwrap() as i32),
            "buoy-counter" => owner
                .world_mut(key.unwrap())
                .unwrap()
                .set_buoy_counter(cmd["value"].as_i64().unwrap() as i16),
            "exhaust" => {
                let kind = cmd["kind"].as_str().unwrap();
                let ids = if kind == "ship" {
                    &mut owner.ship_ids
                } else {
                    &mut owner.world_mut(key.unwrap()).unwrap().object_ids
                };
                for n in 0..65536 {
                    ids.retain(n as i16);
                }
                ids.set_counter(8096);
                let full = ids.allocate();
                ids.release(8096);
                let reuse = ids.allocate();
                for n in 0..65536 {
                    if n != 8096 {
                        ids.release(n as i16);
                    }
                }
                allocations
                    .push(json!({"Kind":format!("exhaust-{kind}"),"Full":full,"Reuse":reuse}));
            }
            "pause" => owner.paused = cmd["value"].as_bool().unwrap(),
            "shutdown" => owner.shutdown(&mut hook),
            "shutdown-in-work" => {
                owner.step(&mut hook);
                owner.cadence(1., &mut hook);
            }
            _ => panic!("unknown operation {op}"),
        }
        trace.extend(stage_trace);
        steps.push(snapshot(
            &owner,
            step + 1,
            op,
            &trace,
            &phases,
            &disposals,
            &allocations,
        ));
    }
    json!({"Schema":"rs-tick-owner/1","Steps":steps})
}
#[allow(dead_code)] // shared by the offline example and equality tests
pub fn bench(path: &Path, script: &Value, missions: usize, count: usize) {
    let inputs: Vec<_> = script["worlds"]
        .as_array()
        .unwrap()
        .iter()
        .map(|s| Inputs::load(s, path))
        .collect();
    let mut owner = Owner::new(20);
    for n in 0..missions {
        let i = &inputs[n % inputs.len()];
        owner.bring_up(population::boot(&i.core, &i.map, &i.options).unwrap());
    }
    for _ in 0..1000 {
        owner.step(&mut |_, _| Ok(()));
    }
    use std::io::Write;
    std::io::stderr()
        .write_all(b"RS_H23_POPULATION_BEGIN\n")
        .unwrap();
    let start = std::time::Instant::now();
    for _ in 0..count {
        // Keep the complete owner's writes observable, not only its clock.
        std::hint::black_box(&mut owner).step(&mut |_, _| Ok(()));
        std::hint::black_box(&owner);
    }
    let elapsed = start.elapsed();
    std::io::stderr()
        .write_all(b"RS_H23_POPULATION_END\n")
        .unwrap();
    println!(
        "{}",
        json!({"missions":missions,"iterations":count,"nsPerStep":elapsed.as_nanos() as f64/count.max(1) as f64})
    );
}
