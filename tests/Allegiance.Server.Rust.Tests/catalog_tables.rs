//! RS-H19 independent C# rows for every static/core and map table.
use allegiance_server::data::{
    canonical::{self, first_difference},
    catalog::{MissionMap, StaticCore},
    igc::{File, Wrapper},
};
use serde_json::Value;
use std::{
    fs,
    path::{Path, PathBuf},
};
fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../..")
}
#[test]
fn all_frozen_tables_equal_csharp() {
    let dir = root().join("tools/rs-oracle/bundles/v1");
    let tables: Value =
        serde_json::from_slice(&fs::read(dir.join("tables.json")).unwrap()).unwrap();
    for input in tables["inputs"].as_array().unwrap() {
        let locator = input["locator"].as_str().unwrap();
        let raw = fs::read(dir.join(locator)).unwrap();
        let encrypted = input["encrypted"].as_bool().unwrap();
        let file = File::parse(&raw, encrypted).unwrap();
        let actual = if file.wrapper == Wrapper::DataSize {
            MissionMap::load(&file)
                .unwrap()
                .dump_input(&file, &raw, locator, encrypted)
        } else {
            StaticCore::load(&file)
                .unwrap()
                .dump_input(&file, &raw, locator, encrypted)
        };
        if let Some(diff) = first_difference(input, &actual, locator) {
            panic!("{diff}");
        }
        for table in actual["tables"].as_array().unwrap() {
            assert_eq!(
                canonical::sha256(&canonical::bytes(&table["canonical"])),
                table["sha256"]
            );
        }
    }
}

