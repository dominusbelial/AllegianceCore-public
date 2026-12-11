//! RS-H09: compact ship primitives against the independent C# oracle in
//! `tools/rs-oracle/schema/corpus/` (`compact` section).
//!
//! Every row is produced by the **shipped** C# codecs (`HeavyShipUpdateEntry`,
//! `HeavyShipsUpdate`, `SingleShipUpdate`; `tools/rs-oracle/schema/Program.cs`),
//! never by the Rust code, so the comparison is independent:
//!
//! * the 39-byte `ServerHeavyShipUpdate` record at the boundaries of every
//!   primitive (rounding ties, sentinels, NaN/±Inf/−0, clamping, max ranges) —
//!   bytes **and** the decoded values' raw float bits;
//! * the composite `FM_S_HEAVY_SHIPS_UPDATE` (176) as a non-origin viewer sees
//!   it (viewer-relative CompactTime/CompactPosition), with a turret record and
//!   a ripcord state bit, and `FM_S_SINGLE_SHIP_UPDATE` (78) in its ripcord
//!   form — bytes, decoded values and decode→encode round-trip;
//! * the two negative controls, each of which must fail and be **named**
//!   (field + byte offset + bit).

use allegiance_server::wire::{
    compact::{
        self, ControlAxis, Fractions, HeavyShipUpdateRecord, HeavyShipsUpdate,
        HeavyShipsUpdateHeader, OrientationQ, Percent, PositionDelta, ShipWireSnapshot, TimeDelta,
        TurnRate, TurretUpdateRecord, Velocity, heavy_ships_update_len,
    },
    messages::SingleShipUpdate,
    schema::{BitDiff, describe_difference, field_name_at, first_bit_difference, layout_covers},
};
use serde_json::Value;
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

fn floats(row: &Value) -> Vec<f32> {
    row.as_array()
        .unwrap()
        .iter()
        .map(|bits| f32::from_bits(bits.as_u64().unwrap() as u32))
        .collect()
}

fn float(row: &Value) -> f32 {
    f32::from_bits(row.as_u64().unwrap() as u32)
}

fn assert_bits(actual: &[f32], oracle: &Value, case: &str, label: &str) {
    let expected = floats(oracle);
    assert_eq!(actual.len(), expected.len(), "{case}: {label} length");
    for (index, (actual, expected)) in actual.iter().zip(expected).enumerate() {
        assert_eq!(
            actual.to_bits(),
            expected.to_bits(),
            "{case}: {label}[{index}] bits {} != {}",
            actual.to_bits(),
            expected.to_bits()
        );
    }
}

fn assert_single_bits(actual: f32, oracle: &Value, case: &str, label: &str) {
    assert_eq!(
        actual.to_bits(),
        float(oracle).to_bits(),
        "{case}: {label} bits"
    );
}

/// The snapshot a heavy-record row describes. `ammo`, `fuel` and `energy` are
/// the heavy codec's flat 1.0 slots (`HeavyShipUpdateEntry.From`), which the
/// row's input set does not vary.
fn snapshot_from_row(row: &Value) -> ShipWireSnapshot {
    let input = &row["input"];
    ShipWireSnapshot {
        id: input["ship_id"].as_i64().unwrap() as i16,
        state: input["state_m"].as_u64().unwrap() as u16,
        controls: floats(&input["controls_bits"]).try_into().unwrap(),
        time: input["time"].as_u64().unwrap() as u32,
        position: floats(&input["position_bits"]).try_into().unwrap(),
        orientation: floats(&input["basis_bits"]).try_into().unwrap(),
        velocity: floats(&input["velocity_bits"]).try_into().unwrap(),
        turn_rates: floats(&input["turn_rates_bits"]).try_into().unwrap(),
        hull: float(&input["hull_bits"]),
        shield: float(&input["shield_bits"]),
        ammo: 1.0,
        fuel: 1.0,
        energy: 1.0,
        ore: float(&input["ore_bits"]),
        power: float(&input["power_bits"]),
    }
}

fn record_from_row(row: &Value) -> (HeavyShipUpdateRecord, u32, [f32; 3]) {
    let input = &row["input"];
    let time_ref = input["time_ref"].as_u64().unwrap() as u32;
    let pos_ref: [f32; 3] = floats(&input["pos_ref_bits"]).try_into().unwrap();
    (
        snapshot_from_row(row).heavy_record(time_ref, pos_ref),
        time_ref,
        pos_ref,
    )
}

