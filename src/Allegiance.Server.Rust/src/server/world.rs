//! Cold loading and the serial H24/H36 clock boundary.
//! C# Server.Lifecycle.cs:87-91,1507-1684; Mission.Update/Sector.Update;
//! status-gate projection: Server.ShipStatusGate.cs:109-122,367 and
//! Server.SideDeparture.cs:61-64 (the same setting on boot and rotation).
//! native Igc/missionigc.cpp:3127-3185,3269-3294.
use super::bootstrap::{StartupError, flag, text};
use crate::{
    config::ResolvedConfig,
    data::{
        catalog::{MissionMap, StaticCore},
        file_map::BootOptions,
        igc::File,
        net_random::NetRandom,
        population, topology,
    },
    tick::Owner,
    world::{Stage, WorldKey},
};
use std::{fs, path::Path, sync::Arc};

pub struct ColdWorld {
    pub core: Arc<StaticCore>,
    pub art_path: std::path::PathBuf,
    pub map: MissionMap,
    pub options: BootOptions,
    pub native_ship_phases: bool,
    pub native_goto: bool,
    pub friendly_fire: bool,
    pub crowding: bool,
    pub ship_status_change_gate: bool,
    pub treasure_regen_sets: [i16; 2],
}
impl ColdWorld {
    pub fn core(config: &ResolvedConfig, root: &Path) -> Result<Arc<StaticCore>, StartupError> {
        let art = root.join(text(&config.values, "artPath", ""));
        let core_bytes = fs::read(art.join(text(&config.values, "staticCore", "PCore001.igc")))
            .map_err(|_| StartupError("static core unavailable under configured artPath".into()))?;
        let core = Arc::new(
            StaticCore::load(
                &File::parse(
                    &core_bytes,
                    flag(&config.values, "staticCoreEncrypted", false),
                )
                .map_err(|e| StartupError(e.to_string()))?,
            )
            .map_err(|e| StartupError(e.to_string()))?,
        );
        Ok(core)
    }
    pub fn load(config: &ResolvedConfig, root: &Path) -> Result<Vec<Self>, StartupError> {
        Self::load_with(config, root, false)
    }
    /// Ordinary boot retains benchmark entropy and resolves the maps catalog.
    /// Server.Lifecycle.cs:78,1427-1436,1503-1524,1550-1586.
    pub fn load_configured(
        config: &ResolvedConfig,
        root: &Path,
    ) -> Result<Vec<Self>, StartupError> {
        Self::load_with(config, root, true)
    }
    fn load_with(
        config: &ResolvedConfig,
        root: &Path,
        ordinary: bool,
    ) -> Result<Vec<Self>, StartupError> {
        let core = Self::core(config, root)?;
        let art = root.join(text(&config.values, "artPath", ""));
        let maps = crate::data::catalog_files::load_maps(&art.join("maps.txt"))?;
        let entropy = || -> Result<i32, StartupError> {
            use std::io::Read;
            let mut bytes = [0; 4];
            fs::File::open("/dev/urandom")?.read_exact(&mut bytes)?;
            Ok(i32::from_ne_bytes(bytes) & i32::MAX)
        };
        let mission_seed = if ordinary {
            config.values["benchmarkSeed"]
                .as_i64()
                .map(|v| v as i32)
                .map_or_else(entropy, Ok)?
        } else {
            20261207
        };
        config.values["games"]
            .as_array()
            .into_iter()
            .flatten()
            .enumerate()
            .map(|(index, game)| {
                let name = game["map"].as_str().unwrap_or("");
                let map = if !game["mapGen"].is_null() {
                    MissionMap::default()
                } else {
                    let name = if ordinary {crate::data::catalog_files::resolve_map(&maps, name, game["teams"].as_i64().unwrap_or(2) as i32)} else {name.to_owned()};
                    let bytes = fs::read(art.join(name)).map_err(|_| {
                        StartupError("configured map unavailable under artPath".into())
                    })?;
                    MissionMap::load(
                        &File::parse(&bytes, false).map_err(|e| StartupError(e.to_string()))?,
                    )
                    .map_err(|e| StartupError(e.to_string()))?
                };
                let civ_seed = if ordinary {
                    game["civSeed"].as_i64().map(|v|v as i32).map_or_else(entropy, Ok)?
                } else {20261207};
                let mut options = BootOptions::from_resolved(config, index, 1, civ_seed, None)
                    .map_err(|e| StartupError(e.to_string()))?;
                if ordinary { options.population.mission_seed = mission_seed; }
                if flag(&config.values, "sim.nativeCollisionQueue", false) {
                    return Err(StartupError("unsupported ServerConfig.Sim.NativeCollisionQueue: live H39/H42 queue adapters are incomplete".into()));
                }
                Ok(Self {
                    core: Arc::clone(&core),
                    art_path: art.clone(),
                    map,
                    options,
                    native_ship_phases: flag(&config.values,"sim.nativeShipPhases",false),
                    native_goto: config.effective.get("sim.nativeGotoPlan").and_then(|v|v.as_bool()).unwrap_or(true),
                    ship_status_change_gate: config.effective.get("broadcast.shipStatusChangeGate").and_then(|v|v.as_bool()).unwrap_or(true),
                    crowding: text(&config.values,"sim.crowdingPenalty","native")!="off",
                    friendly_fire: game["allowFriendlyFire"].as_bool().unwrap_or(false),
                    treasure_regen_sets:[game["treasure"]["playerRegenerateSet"].as_i64().unwrap_or(1) as i16,game["treasure"]["neutralRegenerateSet"].as_i64().unwrap_or(1) as i16],
                })
            })
            .collect()
    }
}

