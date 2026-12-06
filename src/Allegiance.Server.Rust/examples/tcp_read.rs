//! Test-only loopback timeline and unchanged-client endpoint; no game backend.
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/tcp_scenario.rs"]
mod scenario;
use allegiance_server::transport::tcp_read::*;
use std::io::{self, Write};
use std::time::{Duration, Instant};
fn main() {
    let args: Vec<String> = std::env::args().collect();
    if args[1] == "alloc-control" {
        io::stderr()
            .write_all(b"RS_H23_POPULATION_BEGIN\n")
            .unwrap();
        let mut bytes = Vec::with_capacity(4096);
        bytes.resize(4096, 1u8);
        std::hint::black_box(&bytes);
        io::stderr().write_all(b"RS_H23_POPULATION_END\n").unwrap();
        return;
    }
    if args[1] == "bench" {
        bench(args[2].parse().unwrap(), args[3].parse().unwrap());
        return;
    }
    if args[1] == "listen" {
        let mut host = Listener::bind("127.0.0.1:0".parse().unwrap(), Settings::default()).unwrap();
        println!("{}", host.local_addr().unwrap().port());
        io::stdout().flush().unwrap();
        let start = Instant::now();
        let mut received = false;
        while start.elapsed() < Duration::from_secs(10) && !received {
            host.accept_ready(|| start.elapsed().as_millis() as i64 + 100, |_| {})
                .unwrap();
            host.read_ready(
                || start.elapsed().as_millis() as i64 + 100,
                64,
                |e| match e {
                    Event::Joined { name, .. } => {
                        println!("greet {}", scenario::hex(name.as_bytes()))
                    }
                    Event::Packet { bytes, .. } => {
                        println!("packet {}", scenario::hex(bytes));
                        received = true;
                    }
                    _ => {}
                },
            );
            std::thread::sleep(Duration::from_millis(1));
        }
        assert!(received, "unchanged client did not send its packet");
        return;
    }
    let script = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    println!(
        "{}",
        serde_json::to_string_pretty(&scenario::run(&script)).unwrap()
    );
}
fn bench(count: usize, rounds: usize) {
    use std::net::TcpStream;
    let settings = Settings {
        max_per_ip: 1024,
        ..Settings::default()
    };
    let mut host = Listener::bind("127.0.0.1:0".parse().unwrap(), settings).unwrap();
    let addr = host.local_addr().unwrap();
    let mut clients = Vec::with_capacity(count);
    let mut latencies = Vec::with_capacity(count);
    let start = Instant::now();
    let clock = || 100 + start.elapsed().as_millis() as i64;
    let mut received = 0usize;
    let greet = [1, 1, 0, 0, 0, 65];
    let frame = [2, 4, 0, 0, 0, 255, 255, 255, 255];
    for i in 0..count {
        let stamp = Instant::now();
        let accepted_at = std::cell::Cell::new(stamp);
        let first_at = std::cell::Cell::new(stamp);
        let mut c = TcpStream::connect(addr).unwrap();
        c.set_nodelay(true).unwrap();
        c.write_all(&greet).unwrap();
        c.write_all(&frame).unwrap();
        clients.push(c);
        while received < i + 1 {
            host.accept_ready(
                || {
                    accepted_at.set(Instant::now());
                    clock()
                },
                |_| {},
            )
            .unwrap();
            host.read_ready(clock, 1024, |e| {
                if matches!(e, Event::Packet { .. }) {
                    received += 1;
                    first_at.set(Instant::now());
                }
            });
        }
        latencies.push(
            first_at
                .get()
                .duration_since(accepted_at.get())
                .as_secs_f64()
                * 1e6,
        );
    }
    for _ in 0..10 {
        for c in &mut clients {
            c.write_all(&frame).unwrap();
        }
        let target = received + count;
        while received < target {
            host.read_ready(clock, 1024, |e| {
                if matches!(e, Event::Packet { .. }) {
                    received += 1
                }
            });
        }
    }
    // Existing Linux/glibc preload meter brackets only the measured region;
    // markers are inherited from its original H23 name, with no Rust FFI.
    io::stderr()
        .write_all(b"RS_H23_POPULATION_BEGIN\n")
        .unwrap();
    let stamp = Instant::now();
    let target = received + rounds * count;
    for _ in 0..rounds {
        for c in &mut clients {
            c.write_all(&frame).unwrap();
        }
    }
    while received < target {
        host.read_ready(clock, 1024, |e| {
            if matches!(e, Event::Packet { .. }) {
                received += 1
            }
        });
    }
    let elapsed = stamp.elapsed();
    io::stderr().write_all(b"RS_H23_POPULATION_END\n").unwrap();
    let read_only = read_only(count, rounds);
    println!("{}",serde_json::to_string_pretty(&serde_json::json!({"connections":count,"rounds":rounds,"firstFrameUs":latencies,"nsPerFrame":elapsed.as_secs_f64()*1e9/(rounds*count) as f64,"readOnly":read_only})).unwrap());
}

fn read_only(count: usize, rounds: usize) -> serde_json::Value {
    use std::net::{TcpListener, TcpStream};
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let address = listener.local_addr().unwrap();
    let mut clients = Vec::with_capacity(count);
    let mut peers = Vec::with_capacity(count);
    let frame = [2, 4, 0, 0, 0, 255, 255, 255, 255];
    for _ in 0..count {
        let c = TcpStream::connect(address).unwrap();
        c.set_nodelay(true).unwrap();
        let (stream, _) = listener.accept().unwrap();
        stream.set_nonblocking(true).unwrap();
        let mut reader = Reader::new(Settings::default(), 100);
        let mut greet = &b"\x01\x01\0\0\0A"[..];
        assert_eq!(reader.read(&mut greet, || 100), ReadOutcome::Complete);
        reader.next_frame(100);
        clients.push(c);
        peers.push((stream, reader));
    }
    for _ in 0..10 {
        for (c, (stream, reader)) in clients.iter_mut().zip(&mut peers) {
            c.write_all(&frame).unwrap();
            while reader.read(stream, || 100) == ReadOutcome::Pending {
                std::thread::yield_now();
            }
            assert_eq!(reader.body(), &frame[5..]);
            reader.next_frame(100);
        }
    }
    for _ in 0..rounds {
        for c in &mut clients {
            c.write_all(&frame).unwrap();
        }
    }
    io::stderr()
        .write_all(b"RS_H23_POPULATION_BEGIN\n")
        .unwrap();
    let stamp = Instant::now();
    for _ in 0..rounds {
        for (stream, reader) in &mut peers {
            loop {
                match reader.read(stream, || 100) {
                    ReadOutcome::Complete => break,
                    ReadOutcome::Pending => std::thread::yield_now(),
                    ReadOutcome::Closed(c) => panic!("read benchmark closed: {c:?}"),
                }
            }
            std::hint::black_box(reader.body());
            reader.next_frame(100);
        }
    }
    let elapsed = stamp.elapsed();
    io::stderr().write_all(b"RS_H23_POPULATION_END\n").unwrap();
    serde_json::json!({"nsPerFrame":elapsed.as_secs_f64()*1e9/(count*rounds) as f64})
}
