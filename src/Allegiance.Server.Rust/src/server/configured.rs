//! Ordinary configured mission boot, without an outbound fixture or C# process.
//! C# Server.Lifecycle.cs:87-91,1317-1340,1507-1718; native
//! Igc/missionigc.cpp:3127-3185,3269-3294,3734-3746.
pub mod dilation;
pub mod gate;
mod records;
pub mod social;
use super::{
    bootstrap::{StartupError, flag, number, text},
    world::ColdWorld,
};
use crate::{
    config::ResolvedConfig,
    data::{
        catalog_files,
        core_parts::{Ascii, F32, PartTail},
        file_map::BootWorld,
        net_random::NetRandom,
        population, topology,
    },
    session::join::{engine, world as j},
    session::logon::admission::MapRecord,
    sim::equipment::{Env, Ship},
    wire::{
        messages_001_035 as a, messages_070_112 as b, messages_113_166 as c, messages_167_200 as d,
    },
};
use std::{borrow::Cow, path::Path, sync::Arc};

fn err(e: impl std::fmt::Display) -> StartupError {
    StartupError(e.to_string())
}
fn name<const N: usize>(s: &str) -> [u8; N] {
    let mut out = [0; N];
    for (slot, ch) in out[..N - 1].iter_mut().zip(s.chars()) {
        *slot = u8::try_from(ch as u32).unwrap_or(b'?');
    }
    out
}
fn ascii<const N: usize>(s: &Ascii<N>) -> String {
    s.text()
}

fn palette(id: i16) -> [u32; 4] {
    let colors = [
        [188., 160., 0.],
        [0., 138., 217.],
        [156., 16., 102.],
        [50., 140., 20.],
        [255., 145., 145.],
        [50., 200., 125.],
    ];
    let c = colors[id as usize];
    [
        (c[0] / 255f32).to_bits(),
        (c[1] / 255f32).to_bits(),
        (c[2] / 255f32).to_bits(),
        1f32.to_bits(),
    ]
}