#[test]
fn record_layout_matches_the_declared_csharp_layout() {
    let corpus = corpus();
    let record = &corpus["compact"]["record"];
    assert_eq!(
        record["name"].as_str().unwrap(),
        HeavyShipUpdateRecord::NAME
    );
    assert_eq!(
        record["size"].as_u64().unwrap(),
        HeavyShipUpdateRecord::SIZE as u64
    );
    layout_covers(HeavyShipUpdateRecord::SIZE, HeavyShipUpdateRecord::FIELDS)
        .expect("every record byte is declared exactly once");
    let oracle_fields = record["fields"].as_array().unwrap();
    assert_eq!(oracle_fields.len(), HeavyShipUpdateRecord::FIELDS.len());
    for (index, oracle) in oracle_fields.iter().enumerate() {
        let declared = HeavyShipUpdateRecord::FIELDS[index];
        assert_eq!(oracle["name"].as_str().unwrap(), declared.name);
        assert_eq!(
            oracle["offset"].as_u64().unwrap(),
            u64::from(declared.offset)
        );
        assert_eq!(oracle["width"].as_u64().unwrap(), u64::from(declared.width));
        assert_eq!(oracle["kind"].as_str().unwrap(), declared.kind.name());
    }
}

#[test]
fn nontrace_orientation_preserves_csharp_f32_evaluation_order() {
    let corpus = corpus();
    let row = corpus["compact"]["record"]["rows"]
        .as_array()
        .unwrap()
        .iter()
        .find(|row| row["case"] == "orientation-nontrace-f32-order")
        .expect("RS-F04 C# generated travel regression");
    let basis: [f32; 9] = floats(&row["input"]["basis_bits"]).try_into().unwrap();
    assert_eq!(
        basis.map(f32::to_bits),
        [
            3183864044, 3212546338, 3189892242, 3183572999, 1043018058, 3212524644, 1065199313,
            3181618112, 3185521801
        ]
    );
    assert_eq!(
        OrientationQ::from_basis(basis).raw().as_slice(),
        unhex(row["slotHex"].as_str().unwrap()),
        "C# generated orientation bytes"
    );
}

/// Optional large corpus generated through the schema oracle's RecordRow
/// (shipped C# encode/decode). Each 80-byte row is LE basis bits, slot bytes,
/// decoded basis bits. The RS-F04 report records the deterministic generator.
#[test]
fn orientation_sweep_matches_shipped_csharp_when_supplied() {
    let Some(path) = std::env::var_os("RS_F04_ORIENTATION_SWEEP") else {
        return;
    };
    let data = fs::read(path).expect("C# schema orientation sweep");
    assert_eq!(data.len() % 80, 0, "complete sweep rows");
    let count = data.len() / 80;
    assert!(
        count >= 100_000 + 4 * 3,
        "random bases and four boundary families"
    );
    let mut encode_mismatches = 0;
    let mut decode_mismatches = 0;
    let mut first = None;
    for (index, row) in data.chunks_exact(80).enumerate() {
        let bits = |offset| u32::from_le_bytes(row[offset..offset + 4].try_into().unwrap());
        let basis = std::array::from_fn(|i| f32::from_bits(bits(4 * i)));
        let expected: [u8; 8] = row[36..44].try_into().unwrap();
        let actual = OrientationQ::from_basis(basis).raw();
        if actual != expected {
            encode_mismatches += 1;
            first.get_or_insert((index, expected, actual));
        }
        let decoded = OrientationQ::from_raw(expected).basis().map(f32::to_bits);
        let expected_decoded: [u32; 9] = std::array::from_fn(|i| bits(44 + 4 * i));
        if decoded != expected_decoded {
            decode_mismatches += 1;
        }
    }
    println!(
        "RS_F04_SWEEP rows={count} encode_mismatches={encode_mismatches} decode_mismatches={decode_mismatches} first={first:?}"
    );
    assert_eq!((encode_mismatches, decode_mismatches), (0, 0));
}

