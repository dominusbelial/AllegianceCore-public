use allegiance_server::net::{
    udp_frame::*,
    udp_schedule::{self as schedule, Event, Peer, Settings as SendSettings, traversal::*},
};
use std::{fs, path::PathBuf};
#[path = "support/udp_schedule_scenario.rs"]
mod scenario;
fn fixtures() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/udp-schedule")
}
#[test]
fn independent_csharp_step_dumps_match_every_saved_canonical_digest() {
    let mut scripts: Vec<_> = fs::read_dir(fixtures())
        .unwrap()
        .map(|e| e.unwrap().path())
        .filter(|p| p.to_string_lossy().ends_with(".script.json"))
        .collect();
    scripts.sort();
    assert!(scripts.len() >= 47);
    for script in scripts {
        let input = fs::read(&script).unwrap();
        let actual = scenario::bytes(&serde_json::from_slice(&input).unwrap());
        let digest = fs::read_to_string(
            script.with_file_name(
                script
                    .file_name()
                    .unwrap()
                    .to_str()
                    .unwrap()
                    .replace(".script.json", ".golden.sha256"),
            ),
        )
        .unwrap();
        assert_eq!(
            allegiance_server::data::canonical::sha256(&actual),
            digest.trim(),
            "{}",
            script.display()
        );
    }
}
#[test]
fn refused_or_partial_data_is_never_acknowledged() {
    let mut p = Peer::new(1, [0; 16], true, 10000, SendSettings::default());
    let mut events = Vec::new();
    let mut d = [0; MTU];
    let mut builder = PacketBuilder::new(&mut d, [0; 16], 42, &[], MTU).unwrap();
    builder
        .push(
            Record {
                flags: 1,
                key: 0,
                sequence: 0,
                size: 1,
                index: 0,
            },
            &[3],
        )
        .unwrap();
    let mut bytes = builder.bytes().to_vec();
    bytes.push(7);
    p.receive(&bytes, 10010, &mut |event: Event<'_>| {
        if let Event::Datagram(d) = event {
            events.push(d.to_vec());
        }
        true
    });
    assert!(!p.active);
    assert_eq!(events.len(), 1);
    assert_eq!(events[0][4], 9);
    assert_eq!(events[0][5], 0);
}
#[test]
fn key_zero_is_reliable_even_when_not_guaranteed_and_retry_is_bounded() {
    let mut p = Peer::new(1, [0; 16], true, 10000, SendSettings::default());
    let mut packets = Vec::new();
    let mut sink = |event: Event<'_>| {
        if let Event::Datagram(d) = event {
            packets.push(d.to_vec());
        }
        true
    };
    p.enqueue(b"payload", false, 0, false, 10000, &mut sink)
        .unwrap();
    p.tick(10000, &mut sink);
    p.tick(10299, &mut sink);
    assert_eq!(p.stats.retransmits, 0);
    p.tick(10300, &mut sink);
    assert_eq!(p.stats.retransmits, 1);
    for now in [10900, 12100, 14500, 17500, 20500] {
        p.tick(now, &mut sink);
        assert!(p.rto <= 3000.0);
        assert!(p.cwnd >= 2400.0);
    }
    assert_eq!(packets[0], packets[1]);
    p.ack(1, 20501);
    assert_eq!(p.in_flight, 0);
    assert_eq!(p.buffered, 0);
}
#[test]
fn stream_key_limit_and_reliable_queue_cap_use_exact_reasons() {
    for (key_limit, cap, expected) in [
        (true, usize::MAX, "too many UDP stream keys"),
        (false, 1, "UDP reliable queue hard cap"),
    ] {
        let mut p = Peer::new(
            1,
            [0; 16],
            true,
            10000,
            SendSettings {
                max_buffered_bytes: cap,
                ..SendSettings::default()
            },
        );
        let mut reason = None;
        let mut sink = |e: Event<'_>| {
            if let Event::Dropped { reason: r, .. } = e {
                reason = Some(r);
            }
            true
        };
        if key_limit {
            for key in 1..=257 {
                p.enqueue(&[], true, key, false, 10000, &mut sink).unwrap();
            }
        } else {
            p.enqueue(&[1, 2], true, 0, false, 10000, &mut sink)
                .unwrap();
        }
        assert_eq!(reason, Some(expected));
        assert!(!p.active);
    }
}
#[test]
fn nat_policy_reasons_and_family_boundaries() {
    assert_eq!(
        configuration(false, 0, 0).unwrap_err(),
        "This lobby has playerHostedGames disabled. Ask its administrator to enable player hosting."
    );
    assert_eq!(
        configuration(true, 3478, 3478).unwrap_err(),
        "Lobby UDP discovery is unavailable"
    );
    assert_eq!(configuration(true, 1, 65535), Ok(()));
    assert_eq!(endpoint("203.0.113.1", 0), Err(INVALID_ENDPOINT));
    assert_eq!(
        stable(
            Observation {
                endpoint: "203.0.113.1:1".parse().unwrap(),
                receipt: None
            },
            Observation {
                endpoint: "203.0.113.1:1".parse().unwrap(),
                receipt: None
            }
        ),
        Err("Lobby did not provide a UDP observation receipt")
    );
    assert_eq!(
        check_family(
            "203.0.113.1:1".parse().unwrap(),
            "[2001:db8::1]:1".parse().unwrap()
        ),
        Err(ADVICE)
    );
    assert_eq!(
        check_family(
            "[2001:db8::1]:1".parse().unwrap(),
            "[fe80::1]:1".parse().unwrap()
        ),
        Err(ADVICE)
    );
    assert_eq!(
        guid_bytes("00112233445566778899aabbccddeeff").unwrap(),
        [
            0x33, 0x22, 0x11, 0, 0x55, 0x44, 0x77, 0x66, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee,
            0xff
        ]
    );
}
#[test]
fn fallback_does_not_switch_established_or_internet_sessions() {
    use schedule::fallback::*;
    for failure in [Failure::Timeout, Failure::Io, Failure::Socket] {
        assert_eq!(failed_udp(failure, false, false, false), Decision::Tcp);
        assert_eq!(failed_udp(failure, true, false, false), Decision::Propagate);
        assert_eq!(failed_udp(failure, false, false, true), Decision::Propagate);
        assert_eq!(
            failed_udp(failure, false, true, false),
            Decision::SessionLost
        );
    }
    let mut dual = Dual::default();
    let a = dual.joined(false, u32::MAX).unwrap();
    let b = dual.joined(true, u32::MAX).unwrap();
    assert_ne!(a, b);
    assert_eq!(dual.route(a).unwrap().inner, u32::MAX);
    assert_eq!(dual.route(b).unwrap().listener, dual.udp);
}

