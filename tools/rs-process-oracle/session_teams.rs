//! Input-only preflight H54 fixture setup, then the process composition owner.
use allegiance_server::{
    config::Inputs,
    server::{
        bootstrap::Bootstrap,
        live::{LiveWorld, teams::Teams},
    },
    session::{
        join::engine::JoinSession,
        logon::admission::{MSG_VER, Request},
    },
    wire::frame,
};
use serde_json::{Value, json};
use std::path::Path;
pub struct Fixture {
    pub join: JoinSession,
    pub teams: Teams,
    pub packets: Vec<Value>,
    pub wire_packets: Vec<Value>,
    pub started: bool,
    resume: allegiance_server::session::resume::ResumeSession,
}
impl Fixture {
    pub fn new(root: &Path, input: &Value) -> Option<Self> {
        if !input["teams"].as_bool().unwrap_or(false) {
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
        boot.join.missions[0].stage = 0;
        boot.join.missions[0].allow_defections = true;
        if input["startedTeams"].as_bool().unwrap_or(false) {
            boot.join.missions[0].max_players_per_team = 100;
            boot.join.missions[0].max_team_imbalance = 1;
        }
        let mut join = JoinSession::new(boot.join);
        for row in input["attach"].as_array().unwrap() {
            let peer = row["peer"].as_u64().unwrap() as u32;
            join.peer_joined(peer, 0);
            let request = Request {
                peer,
                character_name: Some(format!("seed-{peer}")),
                dw_cookie: u32::MAX,
                fedsrv_ver: MSG_VER,
                crc_file_list: -1,
                ..Default::default()
            };
            assert!(join.logon(0, &request).validated);
            let wire = row["ship"].as_i64().unwrap() as i16;
            let side = input["ships"]
                .as_array()
                .unwrap()
                .iter()
                .find(|s| s["id"].as_i64() == Some(wire as i64))
                .unwrap()["side"]
                .as_i64()
                .unwrap() as i16;
            join.position(peer, side);
        }
        join.advance(1);
        for row in input["attach"].as_array().unwrap() {
            join.seat_view_mut(row["peer"].as_u64().unwrap() as u32)
                .unwrap()
                .ship_id = row["ship"].as_i64().unwrap() as i16;
        }
        let snapshot = join.snapshot();
        let (leaders, owner) = join.ownership_projection_mut();
        leaders.clear();
        for row in snapshot.seats {
            leaders.entry(row.side_id).or_insert(row.ship_id);
        }
        *owner = Some(0);
        if input["startedTeams"].as_bool().unwrap_or(false) {
            join.match_reset_projection_mut().0[0].stage =
                input["missionStage"].as_i64().unwrap_or(2) as i32;
        }
        let mut resume = allegiance_server::session::resume::ResumeSession::new(Default::default());
        resume.add_mission(
            allegiance_server::session::resume::Mission {
                cookie: 1,
                epoch: 1,
                stage: 2,
                owner_side: None,
            },
            join.snapshot()
                .sides
                .iter()
                .map(|s| allegiance_server::session::resume::Side {
                    id: s.id,
                    leader: None,
                    active: true,
                    auto_accept: true,
                })
                .collect(),
        );
        Some(Self {
            resume,
            join,
            teams: Default::default(),
            packets: Vec::new(),
            wire_packets: Vec::new(),
            started: input["startedTeams"].as_bool().unwrap_or(false),
        })
    }
    pub fn admit(
        &mut self,
        world: &mut LiveWorld,
        peer: u32,
        wire: i16,
        session: &allegiance_server::server::live::session::Session,
    ) {
        let side = world.state.ship(wire).unwrap().side.unwrap();
        self.join.peer_joined(peer, 0);
        assert!(
            self.join
                .logon(
                    0,
                    &Request {
                        peer,
                        character_name: Some(format!("seed-{peer}")),
                        dw_cookie: u32::MAX,
                        fedsrv_ver: MSG_VER,
                        crc_file_list: -1,
                        ..Default::default()
                    }
                )
                .validated
        );
        self.join.position(peer, side);
        self.join.advance(1);
        self.join.seat_view_mut(peer).unwrap().ship_id = wire;
        let (leaders, _) = self.join.ownership_projection_mut();
        leaders.insert(side, wire);
        self.teams.synchronize(&mut self.join, world, session);
    }
    pub fn packet(
        &mut self,
        world: &mut LiveWorld,
        peer: u32,
        bytes: &[u8],
        bot: bool,
        session: &mut allegiance_server::server::live::session::Session,
        tick: u32,
    ) {
        let frame = frame::Frame::unpack(bytes).unwrap();
        for message in frame.messages() {
            for packet in
                self.teams
                    .message(&mut self.join, world, peer, message, bot, session, tick)
            {
                if self.started {
                    let mut bytes =
                        vec![0; packet.messages.iter().map(Vec::len).sum::<usize>() + 4];
                    let messages: Vec<_> = packet.messages.iter().map(Vec::as_slice).collect();
                    frame::pack_into(&messages, &mut bytes).unwrap();
                    self.wire_packets.push(json!({"peer":packet.recipient,"hex":bytes.iter().map(|b|format!("{b:02x}")).collect::<String>()}));
                }
                for message in packet.messages {
                    let fmid = frame::Header::read(&message).unwrap().fmid;
                    if matches!(fmid, 40 | 42 | 121 | 123 | 124 | 125 | 126 | 191)
                        || self.started && fmid == 52
                    {
                        self.packets.push(json!({"peer":packet.recipient,"hex":message.iter().map(|b|format!("{b:02x}")).collect::<String>()}));
                    }
                }
            }
        }
    }
    pub fn snapshot(&mut self, world: &LiveWorld) -> Value {
        allegiance_server::server::session_projection::ownership(
            &self.join,
            &mut self.resume,
            world,
        );
        let snapshot = self.join.snapshot();
        json!({"liveSides":world.state.actors.iter().filter_map(|a|world.state.ships.ship(a.identity).filter(|s|s.sector.is_some()).map(|ship|json!({"id":a.wire_id,"side":ship.side}))).collect::<Vec<_>>(),"resumeOwner":self.resume.missions[&1].owner_side,"resumeLeaders":self.resume.sides.values().map(|s|json!({"side":s.id,"leader":s.leader})).collect::<Vec<_>>(),"owner":world.state.owner_side,"leaders":snapshot.sides.iter().map(|s|json!({"side":s.id,"leader":s.leader_ship_id})).collect::<Vec<_>>(),"ships":snapshot.seats.iter().map(|s|json!({"peer":s.peer,"ship":s.ship_id,"side":s.side_id})).collect::<Vec<_>>(),"packets":self.packets})
    }
}
