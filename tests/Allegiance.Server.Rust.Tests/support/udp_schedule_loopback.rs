//! Proof-only socket pump, using H28 handshake admission then the H29 scheduler.
use allegiance_server::{
    data::canonical,
    net::{udp_frame as frame, udp_schedule as schedule},
};
use serde_json::json;
use std::{
    io::{Read, Write},
    net::{SocketAddrV4, TcpListener, UdpSocket},
    time::{Duration, Instant},
};
fn ipv4(ep: std::net::SocketAddrV6) -> SocketAddrV4 {
    SocketAddrV4::new(ep.ip().to_ipv4_mapped().unwrap(), ep.port())
}
pub fn listen() {
    let socket = UdpSocket::bind("127.0.0.1:0").unwrap();
    socket.set_nonblocking(true).unwrap();
    println!("{}", socket.local_addr().unwrap().port());
    std::io::stdout().flush().unwrap();
    let started = Instant::now();
    let mut host = frame::Host::new(
        frame::Settings::default(),
        frame::Clock {
            monotonic_ms: 10000,
            unix_seconds: 1700000000,
        },
        &mut |d: &mut [u8]| {
            for (i, b) in d.iter_mut().enumerate() {
                *b = i as u8;
            }
            Ok(())
        },
    )
    .unwrap();
    let mut peer: Option<schedule::Peer> = None;
    let mut endpoint = None;
    let mut received = Vec::new();
    let mut sent_app = false;
    let mut joined = false;
    let mut done_at = None;
    let mut trace = Vec::new();
    let mut buffer = [0; frame::MTU + 1];
    loop {
        assert!(
            started.elapsed() < Duration::from_secs(18),
            "lossy loopback timeout: received={} flight={:?}",
            received.len(),
            peer.as_ref().map(|p| p.flight.len())
        );
        let now = 10000 + started.elapsed().as_millis() as i64;
        let clock = frame::Clock {
            monotonic_ms: now,
            unix_seconds: 1700000000,
        };
        while let Ok((n, ep)) = socket.recv_from(&mut buffer) {
            let d = &buffer[..n];
            let ep = frame::normalize(ep);
            endpoint = Some(ep);
            if n >= 8 && d[4] <= 4 {
                host.receive(d, ep, clock, true, &mut |event: frame::Event<'_>| {
                    if let frame::Event::Datagram { endpoint, bytes } = event {
                        socket.send_to(bytes, ipv4(endpoint)).unwrap();
                    }
                    true
                });
                if peer.is_none()
                    && let Some(admitted) = host.peer(ep)
                {
                    peer = Some(schedule::Peer::new(
                        admitted.id,
                        admitted.token,
                        false,
                        now,
                        schedule::Settings::default(),
                    ));
                }
            } else if let Some(p) = peer.as_mut() {
                trace.push(json!({"direction":"in","kind":d[4],"packet":if n>=32{u64::from_le_bytes(d[24..32].try_into().unwrap())}else{0},"ackCount":if n>=32{d[5]}else{0}}));
                p.receive(d, now, &mut |event: schedule::Event<'_>| {
                    match event {
                        schedule::Event::Datagram(bytes) => {
                            socket.send_to(bytes, ipv4(ep)).unwrap();
                        }
                        schedule::Event::Joined(name) => {
                            assert_eq!(name, b"Proof");
                            joined = true;
                        }
                        schedule::Event::Delivered(bytes) => {
                            received.push(canonical::sha256(bytes))
                        }
                        schedule::Event::Dropped { reason, .. } => {
                            panic!("loopback dropped: {reason}")
                        }
                    }
                    true
                });
            }
        }
        if let (Some(p), Some(ep)) = (peer.as_mut(), endpoint) {
            let mut sink = |event: schedule::Event<'_>| {
                match event {
                    schedule::Event::Datagram(bytes) => {
                        trace.push(json!({"direction":"out","kind":bytes[4],"packet":u64::from_le_bytes(bytes[24..32].try_into().unwrap()),"ackCount":bytes[5]}));
                        socket.send_to(bytes, ipv4(ep)).unwrap();
                    }
                    schedule::Event::Dropped { reason, .. } => panic!("loopback dropped: {reason}"),
                    _ => {}
                }
                true
            };
            if joined && !sent_app {
                let large: Vec<_> = (0..2500).map(|i| (i * 17 + 9) as u8).collect();
                for data in [large.as_slice(), b"server-one", b"server-two"] {
                    p.enqueue(data, true, 0, false, now, &mut sink).unwrap();
                }
                sent_app = true;
            }
            p.tick(now, &mut sink);
            assert!(host.synchronize_scheduled_peer(
                ep,
                p.active,
                p.published,
                p.last_receive,
                clock
            ));
            if received.len() == 3 && p.flight.is_empty() && p.pending_acks.is_empty() {
                if done_at.is_none() {
                    done_at = Some(now);
                }
                if now - done_at.unwrap() >= 250 {
                    break;
                }
            }
        }
        std::thread::sleep(Duration::from_millis(1));
    }
    let p = peer.unwrap();
    let expected: Vec<_> = [
        (0..2500).map(|i| (i * 17 + 3) as u8).collect::<Vec<_>>(),
        b"client-one".to_vec(),
        b"client-two".to_vec(),
    ]
    .iter()
    .map(|d| canonical::sha256(d))
    .collect();
    assert_eq!(received, expected);
    assert!(p.stats.retransmits > 0);
    println!(
        "{}",
        json!({"received":received,"retransmits":p.stats.retransmits,"inFlight":p.in_flight,"pendingAcks":p.pending_acks.len(),"trace":trace})
    );
}
pub fn fallback_listen() {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    println!("{}", listener.local_addr().unwrap().port());
    std::io::stdout().flush().unwrap();
    let (mut socket, _) = listener.accept().unwrap();
    socket
        .set_read_timeout(Some(Duration::from_secs(8)))
        .unwrap();
    let mut h = [0; 5];
    socket.read_exact(&mut h).unwrap();
    assert_eq!(h[0], 1);
    let mut name = vec![0; u32::from_le_bytes(h[1..].try_into().unwrap()) as usize];
    socket.read_exact(&mut name).unwrap();
    assert_eq!(name, b"Proof");
    socket.read_exact(&mut h).unwrap();
    assert_eq!(h[0], 2);
    let mut body = vec![0; u32::from_le_bytes(h[1..].try_into().unwrap()) as usize];
    socket.read_exact(&mut body).unwrap();
    assert_eq!(body, b"fallback-client");
    let mut reply = vec![2, 15, 0, 0, 0];
    reply.extend_from_slice(b"fallback-server");
    socket.write_all(&reply).unwrap();
    println!(
        "{}",
        json!({"greeting":"Proof","received":"fallback-client","sent":"fallback-server","transport":"tcp"})
    );
    std::io::stdout().flush().unwrap();
    let mut done = String::new();
    std::io::stdin().read_line(&mut done).unwrap();
}
