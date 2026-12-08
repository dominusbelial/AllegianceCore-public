//! Independent C# canonical vectors for the RS-H40 equipment tape: every
//! published golden must replay bit-exactly through the owned driver.
#[path = "../../tools/rs-equipment-oracle/driver.rs"]
mod driver;
use allegiance_server::data::core_parts::{Equipment, Hull};
use allegiance_server::sim::equipment::{Env, FULLY_MOUNTED, Ship, can_mount_part, crate_slot};

#[test]
fn independent_csharp_script_matches_every_raw_bit() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/equipment");
    // The 10,800-row live tape is gzip-only (evidence cap); the checker
    // replays it. These two plain traces replay here without a dependency.
    for name in ["smoke", "scripted"] {
        let script = serde_json::from_slice(
            &std::fs::read(root.join(format!("{name}.script.json"))).unwrap(),
        )
        .unwrap();
        let expected = std::fs::read_to_string(root.join(format!("{name}.trace"))).unwrap();
        assert_eq!(
            driver::trace(&script),
            expected,
            "independent C# case {name}"
        );
    }
}

#[test]
fn wire_fraction_byte_and_cargo_slot_edges() {
    // MountedPart.FractionMounted getter: clamp((int)(fraction*240+0.5),0,240).
    assert_eq!(Ship::fraction_byte(0.0), 0);
    assert_eq!(Ship::fraction_byte(1.0), FULLY_MOUNTED);
    assert_eq!(Ship::fraction_byte(0.5 / 240.0 * 2.0 + 0.4 / 240.0), 1);
    assert_eq!(Ship::fraction_byte(-1.0), 0);
    assert_eq!(Ship::fraction_byte(2.0), FULLY_MOUNTED);
    // init: min(1, byte/240).
    assert_eq!(Ship::fraction_from_byte(240), 1.0);
    assert_eq!(Ship::fraction_from_byte(300), 1.0);
    assert_eq!(Ship::fraction_from_byte(0), 0.0);
    // CargoSlotForMount: slot = -mount - 1.
    assert_eq!(crate_slot(-1), 0);
    assert_eq!(crate_slot(-5), 4);
}

#[test]
fn can_mount_part_follows_the_native_slot_rules() {
    // Synthetic 2-fixed hardpoint hull: weapon masks come from hardpoints,
    // everything else mounts only at 0 through PmEquipment; cargo is any
    // in-range negative mount (Igc/hullTypeIGC.h:163-176,199-213).
    let mut raw = vec![0_u8; 540 + 60];
    raw[450] = 2;
    raw[451] = 1;
    raw[540 + 26] = 0xFF; // hardpoint 0 part mask low byte
    raw[540 + 27] = 0x00;
    raw[540 + 30 + 26] = 0x0F;
    raw[540 + 30 + 27] = 0x00;
    raw[540 + 28] = 1;
    let hull = Hull::decode(&raw).unwrap();
    assert!(can_mount_part(&hull, 0x00FF, Equipment::Weapon, 0));
    assert!(!can_mount_part(&hull, -0x100, Equipment::Weapon, 0));
    assert!(can_mount_part(&hull, 0x0001, Equipment::Weapon, 1)); // covered by 0x000F
    assert!(!can_mount_part(&hull, 0x0010, Equipment::Weapon, 1)); // not covered
    assert!(!can_mount_part(&hull, 0x0001, Equipment::Shield, 1)); // non-weapon: mount 0 only
    assert!(can_mount_part(&hull, 0, Equipment::Shield, 0)); // mask 0 covered by empty mask
    assert!(can_mount_part(&hull, 0, Equipment::Pack, -5));
    assert!(!can_mount_part(&hull, 0, Equipment::Pack, -6));
}

#[test]
fn identity_env_reads_the_mount_rate_constant_with_the_csharp_fallback() {
    let env = Env::identity(0.5);
    assert_eq!(env.mount_rate, 0.5);
    assert_eq!(env.reload_debounce, 1.0); // 0.5 / 0.5 in f64
    assert_eq!(env.ga, [1.0; 4]);
}
