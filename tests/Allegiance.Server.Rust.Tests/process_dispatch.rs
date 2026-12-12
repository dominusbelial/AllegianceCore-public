//! RS-F07 process adapters. The raw join order deliberately bypasses RS-F05.
use allegiance_server::{
    config::Inputs,
    server::{Bootstrap, output::Output},
    session::{
        join::engine::JoinSession,
        logon::admission::{MSG_VER, Request},
    },
    wire::frame::Frame,
};
use std::path::{Path, PathBuf};

fn fixtures() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process")
}

#[test]
fn join_broadcast_repeats_own_status_before_raw_own_pose() {
    // C# Lobby.cs:5403-5408 and Broadcast.cs:903-912 send both copies.
    // Native FedSrv.CPP:3691-3719,4187 orders status before pose.
    let root = fixtures();
    let boot = Bootstrap::fixture(
        &root.join("process.json"),
        &Inputs {
            working_directory: root,
            args: vec![],
            environment: Default::default(),
            cpus: 2,
        },
    )
    .unwrap();
    let mut output = Output::new(&boot.settings, &boot.join).unwrap();
    let mut join = JoinSession::new(boot.join);
    join.peer_joined(41, 0);
    assert!(
        join.logon(
            0,
            &Request {
                peer: 41,
                character_name: Some("Dispatch Pilot".into()),
                dw_cookie: u32::MAX,
                fedsrv_ver: MSG_VER,
                crc_file_list: -1,
                ..Default::default()
            }
        )
        .validated
    );
    join.position(41, 0);
    let packets = join.advance(1);
    let mut burst = Vec::new();
    for packet in packets {
        for message in packet.messages {
            output.acknowledge(packet.recipient, &message);
            burst.push(u16::from_le_bytes([message[2], message[3]]));
        }
    }
    assert!(
        burst.contains(&90),
        "the join owner sends its initial status"
    );
    output.refresh(join.config(), &join.snapshot(), |_| true);
    let mut raw = allegiance_server::server::output::Emissions::default();
    output.after(1, 0.05, &mut raw);
    let fmids: Vec<_> = raw
        .0
        .iter()
        .filter(|p| p.peer == 41)
        .flat_map(|p| {
            Frame::unpack(&p.bytes)
                .unwrap()
                .messages()
                .map(|m| u16::from_le_bytes([m[2], m[3]]))
                .collect::<Vec<_>>()
        })
        .collect();
    let status = fmids
        .iter()
        .position(|&id| id == 90)
        .expect("first broadcast status must not be suppressed");
    let pose = fmids
        .iter()
        .position(|&id| id == 78)
        .expect("first own pose");
    assert!(
        status < pose,
        "raw order must be status then pose: {fmids:?}"
    );
    assert_eq!(fmids.iter().filter(|&&id| id == 90).count(), 1);
}

#[test]
fn successor_fixed_map_seed_is_raw_next_in_both_builders() {
    use allegiance_server::{
        data::net_random::NetRandom,
        rules::rotation::world::WorldBuilder,
        server::{matchplay::Game, world},
        tick::Owner,
    };
    // Lifecycle.cs:1534,1659-1662 uses Random.Next(). Select a seed that
    // exposes floating-point truncation in Next(Int32.MaxValue), not only
    // the typed tape difference. Native seed policy: missionigc.cpp:3269-3294.
    let seed = (1..100_000)
        .find(|&seed| {
            NetRandom::new(seed).next_i32() != NetRandom::new(seed).next_max(i32::MAX).unwrap()
        })
        .expect("a raw/scaled divergence");
    let expected = NetRandom::new(seed).next_i32();
    let root = fixtures();
    let boot = Bootstrap::fixture(
        &root.join("normal-game.json"),
        &Inputs {
            working_directory: root,
            args: vec![],
            environment: Default::default(),
            cpus: 2,
        },
    )
    .unwrap();
    let mut owner = Owner::new(20);
    let mut worlds = world::boot(&mut owner, &boot.cold).unwrap();
    let mut game = Game::new(&boot, &worlds[0]).unwrap();
    let selection = game.rotation.advance_match().unwrap();
    assert!(selection.map_seed.is_none());
    let built = WorldBuilder::new(seed)
        .build(
            &boot.cold[0].core,
            Some(&boot.cold[0].map),
            &selection,
            game.rotation.config(),
        )
        .unwrap();
    assert_eq!(built.map_seed, expected);
    worlds[0].live.state.random = NetRandom::new(seed);
    let successor = world::rotate(&mut owner, &worlds[0], &boot.cold[0], &selection).unwrap();
    let mut continuation = NetRandom::new(seed);
    continuation.next_i32();
    assert_eq!(
        successor.live.state.random.clone().next_i32(),
        continuation.next_i32()
    );
}

