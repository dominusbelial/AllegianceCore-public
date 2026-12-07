use allegiance_server::{
    data::canonical,
    net::{
        udp_frame::{HEADER, MAGIC, write_var},
        udp_schedule::*,
    },
};
use serde_json::json;
use std::{io::Write, time::Instant};
pub fn run(peer_count: usize, count: usize) {
    let token = std::array::from_fn(|i| i as u8);
    let mut peers: Vec<_> = (0..peer_count)
        .map(|i| Peer::new(i as u32 + 1, token, true, 10000, Settings::default()))
        .collect();
    let mut packet = [0u8; 64];
    packet[..4].copy_from_slice(&MAGIC.to_le_bytes());
    packet[4] = 6;
    packet[5] = 1;
    packet[8..24].copy_from_slice(&token);
    let mut last_wire = Vec::with_capacity(1200);
    let mut due_sum = 0i64;
    let mut operation = |iteration: usize| {
        let p = &mut peers[iteration % peer_count];
        let now = 10000 + (iteration / peer_count) as i64 * 40;
        let mut sink = |event: Event<'_>| {
            if let Event::Datagram(bytes) = event {
                last_wire.clear();
                last_wire.extend_from_slice(bytes);
            }
            true
        };
        p.enqueue(&[3; 20], true, 0, false, now, &mut sink).unwrap();
        p.tick(now, &mut sink);
        due_sum += p.next_due(now);
        let mut offset = HEADER;
        write_var(&mut packet, &mut offset, p.next_packet);
        p.receive(&packet[..offset], now + 20, &mut sink);
        std::hint::black_box(&p.stats);
    };
    let warm = 1000 * peer_count;
    for i in 0..warm {
        operation(i);
    }
    let mut stderr = std::io::stderr();
    stderr.write_all(b"RS_H23_POPULATION_RESET\n").unwrap();
    stderr.write_all(b"RS_H23_POPULATION_BEGIN\n").unwrap();
    let start = Instant::now();
    for i in warm..warm + count {
        operation(i);
    }
    let elapsed = start.elapsed();
    stderr.write_all(b"RS_H23_POPULATION_END\n").unwrap();
    let final_flight: usize = peers.iter().map(|p| p.in_flight).sum();
    let sent: i64 = peers.iter().map(|p| p.stats.packet_counts[5]).sum();
    println!(
        "{}",
        json!({"peers":peer_count,"iterations":count,"datagrams":count,"nsPerDatagram":elapsed.as_nanos()as f64/count as f64,"dueSum":due_sum,"sent":sent,"inFlight":final_flight,"lastWireSha256":canonical::sha256(&last_wire)})
    );
}
pub fn allocation_control() {
    let mut stderr = std::io::stderr();
    stderr.write_all(b"RS_H23_POPULATION_RESET\n").unwrap();
    stderr.write_all(b"RS_H23_POPULATION_BEGIN\n").unwrap();
    std::hint::black_box(vec![7u8; 4096]);
    stderr.write_all(b"RS_H23_POPULATION_END\n").unwrap();
}