pub struct RuntimeWorld {
    pub key: WorldKey,
    pub live: super::live::LiveWorld,
    pub registry: super::live::registry::Projection,
    pub session: super::live::session::Session,
}
pub fn boot<'a>(
    owner: &mut Owner<'a>,
    cold: &'a [ColdWorld],
) -> Result<Vec<RuntimeWorld>, StartupError> {
    cold.iter()
        .map(|input| {
            // H23's mission stream survives cold population into live updates.
            // C# Server.Lifecycle.cs:1580-1586,1658-1684; native missionigc.cpp:3269-3294.
            let mut random = NetRandom::new(input.options.population.mission_seed);
            let seed = topology::select_seed(
                input.options.population.rotation_seed,
                input.options.population.seed,
                Some(&mut random),
                || unreachable!("mission stream"),
            );
            let mut map_random = NetRandom::new(seed);
            let boot = population::boot_with(
                &input.core,
                &input.map,
                &input.options,
                &mut map_random,
                &mut random,
            )
            .map_err(|e| StartupError(e.to_string()))?;
            let key = owner.bring_up(boot);
            owner.world_mut(key).unwrap().stage = Stage::Started;
            let world = owner.world(key).expect("just booted world");
            let mut live = super::live::LiveWorld::from_boot(
                key,
                &world.boot,
                Arc::clone(&input.core),
                owner.now,
                random,
            )?;
            live.set_server_ship_allocator(owner.ship_ids.counter(), &[]);
            live.load_weapon_geometry(&input.art_path)?;
            // C# Server.Lifecycle.cs:1648-1655 resolves the flags once per incarnation.
            live.stages.native_ship_phases = input.native_ship_phases;
            live.state.native_goto = input.native_goto;
            live.set_friendly_fire(input.friendly_fire);
            live.state.crowding = input.crowding;
            live.state.ship_status_change_gate = input.ship_status_change_gate;
            live.state.treasures.mission.params.player_regen_set = input.treasure_regen_sets[0];
            live.state.treasures.mission.params.neutral_regen_set = input.treasure_regen_sets[1];
            let registry = super::live::registry::Projection::adopt(
                &mut live,
                owner.world_mut(key).expect("booted incarnation"),
            );
            Ok(RuntimeWorld {
                key,
                live,
                registry,
                session: Default::default(),
            })
        })
        .collect()
}

/// Rebuild an incarnation through H23 after H52B has selected the next match.
/// The old world is quiescent and its peer projections have been retired.
/// C# Server.Lobby.cs:713-770; native fsmission.cpp:3490-3527.
pub fn rotate<'a>(
    owner: &mut Owner<'a>,
    old: &RuntimeWorld,
    input: &'a ColdWorld,
    selection: &crate::rules::rotation::Selection,
) -> Result<RuntimeWorld, StartupError> {
    prepare_rotation(owner, old, input, selection)?.commit(owner, old.key)
}

/// All fallible assembly, artwork and session work completes before the old
/// world or its peer projections change (Server.Lobby.cs:713-770).
pub struct PreparedRotation<'a> {
    boot: crate::data::file_map::BootWorld<'a>,
    pub world: RuntimeWorld,
    pub next_ship_id: i32,
}
impl<'a> PreparedRotation<'a> {
    /// The serial owner cannot change between prepare and commit. After these
    /// guards, H24's rotate/adopt operations are infallible; no I/O occurs here.
    pub fn commit(
        mut self,
        owner: &mut Owner<'a>,
        old: WorldKey,
    ) -> Result<RuntimeWorld, StartupError> {
        if owner.shutdown || owner.world(old).is_none() {
            return Err(StartupError("rotation owner changed before commit".into()));
        }
        let handles: Vec<_> = owner
            .world(old)
            .unwrap()
            .members(crate::world::Kind::Ship)
            .map(|(h, _, _)| h)
            .collect();
        for h in handles {
            let entity = owner.world_mut(old).unwrap().get_mut(h).unwrap();
            entity.peer = None;
            let (id, in_sector) = (entity.id, entity.sector.is_some());
            if in_sector && !owner.ship_ids.is_live(id) {
                owner.ship_ids.retain(id);
            }
        }
        let key = owner
            .rotate(old, self.boot)
            .expect("validated serial rotation");
        assert_eq!(key, self.world.key, "single live mission incarnation");
        self.world.registry = super::live::registry::Projection::adopt(
            &mut self.world.live,
            owner.world_mut(key).unwrap(),
        );
        self.world
            .registry
            .session_peers(&self.world.session, owner.world_mut(key).unwrap());
        Ok(self.world)
    }
}