/// Server.MissionParams.cs:77-138 seeds the complete native params stand-in.
/// Native fsmission.cpp:217; Igc/igc.h:1284-1328. Wire H13 owns encoding.
fn params(config: &ResolvedConfig, boot: &BootWorld<'_>) -> Result<Vec<u8>, StartupError> {
    let g = &config.values["games"][0];
    let goals = &config.effective["games[0].resolvedGoals"];
    let mut p = c::MissionParams::decode_params(&[0; 252]).map_err(err)?;
    let b = &mut p.body;
    b.str_game_name = name(&text(g, "name", "game"));
    let core_name = Path::new(
        config.values["staticCore"]
            .as_str()
            .unwrap_or("PCore001.igc"),
    )
    .file_stem()
    .unwrap_or_default()
    .to_string_lossy();
    b.sz_igc_static_file = name(&core_name);
    b.str_game_password = name(&text(g, "password", ""));
    b.ver_igc_core = boot.core.version;
    for (bit, enabled) in [
        (c::MissionParams::BIT_OBJECT_MODEL_CREATED, true),
        (
            c::MissionParams::BIT_SQUAD_GAME,
            flag(g, "squadGame", false),
        ),
        (
            c::MissionParams::BIT_ALLOW_EMPTY_TEAMS,
            flag(g, "allowEmptyTeams", false),
        ),
        (
            c::MissionParams::BIT_ALLOW_FRIENDLY_FIRE,
            flag(g, "allowFriendlyFire", false),
        ),
        (
            c::MissionParams::BIT_ALLOW_ALLIED_VIZ,
            flag(g, "allowAlliedViz", false),
        ),
        (
            c::MissionParams::BIT_ALLOW_ALLIED_RIP,
            flag(g, "allowAlliedRip", false),
        ),
        (
            c::MissionParams::BIT_ALLOW_DEVELOPMENTS,
            flag(g, "allowDevelopments", true),
        ),
        (c::MissionParams::BIT_SCORES_COUNT, true),
        (c::MissionParams::BIT_ALLOW_JOINERS, true),
    ] {
        if enabled {
            b.bool_bitfields[(bit / 8) as usize] |= 1 << (bit % 8);
        }
    }
    b.n_teams = boot.sides.len() as i16;
    b.i_min_rank = -1;
    b.i_max_rank = 1000;
    b.n_min_players_per_team = number(g, "minPlayersPerTeam", 1.).clamp(0., 255.) as u8;
    b.n_max_players_per_team = number(g, "maxPlayersPerTeam", 100.).clamp(0., 255.) as u8;
    b.i_max_imbalance = number(g, "maxTeamImbalance", 32766.) as i16;
    b.i_lives = number(g, "lives", 32767.) as i16;
    b.f_goal_team_money = number(goals, "teamMoney", 0.) as f32;
    b.dt_game_length = number(goals, "gameLengthSeconds", 0.) as f32;
    b.conquest_percentage = number(goals, "conquestPercentage", 0.) as i16;
    b.territory_percentage = number(goals, "territoryPercentage", 100.) as i16;
    b.artifacts_percentage = 100;
    b.goal_flags_count = number(goals, "flags", 0.) as i16;
    b.goal_artifacts_count = number(goals, "artifacts", 0.) as i16;
    b.goal_team_kills = number(goals, "teamKills", 0.) as i16;
    for (i, side) in boot.sides.iter().enumerate() {
        b.rg_civ_id[2 * i..2 * i + 2]
            .copy_from_slice(&side.civilization.civilization_id.to_le_bytes());
    }
    b.tsi_player_start = 1;
    b.tsi_neutral_start = 1;
    b.tsi_player_regenerate = 1;
    b.tsi_neutral_regenerate = 1;
    b.f_starting_money = 1.;
    b.n_player_sector_asteroids = 20;
    b.n_neutral_sector_asteroids = 20;
    b.n_neutral_sector_treasures = 5;
    b.n_player_sector_mineable_asteroids = 2;
    b.n_neutral_sector_mineable_asteroids = 4;
    b.n_player_sector_special_asteroids = 1;
    b.n_neutral_sector_special_asteroids = 1;
    b.n_initial_miners_per_team = 1;
    b.n_max_drones_per_team = 4;
    b.n_total_max_players_per_game = 32767;
    let mut bytes = vec![0; 256];
    p.encode(&mut bytes).map_err(err)?;
    Ok(bytes[4..].to_vec())
}