#[test]
fn every_primitive_boundary_row_matches_csharp_bytes_and_values() {
    let corpus = corpus();
    let rows = corpus["compact"]["record"]["rows"].as_array().unwrap();
    assert!(rows.len() >= 70, "the boundary corpus is present");

    for row in rows {
        let case = row["case"].as_str().unwrap();
        let (record, time_ref, pos_ref) = record_from_row(row);
        let mut encoded = [0u8; HeavyShipUpdateRecord::SIZE];
        let len = record.encode(&mut encoded).unwrap();
        assert_eq!(len, HeavyShipUpdateRecord::SIZE);
        let oracle = unhex(row["hex"].as_str().unwrap());
        if let Some((offset, expected, actual)) =
            allegiance_server::wire::schema::first_difference(&oracle, &encoded)
        {
            panic!(
                "{case}: record byte {offset} ({}): expected {expected:#04x}, got {actual:#04x}",
                field_name_at(HeavyShipUpdateRecord::FIELDS, offset).unwrap_or("(undeclared)")
            );
        }

        // The primitive's own slot, and the value it decodes back to.
        let slot = &row["slotHex"].as_str().unwrap();
        let offset = row["offset"].as_u64().unwrap() as usize;
        let width = row["width"].as_u64().unwrap() as usize;
        assert_eq!(
            hex(&encoded[offset..offset + width]),
            *slot,
            "{case}: {} slot",
            row["primitive"].as_str().unwrap()
        );

        // Decode the C# bytes and compare every accessor bit-for-bit.
        let decoded = HeavyShipUpdateRecord::decode(&oracle).unwrap();
        let values = &row["decoded"];
        assert_eq!(
            decoded.ship_id,
            values["ship_id"].as_i64().unwrap() as i16,
            "{case}"
        );
        assert_eq!(
            decoded.state_m,
            values["state_m"].as_u64().unwrap() as u16,
            "{case}"
        );
        assert_bits(
            &decoded.controls(),
            &values["controls_bits"],
            case,
            "controls",
        );
        assert_eq!(
            decoded.time.raw(),
            values["time_offset"].as_i64().unwrap() as i16,
            "{case}"
        );
        assert_eq!(
            decoded.time(time_ref),
            values["time"].as_u64().unwrap() as u32,
            "{case}: absolute time"
        );
        assert_bits(
            &decoded.position(pos_ref),
            &values["position_bits"],
            case,
            "position",
        );
        assert_bits(&decoded.basis(), &values["basis_bits"], case, "orientation");
        assert_bits(
            &decoded.velocity(),
            &values["velocity_bits"],
            case,
            "velocity",
        );
        assert_bits(
            &decoded.turn_rates(),
            &values["turn_rates_bits"],
            case,
            "turn rates",
        );
        assert_bits(
            &decoded.fractions(),
            &values["fractions_bits"],
            case,
            "fractions",
        );
        assert_single_bits(
            decoded.power.fraction(),
            &values["power_bits"],
            case,
            "power",
        );

        // Decode → encode is a fixed point on the C# bytes.
        let mut reencoded = [0u8; HeavyShipUpdateRecord::SIZE];
        decoded.encode(&mut reencoded).unwrap();
        assert_eq!(reencoded.as_slice(), oracle.as_slice(), "{case}: re-encode");
    }
}

fn heavy_from_row(row: &Value) -> Vec<u8> {
    let input = &row["input"];
    let time_ref = input["time_reference"].as_u64().unwrap() as u32;
    let pos_ref: [f32; 3] = floats(&input["position_reference_bits"])
        .try_into()
        .unwrap();
    let entries: Vec<HeavyShipUpdateRecord> = input["entries"]
        .as_array()
        .unwrap()
        .iter()
        .map(|entry| {
            let snapshot = ShipWireSnapshot {
                id: entry["ship_id"].as_i64().unwrap() as i16,
                state: entry["state_m"].as_u64().unwrap() as u16,
                controls: floats(&entry["controls_bits"]).try_into().unwrap(),
                time: entry["time"].as_u64().unwrap() as u32,
                position: floats(&entry["position_bits"]).try_into().unwrap(),
                orientation: floats(&entry["basis_bits"]).try_into().unwrap(),
                velocity: floats(&entry["velocity_bits"]).try_into().unwrap(),
                turn_rates: floats(&entry["turn_rates_bits"]).try_into().unwrap(),
                hull: float(&entry["hull_bits"]),
                shield: float(&entry["shield_bits"]),
                ammo: 1.0,
                fuel: 1.0,
                energy: 1.0,
                ore: float(&entry["ore_bits"]),
                power: float(&entry["power_bits"]),
            };
            snapshot.heavy_record(time_ref, pos_ref)
        })
        .collect();
    let turrets: Vec<TurretUpdateRecord> = input["turrets"]
        .as_array()
        .unwrap()
        .iter()
        .map(|turret| {
            TurretUpdateRecord::from(
                turret["ship_id"].as_i64().unwrap() as i16,
                time_ref,
                turret["time"].as_u64().unwrap() as u32,
                floats(&turret["controls_bits"]).try_into().unwrap(),
                floats(&turret["basis_bits"]).try_into().unwrap(),
            )
        })
        .collect();
    let header = HeavyShipsUpdateHeader::new(
        time_ref,
        pos_ref,
        input["bp_target_hull"].as_u64().unwrap() as u8,
        input["bp_target_shield"].as_u64().unwrap() as u8,
        Fractions::from_raw(
            unhex(input["fractions_hex"].as_str().unwrap())
                .try_into()
                .unwrap(),
        ),
    );
    let mut out = vec![0u8; heavy_ships_update_len(turrets.len(), entries.len())];
    let len = allegiance_server::wire::compact::encode_heavy_ships_update(
        &header, &turrets, &entries, &mut out,
    )
    .unwrap();
    out.truncate(len);
    out
}

