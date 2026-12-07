use super::udp_scenario::{hex, unhex};
use allegiance_server::net::udp_frame::*;
use serde_json::{Value, json};
use std::io::Write;
use std::net::UdpSocket;
use std::time::{Duration, Instant};

/// Proof-only readiness pump. H29 owns actual worker and ACK/retry scheduling.
pub fn listen() {
    let socket = UdpSocket::bind("127.0.0.1:0").unwrap();
    socket
        .set_read_timeout(Some(Duration::from_millis(100)))
        .unwrap();
    println!("{}", socket.local_addr().unwrap().port());
    std::io::stdout().flush().unwrap();
    let clock = Clock {
        monotonic_ms: 10000,
        unix_seconds: 1700000000,
    };
    let mut entropy = |bytes: &mut [u8]| {
        for (i, b) in bytes.iter_mut().enumerate() {
            *b = i as u8;
        }
        Ok(())
    };
    let mut host = Host::new(Settings::default(), clock, &mut entropy).unwrap();
    let mut received: Vec<String> = Vec::new();
    let mut emitted: Vec<Value> = Vec::new();
    let mut inbound: Vec<Value> = Vec::new();
    let mut handshake = Vec::new();
    let mut nonce = String::new();
    let mut peer_ep = None;
    let mut buffer = [0; MTU + 1];
    let started = Instant::now();
    while started.elapsed() < Duration::from_secs(8) {
        let (len, ep) = match socket.recv_from(&mut buffer) {
            Ok(v) => v,
            Err(e)
                if matches!(
                    e.kind(),
                    std::io::ErrorKind::WouldBlock | std::io::ErrorKind::TimedOut
                ) =>
            {
                continue;
            }
            Err(e) => panic!("{e}"),
        };
        let ep = normalize(ep);
        let d = &buffer[..len];
        peer_ep = Some(ep);
        if len >= 64 && matches!(d[4], 1 | 3) {
            handshake.push(d[4]);
            if d[4] == 1 {
                nonce = hex(&d[8..24]);
            }
        }
        if len >= 32 && d[4] == 5 {
            inbound.push(json!({"records":d[6],"bytes":hex(d)}));
        }
        host.receive(d, ep, clock, true, &mut |event: Event<'_>| {
            match event {
                Event::Datagram { endpoint, bytes } => {
                    socket
                        .send_to(
                            bytes,
                            std::net::SocketAddrV4::new(
                                endpoint.ip().to_ipv4_mapped().unwrap(),
                                endpoint.port(),
                            ),
                        )
                        .unwrap();
                    emitted.push(json!({"kind":bytes[4],"bytes":hex(bytes)}));
                }
                Event::Joined { name, .. } => assert_eq!(name, b"Proof"),
                Event::Delivered { bytes, .. } => received.push(hex(bytes)),
                Event::Dropped { reason, .. } => panic!("loopback refused: {reason}"),
                _ => {}
            }
            true
        });
        if received.len() == 2 {
            let token = host.peer(ep).unwrap().token;
            let mut out = [0; MTU];
            let mut builder = PacketBuilder::new(&mut out, token, 1, &[], MTU).unwrap();
            for (seq, data) in [b"server-one".as_slice(), b"server-two".as_slice()]
                .iter()
                .enumerate()
            {
                assert!(
                    builder
                        .push(
                            Record {
                                flags: 1,
                                key: 0,
                                sequence: seq as u64,
                                size: data.len(),
                                index: 0
                            },
                            data
                        )
                        .unwrap()
                );
            }
            socket
                .send_to(
                    builder.bytes(),
                    std::net::SocketAddrV4::new(ep.ip().to_ipv4_mapped().unwrap(), ep.port()),
                )
                .unwrap();
            emitted.push(json!({"kind":5,"bytes":hex(builder.bytes())}));
            break;
        }
    }
    assert_eq!(received, [hex(b"client-one"), hex(b"client-two")]);
    let ep = peer_ep.unwrap();
    let token = host.peer(ep).unwrap().token;
    let summary = json!({"endpoint":ep.to_string(),"nonce":nonce,"token":hex(&token),"bucket":170000000,"handshake":handshake,"inbound":inbound,"emitted":emitted,"received":received});
    // Keep proof output UTF-8 intact, including future non-ASCII peer fixtures.
    println!("{}", serde_json::to_string(&summary).unwrap());
    // Exercise the hex utility used by the paired Python observer as well.
    assert_eq!(unhex(&hex(&token)), token);
}
