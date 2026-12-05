//! RS-H18 compares the frozen C# bundle and independent malformed/pattern
//! outcomes. No C# decoder is translated into the expected-value side.
use allegiance_server::data::{
    canonical::{self, Canonical, first_difference},
    core_parts::{
        Constants, CoreParts, Hull, HullCapabilities, Launcher, Part, PartMask, TechMask,
    },
    igc::{Error, File},
};
use serde_json::{Value, json};
use std::{
    fs,
    path::{Path, PathBuf},
};

fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../..")
}
fn fixture_dir() -> PathBuf {
    root().join("tests/Allegiance.Server.Rust.Tests/fixtures/igc")
}
fn assert_bytes(expected: &Value, actual: &Value, label: &str) {
    assert_eq!(
        canonical::bytes(actual),
        canonical::bytes(expected),
        "{label}: {}",
        first_difference(expected, actual, label).unwrap_or_else(|| "serialization bytes".into())
    );
}
/// Extract an actual committed C# row-array byte span, removing only the
/// enclosing manifest's indentation. Expected rows never use the Rust writer.
fn committed_rows(text: &str, table: &str) -> Vec<u8> {
    let table_start = text.find(&format!("\"name\": \"{table}\"")).unwrap();
    let property = table_start + text[table_start..].find("\"canonical\": ").unwrap();
    let start = property + "\"canonical\": ".len();
    let line_start = text[..property].rfind('\n').unwrap() + 1;
    let indent = property - line_start;
    let mut parser = serde_json::Deserializer::from_str(&text[start..]).into_iter::<Value>();
    parser.next().unwrap().unwrap();
    let raw = &text[start..start + parser.byte_offset()];
    let mut lines = raw.lines();
    let mut result = lines.next().unwrap().to_owned();
    for line in lines {
        assert!(line[..indent].bytes().all(|b| b == b' '));
        result.push('\n');
        result.push_str(&line[indent..]);
    }
    result.push('\n');
    result.into_bytes()
}
fn frame(raw: &[u8], encrypted: bool) -> Result<Value, Error> {
    let f = File::parse(raw, encrypted)?;
    let records: Vec<Value> = f
        .records()
        .map(|r| {
            json!({
                "kind":r.kind.0,"payloadOffset":r.payload_offset,
                "hex":r.payload.iter().map(|b| format!("{b:02x}")).collect::<String>(),
            })
        })
        .collect();
    Ok(
        json!({"wrapper":f.wrapper.name(),"version":f.version,"bodyLength":f.body().len(),"bytesConsumed":f.bytes_consumed(),"isExact":f.is_exact(),"records":records}),
    )
}
#[test]
fn frozen_plain_and_encrypted_tables_are_byte_equal() {
    let bundle = root().join("tools/rs-oracle/bundles/v1");
    let committed = fs::read_to_string(bundle.join("tables.json")).unwrap();
    let tables: Value = serde_json::from_str(&committed).unwrap();
    let mut previous = None;
    for input in tables["inputs"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|i| i["locator"].as_str().unwrap().contains("core"))
    {
        let locator = input["locator"].as_str().unwrap();
        let raw = fs::read(bundle.join(locator)).unwrap();
        let encrypted = input["encrypted"].as_bool().unwrap();
        let file = File::parse(&raw, encrypted).unwrap();
        let core = CoreParts::load(&file).unwrap();
        let actual = core.dump_input(&file, &raw, locator, encrypted);
        let mut expected = input.clone();
        expected["tables"].as_array_mut().unwrap().retain(|t| {
            ["Constants", "HullTypes", "Launchers", "PartTypes"]
                .contains(&t["name"].as_str().unwrap())
        });
        assert_bytes(&expected, &actual, locator);
        // The independently committed SHA fixes exact .NET bytes, beyond JSON equality.
        for table in actual["tables"].as_array().unwrap() {
            assert_eq!(
                canonical::bytes(&table["canonical"]),
                committed_rows(&committed, table["name"].as_str().unwrap()),
                "{locator}: committed C# row bytes"
            );
            assert_eq!(
                canonical::sha256(&canonical::bytes(&table["canonical"])),
                table["sha256"]
            );
        }
        let rows = core.canonical_tables();
        if let Some(previous) = &previous {
            assert_bytes(previous, &rows, "plain/encrypted");
        }
        previous = Some(rows);
    }
}
#[test]
fn all_independent_csharp_pattern_and_refusal_cases_match() {
    let dir = fixture_dir();
    let cases: Value = serde_json::from_slice(&fs::read(dir.join("cases.json")).unwrap()).unwrap();
    for case in cases["cases"].as_array().unwrap() {
        let name = case["name"].as_str().unwrap();
        let raw = fs::read(dir.join(format!("{name}.bin"))).unwrap();
        let actual = match case["api"].as_str().unwrap() {
            "constants" => Constants::decode(&raw).map(|v| v.canonical()),
            "hull" => Hull::decode(&raw).map(|v| v.canonical()),
            "part" => Part::decode(&raw).map(|v| v.canonical()),
            "launcher" => Launcher::decode(&raw).map(|v| v.canonical()),
            "frame" => frame(&raw, case["encrypted"].as_bool().unwrap()),
            "core" => File::parse(&raw, false)
                .and_then(|f| CoreParts::load(&f))
                .map(|v| v.canonical_tables()),
            api => panic!("unknown oracle API {api}"),
        };
        match actual {
            Ok(value) => {
                assert!(
                    case["error"].is_null(),
                    "{name}: expected refusal {}",
                    case["error"]
                );
                assert_bytes(&case["outcome"], &value, name);
            }
            Err(error) => {
                assert_eq!(error.class(), case["error"]["class"], "{name}");
                assert_eq!(error.to_string(), case["error"]["message"], "{name}");
            }
        }
    }
}
#[test]
fn float_bit_sensitivity_names_table_row_and_field() {
    let mut raw = fs::read(root().join("tools/rs-oracle/bundles/v1/synthetic-core.igc")).unwrap();
    let file = File::parse(&raw, false).unwrap();
    let expected = CoreParts::load(&file).unwrap().canonical_tables();
    let offset = file
        .records()
        .find(|r| r.kind.0 == 34)
        .unwrap()
        .payload_offset
        + 8;
    raw[offset] ^= 1;
    let file = File::parse(&raw, false).unwrap();
    let actual = CoreParts::load(&file).unwrap().canonical_tables();
    assert_eq!(
        first_difference(&expected["Constants"], &actual["Constants"], "Constants").unwrap(),
        "Constants[0].FloatConstants[0].f32: expected \"80000000\", got \"80000001\""
    );
    assert_ne!(
        canonical::sha256(&canonical::bytes(&expected)),
        canonical::sha256(&canonical::bytes(&actual))
    );
}
#[test]
fn plain_framing_borrows_body_and_payloads() {
    let raw = fs::read(root().join("tools/rs-oracle/bundles/v1/synthetic-core.igc")).unwrap();
    let file = File::parse(&raw, false).unwrap();
    assert!(file.is_borrowed());
    assert_eq!(file.body().as_ptr(), raw[8..].as_ptr());
    for r in file.records() {
        assert_eq!(r.payload.as_ptr(), file.body()[r.payload_offset..].as_ptr());
    }
    let raw =
        fs::read(root().join("tools/rs-oracle/bundles/v1/synthetic-core-encrypted.igc")).unwrap();
    assert!(!File::parse(&raw, true).unwrap().is_borrowed());
}
#[test]
fn dense_indices_preserve_signed_id_and_input_order() {
    let raw = fs::read(fixture_dir().join("core-pattern.bin")).unwrap();
    let core = CoreParts::load(&File::parse(&raw, false).unwrap()).unwrap();
    let ids: Vec<i16> = core.parts.rows().iter().map(|r| r.part_id).collect();
    assert_eq!(ids, [-1, -4, -5, -7, -6]);
    for (i, id) in ids.iter().enumerate() {
        assert_eq!(core.parts.index(*id), Some(i));
        assert!(std::ptr::eq(
            core.parts.get(*id).unwrap(),
            &core.parts.rows()[i]
        ));
    }
    assert!(core.parts.get(i16::MIN).is_none());
    assert!(core.parts.get(i16::MAX).is_none());
}
#[test]
fn bitsets_keep_sign_unknown_and_high_tech_bits() {
    assert!(HullCapabilities(i16::MIN | 4).contains(HullCapabilities::BUILDER));
    assert!(HullCapabilities(i16::MIN | 4).contains(HullCapabilities::LIFEPOD));
    assert!(!HullCapabilities(4).contains(HullCapabilities::BUILDER));
    assert!(PartMask(-1).contains(PartMask(i16::MIN)));
    let mut a = TechMask([0; 50]);
    a.0[49] = 128;
    assert!(a.contains_all(&a));
    assert!(!TechMask([0; 50]).contains_all(&a));
}
#[test]
fn bounded_parsers_do_not_panic_on_every_prefix_or_boundary_length() {
    let raw = fs::read(fixture_dir().join("core-pattern.bin")).unwrap();
    for n in 0..raw.len() {
        let _ = File::parse(&raw[..n], false);
        let _ = File::parse(&raw[..n], true);
    }
    for size in 0..650 {
        let b = vec![0; size];
        let _ = Hull::decode(&b);
        let _ = Part::decode(&b);
        let _ = Constants::decode(&b);
        let _ = Launcher::decode(&b);
    }
    for value in [i32::MIN, -1, 0, 1, i32::MAX - 6, i32::MAX - 5, i32::MAX] {
        let mut altered = raw.clone();
        altered[10..14].copy_from_slice(&value.to_le_bytes());
        let _ = File::parse(&altered, false);
    }
}
#[test]
fn sha256_published_controls() {
    assert_eq!(
        canonical::sha256(b""),
        "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
    );
    assert_eq!(
        canonical::sha256(b"abc"),
        "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    );
    assert_eq!(
        canonical::sha256(&vec![b'a'; 1_000_000]),
        "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0"
    );
}