fn single_from_row(row: &Value) -> SingleShipUpdate {
    let input = &row["input"];
    let ship = &input["ship"];
    SingleShipUpdate {
        ot_target: input["ot_target"].as_i64().unwrap() as i16,
        oid_target: input["oid_target"].as_i64().unwrap() as i16,
        ship_id: ship["ship_id"].as_i64().unwrap() as i16,
        state_m: ship["state_m"].as_u64().unwrap() as u16,
        yaw: ControlAxis::from_axis(floats(&ship["controls_bits"])[0]),
        pitch: ControlAxis::from_axis(floats(&ship["controls_bits"])[1]),
        roll: ControlAxis::from_axis(floats(&ship["controls_bits"])[2]),
        throttle: ControlAxis::from_axis(floats(&ship["controls_bits"])[3]),
        time: ship["time"].as_u64().unwrap() as u32,
        position: floats(&ship["position_bits"]).try_into().unwrap(),
        orientation: OrientationQ::from_basis(floats(&ship["basis_bits"]).try_into().unwrap()),
        velocity: Velocity::from_vector(floats(&ship["velocity_bits"]).try_into().unwrap()),
        yaw_rate: TurnRate::from_rate(floats(&ship["turn_rates_bits"])[0]),
        pitch_rate: TurnRate::from_rate(floats(&ship["turn_rates_bits"])[1]),
        roll_rate: TurnRate::from_rate(floats(&ship["turn_rates_bits"])[2]),
        fractions: Fractions::from_fractions(floats(&ship["fractions_bits"]).try_into().unwrap()),
        power: Percent::from_fraction(float(&ship["power_bits"])),
        is_ripcording: input["is_ripcording"].as_bool().unwrap(),
    }
}

