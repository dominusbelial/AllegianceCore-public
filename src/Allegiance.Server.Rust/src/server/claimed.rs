//! Claimed games enter the same resolved-config assembly as ordinary Games.
//! C# PlayerGameProvisioning.cs:64-176, Server.Provisioning.cs:59-152;
//! native lobby/client.cpp:390-465, FedSrv.CPP:234-245, Igc/igc.h:1339-1506.
use super::{Bootstrap, Settings, StartupError, bootstrap::text};
use crate::{
    config::{self, Inputs},
    service::results::ClaimedGame,
    wire::messages_113_166::MissionParams,
};
use base64::Engine;
use serde_json::json;
use std::{collections::BTreeMap, path::Path};

/// Cold inputs remain borrowed by H24 until process drain. A linked sequence
/// retains failed assemblies too, allowing retries without leaking or unsafe code.
pub struct Retained {
    pub boot: Bootstrap,
    pub next: std::cell::OnceCell<Box<Retained>>,
}

/// Player-created missions alone are reaped after ten empty simulation
/// seconds. Pending side selection and connected players both hold the world.
/// C# Server.Periodic.cs:80-91; native FedSrv.CPP:7871-7910.
pub fn no_shows(created_at: f64, now: f64, pending: usize, players: usize) -> bool {
    pending == 0 && players == 0 && now - created_at > 10.0
}

fn fail(why: &str) -> StartupError {
    StartupError(format!("claimed game refused: {why}"))
}
fn string(bytes: &[u8]) -> String {
    bytes.iter().map(|&b| char::from(b)).collect()
}

/// The client leg of MissionParamsMsg.Invalid, including the C# finite/range
/// hardening (era policy). Wire decoding and all world rules stay in their owners.
pub fn validate(p: &MissionParams) -> Result<(), StartupError> {
    let b = &p.body;
    let invalid = !(2..=6).contains(&b.n_teams)
        || !(1..=100).contains(&b.n_max_players_per_team)
        || b.n_min_players_per_team == 0
        || b.n_min_players_per_team > b.n_max_players_per_team
        || b.n_total_max_players_per_game < 1
        || b.n_initial_miners_per_team > b.n_max_drones_per_team
        || b.n_max_drones_per_team > 10
        || b.n_neutral_sector_special_asteroids > 9
        || b.n_player_sector_special_asteroids > 9
        || b.n_neutral_sector_mineable_asteroids > 9
        || b.n_player_sector_mineable_asteroids > 9
        || b.n_neutral_sector_treasures > 20
        || b.n_player_sector_treasures > 20
        || b.n_neutral_sector_asteroids > 40
        || b.n_player_sector_asteroids > 40
        || !(0..=100).contains(&b.goal_artifacts_count)
        || !(0..=100).contains(&b.goal_flags_count)
        || !(0.0..=9.0).contains(&b.f_he3_density)
        || !(0.0..=9.0).contains(&b.f_goal_team_money)
        || !(0.0..=9.0).contains(&b.f_starting_money)
        || !b.dt_game_length.is_finite()
        || !(0.0..=86400.0).contains(&b.dt_game_length)
        || !b.f_start_countdown.is_finite()
        || !b.f_restart_countdown.is_finite()
        || !b.n_player_sector_treasure_rate.is_finite()
        || b.n_player_sector_treasure_rate > 0.01
        || !b.n_neutral_sector_treasure_rate.is_finite()
        || b.n_neutral_sector_treasure_rate > 0.01
        || p.bit(MissionParams::BIT_AUTO_RESTART)
        || (p.bit(MissionParams::BIT_OBJECT_MODEL_CREATED) && p.bit(MissionParams::BIT_CLUB_GAME))
        || p.str_game_name().len() >= 65
        || p.sz_igc_static_file().len() >= 13
        || p.sz_custom_map_file().len() >= 13
        || p.str_game_password().len() >= 17
        || (b.conquest_percentage != 0 && p.bit(MissionParams::BIT_INVULNERABLE_STATIONS))
        || (b.f_goal_team_money != 0. && !p.bit(MissionParams::BIT_ALLOW_DEVELOPMENTS))
        || (b.territory_percentage != 100
            && (b.mm_map_type == 6 || (b.n_teams == 2 && matches!(b.mm_map_type, 0 | 1))))
        || !(0..=14).contains(&b.mm_map_type)
        || (b.mm_map_type == 3 && b.n_teams < 3)
        || (b.mm_map_type == 13 && b.n_teams != 2)
        || (b.conquest_percentage == 0
            && b.territory_percentage == 100
            && b.goal_team_kills == 0
            && b.dt_game_length == 0.
            && b.f_goal_team_money == 0.
            && b.goal_artifacts_count == 0
            && b.goal_flags_count == 0);
    if invalid {
        return Err(fail("invalid native MissionParams"));
    }
    Ok(())
}

