#![forbid(unsafe_code)]
use allegiance_server::{
    config::{self, Inputs},
    server::Bootstrap,
};
use serde_json::json;
use std::collections::BTreeMap;
fn hex(b: &[u8]) -> String {
    allegiance_server::session::join::world::to_hex(b)
}
fn main() {
    let path = std::env::args().nth(1).expect("operator config");
    let input = Inputs {
        working_directory: std::env::current_dir().unwrap(),
        args: vec!["--config".into(), path],
        environment: BTreeMap::new(),
        cpus: 8,
    };
    let config = config::resolve(&input).unwrap();
    let mut boot = Bootstrap::resolved(config).unwrap();
    if let Some(claim) = std::env::args().nth(2) {
        let claim: serde_json::Value =
            serde_json::from_slice(&std::fs::read(claim).unwrap()).unwrap();
        let claim = allegiance_server::service::results::effects::read_games(
            format!("[{claim}]").as_bytes(),
        )
        .unwrap()
        .remove(0);
        boot = allegiance_server::server::claimed::prepare(&boot.settings, &claim).unwrap();
    }
    let join = boot.join;
    let w = &join.world;
    let result = json!({
        "seed":w.seed,"cookie":join.missions[0].cookie,"staticCore":w.static_core,"coreVersion":w.core_version,
        "params":hex(&w.params),"clusterInfo":hex(&w.cluster_info),"rankInfo":hex(&w.rank_info),"treasureSets":w.treasure_sets.as_ref().map(|b|hex(b)),"gameState":hex(&w.game_state),
        "maps":join.maps.iter().map(|m|json!({"file":m.file_name,"friendly":m.friendly_name,"teams":m.teams})).collect::<Vec<_>>(),
        "sides":w.sides.iter().map(|s|json!({"id":s.id,"civId":s.civ_id,"name":s.name,"rgba":s.color_bits,"developmentTechs":hex(&s.development_techs),"initialTechs":hex(&s.initial_techs),"buckets":s.buckets.iter().map(|b|json!({"id":b.id,"timeMs":b.time_ms,"money":b.money})).collect::<Vec<_>>()})).collect::<Vec<_>>(),
        "sectors":w.sectors.iter().map(|s|json!({"id":s.id,"name":s.name,"homeSector":s.home_sector,"cluster":hex(&s.payload),
            "warps":s.warps.iter().map(|w|json!({"warpId":w.warp_id,"clusterId":w.cluster_id,"destinationId":w.destination_id,"seen":w.seen,"hex":hex(&w.payload)})).collect::<Vec<_>>(),
            "asteroids":s.asteroids.iter().map(|a|json!({"asteroidId":a.asteroid_id,"clusterId":a.cluster_id,"seen":a.seen,"hex":hex(&a.payload),"buildingEffect":a.building_effect.as_ref().map(|b|hex(b))})).collect::<Vec<_>>(),
            "stations":s.stations.iter().map(|st|json!({"stationId":st.station_id,"typeId":st.type_id,"sideId":st.side_id,"clusterId":st.cluster_id,"seen":st.seen,"restart":st.restart,"hex":hex(&st.payload)})).collect::<Vec<_>>(),"probes":[],"mines":[]})).collect::<Vec<_>>(),
        "hulls":w.hulls.iter().map(|h|json!({"id":h.id,"name":h.name,"freshUpdate":hex(&h.fresh_update)})).collect::<Vec<_>>(),
        "npcs":w.npcs.iter().map(|n|json!({"id":n.id,"hullId":n.hull_id,"sideId":n.side_id,"sectorId":n.sector_id,"stationId":n.station_id,"playerInfo":hex(&n.player_info)})).collect::<Vec<_>>(),
        "spawnHullId":w.spawn_hull_id,"freshLoadout":w.fresh_loadout.as_ref().map(|(h,b)|json!({"hullId":h,"hex":hex(b)})),
        "freshUpdateBySide":w.fresh_updates.iter().map(|(id,b)|json!({"sideId":id,"hex":hex(b)})).collect::<Vec<_>>(),
        "briefing":w.briefing.iter().map(|b|json!({"sideId":b.side_id,"cluster":b.cluster,"hex":hex(&b.message)})).collect::<Vec<_>>()
    });
    println!("{result}");
}
