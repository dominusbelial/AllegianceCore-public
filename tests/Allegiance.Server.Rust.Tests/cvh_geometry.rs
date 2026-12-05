#![forbid(unsafe_code)]
use allegiance_server::data::{
    canonical,
    cvh::{self, dump},
};
use serde_json::Value;
use std::path::PathBuf;
fn fixtures() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/cvh")
}
fn json(name: &str) -> Value {
    serde_json::from_slice(&std::fs::read(fixtures().join(name)).unwrap()).unwrap()
}
#[test]
fn all_csharp_fixture_bytes_and_refusals() {
    let cases = json("cases.json");
    for case in cases.as_array().unwrap() {
        let name = case["name"].as_str().unwrap();
        let text = case["file"]
            .as_str()
            .map(|f| cvh::decode_text(&std::fs::read(fixtures().join(f)).unwrap()).into_owned());
        let actual = dump::decode(
            text.as_deref(),
            dump::bits(case, "length").unwrap(),
            dump::bits(case, "radius").unwrap(),
            &dump::points(case).unwrap(),
        );
        let expected = std::fs::read(fixtures().join(format!("{name}.json"))).unwrap();
        let bytes = canonical::bytes(&actual);
        assert!(
            bytes == expected,
            "{name}: {:?}",
            dump::first_difference(&serde_json::from_slice(&expected).unwrap(), &actual)
        );
    }
}
#[test]
fn caches_match_actual_csharp_requests_byte_for_byte() {
    let text = std::fs::read_to_string(fixtures().join("single.cvh")).unwrap();
    let actual = dump::cache(Some(&text), &json("cache-requests.json")).unwrap();
    let expected = std::fs::read(fixtures().join("cache.json")).unwrap();
    assert!(
        canonical::bytes(&actual) == expected,
        "{:?}",
        dump::first_difference(&serde_json::from_slice(&expected).unwrap(), &actual)
    );
}
#[test]
fn float_bit_negative_control_names_hull_and_field() {
    let text = std::fs::read_to_string(fixtures().join("single.cvh")).unwrap();
    let expected = dump::decode(Some(&text), 13.25, 7.75, dump::HARDPOINTS);
    let mut file = cvh::File::parse(&text).unwrap();
    file.vertices[0].position[2] = f32::from_bits(file.vertices[0].position[2].to_bits() ^ 1);
    let mut actual = expected.clone();
    actual["file"] = dump::model(&file);
    let difference = dump::first_difference(&expected, &actual).unwrap();
    assert!(
        difference.starts_with("file.hulls[0].vertices[0].position[2].f32:"),
        "{difference}"
    );
    assert!(
        difference.contains("c0600000") && difference.contains("c0600001"),
        "{difference}"
    );
}
#[test]
fn borrowed_names_and_flat_ranges_preserve_file_order() {
    let text = std::fs::read_to_string(fixtures().join("multi.cvh")).unwrap();
    let file = cvh::File::parse(&text).unwrap();
    assert_eq!(file.hulls[0].vertices, 0..2);
    assert_eq!(file.hulls[1].vertices, 2..4);
    assert_eq!(file.vertices[2].adjacencies, 4..6);
    assert_eq!(file.adjacencies, [0, 1, 1, 0, 0, 1, 1, 0]);
    let range = text.as_ptr() as usize..text.as_ptr() as usize + text.len();
    for frame in &file.frames {
        assert!(range.contains(&(frame.name.as_ptr() as usize)));
    }
    assert_eq!(
        file.frame("gun").unwrap().position[0].to_bits(),
        (-1.25_f32).to_bits()
    );
    assert!(file.frame("GUN").is_none());
}
#[test]
fn table_loads_each_exact_model_once_and_is_send_sync() {
    fn send_sync<T: Send + Sync>() {}
    send_sync::<cvh::GeometryTable<'_>>();
    let text = std::fs::read_to_string(fixtures().join("single.cvh")).unwrap();
    let points = ["gun"];
    let hulls = [cvh::HullRequest {
        model: "model",
        length: 13.25,
        hardpoints: &points,
    }];
    let stations = [cvh::StationRequest {
        id: 1,
        model: "model",
        radius: 7.75,
    }];
    let mut loads = Vec::new();
    let table = cvh::GeometryTable::build(
        &["model", "missing", "model", "Model"],
        &hulls,
        &stations,
        |name| {
            loads.push(name.to_owned());
            if name == "model" {
                cvh::File::parse(&text).map(Some)
            } else {
                Ok(None)
            }
        },
    )
    .unwrap();
    assert_eq!(loads, ["model", "missing", "Model"]);
    assert_eq!(table.model_count(), 3);
    assert!(table.collision("missing").is_none());
    assert!(table.hull_bay("model").is_some());
    assert_eq!(table.muzzle("model", -1), [0.0; 3]);
    assert_eq!(table.muzzle("model", 1), [0.0; 3]);
    assert_eq!(table.muzzle("missing", 0), [0.0; 3]);
}
#[test]
fn malformed_existing_model_propagates_instead_of_sphere_fallback() {
    let result =
        cvh::GeometryTable::build(&["bad"], &[], &[], |_| cvh::File::parse("broken").map(Some));
    assert_eq!(
        result.err().unwrap().message,
        "line 1: expected 5 floats (radius ee.x ee.y ee.z erm), got 1."
    );
}

#[test]
fn filesystem_resolver_matches_extension_case_missing_and_bom_contract() {
    // An isolated synthetic filesystem: no environment or private artwork needed.
    let root = std::env::temp_dir().join(format!("rs-h20-cvh-{}", std::process::id()));
    std::fs::create_dir_all(&root).unwrap();
    let content = std::fs::read(fixtures().join("utf16-be.cvh")).unwrap();
    std::fs::write(root.join("model.cvh"), content).unwrap();
    let loaded = cvh::read_model(&root, "model").unwrap().unwrap();
    assert!(cvh::File::parse(&loaded).is_ok());
    assert!(cvh::read_model(&root, "absent").unwrap().is_none());
    assert!(cvh::read_model(&root, "model.cvh").unwrap().is_none());
    // Match host filesystem case rules (Linux case-sensitive; Windows may fold).
    assert_eq!(
        cvh::read_model(&root, "Model").unwrap().is_some(),
        root.join("Model.cvh").is_file()
    );
    std::fs::create_dir(root.join("directory.cvh")).unwrap();
    assert!(cvh::read_model(&root, "directory").unwrap().is_none());
    std::fs::remove_dir_all(root).unwrap();
}