/// Only catalog keys reach path resolution. One canonical mission is the
/// existing H69J process envelope; unsupported requests fail before mutation.
pub fn prepare(settings: &Settings, claim: &ClaimedGame) -> Result<Bootstrap, StartupError> {
    // C# CheckForNoShows counts connected peers, while H57 owns parked seats.
    // Their combined retirement path is not silently enabled by this adapter.
    if super::bootstrap::flag(&settings.values, "reconnect.enabled", false) {
        return Err(fail("claimed games with reconnect grace are not composed"));
    }
    let wire: String = claim
        .params_wire
        .chars()
        .filter(|c| !matches!(c, ' ' | '\t' | '\n' | '\r'))
        .collect();
    // Convert.FromBase64String accepts nonzero unused bits in the final
    // quantum (PlayerGameProvisioning.cs:72). Preserve that decoder policy.
    let decoder = base64::engine::general_purpose::GeneralPurpose::new(
        &base64::alphabet::STANDARD,
        base64::engine::general_purpose::GeneralPurposeConfig::new()
            .with_decode_allow_trailing_bits(true),
    );
    let raw = decoder
        .decode(wire)
        .map_err(|_| fail("invalid MissionParams base64"))?;
    let p = MissionParams::decode(&raw).map_err(|_| fail("invalid MissionParams struct"))?;
    validate(&p)?;
    let core = text(&settings.values, "staticCore", "PCore001.igc");
    let basename = |s: &str| {
        Path::new(s)
            .file_name()
            .unwrap_or_default()
            .to_string_lossy()
            .into_owned()
    };
    if !basename(&claim.core).eq_ignore_ascii_case(&basename(&core))
        || !basename(&string(p.sz_igc_static_file())).eq_ignore_ascii_case(&basename(&core))
    {
        return Err(fail("requested core differs from this server's core"));
    }
    let art = std::fs::canonicalize(text(&settings.values, "artPath", ""))
        .map_err(|_| fail("artwork unavailable"))?;
    let maps = crate::data::catalog_files::load_maps(&art.join("maps.txt"))?;
    let key = claim.map.trim();
    let selected = maps
        .iter()
        .find(|m| {
            m.teams == i32::from(p.body.n_teams)
                && (m.file_name == key
                    || format!("{}.igc", m.file_name) == key
                    || m.friendly_name == key)
        })
        .ok_or_else(|| fail("map is not in the server catalog for this team count"))?;
    let file = if selected.file_name.to_ascii_lowercase().ends_with(".igc") {
        selected.file_name.clone()
    } else {
        format!("{}.igc", selected.file_name)
    };
    if Path::new(&file).file_name().and_then(|v| v.to_str()) != Some(&file) || file.contains('\\') {
        return Err(fail("invalid catalog basename"));
    }
    let path =
        std::fs::canonicalize(art.join(&file)).map_err(|_| fail("catalog map unavailable"))?;
    if !path.starts_with(&art) || !path.is_file() {
        return Err(fail("catalog map unavailable"));
    }
    let core_data = super::world::ColdWorld::core(
        &config::resolve_text(
            &Inputs {
                working_directory: std::env::current_dir()?,
                args: vec![],
                environment: BTreeMap::new(),
                cpus: 1,
            },
            &settings.values.to_string(),
            &[],
        )
        .map_err(|e| fail(&e.message))?,
        Path::new("."),
    )?;
    let civs: Vec<i32> = p
        .rg_civ_id()
        .iter()
        .take(p.body.n_teams as usize)
        .map(|&id| {
            if id >= 0 && core_data.civilizations.get(id).is_none() {
                -1
            } else {
                i32::from(id)
            }
        })
        .collect();
    let b = &p.body;
    let mut game = json!({"name":claim.game_name,"map":key,"teams":b.n_teams,"civIds":civs,
        "sideNames":(1..=b.n_teams).map(|i|format!("Team {i}")).collect::<Vec<_>>(),
        "maxPlayersPerTeam":b.n_max_players_per_team,"minimumPlayersPerTeam":b.n_min_players_per_team,
        "lives":b.i_lives,"initialMinersPerTeam":b.n_initial_miners_per_team,
        "goals":{"conquestPercentage":b.conquest_percentage,"territoryPercentage":b.territory_percentage,
            "flags":b.goal_flags_count,"artifacts":b.goal_artifacts_count,"teamKills":b.goal_team_kills,
            "teamMoney":b.f_goal_team_money,"gameLengthSeconds":b.dt_game_length},
        "treasure":{"playerSectorTreasureRate":b.n_player_sector_treasure_rate,"neutralSectorTreasureRate":b.n_neutral_sector_treasure_rate,
            "playerStartSet":b.tsi_player_start,"neutralStartSet":b.tsi_neutral_start,
            "playerRegenerateSet":b.tsi_player_regenerate,"neutralRegenerateSet":b.tsi_neutral_regenerate}});
    for (name, bit) in [
        ("allowEmptyTeams", MissionParams::BIT_ALLOW_EMPTY_TEAMS),
        ("allowDevelopments", MissionParams::BIT_ALLOW_DEVELOPMENTS),
        ("allowShipyardPath", MissionParams::BIT_ALLOW_SHIPYARD_PATH),
        ("allowTacticalPath", MissionParams::BIT_ALLOW_TACTICAL_PATH),
        (
            "allowSupremacyPath",
            MissionParams::BIT_ALLOW_SUPREMACY_PATH,
        ),
        (
            "allowExpansionPath",
            MissionParams::BIT_ALLOW_EXPANSION_PATH,
        ),
        ("allowDefections", MissionParams::BIT_ALLOW_DEFECTIONS),
        ("allowAlliedRip", MissionParams::BIT_ALLOW_ALLIED_RIP),
        ("allowAlliedViz", MissionParams::BIT_ALLOW_ALLIED_VIZ),
        ("allowFriendlyFire", MissionParams::BIT_ALLOW_FRIENDLY_FIRE),
        ("showMap", MissionParams::BIT_SHOW_MAP),
        ("showHomeSector", MissionParams::BIT_SHOW_HOME_SECTOR),
        ("squadGame", MissionParams::BIT_SQUAD_GAME),
        ("autoStart", MissionParams::BIT_AUTO_START),
        ("autoRestart", MissionParams::BIT_AUTO_RESTART),
    ] {
        game[name] = json!(p.bit(bit));
    }
    for (name, value) in [
        ("startCountdownSeconds", b.f_start_countdown),
        ("restartCountdownSeconds", b.f_restart_countdown),
        ("gameLengthSeconds", b.dt_game_length),
    ] {
        if value > 0. {
            game[name] = json!(value);
        }
    }
    let mut values = settings.values.clone();
    values["games"] = json!([game]);
    let input = Inputs {
        working_directory: std::env::current_dir()?,
        args: vec![],
        environment: BTreeMap::new(),
        cpus: 1,
    };
    let resolved =
        config::resolve_text(&input, &values.to_string(), &[]).map_err(|e| fail(&e.message))?;
    let mut boot = Bootstrap::claimed(resolved, settings.fixture)?;
    boot.join.missions[0].password = string(p.str_game_password());
    // ParamsOf regenerates params from GameConfig, then restores only the
    // request password (Server.Provisioning.cs:139). Other raw fields are not adopted.
    let start = 91;
    let end = start + 17;
    boot.join.world.params[start..end].copy_from_slice(&p.body.str_game_password);
    Ok(boot)
}