#[test]
fn composite_messages_match_csharp_bytes_values_and_round_trip() {
    let corpus = corpus();
    let rows = corpus["compact"]["messages"].as_array().unwrap();
    assert_eq!(rows.len(), 4);

    for row in rows {
        let case = row["case"].as_str().unwrap();
        let name = row["name"].as_str().unwrap();
        let oracle = unhex(row["hex"].as_str().unwrap());
        let decoded = &row["decoded"];

        let (actual, fields, fixed_size) = match name {
            "HEAVY_SHIPS_UPDATE" => {
                assert_eq!(
                    row["fmid"].as_u64().unwrap(),
                    u64::from(HeavyShipsUpdate::FMID)
                );
                assert_eq!(
                    row["fixedSize"].as_u64().unwrap(),
                    HeavyShipsUpdate::FIXED_SIZE as u64
                );
                layout_covers(HeavyShipsUpdate::FIXED_SIZE, HeavyShipsUpdate::FIELDS)
                    .expect("every fixed byte is declared exactly once");
                let oracle_fields = row["fields"].as_array().unwrap();
                assert_eq!(
                    oracle_fields.len(),
                    HeavyShipsUpdate::FIELDS.len(),
                    "{case}"
                );
                for (index, oracle_field) in oracle_fields.iter().enumerate() {
                    let declared = HeavyShipsUpdate::FIELDS[index];
                    assert_eq!(oracle_field["name"].as_str().unwrap(), declared.name);
                    assert_eq!(
                        oracle_field["offset"].as_u64().unwrap(),
                        u64::from(declared.offset)
                    );
                    assert_eq!(
                        oracle_field["width"].as_u64().unwrap(),
                        u64::from(declared.width)
                    );
                    assert_eq!(oracle_field["kind"].as_str().unwrap(), declared.kind.name());
                }
                (
                    heavy_from_row(row),
                    HeavyShipsUpdate::FIELDS,
                    HeavyShipsUpdate::FIXED_SIZE,
                )
            }
            "SINGLE_SHIP_UPDATE" => {
                assert_eq!(
                    row["fmid"].as_u64().unwrap(),
                    u64::from(SingleShipUpdate::FMID)
                );
                assert_eq!(
                    row["fixedSize"].as_u64().unwrap(),
                    SingleShipUpdate::FIXED_SIZE as u64
                );
                layout_covers(SingleShipUpdate::FIXED_SIZE, SingleShipUpdate::FIELDS)
                    .expect("every fixed byte is declared exactly once");
                let message = single_from_row(row);
                let mut out = [0u8; SingleShipUpdate::FIXED_SIZE];
                let len = message.encode(&mut out).unwrap();
                (
                    out[..len].to_vec(),
                    SingleShipUpdate::FIELDS,
                    SingleShipUpdate::FIXED_SIZE,
                )
            }
            other => panic!("unexpected compact message {other}"),
        };

        if let Some((offset, bit, expected, actual_byte)) = first_bit_difference(&oracle, &actual) {
            panic!(
                "{case}: {name} byte {offset} bit {bit} ({}): expected {expected}, got {actual_byte}",
                field_name_at(fields, offset).unwrap_or("(undeclared)")
            );
        }
        assert_eq!(actual.len(), oracle.len(), "{case}: {name} length");
        assert!(actual.len() >= fixed_size);

        match name {
            "HEAVY_SHIPS_UPDATE" => {
                let message = HeavyShipsUpdate::decode(&oracle).unwrap();
                let time_ref = decoded["time_reference"].as_u64().unwrap() as u32;
                let pos_ref = floats(&decoded["position_reference_bits"]);
                let pos_ref_array: [f32; 3] = pos_ref.clone().try_into().unwrap();
                assert_eq!(message.time_reference, time_ref, "{case}");
                assert_bits(
                    &message.position_reference,
                    &decoded["position_reference_bits"],
                    case,
                    "pos ref",
                );
                assert_eq!(
                    u64::from(message.bp_target_hull),
                    decoded["bp_target_hull"].as_u64().unwrap(),
                    "{case}"
                );
                assert_eq!(
                    u64::from(message.bp_target_shield),
                    decoded["bp_target_shield"].as_u64().unwrap(),
                    "{case}"
                );
                assert_eq!(
                    message.fractions.raw().to_vec(),
                    decoded["fractions_raw"]
                        .as_array()
                        .unwrap()
                        .iter()
                        .map(|byte| byte.as_u64().unwrap() as u8)
                        .collect::<Vec<_>>(),
                    "{case}: fractions"
                );

                let entries: Vec<_> = message.entries().collect();
                let oracle_entries = decoded["entries"].as_array().unwrap();
                assert_eq!(entries.len(), oracle_entries.len(), "{case}: entries");
                assert_eq!(message.entry_count(), oracle_entries.len());
                for (entry, oracle_entry) in entries.iter().zip(oracle_entries) {
                    assert_eq!(
                        entry.ship_id,
                        oracle_entry["ship_id"].as_i64().unwrap() as i16,
                        "{case}"
                    );
                    assert_eq!(
                        entry.time.raw(),
                        oracle_entry["time_offset"].as_i64().unwrap() as i16,
                        "{case}"
                    );
                    assert_eq!(
                        entry.time(time_ref),
                        oracle_entry["time"].as_u64().unwrap() as u32,
                        "{case}"
                    );
                    assert_bits(
                        &entry.controls(),
                        &oracle_entry["controls_bits"],
                        case,
                        "controls",
                    );
                    assert_bits(
                        &entry.position(pos_ref_array),
                        &oracle_entry["position_bits"],
                        case,
                        "position",
                    );
                    assert_bits(
                        &entry.basis(),
                        &oracle_entry["basis_bits"],
                        case,
                        "orientation",
                    );
                    assert_bits(
                        &entry.velocity(),
                        &oracle_entry["velocity_bits"],
                        case,
                        "velocity",
                    );
                    assert_bits(
                        &entry.turn_rates(),
                        &oracle_entry["turn_rates_bits"],
                        case,
                        "turn rates",
                    );
                    assert_bits(
                        &entry.fractions(),
                        &oracle_entry["fractions_bits"],
                        case,
                        "fractions",
                    );
                    assert_single_bits(
                        entry.power.fraction(),
                        &oracle_entry["power_bits"],
                        case,
                        "power",
                    );
                }

                let turrets: Vec<_> = message.turrets().collect();
                let oracle_turrets = decoded["turrets"].as_array().unwrap();
                assert_eq!(turrets.len(), oracle_turrets.len(), "{case}: turrets");
                assert_eq!(message.turret_count(), oracle_turrets.len());
                for (turret, oracle_turret) in turrets.iter().zip(oracle_turrets) {
                    assert_eq!(
                        turret.ship_id,
                        oracle_turret["ship_id"].as_i64().unwrap() as i16,
                        "{case}"
                    );
                    assert_eq!(
                        turret.time.raw(),
                        oracle_turret["time_offset"].as_i64().unwrap() as i16,
                        "{case}"
                    );
                    assert_eq!(
                        turret.time(time_ref),
                        oracle_turret["time"].as_u64().unwrap() as u32,
                        "{case}"
                    );
                    assert_bits(
                        &turret.controls(),
                        &oracle_turret["controls_bits"],
                        case,
                        "turret controls",
                    );
                    assert_bits(
                        &turret.basis(),
                        &oracle_turret["basis_bits"],
                        case,
                        "turret orientation",
                    );
                }

                // Decode → encode round-trip where C# round-trips.
                let mut reencoded =
                    vec![
                        0u8;
                        heavy_ships_update_len(message.turret_count(), message.entry_count())
                    ];
                let turrets: Vec<_> = message.turrets().collect();
                let entries: Vec<_> = message.entries().collect();
                let header = HeavyShipsUpdateHeader::new(
                    message.time_reference,
                    message.position_reference,
                    message.bp_target_hull,
                    message.bp_target_shield,
                    message.fractions,
                );
                let len = allegiance_server::wire::compact::encode_heavy_ships_update(
                    &header,
                    &turrets,
                    &entries,
                    &mut reencoded,
                )
                .unwrap();
                assert_eq!(
                    hex(&reencoded[..len]),
                    decoded["reencodedHex"].as_str().unwrap(),
                    "{case}: re-encode"
                );
                assert_eq!(
                    hex(&reencoded[..len]),
                    hex(&oracle),
                    "{case}: C# round-trip"
                );
            }
            "SINGLE_SHIP_UPDATE" => {
                let message = SingleShipUpdate::decode(&oracle).unwrap();
                let ship = &decoded["ship"];
                assert_eq!(
                    message.ot_target,
                    decoded["ot_target"].as_i64().unwrap() as i16,
                    "{case}"
                );
                assert_eq!(
                    message.oid_target,
                    decoded["oid_target"].as_i64().unwrap() as i16,
                    "{case}"
                );
                assert_eq!(
                    message.is_ripcording,
                    decoded["is_ripcording"].as_bool().unwrap(),
                    "{case}"
                );
                assert_eq!(
                    message.ship_id,
                    ship["ship_id"].as_i64().unwrap() as i16,
                    "{case}"
                );
                assert_eq!(
                    message.state_m,
                    ship["state_m"].as_u64().unwrap() as u16,
                    "{case}"
                );
                assert_bits(
                    &message.controls(),
                    &ship["controls_bits"],
                    case,
                    "controls",
                );
                assert_eq!(
                    message.time,
                    ship["time"].as_u64().unwrap() as u32,
                    "{case}"
                );
                assert_bits(&message.position, &ship["position_bits"], case, "position");
                assert_bits(&message.basis(), &ship["basis_bits"], case, "orientation");
                assert_bits(
                    &message.velocity(),
                    &ship["velocity_bits"],
                    case,
                    "velocity",
                );
                assert_bits(
                    &message.turn_rates(),
                    &ship["turn_rates_bits"],
                    case,
                    "turn rates",
                );
                assert_bits(
                    &message.fractions(),
                    &ship["fractions_bits"],
                    case,
                    "fractions",
                );
                assert_single_bits(message.power.fraction(), &ship["power_bits"], case, "power");
                if decoded["is_ripcording"].as_bool().unwrap() {
                    assert!(message.drone_rip(), "{case}: the 0x1000 ripcord state bit");
                }
                let mut reencoded = [0u8; SingleShipUpdate::FIXED_SIZE];
                let len = message.encode(&mut reencoded).unwrap();
                assert_eq!(
                    hex(&reencoded[..len]),
                    decoded["reencodedHex"].as_str().unwrap(),
                    "{case}: re-encode"
                );
            }
            other => panic!("unexpected compact message {other}"),
        }
    }
}

