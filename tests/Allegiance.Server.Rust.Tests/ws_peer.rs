//! RS-H31 integration proof: authored frame scripts replayed against
//! `net::ws_peer` over real loopback sockets. Expectations are the production
//! C# transport's observable outcomes (the goldens in `fixtures/ws-peer/` are
//! regenerated from Kestrel by `tools/rs-ws-oracle/check.py`).
use allegiance_server::net::ws_peer::{Peer, Reason, Settings, WriteOutcome};
use std::io::{Read, Write};
use std::net::{Shutdown, TcpListener, TcpStream};
use std::time::Duration;

const MASK: [u8; 4] = [0x12, 0x34, 0x56, 0x78];

/// One masked client frame (`RFC 6455 §5.3`); the same literal bytes the oracle
/// scripts carry.
fn frame(fin: bool, opcode: u8, payload: &[u8]) -> Vec<u8> {
    let mut out = vec![(if fin { 0x80 } else { 0 }) | opcode];
    match payload.len() {
        n if n < 126 => out.push(0x80 | n as u8),
        n if n <= u16::MAX as usize => {
            out.push(0x80 | 126);
            out.extend_from_slice(&(n as u16).to_be_bytes());
        }
        n => {
            out.push(0x80 | 127);
            out.extend_from_slice(&(n as u64).to_be_bytes());
        }
    }
    out.extend_from_slice(&MASK);
    for (index, byte) in payload.iter().enumerate() {
        out.push(byte ^ MASK[index & 3]);
    }
    out
}

fn pair(settings: Settings) -> (Peer, TcpStream) {
    let listener = TcpListener::bind(("127.0.0.1", 0)).expect("bind");
    let client = TcpStream::connect(listener.local_addr().expect("addr")).expect("connect");
    let (server, _) = listener.accept().expect("accept");
    client
        .set_read_timeout(Some(Duration::from_millis(200)))
        .ok();
    client.set_nodelay(true).ok();
    (Peer::new(server, settings, 0).expect("peer"), client)
}

fn pump(peer: &mut Peer, clock: &mut impl FnMut() -> i64, delivered: &mut Vec<Vec<u8>>) {
    for _ in 0..16 {
        if !peer.is_closed() {
            peer.read_ready(&mut *clock, |message| delivered.push(message.to_vec()));
            for _ in 0..8 {
                if peer.write_ready(clock()) != WriteOutcome::Sent {
                    break;
                }
            }
        }
        let now = clock();
        peer.monitor(now);
        peer.receive_timed_out(now);
    }
}

fn drain(client: &mut TcpStream) -> Vec<u8> {
    let mut all = Vec::new();
    let mut buffer = [0u8; 512];
    loop {
        match client.read(&mut buffer) {
            Ok(0) => break,
            Ok(count) => all.extend_from_slice(&buffer[..count]),
            Err(_) => break,
        }
    }
    all
}

#[test]
fn fragmented_message_with_interleaved_ping_is_assembled_and_answered() {
    let (mut peer, mut client) = pair(Settings::default());
    client.write_all(&frame(false, 0x2, b"hel")).unwrap();
    client.write_all(&frame(true, 0x9, b"k")).unwrap();
    client.write_all(&frame(true, 0x0, b"lo")).unwrap();
    let mut clock = || 1_000;
    let mut delivered = Vec::new();
    pump(&mut peer, &mut clock, &mut delivered);
    assert_eq!(delivered, vec![b"hello".to_vec()]);
    // The managed stack answers a ping immediately, outside the send queue.
    assert_eq!(drain(&mut client), vec![0x8A, 0x01, b'k']);
    assert_eq!(peer.total_written(), 0);
    assert_eq!(peer.messages(), 1);
}

#[test]
fn byte_split_messages_are_assembled_in_order() {
    let (mut peer, mut client) = pair(Settings::default());
    for byte in b"second" {
        client
            .write_all(&frame(true, 0x2, std::slice::from_ref(byte)))
            .unwrap();
    }
    let mut clock = || 2_000;
    let mut delivered = Vec::new();
    pump(&mut peer, &mut clock, &mut delivered);
    assert_eq!(
        delivered,
        vec![
            b"s".to_vec(),
            b"e".to_vec(),
            b"c".to_vec(),
            b"o".to_vec(),
            b"n".to_vec(),
            b"d".to_vec()
        ]
    );
}