use allegiance_server::data::{
    canonical::Canonical,
    catalog::Expendable,
    catalog_files,
    core_cache::CoreCache,
    records::*,
    research::{self, ResearchPlan, ResearchSettings},
};
use serde_json::json;
use std::{
    path::PathBuf as PB,
    sync::{
        Arc,
        atomic::{AtomicUsize, Ordering},
    },
};
fn fixtures() -> PB {
    root().join("tests/Allegiance.Server.Rust.Tests/fixtures/catalog")
}
struct Temp(PB);
impl Temp {
    fn new() -> Self {
        static NEXT: AtomicUsize = AtomicUsize::new(0);
        let path = std::env::temp_dir().join(format!(
            "rsh19-rust-{}-{}",
            std::process::id(),
            NEXT.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir_all(&path).unwrap();
        Self(path)
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        fs::remove_dir_all(&self.0).unwrap();
    }
}
fn core(raw: &[u8]) -> StaticCore {
    StaticCore::load(&File::parse(raw, false).unwrap()).unwrap()
}
fn cache_outcome(graph: &[u8]) -> Value {
    let tmp = Temp::new();
    let path = tmp.0.join("core.igc");
    fs::write(&path, graph).unwrap();
    let cache = CoreCache::default();
    let mut a = cache.load_binary("Synthetic", &path, false).unwrap();
    let old = Arc::clone(&a.core);
    let b = cache
        .load_binary("SYNTHETIC", Path::new("missing"), false)
        .unwrap();
    let shared = Arc::ptr_eq(&old, &b.core);
    let mut changed = graph.to_vec();
    changed[0] = 124;
    fs::write(&path, &changed).unwrap();
    let cached = cache
        .read_version("synthetic", Path::new("missing"))
        .unwrap();
    a.release();
    a.release();
    let retained = cache.retain(&old).is_some();
    drop(b);
    let retired = cache.retain(&old).is_none();
    let changed = cache.read_version("Synthetic", &path).unwrap();
    let next = cache.load_binary("Synthetic", &path, false).unwrap();
    let reloaded = !Arc::ptr_eq(&old, &next.core);
    json!({"shared":shared,"cached":cached,"retained":retained,"retired":retired,"changed":changed,"reloaded":reloaded,"oldVersion":old.version,"newVersion":next.core.version})
}
#[test]
fn every_independent_csharp_catalog_outcome_matches() {
    let dir = fixtures();
    let cases: Value = serde_json::from_slice(&fs::read(dir.join("cases.json")).unwrap()).unwrap();
    let graph = fs::read(dir.join("research-core.bin")).unwrap();
    let research_core = core(&graph);
    for case in cases["cases"].as_array().unwrap() {
        let name = case["name"].as_str().unwrap();
        let api = case["api"].as_str().unwrap();
        let raw = if api == "cache" || api == "cache-version" {
            Vec::new()
        } else {
            fs::read(dir.join(format!("{name}.bin"))).unwrap()
        };
        let result: Result<Value, (String, String)> = (|| {
            let binary = match api {
                "projectile" => Projectile::decode(&raw).map(|v| v.canonical()),
                "missile" => Missile::decode(&raw).map(|v| v.canonical()),
                "mine" => Mine::decode(&raw).map(|v| v.canonical()),
                "probe" => Probe::decode(&raw).map(|v| v.canonical()),
                "chaff" => Chaff::decode(&raw).map(|v| v.canonical()),
                "civilization" => Civilization::decode(&raw).map(|v| v.canonical()),
                "station-type" => StationType::decode(&raw).map(|v| v.canonical()),
                "development" => Development::decode(&raw).map(|v| v.canonical()),
                "drone" => Drone::decode(&raw).map(|v| v.canonical()),
                "treasure-set" => TreasureSet::decode(&raw).map(|v| v.canonical()),
                "cluster" => Cluster::decode(&raw).map(|v| v.canonical()),
                "warp" => Warp::decode(&raw).map(|v| v.canonical()),
                "station" => Station::decode(&raw).map(|v| v.canonical()),
                "asteroid" => Asteroid::decode(&raw).map(|v| v.canonical()),
                "treasure" => Treasure::decode(&raw).map(|v| v.canonical()),
                "buoy" => Buoy::decode(&raw).map(|v| v.canonical()),
                "core" => File::parse(&raw, case["encrypted"].as_bool().unwrap())
                    .and_then(|f| StaticCore::load(&f))
                    .map(|v| v.canonical_tables()),
                "map" => File::parse(&raw, false)
                    .and_then(|f| MissionMap::load(&f))
                    .map(|v| v.canonical_tables()),
                "crossref" => {
                    let core = core(&raw);
                    let map = MissionMap::load(
                        &File::parse(
                            &fs::read(dir.join("map-pattern-duplicates.bin")).unwrap(),
                            false,
                        )
                        .unwrap(),
                    )
                    .unwrap();
                    Ok(core.validate(Some(&map)).canonical())
                }
                "launcher-resolution" => {
                    let c = core(&raw);
                    let rows:Vec<_>=c.launchers.rows().iter().map(|l|{
      let e=c.expendable(l.part_id);let part=e.map(|e|json!({"EquipmentType":match e {Expendable::Missile(_)=>2,Expendable::Mine(_)|Expendable::Probe(_)=>3,Expendable::Chaff(_)=>0},"expendable":l.expendabletype_id}));json!({"id":l.part_id,"part":part})
     }).collect();
                    Ok(Value::Array(rows))
                }
                "maps" => {
                    Ok(catalog_files::parse_maps(std::str::from_utf8(&raw).unwrap()).canonical())
                }
                "ranks" => {
                    Ok(catalog_files::parse_ranks(std::str::from_utf8(&raw).unwrap()).canonical())
                }
                "ranks-bytes" => {
                    let tmp = Temp::new();
                    let path = tmp.0.join("ranks.txt");
                    fs::write(&path, &raw).unwrap();
                    Ok(catalog_files::load_ranks(&path).unwrap().canonical())
                }
                "plan-file-missing" | "plan-parent-missing" => {
                    let temp = Temp::new();
                    let path = temp.0.join(if api == "plan-file-missing" {
                        "absent.json"
                    } else {
                        "absent/plan.json"
                    });
                    return ResearchPlan::read(&path)
                        .map(|p| p.canonical())
                        .map_err(|e| {
                            (
                                e.class.into(),
                                e.message.replace(temp.0.to_str().unwrap(), "$TEMP"),
                            )
                        });
                }
                "maps-resolve" => {
                    let d: Value = serde_json::from_slice(&raw).unwrap();
                    let maps = catalog_files::parse_maps(d["text"].as_str().unwrap());
                    let selection = d["selection"].as_str().unwrap();
                    let teams = d["teams"].as_i64().unwrap() as i32;
                    let regular = catalog_files::resolve_map(&maps, selection, teams);
                    let claimed = catalog_files::resolve_claimed_map(&maps, selection, teams);
                    Ok(
                        json!({"regular":regular,"claimed":claimed.is_some(),"catalogFile":claimed.unwrap_or_default()}),
                    )
                }
                "plan-read" | "plan-validate" => {
                    return ResearchPlan::parse(
                        std::str::from_utf8(&raw).unwrap(),
                        "$TEMP/plan.json",
                    )
                    .and_then(|p| {
                        if api == "plan-validate" {
                            research::validate(
                                &research_core,
                                "Synthetic",
                                &p,
                                &ResearchSettings::default(),
                            )?;
                        }
                        Ok(p.canonical())
                    })
                    .map_err(|e| (e.class.into(), e.message));
                }
                "plan-directory" => {
                    let d: Value = serde_json::from_slice(&raw).unwrap();
                    let tmp = Temp::new();
                    let directory = tmp.0.join("plans");
                    let order: Vec<&str> = if let Some(names) = d["fileOrder"].as_array() {
                        names.iter().map(|n| n.as_str().unwrap()).collect()
                    } else {
                        d["files"]
                            .as_object()
                            .unwrap()
                            .keys()
                            .map(String::as_str)
                            .collect()
                    };
                    for name in order {
                        fs::create_dir_all(directory.join("Synthetic")).unwrap();
                        fs::write(
                            directory.join("Synthetic").join(name),
                            d["files"][name].as_str().unwrap(),
                        )
                        .unwrap();
                    }

                    let result = if d["operation"] == "directory" {
                        research::validate_directory(&research_core, "Synthetic", &directory)
                            .map(|p| p.canonical())
                    } else {
                        if d["operation"] == "override" {
                            fs::create_dir_all(tmp.0.join("showcase-plans/Synthetic")).unwrap();
                            fs::write(
                                tmp.0.join("showcase-plans/Synthetic/bundled.json"),
                                "invalid bundled input must be ignored",
                            )
                            .unwrap();
                        }
                        let settings = ResearchSettings {
                            allow_developments: !d["disable"].as_bool().unwrap(),
                            ..ResearchSettings::default()
                        };
                        research::select(
                            &research_core,
                            "Synthetic",
                            0,
                            &directory,
                            d["selection"].as_str().unwrap(),
                            &settings,
                        )
                        .map(|s| json!({"Plan":s.plan.canonical(),"Message":s.message}))
                    };
                    return result.map_err(|e| {
                        (
                            e.class.into(),
                            e.message.replace(tmp.0.to_str().unwrap(), "$TEMP"),
                        )
                    });
                }
                "cache-name" => {
                    let d: Value = serde_json::from_slice(&raw).unwrap();
                    let cache = CoreCache::default();
                    let first = cache
                        .load_with(d["name"].as_str().unwrap(), || Ok::<_, ()>(core(&graph)))
                        .unwrap();
                    let second =
                        cache.load_with(d["alias"].as_str().unwrap(), || Err::<StaticCore, _>(()));
                    Ok(Value::Bool(
                        second.is_ok_and(|l| Arc::ptr_eq(&l.core, &first.core)),
                    ))
                }
                "plan-generate" => {
                    return research::generate(
                        &core(&raw),
                        "Synthetic",
                        0,
                        &ResearchSettings::default(),
                    )
                    .map(|p| p.canonical())
                    .map_err(|e| (e.class.into(), e.message));
                }
                "cache" => Ok(cache_outcome(&graph)),
                "cache-version" => {
                    let tmp = Temp::new();
                    let cache = CoreCache::default();
                    fs::write(tmp.0.join("header.igc"), 456i32.to_le_bytes()).unwrap();
                    fs::create_dir(tmp.0.join("text")).unwrap();
                    fs::write(tmp.0.join("text/Constants.csv"), "not parsed").unwrap();
                    Ok(
                        json!({"header":cache.read_version("other",&tmp.0.join("header")).unwrap(),"text":cache.read_version("text",&tmp.0.join("text")).unwrap(),"missing":cache.read_version("missing",&tmp.0.join("missing")).unwrap()}),
                    )
                }
                _ => panic!("unhandled {api}"),
            };
            binary.map_err(|e| (e.class().into(), e.to_string()))
        })();
        match result {
            Ok(actual) => {
                assert!(
                    case["error"].is_null(),
                    "{name}: expected {}",
                    case["error"]
                );
                if let Some(diff) = first_difference(&case["outcome"], &actual, name) {
                    panic!("{diff}");
                }
            }
            Err((class, message)) => {
                assert_eq!(class, case["error"]["class"], "{name}: {message}");
                // STJ and serde retain their own JSON parser diagnostics. Refusal class is
                // the contract there; business/data/cache messages remain exact.
                if class != "System.Text.Json.JsonException" {
                    assert_eq!(message, case["error"]["message"], "{name}");
                }
            }
        }
    }
}
#[test]
fn every_new_decoder_is_bounded_on_every_prefix() {
    let dir = fixtures();
    macro_rules! prefix {
        ($name:literal,$ty:ty) => {{
            let raw = fs::read(dir.join(concat!($name, "-pattern.bin"))).unwrap();
            for n in 0..=raw.len() {
                let _ = <$ty>::decode(&raw[..n]);
            }
        }};
    }
    prefix!("projectile", Projectile);
    prefix!("missile", Missile);
    prefix!("mine", Mine);
    prefix!("probe", Probe);
    prefix!("chaff", Chaff);
    prefix!("civilization", Civilization);
    prefix!("station-type", StationType);
    prefix!("development", Development);
    prefix!("drone", Drone);
    prefix!("treasure-set", TreasureSet);
    prefix!("cluster", Cluster);
    prefix!("warp", Warp);
    prefix!("station", Station);
    prefix!("asteroid", Asteroid);
    prefix!("treasure", Treasure);
    prefix!("buoy", Buoy);
}
#[test]
fn flipped_new_table_bit_names_row_and_field() {
    let mut raw = fs::read(root().join("tools/rs-oracle/bundles/v1/synthetic-core.igc")).unwrap();
    let file = File::parse(&raw, false).unwrap();
    let before = StaticCore::load(&file).unwrap().canonical_tables();
    let offset = file
        .records()
        .find(|r| r.kind.0 == 31)
        .unwrap()
        .payload_offset
        + 8
        + 368;
    raw[offset] ^= 1;
    let after = core(&raw).canonical_tables();
    assert_eq!(
        first_difference(&before, &after, "").unwrap(),
        ".StationTypes[0].MaxArmorHitPoints.f32: expected \"00000000\", got \"00000001\""
    );
}

/// Extract actual .NET row bytes from the frozen manifest. Only enclosing
/// manifest indentation is removed; expected rows are never Rust-serialized.
fn committed_rows(text: &str, table: &str) -> Vec<u8> {
    let start = text.find(&format!("\"name\": \"{table}\"")).unwrap();
    let property = start + text[start..].find("\"canonical\": ").unwrap();
    let value_start = property + "\"canonical\": ".len();
    let indent = property - (text[..property].rfind('\n').unwrap() + 1);
    let mut parser = serde_json::Deserializer::from_str(&text[value_start..]).into_iter::<Value>();
    parser.next().unwrap().unwrap();
    let raw = &text[value_start..value_start + parser.byte_offset()];
    let mut lines = raw.lines();
    let mut out = lines.next().unwrap().to_string();
    for line in lines {
        assert!(line[..indent].bytes().all(|b| b == b' '));
        out.push('\n');
        out.push_str(&line[indent..]);
    }
    out.push('\n');
    out.into_bytes()
}
#[test]
fn every_frozen_core_and_map_row_is_exact_csharp_bytes() {
    let dir = root().join("tools/rs-oracle/bundles/v1");
    let committed = fs::read_to_string(dir.join("tables.json")).unwrap();
    for name in [
        "synthetic-core.igc",
        "synthetic-core-encrypted.igc",
        "synthetic-map.igc",
    ] {
        let raw = fs::read(dir.join(name)).unwrap();
        let file = File::parse(&raw, name.contains("encrypted")).unwrap();
        let rows = if file.wrapper == Wrapper::DataSize {
            MissionMap::load(&file).unwrap().canonical_tables()
        } else {
            StaticCore::load(&file).unwrap().canonical_tables()
        };
        for (table, rows) in rows.as_object().unwrap() {
            assert_eq!(
                canonical::bytes(rows),
                committed_rows(&committed, table),
                "{name}/{table}"
            );
        }
    }
}
#[test]
fn complete_dense_indices_and_map_import_order_are_preserved() {
    let dir = fixtures();
    let raw = fs::read(dir.join("core-all-pattern.bin")).unwrap();
    let c = core(&raw);
    macro_rules! check {
        ($field:ident,$id:ident) => {
            for (i, row) in c.$field.rows().iter().enumerate() {
                assert_eq!(c.$field.index(row.$id), Some(i));
                assert!(std::ptr::eq(c.$field.get(row.$id).unwrap(), row));
            }
        };
    }
    check!(projectiles, projectile_type_id);
    check!(missiles, expendable_type_id);
    check!(mines, expendable_type_id);
    check!(probes, expendable_type_id);
    check!(chaff, expendable_type_id);
    check!(civilizations, civilization_id);
    check!(stations, station_type_id);
    check!(developments, development_id);
    check!(drones, drone_type_id);
    check!(treasure_sets, treasure_set_id);
    let raw = fs::read(dir.join("map-pattern-duplicates.bin")).unwrap();
    let m = MissionMap::load(&File::parse(&raw, false).unwrap()).unwrap();
    assert_eq!(
        m.imported_model_order
            .iter()
            .map(|r| r.0.0)
            .collect::<Vec<_>>(),
        [7, 7, 1, 1, 5, 5]
    );
    assert_eq!(m.clusters.len(), 2);
    assert_eq!(m.clusters[0].cluster_id, m.clusters[1].cluster_id);
}
#[test]
fn failed_cache_loads_publish_nothing_and_detached_cores_cannot_retain() {
    let cache = CoreCache::default();
    assert!(
        cache
            .load_with("core", || Err::<StaticCore, _>("bad core"))
            .is_err()
    );
    let raw = fs::read(fixtures().join("research-core.bin")).unwrap();
    let first = cache.load_with("core", || Ok::<_, ()>(core(&raw))).unwrap();
    let independent = Arc::new(core(&raw));
    assert!(cache.retain(&independent).is_none());
    let detached = Arc::clone(&first.core);
    drop(first);
    assert!(cache.retain(&detached).is_none());
    assert_eq!(detached.version, 123);
}
#[test]
fn missing_catalog_files_and_override_directory_selection_match() {
    let t = Temp::new();
    assert!(
        catalog_files::load_maps(&t.0.join("missing"))
            .unwrap()
            .is_empty()
    );
    assert!(
        catalog_files::load_ranks(&t.0.join("missing"))
            .unwrap()
            .is_empty()
    );
    assert_eq!(
        research::plan_directory(&t.0, None),
        t.0.join("showcase-plans")
    );
    let overrides = t.0.join("operator-plans");
    assert_eq!(research::plan_directory(&t.0, Some(&overrides)), overrides);
}