#[test]
fn negative_control_one_flipped_bit_in_a_compact_vector_fails_and_is_named() {
    let corpus = corpus();
    let rows = corpus["compact"]["messages"].as_array().unwrap();
    let row = rows
        .iter()
        .find(|row| row["case"] == "heavy-non-origin-viewer")
        .expect("composite row");
    let oracle = unhex(row["hex"].as_str().unwrap());
    let actual = heavy_from_row(row);
    assert_eq!(actual, oracle, "the composite encodes byte for byte first");

    // The first heavy record starts right after the fixed region and the single
    // 16-byte turret record; its CompactVelocity slot is 24 bytes into it.
    let record_start = HeavyShipsUpdate::FIXED_SIZE + TurretUpdateRecord::SIZE;
    let velocity_offset = record_start + 24;
    assert_eq!(
        field_name_at(HeavyShipUpdateRecord::FIELDS, 24),
        Some("velocity"),
        "the flipped byte belongs to the compact vector"
    );

    // Flip exactly one bit of the encoded velocity word. The diagnostic names it
    // inside the record (where the field table lives) and the absolute message
    // offset is reported alongside.
    let mut flipped = actual.clone();
    flipped[velocity_offset] ^= 0x01;

    let record_start = HeavyShipsUpdate::FIXED_SIZE + TurretUpdateRecord::SIZE;
    let diff = describe_difference(
        HeavyShipUpdateRecord::FIELDS,
        &actual[record_start..record_start + HeavyShipUpdateRecord::SIZE],
        &flipped[record_start..record_start + HeavyShipUpdateRecord::SIZE],
    )
    .expect("one bit differs");
    assert_eq!(
        diff,
        BitDiff {
            field: Some("velocity"),
            offset: 24,
            bit: 0,
        },
        "named: field + record byte offset + bit"
    );
    assert_eq!(
        record_start + diff.offset,
        velocity_offset,
        "absolute message offset"
    );
    assert_eq!(
        field_name_at(HeavyShipsUpdate::FIELDS, velocity_offset),
        None
    );

    // It is detected functionally too: the decoded vector changes at that bit.
    let decoded = HeavyShipUpdateRecord::decode(&flipped[record_start..record_start + 39]).unwrap();
    assert_eq!(decoded.velocity.raw()[0], actual[velocity_offset] ^ 0x01);
    assert_ne!(decoded.velocity.raw()[0], actual[velocity_offset]);
    let original_word = HeavyShipUpdateRecord::decode(&actual[record_start..record_start + 39])
        .unwrap()
        .velocity
        .speed_word();
    assert_ne!(
        decoded.velocity.speed_word() & 0x01,
        original_word & 0x01,
        "the speed LSB is the one flipped bit"
    );
}

