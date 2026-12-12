//! RS-F11 deterministic ingress driver, included as a unit-test module so the
//! proof calls the production router without widening the server's API.
use super::*;
use crate::config::Inputs;
use serde_json::{Value, json};
use std::path::Path;

fn packed(messages: &[Vec<u8>]) -> Vec<u8> {
    let refs: Vec<_> = messages.iter().map(Vec::as_slice).collect();
    let mut bytes = vec![0; frame::packed_len(&refs).unwrap()];
    frame::pack_into(&refs, &mut bytes).unwrap();
    bytes
}

#[test]
fn dispatch_order_tape() {
    let root = Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process");
    let script_path = std::env::var("RS_F11_TAPE")
        .map(std::path::PathBuf::from)
        .unwrap_or_else(|_| root.join("dispatch-order.json"));
    let script: Value = serde_json::from_slice(&std::fs::read(script_path).unwrap()).unwrap();
    let boot = Bootstrap::fixture(
        &root.join("session-process.json"),
        &Inputs {
            working_directory: root.clone(),
            args: vec![],
            environment: Default::default(),
            cpus: 2,
        },
    )
    .unwrap();
    let mut owner = Owner::new(20);
    let mut worlds = super::super::world::boot(&mut owner, &boot.cold).unwrap();
    // An unselected mission must not overwrite the resumed seat's projection.
    // C#'s reference observes the selected mission; this extra Rust world is
    // deliberately unbound and must leave every primary-mission tape unchanged.
    worlds.extend(super::super::world::boot(&mut owner, &boot.cold).unwrap());
    // The real process installs this host before admission (process.rs Run).
    // Keep H51/H56's shared cookie projection live in this router proof too.
    for world in &mut worlds {
        world.live.state.host = Some(super::super::live::death::Host::new(
            boot.cold[0].options.population.mission_seed,
            32767,
        ));
    }

    let logging = Logging::start(false).unwrap();
    let ingress = ingress::Ingress::<()>::new(ingress::Settings::default());
    let network = Network::start(boot.settings.clone(), ingress.producer()).unwrap();
    let mut process = Process::new(
        &boot,
        Arc::new(Mutex::new(BTreeMap::new())),
        logging.log.clone(),
    )
    .unwrap();
    process.session_flight = true;
    let mut rows = Vec::new();
    for action in script["steps"].as_array().unwrap() {
        let peer = action["peer"].as_u64().unwrap_or(41) as u32;
        let ms = action["ms"].as_i64().unwrap_or(1000);
        let tick = action["tick"].as_u64().unwrap_or(20) as u32;
        let now = ms as f64 / 1000.;
        match action["op"].as_str().unwrap() {
            "admit" | "resume" => {
                process.joined(peer, &network, ms);
                let name = action["name"].as_str().unwrap_or("Order Pilot");
                let mut template = vec![0; 1128];
                template[..4].copy_from_slice(&[104, 4, 1, 0]);
                let mut message = messages_001_035::LogonRequest::decode(&template).unwrap();
                message.body.character_name = Some(name.as_bytes().into());
                message.body.zone_ticket = Some((&b""[..]).into());
                message.body.fedsrv_ver = crate::session::logon::admission::MSG_VER;
                message.body.crc_file_list = -1;
                message.body.dw_cookie = u32::MAX;
                message.body.time = 100;
                message.resume_token = 0xF1100001;
                let mut bytes = vec![0; 2048];
                let n = message.encode(&mut bytes).unwrap();
                bytes.truncate(n);
                process.dispatch(
                    peer,
                    &packed(&[bytes]),
                    &network,
                    ms,
                    &mut worlds,
                    tick,
                    now,
                );
                if action["op"] == "admit" {
                    let mut bytes = vec![0; 6];
                    messages_036_069::PositionReq {
                        body: messages_036_069::PositionReqBody {
                            side_id: action["side"].as_i64().unwrap_or(0) as i16,
                        },
                    }
                    .encode(&mut bytes)
                    .unwrap();
                    process.dispatch(
                        peer,
                        &packed(&[bytes]),
                        &network,
                        ms,
                        &mut worlds,
                        tick,
                        now,
                    );
                    process.advance(&network, ms);
                }
            }
            "packet" => {
                let messages = action["messages"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|s| crate::session::join::world::hex(s).unwrap())
                    .collect::<Vec<_>>();
                process.dispatch(
                    peer,
                    &packed(&messages),
                    &network,
                    ms,
                    &mut worlds,
                    tick,
                    now,
                );
            }
            "disconnect" => process.disconnected(peer, false, ms),
            "advance" => process.advance(&network, ms),
            "clear" => {
                process.freeze_out();
                process.out.clear();
                process.emissions.0.clear();
            }
            "publish" => {
                if process.output.is_none() {
                    process.output = Some(
                        super::super::output::Output::new(&boot.settings, process.join.config())
                            .unwrap(),
                    );
                }
                process.project(false, tick, now, &worlds);
            }
            "freeze" => process.freeze_out(),
            "capture" => {
                process.freeze_out();
                let packets = process.emissions.0.drain(..).map(|p| json!({"peer":p.peer,"hex":crate::session::join::world::to_hex(&p.bytes)})).collect::<Vec<_>>();
                let seats = process
                    .join
                    .snapshot()
                    .seats
                    .into_iter()
                    .map(|s| s.peer)
                    .collect::<Vec<_>>();
                let snapshot = process.join.snapshot();
                let leaders = snapshot
                    .sides
                    .iter()
                    .map(|s| json!([s.id, s.leader_ship_id]))
                    .collect::<Vec<_>>();
                let mut cookies = worlds
                    .iter()
                    .flat_map(|w| w.session.flight.actors.iter())
                    .filter(|a| a.peer.is_some())
                    .map(|a| (a.wire_id, a.pose.cookie))
                    .collect::<Vec<_>>();
                cookies.sort_unstable();
                rows.push(json!({"packets":packets,"seats":seats,"leaders":leaders,"owner":snapshot.mission_owner_side,"parked":process.resume.leases.len(),"cookies":cookies}));
            }
            op => panic!("unknown action {op}"),
        }
        for world in &mut worlds {
            if world.key.cookie != process.join.snapshot().cookie {
                continue;
            }
            process
                .teams
                .synchronize(&mut process.join, &mut world.live, &world.session);
            world
                .session
                .synchronize(
                    &mut world.live,
                    process.join.config(),
                    &process.join.snapshot(),
                    |peer| {
                        process
                            .connections
                            .values()
                            .any(|c| c.authenticated && c.logical == peer)
                    },
                )
                .unwrap();
            super::super::session_projection::refresh(
                &mut process.join,
                &mut process.resume,
                world,
            );
        }
    }
    if let Ok(path) = std::env::var("RS_F11_RESULT") {
        std::fs::write(path, serde_json::to_vec(&rows).unwrap()).unwrap();
    }
    // The default fixture is a queued purchase followed by host and flight
    // input. Both purchase flags must survive until the publication boundary.
    if std::env::var_os("RS_F11_TAPE").is_none() {
        let packets = rows.last().unwrap()["packets"].as_array().unwrap();
        let ack = packets
            .iter()
            .flat_map(|p| {
                let bytes = crate::session::join::world::hex(&p["hex"]).unwrap();
                frame::Frame::unpack(&bytes)
                    .unwrap()
                    .messages()
                    .map(<[u8]>::to_vec)
                    .collect::<Vec<_>>()
            })
            .find(|m| m[2..4] == 5u16.to_le_bytes())
            .expect("purchase acknowledgement");
        assert_eq!(
            ack[8], 3,
            "fBoughtEverything and FLaunch survive queued output"
        );
    }
    logging.finish();
}