#[test]
fn requested_skill_snapshot_preserves_live_counts_and_sparse_damage_without_finalizing() {
    use allegiance_server::service::metrics::receipts::Skills;
    // Server.Skills.cs:11-15 / SkillTelemetry.cs:86-116. Query is read-only.
    let mut skills = Skills::new(7, &[1, 0]);
    skills.record(Some(0), 26);
    skills.record(Some(0), 10);
    skills.damage(Some(1), true, 4);
    let rows = skills.snapshot();
    assert_eq!(rows.match_number, 7);
    assert_eq!(rows.sides[0].side, 0);
    assert_eq!(rows.sides[0].counts[26], 1);
    assert_eq!(rows.sides[0].counts[10], 1);
    assert_eq!(rows.sides[1].damage, [(1, 4, 1)]);
    assert!(!skills.completed);
    skills.record(Some(0), 26);
    assert_eq!(skills.snapshot().sides[0].counts[26], 2);
}

fn admitted_world(sides: &[i16]) -> allegiance_server::server::world::RuntimeWorld {
    use allegiance_server::{server::world, tick::Owner};
    let root = fixtures();
    let boot = Bootstrap::fixture(
        &root.join("session-process.json"),
        &Inputs {
            working_directory: root,
            args: vec![],
            environment: Default::default(),
            cpus: 2,
        },
    )
    .unwrap();
    let mut owner = Owner::new(20);
    let mut world = world::boot(&mut owner, &boot.cold).unwrap().remove(0);
    let mut join = JoinSession::new(boot.join);
    for (index, &side) in sides.iter().enumerate() {
        let peer = 41 + index as u32;
        join.peer_joined(peer, 0);
        assert!(
            join.logon(
                0,
                &Request {
                    peer,
                    character_name: Some(format!("Dispatch {index}")),
                    dw_cookie: u32::MAX,
                    fedsrv_ver: MSG_VER,
                    crc_file_list: -1,
                    ..Default::default()
                }
            )
            .validated
        );
        join.position(peer, side);
        join.advance(1);
    }
    world
        .session
        .synchronize(&mut world.live, join.config(), &join.snapshot(), |_| true)
        .unwrap();
    world
}
fn packet(messages: &[&[u8]]) -> Vec<u8> {
    use allegiance_server::wire::frame;
    let mut packet = vec![0; frame::packed_len(messages).unwrap()];
    frame::pack_into(messages, &mut packet).unwrap();
    packet
}

