//! Independent auxiliary policy projections through production H58 functions.
use super::*;
use allegiance_server::data::{
    catalog::MissionMap,
    core_parts::{Ascii, F32},
    net_random::NetRandom,
    records::{Cluster, Station as MapStation, Warp},
    research::ResearchStep,
    topology::MapRandom,
};
struct Counter {
    rng: NetRandom,
    draws: usize,
}
impl MapRandom for Counter {
    fn next(&mut self) -> i32 {
        self.draws += 1;
        self.rng.next_i32()
    }
    fn next_range(&mut self, a: i32, b: i32) -> i32 {
        self.draws += 1;
        self.rng.next_range(a, b).unwrap()
    }
    fn next_double(&mut self) -> f64 {
        self.draws += 1;
        self.rng.next_double()
    }
}
fn ascii<const N: usize>(s: &str) -> Ascii<N> {
    let mut bytes = [0; N];
    for (a, b) in bytes.iter_mut().zip(s.bytes()) {
        *a = b;
    }
    Ascii(bytes)
}
pub fn run(root: &Value) -> Value {
    let validations:Vec<_>=root["validations"].as_array().unwrap().iter().map(|v|{
        let mut c=config(v);match c.resolve(&[("Public",flag(v,"allowDevelopments",true))]){
            Ok(())=>json!({"error":null,"allTech":c.unlock.all_tech,"ignoreTech":c.harness.ignore_tech,"scale":c.effective_research_scale()}),
            Err(e)=>json!({"error":e})
        }
    }).collect();
    let presets:Vec<_>=root["presets"].as_array().unwrap().iter().map(|v|{
        let size=match v["size"].as_str().unwrap(){"Small"=>5,"Medium"=>15,"Large"=>30,"Epic"=>60,"Grand"=>200,"Duo"=>2,"Squad"=>4,_=>panic!("bad fixture size")};
        let speed=match v["speed"].as_str().unwrap(){"Normal"=>Speed::Normal,"Fast"=>Speed::Fast,"Showcase"=>Speed::Showcase,_=>panic!("bad speed")};
        let p=Skirmish{team_size:size,speed,research_speed:num(v,"researchSpeed",1.),research:v["techMode"]=="research",lan:flag(v,"lan",false),lives:integer(v,"lives",32767) as i16}.project();
        json!({"income":p.config.income_multiplier,"research":p.config.research_time_scale,"finale":p.config.finale_timeout_seconds,"cap":p.config.match_cap_seconds,
            "harness":p.config.harness.enabled,"unlock":p.config.unlock.enabled,"money":p.config.unlock.money,"ignoreTech":p.config.harness.ignore_tech,
            "preset":p.preset,"showMap":p.show_map,"lives":p.lives,"maxPlayers":p.max_players_per_team,"imbalance":p.max_team_imbalance,"resupply":p.npc_wingman_ammo_resupply,"autoSeat":p.side_select_auto_seat,"minUpdateHz":p.min_update_hz})
    }).collect();
    let art =
        std::env::var_os("ALLEGIANCE_ARTWORK_PATH").unwrap_or_else(|| "/srv/corpus/Artwork".into());
    let core = allegiance_server::rules::rotation::world::load_core(
        &std::path::PathBuf::from(art).join("PCore001.igc"),
    )
    .unwrap();
    let maps:Vec<_>=root["maps"].as_array().unwrap().iter().map(|v|{
        let mut map=MissionMap{clusters:vec![Cluster::decode(&[0;Cluster::SIZE]).unwrap()],..MissionMap::default()};
        for side in 0..2 {
            if side==1&&flag(v,"missingHome",false){continue}
            let mut st=MapStation::decode(&[0;MapStation::SIZE]).unwrap();st.station_id=100+side;st.side_id=side;st.cluster_id=0;st.station_type_id=core.civilizations.get(3).unwrap().initial_station_type_id;
            st.position=[(side as f32)*100.,20.,30.].map(|f|F32(f.to_bits()));st.name=ascii(&format!("Public {side}"));map.stations.push(st);
        }
        let plan=ResearchPlan{civ_id:1,steps:Some(v["masks"].as_array().unwrap().iter().map(|n|Some(ResearchStep{action:Some("station".into()),asteroid_class:Some(n.as_i64().unwrap() as i16),..ResearchStep::default()})).collect()),..ResearchPlan::default()};
        match prepare_research_map(&core,&map,&[(1,&plan),(0,&plan)],&mut NetRandom::new(58)){
            Err(e)=>json!({"error":e}),
            Ok(p)=>json!({"stations":p.stations.iter().map(|s|[s.station_id,s.side_id,s.station_type_id]).collect::<Vec<_>>(),
                "rocks":p.asteroids.iter().map(|a|json!({"id":a.asteroid_id,"cluster":a.cluster_id,"mask":a.aabm_capabilities.0,"position":a.position.map(|f|format!("{:08x}",f.0)),"hp":format!("{:08x}",a.hit_points.0),"radius":a.radius,"model":a.model_name.text(),"icon":a.icon_name.text(),"name":a.name.text(),"ore":format!("{:08x}",a.ore.0),"max":format!("{:08x}",a.ore_max.0),"fraction":a.fraction})).collect::<Vec<_>>()})
        }
    }).collect();
    let debug:Vec<_>=root["debug"].as_array().unwrap().iter().map(|v|{
        let name=v.as_str().unwrap();
        let clusters=if matches!(name,"threeSector"|"missingWarp"){vec![(1053,"Omega"),(1060,"Plato"),(1052,"Alderan")]}else{vec![(0,"Public")]};
        let mut map=MissionMap::default();
        for (id,name) in &clusters {let mut c=Cluster::decode(&[0;Cluster::SIZE]).unwrap();c.cluster_id= *id;c.name=ascii(name);map.clusters.push(c);}
        if clusters.len()==3 {for (sector,ids) in [(1053,&[2153,2184,2154,2156][..]),(1060,&[2185,2179,2190][..]),(1052,&[2152,2150,2183,2187,2189][..])]{for id in ids{
            if name=="missingWarp" && *id==2189{continue}
            let mut w=Warp::decode(&[0;Warp::SIZE]).unwrap();w.warp_id= *id;w.destination_id= *id;w.cluster_id=sector;map.warps.push(w);
        }}}
        if name=="generated" {for side in 0..2 {let mut st=MapStation::decode(&[0;MapStation::SIZE]).unwrap();st.station_id=50+side;st.side_id=side;st.cluster_id=0;st.station_type_id=core.civilizations.get(1).unwrap().initial_station_type_id;st.position=[side as f32*100.,20.,30.].map(|f|F32(f.to_bits()));st.name=ascii(&format!("Public {side}"));map.stations.push(st);}}
        match prepare_debug_map(&core,&mut map,name=="generated"){
            Err(e)=>json!({"error":e}),
            Ok(kind)=>{
                let mut spawns=Vec::new();if kind!=DebugTopology::Unchanged {for ordinal in 0..8{let side=ordinal%2;let st=map.stations.iter().find(|st|i32::from(st.side_id)==side).unwrap();let spawn=debug_spawn(&core,ordinal,st.position.map(|f|f.value())).unwrap();spawns.push(json!({"side":spawn.side,"hull":spawn.hull,"position":spawn.position.map(|f|format!("{:08x}",f.to_bits()))}));}}
                json!({"kind":format!("{kind:?}"),"stations":map.stations.iter().map(|st|json!({"id":st.station_id,"side":st.side_id,"type":st.station_type_id,"cluster":st.cluster_id,"position":st.position.map(|f|format!("{:08x}",f.0)),"name":st.name.text()})).collect::<Vec<_>>(),"warps":map.warps.iter().map(|w|w.warp_id).collect::<Vec<_>>(),"spawns":spawns})
            }
        }
    }).collect();
    let mut rng = Counter {
        rng: NetRandom::new(58),
        draws: 0,
    };
    let selections: Vec<_> = root["drawMasks"]
        .as_array()
        .unwrap()
        .iter()
        .map(|n| asteroid_type(n.as_i64().unwrap() as i16, &mut rng))
        .collect();
    json!({"validations":validations,"presets":presets,"maps":maps,"debug":debug,"typeSelections":selections,"typeDraws":rng.draws})
}
