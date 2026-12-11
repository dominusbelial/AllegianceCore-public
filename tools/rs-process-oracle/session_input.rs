//! Input-only extension to the public session scenario driver.
use allegiance_server::{server::live::LiveWorld, sim::treasure::TreasureData};
use serde_json::Value;
pub fn place(world: &mut LiveWorld, input: &Value) {
    let now = world.stages.last_update;
    for row in input["placeTreasures"].as_array().into_iter().flatten() {
        world
            .insert_treasure(
                TreasureData {
                    p0: row["position"]
                        .as_array()
                        .unwrap()
                        .iter()
                        .map(|v| v.as_f64().unwrap() as f32)
                        .collect::<Vec<_>>()
                        .try_into()
                        .unwrap(),
                    v0: [0.; 3],
                    lifespan: row["lifespan"].as_f64().unwrap() as f32,
                    time0: 0,
                    object_id: 0,
                    treasure_id: row["payload"].as_i64().unwrap_or(500) as i16,
                    cluster_id: 0,
                    amount: row["amount"].as_i64().unwrap_or(1) as i16,
                    code: row["code"].as_u64().unwrap_or(4) as u8,
                    create_now: true,
                },
                now,
            )
            .unwrap();
    }
    for row in input["placeMines"].as_array().into_iter().flatten() {
        world
            .insert_mine(
                row["type"].as_i64().unwrap() as i16,
                Some(901),
                0,
                allegiance_server::sim::motion::Vector([2000., 0., 0.]),
                now,
            )
            .unwrap();
    }
}
