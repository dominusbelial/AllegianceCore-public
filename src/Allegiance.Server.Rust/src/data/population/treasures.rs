//! Native goals common.cpp:2895-3001,3081-3107; missionigc.cpp:4125-4214;
//! treasuresetigc.h:100-117; treasureIGC.cpp:46-92,167-197.
use super::*;
use crate::data::{
    core_parts::PartTail,
    file_map::{BootStation, Pickable},
    records::{StationCapabilities, Treasure, TreasureCode},
};
#[derive(Debug)]
pub struct BootTreasure {
    pub data: Treasure,
    pub sector: usize,
}
impl Population {
    fn object_id(&mut self) -> i16 {
        // Boot has only treasures in the common object-ID namespace (miners
        // are created afterwards and ships use their own namespace).
        for _ in 0..65536 {
            let candidate = self.next_object_id as i16;
            self.next_object_id = self.next_object_id.wrapping_add(1);
            if !self.treasures.iter().any(|t| t.data.object_id == candidate) {
                return candidate;
            }
        }
        self.next_object_id.wrapping_sub(1) as i16
    }
    fn insert(&mut self, w: &mut BootWorld<'_>, sector: usize, data: Treasure) {
        w.sectors[sector]
            .pickables
            .push(Pickable::Treasure(self.treasures.len()));
        self.sector_treasures[sector].push(self.treasures.len());
        self.treasures.push(BootTreasure { data, sector });
    }
    pub(super) fn goals(
        &mut self,
        w: &mut BootWorld<'_>,
        generated: bool,
        rng: &mut impl MapRandom,
    ) -> Result<()> {
        let p = &w.options.population;
        if p.flags {
            let pedestal=w.core.stations.rows().last().filter(|s|s.sabm_capabilities.contains(StationCapabilities(0x400))).ok_or_else(||BootError::invalid("flags goal requires the native core's final station type to be a flag pedestal"))?;
            for si in 0..w.sectors.len() {
                let homes: Vec<_> = w.sectors[si]
                    .runtime_stations
                    .iter()
                    .rev()
                    .copied()
                    .filter(|&i| {
                        w.core
                            .stations
                            .get(w.stations[i].data.station_type_id)
                            .expect("runtime type")
                            .sabm_capabilities
                            .contains(StationCapabilities(2))
                    })
                    .collect();
                for home in homes {
                    let st = &w.stations[home].data;
                    let side = st.side_id;
                    let center = vec(st.position);
                    for dz in [1., -1.] {
                        let position = [center[0] + 0., center[1] + 0., center[2] + dz * 2000.];
                        let id = loop {
                            let id = self.next_station_id as i16;
                            self.next_station_id = self.next_station_id.wrapping_add(1);
                            if !w
                                .stations
                                .iter()
                                .any(|s| s.runtime && s.data.station_id == id)
                            {
                                break id;
                            }
                        };
                        let data = Station {
                            position: position.map(raw),
                            up: [1., 0., 0.].map(raw),
                            forward: [0., 0., dz].map(raw),
                            rotation: [0., 0., dz, 0.].map(raw),
                            cluster_id: w.sectors[si].data.cluster_id,
                            side_id: side,
                            station_id: id,
                            station_type_id: pedestal.station_type_id,
                            bp_hull: 1,
                            bp_shield: 0,
                            name: pedestal.name,
                        };
                        let i = w.stations.len();
                        w.stations.push(BootStation {
                            data,
                            runtime: true,
                        });
                        w.sectors[si].stations.push(i);
                        w.sectors[si].runtime_stations.push(i);
                        w.sectors[si].pickables.push(Pickable::Station(i));
                        let flag = [
                            position[0] + 0.,
                            position[1] + 0.,
                            position[2] + dz * (50. + f32::from_bits(pedestal.radius.0)),
                        ];
                        let data = Treasure {
                            p0: flag.map(raw),
                            v0: [raw(0.); 3],
                            lifespan: raw(864000.),
                            time0: 0,
                            object_id: self.object_id(),
                            treasure_id: side,
                            cluster_id: w.sectors[si].data.cluster_id,
                            amount: 0,
                            treasure_code: TreasureCode::FLAG,
                            create_now: false,
                        };
                        self.insert(w, si, data);
                    }
                }
            }
        }
        if generated && p.artifacts {
            for si in 0..w.sectors.len() {
                if !w.sectors[si].data.home_sector && self.sector_treasures[si].is_empty() {
                    self.generate(w, si, -2, rng)?;
                }
            }
        }
        self.conquest = w
            .sides
            .iter()
            .map(|_| {
                if p.conquest {
                    (100 / w.sides.len()) as u8
                } else {
                    0
                }
            })
            .collect();
        self.territory = w
            .sides
            .iter()
            .map(|side| {
                if p.territory {
                    w.sectors
                        .iter()
                        .filter(|s| {
                            !s.runtime_stations.is_empty()
                                && s.runtime_stations
                                    .iter()
                                    .all(|&i| w.stations[i].data.side_id == side.id)
                        })
                        .count() as u8
                } else {
                    0
                }
            })
            .collect();
        Ok(())
    }
    pub(super) fn treasures(
        &mut self,
        w: &mut BootWorld<'_>,
        generated: bool,
        rng: &mut impl MapRandom,
    ) -> Result<()> {
        let p = &w.options.population;
        for si in 0..w.sectors.len() {
            let home = w.sectors[si].data.home_sector;
            // File-map empty-treasure gates are captured BEFORE flags. A
            // MissionMap cannot import runtime treasures, so every sector is
            // eligible, even a newly populated flag sector.
            if !home
                && (if generated {
                    !p.artifacts && p.map_artifacts
                } else {
                    p.artifacts
                })
            {
                self.generate(w, si, -2, rng)?;
            }
            let count = if home {
                p.home_treasures
            } else {
                p.neutral_treasures
            };
            let set = if home { p.home_set } else { p.neutral_set };
            for _ in 0..count {
                self.generate(w, si, set, rng)?;
            }
        }
        Ok(())
    }
    fn generate(
        &mut self,
        w: &mut BootWorld<'_>,
        si: usize,
        set: i16,
        rng: &mut impl MapRandom,
    ) -> Result<()> {
        let p = &w.options.population;
        let (code, payload) = if set >= 0 {
            let Some(set) = w.core.treasure_sets.get(set) else {
                return Ok(());
            };
            let total: i32 = set.entries.iter().map(|e| i32::from(e.chance)).sum();
            if total == 0 {
                return Ok(());
            }
            let mut choice = rng.next_range(1, total + 1);
            let entry = set
                .entries
                .iter()
                .find(|e| {
                    choice -= i32::from(e.chance);
                    choice <= 0
                })
                .expect("positive weighted sum");
            (entry.code, entry.treasure_id as i16)
        } else if set == -1 {
            return Ok(());
        } else {
            (TreasureCode::FLAG, -2)
        };
        if code == TreasureCode::CASH && (!p.allow_developments || !p.treasure_developments) {
            return Ok(());
        }
        let s = &w.sectors[si];
        let mut radius = 5000f32;
        let mut tries = if code == TreasureCode::FLAG {
            i32::MAX
        } else {
            3
        };
        let position = loop {
            let z = (2. * rng.next_double() - 1.) as f32;
            let a = (2. * std::f64::consts::PI * rng.next_double()) as f32;
            let xy = (1. - z * z).max(0.).sqrt();
            let distance = radius * (0.001 + 0.999 * rng.next_double() as f32).powf(1. / 3.);
            let point = [
                xy * a.cos() * distance,
                xy * a.sin() * distance,
                z * distance * 0.2,
            ];
            let near =
                |pos: [f32; 3], r: f32| super::distance(pos, point) < 10. * (25. + r) * (25. + r);
            let close = self.sector_treasures[si]
                .iter()
                .any(|&i| near(vec(self.treasures[i].data.p0), 5.))
                || s.rocks.iter().any(|&i| {
                    let a = &w.map.asteroids[i];
                    near(vec(a.position), a.radius as f32)
                })
                || s.runtime_stations.iter().any(|&i| {
                    let st = &w.stations[i].data;
                    near(
                        vec(st.position),
                        f32::from_bits(
                            w.core
                                .stations
                                .get(st.station_type_id)
                                .expect("runtime type")
                                .radius
                                .0,
                        ),
                    )
                })
                || s.warps.iter().any(|&i| {
                    let warp = &w.warps[i].data;
                    near(vec(warp.position), warp.radius as f32)
                });
            if !close {
                break point;
            }
            radius *= 1.05;
            tries -= 1;
            if tries == 0 {
                return Ok(());
            }
        };
        let amount = if code == TreasureCode::CASH {
            payload
        } else if code == TreasureCode::PART {
            if let Some(l) = w.core.launchers.get(payload) {
                checked_range(rng, 1, i32::from(l.amount) + 1)? as i16
            } else if let Some(part) = w.core.parts.get(payload) {
                if let PartTail::Pack(pack) = &part.type_ {
                    checked_range(rng, i32::from(pack.amount) / 2, i32::from(pack.amount) + 1)?
                        as i16
                } else {
                    0
                }
            } else {
                return Ok(());
            }
        } else {
            -1
        };
        let lifespan = if code == TreasureCode::FLAG {
            864000.
        } else {
            300. + 300. * rng.next_double() as f32
        };
        let id = self.object_id();
        let cluster_id = s.data.cluster_id;
        self.insert(
            w,
            si,
            Treasure {
                p0: position.map(raw),
                v0: [raw(0.); 3],
                lifespan: raw(lifespan),
                time0: 0,
                object_id: id,
                treasure_id: payload,
                cluster_id,
                amount,
                treasure_code: code,
                create_now: false,
            },
        );
        Ok(())
    }
}

// Malformed-but-decodable amount fields follow Random.Next's ordered refusal
// without consuming a draw. The topology trait only accepts valid bounds.
fn checked_range(rng: &mut impl MapRandom, min: i32, max: i32) -> Result<i32> {
    if min > max {
        let error = crate::data::net_random::RandomError::ReversedRange;
        return Err(BootError {
            class: error.class(),
            message: error.message(),
        });
    }
    Ok(rng.next_range(min, max))
}
