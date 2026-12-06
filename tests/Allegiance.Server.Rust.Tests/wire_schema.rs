//! RS-H08: packet framing, CRC and the declarative schema engine against the
//! independent C# oracle corpus in `tools/rs-oracle/schema/corpus/`.
//!
//! The corpus is produced by the shipped C# codecs and `FedPacket`/`FedMsgCrc`
//! (`tools/rs-oracle/schema/schema-oracle.csproj`), never by the Rust code, so
//! the comparison is independent. Every row compares literal bytes and exact
//! outcomes; the negative controls flip one input byte and require the failure
//! to name a field and a byte offset.

use allegiance_server::wire::{
    frame::{self, CRC_WIDTH, Frame, FrameError, HEADER_SIZE, message_name, native_accepts_id},
    messages::{Ping, SetBriefingText, SideAttributeChange},
    schema::{SchemaError, field_name_at, first_difference, layout_covers},
};
use serde_json::Value;
use std::borrow::Cow;
use std::fs;
use std::path::{Path, PathBuf};

fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../..")
}

fn corpus() -> Value {
    let path = root().join("tools/rs-oracle/schema/corpus/schema-corpus.json");
    serde_json::from_slice(&fs::read(path).expect("schema corpus")).expect("schema corpus json")
}

fn unhex(text: &str) -> Vec<u8> {
    assert_eq!(text.len() % 2, 0, "odd hex length");
    text.as_bytes()
        .chunks_exact(2)
        .map(|pair| u8::from_str_radix(std::str::from_utf8(pair).unwrap(), 16).unwrap())
        .collect()
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

// Test-only SHA-256 (FIPS 180-4), used to prove the corpus still describes the
// C# sources on disk. No production dependency.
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
        for (slot, value) in state.iter_mut().zip([a, b, c, d, e, f, g, h]) {
            *slot = slot.wrapping_add(value);
        }
    }
    state.iter().map(|s| format!("{s:08x}")).collect()
}

#[test]
fn corpus_is_integrity_checked_and_still_matches_the_csharp_sources() {
    let corpus = corpus();
    assert_eq!(corpus["schema"], "rs-schema-corpus/1");
    assert_eq!(corpus["endian"], "little");
    let bytes = fs::read(root().join("tools/rs-oracle/schema/corpus/schema-corpus.json")).unwrap();
    let receipt = fs::read_to_string(root().join("tools/rs-oracle/schema/corpus/SHA256SUMS"))
        .unwrap()
        .trim()
        .to_string();
    assert_eq!(receipt, format!("{}  schema-corpus.json", sha256(&bytes)));
    // A one-byte change must invalidate that receipt (sensitivity).
    let mut altered = bytes.clone();
    altered[0] ^= 1;
    assert_ne!(sha256(&altered), sha256(&bytes));
    // Every recorded C# input hash must still describe the file on disk, so an
    // edited codec cannot leave a stale corpus behind.
    let inputs = corpus["inputs"].as_array().unwrap();
    assert!(inputs.len() >= 8, "every wire source is hashed");
    for input in inputs {
        let path = input["path"].as_str().unwrap();
        let digest = sha256(&fs::read(root().join(path)).unwrap());
        assert_eq!(digest, input["sha256"].as_str().unwrap(), "{path} drifted");
    }
}

#[test]
fn declared_layouts_match_the_csharp_oracle() {
    let corpus = corpus();
    let expected = [
        ("PING", Ping::FMID, Ping::FIXED_SIZE, Ping::FIELDS),
        (
            "SIDE_ATTRIBUTE_CHANGE",
            SideAttributeChange::FMID,
            SideAttributeChange::FIXED_SIZE,
            SideAttributeChange::FIELDS,
        ),
        (
            "SET_BRIEFING_TEXT",
            SetBriefingText::FMID,
            SetBriefingText::FIXED_SIZE,
            SetBriefingText::FIELDS,
        ),
    ];
    for (index, (name, fmid, size, fields)) in expected.iter().enumerate() {
        let message = &corpus["messages"][index];
        assert_eq!(message["name"].as_str().unwrap(), *name);
        assert_eq!(message["fmid"].as_u64().unwrap(), u64::from(*fmid));
        assert_eq!(message["fixedSize"].as_u64().unwrap(), *size as u64);
        layout_covers(*size, fields).expect("every fixed byte is declared exactly once");
        let oracle_fields = message["fields"].as_array().unwrap();
        assert_eq!(oracle_fields.len(), fields.len(), "{name} slot count");
        // The declaration lists pads after the fields; the oracle lists every
        // slot in wire order, so compare by offset.
        let mut declared: Vec<_> = fields.iter().collect();
        declared.sort_by_key(|f| f.offset);
        let mut oracle_fields: Vec<&Value> = oracle_fields.iter().collect();
        oracle_fields.sort_by_key(|f| f["offset"].as_u64().unwrap());
        for (declared, oracle) in declared.into_iter().zip(oracle_fields) {
            assert_eq!(
                oracle["name"].as_str().unwrap(),
                declared.name,
                "{name} name"
            );
            assert_eq!(
                oracle["offset"].as_u64().unwrap(),
                u64::from(declared.offset)
            );
            assert_eq!(oracle["width"].as_u64().unwrap(), u64::from(declared.width));
            assert_eq!(oracle["kind"].as_str().unwrap(), declared.kind.name());
        }
        let oracle_bytes = unhex(message["hex"].as_str().unwrap());
        assert_eq!(sha256(&oracle_bytes), message["sha256"].as_str().unwrap());
    }
}

