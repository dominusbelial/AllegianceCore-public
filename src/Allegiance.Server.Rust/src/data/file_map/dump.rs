//! Offline rs-decoded-tables/1 boot projection. Only this diagnostic layer
//! allocates JSON. Full record fields preserve H19's raw float/mask contract.
use super::*;
use crate::data::canonical::{self, Canonical};
use serde_json::{Value, json};
fn spawn(w: &BootWorld<'_>, s: &Spawn) -> Value {
    json!({"Id":s.id,"SideId":s.side_id,"HullId":s.hull_id,"DroneTypeId":s.drone_type_id,"PilotType":s.pilot_type,
        "Position":s.position.canonical(),"SectorId":w.sectors[s.sector].data.cluster_id,"StationId":s.station_id,"Autopilot":s.autopilot,"Name":s.name})
}
impl BootOutcome<'_> {
    pub fn canonical(&self) -> Result<Value> {
        match self {
            Self::Generated(w) => crate::data::population::dump::world(w),
            Self::File(w) => w.canonical(),
        }
    }
}
impl BootWorld<'_> {
    pub fn canonical(&self) -> Result<Value> {
        if self.population.is_some() {
            return crate::data::population::dump::world(self);
        }
        self.bootstrap_snapshot()
    }
    /// Immutable H21 fixture projection, before H23 population. The complete
    /// canonical entry point above never reports a population deferral.
    pub(crate) fn bootstrap_snapshot(&self) -> Result<Value> {
        let sides:Vec<_>=self.sides.iter().map(|s|{
            json!({"Id":s.id,"Name":s.name,"CivilizationId":s.civilization.civilization_id,"Lifepod":s.civilization.lifepod,
                "InitialStationTypeId":s.civilization.initial_station_type_id,"InitialTechs":s.initial_techs.canonical(),"DevelopmentTechs":s.development_techs.canonical(),
                "BuildingTechs":self.building_techs(s.id).canonical(),"Techs":self.techs(s).canonical(),
                "HomeSectorId":self.home_sector(s.id).map(|i|self.sectors[i].data.cluster_id),
                "HomeStationId":self.home_station(s.id).map(|i|self.stations[i].data.station_id),
                "JoinSectorId":self.join_sector(s.id).map(|i|self.sectors[i].data.cluster_id)})
        }).collect();
        let sectors:Vec<_>=self.sectors.iter().map(|s|{
            let pickables:Vec<_>=s.pickables.iter().map(|p|{let (kind,id)=match p{Pickable::Station(i)=>(1,self.stations[*i].data.station_id),Pickable::Rock(i)=>(5,self.map.asteroids[*i].asteroid_id),Pickable::Warp(i)=>(7,self.warps[*i].data.warp_id),Pickable::Treasure(i)=>(8,self.population.as_ref().expect("populated").treasures[*i].data.object_id)};json!({"Kind":kind,"Id":id})}).collect();
            json!({"Data":s.data.canonical(),"Warps":s.warps.iter().map(|&i|self.warps[i].data.warp_id).collect::<Vec<_>>(),
                "Rocks":s.rocks.iter().map(|&i|self.map.asteroids[i].asteroid_id).collect::<Vec<_>>(),
                "Stations":s.stations.iter().map(|&i|self.stations[i].data.station_id).collect::<Vec<_>>(),
                "RuntimeStations":s.runtime_stations.iter().map(|&i|self.stations[i].data.station_id).collect::<Vec<_>>(),"Pickables":pickables})
        }).collect();
        let warps:Vec<_>=self.warps.iter().filter(|w|w.active).map(|w|json!({"Data":w.data.canonical(),"DestinationSectorId":w.destination.map(|i|self.sectors[i].data.cluster_id)})).collect();
        let rocks: Vec<_> = self
            .sectors
            .iter()
            .flat_map(|s| s.rocks.iter())
            .map(|&i| {
                let a = &self.map.asteroids[i];
                json!({"Data":a.canonical(),"OreRemaining":a.ore.canonical()})
            })
            .collect();
        let stations:Vec<_>=self.sectors.iter().flat_map(|s|s.stations.iter().map(|&i|{
            let st=&self.stations[i].data;
            let hulls:Vec<_>=if let (Some(side),Some(kind))=(self.sides.iter().find(|s|s.id==st.side_id),self.core.stations.get(st.station_type_id)){
                let available=union(&kind.ttbm_local,&self.techs(side));
                self.core.hulls.rows().iter().filter(|h|available.contains_all(&h.ttbm_required)).map(|h|h.hull_id).collect()
            }else{Vec::new()};
            json!({"Data":st.canonical(),"Runtime":s.runtime_stations.iter().any(|&j|self.stations[j].data.station_id==st.station_id),"BuyableHulls":hulls})
        })).collect();
        let spawns: Vec<_> = self
            .spawn_points(self.options.spawn_count)?
            .iter()
            .map(|s| spawn(self, s))
            .collect();
        Ok(
            json!({"Kind":"authored file map","Swapped":self.swapped,"Decisions":self.decisions,
            "PopulationDeferred":"RS-H23: generated asteroids, treasures and goal objects","Sectors":sectors,"Warps":warps,
            "DanglingWarps":self.warps.iter().filter(|w|w.destination.is_none()).map(|w|w.data.warp_id).collect::<Vec<_>>(),
            "Rocks":rocks,"Stations":stations,"RuntimeStations":self.stations.iter().filter(|s|s.runtime).map(|s|s.data.canonical()).collect::<Vec<_>>(),"Treasures":[],"Buoys":[],"Sides":sides,"InitialSpawns":self.initial_spawns.iter().map(|s|spawn(self,s)).collect::<Vec<_>>(),"SpawnPoints":spawns}),
        )
    }
}
pub fn result(value: Result<Value>) -> Value {
    match value {
        Ok(outcome) => {
            json!({"Schema":"rs-decoded-tables/1","BootVersion":"rs-file-map-boot/1","Outcome":outcome,"Error":null})
        }
        Err(e) => {
            json!({"Schema":"rs-decoded-tables/1","BootVersion":"rs-file-map-boot/1","Outcome":null,"Error":{"Class":e.class,"Message":e.message}})
        }
    }
}
pub fn outcome(core: &StaticCore, map: &MissionMap, options: &BootOptions) -> Value {
    if options.generated {
        return crate::data::population::dump::outcome(core, map, options, false);
    }
    result(assemble_bootstrap(core, map, options).and_then(|v| v.canonical()))
}
/// One framing/catalog implementation for both tools and tests. A generated
/// selection returns before parsing map bytes, including an absent map.
pub fn from_bytes(core: &[u8], map: &[u8], options: &BootOptions) -> Value {
    if options.generated {
        return crate::data::population::dump::from_bytes(core, map, options);
    }
    result((|| {
        let core = StaticCore::load(&crate::data::igc::File::parse(core, false)?)?;
        let map = if options.generated {
            MissionMap::default()
        } else {
            MissionMap::load(&crate::data::igc::File::parse(map, false)?)?
        };
        assemble_bootstrap(&core, &map, options)?.canonical()
    })())
}
pub fn bytes(core: &[u8], map: &[u8], options: &BootOptions) -> Vec<u8> {
    canonical::bytes(&from_bytes(core, map, options))
}