/// ServerShipUpdate.FromModel:114-178; native shipIGC.cpp:3113-3115.
fn fresh(
    hull: &crate::data::core_parts::Hull,
    core: &crate::data::catalog::StaticCore,
    ga: Option<&[F32; 25]>,
) -> Vec<u8> {
    let eq = Ship::new(
        hull.clone(),
        Env::new(&core.constants.float_constants, ga),
        0.,
    );
    let mut pose = crate::broadcast::pose::Ship::new(0, 0).pose;
    pose.ammo = if hull.max_ammo > 0 { 1. } else { 0. };
    pose.energy = if eq.effective_max_energy() > 0. {
        eq.energy / eq.effective_max_energy()
    } else {
        0.
    };
    let mut bytes = vec![0; 52];
    d::ShipReset {
        ship: super::live::projection::record(&pose),
        cookie: 0,
    }
    .encode(&mut bytes)
    .expect("fresh ship pose");
    bytes[4..51].to_vec()
}
/// C# Server.ShipCommands.cs:3295-3354 is the default peer loadout policy.
/// This is a C# port policy, distinct from native drone preferred hardware.
fn loadout(
    hull: &crate::data::core_parts::Hull,
    core: &crate::data::catalog::StaticCore,
) -> Vec<u8> {
    let mut eq = Ship::new(
        hull.clone(),
        Env::new(&core.constants.float_constants, None),
        0.,
    );
    let mut candidates = core
        .parts
        .rows()
        .iter()
        .filter_map(|part| match &part.type_ {
            PartTail::Weapon(w)
                if w.dispersion.value() == 0.
                    && core
                        .projectiles
                        .get(w.projectile_type_id)
                        .is_some_and(|p| p.power.value() > 0.) =>
            {
                Some((part, w))
            }
            _ => None,
        })
        .collect::<Vec<_>>();
    candidates.sort_by(|a, b| {
        a.1.energy_per_shot
            .value()
            .total_cmp(&b.1.energy_per_shot.value())
    });
    for (mount, hp) in hull
        .hardpoints
        .iter()
        .enumerate()
        .filter(|(_, hp)| hp.fixed)
    {
        if let Some((part, _)) = candidates
            .iter()
            .find(|(p, _)| hp.part_mask.0 & p.part_mask.0 == p.part_mask.0)
        {
            eq.mount_part(part, i16::MAX.into(), mount as u8, 240);
        }
    }
    let parts = eq
        .parts
        .iter()
        .map(|p| a::ExpandedPartData {
            part_id: p.part_id,
            amount: p.amount,
            mount_id: p.mount_id,
            fraction_mounted: 240,
        })
        .collect::<Vec<_>>();
    let mut bytes = vec![0; a::BuyLoadoutAck::FIXED_SIZE + 2 + 6 * parts.len()];
    let n = a::BuyLoadoutAck::from_parts(hull.hull_id, &parts, false, false)
        .encode(&mut bytes)
        .expect("fresh loadout");
    bytes.truncate(n);
    bytes
}

