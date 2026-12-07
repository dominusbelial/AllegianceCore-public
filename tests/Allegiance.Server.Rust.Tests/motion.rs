//! Independent C# canonical vectors and explicit time/position contracts.
#[path = "../../tools/rs-motion-oracle/driver.rs"]
mod driver;
use allegiance_server::sim::motion::*;
#[test]
fn independent_csharp_script_matches_every_raw_bit() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/motion");
    for name in ["smoke", "scripted", "live"] {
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
fn invalid_time_has_no_motion_or_ramp_mutation_and_turret_accepts_reverse() {
    let mut k = Kinematics::default();
    let i = Inputs {
        controls: Controls {
            axes: [1.0, 0.0, 0.0],
            throttle: 1.0,
        },
        state_m: buttons::AFTERBURNER,
        hull: HullStats {
            thrust: 52800.0,
            max_speed: 120.0,
            mass: 535.0,
            side_multiplier: 4.0,
            back_multiplier: 4.0,
            max_turn_rates: [4.0; 3],
            turn_torques: [5100.0; 3],
        },
        afterburner_max_thrust: 0.0,
        afterburner_power: 0.0,
        ripcording: false,
    };
    let mut ab = Afterburner {
        on_rate: 1.0,
        max_thrust: 1000.0,
        ..Default::default()
    };
    for (start, stop) in [(0.0, 0.0), (1.0, 0.0), (0.0, f64::NAN), (f64::NAN, 1.0)] {
        assert_eq!(
            execute_move(&i, &mut k, Some(&mut ab), 100.0, start, stop),
            Err(InvalidTime)
        );
        assert_eq!(k.orientation, Orientation::default());
        assert_eq!(k.velocity, Vector::ZERO);
        assert_eq!(ab.power, 0.0);
        assert!(!ab.active);
    }
    turret_move(i.controls, &mut k, 1.0, 0.0);
    assert_ne!(k.orientation, Orientation::default());
}
