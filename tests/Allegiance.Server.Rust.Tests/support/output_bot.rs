use allegiance_server::net::writer::*;
use std::io::{Read, Write};
use std::net::TcpListener;
use std::time::Instant;
pub fn listen(args: &[String]) {
    let mode = if args[2] == "pool" {
        Mode::Pool
    } else {
        Mode::Legacy
    };
    let batch_writes = args[3] == "true";
    let packets: serde_json::Value =
        serde_json::from_slice(&std::fs::read(&args[4]).unwrap()).unwrap();
    let listener = TcpListener::bind(("127.0.0.1", 0)).unwrap();
    println!("{}", listener.local_addr().unwrap().port());
    std::io::stdout().flush().unwrap();
    let (mut socket, _) = listener.accept().unwrap();
    let mut header = [0; 5];
    socket.read_exact(&mut header).unwrap();
    assert_eq!(header[0], 1);
    let mut name = vec![0; u32::from_le_bytes(header[1..].try_into().unwrap()) as usize];
    socket.read_exact(&mut name).unwrap();
    let writer = Writer::new(
        Settings {
            mode,
            batch_writes,
            ..Settings::default()
        },
        FramePool::default(),
        0,
    );
    let sender = writer.sender();
    for packet in packets.as_array().unwrap() {
        sender.enqueue_data(
            &super::scenario::unhex(packet.as_str().unwrap()),
            true,
            0,
            0,
        );
    }
    let mut writer = writer.into_tcp(socket).unwrap();
    let clock = Instant::now();
    while sender.snapshot(0).outstanding_bytes > 0 {
        assert!(clock.elapsed().as_secs() < 10);
        writer.write(clock.elapsed().as_millis() as i64);
    }
    println!("written={}", sender.snapshot(0).written_bytes);
    std::io::stdout().flush().unwrap();
    let mut line = String::new();
    std::io::stdin().read_line(&mut line).unwrap();
    sender.close(Reason::Shutdown);
}