#[test]
fn docked_launch_and_ripcord_cancel_share_the_ordered_ingress_packet() {
    use allegiance_server::{
        sim::transit::{Anchor, AnchorKind},
        wire::messages_036_069::DockedClient,
        wire::messages_167_200::RipcordRequest,
    };
    // Dispatch.cs:916-958; FedSrv.CPP:7031-7135,7717-7723.
    let mut world = admitted_world(&[0]);
    let id = world.session.binding(41).unwrap().identity;
    assert!(world.live.state.ships.ship(id).unwrap().station.is_some());
    world.live.transit.flight_mut(id).unwrap().ripcord = Some(Anchor {
        kind: AnchorKind::Station,
        id: 999,
        wire_id: 100,
        sector: 0,
    });
    let mut docked = [0; 6];
    DockedClient { station_id: -1 }.encode(&mut docked).unwrap();
    let mut cancel = [0; 6];
    RipcordRequest { sid_ripcord: -1 }
        .encode(&mut cancel)
        .unwrap();
    let bytes = packet(&[&docked, &cancel]);
    world
        .session
        .packet(&mut world.live, 41, &bytes, 1.0, 20, 1000);
    assert!(world.live.state.ships.ship(id).unwrap().station.is_none());
    assert!(world.live.transit.flight(id).unwrap().ripcord.is_none());
    assert_eq!(world.session.flight.actor(41).unwrap().pose.cookie, 2);
    assert!(
        world
            .session
            .packets
            .iter()
            .any(|(p, bytes)| *p == 41 && bytes[2..4] == 7u16.to_le_bytes())
    );
}

#[test]
fn ghost_launch_rejects_without_advancing_cookie_or_mission_random() {
    use allegiance_server::wire::{messages_036_069::DockedClient, messages_070_112::TeleportAck};
    // Docking.cs:2427-2443; FedSrv.CPP:7048,7067-7073.
    let mut world = admitted_world(&[0]);
    let id = world.session.binding(41).unwrap().identity;
    let station = world.live.state.ships.ship(id).unwrap().station;
    world
        .session
        .flight
        .actors
        .iter_mut()
        .find(|a| a.peer == Some(41))
        .unwrap()
        .ghost = true;
    let expected = world.live.state.random.clone().next_i32();
    let mut message = [0; 6];
    DockedClient { station_id: -1 }
        .encode(&mut message)
        .unwrap();
    world
        .session
        .packet(&mut world.live, 41, &packet(&[&message]), 1.0, 20, 1000);
    assert_eq!(world.live.state.ships.ship(id).unwrap().station, station);
    assert_eq!(world.session.flight.actor(41).unwrap().pose.cookie, 1);
    assert_eq!(world.live.state.random.clone().next_i32(), expected);
    let ack = &world.session.packets[0].1;
    assert_eq!(
        TeleportAck::decode(&ack[..ack.len() - 4])
            .unwrap()
            .station_id,
        -1
    );
}

#[test]
fn denied_player_donation_is_atomic_and_unknown_target_echo_is_uncharged() {
    use allegiance_server::wire::messages_036_069::{MoneyChange, PlayerDonate};
    // Economy.cs:345-403; native FedSrv.CPP:7220-7256.
    let mut world = admitted_world(&[0, 1]);
    let donor = world.session.binding(41).unwrap().identity;
    let recipient = world.session.binding(42).unwrap().identity;
    // Place the second admitted pilot on the donor's side for this fixture.
    world.live.state.ships.ship_mut(recipient).unwrap().side = Some(0);
    let wire = world.live.state.wire_for_identity(recipient).unwrap();
    world.live.state.wallets.insert(donor, 10);
    let mut request = [0; 12];
    PlayerDonate {
        money_given: 3,
        ship_id: wire,
    }
    .encode(&mut request)
    .unwrap();
    let mut charges = 0;
    world.session.packet_with_budget(
        &mut world.live,
        41,
        &packet(&[&request]),
        1.0,
        20,
        1000,
        &mut |_| {
            charges += 1;
            false
        },
    );
    assert_eq!(charges, 1);
    assert_eq!(world.live.state.wallets[&donor], 10);
    assert_eq!(world.live.state.wallets[&recipient], 0);
    assert!(world.session.packets.is_empty());
    PlayerDonate {
        money_given: 3,
        ship_id: -1,
    }
    .encode(&mut request)
    .unwrap();
    world.session.packet_with_budget(
        &mut world.live,
        41,
        &packet(&[&request]),
        1.0,
        20,
        1000,
        &mut |_| panic!("the single-peer bounce is not charged"),
    );
    assert_eq!(world.live.state.wallets[&donor], 10);
    assert_eq!(world.session.packets.len(), 1);
    let (peer, bytes) = &world.session.packets[0];
    let change = MoneyChange::decode(&bytes[..bytes.len() - 4]).unwrap();
    assert_eq!((*peer, change.d_money, change.sid_from), (41, 3, -1));
}

