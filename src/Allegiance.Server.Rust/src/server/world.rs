//! Cold loading and the serial H24/H36 clock boundary.
//! C# Server.Lifecycle.cs:87-91,1507-1684; Mission.Update/Sector.Update;
//! native Igc/missionigc.cpp:3127-3185,3269-3294.
use super::bootstrap::{StartupError, flag, text};
use crate::{
    config::ResolvedConfig,
    data::{
        catalog::{MissionMap, StaticCore},
        file_map::BootOptions,
        igc::File,
        population,
    },
    sim::stages,
    tick::Owner,
    world::{Stage, WorldKey},
};
use std::{fs, path::Path, sync::Arc};

pub struct ColdWorld {
    pub core: Arc<StaticCore>,
    pub map: MissionMap,
    pub options: BootOptions,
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
        let core = Self::core(config, root)?;
        let art = root.join(text(&config.values, "artPath", ""));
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
                    let bytes = fs::read(art.join(name)).map_err(|_| {
                        StartupError("configured map unavailable under artPath".into())
                    })?;
                    MissionMap::load(
                        &File::parse(&bytes, false).map_err(|e| StartupError(e.to_string()))?,
                    )
                    .map_err(|e| StartupError(e.to_string()))?
                };
                let options = BootOptions::from_resolved(config, index, 1, 20261207, None)
                    .map_err(|e| StartupError(e.to_string()))?;
                Ok(Self {
                    core: Arc::clone(&core),
                    map,
                    options,
                })
            })
            .collect()
    }
}

pub struct RuntimeWorld {
    pub key: WorldKey,
    pub stages: stages::Mission,
}
pub fn boot<'a>(
    owner: &mut Owner<'a>,
    cold: &'a [ColdWorld],
) -> Result<Vec<RuntimeWorld>, StartupError> {
    cold.iter()
        .map(|input| {
            let boot = population::boot(&input.core, &input.map, &input.options)
                .map_err(|e| StartupError(e.to_string()))?;
            let mut stages = stages::Mission::new(owner.now, 128);
            stages.sides = boot.sides.iter().map(|s| s.id).collect();
            stages.sectors = boot
                .sectors
                .iter()
                .map(|s| stages::Sector::new(s.data.cluster_id, owner.now, 128))
                .collect();
            let key = owner.bring_up(boot);
            // The proof's mission is already started. Normal configured games are
            // still refused until all session/rule planes share this live world.
            owner.world_mut(key).unwrap().stage = Stage::Started;
            stages.stage = Stage::Started;
            Ok(RuntimeWorld { key, stages })
        })
        .collect()
}
