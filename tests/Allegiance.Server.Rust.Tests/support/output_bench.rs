use allegiance_server::net::{mux::Mux, writer::*};
use serde_json::json;
use std::io::{Read, Write};
use std::net::{TcpListener, TcpStream};
use std::time::Instant;
pub fn control() {
    std::io::stderr()
        .write_all(b"RS_H23_POPULATION_BEGIN\n")
        .unwrap();
    std::hint::black_box(vec![1u8; 4096]);
    std::io::stderr()
        .write_all(b"RS_H23_POPULATION_END\n")
        .unwrap();
}
pub fn bench(args: &[String]) {
    let count: usize = args[2].parse().unwrap();
    let iterations: usize = args[3].parse().unwrap();
    let mode = if args[4] == "pool" {
        Mode::Pool
    } else {
        Mode::Legacy
    };
    let batch_writes = args[5] == "true";
    let pool = FramePool::default();
    let mut mux = Mux::default();
    mux.add_listener();
    let mut writers: Vec<_> = (0..count)
        .map(|_| {
            Writer::new(
                Settings {
                    mode,
                    batch_writes,
                    ..Settings::default()
                },
                pool.clone(),
                0,
            )
        })
        .collect();
    let ids: Vec<_> = writers
        .iter()
        .enumerate()
        .map(|(i, w)| {
            let id = mux.joined(0, i as u32 + 1).unwrap();
            mux.bind_sender(id, w.sender());
            id
        })
        .collect();
    let body = [17u8; 20];
    let mut calls = 0u64;
    let mut accepted = 0usize;
    let mut tick = |calls: &mut u64, accepted: &mut usize| {
        for _ in 0..8 {
            let frame = pool.data(&body);
            mux.fan_out(&ids, &frame, true, 0, 0);
        }
        for w in &mut writers {
            while w.drain(0, |segments| {
                let n = segments.iter().map(|s| s.len()).sum();
                *calls += 1;
                *accepted += n;
                Outcome::Sent(n)
            }) == Drain::Wrote
            {}
        }
    };
    for _ in 0..1000 {
        tick(&mut calls, &mut accepted);
    }
    calls = 0;
    accepted = 0;
    std::io::stderr()
        .write_all(b"RS_H23_POPULATION_BEGIN\n")
        .unwrap();
    let clock = Instant::now();
    for _ in 0..iterations {
        tick(&mut calls, &mut accepted);
    }
    let elapsed = clock.elapsed();
    std::io::stderr()
        .write_all(b"RS_H23_POPULATION_END\n")
        .unwrap();
    let mut row = json!({"connections":count,"iterations":iterations,"mode":if mode==Mode::Pool {"pool"}else{"legacy"},"batch":batch_writes,"nsPerFrame":elapsed.as_nanos() as f64/(count*iterations*8) as f64,"sinkCalls":calls,"callsPerEightFrameBatch":calls as f64/(count*iterations) as f64,"writtenBytes":accepted});
    let mut socket_calls = 0;
    let mut socket_frames = 0;
    for w in writers {
        let listener = TcpListener::bind(("127.0.0.1", 0)).unwrap();
        let mut client = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
        let (socket, _) = listener.accept().unwrap();
        let mut tcp = w.into_tcp(socket).unwrap();
        let sender = tcp.sender();
        for _ in 0..8 {
            sender.enqueue_data(&body, true, 0, 0);
        }
        loop {
            let prior = sender.snapshot(0).written_bytes;
            let result = tcp.write(0);
            let n = sender.snapshot(0).written_bytes - prior;
            if result == Drain::Idle {
                break;
            }
            assert_eq!(result, Drain::Wrote);
            socket_calls += 1;
            let mut received = vec![0; n as usize];
            client.read_exact(&mut received).unwrap();
            assert_eq!(n % 25, 0);
            socket_frames += n / 25;
        }
    }
    row["realSocketCalls"] = json!(socket_calls);
    row["realSocketFrames"] = json!(socket_frames);
    row["realCallsPerEightFrameBatch"] = json!(socket_calls as f64 / count as f64);
    println!("{}", serde_json::to_string_pretty(&row).unwrap());
}