#[test]
fn frame_violations_end_the_peer_exactly_as_the_oracle() {
    // App-level: a text message retires the peer with ProtocolError and no frame.
    let (mut peer, mut client) = pair(Settings::default());
    client.write_all(&frame(true, 0x1, b"hi")).unwrap();
    let mut clock = || 1_000;
    let mut delivered = Vec::new();
    pump(&mut peer, &mut clock, &mut delivered);
    assert!(delivered.is_empty());
    assert_eq!(peer.reason(), Reason::ProtocolError);
    assert_eq!(peer.cause(), None);
    assert!(drain(&mut client).is_empty());

    // Managed-stack violations: a 1002 close frame, then ReadErrorOrEof.
    let cases = [
        frame(true, 0x0, b"abc"), // continuation without a start
        {
            let mut rsv = frame(true, 0x2, b"x");
            rsv[0] |= 0x40;
            rsv
        },
        frame(true, 0x3, b""),  // reserved opcode
        frame(false, 0x9, b""), // fragmented control frame
    ];
    for bytes in cases {
        let (mut peer, mut client) = pair(Settings::default());
        client.write_all(&bytes).unwrap();
        let mut clock = || 1_000;
        let mut delivered = Vec::new();
        pump(&mut peer, &mut clock, &mut delivered);
        assert!(delivered.is_empty());
        assert_eq!(peer.reason(), Reason::ReadErrorOrEof);
        assert_eq!(peer.cause(), None);
        assert_eq!(drain(&mut client), vec![0x88, 0x02, 0x03, 0xEA]);
    }
}

#[test]
fn pre_logon_message_cap_boundary_is_exact() {
    let (mut peer, mut client) = pair(Settings::default());
    client
        .write_all(&frame(true, 0x2, &vec![b'a'; 16 * 1024]))
        .unwrap();
    let mut clock = || 1_000;
    let mut delivered = Vec::new();
    pump(&mut peer, &mut clock, &mut delivered);
    assert_eq!(delivered.len(), 1);
    assert_eq!(delivered[0].len(), 16 * 1024);
    assert!(!peer.is_closed());

    client
        .write_all(&frame(true, 0x2, &vec![b'b'; 16 * 1024 + 1]))
        .unwrap();
    pump(&mut peer, &mut clock, &mut delivered);
    assert_eq!(peer.reason(), Reason::ProtocolError);
}

#[test]
fn authenticated_cap_is_sixty_four_kibibytes() {
    let (mut peer, mut client) = pair(Settings::default());
    peer.mark_authenticated(0);
    client
        .write_all(&frame(true, 0x2, &vec![b'c'; 64 * 1024 + 1]))
        .unwrap();
    let mut clock = || 1_000;
    let mut delivered = Vec::new();
    pump(&mut peer, &mut clock, &mut delivered);
    assert!(delivered.is_empty());
    assert_eq!(peer.reason(), Reason::ProtocolError);
}

#[test]
fn fragment_and_message_deadlines_name_the_wait() {
    let settings = Settings {
        fragment_progress_timeout_ms: 100,
        ..Settings::default()
    };
    let (mut peer, mut client) = pair(settings);
    client.write_all(&frame(false, 0x2, b"abc")).unwrap();
    let mut clock = || 1_000;
    let mut delivered = Vec::new();
    pump(&mut peer, &mut clock, &mut delivered);
    assert_eq!(peer.next_deadline_ms(), Some(1_100));
    peer.receive_timed_out(1_100);
    assert_eq!(peer.reason(), Reason::ReadErrorOrEof);
    assert_eq!(peer.cause(), Some("fragment"));

    let settings = Settings {
        fragment_progress_timeout_ms: 10_000,
        message_timeout_ms: 200,
        ..Settings::default()
    };
    let (mut peer, mut client) = pair(settings);
    client.write_all(&frame(false, 0x2, b"start")).unwrap();
    let mut clock = || 1_000;
    pump(&mut peer, &mut clock, &mut delivered);
    assert_eq!(peer.next_deadline_ms(), Some(1_200));
    peer.receive_timed_out(1_200);
    assert_eq!(peer.cause(), Some("fragment"));
}

