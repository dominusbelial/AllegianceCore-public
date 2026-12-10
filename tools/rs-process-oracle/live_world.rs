//! Public-fixture driver of the same graph instantiated by main. Test code
//! handles input/output only; every simulation operation is a production call.
use allegiance_server::{
    data::{
        catalog::{MissionMap, StaticCore},
        file_map::BootOptions,
        igc::File,
        population,
    },
    server::live::{Effect, LiveWorld},
    sim::motion::{Controls, Vector},
    tick::Owner,
};
use serde_json::{Value, json};
use std::{path::Path, sync::Arc};

fn vector(v: &Value) -> Vector {
    Vector(std::array::from_fn(|i| v[i].as_f64().unwrap() as f32))
}
fn bits(v: Vector) -> [u32; 3] {
    v.0.map(f32::to_bits)
}
fn add_ship(world: &mut LiveWorld, s: &Value, now: f64) {
    let core = Arc::clone(&world.state.core);
    let wire = s["id"].as_i64().unwrap() as i16;
    let side = s["side"].as_i64().map(|n| n as i16);
    let ga = side
        .and_then(|side| core.civilizations.get(side))
        .map(|c| &c.gas_base_attributes);
    world
        .insert_ship(
            wire,
            s["hull"].as_i64().unwrap() as i16,
            side,
            s["sector"].as_i64().unwrap() as i16,
            vector(&s["position"]),
            now,
            ga,
        )
        .unwrap();
    world
        .state
        .ship_mut(wire)
        .unwrap()
        .equipment
        .kinematics
        .velocity = vector(&s["velocity"]);
    if let Some(pilot) = s["pilot"].as_u64() {
        world.state.ship_mut(wire).unwrap().pilot_type = pilot as u8;
        let id = world.state.actor(wire).unwrap().identity;
        world.transit.flight_mut(id).unwrap().npc = pilot < 10;
    }
    if let Some(ore) = s["ore"].as_f64() {
        let id = world.state.actor(wire).unwrap().identity;
        world.state.jobs.job_mut(id).unwrap().ore = ore as f32;
    }
    if let Some(offer) = s["offer"].as_array() {
        world
            .state
            .actors
            .iter_mut()
            .find(|a| a.wire_id == wire)
            .unwrap()
            .treasure
            .pending_offer = Some((
            offer[0].as_i64().unwrap() as i16,
            offer[1].as_i64().unwrap() as i16,
        ));
    }
    if let Some(flag) = s["flag"].as_i64() {
        world
            .state
            .actors
            .iter_mut()
            .find(|a| a.wire_id == wire)
            .unwrap()
            .treasure
            .flag = Some(flag as i16);
    }
    for p in s["parts"].as_array().unwrap() {
        assert!(world.mount(wire, p.as_i64().unwrap() as i16, 0, 1));
    }
    {
        let ship = world.state.ship_mut(wire).unwrap();
        if let Some(v) = s["fraction"].as_f64() {
            ship.fraction = v as f32;
        }
        if let Some(v) = s["energy"].as_f64() {
            ship.equipment.energy = v as f32;
        }
        if let Some(v) = s["shield"].as_f64() {
            ship.equipment.shield_fraction = v as f32;
        }
        if let Some(v) = s["ammo"].as_i64() {
            ship.equipment.set_ammo(v as i32);
        }
        if let Some(v) = s["fuel"].as_f64() {
            ship.equipment.set_fuel(v as f32);
        }
    }
}
pub fn load(path: &Path) -> (LiveWorld, Value) {
    let input: Value = serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap();
    let root = path.parent().unwrap();
    let core_raw = std::fs::read(root.join(input["core"].as_str().unwrap())).unwrap();
    let core = Arc::new(StaticCore::load(&File::parse(&core_raw, false).unwrap()).unwrap());
    let map_raw = std::fs::read(root.join(input["map"].as_str().unwrap())).unwrap();
    let map = MissionMap::load(&File::parse(&map_raw, false).unwrap()).unwrap();
    let options = BootOptions {
        civ_ids: vec![0, 1],
        spawn_count: 0,
        initial_population: false,
        replace_stations: false,
        civ_seed: input["seed"].as_i64().unwrap() as i32,
        ..Default::default()
    };
    let boot = population::boot(&core, &map, &options).unwrap();
    let mut owner = Owner::new(20);
    let key = owner.bring_up(boot);
    let mut world = LiveWorld::from_boot(
        key,
        &owner.world(key).unwrap().boot,
        Arc::clone(&core),
        0.0,
        allegiance_server::data::net_random::NetRandom::new(input["seed"].as_i64().unwrap() as i32),
    )
    .unwrap();
    world.state.native_goto = input["nativeGoto"].as_bool().unwrap_or(false);
    world.stages.native_ship_phases = input["nativePhases"].as_bool().unwrap_or(false);
    for sector in input["inactiveSectors"].as_array().into_iter().flatten() {
        world
            .stages
            .sectors
            .iter_mut()
            .find(|s| s.id == sector.as_i64().unwrap() as i16)
            .unwrap()
            .active = false;
    }
    for ship in input["ships"].as_array().unwrap() {
        add_ship(&mut world, ship, 0.0);
    }
    for treasure in input["treasures"].as_array().into_iter().flatten() {
        world
            .insert_treasure(
                allegiance_server::sim::treasure::TreasureData {
                    p0: vector(&treasure["position"]).0,
                    v0: vector(&treasure["velocity"]).0,
                    lifespan: treasure["lifespan"].as_f64().unwrap() as f32,
                    time0: treasure["time0"].as_u64().unwrap_or(0) as u32,
                    object_id: 0,
                    treasure_id: treasure["payload"].as_i64().unwrap() as i16,
                    cluster_id: treasure["sector"].as_i64().unwrap() as i16,
                    amount: treasure["amount"].as_i64().unwrap() as i16,
                    code: treasure["code"].as_u64().unwrap() as u8,
                    create_now: treasure["createNow"].as_bool().unwrap_or(true),
                },
                0.0,
            )
            .unwrap();
    }
    for mine in input["mines"].as_array().into_iter().flatten() {
        world
            .insert_mine(
                mine["type"].as_i64().unwrap() as i16,
                mine["launcher"].as_i64().map(|id| id as i16),
                mine["sector"].as_i64().unwrap() as i16,
                vector(&mine["position"]),
                0.0,
            )
            .unwrap();
    }
    if let Some(rate) = input["treasureRate"].as_f64() {
        world.state.treasures.mission.params.player_sector_rate = rate as f32;
        world.state.treasures.mission.params.neutral_sector_rate = rate as f32;
    }
    (world, input)
}
pub fn snapshot(world: &LiveWorld) -> Value {
    let ships = world.state.actors.iter().filter_map(|a| {
        let s = world.state.ships.ship(a.identity)?;
        let e = &s.equipment;
        let flight=world.transit.flight(a.identity).unwrap();
        Some(json!({"lastMine":format!("{:016x}",a.last_mine_explosion.to_bits()),"repair":a.support.credit.total.to_bits(),"repairTarget":a.support.job.repair.and_then(|id|world.state.wire_for_identity(id)),"repairStation":a.support.job.repair_station.and_then(|id|world.state.static_views().find(|s|s.identity==id).map(|s|s.wire_id)),"flag":a.treasure.flag,"offer":a.treasure.pending_offer.map(|(part,amount)|[part,amount]),"signature":world.state.ship_signature(a.wire_id).unwrap().to_bits(),"warnings":a.warning,"station":s.station.and_then(|id|world.state.static_views().find(|s|s.identity==id).map(|s|s.wire_id)),"id":a.wire_id,"sector":s.sector,"warpState":flight.warp_state as u8,
            "lastWarp":format!("{:016x}",s.last_warp.to_bits()),"position":bits(s.position),"velocity":bits(e.kinematics.velocity),
            "basis":e.kinematics.orientation.0.map(|r| r.map(f32::to_bits)),
            "turns":e.kinematics.turn_rates.map(f32::to_bits),"energy":e.energy.to_bits(),"ammo":e.ammo,
            "fuel":e.fuel.to_bits(),"shield":e.shield_fraction.to_bits(),"cloak":e.cloaking.to_bits(),
            "fraction":s.fraction.to_bits(),"clock":format!("{:016x}",e.last_update.to_bits()),
            "seen":([0,1].map(|side|world.state.visibility[a.visibility].seen_by_side(side))),
            "ore":world.state.jobs.job(a.identity).unwrap().ore.to_bits()}))
    }).collect::<Vec<_>>();
    let shots = world.state.effects.iter().filter_map(|e| {
        if let Effect::Shot { ship, shot, wire, .. } = e {
            let projectile_wire=*wire;
            let wire=world.state.wire_for_identity(*ship).unwrap();
            Some(json!({"id":projectile_wire,"ship":wire,"part":shot.part_id,"mount":shot.mount,"born":format!("{:016x}",shot.born.to_bits()),
                "scheduled":format!("{:016x}",shot.scheduled.to_bits()),"position":bits(shot.position),"velocity":bits(shot.velocity),"lifespan":shot.lifespan.to_bits()}))
        } else { None }
    }).collect::<Vec<_>>();
    let stations=world.state.static_views().filter(|s|s.live && s.kind==1).map(|s|json!({
        "seen":&s.seen[..2],"eye":&s.eye[..2],"id":s.wire_id,"type":s.station_type,"side":s.side,"sector":s.sector,"armor":s.fraction.to_bits(),"shield":s.shield.to_bits()
    })).collect::<Vec<_>>();
    let rocks = world
        .state
        .static_views()
        .filter(|s| s.live && s.kind == 5)
        .map(|s| {
            json!({
                "seen":&s.seen[..2],"eye":&s.eye[..2],"id":s.wire_id,"fraction":s.fraction.to_bits(),"ore":s.ore.unwrap().to_bits()
            })
        })
        .collect::<Vec<_>>();
    let research=world.state.research.iter().map(|r|json!({"side":r.side,
        "ga":r.engine.side_ga(r.side).unwrap().map(f32::to_bits),"techs":r.engine.side_dev_techs(r.side).unwrap().to_vec(),
        "buckets":r.engine.cfg.buckets[..r.engine.cfg.bucket_count].iter().map(|b|json!({
            "id":b.id,"item":b.item_id,"kind":b.item_type,"price":b.price,"seconds":b.time_to_build,
            "money":b.invested_money,"milliseconds":b.invested_ms,"completed":b.completed
        })).collect::<Vec<_>>() })).collect::<Vec<_>>();
    let treasures=world.state.treasures.mission.sectors.iter().enumerate().flat_map(|(si,s)|s.treasures.iter().enumerate().filter(|(_,t)|t.alive).map(move |(ti,t)|json!({
        "id":t.data.object_id,"sector":t.data.cluster_id,"payload":t.data.treasure_id,"code":t.data.code,"amount":t.data.amount,
        "position":bits(t.position),"previous":bits(t.previous_position),"velocity":bits(t.velocity),"sweep":bits(t.sweep_velocity),
        "clock":format!("{:016x}",t.last_update.to_bits()),"created":format!("{:016x}",t.created_at.to_bits()),"expires":format!("{:016x}",t.expire_at.to_bits()),
        "seen":([0,1].map(|side|world.state.visibility[world.state.treasures.visibility[si][ti]].seen_by_side(side))),
        "eye":([0,1].map(|side|world.state.visibility[world.state.treasures.visibility[si][ti]].get_current_eye(side)))
    }))).collect::<Vec<_>>();
    let mines=world.state.mines.iter().filter(|m|m.value.live).map(|m|json!({"id":m.wire,"sector":m.value.sector,"type":m.value.kind.base.id,"launcher":m.value.launcher.and_then(|id|world.state.wire_for_identity(id)),"side":m.value.side,"position":bits(m.value.position),"fraction":m.value.fraction.to_bits(),"clock":format!("{:016x}",m.value.last_update.to_bits()),"born":format!("{:016x}",m.value.born.to_bits()),"expires":format!("{:016x}",m.value.expires.to_bits()),"seen":([0,1].map(|side|world.state.visibility[m.visibility].seen_by_side(side))),"eye":([0,1].map(|side|world.state.visibility[m.visibility].get_current_eye(side)))})).collect::<Vec<_>>();
    let mine_events=world.state.effects.iter().filter_map(|e|match e {
        Effect::MineDestroyed{mine,fraction}=>Some(json!({"kind":"destroyed","mine":world.state.mines.iter().find(|m|m.identity==*mine).unwrap().wire,"fraction":fraction.to_bits()})),
        Effect::MineHit{mine,p1,p2,..}=>Some(json!({"kind":"hit","mine":world.state.mines.iter().find(|m|m.identity==*mine).unwrap().wire,"p1":bits(*p1),"p2":bits(*p2)})),
        _=>None
    }).collect::<Vec<_>>();
    json!({"mines":mines,"mineEvents":mine_events,"treasures":treasures,"treasurePending":world.state.treasures.mission.sectors.iter().map(|s|format!("{:016x}",s.pending.to_bits())).collect::<Vec<_>>(),"warps":world.state.static_views().filter(|s|s.kind==7 && s.live).map(|s|json!({"id":s.wire_id,"sector":s.sector,"seen":&s.seen[..2],"eye":&s.eye[..2]})).collect::<Vec<_>>(),"research":research,"ships":ships,"stations":stations,"rocks":rocks,"shots":shots,"projectiles":world.projectile_count(),
        "money":world.state.economy.cfg.sides[..world.state.economy.cfg.side_count].iter().map(|s|s.money).collect::<Vec<_>>(),
        // C# Side.Flags/Side.Artifacts, in the mission's side order.
        "sideFlags":world.state.counters.iter().map(|c|[c.flags,c.artifacts]).collect::<Vec<_>>()})
}
pub fn trace(path: &Path) -> Value {
    let (mut world, input) = load(path);
    for funding in input["funding"].as_array().into_iter().flatten() {
        let side = funding["side"].as_i64().unwrap() as i16;
        let research = world
            .state
            .research
            .iter_mut()
            .find(|s| s.side == side)
            .unwrap();
        research.engine.cfg.player_count = 1;
        research.engine.cfg.players[0].side = side;
        research.engine.cfg.players[0].wallet = 1000;
        let result = research.engine.bucket_donate(
            0,
            funding["bucket"].as_i64().unwrap() as i16,
            funding["money"].as_i64().unwrap() as i32,
        );
        assert!(matches!(
            result,
            allegiance_server::rules::production::BucketDonateOutcome::Ok { spent: 20 }
        ));
    }
    for action in input["actions"].as_array().into_iter().flatten() {
        match action["kind"].as_str().unwrap() {
            "repair" => assert!(world.set_repair_order(
                action["ship"].as_i64().unwrap() as i16,
                Some((
                    action["station"].as_bool().unwrap_or(false),
                    action["target"].as_i64().unwrap() as i16
                ))
            )),
            "build" => assert!(world.start_build(
                action["ship"].as_i64().unwrap() as i16,
                action["rock"].as_i64().unwrap() as i16,
                action["type"].as_i64().unwrap() as i16,
                0.0
            )),
            other => panic!("unknown fixture action {other}"),
        }
    }
    let mut rows = Vec::new();
    for t in input["ticks"].as_array().unwrap() {
        world.state.effects.clear();
        for ship in t["spawn"].as_array().into_iter().flatten() {
            let now = world.stages.last_update;
            add_ship(&mut world, ship, now);
        }
        for c in t["controls"].as_array().unwrap() {
            let v = &c["values"];
            assert!(world.controls(
                c["id"].as_i64().unwrap() as i16,
                Controls {
                    axes: std::array::from_fn(|i| v[i].as_f64().unwrap() as f32),
                    throttle: v[3].as_f64().unwrap() as f32
                },
                c["state"].as_i64().unwrap() as i32
            ));
        }
        world
            .update(f64::from_bits(
                u64::from_str_radix(t["nowBits"].as_str().unwrap(), 16).unwrap(),
            ))
            .unwrap();
        let now = world.stages.last_update;
        world.host_phase("rescues", now);
        world.host_phase("stationRescues", now);
        world.host_phase("treasurePickups", now);
        let mut row = snapshot(&world);
        if input["observeDamage"].as_bool().unwrap_or(false) {
            row["damage"] = json!(world.state.effects.iter().filter_map(|event| {
                if let Effect::Damage { target, hit, .. } = event {
                    world.state.wire_for_identity(*target).map(|wire|json!({"ship":wire,"amount":hit.amount.to_bits(),"time":format!("{:016x}",hit.time.to_bits())}))
                } else { None }
            }).collect::<Vec<_>>());
        }
        if input["observeKills"].as_bool().unwrap_or(false) {
            row["kills"]=json!(world.state.effects.iter().filter_map(|event| {
                if let Effect::Kill{victim,credit,hit,offer}=event {
                    let credit=credit.and_then(|d|world.state.wire_for_identity(d.id).or_else(||world.state.static_views().find(|m|m.identity==d.id).map(|m|m.wire_id)));
                    Some(json!({"victim":world.state.wire_for_identity(*victim).unwrap(),"credit":credit,"amount":hit.amount.to_bits(),"time":format!("{:016x}",hit.time.to_bits()),"offer":offer.map(|(a,b)|[a,b])}))
                } else {None}
            }).collect::<Vec<_>>());
        }
        rows.push(row);
    }
    json!(rows)
}
