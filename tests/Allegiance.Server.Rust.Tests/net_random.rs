//! Independent .NET 10 production Random output: 8 seeds × 100k draws ×
//! each method plus a mixed sequence. Hashes/prefixes only, no generated goldens.
use allegiance_server::data::{canonical, net_random::NetRandom};
use serde_json::Value;
fn fixture() -> Value {
    serde_json::from_str(include_str!("fixtures/topology/random.json")).unwrap()
}
#[test]
fn hundred_thousand_draws_per_method_and_seed() {
    let maximum = [0, 1, 2, 100, i32::MAX, 65536, 17];
    let ranges = [
        (0, 0),
        (-1, 0),
        (0, i32::MAX),
        (i32::MIN, i32::MAX),
        (i32::MIN, 0),
        (-1, i32::MAX),
        (i32::MIN, -1),
        (i32::MAX, i32::MAX),
        (-12345, 67890),
        (-99, -2),
    ];
    for case in fixture()["Cases"].as_array().unwrap() {
        let seed = case["Seed"].as_i64().unwrap() as i32;
        let method = case["Method"].as_str().unwrap();
        let mut rng = NetRandom::new(seed);
        let count = case["Count"].as_u64().unwrap() as usize;
        assert!(count >= 100000);
        let mut bytes = Vec::with_capacity(count * 8);
        for i in 0..count {
            let op = if method == "Mixed" {
                ["Next", "NextMax", "NextRange", "NextDouble"][i % 4]
            } else {
                method
            };
            let (min, max) = ranges[i % ranges.len()];
            let value = match op {
                "Next" => rng.next_i32() as u32 as u64,
                "NextMax" => rng.next_max(maximum[i % maximum.len()]).unwrap() as u32 as u64,
                "NextRange" => rng.next_range(min, max).unwrap() as u32 as u64,
                "NextDouble" => rng.next_double().to_bits(),
                _ => panic!("unknown oracle operation"),
            };
            if i < 8 {
                assert_eq!(
                    value,
                    case["Prefix"][i].as_u64().unwrap(),
                    "seed={seed} method={method} draw={i}"
                );
            }
            bytes.extend_from_slice(&value.to_le_bytes());
        }
        assert_eq!(
            canonical::sha256(&bytes),
            case["Sha256"].as_str().unwrap(),
            "seed={seed} method={method}"
        );
        assert_eq!(rng.next_i32() as i64, case["NextAfter"].as_i64().unwrap());
    }
}
#[test]
fn invalid_bounds_preserve_state_and_exact_refusals() {
    for case in fixture()["Errors"].as_array().unwrap() {
        let mut rng = NetRandom::new(42);
        let a = case["Arg0"].as_i64().unwrap() as i32;
        let b = case["Arg1"].as_i64().unwrap() as i32;
        let error = if case["Method"] == "NextMax" {
            rng.next_max(a)
        } else {
            rng.next_range(a, b)
        }
        .unwrap_err();
        assert_eq!(error.class(), case["Class"].as_str().unwrap());
        assert_eq!(error.message(), case["Message"].as_str().unwrap());
        assert_eq!(rng.next_i32() as i64, case["NextAfter"].as_i64().unwrap());
    }
}