/// Boot H23 once for the immutable admission view. Runtime H24 replays the same
/// cold inputs/seed before binding. No probe JSON or encoded catalog is read.
/// C# Server.Lifecycle.cs:1317-1340,1696-1718; native missionigc.cpp:3269-3294.
pub fn join(config: &ResolvedConfig, cold: &[ColdWorld]) -> Result<engine::Config, StartupError> {
    if cold.is_empty() {
        return Ok(engine::Config::default());
    }
    if cold.len() != 1 {
        return Err(StartupError(
            "unsupported setting ServerConfig.Games: one configured mission is currently supported"
                .into(),
        ));
    }
    let input = &cold[0];
    let mut rng = NetRandom::new(input.options.population.mission_seed);
    let seed = topology::select_seed(
        input.options.population.rotation_seed,
        input.options.population.seed,
        Some(&mut rng),
        || unreachable!(),
    );
    let mut map_rng = NetRandom::new(seed);
    let boot = population::boot_with(
        &input.core,
        &input.map,
        &input.options,
        &mut map_rng,
        &mut rng,
    )
    .map_err(err)?;
    let mut live = super::live::LiveWorld::from_boot(
        crate::world::WorldKey {
            cookie: 1,
            incarnation: 1,
        },
        &boot,
        Arc::clone(&input.core),
        0.,
        rng,
    )?;
    live.seed_starting_visibility();
    let views = live.state.static_views().collect::<Vec<_>>();
    let seen = |kind, id| {
        views
            .iter()
            .find(|s| s.kind == kind && s.wire_id == id)
            .map_or([false; 6], |s| s.seen)
    };
    let mut world = j::World {
        seed: i64::from(input.options.population.mission_seed),
        static_core: Path::new(
            config.values["staticCore"]
                .as_str()
                .unwrap_or("PCore001.igc"),
        )
        .file_stem()
        .unwrap_or_default()
        .to_string_lossy()
        .into_owned(),
        core_version: input.core.version,
        params: params(config, &boot)?,
        ..Default::default()
    };
    for side in &boot.sides {
        let engine = &live
            .state
            .research
            .iter()
            .find(|r| r.side == side.id)
            .expect("side research")
            .engine;
        world.sides.push(j::Side {
            id: side.id,
            civ_id: side.civilization.civilization_id,
            name: side.name.unwrap_or("").to_owned(),
            color_bits: palette(side.id),
            development_techs: side.development_techs.0.to_vec(),
            initial_techs: side.initial_techs.0.to_vec(),
            buckets: engine.cfg.buckets[..engine.cfg.bucket_count]
                .iter()
                .map(|b| j::Bucket {
                    id: b.id,
                    money: b.invested_money as i32,
                    time_ms: b.invested_ms as u32,
                })
                .collect(),
        });
    }
    for sector in &boot.sectors {
        let s = &sector.data;
        world.sectors.push(j::Sector {
            id: s.cluster_id,
            name: ascii(&s.name),
            home_sector: s.home_sector,
            payload: records::cluster(s),
            warps: sector
                .warps
                .iter()
                .map(|&i| {
                    let d = &boot.warps[i].data;
                    j::Warp {
                        warp_id: d.warp_id,
                        cluster_id: d.cluster_id,
                        destination_id: d.destination_id,
                        seen: seen(7, d.warp_id),
                        payload: records::warp(d),
                    }
                })
                .collect(),
            asteroids: sector
                .rocks
                .iter()
                .map(|&i| {
                    let d = &boot.map.asteroids[i];
                    j::Asteroid {
                        asteroid_id: d.asteroid_id,
                        cluster_id: d.cluster_id,
                        seen: seen(5, d.asteroid_id),
                        payload: records::asteroid(d),
                        building_effect: None,
                    }
                })
                .collect(),
            stations: sector
                .runtime_stations
                .iter()
                .map(|&i| {
                    let d = &boot.stations[i].data;
                    j::Station {
                        station_id: d.station_id,
                        type_id: d.station_type_id,
                        side_id: d.side_id,
                        cluster_id: d.cluster_id,
                        seen: seen(1, d.station_id),
                        restart: input
                            .core
                            .stations
                            .get(d.station_type_id)
                            .expect("station type")
                            .sabm_capabilities
                            .0
                            & 4
                            != 0,
                        payload: records::station(d),
                    }
                })
                .collect(),
        });
    }
    let clusters = boot
        .sectors
        .iter()
        .map(|s| d::ClusterEntry {
            id: s.data.cluster_id,
            home_sector: s.data.home_sector,
        })
        .collect::<Vec<_>>();
    let edges = boot
        .sectors
        .iter()
        .flat_map(|s| s.warps.iter().map(|&i| &boot.warps[i]))
        .filter_map(|w| {
            w.destination.map(|i| d::WarpEdge {
                source_cluster_id: w.data.cluster_id,
                dest_cluster_id: boot.sectors[i].data.cluster_id,
            })
        })
        .collect::<Vec<_>>();
    world.cluster_info = vec![0; d::ClusterInfo::FIXED_SIZE];
    d::ClusterInfo::from_lists(&clusters, &edges)
        .map_err(err)?
        .encode(&mut world.cluster_info)
        .map_err(err)?;
    let ranks = catalog_files::load_ranks(&input.art_path.join("ranks.txt"))?;
    let mut rank_bytes = vec![0; ranks.len() * a::RankInfoEntry::SIZE];
    for (i, r) in ranks.iter().enumerate() {
        a::RankInfoEntry {
            required_ranking: 0,
            civ: -1,
            rank: r.rank,
            rank_name: name(&r.name),
        }
        .encode(&mut rank_bytes[i * a::RankInfoEntry::SIZE..])
        .map_err(err)?;
    }
    world.rank_info = vec![0; a::RankInfo::FIXED_SIZE + rank_bytes.len()];
    a::RankInfo {
        count: ranks.len() as i16,
        ranks: Some(Cow::Borrowed(&rank_bytes)),
    }
    .encode(&mut world.rank_info)
    .map_err(err)?;
    if !input.core.treasure_sets.rows().is_empty() {
        let sets = input.core.treasure_sets.rows();
        let mut blob = vec![0; sets.len() * b::TreasureSetRecord::SIZE];
        for (i, s) in sets.iter().enumerate() {
            b::TreasureSetRecord {
                name: name(&s.name.text()),
                treasure_set_id: s.treasure_set_id,
                count: s.entries.len() as i16,
                b_zone_only: s.bzone_only,
            }
            .encode(&mut blob[i * b::TreasureSetRecord::SIZE..])
            .map_err(err)?;
        }
        let mut bytes = vec![0; b::TreasureSets::FIXED_SIZE + blob.len()];
        b::TreasureSets {
            body: b::TreasureSetsBody {
                c_treasure_sets: sets.len() as i16,
                sets: Some(Cow::Borrowed(&blob)),
            },
        }
        .encode(&mut bytes)
        .map_err(err)?;
        world.treasure_sets = Some(bytes);
    }
    let pop = boot.population.as_ref().expect("H23 population");
    let mut conquest = [0; 6];
    let mut territory = [0; 6];
    conquest[..pop.conquest.len()].copy_from_slice(&pop.conquest);
    territory[..pop.territory.len()].copy_from_slice(&pop.territory);
    world.game_state = vec![0; c::GameState::FIXED_SIZE];
    c::GameState {
        conquest,
        territory,
        n_flags: [0; 6],
        n_artifacts: [0; 6],
    }
    .encode(&mut world.game_state)
    .map_err(err)?;
    world.hulls = input
        .core
        .hulls
        .rows()
        .iter()
        .map(|h| j::Hull {
            id: h.hull_id,
            name: ascii(&h.name),
            fresh_update: fresh(h, &input.core, None),
        })
        .collect();
    world.hulls.sort_by_key(|h| h.id);
    if let Some(h) = world.spawn_hull() {
        let id = h.id;
        let hull = input.core.hulls.get(id).unwrap();
        world.spawn_hull_id = Some(id);
        world.fresh_loadout = Some((id, loadout(hull, &input.core)));
        for side in &boot.sides {
            world.fresh_updates.push((
                side.id,
                fresh(
                    hull,
                    &input.core,
                    Some(&side.civilization.gas_base_attributes),
                ),
            ));
        }
    }
    for spawn in &boot.initial_spawns {
        world.npcs.push(j::Npc {
            id: spawn.id,
            hull_id: spawn.hull_id,
            side_id: spawn.side_id,
            sector_id: boot.sectors[spawn.sector].data.cluster_id,
            station_id: spawn.station_id.unwrap_or(-1),
            player_info: crate::session::join::burst::player_info(
                &spawn.name,
                spawn.side_id,
                spawn.id,
                spawn.pilot_type,
                spawn.drone_type_id,
                0.,
                0,
                0,
                0,
                0,
            ),
        });
    }
    super::briefing::populate(&mut world, &input.core)?;
    let g = &config.values["games"][0];
    let mission = engine::Mission {
        cookie: 1,
        over: false,
        password: text(g, "password", ""),
        stage: 0,
        sides: world.sides.clone(),
        squad_game: flag(g, "squadGame", false),
        max_players_per_team: number(g, "maxPlayersPerTeam", 100.) as i32,
        max_team_imbalance: number(g, "maxTeamImbalance", 32766.) as i32,
        lock_sides: false,
        require_invitation: false,
        allow_defections: flag(g, "allowDefections", false),
        invited: Vec::new(),
    };
    let maps = catalog_files::load_maps(&input.art_path.join("maps.txt"))?
        .into_iter()
        .map(|m| MapRecord {
            file_name: m.file_name,
            friendly_name: m.friendly_name,
            teams: m.teams,
        })
        .collect();
    Ok(engine::Config {
        world,
        missions: vec![mission],
        maps,
        side_select_auto_seat_seconds: number(&config.values, "sideSelectAutoSeatSeconds", 0.),
        quick_play_balance: flag(&config.values, "quickPlayBalance", false),
        ..Default::default()
    })
}