#[test]
fn negative_control_changed_rounding_tie_fails_and_is_named() {
    let corpus = corpus();
    let rows = corpus["compact"]["record"]["rows"].as_array().unwrap();
    let row = rows
        .iter()
        .find(|row| row["case"] == "percent-half-tie")
        .expect("the rounding-tie row");
    let (record, _, _) = record_from_row(row);
    let mut correct = [0u8; HeavyShipUpdateRecord::SIZE];
    record.encode(&mut correct).unwrap();
    let oracle = unhex(row["hex"].as_str().unwrap());
    assert_eq!(
        correct.as_slice(),
        oracle.as_slice(),
        "the tie truncates to 120"
    );

    // The shipped rule is trunc((double)f*240+0.5) = trunc(120.5) = 120. A
    // changed rounding rule (round-half-up, the obvious "fix") yields 121 and
    // must fail the comparison, naming the fractions field and the byte/bit.
    let fraction = float(&row["input"]["hull_bits"]);
    let shipped = Percent::from_fraction(fraction).raw();
    let changed = (f64::from(fraction) * 240.0 + 0.5).round() as u8;
    assert_eq!(shipped, 120, "shipped rounding");
    assert_eq!(changed, 121, "the changed rounding rule");
    assert_ne!(shipped, changed);

    let mut mutated = correct;
    mutated[32] = changed;
    let diff = describe_difference(HeavyShipUpdateRecord::FIELDS, &correct, &mutated)
        .expect("the tie byte differs");
    assert_eq!(
        diff,
        BitDiff {
            field: Some("fractions"),
            offset: 32,
            bit: 0,
        },
        "named: field + byte offset + bit"
    );
    assert_eq!(
        HeavyShipUpdateRecord::decode(&mutated)
            .unwrap()
            .fractions()
            .len(),
        6
    );
    assert_ne!(
        HeavyShipUpdateRecord::decode(&mutated).unwrap().fractions()[0].to_bits(),
        HeavyShipUpdateRecord::decode(&correct).unwrap().fractions()[0].to_bits(),
        "changed rounding changes the decoded hull fraction"
    );
}