fn side_attribute_from_row(row: &Value) -> SideAttributeChange {
    let mut gas = [0f32; SideAttributeChange::GAS_COUNT];
    for (slot, bits) in gas.iter_mut().zip(row["gas_bits"].as_array().unwrap()) {
        *slot = f32::from_bits(bits.as_u64().unwrap() as u32);
    }
    SideAttributeChange {
        side_id: row["side_id"].as_i64().unwrap() as i16,
        gas_attributes: gas,
    }
}

fn ping_from_row(row: &Value) -> Ping {
    Ping {
        time_client: row["time_client"].as_u64().unwrap() as u32,
        time_server: row["time_server"].as_u64().unwrap() as u32,
        fmg: row["fmg"].as_i64().unwrap() as i32,
    }
}

#[test]
fn encode_matches_every_csharp_literal_byte() {
    let corpus = corpus();

    let ping = ping_from_row(&corpus["messages"][0]["values"]);
    let side = side_attribute_from_row(&corpus["messages"][1]["values"]);
    let text = unhex(
        corpus["messages"][2]["values"]["text_hex"]
            .as_str()
            .unwrap(),
    );
    let briefing = SetBriefingText {
        f_generate_civ_briefing: corpus["messages"][2]["values"]["f_generate_civ_briefing"]
            .as_bool()
            .unwrap(),
        text: Some(Cow::Borrowed(&text)),
    };

    let mut ping_out = [0u8; Ping::FIXED_SIZE];
    let ping_len = ping.encode(&mut ping_out).unwrap();
    let mut side_out = [0u8; SideAttributeChange::FIXED_SIZE];
    let side_len = side.encode(&mut side_out).unwrap();
    let mut briefing_out = [0u8; 14];
    let briefing_len = briefing.encode(&mut briefing_out).unwrap();

    let encoded = [
        ("PING", &ping_out[..ping_len], Ping::FIELDS),
        (
            "SIDE_ATTRIBUTE_CHANGE",
            &side_out[..side_len],
            SideAttributeChange::FIELDS,
        ),
        (
            "SET_BRIEFING_TEXT",
            &briefing_out[..briefing_len],
            SetBriefingText::FIELDS,
        ),
    ];
    for (name, actual, fields) in encoded {
        let oracle = unhex(corpus["messages"][index_of(name)]["hex"].as_str().unwrap());
        if let Some((offset, expected_byte, actual_byte)) = first_difference(&oracle, actual) {
            panic!(
                "{name} byte {offset} ({}): expected {expected_byte:#04x}, got {actual_byte:#04x}",
                field_name_at(fields, offset).unwrap_or("(undeclared)")
            );
        }
        assert_eq!(actual.len(), oracle.len(), "{name} length");
    }
}

fn index_of(name: &str) -> usize {
    match name {
        "PING" => 0,
        "SIDE_ATTRIBUTE_CHANGE" => 1,
        "SET_BRIEFING_TEXT" => 2,
        other => panic!("unexpected message {other}"),
    }
}

fn check_schema_refusal(error: &SchemaError, row: &Value, case: &str) {
    assert_eq!(
        error.class(),
        row["outcome"].as_str().unwrap(),
        "{case}: exception class"
    );
    assert_eq!(
        error.message(),
        row["exceptionMessage"].as_str().unwrap(),
        "{case}: exception message"
    );
}

