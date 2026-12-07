use allegiance_server::net::udp_frame::*;
use std::net::SocketAddrV6;
#[path = "support/udp_scenario.rs"]
mod udp_scenario;
use udp_scenario::*;

#[test]
fn independent_production_csharp_scripts_are_byte_exact() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/udp");
    let mut scripts: Vec<_> = std::fs::read_dir(&root)
        .unwrap()
        .map(|e| e.unwrap().path())
        .filter(|p| p.to_string_lossy().ends_with(".script.json"))
        .collect();
    scripts.sort();
    assert!(scripts.len() >= 69);
    for path in scripts {
        let script = serde_json::from_slice(&std::fs::read(&path).unwrap()).unwrap();
        let actual = allegiance_server::data::canonical::bytes(&scenario(&script));
        let golden = path.with_file_name(
            path.file_name()
                .unwrap()
                .to_str()
                .unwrap()
                .replace(".script.", ".golden."),
        );
        assert_eq!(
            actual,
            std::fs::read(golden).unwrap(),
            "{}",
            path.file_name().unwrap().to_string_lossy()
        );
    }
}
#[test]
fn varints_cover_full_unsigned_range_and_noncanonical_csharp_forms() {
    for value in [0, 1, 127, 128, 16383, 16384, u32::MAX as u64, u64::MAX] {
        let mut out = [0; 10];
        let mut n = 0;
        write_var(&mut out, &mut n, value);
        let mut offset = 0;
        assert_eq!(read_var(&out[..n], &mut offset), Some(value));
        assert_eq!(offset, n);
        for end in 0..n {
            assert_eq!(read_var(&out[..end], &mut 0), None);
        }
    }
    assert_eq!(read_var(&[0x80, 0], &mut 0), Some(0));
    assert_eq!(read_var(&[0xff; 10], &mut 0), None);
    assert_eq!(
        read_var(
            &[0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 1],
            &mut 0
        ),
        Some(u64::MAX)
    );
}
#[test]
fn client_receive_bound_and_greeting_rules_are_distinct_from_host() {
    let mut receiver = Receiver::new(ReceiveSettings::client());
    let full = vec![7; MAX_FRAME];
    let mut delivered = 0;
    // Reverse order reserves the highest arrived end, still within the client cap.
    for index in (0..MAX_FRAME.div_ceil(PAYLOAD)).rev() {
        let r = Record {
            flags: 1,
            key: 1,
            sequence: 1,
            size: MAX_FRAME,
            index,
        };
        let start = index * PAYLOAD;
        receiver
            .receive(
                r,
                &full[start..start + r.fragment_length().unwrap()],
                false,
                0,
                |bytes, _| {
                    assert_eq!(bytes, full);
                    delivered += 1;
                    Ok(())
                },
            )
            .unwrap();
    }
    assert_eq!(delivered, 1);
    assert_eq!(receiver.reserved_bytes(), 0);
    assert_eq!(
        receiver.receive(
            Record {
                flags: 3,
                key: 0,
                sequence: 0,
                size: 0,
                index: 0
            },
            &[],
            false,
            0,
            |_, _| Ok(())
        ),
        Err("UDP invalid greeting")
    );
    let mut host = Receiver::new(ReceiveSettings::host());
    assert_eq!(
        host.receive(
            Record {
                flags: 1,
                key: 1,
                sequence: 1,
                size: 65537,
                index: 0
            },
            &full[..PAYLOAD],
            true,
            0,
            |_, _| Ok(())
        ),
        Err("UDP invalid fragment")
    );
}
#[test]
fn assembly_and_key_caps_do_not_reuse_ordered_window_as_storage_limit() {
    let mut receiver = Receiver::new(ReceiveSettings::host());
    for seq in 1..=256 {
        receiver
            .receive(
                Record {
                    flags: 1,
                    key: 0,
                    sequence: seq,
                    size: 0,
                    index: 0,
                },
                &[],
                true,
                0,
                |_, _| panic!("gap"),
            )
            .unwrap();
    }
    assert_eq!(receiver.assemblies().count(), 256);
    assert_eq!(receiver.reserved_bytes(), 0);
    assert_eq!(
        receiver.receive(
            Record {
                flags: 1,
                key: 0,
                sequence: 257,
                size: 0,
                index: 0
            },
            &[],
            true,
            0,
            |_, _| Ok(())
        ),
        Err("UDP reassembly cap")
    );
    receiver.expire(5001);
    assert_eq!(receiver.assemblies().count(), 0);
    for key in 1..=256 {
        receiver
            .receive(
                Record {
                    flags: 0,
                    key,
                    sequence: 1,
                    size: 0,
                    index: 0,
                },
                &[],
                true,
                6000,
                |_, _| Ok(()),
            )
            .unwrap();
    }
    assert_eq!(
        receiver.receive(
            Record {
                flags: 0,
                key: 257,
                sequence: 1,
                size: 0,
                index: 0
            },
            &[],
            true,
            6000,
            |_, _| Ok(())
        ),
        Err("UDP receive key cap")
    );
}
#[test]
fn steady_pool_is_bounded_under_large_to_small_shape_churn() {
    let mut receiver = Receiver::new(ReceiveSettings::host());
    let full = vec![5; 65536];
    for sequence in 1..=256 {
        for index in 0..full.len().div_ceil(PAYLOAD) {
            let r = Record {
                flags: 1,
                key: 1,
                sequence,
                size: full.len(),
                index,
            };
            let start = index * PAYLOAD;
            receiver
                .receive(
                    r,
                    &full[start..start + r.fragment_length().unwrap()],
                    true,
                    0,
                    |_, _| Ok(()),
                )
                .unwrap();
        }
        // Keep many tiny arrivals declaring large frames live in other streams.
        let r = Record {
            flags: 1,
            key: sequence as i32 + 1,
            sequence: 1,
            size: 65536,
            index: 0,
        };
        let result = receiver.receive(r, &full[..PAYLOAD], true, 0, |_, _| Ok(()));
        if result.is_err() {
            break;
        }
        assert!(receiver.retained_payload_capacity() <= 5 * receiver.settings().byte_cap + 16384);
    }
}
#[test]
fn retired_tokens_and_stateless_challenge_admission_are_bounded() {
    let ep: SocketAddrV6 = "[::ffff:127.0.0.1]:41000".parse().unwrap();
    let mut clock = Clock {
        monotonic_ms: 10000,
        unix_seconds: 1700000000,
    };
    let settings = Settings {
        max_connections: 5000,
        max_pending: 5000,
        max_per_ip: 5000,
        ..Settings::default()
    };
    let mut entropy = |out: &mut [u8]| {
        out.fill(3);
        Ok(())
    };
    let mut host = Host::new(settings, clock, &mut entropy).unwrap();
    let mut challenge = [0; 64];
    for port in 1..=4096 {
        let mut endpoint = ep;
        endpoint.set_port(port);
        clock.monotonic_ms += 16;
        let mut hello = [0; 64];
        hello[..4].copy_from_slice(&MAGIC.to_le_bytes());
        hello[4] = 1;
        host.receive(&hello, endpoint, clock, true, &mut |event: Event<'_>| {
            if let Event::Datagram { bytes, .. } = event {
                challenge.copy_from_slice(bytes);
            }
            true
        });
        assert_eq!(challenge[4], 2);
        challenge[4] = 3;
        host.receive(&challenge, endpoint, clock, true, &mut |_: Event<'_>| true);
    }
    assert_eq!(host.peers().count(), 4096);
    clock.monotonic_ms += 3001;
    host.expire(clock, &mut |_: Event<'_>| true);
    assert_eq!(host.retired().len(), 4096);
    let mut endpoint = ep;
    endpoint.set_port(6000);
    clock.monotonic_ms += 16;
    let mut hello = [0; 64];
    hello[..4].copy_from_slice(&MAGIC.to_le_bytes());
    hello[4] = 1;
    host.receive(&hello, endpoint, clock, true, &mut |event: Event<'_>| {
        if let Event::Datagram { bytes, .. } = event {
            challenge.copy_from_slice(bytes);
        }
        true
    });
    challenge[4] = 3;
    host.receive(&challenge, endpoint, clock, true, &mut |_: Event<'_>| true);
    assert_eq!(host.peers().count(), 0);
    clock.monotonic_ms += 30001;
    host.expire(clock, &mut |_: Event<'_>| true);
    assert_eq!(host.retired().len(), 0);
    host.receive(&challenge, endpoint, clock, true, &mut |_: Event<'_>| true);
    assert_eq!(host.peers().count(), 1);
}
#[test]
fn mtu_and_record_limit_leave_nonfitting_fragment_unconsumed() {
    let mut out = [0; MTU];
    let token = [0; 16];
    assert!(PacketBuilder::new(&mut out, token, 1, &[0; 65], MTU).is_err());
    let mut builder = PacketBuilder::new(&mut out, token, 1, &[], MTU).unwrap();
    let r = Record {
        flags: 1,
        key: 0,
        sequence: 0,
        size: 0,
        index: 0,
    };
    for _ in 0..255 {
        assert!(builder.push(r, &[]).unwrap());
    }
    let bytes = builder.bytes().to_vec();
    assert!(!builder.push(r, &[]).unwrap());
    assert_eq!(builder.bytes(), bytes);
    assert_eq!(
        builder.push(Record { index: 1, ..r }, &[]),
        Err("UDP invalid fragment")
    );
}
#[test]
fn injected_entropy_failures_propagate_without_creating_security_tokens() {
    let mut fail = |_: &mut [u8]| Err(std::io::Error::other("entropy unavailable"));
    let c = Clock {
        monotonic_ms: 0,
        unix_seconds: 0,
    };
    assert!(Host::new(Settings::default(), c, &mut fail).is_err());
    assert!(ClientHandshake::new("[::1]:1".parse().unwrap(), b"Proof", &mut fail).is_err());
    let mut os = OsEntropy::open().unwrap();
    let mut bytes = [0; 32];
    os.fill(&mut bytes).unwrap();
    assert_ne!(bytes, [0; 32]);
}

#[test]
fn client_greeting_is_reserved_before_connected_and_deadline_is_inclusive() {
    let ep = "[::1]:41000".parse().unwrap();
    let mut entropy = |bytes: &mut [u8]| {
        bytes.fill(7);
        Ok(())
    };
    assert!(ClientHandshake::new(ep, &[0; 129], &mut entropy).is_err());
    let mut client = ClientHandshake::new(ep, b"Proof", &mut entropy).unwrap();
    assert_eq!(client.check_timeout(2999, 3000), Ok(()));
    assert_eq!(
        client.check_timeout(3000, 3000),
        Err("UDP address-validation handshake timed out")
    );
    let mut challenge = *client.pending().unwrap();
    challenge[4] = 2;
    challenge[32..48].fill(42);
    assert_eq!(
        client.receive(&challenge, ep),
        HandshakeProgress::ConfirmReady
    );
    assert_eq!(
        client.receive(&challenge, ep),
        HandshakeProgress::ConfirmReady
    );
    assert_eq!(client.pending().unwrap()[4], 3);
    challenge[4] = 4;
    assert_eq!(client.receive(&challenge, ep), HandshakeProgress::Accepted);
    assert_eq!(client.token(), Some([42; 16]));
    assert_eq!(client.next_ordered(), 1);
    assert_eq!(client.reserved_greeting(), Some(b"Proof".as_slice()));
    assert_eq!(client.check_timeout(9999, 3000), Ok(()));
    assert_eq!(client.take_reserved_greeting().unwrap(), b"Proof");
    assert!(client.reserved_greeting().is_none());
}
