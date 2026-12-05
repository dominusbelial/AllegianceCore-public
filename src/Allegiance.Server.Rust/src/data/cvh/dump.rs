//! Offline canonical projection. No serialization occurs on gameplay paths.
use super::{Bay, File, GeometryTable, HullRequest, Plane, StationRequest, Vector, muzzles};
use serde_json::{Value, json};

pub const HARDPOINTS: &[&str] = &["gun", "Gun", "missing", "launch1", "garage1A", "gun"];
pub fn float(value: f32) -> Value {
    json!({"f32": format!("{:08x}", value.to_bits())})
}
pub fn vector(value: Vector) -> Value {
    Value::Array(value.map(float).into())
}
fn plane(p: &Plane) -> Value {
    json!({"direction":vector(p.direction),"position":vector(p.position)})
}
pub fn bay(value: Option<&Bay>) -> Value {
    value.map_or(Value::Null, |b| json!({
        "capitalLandSlots": b.capital_land_slots,
        "scale":float(b.scale),
        "launches":b.launches.iter().map(plane).collect::<Vec<_>>(),
        "lands":b.lands.iter().map(|r| b.planes[r.clone()].iter().map(plane).collect::<Vec<_>>()).collect::<Vec<_>>(),
    }))
}
pub fn model(file: &File<'_>) -> Value {
    json!({
        "radius":float(file.radius),"ellipseEquation":vector(file.ellipse_equation),
        "ellipseRadiusMultiplier":float(file.ellipse_radius_multiplier),
        "frames":file.frames.iter().map(|f| json!({"name":f.name,"position":vector(f.position),"forward":vector(f.forward)})).collect::<Vec<_>>(),
        "hulls":file.hulls.iter().map(|h| json!({
            "center":vector(h.center),"vertexCount":h.vertices.len(),"adjacencyCount":h.adjacency_count,
            "vertices":file.vertices[h.vertices.clone()].iter().map(|v| json!({
                "position":vector(v.position),"adjacencies":file.adjacencies[v.adjacencies.clone()],
            })).collect::<Vec<_>>(),
        })).collect::<Vec<_>>(),
    })
}
pub fn decode(text: Option<&str>, length: f32, radius: f32, hardpoints: &[&str]) -> Value {
    let file = match text.map(File::parse).transpose() {
        Ok(file) => file,
        Err(e) => {
            return json!({"schema":"rs-cvh/1","status":"error","error":{"class":"InvalidDataException","message":e.message}});
        }
    };
    let hull = file.as_ref().map(|f| Bay::hull(f, length));
    let station = file.as_ref().map(|f| Bay::station(f, radius));
    let offsets = muzzles(file.as_ref(), length, hardpoints);
    let mount_lookups: Vec<_> = (-1..=hardpoints.len() as i32)
        .map(|i| vector(offsets.get(i as usize).copied().unwrap_or([0.0; 3])))
        .collect();
    json!({"schema":"rs-cvh/1","status":"ok", "file": file.as_ref().map(model),
        "collision":if file.is_some() {"hull"} else {"sphere"},
        "hull":bay(hull.as_ref()),"hullBay":bay(hull.as_ref().filter(|b| !b.lands.is_empty())),
        "station":bay(station.as_ref()),"stationBay":bay(station.as_ref().filter(|b| !b.lands.is_empty())),
        "muzzles":offsets.into_iter().map(vector).collect::<Vec<_>>(),"mountLookups":mount_lookups,
    })
}
pub fn bits(options: &Value, key: &str) -> Result<f32, String> {
    let s = options[key]
        .as_str()
        .ok_or_else(|| format!("{key}: expected raw float bits"))?;
    u32::from_str_radix(s, 16)
        .map(f32::from_bits)
        .map_err(|e| e.to_string())
}
pub fn points(options: &Value) -> Result<Vec<&str>, String> {
    options["hardpoints"]
        .as_array()
        .ok_or("expected hardpoints array")?
        .iter()
        .map(|v| v.as_str().ok_or_else(|| "expected hardpoint name".into()))
        .collect()
}
pub fn cache(text: Option<&str>, requests: &Value) -> Result<Value, Box<dyn std::error::Error>> {
    let requests = requests.as_array().ok_or("expected request array")?;
    let point_lists: Vec<_> = requests.iter().map(points).collect::<Result<_, _>>()?;
    let hulls: Vec<_> = requests
        .iter()
        .zip(&point_lists)
        .map(|(r, p)| {
            Ok(HullRequest {
                model: r["model"].as_str().ok_or("expected model")?,
                length: bits(r, "length")?,
                hardpoints: p,
            })
        })
        .collect::<Result<_, String>>()?;
    let stations: Vec<_> = requests
        .iter()
        .map(|r| {
            Ok(StationRequest {
                id: i16::try_from(r["id"].as_i64().ok_or("expected id")?)
                    .map_err(|e| e.to_string())?,
                model: r["model"].as_str().ok_or("expected model")?,
                radius: bits(r, "radius")?,
            })
        })
        .collect::<Result<_, String>>()?;
    let names: Vec<_> = hulls.iter().map(|h| h.model).collect();
    let mut loads = std::collections::BTreeMap::<&str, usize>::new();
    let table = GeometryTable::build(&names, &hulls, &stations, |name| {
        // Resolve the borrowed key to the request arena, rather than borrowing
        // the closure's transient argument into the diagnostic map.
        let key = names
            .iter()
            .find(|s| **s == name)
            .copied()
            .expect("registered model");
        *loads.entry(key).or_default() += 1;
        if name == "model" {
            text.map(File::parse).transpose()
        } else {
            Ok(None)
        }
    })?;
    let results: Vec<_> = requests.iter().zip(&hulls).zip(&stations).map(|((r,h), &s)| {
        let count=r["mountCount"].as_i64().unwrap_or(0) as i32;
        json!({"collision":if table.collision(h.model).is_some() {"hull"} else {"sphere"},
            "hullBay":bay(table.hull_bay(h.model)),"station":bay(table.station_launch(s)),"stationBay":bay(table.station_bay(s)),
            "muzzles":(-1..=count).map(|i| vector(table.muzzle(h.model,i))).collect::<Vec<_>>(),
        })
    }).collect();
    Ok(json!({"results":results,"collisionLoads":loads}))
}