#[test]
fn keyed_replacement_differs_while_pending_and_in_flight() {
    // Pending: the keyed frame behind the blocked writer is replaced in place.
    let (mut peer, mut client) = pair(Settings::default());
    peer.send(b"head", 1);
    assert!(peer.hold(1));
    peer.send_coalescing(b"frame-one", 7, 2);
    peer.send_coalescing(b"frame-two", 7, 3);
    assert_eq!(peer.receipts().coalesced, [0, 0, 1, 0]);
    assert_eq!(peer.resume(4), WriteOutcome::Sent);
    while peer.write_ready(5) == WriteOutcome::Sent {}
    let bytes = drain(&mut client);
    assert_eq!(&bytes[..6], &[0x82, 0x04, b'h', b'e', b'a', b'd']);
    assert_eq!(bytes.len(), 6 + 11);
    assert_eq!(
        &bytes[6..],
        &[
            0x82, 0x09, b'f', b'r', b'a', b'm', b'e', b'-', b't', b'w', b'o'
        ]
    );

    // In flight: the taken frame left the keyed index, so both frames are sent.
    let (mut peer, mut client) = pair(Settings::default());
    peer.send_coalescing(b"frame-one", 7, 1);
    assert!(peer.hold(1));
    peer.send_coalescing(b"frame-two", 7, 2);
    assert_eq!(peer.receipts().coalesced, [0, 0, 0, 0]);
    peer.resume(3);
    while peer.write_ready(4) == WriteOutcome::Sent {}
    let bytes = drain(&mut client);
    assert_eq!(bytes.len(), 11 + 11);
}

#[test]
fn entry_cap_sheds_best_effort_then_retires_a_guaranteed_flood() {
    let settings = Settings {
        max_queued_entries: 2,
        ..Settings::default()
    };
    let (mut peer, _client) = pair(settings);
    peer.send(b"head", 1);
    assert!(peer.hold(1));
    peer.send_coalescing(b"best-one", 3, 2);
    peer.send_coalescing(b"best-two", 4, 3);
    let receipts = peer.receipts();
    assert_eq!(receipts.shed[2], 1);
    assert_eq!(receipts.dropped_frames, 1);
    assert_eq!(receipts.dropped_bytes, 10);
    assert_eq!(peer.storage().1, 2);

    let settings = Settings {
        max_queued_bytes: 64,
        ..Settings::default()
    };
    let (mut peer, _client) = pair(settings);
    peer.send(b"0123456789abcdef0123", 1);
    peer.send(b"0123456789abcdef0123", 2);
    peer.send(b"0123456789abcdef0123", 3);
    // Three 20-byte frames fit in the 64-byte cap; the fourth retires the peer.
    assert_eq!(peer.send(b"0123456789abcdef0123", 4), Reason::QueueHardCap);
    assert_eq!(peer.reason(), Reason::QueueHardCap);
}

#[test]
fn guaranteed_age_expiry_retires_the_peer() {
    let settings = Settings {
        max_guaranteed_age_ms: 100,
        ..Settings::default()
    };
    let (mut peer, _client) = pair(settings);
    peer.send(b"old-guaranteed", 1_000);
    assert!(peer.hold(1_000));
    peer.monitor(1_150);
    assert_eq!(peer.reason(), Reason::NoWriteProgress);
    assert_eq!(peer.disconnect(), Some(("NoWriteProgress", 1)));
}

#[test]
fn flush_then_close_and_peer_close_are_exact() {
    let (mut peer, mut client) = pair(Settings::default());
    peer.send(b"one", 1);
    peer.send(b"two", 2);
    while peer.write_ready(3) == WriteOutcome::Sent {}
    peer.close_after_flush(4);
    assert_eq!(peer.write_ready(4), WriteOutcome::FlushClosed);
    let bytes = drain(&mut client);
    assert_eq!(&bytes[..5], &[0x82, 0x03, b'o', b'n', b'e']);
    assert_eq!(&bytes[5..10], &[0x82, 0x03, b't', b'w', b'o']);
    assert_eq!(&bytes[10..], &[0x88, 0x02, 0x03, 0xE8]);
    peer.monitor(4 + 2_000);
    assert_eq!(peer.reason(), Reason::Shutdown);
    assert_eq!(peer.disconnect(), Some(("Shutdown", 1)));

    // A peer close frame retires the peer without a server close frame.
    let (mut peer, mut client) = pair(Settings::default());
    let close = frame(true, 0x8, b"\x03\xe8bye");
    client.write_all(&close).unwrap();
    let mut clock = || 1_000;
    let mut delivered = Vec::new();
    pump(&mut peer, &mut clock, &mut delivered);
    assert_eq!(peer.reason(), Reason::ReadErrorOrEof);
    assert_eq!(peer.close_frame().map(|c| c.code), Some(Some(1000)));
    assert!(drain(&mut client).is_empty());
}

#[test]
fn cancellation_discards_queued_work() {
    let (mut peer, client) = pair(Settings::default());
    peer.send(b"pending-answer", 1);
    peer.close(Reason::ReadErrorOrEof, None);
    assert_eq!(peer.storage(), (0, 0));
    assert_eq!(peer.reason(), Reason::ReadErrorOrEof);
    let _ = client.shutdown(Shutdown::Both);
}