#[test]
fn h28_admission_registry_tracks_scheduler_publication_and_retirement() {
    let clock = Clock {
        monotonic_ms: 10000,
        unix_seconds: 1700000000,
    };
    let ep = "[::ffff:127.0.0.1]:41000".parse().unwrap();
    let mut host = Host::new(Settings::default(), clock, &mut |d: &mut [u8]| {
        d.fill(7);
        Ok(())
    })
    .unwrap();
    let mut hello = [0; 64];
    hello[..4].copy_from_slice(&MAGIC.to_le_bytes());
    hello[4] = 1;
    let mut challenge = [0; 64];
    host.receive(
        &hello,
        ep,
        clock,
        true,
        &mut |e: allegiance_server::net::udp_frame::Event<'_>| {
            if let allegiance_server::net::udp_frame::Event::Datagram { bytes, .. } = e {
                challenge.copy_from_slice(bytes);
            }
            true
        },
    );
    challenge[4] = 3;
    host.receive(
        &challenge,
        ep,
        clock,
        true,
        &mut |_: allegiance_server::net::udp_frame::Event<'_>| true,
    );
    assert!(!host.peer(ep).unwrap().published);
    let token = host.peer(ep).unwrap().token;
    assert!(host.synchronize_scheduled_peer(ep, true, true, 14000, clock));
    host.expire(
        Clock {
            monotonic_ms: 14000,
            ..clock
        },
        &mut |_: allegiance_server::net::udp_frame::Event<'_>| true,
    );
    assert!(host.peer(ep).unwrap().published);
    let mut events = 0;
    let retired = Clock {
        monotonic_ms: 14001,
        ..clock
    };
    assert!(host.synchronize_scheduled_peer(ep, false, true, 14000, retired));
    host.expire(
        retired,
        &mut |_: allegiance_server::net::udp_frame::Event<'_>| {
            events += 1;
            true
        },
    );
    assert_eq!(events, 0);
    assert!(host.peer(ep).is_none());
    assert_eq!(host.retired().get(&token), Some(&44001));
}

#[test]
fn client_service_preserves_large_receive_limits_and_inclusive_join_timeout() {
    let ep = "[::ffff:127.0.0.1]:41000".parse().unwrap();
    let mut client = schedule::client::Client::new(
        ep,
        b"Proof",
        &mut |d: &mut [u8]| {
            d.fill(0);
            Ok(())
        },
        SendSettings::default(),
    )
    .unwrap();
    let mut challenge = [0; 64];
    challenge[..4].copy_from_slice(&MAGIC.to_le_bytes());
    challenge[4] = 2;
    client.receive(&challenge, ep, 10000, &mut |_: Event<'_>| true);
    challenge[4] = 4;
    client.receive(&challenge, ep, 10000, &mut |_: Event<'_>| true);
    let p = client.peer.as_ref().unwrap();
    assert_eq!(p.settings.receive.frame_cap, 16 * 1024 * 1024);
    assert_eq!(p.settings.receive.byte_cap, 32 * 1024 * 1024);
    assert_eq!(p.next_ordered, 1);
    assert!(p.frames[p.ordered[0]].as_ref().unwrap().greet);
    assert_eq!(client.check_join_timeout(3000), Ok(()));
    let pending = schedule::client::Client::new(
        ep,
        b"Proof",
        &mut |d: &mut [u8]| {
            d.fill(0);
            Ok(())
        },
        SendSettings::default(),
    )
    .unwrap();
    assert_eq!(pending.check_join_timeout(2999), Ok(()));
    assert_eq!(
        pending.check_join_timeout(3000),
        Err("UDP address-validation handshake timed out")
    );
}
