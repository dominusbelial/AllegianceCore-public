//! H26 proof endpoint only. The production executable still refuses backend boot.
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/ingress_scenario.rs"]
mod scenario;
use allegiance_server::net::ingress::{Ingress, Settings};
use allegiance_server::transport::tcp_read::{self, Event, Listener};
use serde_json::{Value, json};
use std::io::{self, Write};
use std::time::{Duration, Instant};
fn main() {
    let args: Vec<String> = std::env::args().collect();
    if args[1] == "bench" {
        bench(
            args[2].parse().unwrap(),
            args[3].parse().unwrap(),
            args[4].parse().unwrap(),
        );
        return;
    }
    if args[1] == "alloc-control" {
        io::stderr()
            .write_all(b"RS_H23_POPULATION_BEGIN\n")
            .unwrap();
        let bytes = vec![1u8; 4096];
        std::hint::black_box(&bytes);
        io::stderr().write_all(b"RS_H23_POPULATION_END\n").unwrap();
        return;
    }
    if args[1] == "listen" {
        listen(args[2].parse().unwrap());
        return;
    }
    let script: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    println!(
        "{}",
        serde_json::to_string_pretty(&scenario::run(&script)).unwrap()
    );
}
fn listen(predecode: bool) {
    let mut host = Listener::bind(
        "127.0.0.1:0".parse().unwrap(),
        tcp_read::Settings::default(),
    )
    .unwrap();
    let mut queue = Ingress::new(Settings {
        predecode,
        ..Settings::default()
    });
    let mut ctx = scenario::Context::new(
        &queue,
        Settings {
            predecode,
            ..Settings::default()
        },
    );
    let producer = queue.producer();
    println!("{}", host.local_addr().unwrap().port());
    io::stdout().flush().unwrap();
    let start = Instant::now();
    let clock = || start.elapsed().as_millis() as i64 + 100;
    let mut received = false;
    while start.elapsed() < Duration::from_secs(10) && !received {
        host.accept_ready(clock, |_| {}).unwrap();
        host.read_ready(clock, 64, |event| match event {
            Event::Joined { id, name, .. } => {
                producer.joined(id, name.to_owned());
                ctx.peers.insert(id);
            }
            Event::Packet { id, bytes, .. } => {
                producer
                    .receive_borrowed(id, bytes, scenario::decode)
                    .unwrap();
                received = true;
            }
            Event::Closed { id: Some(id), .. } => producer.left(id),
            _ => {}
        });
        std::thread::sleep(Duration::from_millis(1));
    }
    assert!(received, "unchanged Bot LOGONREQ not received");
    let row = ctx.drain(&mut queue, &json!({"op":"drain"}));
    println!("{}", serde_json::to_string_pretty(&json!([row])).unwrap());
}

fn bench(peers: u32, iterations: usize, predecode: bool) {
    use allegiance_server::net::ingress::Limits;
    use allegiance_server::wire::{frame::Frame, messages::Ping};
    let mut queue = Ingress::new(Settings {
        predecode,
        ..Settings::default()
    });
    let producer = queue.producer();
    for peer in 1..=peers {
        producer.joined(peer, "p".into());
    }
    queue.drain(Limits::default(), |_, _| Ok::<_, ()>(()));
    let body = scenario::unhex("10002300010000000000000000000000589bc3df");
    let mut tick = || {
        for peer in 1..=peers {
            producer
                .receive_borrowed(peer, &body, |bytes| {
                    Frame::unpack(bytes).map(|frame| {
                        for message in frame.messages() {
                            std::hint::black_box(Ping::decode(message).unwrap());
                        }
                        frame.len()
                    })
                })
                .unwrap();
        }
        queue.drain(Limits::default(), |_, event| {
            std::hint::black_box(event);
            Ok::<_, ()>(())
        });
    };
    for _ in 0..1000 {
        tick();
    }
    io::stderr()
        .write_all(b"RS_H23_POPULATION_BEGIN\n")
        .unwrap();
    let stamp = Instant::now();
    for _ in 0..iterations {
        tick();
    }
    let elapsed = stamp.elapsed();
    io::stderr().write_all(b"RS_H23_POPULATION_END\n").unwrap();
    println!(
        "{}",
        serde_json::to_string_pretty(
            &json!({"peers":peers,"iterations":iterations,"predecode":predecode,
        "nsPerEvent":elapsed.as_secs_f64()*1e9/(peers as usize*iterations) as f64,
        "scope":"borrowed admission+optional predecode+drain; warmed; no handlers/journal/IO"})
        )
        .unwrap()
    );
}