pub fn prepare_rotation<'a>(
    owner: &Owner<'a>,
    old: &RuntimeWorld,
    input: &'a ColdWorld,
    selection: &crate::rules::rotation::Selection,
) -> Result<PreparedRotation<'a>, StartupError> {
    // Ordinary admission supports exactly one canonical live mission. Its
    // successor is the next H24 incarnation; no other world can interleave.
    if owner.shutdown || owner.missions().len() != 1 || owner.world(old.key).is_none() {
        return Err(StartupError(
            "rotation requires the canonical live mission".into(),
        ));
    }
    let key = WorldKey {
        cookie: old.key.cookie,
        incarnation: old
            .key
            .incarnation
            .checked_add(1)
            .ok_or_else(|| StartupError("world incarnation exhausted".into()))?,
    };
    let mut random = old.live.state.random.clone();
    let seed = match selection.map_seed {
        Some(seed) => seed,
        // Random.Next(), not Next(Int32.MaxValue): the typed draw and
        // occasional last-bit difference are observable (Lifecycle.cs:1662).
        None => random.next_i32(),
    };
    let mut map_random = NetRandom::new(seed);
    // The normal-game fixture is a fixed map/civ/home policy. H23 can retain
    // the same immutable configuration while H52B advances its own selection
    // counters and the mission RNG continues. Varying-config rotation needs
    // a retained configuration arena, outside this fixed-fixture boundary.
    if selection.swapped
        || selection
            .civ_ids
            .iter()
            .map(|&id| i32::from(id))
            .collect::<Vec<_>>()
            != input.options.civ_ids
    {
        return Err(StartupError(
            "normal-game rotation changed its fixed civ/home configuration".into(),
        ));
    }
    let mut boot = population::boot_with(
        &input.core,
        &input.map,
        &input.options,
        &mut map_random,
        &mut random,
    )
    .map_err(|e| StartupError(e.to_string()))?;
    // H24 assigns initial NPC ids at installation. Plan the same allocation
    // against the post-retirement liveness without changing the live counter.
    let retired: Vec<_> = owner
        .world(old.key)
        .unwrap()
        .members(crate::world::Kind::Ship)
        .filter(|(_, e, _)| e.sector.is_some())
        .map(|(_, e, _)| e.id)
        .collect();
    let mut ids = crate::world::ids::WireIds::new(owner.ship_ids.counter());
    for raw in 0..=u16::MAX {
        let id = raw as i16;
        if owner.ship_ids.is_live(id) && !retired.contains(&id) {
            ids.retain(id);
        }
    }
    for spawn in &mut boot.initial_spawns {
        spawn.id = ids.allocate();
        if spawn.station_id.is_none() {
            ids.retain(spawn.id);
        }
    }
    let mut live =
        super::live::LiveWorld::from_boot(key, &boot, Arc::clone(&input.core), owner.now, random)?;
    live.load_weapon_geometry(&input.art_path)?;
    live.stages.native_ship_phases = input.native_ship_phases;
    live.stages.stage = Stage::NotStarted;
    live.state.ships.started = false;
    live.state.native_goto = input.native_goto;
    live.state.crowding = input.crowding;
    live.state.ship_status_change_gate = input.ship_status_change_gate;
    live.set_friendly_fire(input.friendly_fire);
    // Same mission seed and lives as initial assembly (Lifecycle.cs:1564-1567,
    // 1644-1648); rotation must not revert to fixture defaults.
    live.state.host = Some(old.live.state.host.as_ref().map_or_else(
        || super::live::death::Host::new(input.options.population.mission_seed, 32767),
        super::live::death::Host::successor,
    ));
    live.state.treasures.mission.params.player_regen_set = input.treasure_regen_sets[0];
    live.state.treasures.mission.params.neutral_regen_set = input.treasure_regen_sets[1];
    Ok(PreparedRotation {
        next_ship_id: ids.counter(),
        boot,
        world: RuntimeWorld {
            key,
            live,
            registry: Default::default(),
            session: Default::default(),
        },
    })
}