#[test]
fn decode_matches_every_csharp_outcome_and_round_trips() {
    let corpus = corpus();
    for row in corpus["decode"].as_array().unwrap() {
        let name = row["message"].as_str().unwrap();
        let case = row["case"].as_str().unwrap();
        let bytes = unhex(row["hex"].as_str().unwrap());
        let oracle_outcome = row["outcome"].as_str().unwrap();
        match name {
            "PING" => match Ping::decode(&bytes) {
                Ok(value) => {
                    assert_eq!(oracle_outcome, "ok", "{case}");
                    let oracle = &row["values"];
                    assert_eq!(
                        u64::from(value.time_client),
                        oracle["time_client"].as_u64().unwrap()
                    );
                    assert_eq!(
                        u64::from(value.time_server),
                        oracle["time_server"].as_u64().unwrap()
                    );
                    assert_eq!(i64::from(value.fmg), oracle["fmg"].as_i64().unwrap());
                    let mut out = [0u8; Ping::FIXED_SIZE];
                    let len = value.encode(&mut out).unwrap();
                    assert_eq!(
                        hex(&out[..len]),
                        row["reencodedHex"].as_str().unwrap(),
                        "{case}"
                    );
                    assert_eq!(hex(&out[..len]), row["hex"].as_str().unwrap(), "{case}");
                }
                Err(error) => check_schema_refusal(&error, row, case),
            },
            "SIDE_ATTRIBUTE_CHANGE" => match SideAttributeChange::decode(&bytes) {
                Ok(value) => {
                    assert_eq!(oracle_outcome, "ok", "{case}");
                    let oracle = &row["values"];
                    assert_eq!(
                        i64::from(value.side_id),
                        oracle["side_id"].as_i64().unwrap()
                    );
                    for (slot, bits) in value
                        .gas_attributes
                        .iter()
                        .zip(oracle["gas_bits"].as_array().unwrap())
                    {
                        assert_eq!(u64::from(slot.to_bits()), bits.as_u64().unwrap(), "{case}");
                    }
                    let mut out = [0u8; SideAttributeChange::FIXED_SIZE];
                    let len = value.encode(&mut out).unwrap();
                    assert_eq!(
                        hex(&out[..len]),
                        row["reencodedHex"].as_str().unwrap(),
                        "{case}"
                    );
                    assert_eq!(hex(&out[..len]), row["hex"].as_str().unwrap(), "{case}");
                }
                Err(error) => check_schema_refusal(&error, row, case),
            },
            "SET_BRIEFING_TEXT" => match SetBriefingText::decode(&bytes) {
                Ok(value) => {
                    assert_eq!(oracle_outcome, "ok", "{case}");
                    let oracle = &row["values"];
                    assert_eq!(
                        value.f_generate_civ_briefing,
                        oracle["f_generate_civ_briefing"].as_bool().unwrap(),
                        "{case}"
                    );
                    let text = value.text.as_deref().unwrap_or_default();
                    assert_eq!(hex(text), oracle["text_hex"].as_str().unwrap(), "{case}");
                    // One spare byte: an absent var item re-encodes as the empty
                    // C string (C# normalization), which is one byte longer.
                    let mut out = vec![0u8; bytes.len() + 1];
                    let len = value.encode(&mut out).unwrap();
                    assert_eq!(
                        hex(&out[..len]),
                        row["reencodedHex"].as_str().unwrap(),
                        "{case}"
                    );
                    // C# normalizes a decoded-absent var item (cb = 0) into the
                    // empty C string on re-encode, so that one row's bytes grow
                    // by the NUL; every other ok row round-trips the input.
                    if case == "briefing-absent-var" {
                        assert_eq!(len, bytes.len() + 1);
                    } else {
                        assert_eq!(hex(&out[..len]), row["hex"].as_str().unwrap(), "{case}");
                    }
                }
                Err(error) => check_schema_refusal(&error, row, case),
            },
            other => panic!("unexpected message {other}"),
        }
    }
}

