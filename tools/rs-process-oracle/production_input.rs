//! Input facts and observations for production callbacks; no simulated rule.
use allegiance_server::server::live::LiveWorld;
use serde_json::{Value, json};
pub fn setup(world: &mut LiveWorld, input: &Value) {
    if !input["observeProduction"].as_bool().unwrap_or(false) {
        return;
    }
    world.set_server_ship_allocator(
        if input["initialMiners"].is_null() {
            input["serverCounter"].as_i64().unwrap_or(1) as i32
        } else {
            world.server_ship_counter()
        },
        &input["externalShipIds"]
            .as_array()
            .into_iter()
            .flatten()
            .map(|v| v.as_i64().unwrap() as i16)
            .collect::<Vec<_>>(),
    );
    for side in input["inactiveSides"].as_array().into_iter().flatten() {
        world
            .state
            .research
            .iter_mut()
            .find(|r| r.side == side.as_i64().unwrap() as i16)
            .unwrap()
            .engine
            .cfg
            .sides[0]
            .active = false;
    }
}
pub fn fund(world: &mut LiveWorld, input: &Value, publish: bool) {
    for row in input["productionFunding"].as_array().into_iter().flatten() {
        let side = row["side"].as_i64().unwrap() as i16;
        let engine = &mut world
            .state
            .research
            .iter_mut()
            .find(|r| r.side == side)
            .unwrap()
            .engine;
        let id = engine.cfg.buckets[..engine.cfg.bucket_count]
            .iter()
            .find(|b| {
                b.item_type == row["kind"].as_u64().unwrap() as u8
                    && b.item_id == row["item"].as_i64().unwrap() as i16
            })
            .unwrap()
            .id;
        engine.cfg.player_count = 1;
        engine.cfg.players[0].side = side;
        engine.cfg.players[0].wallet = i32::MAX / 2;
        engine.clear_messages();
        let result = engine.bucket_donate(0, id, row["money"].as_i64().unwrap() as i32);
        assert!(matches!(
            result,
            allegiance_server::rules::production::BucketDonateOutcome::Ok { .. }
        ));
        // C# fixture input calls Bucket.AddMoney, whose production callback
        // publishes BUCKET_STATUS. Keep the owner's exact packet, excluding
        // the synthetic input donor's MONEY_CHANGE (not a real peer action).
        let statuses: Vec<_> = engine
            .messages()
            .iter()
            .filter(|m| u16::from_le_bytes([m.bytes[2], m.bytes[3]]) == 65)
            .map(|m| m.bytes[..m.len].to_vec())
            .collect();
        if publish {
            let peers: Vec<_> = world
                .state
                .peer_economy
                .bindings
                .iter()
                .filter_map(|&(id, p)| {
                    world
                        .state
                        .ships
                        .ship(id)
                        .filter(|s| s.side == Some(side))
                        .map(|_| p)
                })
                .collect();
            for packet in statuses {
                for &peer in &peers {
                    world
                        .state
                        .peer_economy
                        .packets
                        .push((peer, packet.clone()));
                }
            }
        }
    }
}
pub fn snapshot(world: &LiveWorld) -> Value {
    json!(world.state.actors.iter().filter_map(|a|world.state.production.npcs.get(&a.identity).map(|p|json!({"ship":a.wire_id,"drone":p.drone,"builder":p.builder,"waits":p.waits,"laid":p.laid.unwrap_or(-1),"pilot":world.state.ships.ship(a.identity).unwrap().pilot_type,"autopilot":a.autopilot}))).collect::<Vec<_>>())
}