#[test]
fn primitive_helpers_round_trip_and_keep_their_rules() {
    // Direct primitive checks that do not depend on the record declaration.
    assert_eq!(Percent::from_fraction(0.5).fraction(), 120.0 / 240.0);
    assert_eq!(Percent::NO_TARGET.raw(), 255);
    assert_eq!(Percent::from_raw(255).fraction(), 255.0 / 240.0);

    assert_eq!(ControlAxis::from_axis(1.0).raw(), 127);
    assert_eq!(ControlAxis::from_axis(-2.0).raw(), -128);
    assert_eq!(ControlAxis::from_axis(0.0).axis(), 0.0);

    assert_eq!(TimeDelta::from_times(10, 3).raw(), 7);
    assert_eq!(TimeDelta::from_times(3, 10).time(3) % 65_536, 10);

    let at_reference = PositionDelta::from_position([1.0, 2.0, 3.0], [1.0, 2.0, 3.0]);
    assert_eq!(at_reference.raw(), [0, 0, 0]);
    assert_eq!(at_reference.position([1.0, 2.0, 3.0]), [1.0, 2.0, 3.0]);

    let far = PositionDelta::from_position([0.0, 0.0, 0.0], [1e9, -1e9, 0.0]);
    assert_eq!(far.raw()[0], PositionDelta::MAX_DELTA);
    assert_eq!(far.raw()[1], -PositionDelta::MAX_DELTA);

    assert_eq!(Velocity::from_vector([0.5, 0.0, 0.0]).raw(), [0; 5]);
    assert_eq!(
        Velocity::from_vector([1.0, 0.0, 0.0]).vector(),
        [1.0, 0.0, 0.0]
    );

    assert_eq!(
        OrientationQ::from_basis(compact::IDENTITY).raw(),
        [0xFF, 0xFF, 0, 0, 0, 0, 0, 0]
    );
    assert_eq!(OrientationQ::from_raw([0; 8]).basis(), compact::IDENTITY);

    assert_eq!(Fractions::from_fractions([1.0; 6]).raw(), [240; 6]);
    assert_eq!(Fractions::from_raw([0; 6]).fractions(), [0.0; 6]);
}

#[test]
fn scalar_table_lists_every_primitive_with_its_citation() {
    let dir = root().join("tools/rs-oracle/schema/corpus");
    let csv = fs::read_to_string(dir.join("compact-scalars.csv")).expect("scalar table");
    let receipt = fs::read_to_string(dir.join("compact-scalars.sha256")).expect("scalar receipt");
    let mut lines = csv.lines();
    assert_eq!(
        lines.next().unwrap(),
        "primitive,wire_bytes,bits,input_range,rounding_rule,sentinel,csharp_cite,native_cite"
    );
    let rows: Vec<&str> = lines.collect();
    assert_eq!(rows.len(), 10, "one row per compact primitive");
    for primitive in [
        "BytePercentage",
        "CompactControlData",
        "CompactTurnRates",
        "CompactVelocity",
        "CompactOrientation",
        "CompactTime",
        "CompactPosition",
        "CompactShipFractions",
        "CompactState",
        "RipcordBool",
    ] {
        assert!(
            rows.iter().any(|row| row.starts_with(primitive)),
            "{primitive} row"
        );
    }
    // Every row carries a C# and a native citation.
    for row in rows {
        assert!(row.contains("src/Allegiance.Core/Wire/"), "{row}");
        assert!(
            row.contains("igc.h") || row.contains("Messages.h") || row.contains("Utility.h"),
            "{row}"
        );
    }
    let (digest, name) = receipt.trim().split_once("  ").unwrap();
    assert_eq!(name, "compact-scalars.csv");
    assert_eq!(digest.len(), 64);
    assert!(digest.chars().all(|c| c.is_ascii_hexdigit()));
}

#[test]
fn composite_refusals_match_the_csharp_class_and_message() {
    let corpus = corpus();
    let rows = corpus["compact"]["refusals"].as_array().unwrap();
    assert_eq!(rows.len(), 9);
    for row in rows {
        let case = row["case"].as_str().unwrap();
        let name = row["message"].as_str().unwrap();
        let bytes = unhex(row["hex"].as_str().unwrap());
        let outcome = row["outcome"].as_str().unwrap();
        assert_eq!(outcome, "System.ArgumentException", "{case}");
        let error = match name {
            "HEAVY_SHIPS_UPDATE" => HeavyShipsUpdate::decode(&bytes).err(),
            "SINGLE_SHIP_UPDATE" => SingleShipUpdate::decode(&bytes).err(),
            other => panic!("unexpected compact message {other}"),
        }
        .unwrap_or_else(|| panic!("{case}: expected a refusal"));
        assert_eq!(error.class(), outcome, "{case}: class");
        assert_eq!(
            error.message(),
            row["exceptionMessage"].as_str().unwrap(),
            "{case}: message"
        );
    }
}
