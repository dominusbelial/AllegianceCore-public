//! Observe the real process Output adapter; no encoding lives in this driver.
use allegiance_server::{
    broadcast::events::Offers,
    config::Inputs,
    server::{
        bootstrap::Bootstrap,
        live::{LiveWorld, session::Session},
        output::Output,
    },
    session::join::engine::{Config, SeatView, Snapshot},
    wire::frame,
};
use serde_json::{Value, json};
use std::path::Path;
pub struct Relay {
    output: Output,
    config: Config,
    periodic: bool,
}
impl Relay {
    pub fn new(root: &Path, input: &Value) -> Option<Self> {
        if !input["relay"].as_bool().unwrap_or(false)
            && !input["bindingProof"].as_bool().unwrap_or(false)
            && !input["periodic"].as_bool().unwrap_or(false)
        {
            return None;
        }
        let mut boot = Bootstrap::fixture(
            &root.join("session-process.json"),
            &Inputs {
                working_directory: root.to_path_buf(),
                args: vec![],
                environment: Default::default(),
                cpus: 2,
            },
        )
        .unwrap();
        boot.settings.values["broadcast"]["gunfireBatch"] = json!(false);
        boot.settings
            .effective
            .insert("broadcast.gunfireBatch".into(), json!(false));
        let output = Output::new(&boot.settings, &boot.join).unwrap();
        Some(Self {
            output,
            config: boot.join,
            periodic: input["periodic"].as_bool().unwrap_or(false),
        })
    }
    pub fn bindings(&self) -> Value {
        json!(
            self.output
                .world
                .peers
                .iter()
                .map(|peer| {
                    let ship = &self.output.world.ships[peer.ship];
                    json!({"peer":peer.id,"ship":(!ship.view.dead).then_some(ship.view.pose.id)})
                })
                .collect::<Vec<_>>()
        )
    }
    pub fn snapshot(&mut self, world: &LiveWorld, session: &Session, tick: u32) -> Value {
        let seats = session
            .flight
            .actors
            .iter()
            .filter_map(|a| {
                let peer = a.peer?;
                let ship = world.state.ships.ship(a.ship);
                Some(SeatView {
                    peer,
                    name: format!("seed-{peer}"),
                    ship_id: a.wire_id,
                    side_id: ship.and_then(|s| s.side).unwrap_or(-1),
                    sector_id: ship.and_then(|s| s.sector).unwrap_or(-1),
                    station_id: -1,
                    hull_id: ship.map_or(-1, |s| s.equipment.hull.hull_id),
                    money: 0,
                    score: Default::default(),
                    position_bits: ship.map_or([0; 3], |s| s.position.0.map(f32::to_bits)),
                    wing_id: 0,
                })
            })
            .collect();
        self.output.refresh(
            &self.config,
            &Snapshot {
                cookie: world.state.key.cookie,
                mission_owner_side: None,
                sides: vec![],
                seats,
                pending: vec![],
                stage: 2,
            },
            |_| true,
        );
        self.output
            .refresh_live(world, session, tick, world.stages.last_update);
        let mut sink = Capture(Vec::new(), self.periodic);
        if self.periodic {
            self.output.after(tick, world.stages.last_update, &mut sink);
            sink.0.sort_by_key(|v| v["peer"].as_u64().unwrap());
            return json!(sink.0);
        }
        self.output
            .live_effects(world, tick, world.stages.last_update, &mut sink);
        json!(sink.0)
    }
}
struct Capture(Vec<Value>, bool);
impl Offers for Capture {
    fn offer(&mut self, peer: u32, bytes: &[u8], key: i32, guaranteed: bool) {
        if self.1 {
            self.0.push(json!({"peer":peer,"key":key,"guaranteed":guaranteed,"hex":bytes.iter().map(|b|format!("{b:02x}")).collect::<String>()}));
            return;
        }
        for message in frame::Frame::unpack(bytes).unwrap().messages() {
            if matches!(frame::Header::read(message).unwrap().fmid, 213 | 217) {
                self.0.push(json!({"peer":peer,"hex":message.iter().map(|b|format!("{b:02x}")).collect::<String>()}));
            }
        }
    }
}
