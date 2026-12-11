//! H20 artwork and H43 gunner/current-target inputs at the H41 weapon call.
//! C# Weapon.cs:251-300, WeaponMuzzleCache.cs:42-51; native
//! weaponIGC.cpp:214-235, hullTypeIGC.cpp:89-136. H20/H41 own the arithmetic.
use super::*;
use crate::data::{
    core_parts::{Hull, PartTail},
    cvh,
};
use std::{cell::OnceCell, path::Path};

#[derive(Default)]
struct Asset {
    radius: f32,
    frames: Vec<(String, [f32; 3], [f32; 3])>,
    present: bool,
    offsets: Option<Vec<Vector>>,
    bay: OnceCell<Option<cvh::Bay>>,
}
#[derive(Default)]
pub struct Geometry {
    assets: BTreeMap<[u8; 14], Asset>,
}
impl Geometry {
    pub fn load(core: &StaticCore, root: &Path) -> Result<Self, StartupError> {
        let mut out = Self::default();
        for hull in core.base.hulls.rows() {
            if out.assets.contains_key(&hull.model_name.0) {
                continue;
            }
            let path = root.join(format!("{}.cvh", hull.model_name.text()));
            let asset = match std::fs::read_to_string(path) {
                Ok(text) => {
                    let file = cvh::File::parse(&text)
                        .map_err(|e| StartupError(format!("invalid weapon CVH: {e}")))?;
                    Asset {
                        radius: file.radius,
                        frames: file
                            .frames
                            .iter()
                            .map(|f| (f.name.to_owned(), f.position, f.forward))
                            .collect(),
                        present: true,
                        offsets: None,
                        bay: OnceCell::new(),
                    }
                }
                Err(e) if e.kind() == std::io::ErrorKind::NotFound => Asset::default(),
                Err(_) => {
                    return Err(StartupError(
                        "weapon CVH unavailable under ServerConfig.ArtPath".into(),
                    ));
                }
            };
            out.assets.insert(hull.model_name.0, asset);
        }
        Ok(out)
    }
    /// HullLandingBayCache.Bay (Collision/HullLandingBayCache.cs:49-63).
    /// The first request chooses scale for a model, exactly like the C# cache;
    /// native hullTypeIGC.cpp:158-212 reconstructs its named garage planes.
    pub(super) fn bay(&self, hull: &Hull) -> Option<&cvh::Bay> {
        let asset = self.assets.get(&hull.model_name.0)?;
        asset
            .bay
            .get_or_init(|| {
                if !asset.present {
                    return None;
                }
                let file = cvh::File {
                    radius: asset.radius,
                    ellipse_equation: [0.; 3],
                    ellipse_radius_multiplier: 0.,
                    hulls: Vec::new(),
                    vertices: Vec::new(),
                    adjacencies: Vec::new(),
                    frames: asset
                        .frames
                        .iter()
                        .map(|(name, position, forward)| cvh::Frame {
                            name,
                            position: *position,
                            forward: *forward,
                        })
                        .collect(),
                };
                let bay = cvh::Bay::hull(&file, hull.length.value());
                (!bay.lands.is_empty()).then_some(bay)
            })
            .as_ref()
    }
    fn offsets(&mut self, hull: &Hull) -> &[Vector] {
        let asset = self.assets.entry(hull.model_name.0).or_default();
        if asset.offsets.is_none() {
            // The first actual weapon request for this model wins, just as the
            // C# cache; core import order does not choose a hull's scale.
            let file = cvh::File {
                radius: asset.radius,
                ellipse_equation: [0.; 3],
                ellipse_radius_multiplier: 0.,
                hulls: Vec::new(),
                vertices: Vec::new(),
                adjacencies: Vec::new(),
                frames: asset
                    .frames
                    .iter()
                    .map(|(name, position, forward)| cvh::Frame {
                        name,
                        position: *position,
                        forward: *forward,
                    })
                    .collect(),
            };
            let names: Vec<_> = hull
                .hardpoints
                .iter()
                .map(|h| h.frame_name.text())
                .collect();
            let frames: Vec<_> = names.iter().map(String::as_str).collect();
            asset.offsets = Some(
                cvh::muzzles(asset.present.then_some(&file), hull.length.value(), &frames)
                    .into_iter()
                    .map(Vector)
                    .collect(),
            );
        }
        asset.offsets.as_deref().unwrap()
    }
}
impl LiveWorld {
    /// Read immutable public/private artwork before listeners bind. Missing
    /// models/frames preserve H20's positive-zero fallback.
    pub fn load_weapon_geometry(&mut self, root: &Path) -> Result<(), StartupError> {
        self.state.weapon_geometry = Geometry::load(&self.state.core, root)?;
        self.state.launcher_geometry = super::launchers::Geometry::load(&self.state.core, root)?;
        Ok(())
    }
    pub fn set_weapon_target(&mut self, wire: i16, target: Option<i16>) -> bool {
        let Some(actor) = self.state.actor(wire) else {
            return false;
        };
        let id = actor.identity;
        let target = match target {
            Some(wire) => match self.state.actor(wire) {
                Some(a) => Some(a.identity),
                None => return false,
            },
            None => None,
        };
        if let Some(target) = target {
            self.state.weapon_targets.insert(id, target);
        } else {
            self.state.weapon_targets.remove(&id);
        }
        true
    }
}
impl State {
    pub(super) fn fire_weapons(
        &mut self,
        mission: &stages::Mission,
        index: usize,
        e: stages::Event,
        sector: &mut combat::Sector,
    ) {
        let actor = &mut self.actors[index];
        let Some(model) = mission.model(actor.handle) else {
            return;
        };
        let Some(ship) = self.ships.ship(actor.identity) else {
            return;
        };
        let ga = ship
            .side
            .and_then(|id| self.economy.side(id))
            .map_or([1.; 25], |s| s.ga);
        let offsets = self.weapon_geometry.offsets(&ship.equipment.hull);
        actor.mounts.clear();
        for part in &ship.equipment.parts {
            let Some(data) = self.core.base.parts.get(part.part_id) else {
                continue;
            };
            let PartTail::Weapon(ty) = &data.type_ else {
                continue;
            };
            let Some(projectile) = self.core.projectiles.get(ty.projectile_type_id) else {
                continue;
            };
            let gunner = ship
                .gunners
                .iter()
                .find(|(mount, _)| *mount == part.mount_id)
                .and_then(|(_, id)| self.ships.ship(*id));
            let source = gunner.unwrap_or(ship);
            let target = self
                .weapon_targets
                .get(&source.id)
                .and_then(|id| self.ships.ship(*id))
                .filter(|t| t.sector == ship.sector);
            actor.mounts.push(fire::Mount {
                mount: part.mount_id,
                projectile: fire::ProjectileType::from(projectile),
                dispersion: ty.dispersion.value(),
                muzzle: offsets
                    .get(part.mount_id as usize)
                    .copied()
                    .unwrap_or(Vector::ZERO),
                carrier_position: model.position,
                gunner: gunner.map(|g| g.equipment.kinematics.orientation),
                gunner_firing: gunner.is_some_and(|g| g.equipment.state_m & 0xc000 != 0),
                target: target.map(|t| fire::AimTarget {
                    position: t.position,
                    velocity: t.equipment.kinematics.velocity,
                }),
                speed_ammo: ga[14],
                lifespan_energy: ga[15],
            });
        }
        let eq = &mut self.ships.ship_mut(actor.identity).unwrap().equipment;
        let mut shots = combat::Shots {
            launcher: actor.identity,
            sector,
            order: &mut self.next_model_order,
            tail: &mut self
                .model_tails
                .iter_mut()
                .find(|s| s.0 == e.sector)
                .unwrap()
                .1,
            next: &mut self.next_identity,
            object_ids: &mut self.object_ids,
            effects: &mut self.effects,
        };
        actor
            .weapon_scratch
            .update(eq, &actor.mounts, e.time, &mut self.random, &mut shots);
        actor.health.shield = super::ships::ready_shield(&self.core, eq);
    }
}