#[test]
fn self_transfer_then_hull_bucket_investment_uses_the_same_live_wallet() {
    use allegiance_server::wire::messages_036_069::{BucketDonate, PlayerDonate};
    // Economy.cs:372-407,548-632; Side.cs:244-245,285-294;
    // native FedSrv.CPP:7162-7196,7236-7245.
    let mut world = admitted_world(&[0]);
    let donor = world.session.binding(41).unwrap().identity;
    let wire = world.live.state.wire_for_identity(donor).unwrap();
    world.live.state.wallets.insert(donor, 10);
    let bucket = world.live.state.research[0].engine.cfg.buckets[0].id;
    let mut donate = [0; 12];
    PlayerDonate {
        money_given: 1,
        ship_id: wire,
    }
    .encode(&mut donate)
    .unwrap();
    let mut invest = [0; 12];
    BucketDonate {
        money_given: 1,
        i_bucket: bucket,
    }
    .encode(&mut invest)
    .unwrap();
    world.session.packet(
        &mut world.live,
        41,
        &packet(&[&donate, &invest]),
        1.0,
        20,
        1000,
    );
    assert_eq!(world.live.state.wallets[&donor], 9);
    assert_eq!(
        world.live.state.research[0].engine.cfg.buckets[0].invested_money,
        1
    );
    assert_eq!(
        world.live.state.economy.cfg.bucket_count, 0,
        "the H48 transaction must not leave a second live bucket"
    );
    let fmids: Vec<_> = world
        .session
        .packets
        .iter()
        .map(|(_, b)| u16::from_le_bytes([b[2], b[3]]))
        .collect();
    assert_eq!(fmids, [60, 60, 65]);
}

#[test]
fn destroyed_stations_cannot_enable_hull_investment() {
    use allegiance_server::{
        server::live::LiveWorld,
        sim::{fire, motion::Vector},
        wire::messages_036_069::{BucketDonate, DockedClient},
    };
    // C# Side.cs:285-294 enumerates live sector membership, unlike retained
    // host registry records. Native sideigc.h:265-280.
    fn destroy(world: &mut LiveWorld, station: u64) {
        for tick in 0..4 {
            if world.state.receive(
                station,
                fire::Hit {
                    damage_type: fire::COLLISION_DAMAGE,
                    amount: 1_000_000_000.0,
                    time: 1.0 + f64::from(tick),
                    position1: Vector([0.0; 3]),
                    position2: Vector([0.0; 3]),
                    launcher: None,
                },
            ) == fire::DamageResult::Killed
            {
                break;
            }
        }
        assert!(world.state.ships.station(station).unwrap().dead);
    }
    let mut world = admitted_world(&[0]);
    let pilot = world.session.binding(41).unwrap().identity;
    let mut relocate = [0; 6];
    DockedClient { station_id: -1 }
        .encode(&mut relocate)
        .unwrap();
    world
        .session
        .packet(&mut world.live, 41, &packet(&[&relocate]), 6.0, 120, 6000);
    assert!(
        world
            .live
            .state
            .ships
            .ship(pilot)
            .unwrap()
            .station
            .is_none()
    );
    let owned: Vec<_> = world
        .live
        .state
        .ships
        .stations
        .iter()
        .filter(|s| s.side == 0)
        .map(|s| s.id)
        .collect();
    for station in owned {
        destroy(&mut world.live, station);
    }
    // Even a fully researched side needs an actual station in AnyStationBuilds.
    let engine = &mut world.live.state.research[0].engine;
    engine.cfg.sides[0].dev_techs.fill(255);
    let bucket = engine.cfg.buckets[0].id;
    world.live.state.wallets.insert(pilot, 10);
    let mut invest = [0; 12];
    BucketDonate {
        money_given: 1,
        i_bucket: bucket,
    }
    .encode(&mut invest)
    .unwrap();
    world
        .session
        .packet(&mut world.live, 41, &packet(&[&invest]), 7.0, 140, 7000);
    assert_eq!(world.live.state.wallets[&pilot], 10);
    assert_eq!(
        world.live.state.research[0].engine.cfg.buckets[0].invested_money,
        0
    );
}

