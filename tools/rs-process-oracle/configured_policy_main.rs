#![forbid(unsafe_code)]
use allegiance_server::{
    config::{self, Inputs},
    server::{
        Bootstrap,
        configured::{dilation::Dilation, social::Social},
    },
    session::{
        join::{Packet, engine::JoinSession},
        logon::admission::Request,
    },
    wire::{frame, messages_036_069 as wire},
};
use serde_json::{Value, json};
use std::collections::BTreeMap;
fn main() {
    let script: Value =
        serde_json::from_slice(&std::fs::read(std::env::args().nth(1).unwrap()).unwrap()).unwrap();
    let input = Inputs {
        working_directory: std::env::current_dir().unwrap(),
        args: vec!["--config".into(), script["config"].as_str().unwrap().into()],
        environment: BTreeMap::new(),
        cpus: 8,
    };
    let config = config::resolve(&input).unwrap();
    let mut dilation = Dilation::new(
        &config,
        1. / config.values["updatesPerSecond"].as_f64().unwrap(),
    );
    let boot = Bootstrap::resolved(config).unwrap();
    let next_match = {
        let mut owner = allegiance_server::tick::Owner::new(boot.settings.updates_per_second);
        let worlds = allegiance_server::server::world::boot(&mut owner, &boot.cold).unwrap();
        allegiance_server::server::matchplay::Game::configured(&boot, &worlds[0])
            .unwrap()
            .rotation
            .config()
            .auto_next_match
    };
    let mut join = JoinSession::new(boot.join);
    let mut social = Social::new(&boot.settings, &join);
    let mut rows = Vec::new();
    for (i, action) in script["steps"].as_array().unwrap().iter().enumerate() {
        let peer = action["peer"].as_u64().unwrap_or(1) as u32;
        let now = action["nowMs"].as_f64().unwrap_or(0.) / 1000.;
        let mut packets = Vec::<Packet>::new();
        social.synchronize(&join, |_| true);
        social.owner.set_now(now);
        match action["op"].as_str().unwrap() {
            "admit" => {
                join.peer_joined(peer, 0);
                let result = join.logon(
                    0,
                    &Request {
                        peer,
                        character_name: Some(action["name"].as_str().unwrap().into()),
                        crc_file_list: -1,
                        dw_cookie: u32::MAX,
                        fedsrv_ver: allegiance_server::session::logon::admission::MSG_VER,
                        ..Default::default()
                    },
                );
                assert!(result.validated);
                join.position(peer, action["side"].as_i64().unwrap() as i16);
                join.advance((now * 1000.) as i64);
                social.synchronize(&join, |_| true);
            }
            "ready" => {
                let mut bytes = [0; 8];
                wire::PlayerReady {
                    f_ready: action["value"].as_bool().unwrap(),
                    ship_id: -1,
                }
                .encode(&mut bytes)
                .unwrap();
                packets = social.message(peer, &bytes, now);
            }
            "force" => {
                let mut bytes = [0; 8];
                wire::ForceTeamReady {
                    side_id: action["side"].as_i64().unwrap() as i16,
                    f_force_ready: action["value"].as_bool().unwrap(),
                }
                .encode(&mut bytes)
                .unwrap();
                packets = social.message(peer, &bytes, now);
            }
            "start" => {
                let mut bytes = [0; 4];
                allegiance_server::wire::messages_113_166::StartGame {}
                    .encode(&mut bytes)
                    .unwrap();
                packets = social.message(peer, &bytes, now);
            }
            "chat" => {
                packets = social.owner.chat(
                    peer,
                    &allegiance_server::session::social::Chat {
                        message: action["text"].as_str().unwrap().into(),
                        target: action["target"].as_i64().unwrap_or(0) as i32,
                        ..Default::default()
                    },
                );
            }
            "tick" => {
                packets = social.advance(now);
                if action["tickIndex"].as_i64().unwrap_or(1) % 20 == 0 {
                    packets.extend(social.clock(now));
                }
            }
            "cost" => {
                if dilation.observe(
                    action["cost"].as_f64().unwrap(),
                    action["wall"].as_f64().unwrap(),
                    false,
                ) {
                    packets = scale_packets(&social, dilation.scale);
                }
            }
            "manual" => {
                dilation.manual(action["scale"].as_f64().unwrap());
                packets = scale_packets(&social, dilation.scale);
            }
            op => panic!("{op}"),
        }
        let state = social.owner.state();
        join.match_reset_projection_mut().0[0].stage = state.stage;
        rows.push(json!({"step":i,"stage":state.stage,"nextMatch":{"enabled":next_match.enabled,"intermissionBits":next_match.intermission_seconds.to_bits()},"budgets":state.budgets.iter().map(|(p,b)|json!({"peer":p,"value":b})).collect::<Vec<_>>(),"seats":state.seats.iter().map(|s|json!({"peer":s.peer,"ready":s.ready})).collect::<Vec<_>>(),"sides":state.sides.iter().map(|s|json!({"id":s.id,"ready":s.ready,"force":s.force_ready,"leader":s.leader_ship_id})).collect::<Vec<_>>(),"scaleBits":dilation.scale.to_bits(),"controller":dilation.controller.as_ref().map(|c|json!({"costBits":c.smoothed_cost.to_bits(),"engaged":c.engaged,"manual":c.manual})),"packets":packets.iter().map(|p|{let slices=p.messages.iter().map(Vec::as_slice).collect::<Vec<_>>();let mut bytes=vec![0;frame::packed_len(&slices).unwrap()];frame::pack_into(&slices,&mut bytes).unwrap();json!({"peer":p.recipient,"hex":allegiance_server::session::join::world::to_hex(&bytes)})}).collect::<Vec<_>>() }));
        if script["observeCountdown"].as_bool().unwrap_or(false) {
            rows.last_mut().unwrap()["countdownStartBits"] =
                json!(social.countdown_start.to_bits());
        }
    }
    println!("{}", json!(rows));
}
fn scale_packets(s: &Social, scale: f64) -> Vec<Packet> {
    let mut bytes = vec![0; 8];
    allegiance_server::wire::extensions::TimescaleUpdate {
        scale_x1000: ((scale as f32) * 1000.).round_ties_even() as u32,
    }
    .encode(&mut bytes)
    .unwrap();
    s.owner
        .state()
        .seats
        .iter()
        .map(|s| Packet::single(s.peer, bytes.clone()))
        .collect()
}