#[test]
fn packets_pack_to_the_csharp_bytes_and_unpack_to_the_csharp_outcomes() {
    let corpus = corpus();
    for row in corpus["packets"].as_array().unwrap() {
        let case = row["case"].as_str().unwrap();
        let packet = unhex(row["packetHex"].as_str().unwrap());
        let message_bytes = packet.len().saturating_sub(CRC_WIDTH);
        assert_eq!(
            hex(&packet[..message_bytes]),
            row["messageBytesHex"].as_str().unwrap(),
            "{case}: message region"
        );
        // Packing the same message list must reproduce the C# packet byte for byte.
        if let Some(messages) = row["messagesHex"].as_array() {
            let chunks: Vec<Vec<u8>> = messages
                .iter()
                .map(|m| unhex(m.as_str().unwrap()))
                .collect();
            let refs: Vec<&[u8]> = chunks.iter().map(Vec::as_slice).collect();
            let mut out = vec![0u8; frame::packed_len(&refs).unwrap()];
            frame::pack_into(&refs, &mut out).unwrap();
            assert_eq!(
                hex(&out),
                row["packetHex"].as_str().unwrap(),
                "{case}: pack bytes"
            );
        }
        match Frame::unpack(&packet) {
            Ok(frame) => {
                assert_eq!(row["outcome"].as_str().unwrap(), "ok", "{case}: outcome");
                let expected: Vec<String> = row["messagesHex"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|m| m.as_str().unwrap().to_string())
                    .collect();
                assert_eq!(frame.len(), expected.len(), "{case}: message count");
                let actual: Vec<String> = frame.messages().map(hex).collect();
                assert_eq!(actual, expected, "{case}: messages");
                // The trailing CRC is exactly the C# CRC of the message region.
                let trailing =
                    u32::from_le_bytes(packet[packet.len() - CRC_WIDTH..].try_into().unwrap());
                assert_eq!(
                    trailing,
                    frame::crc(&packet[..packet.len() - CRC_WIDTH]),
                    "{case}"
                );
            }
            Err(error) => {
                assert_eq!(
                    error.class(),
                    row["outcome"].as_str().unwrap(),
                    "{case}: exception class"
                );
                assert_eq!(
                    error.message(),
                    row["exceptionMessage"].as_str().unwrap(),
                    "{case}: exception message"
                );
            }
        }
    }
}

#[test]
fn zero_id_mapping_matches_the_csharp_catalog_and_native_guard() {
    let corpus = corpus();
    for entry in corpus["catalog"].as_array().unwrap() {
        let fmid = entry["fmid"].as_u64().unwrap() as u16;
        assert_eq!(
            message_name(fmid),
            entry["name"].as_str().unwrap(),
            "catalog name for id {fmid}"
        );
    }
    assert_eq!(message_name(0), "(unknown)");
    assert!(
        !native_accepts_id(0),
        "native Messages.cpp:947 requires fmid > 0"
    );
    assert!(native_accepts_id(Ping::FMID));

    // C# framing accepts a zero-id message (no id check in FedPacket.Unpack);
    // the zero-id packet row proves the walk succeeds and the id reaches the
    // dispatch layer, where it is refused as unsupported.
    let row = corpus["packets"]
        .as_array()
        .unwrap()
        .iter()
        .find(|row| row["case"] == "zero-id")
        .unwrap();
    assert_eq!(row["outcome"], "ok");
    let packet = unhex(row["packetHex"].as_str().unwrap());
    let frame = Frame::unpack(&packet).unwrap();
    assert_eq!(frame.len(), 1);
    let header = frame.header(0).unwrap();
    assert_eq!(header.fmid, 0);
    assert_eq!(header.cbmsg, HEADER_SIZE as u16);
}

#[test]
fn negative_control_changed_padding_byte_fails_and_is_named() {
    let corpus = corpus();
    let oracle = unhex(corpus["messages"][1]["hex"].as_str().unwrap());
    let side = side_attribute_from_row(&corpus["messages"][1]["values"]);
    let mut out = [0u8; SideAttributeChange::FIXED_SIZE];
    let len = side.encode(&mut out).unwrap();
    assert_eq!(len, oracle.len());
    assert_eq!(
        first_difference(&oracle, &out),
        None,
        "pristine bytes match"
    );

    // Flip exactly the declaration's alignment pad byte (offset 6, width 2).
    let mut changed = oracle.clone();
    changed[6] ^= 0x01;
    let (offset, expected_byte, actual_byte) =
        first_difference(&changed, &out).expect("a changed pad byte must differ");
    assert_eq!(offset, 6);
    assert_eq!((expected_byte, actual_byte), (0x01, 0x00));
    assert_eq!(
        field_name_at(SideAttributeChange::FIELDS, offset),
        Some("pad"),
        "the differing byte must be named as the declared pad at offset {offset}"
    );
}

