#![allow(dead_code)]
use allegiance_server::{
    data::core_parts::Hull,
    sim::{
        dock::{Ship, Station, World},
        equipment,
        motion::{Orientation, Vector},
        transit::{Flight, Transit, Warp},
    },
};
pub fn ship(id: u64, cap: i16) -> Ship {
    let mut bytes = [0u8; 540];
    bytes[494..496].copy_from_slice(&cap.to_le_bytes());
    for (off, n) in [
        (364, 100.0f32),
        (424, 10.0),
        (436, 2.0),
        (440, 30.0),
        (452, 100.0),
    ] {
        bytes[off..off + 4].copy_from_slice(&n.to_le_bytes());
    }
    let mut s = Ship::new(
        id,
        equipment::Ship::new(
            Hull::decode(&bytes).unwrap(),
            equipment::Env::identity(0.5),
            1000.0,
        ),
    );
    s.mission = Some(1);
    s.sector = Some(0);
    s.side = Some(0);
    s.peer = true;
    s
}
pub fn station() -> Station {
    Station {
        id: 100,
        mission: 1,
        sector: 1,
        side: 0,
        position: Vector([1000.0, 0.0, 0.0]),
        orientation: Orientation::default(),
        radius: 100.0,
        capabilities: 8,
        shield: 1.0,
        dead: false,
        resolved: true,
        launch_position: 0,
        last_launch: f64::NEG_INFINITY,
    }
}
pub fn warp(id: i16, sector: i16, partner: i16, destination: Option<i16>) -> Warp {
    Warp {
        id,
        sector,
        destination,
        partner,
        position: Some(Vector::ZERO),
        forward: Vector([0.0, 0.0, -1.0]),
        radius: 30.0,
        mass_limit: -1.0,
    }
}
pub fn world(n: u64) -> (World, Transit) {
    let mut w = World::default();
    w.mission_time = 1000.0;
    w.sectors = vec![(0, Vec::new()), (1, Vec::new())];
    let mut t = Transit::default();
    t.sectors = vec![(0, 1000.0), (1, 999.5)];
    t.warps = vec![warp(10, 0, 11, Some(1)), warp(11, 1, 10, Some(0))];
    for id in 1..=n {
        w.register(ship(id, 0x40));
        t.register(Flight::new(id));
        t.peers.push(id);
    }
    (w, t)
}
