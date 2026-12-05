//! RS-H06 only: manifest integrity and CRC; the packet codec belongs to RS-H08.
use serde_json::Value;
use std::{fs, path::Path};

// Test-only SHA-256, FIPS 180-4 section 6.2. No new production dependency.
fn sha256(bytes: &[u8]) -> String {
    const K: [u32; 64] = [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4,
        0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe,
        0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f,
        0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7,
        0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc,
        0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b,
        0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070, 0x19a4c116,
        0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7,
        0xc67178f2,
    ];
    let mut state: [u32; 8] = [
        0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab,
        0x5be0cd19,
    ];
    let mut padded = bytes.to_vec();
    padded.push(0x80);
    while padded.len() % 64 != 56 {
        padded.push(0);
    }
    padded.extend_from_slice(&((bytes.len() as u64) * 8).to_be_bytes());
    for block in padded.chunks_exact(64) {
        let mut w = [0u32; 64];
        for (i, chunk) in block.chunks_exact(4).enumerate() {
            w[i] = u32::from_be_bytes(chunk.try_into().unwrap());
        }
        for i in 16..64 {
            let s0 = w[i - 15].rotate_right(7) ^ w[i - 15].rotate_right(18) ^ (w[i - 15] >> 3);
            let s1 = w[i - 2].rotate_right(17) ^ w[i - 2].rotate_right(19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16]
                .wrapping_add(s0)
                .wrapping_add(w[i - 7])
                .wrapping_add(s1);
        }
        let [mut a, mut b, mut c, mut d, mut e, mut f, mut g, mut h] = state;
        for i in 0..64 {
            let s1 = e.rotate_right(6) ^ e.rotate_right(11) ^ e.rotate_right(25);
            let ch = (e & f) ^ (!e & g);
            let t1 = h
                .wrapping_add(s1)
                .wrapping_add(ch)
                .wrapping_add(K[i])
                .wrapping_add(w[i]);
            let s0 = a.rotate_right(2) ^ a.rotate_right(13) ^ a.rotate_right(22);
            let maj = (a & b) ^ (a & c) ^ (b & c);
            let t2 = s0.wrapping_add(maj);
            h = g;
            g = f;
            f = e;
            e = d.wrapping_add(t1);
            d = c;
            c = b;
            b = a;
            a = t1.wrapping_add(t2);
        }
        for (s, v) in state.iter_mut().zip([a, b, c, d, e, f, g, h]) {
            *s = s.wrapping_add(v);
        }
    }
    state.iter().map(|s| format!("{s:08x}")).collect()
}
fn unhex(s: &str) -> Vec<u8> {
    assert_eq!(s.len() % 2, 0);
    s.as_bytes()
        .chunks_exact(2)
        .map(|c| u8::from_str_radix(std::str::from_utf8(c).unwrap(), 16).unwrap())
        .collect()
}
// Native _Utility/CRC.cpp:162-176: reflected IEEE, all-ones seed,
// no final XOR, and a zero result maps to one.
fn crc(bytes: &[u8]) -> u32 {
    let mut crc = u32::MAX;
    for &byte in bytes {
        crc ^= u32::from(byte);
        for _ in 0..8 {
            crc = (crc >> 1) ^ if crc & 1 == 1 { 0xedb88320 } else { 0 };
        }
    }
    if crc == 0 { 1 } else { crc }
}
fn bundle() -> std::path::PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../tools/rs-oracle/bundles/v1")
}
fn json(name: &str) -> Value {
    serde_json::from_slice(&fs::read(bundle().join(name)).unwrap()).unwrap()
}
#[test]
fn hash_implementation_has_independent_controls() {
    assert_eq!(
        sha256(b""),
        "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
    );
    assert_eq!(
        sha256(b"abc"),
        "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    );
    assert_eq!(
        sha256(&vec![b'a'; 1_000_000]),
        "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0"
    );
}
#[test]
fn manifest_and_every_payload_match_sha256_receipts() {
    let manifest = json("manifest.json");
    assert_eq!(manifest["schema"], "rs-oracle-fixture-bundle/1");
    assert_eq!(
        manifest["oracleSha"],
        "85ec8623c1cb4c50a5293a970bb340ddee1530ec"
    );
    assert_eq!(manifest["endian"], "little");
    let mut names = std::collections::BTreeSet::new();
    for file in manifest["files"].as_array().unwrap() {
        let name = file["path"].as_str().unwrap();
        assert!(!Path::new(name).is_absolute());
        assert!(!name.split('/').any(|p| p == ".."));
        assert!(names.insert(name.to_owned()), "duplicate {name}");
        let bytes = fs::read(bundle().join(name)).unwrap();
        assert_eq!(
            bytes.len() as u64,
            file["bytes"].as_u64().unwrap(),
            "{name}"
        );
        assert_eq!(sha256(&bytes), file["sha256"].as_str().unwrap(), "{name}");
    }
    names.extend(["manifest.json".into(), "SHA256SUMS".into()]);
    let actual = fs::read_dir(bundle())
        .unwrap()
        .map(|e| e.unwrap().file_name().into_string().unwrap())
        .collect();
    assert_eq!(names, actual, "unlisted bundle files");
    let receipts = fs::read_to_string(bundle().join("SHA256SUMS")).unwrap();
    let mut checked = std::collections::BTreeSet::new();
    for line in receipts.lines() {
        let (hash, path) = line.split_once("  ").unwrap();
        assert!(names.contains(path) && path != "SHA256SUMS");
        assert!(checked.insert(path.to_owned()));
        assert_eq!(
            sha256(&fs::read(bundle().join(path)).unwrap()),
            hash,
            "{path}"
        );
    }
    names.remove("SHA256SUMS");
    assert_eq!(checked, names);
    for vector in json("source-vectors.json").as_array().unwrap() {
        let bytes = unhex(vector["Hex"].as_str().unwrap());
        assert_eq!(
            sha256(&bytes),
            vector["Sha256"].as_str().unwrap(),
            "{}",
            vector["Id"]
        );
    }
}
#[test]
fn independently_sourced_and_production_crc_vectors_match() {
    let crc_vectors = json("crc.json");
    assert_eq!(crc_vectors["polynomial"], "edb88320");
    let mut zero_guard = false;
    let mut multi_message = false;
    for vector in crc_vectors["vectors"].as_array().unwrap() {
        let bytes = unhex(vector["hex"].as_str().unwrap());
        let expected = u32::from_str_radix(vector["expected"].as_str().unwrap(), 16).unwrap();
        assert_eq!(crc(&bytes), expected, "{}", vector["name"]);
        zero_guard |= vector["name"] == "zero-mapped-to-one";
        multi_message |= vector["name"] == "multi-message";
        if let Some(hash) = vector["sha256"].as_str() {
            assert_eq!(sha256(&bytes), hash);
        }
    }
    assert!(zero_guard && multi_message);
    // Sensitivity: an altered payload byte must invalidate a fixture hash.
    let mut original = fs::read(bundle().join("var-item-max.bin")).unwrap();
    let before = sha256(&original);
    original[17] ^= 1;
    assert_ne!(sha256(&original), before);
}