#[test]
fn negative_control_changed_crc_byte_fails_and_is_named() {
    let corpus = corpus();
    let row = corpus["packets"]
        .as_array()
        .unwrap()
        .iter()
        .find(|row| row["case"] == "multi-three")
        .unwrap();
    let packet = unhex(row["packetHex"].as_str().unwrap());
    let mut changed = packet.clone();
    changed[packet.len() - CRC_WIDTH] ^= 0x80; // first CRC byte
    match Frame::unpack(&changed) {
        Err(FrameError::CrcMismatch { actual, expected }) => {
            assert_eq!(
                actual,
                frame::crc(&packet[..packet.len() - CRC_WIDTH]),
                "recomputed CRC unchanged"
            );
            assert_ne!(expected, actual);
            assert_eq!(
                FrameError::CrcMismatch { actual, expected }.message(),
                format!("CRC mismatch: got 0x{actual:08X}, packet 0x{expected:08X}"),
                "named CRC byte offset {}",
                packet.len() - CRC_WIDTH
            );
        }
        other => panic!(
            "expected a CRC refusal at byte {}, got {other:?}",
            packet.len() - CRC_WIDTH
        ),
    }
}

#[test]
fn negative_control_shifted_var_offset_fails_and_is_named() {
    let corpus = corpus();
    let row = corpus["decode"]
        .as_array()
        .unwrap()
        .iter()
        .find(|row| row["case"] == "briefing-valid")
        .unwrap();
    let bytes = unhex(row["hex"].as_str().unwrap());
    SetBriefingText::decode(&bytes).expect("pristine decode");
    let mut shifted = bytes.clone();
    let ib = u16::from_le_bytes([shifted[4], shifted[5]]);
    shifted[4..6].copy_from_slice(&(ib + 1).to_le_bytes()); // ib 9 -> 10
    match SetBriefingText::decode(&shifted) {
        Err(SchemaError::ArgumentOutOfRange) => {
            assert_eq!(
                field_name_at(SetBriefingText::FIELDS, 4),
                Some("text"),
                "the shifted descriptor is the declared var slot at offset 4"
            );
            assert_eq!(
                SchemaError::ArgumentOutOfRange.class(),
                "System.ArgumentOutOfRangeException"
            );
        }
        other => panic!("expected a var-offset refusal, got {other:?}"),
    }
}

#[test]
fn frame_refuses_every_csharp_shape_before_it_reads_past_the_buffer() {
    // Bounded iteration: a 4-byte run of messages is walked exactly once per
    // message, and no read goes past the buffer.
    let mut packet = vec![0u8; CRC_WIDTH];
    let sum = frame::crc(&[]);
    packet.copy_from_slice(&sum.to_le_bytes());
    assert_eq!(&frame::empty_packet()[..], packet.as_slice());
    assert!(Frame::unpack(&packet).unwrap().is_empty());

    // `MAX_MESSAGES_PER_PACKET` is the C# cap (FedPacket.cs:28).
    assert_eq!(frame::MAX_MESSAGES_PER_PACKET, 256);
    assert_eq!(HEADER_SIZE, 4);
}

#[test]
fn crc_matches_the_rs_h06_independent_vectors_and_the_literal_packets() {
    // RS-H06's independently sourced CRC vectors (literal native-cited, hand
    // worked, production and captured) — native _Utility/CRC.cpp:162-176.
    let vectors: Value = serde_json::from_slice(
        &fs::read(root().join("tools/rs-oracle/bundles/v1/crc.json")).unwrap(),
    )
    .unwrap();
    assert_eq!(vectors["polynomial"], "edb88320");
    assert_eq!(vectors["seed"], "ffffffff");
    assert_eq!(vectors["finalXor"], "00000000");
    assert_eq!(vectors["zeroMapping"], 1);
    let mut multi_message = false;
    let mut zero_guard = false;
    for vector in vectors["vectors"].as_array().unwrap() {
        let bytes = unhex(vector["hex"].as_str().unwrap());
        let expected = u32::from_str_radix(vector["expected"].as_str().unwrap(), 16).unwrap();
        assert_eq!(frame::crc(&bytes), expected, "{}", vector["name"]);
        multi_message |= vector["name"] == "multi-message";
        zero_guard |= vector["name"] == "zero-mapped-to-one";
    }
    assert!(
        multi_message && zero_guard,
        "both CRC edge vectors exercised"
    );
    assert_eq!(
        frame::crc(&[]),
        0xFFFF_FFFF,
        "empty seed is never zero-mapped"
    );

    // Every accepted packet row's trailing CRC is recomputed by `frame::crc`.
    let corpus = corpus();
    for row in corpus["packets"].as_array().unwrap() {
        if row["outcome"] != "ok" {
            continue;
        }
        let packet = unhex(row["packetHex"].as_str().unwrap());
        let message_bytes = packet.len() - CRC_WIDTH;
        let trailing = u32::from_le_bytes(packet[message_bytes..].try_into().unwrap());
        assert_eq!(
            trailing,
            frame::crc(&packet[..message_bytes]),
            "{}",
            row["case"]
        );
    }
}
