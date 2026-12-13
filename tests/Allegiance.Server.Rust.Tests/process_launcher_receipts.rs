#![forbid(unsafe_code)]
//! RS-H69N: the receipt preserves C# Ship.cs:4206-4232 callback order and
//! depletion identity (Server.Combat.cs:626-684); the inventory stays H42B's.
use allegiance_server::{
    data::{catalog::StaticCore, core_parts::Equipment, igc::File},
    sim::{
        equipment::{Env, ReloadOutcome, Ship},
        launcher::ReloadReceipt,
    },
};
fn ship() -> (StaticCore, Ship) {
    let raw = include_bytes!("fixtures/process/live/launchers.igc");
    let core = StaticCore::load(&File::parse(raw, false).unwrap()).unwrap();
    let ship = Ship::new(core.hulls.get(0).unwrap().clone(), Env::identity(0.5), 10.0);
    (core, ship)
}
fn mount(core: &StaticCore, ship: &mut Ship, part: i16, amount: i32, mount: i8) {
    assert!(ship.mount_launcher(core, part, amount, mount as u8, 240));
}
fn check(r: &ReloadReceipt, outcome: ReloadOutcome, et: Equipment, entries: &[(i8, i16)]) {
    assert_eq!(r.outcome, outcome);
    assert_eq!((r.equipment, r.mount), (et, 0));
    assert_eq!(r.entries(), entries);
}
#[test]
fn ordered_same_type_topups_and_partial_transfer_are_retained() {
    let (core, mut s) = ship();
    mount(&core, &mut s, 290, 0, 0);
    mount(&core, &mut s, 290, 3, -1);
    mount(&core, &mut s, 290, 3, -5);
    let r = s.auto_reload_launcher_with_receipt(Equipment::Magazine);
    check(
        &r,
        ReloadOutcome::Reloaded,
        Equipment::Magazine,
        &[(-5, 3), (-1, 1)],
    );
    assert_eq!(s.parts[0].amount, 4);
    assert_eq!(s.cargo[0].as_ref().unwrap().amount, 2);
    assert!(s.cargo[4].is_none());
    assert_eq!(s.parts[0].mounted_fraction, 0.0);
    assert_eq!(s.parts[0].time_loaded, 13.0);
    s.try_remove_part(Equipment::Magazine, 0);
    assert_eq!(
        r.entries(),
        &[(-5, 3), (-1, 1)],
        "receipt owns its entries across later inventory mutations"
    );
}
#[test]
fn replacement_precedes_its_topup_and_same_type_precedes_any_replacement() {
    let (core, mut s) = ship();
    mount(&core, &mut s, 291, 0, 0);
    mount(&core, &mut s, 292, 2, -1);
    mount(&core, &mut s, 292, 3, -3);
    let r = s.auto_reload_launcher_with_receipt(Equipment::Dispenser);
    check(
        &r,
        ReloadOutcome::Reloaded,
        Equipment::Dispenser,
        &[(-1, -1), (-3, 2)],
    );
    assert_eq!((s.parts[0].part_id, s.parts[0].amount), (292, 4));
    let (_, mut same) = ship();
    mount(&core, &mut same, 291, 0, 0);
    mount(&core, &mut same, 292, 2, -1);
    mount(&core, &mut same, 291, 1, -5);
    let r = same.auto_reload_launcher_with_receipt(Equipment::Dispenser);
    check(
        &r,
        ReloadOutcome::Reloaded,
        Equipment::Dispenser,
        &[(-5, 1)],
    );
    assert_eq!(same.parts[0].part_id, 291);
    assert!(same.cargo[0].is_some());
}
#[test]
fn depletion_and_not_attempted_have_empty_entries_and_exact_drop_identity() {
    let (core, mut s) = ship();
    mount(&core, &mut s, 293, 0, 0);
    let r = s.auto_reload_launcher_with_receipt(Equipment::ChaffLauncher);
    check(&r, ReloadOutcome::Depleted, Equipment::ChaffLauncher, &[]);
    assert!(s.parts.is_empty());
    check(
        &s.auto_reload_launcher_with_receipt(Equipment::ChaffLauncher),
        ReloadOutcome::NotAttempted,
        Equipment::ChaffLauncher,
        &[],
    );
    check(
        &s.auto_reload_launcher_with_receipt(Equipment::Weapon),
        ReloadOutcome::NotAttempted,
        Equipment::Weapon,
        &[],
    );
}
#[test]
fn empty_edge_spending_exposes_the_receipt_and_legacy_inventory_is_identical() {
    let (core, mut old) = ship();
    let (_, mut new) = ship();
    for s in [&mut old, &mut new] {
        mount(&core, s, 290, 2, 0);
        mount(&core, s, 290, 3, -1);
    }
    old.spend_launcher(290, Equipment::Magazine);
    assert!(
        new.spend_launcher_with_receipt(290, Equipment::Magazine)
            .is_none()
    );
    old.spend_launcher(290, Equipment::Magazine);
    let r = new
        .spend_launcher_with_receipt(290, Equipment::Magazine)
        .unwrap();
    check(&r, ReloadOutcome::Reloaded, Equipment::Magazine, &[(-1, 3)]);
    assert_eq!(format!("{old:?}"), format!("{new:?}"));
    assert!(
        new.spend_launcher_with_receipt(291, Equipment::Dispenser)
            .is_none()
    );
}
