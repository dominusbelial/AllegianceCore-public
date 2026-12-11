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
#[path = "launcher_input.rs"]
mod launcher_input;
#[path = "production_input.rs"]
mod production_input;
#[path = "session_input.rs"]
mod session_input;
#[path = "session_output.rs"]
mod session_output;
#[path = "session_teams.rs"]
mod session_teams;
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
    if let Some(name) = s["name"].as_str() {
        world
            .state
            .actors
            .iter_mut()
            .find(|a| a.wire_id == wire)
            .unwrap()
            .name = name.to_owned();
    }
    if let Some(drone) = s["drone"].as_i64() {
        let id = world.state.actor(wire).unwrap().identity;
        world.state.production.npcs.insert(
            id,
            allegiance_server::server::live::production::Npc {
                wire,
                drone: drone as i16,
                builder: None,
                waits: false,
                laid: None,
            },
        );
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
    if let Some(money) = s["wallet"].as_i64() {
        assert!(world.set_wallet(wire, money as i32));
    }
    if s["peer"].as_bool().unwrap_or(false) {
        assert!(world.set_peer(wire, true));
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
        // A two-element array names the mount ([part, mount]); a scalar is mount 0.
        let (part, mount) = match p.as_array() {
            Some(pair) => (
                pair[0].as_i64().unwrap() as i16,
                pair[1].as_u64().unwrap() as u8,
            ),
            None => (p.as_i64().unwrap() as i16, 0),
        };
        assert!(world.mount(wire, part, mount, 1));
    }
    launcher_input::mount(world, wire, &s["inventory"]);
    if let Some(wire_station) = s["station"].as_i64() {
        let id = world.state.actor(wire).unwrap().identity;
        let station = world
            .state
            .ships
            .stations
            .iter()
            .find(|st| {
                world
                    .state
                    .static_views()
                    .any(|v| v.identity == st.id && v.wire_id == wire_station as i16)
            })
            .unwrap()
            .id;
        world
            .state
            .ships
            .ship_mut(id)
            .unwrap()
            .set_station(Some(station), now);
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
    let count = input["sideCount"].as_i64().unwrap_or(2) as i32;
    let mut options = BootOptions {
        teams: count,
        civ_ids: if count == 3 {
            vec![0, 1, 0]
        } else {
            vec![0, 1]
        },
        side_names: if count == 3 {
            vec![
                Some("Gold".into()),
                Some("Blue".into()),
                Some("Green".into()),
            ]
        } else {
            vec![Some("Gold".into()), Some("Blue".into())]
        },
        spawn_count: 0,
        initial_population: false,
        replace_stations: false,
        civ_seed: input["seed"].as_i64().unwrap() as i32,
        ..Default::default()
    };
    if let Some(count) = input["initialMiners"].as_i64() {
        options.initial_population = true;
        options.research.initial_miners_per_team = count as i32;
    }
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
    if let Some(stage) = input["missionStage"].as_u64() {
        world.stages.stage = match stage {
            0 => allegiance_server::world::Stage::NotStarted,
            1 => allegiance_server::world::Stage::Starting,
            2 => allegiance_server::world::Stage::Started,
            _ => allegiance_server::world::Stage::Over,
        };
        world.state.ships.started = stage == 2;
        world.state.economy.set_started(stage == 2);
    }
    world.set_server_ship_allocator(owner.ship_ids.counter(), &[]);
    if let Some(art) = input["landingArt"].as_str() {
        world
            .load_weapon_geometry(&path.parent().unwrap().join(art))
            .unwrap();
    }
    if let Some(art) = input["weaponArt"].as_str() {
        world.load_weapon_geometry(&root.join(art)).unwrap();
    }
    world.state.ship_status_change_gate = input["statusGate"].as_bool().unwrap_or(false);
    world.state.native_goto = input["nativeGoto"].as_bool().unwrap_or(false);
    for pair in input["alliances"].as_array().into_iter().flatten() {
        world.set_alliance(
            pair[0].as_i64().unwrap() as i16,
            pair[1].as_i64().unwrap() as i16,
        );
    }
    world.set_allied_viz(input["alliedViz"].as_bool().unwrap_or(false));
    world.set_npc_resupply(input["npcResupply"].as_bool().unwrap_or(false));
    world.set_friendly_fire(input["friendlyFire"].as_bool().unwrap_or(false));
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
    if let Some(n) = input["objectCounter"].as_i64() {
        world.set_object_counter(n as i32);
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
    for row in input["weaponTargets"].as_array().into_iter().flatten() {
        assert!(world.set_weapon_target(
            row["ship"].as_i64().unwrap() as i16,
            Some(row["target"].as_i64().unwrap() as i16)
        ));
    }
    for row in input["gunners"].as_array().into_iter().flatten() {
        let carrier = world
            .state
            .actor(row["carrier"].as_i64().unwrap() as i16)
            .unwrap()
            .identity;
        let gunner = world
            .state
            .actor(row["gunner"].as_i64().unwrap() as i16)
            .unwrap()
            .identity;
        world
            .state
            .ships
            .ship_mut(carrier)
            .unwrap()
            .gunners
            .push((0, gunner));
        let child = world.state.ships.ship_mut(gunner).unwrap();
        child.parent = Some(carrier);
        child.turret = Some(0);
        child.equipment.kinematics.orientation =
            allegiance_server::sim::dock::face_forward(vector(&row["forward"]));
    }
    (world, input)
}
pub fn snapshot(world: &LiveWorld, observe: bool) -> Value {
    let ships = world.state.actors.iter().filter_map(|a| {
        let s = world.state.ships.ship(a.identity)?;
        s.sector?;
        let e = &s.equipment;
        let flight=world.transit.flight(a.identity).unwrap();
        Some(json!({"lastMine":format!("{:016x}",a.last_mine_explosion.to_bits()),"repair":a.support.credit.total.to_bits(),"repairTarget":a.support.job.repair.and_then(|id|world.state.wire_for_identity(id)),"repairStation":a.support.job.repair_station.and_then(|id|world.state.static_views().find(|s|s.identity==id).map(|s|s.wire_id)),"flag":a.treasure.flag,"offer":a.treasure.pending_offer.map(|(part,amount)|[part,amount]),"signature":world.state.ship_signature(a.wire_id).unwrap().to_bits(),"warnings":a.warning,"station":s.station.and_then(|id|world.state.static_views().find(|s|s.identity==id).map(|s|s.wire_id)),"id":a.wire_id,"sector":s.sector,"warpState":flight.warp_state as u8,
            "lastWarp":format!("{:016x}",s.last_warp.to_bits()),"position":bits(s.position),"velocity":bits(e.kinematics.velocity),
            "basis":e.kinematics.orientation.0.map(|r| r.map(f32::to_bits)),
            "turns":e.kinematics.turn_rates.map(f32::to_bits),"energy":e.energy.to_bits(),"ammo":e.ammo,
            "fuel":e.fuel.to_bits(),"shield":e.shield_fraction.to_bits(),"cloak":e.cloaking.to_bits(),
            "fraction":s.fraction.to_bits(),"clock":format!("{:016x}",e.last_update.to_bits()),
            "seen":([0,1].map(|side|world.state.visibility[a.visibility].seen_by_side(side))),
            "ore":world.state.jobs.job(a.identity).unwrap().ore.to_bits(),
            "wallet":world.state.wallets.get(&a.identity).copied().unwrap_or(0),
            "parent":s.parent.and_then(|id|world.state.wire_for_identity(id)),
            "turret":s.turret,
            "gettingAmmo":a.support.slots.getting_ammo,
            "state":if observe {e.state_m} else {0},
            "ripcord":if observe {flight.ripcord.map(|a| a.sector)} else {None},
            "plan":a.support.slots.commands[allegiance_server::sim::orders::slots::PLAN].target.map(|r|r.wire_id)}))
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
        // C# Side.BaseCaptures (P752, fsship.cpp:617) in the mission's side order.
        "baseCaptures":world.state.base_captures.iter().map(|c|(*c as f32).to_bits()).collect::<Vec<_>>(),
        // C# Side.Flags/Side.Artifacts, in the mission's side order.
        "sideFlags":world.state.counters.iter().map(|c|[c.flags,c.artifacts]).collect::<Vec<_>>()})
}
pub fn trace(path: &Path) -> Value {
    let (mut world, input) = load(path);
    if let Some(art) = input["launcherArt"].as_str() {
        world
            .load_weapon_geometry(&path.parent().unwrap().join(art))
            .unwrap();
    }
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
            "board" => assert!(world.board(
                action["ship"].as_i64().unwrap() as i16,
                action["carrier"].as_i64().unwrap() as i16,
                action["now"].as_f64().unwrap_or(0.0)
            )),
            "dock" => assert!(world.dock_at(
                action["ship"].as_i64().unwrap() as i16,
                action["station"].as_i64().unwrap() as i16,
                action["now"].as_f64().unwrap_or(0.0)
            )),
            "capture" => assert!(world.capture(
                action["ship"].as_i64().unwrap() as i16,
                action["station"].as_i64().unwrap() as i16,
                action["now"].as_f64().unwrap_or(0.0)
            )),
            "relaunch" => assert!(world.relaunch(
                action["lander"].as_i64().unwrap() as i16,
                action["carrier"].as_i64().unwrap() as i16,
                action["now"].as_f64().unwrap_or(0.0)
            )),
            "resupply" => assert!(world.resupply(
                action["ship"].as_i64().unwrap() as i16,
                action["now"].as_f64().unwrap_or(0.0)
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
    if input["hostDeath"].as_bool().unwrap_or(false) {
        world.state.host = Some(allegiance_server::server::live::death::Host::new(
            input["serverSeed"].as_i64().unwrap_or(20261207) as i32,
            input["lives"].as_i64().unwrap_or(32767) as i16,
        ));
        world.state.host.as_mut().unwrap().side_names.extend([
            (0, b"Gold".to_vec()),
            (1, b"Blue".to_vec()),
            (2, b"Green".to_vec()),
        ]);
    }
    let mut session = allegiance_server::server::live::session::Session::default();
    for a in input["attach"].as_array().into_iter().flatten() {
        assert!(session.attach(
            &mut world,
            a["peer"].as_u64().unwrap() as u32,
            a["ship"].as_i64().unwrap() as i16,
            1
        ));
    }
    // SetupPeerEconomy seeds these input wallets after the root setup actions
    // in the independent C# probe as well (PeerEconomyWorld.cs:39-40).
    if input["startedTeams"].as_bool().unwrap_or(false) {
        for row in input["ships"].as_array().unwrap() {
            world.set_wallet(
                row["id"].as_i64().unwrap() as i16,
                row["wallet"].as_i64().unwrap_or(0) as i32,
            );
        }
    }
    let registry_core = Arc::clone(&world.state.core);
    let registry_map_raw =
        std::fs::read(path.parent().unwrap().join(input["map"].as_str().unwrap())).unwrap();
    let registry_map = MissionMap::load(&File::parse(&registry_map_raw, false).unwrap()).unwrap();
    let count = input["sideCount"].as_i64().unwrap_or(2) as i32;
    let registry_options = BootOptions {
        teams: count,
        civ_ids: if count == 3 {
            vec![0, 1, 0]
        } else {
            vec![0, 1]
        },
        side_names: if count == 3 {
            vec![
                Some("Gold".into()),
                Some("Blue".into()),
                Some("Green".into()),
            ]
        } else {
            vec![Some("Gold".into()), Some("Blue".into())]
        },
        spawn_count: 0,
        initial_population: false,
        replace_stations: false,
        ..Default::default()
    };
    let mut registry_owner = Owner::new(20);
    let mut registry_projection = if input["session"].as_bool().unwrap_or(false) {
        let key = registry_owner
            .bring_up(population::boot(&registry_core, &registry_map, &registry_options).unwrap());
        registry_owner
            .world_mut(key)
            .unwrap()
            .object_ids
            .set_counter(world.object_counter());
        Some(
            allegiance_server::server::live::registry::Projection::adopt(
                &mut world,
                registry_owner.world_mut(key).unwrap(),
            ),
        )
    } else {
        None
    };
    let mut relay = session_output::Relay::new(path.parent().unwrap(), &input);
    if input["peerEconomy"].as_bool().unwrap_or(false) {
        for ship in input["ships"].as_array().unwrap() {
            let wire = ship["id"].as_i64().unwrap() as i16;
            if ship["freeSpawn"].as_bool().unwrap_or(false) {
                let id = world.state.actor(wire).unwrap().identity;
                let parts =
                    allegiance_server::server::live::session::Session::loadout(&world, wire);
                let ack = allegiance_server::wire::messages_001_035::BuyLoadoutAck::decode(&parts)
                    .unwrap();
                world.state.peer_economy.free.insert(
                    id,
                    ack.parts()
                        .map(|p| (p.part_id, p.amount, p.mount_id))
                        .collect(),
                );
            }
        }
        for pair in input["autoDonate"].as_array().into_iter().flatten() {
            assert!(world.set_auto_donate(
                pair[0].as_i64().unwrap() as i16,
                Some(pair[1].as_i64().unwrap() as i16)
            ));
        }
    }
    let mut teams = session_teams::Fixture::new(path.parent().unwrap(), &input);
    production_input::setup(&mut world, &input);
    production_input::fund(
        &mut world,
        &input,
        input["observeProduction"].as_bool().unwrap_or(false),
    );
    if let Some(t) = &mut teams {
        t.teams.synchronize(&mut t.join, &mut world, &session);
    }
    let mut rows = Vec::new();
    if input["automation"].as_bool().unwrap_or(false) {
        session.project_npcs(&world);
        for row in input["npcPolicies"].as_array().into_iter().flatten() {
            let wire = row["ship"].as_i64().unwrap() as i16;
            let actor = session
                .flight
                .actors
                .iter_mut()
                .find(|a| a.wire_id == wire)
                .unwrap();
            actor.npc.stay_docked = row["stay"].as_bool().unwrap_or(false);
            actor.npc.accepted.id = row["accepted"].as_i64().unwrap_or(-1) as i16;
        }
    }
    for row in input["wingmanAttacks"].as_array().into_iter().flatten() {
        let wire = row["ship"].as_i64().unwrap() as i16;
        assert!(world.set_wingman_attack(wire, row["target"].as_i64().unwrap() as i16));
        world
            .state
            .actors
            .iter_mut()
            .find(|a| a.wire_id == wire)
            .unwrap()
            .support
            .behaviour = row["behaviour"].as_i64().unwrap_or(0x22) as i32;
    }
    for row in input["pickupGoto"].as_array().into_iter().flatten() {
        let wire = row["ship"].as_i64().unwrap() as i16;
        let actor = world
            .state
            .actors
            .iter_mut()
            .find(|a| a.wire_id == wire)
            .unwrap();
        actor.support.job.goto = Some(allegiance_server::sim::jobs_support::Goto {
            kind: allegiance_server::sim::jobs_support::GotoKind::Waypoint,
            cluster: row["cluster"].as_i64().unwrap() as i16,
            position: vector(&row["position"]),
        });
        actor.support.slots.plan_changed();
    }
    let mut production_join =
        allegiance_server::session::join::JoinSession::new(Default::default());
    let mut killing_sources = Vec::new();
    for t in input["ticks"].as_array().unwrap() {
        for row in t["peerConnected"].as_array().into_iter().flatten() {
            session.set_connected(
                &mut world,
                row[0].as_u64().unwrap() as u32,
                row[1].as_bool().unwrap(),
            );
        }
        session.packets.clear();
        world.state.peer_economy.packets.clear();
        if let Some(t) = &mut teams {
            t.packets.clear();
            t.wire_packets.clear();
        }
        if let Some(host) = &mut world.state.host {
            host.packets.clear();
        }
        world.state.effects.clear();
        for p in t["detach"].as_array().into_iter().flatten() {
            session.release(&mut world, p.as_u64().unwrap() as u32);
        }
        for id in t["retire"].as_array().into_iter().flatten() {
            assert!(world.retire_ship(id.as_i64().unwrap() as i16));
        }
        if let Some(n) = t["objectCounter"].as_i64() {
            world.set_object_counter(n as i32);
        }
        for ship in t["spawn"].as_array().into_iter().flatten() {
            let now = world.stages.last_update;
            add_ship(&mut world, ship, now);
        }
        session_input::place(&mut world, t);

        for a in t["attach"].as_array().into_iter().flatten() {
            if let Some(t) = &mut teams {
                t.admit(
                    &mut world,
                    a["peer"].as_u64().unwrap() as u32,
                    a["ship"].as_i64().unwrap() as i16,
                    &session,
                );
            }
            assert!(session.attach(
                &mut world,
                a["peer"].as_u64().unwrap() as u32,
                a["ship"].as_i64().unwrap() as i16,
                1
            ));
        }
        for p in t["packets"].as_array().into_iter().flatten() {
            let raw = p["hex"].as_str().unwrap();
            let bytes: Vec<_> = (0..raw.len())
                .step_by(2)
                .map(|i| u8::from_str_radix(&raw[i..i + 2], 16).unwrap())
                .collect();
            if let Some(t) = &mut teams {
                t.packet(
                    &mut world,
                    p["peer"].as_u64().unwrap() as u32,
                    &bytes,
                    p["bot"].as_bool().unwrap_or(false),
                    &mut session,
                    rows.len() as u32,
                );
            }
            let now = world.stages.last_update;
            session.packet(
                &mut world,
                p["peer"].as_u64().unwrap() as u32,
                &bytes,
                now,
                rows.len() as u32,
                (now * 1000.0) as i64,
            );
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
        production_input::fund(
            &mut world,
            t,
            input["observeProduction"].as_bool().unwrap_or(false),
        );
        let mut launcher_results = launcher_input::step(&mut world, t);
        launcher_input::armament_step(&mut world, t, &mut launcher_results);
        for action in t["hostActions"].as_array().into_iter().flatten() {
            let ship = action["ship"].as_i64().unwrap() as i16;
            match action["kind"].as_str().unwrap() {
                "killStation" => {
                    let wire = action["station"].as_i64().unwrap() as i16;
                    let target = world
                        .state
                        .static_views()
                        .find(|s| s.kind == 1 && s.wire_id == wire)
                        .unwrap()
                        .identity;
                    assert_eq!(
                        world.state.receive(
                            target,
                            allegiance_server::sim::fire::Hit {
                                damage_type: 0,
                                amount: 1000000.0,
                                time: world.stages.last_update,
                                position1: Vector::ZERO,
                                position2: Vector::ZERO,
                                launcher: None,
                            }
                        ),
                        allegiance_server::sim::fire::DamageResult::Killed
                    );
                }
                "dock" => assert!(
                    world.dock_at(
                        ship,
                        action["station"].as_i64().unwrap() as i16,
                        world.stages.last_update
                    ),
                    "dock pose {:?} station {:?} time {} launch {}",
                    world.state.ship(ship).unwrap().position,
                    world.state.ship(ship).unwrap().station,
                    world.stages.last_update,
                    world.state.ship(ship).unwrap().last_launch
                ),
                "board" => assert!(world.board(
                    ship,
                    action["carrier"].as_i64().unwrap() as i16,
                    world.stages.last_update
                )),
                "removePart" => {
                    let mount = action["mount"].as_u64().unwrap() as u8;
                    let et = action["et"].as_i64().unwrap() as i16;
                    let identity = world.state.actor(ship).unwrap().identity;
                    let equipment = &mut world.state.ships.ship_mut(identity).unwrap().equipment;
                    let kind = equipment
                        .parts
                        .iter()
                        .find(|p| p.equipment as i16 == et && p.mount_id == mount)
                        .unwrap()
                        .equipment;
                    let part = equipment.try_remove_part(kind, mount).unwrap();
                    if let Some(free) = world.state.peer_economy.free.get_mut(&identity) {
                        free.retain(|&(p, _, m)| p != part.part_id || m != mount);
                    }
                }
                _ => panic!("host action"),
            }
        }
        world
            .update(f64::from_bits(
                u64::from_str_radix(t["nowBits"].as_str().unwrap(), 16).unwrap(),
            ))
            .unwrap();
        let now = world.stages.last_update;
        for hit in t["hitTreasures"].as_array().into_iter().flatten() {
            let wire = world
                .state
                .treasures
                .mission
                .sectors
                .iter()
                .flat_map(|s| s.treasures.iter())
                .filter(|t| t.alive)
                .nth(hit["index"].as_u64().unwrap() as usize)
                .unwrap()
                .data
                .object_id;
            assert!(world.recognize_treasure(hit["ship"].as_i64().unwrap() as i16, wire));
        }
        world.host_phase("rescues", now);
        world.host_phase("stationRescues", now);
        world.host_phase("treasurePickups", now);
        if input["automation"].as_bool().unwrap_or(false) {
            session.auto_launch(&mut world, now);
        }
        if let Some(projection) = &mut registry_projection {
            let outer = registry_owner.world_mut(world.state.key).unwrap();
            projection.refresh(&mut world, outer);
            for actor in &session.flight.actors {
                if let Some(peer) = actor.peer
                    && let Some(key) = session.binding(peer)
                {
                    projection.bind_peer(key, peer, outer);
                }
            }
        }
        let mut row = snapshot(&world, input["observeState"].as_bool().unwrap_or(false));
        if input["observeTravel"].as_bool().unwrap_or(false) {
            row["travelState"] = json!(world.state.actors.iter().filter(|a|world.state.ships.ship(a.identity).is_some_and(|s|s.pilot_type<10 && s.sector.is_some())).map(|a|json!({
                "ship":a.wire_id, "goto":a.support.job.goto.map(|g|json!({"cluster":g.cluster,"kind":if g.kind==allegiance_server::sim::jobs_support::GotoKind::Cluster {1}else{0},"position":g.position.0.map(f32::to_bits)})),
                "behaviour":a.support.behaviour,"cooldown":a.support.slots.check_cooldown
            })).collect::<Vec<_>>());
        }
        if input["automation"].as_bool().unwrap_or(false) {
            row["automationState"]=json!(world.state.actors.iter().filter(|a|world.state.ships.ship(a.identity).is_some_and(|s|s.pilot_type<10 && s.sector.is_some())).map(|a|json!({"ship":a.wire_id,"attack":a.support.job.attack.and_then(|id|world.state.wire_for_identity(id)),"acceptedAttack":a.support.job.accepted_attack.and_then(|id|world.state.wire_for_identity(id)),"stay":session.flight.actors.iter().find(|r|r.ship==a.identity).is_some_and(|r|r.npc.stay_docked)})).collect::<Vec<_>>());
            row["automationPackets"]=json!(session.packets.iter().chain(&world.state.peer_economy.packets).filter(|(_,b)|u16::from_le_bytes([b[2],b[3]])==23).map(|(p,b)|json!({"peer":p,"hex":b.iter().map(|x|format!("{x:02x}")).collect::<String>()})).collect::<Vec<_>>());
        }
        if input["observeProduction"].as_bool().unwrap_or(false) {
            allegiance_server::server::session_projection::npcs(&mut production_join, &mut world);
            row["productionJoin"]=json!(production_join.config().world.npcs.iter().map(|n|json!({"ship":n.id,"hull":n.hull_id,"side":n.side_id,"sector":n.sector_id,"station":n.station_id,"info":n.player_info.iter().map(|b|format!("{b:02x}")).collect::<String>()})).collect::<Vec<_>>());
            row["production"] = production_input::snapshot(&world);
            row["serverCounter"] = json!(world.server_ship_counter());
            row["productionPackets"]=json!(session.packets.iter().chain(&world.state.peer_economy.packets).filter(|(_,b)|matches!(u16::from_le_bytes([b[2],b[3]]),8|10|23|65|75|76|993)).map(|(p,b)|json!({"peer":p,"hex":b.iter().map(|x|format!("{x:02x}")).collect::<String>()})).collect::<Vec<_>>());
        }
        if input["observePickup"].as_bool().unwrap_or(false) {
            row["pickupState"] = json!(world.state.actors.iter().filter(|a|world.state.ships.ship(a.identity).is_some()).map(|a|json!({"ship":a.wire_id,"target":a.support.job.pickup.and_then(|id|world.state.wire_for_identity(id))})).collect::<Vec<_>>());
        }
        if input["commands"].as_bool().unwrap_or(false) {
            row["commandPackets"] = json!(session.packets.iter().chain(&world.state.peer_economy.packets)
                .map(|(peer, bytes)| json!({"peer":peer,"hex":bytes.iter().map(|b|format!("{b:02x}")).collect::<String>()})).collect::<Vec<_>>());
        }
        if input["peerEconomy"].as_bool().unwrap_or(false) {
            let packets=session.packets.iter().chain(&world.state.peer_economy.packets).filter(|(_,b)|matches!(u16::from_le_bytes([b[2],b[3]]),5|7|28|30|60|61|94|114|156|162|164)).map(|(peer,bytes)|json!({"peer":peer,"hex":bytes.iter().map(|b|format!("{b:02x}")).collect::<String>()})).collect::<Vec<_>>();
            let mut packets = packets;
            if let Some(t) = teams.as_ref().filter(|t| t.started) {
                let mut side: Vec<_> = t
                    .wire_packets
                    .iter()
                    .filter(|v| {
                        let raw = v["hex"].as_str().unwrap();
                        let fmid = u16::from_le_bytes([
                            u8::from_str_radix(&raw[4..6], 16).unwrap(),
                            u8::from_str_radix(&raw[6..8], 16).unwrap(),
                        ]);
                        matches!(fmid, 5 | 7 | 28 | 30 | 60 | 61 | 94 | 114 | 156 | 162 | 164)
                    })
                    .cloned()
                    .collect();
                side.append(&mut packets);
                packets = side;
            }
            row["economyPackets"] = json!(packets);
            row["paidHull"] = json!(
                world
                    .state
                    .actors
                    .iter()
                    .filter_map(|a| world
                        .state
                        .ships
                        .ship(a.identity)
                        .filter(|s| s.sector.is_some())
                        .map(|s| json!({"ship":a.wire_id,"value":s.refundable_hull})))
                    .collect::<Vec<_>>()
            );
            row["desired"]=json!(session.bindings().map(|(peer,key)|json!({"peer":peer,"parts":world.state.peer_economy.desired.get(&key.identity).cloned().unwrap_or_default().into_iter().map(|(p,_,_)|p).collect::<Vec<_>>()})).collect::<Vec<_>>());
        }
        if input["observeMissileSources"].as_bool().unwrap_or(false) {
            for effect in &world.state.effects {
                if let Effect::KillingSource { victim, source } = effect {
                    killing_sources.push(json!({"victim":world.state.wire_for_identity(*victim).unwrap(),"kind":source.kind,"source":source.source,
                        "weaponKind":source.weapon_kind,"type":source.damage_type,"time":format!("{:016x}",source.time.to_bits())}));
                }
            }
            killing_sources.sort_by_key(|s| s["victim"].as_i64().unwrap());
            row["killingSources"] = json!(killing_sources);
        }
        if input["observeLaunchers"].as_bool().unwrap_or(false) {
            row["armament"] = launcher_input::snapshot(&world);
            row["launcherResults"] = launcher_results;
            launcher_input::bodies(&world, &mut row);
        }
        if let Some(relay) = &mut relay {
            let packets = relay.snapshot(&world, &session, rows.len() as u32);
            if input["periodic"].as_bool().unwrap_or(false) {
                row["periodic"] = packets;
            } else {
                row["hitRelay"] = packets;
                row["outputBindings"] = relay.bindings();
            }
        }
        if let Some(t) = &mut teams {
            if t.started {
                row["sidePackets"] = json!(t.wire_packets);
            }
            row["teams"] = t.snapshot(&world);
        }
        if input["observeExports"].as_bool().unwrap_or(false) {
            // The host discovery latch (Server/DiscoveryLatch.cs): exports raised
            // once per (side, object) by the sweep's rise edges.
            row["exports"] = json!(world.state.exports.count());
            row["exportObjects"] = json!(world.state.exports.object_count());
        }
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
        if input["session"].as_bool().unwrap_or(false) {
            row["allocator"] = json!(world.object_counter());
            row["loadouts"] = json!(
                world
                    .state
                    .actors
                    .iter()
                    .filter(|a| world
                        .state
                        .ships
                        .ship(a.identity)
                        .is_some_and(|s| s.sector.is_some()))
                    .map(
                        |a| allegiance_server::server::live::session::Session::loadout(
                            &world, a.wire_id
                        )
                        .iter()
                        .map(|b| format!("{b:02x}"))
                        .collect::<String>()
                    )
                    .collect::<Vec<_>>()
            );
            let outer = registry_owner.world(world.state.key).unwrap();
            let mut registry:Vec<_>=[(allegiance_server::world::Kind::Ship,0),(allegiance_server::world::Kind::Station,1),(allegiance_server::world::Kind::Rock,5),(allegiance_server::world::Kind::Mine,6),(allegiance_server::world::Kind::Warp,7),(allegiance_server::world::Kind::Treasure,8)].into_iter().flat_map(|(kind,code)|outer.members(kind).map(move |(_,entity,_)|json!({"kind":code,"wire":entity.id,"sector":entity.sector.map(|i|outer.sectors[i].id),"peer":entity.peer}))).collect();
            registry.extend(
                world
                    .entities()
                    .filter(|e| {
                        e.kind == allegiance_server::server::live::registry::ObjectKind::Projectile
                    })
                    .map(|e| json!({"kind":2,"wire":e.wire,"sector":e.sector,"peer":null})),
            );
            registry.sort_by_key(|r| (r["kind"].as_i64().unwrap(), r["wire"].as_i64().unwrap()));
            row["registry"] = json!(registry);

            if let Some(host) = &world.state.host {
                row["killBonus"]=json!(world.state.actors.iter().filter(|a|world.state.ships.ship(a.identity).is_some_and(|s| s.sector.is_some())).map(|a|json!({"ship":a.wire_id,"value":world.state.experience.get(&a.identity).copied().unwrap_or(0.0).to_bits()})).collect::<Vec<_>>());
                row["killingHit"]=json!(world.state.actors.iter().filter(|a|a.killing_hit.kind!=0 && world.state.ships.ship(a.identity).is_some_and(|s| s.sector.is_some())).map(|a|json!({"ship":a.wire_id,"kind":a.killing_hit.kind,"type":a.killing_hit.damage_type,"time":format!("{:016x}",a.killing_hit.time.to_bits()),"source":a.killing_hit.source,"weaponKind":a.killing_hit.weapon_kind})).collect::<Vec<_>>());
                row["aftermath"]=json!(host.packets.iter().map(|(peer,bytes)|json!({"peer":peer,"hex":bytes.iter().map(|b|format!("{b:02x}")).collect::<String>()})).collect::<Vec<_>>());
                row["sideScores"]=json!(world.state.sides.iter().map(|s| {let c=host.sides.get(&s.id).copied().unwrap_or(allegiance_server::rules::loss::SideCounters {active:true,..Default::default()});json!({"side":s.id,"active":c.active,"kills":c.kills,"deaths":c.deaths,"ejections":c.ejections})}).collect::<Vec<_>>());
                row["scores"]=json!(host.peers.iter().map(|p|{let score=host.scores.get(&p.id).copied().unwrap_or_default();json!({"peer":p.id,"kills":score.kills,"deaths":score.deaths,"ejections":score.ejections,"assists":score.assists,"rescues":score.rescues,"playerKills":score.player_kills.to_bits(),"minerKills":score.miner_kills.to_bits(),"builderKills":score.builder_kills.to_bits(),"layerKills":score.layer_kills.to_bits(),"carrierKills":score.carrier_kills.to_bits(),"baseKills":score.base_kills.to_bits(),"baseCaptures":score.base_captures.to_bits(),"combatRating":score.combat_rating.to_bits()})}).collect::<Vec<_>>());
            }

            let mut views = allegiance_server::broadcast::events::World {
                ships: world
                    .state
                    .actors
                    .iter()
                    .filter(|a| {
                        world
                            .state
                            .ships
                            .ship(a.identity)
                            .is_some_and(|s| s.sector.is_some())
                    })
                    .map(|a| allegiance_server::broadcast::events::Ship::new(a.wire_id, a.identity))
                    .collect(),
                ..Default::default()
            };
            allegiance_server::server::live::projection::refresh(
                &world,
                &mut views,
                &mut Default::default(),
                rows.len() as u32,
                now,
                None,
            );
            row["wire"] = json!(
                views
                    .ships
                    .iter()
                    .map(|s| {
                        let msg = allegiance_server::wire::messages_167_200::ShipReset {
                            ship: allegiance_server::server::live::projection::record(&s.view.pose),
                            cookie: 0,
                        };
                        let mut bytes = [0u8; 52];
                        msg.encode(&mut bytes).unwrap();
                        bytes[4..51]
                            .iter()
                            .map(|b| format!("{b:02x}"))
                            .collect::<String>()
                    })
                    .collect::<Vec<_>>()
            );

            row["bindings"]=json!(session.flight.actors.iter().filter_map(|a|a.peer.map(|peer|json!({"peer":peer,"ship":session.binding(peer).and_then(|k|world.resolve_entity(k)).map(|e|e.wire)}))).collect::<Vec<_>>());
        }
        rows.push(row);
    }
    json!(rows)
}