#[test]
fn actual_tcp_join_sends_two_statuses_then_first_pose_in_raw_wire_order() {
    use std::{
        io::{BufRead, BufReader, Read, Write},
        net::TcpStream,
        process::{Child, Command, Stdio},
        sync::mpsc,
        thread,
        time::{Duration, Instant},
    };
    struct Guard {
        child: Child,
        fixture: PathBuf,
    }
    impl Drop for Guard {
        fn drop(&mut self) {
            let _ = self.child.kill();
            let _ = self.child.wait();
            let _ = std::fs::remove_file(&self.fixture);
        }
    }
    fn send(socket: &mut TcpStream, message: &[u8]) {
        let bytes = packet(&[message]);
        socket.write_all(&[2]).unwrap();
        socket
            .write_all(&(bytes.len() as u32).to_le_bytes())
            .unwrap();
        socket.write_all(&bytes).unwrap();
    }
    fn receive(socket: &mut TcpStream) -> Vec<Vec<u8>> {
        let mut header = [0; 5];
        socket.read_exact(&mut header).unwrap();
        assert_eq!(header[0], 2);
        let len = u32::from_le_bytes(header[1..].try_into().unwrap()) as usize;
        assert!(len < 65536);
        let mut bytes = vec![0; len];
        socket.read_exact(&mut bytes).unwrap();
        Frame::unpack(&bytes)
            .unwrap()
            .messages()
            .map(<[u8]>::to_vec)
            .collect()
    }
    // Native FedSrv.CPP:3691-3719,4187; C# Lobby.cs:5403-5408,
    // Broadcast.cs:903-912. No contract canonicalizer is used in this test.
    let root = fixtures();
    let mut input: serde_json::Value =
        serde_json::from_slice(&std::fs::read(root.join("process.json")).unwrap()).unwrap();
    input["world"] = root.join("world.json").to_str().unwrap().into();
    input["server"]["artPath"] = root.join("art").to_str().unwrap().into();
    input["server"]["broadcast"]["immutableSnapshot"] = false.into();
    input["server"]["broadcast"]["minUpdateHz"] = 0.into();
    let fixture = std::env::temp_dir().join(format!("rs-f07-wire-{}.json", std::process::id()));
    std::fs::write(&fixture, serde_json::to_vec(&input).unwrap()).unwrap();
    let child = Command::new(env!("CARGO_BIN_EXE_allegiance-server"))
        .arg("--process-fixture")
        .arg(&fixture)
        .stdin(Stdio::null())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .unwrap();
    let mut guard = Guard { child, fixture };
    let stdout = guard.child.stdout.take().unwrap();
    let (tx, rx) = mpsc::channel();
    thread::spawn(move || {
        for line in BufReader::new(stdout).lines() {
            if tx.send(line.unwrap()).is_err() {
                break;
            }
        }
    });
    let port: u16 = rx
        .recv_timeout(Duration::from_secs(5))
        .unwrap()
        .strip_prefix("port=")
        .unwrap()
        .parse()
        .unwrap();
    let mut socket = TcpStream::connect(("127.0.0.1", port)).unwrap();
    socket
        .set_read_timeout(Some(Duration::from_secs(3)))
        .unwrap();
    socket.set_nodelay(true).unwrap();
    let name = b"Raw Dispatch";
    socket.write_all(&[1]).unwrap();
    socket
        .write_all(&(name.len() as u32).to_le_bytes())
        .unwrap();
    socket.write_all(name).unwrap();
    // Independent native LOGONREQ layout (Messages.h:36-51).
    let mut request = vec![0; 1128 + name.len() + 1];
    let size = request.len() as u16;
    request[..2].copy_from_slice(&size.to_le_bytes());
    request[2..4].copy_from_slice(&1u16.to_le_bytes());
    request[4..6].copy_from_slice(&1128u16.to_le_bytes());
    request[6..8].copy_from_slice(&((name.len() + 1) as u16).to_le_bytes());
    request[20..22].copy_from_slice(&MSG_VER.to_le_bytes());
    request[28..32].copy_from_slice(&u32::MAX.to_le_bytes());
    request[32..36].copy_from_slice(&(-1i32).to_le_bytes());
    request[1128..1128 + name.len()].copy_from_slice(name);
    send(&mut socket, &request);
    let ship = loop {
        if let Some(ack) = receive(&mut socket)
            .iter()
            .find_map(|m| allegiance_server::wire::messages_001_035::LogonAck::decode(m).ok())
        {
            assert!(ack.f_validated);
            break ack.ship_id;
        }
    };
    send(&mut socket, &[6, 0, 39, 0, 0, 0]);
    let mut own = Vec::new();
    let pose_deadline = Instant::now() + Duration::from_secs(3);
    loop {
        assert!(Instant::now() < pose_deadline, "bounded first own pose");
        let messages = receive(&mut socket);
        for message in messages {
            let fmid = u16::from_le_bytes([message[2], message[3]]);
            if fmid == 90 && message[4..6] == ship.to_le_bytes() {
                own.push(90);
            }
            if fmid == 78 && message[6..8] == ship.to_le_bytes() {
                own.push(78);
            }
        }
        if own.contains(&78) {
            break;
        }
    }
    assert_eq!(
        own,
        [90, 90, 78],
        "raw TCP order includes both status producers"
    );
    // Dispatch.cs:665-683: nullable voice relays preserve an absent CB_ZTS
    // while stamping the authenticated sender, not the caller's forged ID.
    use allegiance_server::wire::messages_001_035::ChatMessage;
    let mut voice = vec![0; ChatMessage::FIXED_SIZE];
    ChatMessage {
        sid_sender: 12345,
        chat_target: 0,
        oid_recipient: -1,
        voice_over: 42,
        command_id: -1,
        b_object_model: false,
        oid_target: -1,
        ot_target: -1,
        message: None,
    }
    .encode(&mut voice)
    .unwrap();
    send(&mut socket, &voice);
    let voice_deadline = Instant::now() + Duration::from_secs(3);
    loop {
        assert!(Instant::now() < voice_deadline, "bounded voice relay");
        if let Some(message) = receive(&mut socket)
            .into_iter()
            .find(|m| m.get(2..4) == Some(&23u16.to_le_bytes()))
        {
            let relay = ChatMessage::decode(&message).unwrap();
            assert_eq!((relay.sid_sender, relay.voice_over), (ship, 42));
            assert!(relay.message.is_none());
            break;
        }
    }

    assert!(
        Command::new("kill")
            .args(["-TERM", &guard.child.id().to_string()])
            .status()
            .unwrap()
            .success()
    );
    let deadline = Instant::now() + Duration::from_secs(5);
    loop {
        if let Some(status) = guard.child.try_wait().unwrap() {
            assert!(status.success());
            break;
        }
        assert!(Instant::now() < deadline, "bounded clean signal drain");
        thread::sleep(Duration::from_millis(5));
    }
}
