//! RS-H33b vector runner (item 3 of RS-H33B_BRIEF.md).
//!
//! Reads the flat vector file `tools/rs-crypto-vectors/check.py` generates
//! (Wycheproof ECDSA secp256r1 SHA-256 IEEE P1363 verification vectors,
//! fetched at run time — no key material is committed) and prints, per row,
//! the verdict the crate-based Rust acceptance path reaches: the key load
//! (`crypto::load_public_key`, the `pem`/`der`/`p256` crates), then the
//! 64-byte fixed-field ECDSA verification over SHA-256(message) — the exact
//! rules `token::verify` applies to a join token. Run by check.py beside the
//! unchanged C# `ECDsa.VerifyData` path; any disagreement is a finding.
//!
//! ```sh
//! cargo run --locked --example crypto_vectors -- vectors.json
//! ```

use allegiance_server::service::identity::crypto::{self, ecdsa_verify, sha256};
use serde_json::{Value, json};

fn main() {
    let path = std::env::args()
        .nth(1)
        .expect("usage: crypto_vectors <vectors.json>");
    let text = std::fs::read_to_string(&path).expect("read vectors");
    let root: Value = serde_json::from_str(&text).expect("parse vectors");
    let rows = root["rows"].as_array().expect("rows missing");
    let out: Vec<Value> = rows
        .iter()
        .map(|row| {
            let tc_id = row["tcId"].as_i64().expect("tcId");
            let pem = row["pem"].as_str().expect("pem");
            let msg = hex_decode(row["msgHex"].as_str().expect("msgHex"));
            let sig = hex_decode(row["sigHex"].as_str().expect("sigHex"));
            // The production acceptance path: key load, the wrong-curve
            // refusal (C# imports the key and the ES256 verification simply
            // fails), the 64-byte fixed-field signature rule and the
            // verification itself.
            let (outcome, key_error) = match crypto::load_public_key(pem) {
                Err(error) => (
                    "key-error",
                    Some(match error {
                        crypto::KeyLoadError::Format => "ArgumentException",
                        crypto::KeyLoadError::Point => "OpenSslCryptographicException",
                    }),
                ),
                Ok(point) => match point.key.as_ref() {
                    None => ("rejected", None),
                    Some(key) => {
                        if sig.len() != 64 {
                            ("rejected", None)
                        } else {
                            let digest = sha256(&msg);
                            let signature: &[u8; 64] = sig.as_slice().try_into().expect("64 bytes");
                            (
                                if ecdsa_verify(key, &digest, signature) {
                                    "accepted"
                                } else {
                                    "rejected"
                                },
                                None,
                            )
                        }
                    }
                },
            };
            json!({ "tcId": tc_id, "outcome": outcome, "keyError": key_error })
        })
        .collect();
    println!("{}", serde_json::to_string(&out).expect("serialize"));
}

fn hex_decode(text: &str) -> Vec<u8> {
    text.as_bytes()
        .chunks(2)
        .map(|pair| {
            let high = (pair[0] as char).to_digit(16).expect("hex");
            let low = (pair[1] as char).to_digit(16).expect("hex");
            ((high << 4) | low) as u8
        })
        .collect()
}