/// Deterministic first-field diagnostic for equality failures and negative controls.
pub fn first_difference(expected: &Value, actual: &Value) -> Option<String> {
    fn walk(a: &Value, b: &Value, path: &str) -> Option<String> {
        match (a, b) {
            (Value::Object(a), Value::Object(b)) => {
                for key in a.keys().chain(b.keys()) {
                    let here = if path.is_empty() {
                        key.clone()
                    } else {
                        format!("{path}.{key}")
                    };
                    match (a.get(key), b.get(key)) {
                        (Some(a), Some(b)) => {
                            if let Some(diff) = walk(a, b, &here) {
                                return Some(diff);
                            }
                        }
                        _ => return Some(format!("{here}: property missing")),
                    }
                }
                None
            }
            (Value::Array(a), Value::Array(b)) => {
                for (i, (a, b)) in a.iter().zip(b).enumerate() {
                    if let Some(diff) = walk(a, b, &format!("{path}[{i}]")) {
                        return Some(diff);
                    }
                }
                (a.len() != b.len()).then(|| format!("{path}: length {} != {}", a.len(), b.len()))
            }
            _ => (a != b).then(|| format!("{path}: expected {a}, actual {b}")),
        }
    }
    walk(expected, actual, "")
}

/// Exercise actual core input order, first-model hull cache reuse and per-type
/// station scales using the immutable production table. Catalog rows come from
/// the independent C# oracle, so this does not depend on H19's decoder.
pub fn resolve(
    root: &std::path::Path,
    catalog: &Value,
) -> Result<Value, Box<dyn std::error::Error>> {
    let hull_rows = catalog["hulls"].as_array().ok_or("expected hulls")?;
    let station_rows = catalog["stations"].as_array().ok_or("expected stations")?;
    let point_lists: Vec<_> = hull_rows.iter().map(points).collect::<Result<_, _>>()?;
    let hulls: Vec<_> = hull_rows
        .iter()
        .zip(&point_lists)
        .map(|(r, p)| {
            Ok(HullRequest {
                model: r["model"].as_str().ok_or("expected model")?,
                length: bits(r, "length")?,
                hardpoints: p,
            })
        })
        .collect::<Result<_, String>>()?;
    let stations: Vec<_> = station_rows
        .iter()
        .map(|r| {
            Ok(StationRequest {
                id: i16::try_from(r["id"].as_i64().ok_or("expected id")?)
                    .map_err(|e| e.to_string())?,
                model: r["model"].as_str().ok_or("expected model")?,
                radius: bits(r, "radius")?,
            })
        })
        .collect::<Result<_, String>>()?;
    let names: Vec<_> = hulls
        .iter()
        .map(|h| h.model)
        .chain(stations.iter().map(|s| s.model))
        .collect();
    let mut sources = std::collections::HashMap::new();
    for &name in &names {
        if let std::collections::hash_map::Entry::Vacant(entry) = sources.entry(name) {
            entry.insert(super::read_model(root, name)?);
        }
    }
    let table = GeometryTable::build(&names, &hulls, &stations, |name| {
        sources
            .get(name)
            .and_then(Option::as_deref)
            .map(File::parse)
            .transpose()
    })?;
    Ok(json!({
        "hulls":hull_rows.iter().zip(&hulls).map(|(r,h)| json!({
            "id":r["id"],"collision":if table.collision(h.model).is_some() {"hull"} else {"sphere"},
            "bay":bay(table.hull_bay(h.model)),
            "muzzles":(-1..=h.hardpoints.len() as i32).map(|m|vector(table.muzzle(h.model,m))).collect::<Vec<_>>(),
        })).collect::<Vec<_>>(),
        "stations":station_rows.iter().zip(&stations).map(|(r,&s)|json!({
            "id":r["id"],"collision":if table.collision(s.model).is_some() {"hull"} else {"sphere"},
            "bay":bay(table.station_bay(s)),"launch":bay(table.station_launch(s)),
        })).collect::<Vec<_>>(),
    }))
}
