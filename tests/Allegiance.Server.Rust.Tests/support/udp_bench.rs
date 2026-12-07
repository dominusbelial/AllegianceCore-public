use allegiance_server::net::udp_frame::*;
use serde_json::json;
use std::io::Write;
use std::time::Instant;

pub fn run(count: usize, mode: &str) {
    let token = std::array::from_fn(|i| i as u8);
    let mut out = [0; MTU];
    let body = [3; 20];
    let full: Vec<_> = (0..2500).map(|j| (j * 17 + 3) as u8).collect();
    let mut packets = Vec::new();
    let per = if mode == "reassembly4" { 4 } else { 1 };
    if mode != "pack8" {
        for i in 0..count + 1000 {
            if mode == "unpack8" {
                let mut builder = PacketBuilder::new(&mut out, token, 1, &[], MTU).unwrap();
                for key in 1..=8 {
                    assert!(
                        builder
                            .push(
                                Record {
                                    flags: 1,
                                    key,
                                    sequence: i as u64 + 1,
                                    size: 20,
                                    index: 0
                                },
                                &body
                            )
                            .unwrap()
                    );
                }
                packets.push(builder.bytes().to_vec());
            } else {
                for index in [2, 2, 0, 1] {
                    let r = Record {
                        flags: 1,
                        key: 1,
                        sequence: i as u64 + 1,
                        size: 2500,
                        index,
                    };
                    let mut builder = PacketBuilder::new(&mut out, token, 1, &[], MTU).unwrap();
                    assert!(
                        builder
                            .push(
                                r,
                                &full[index * PAYLOAD
                                    ..index * PAYLOAD + r.fragment_length().unwrap()]
                            )
                            .unwrap()
                    );
                    packets.push(builder.bytes().to_vec());
                }
            }
        }
    }
    let input_digest = allegiance_server::data::canonical::sha256(&packets.concat());
    let mut receiver = Receiver::new(ReceiveSettings::host());
    let mut delivered = 0;
    let mut operation = |i: usize| {
        if mode == "pack8" {
            let mut builder = PacketBuilder::new(&mut out, token, 1, &[], MTU).unwrap();
            for key in 1..=8 {
                assert!(
                    builder
                        .push(
                            Record {
                                flags: 1,
                                key,
                                sequence: 1,
                                size: 20,
                                index: 0
                            },
                            &body
                        )
                        .unwrap()
                );
            }
            std::hint::black_box(builder.bytes());
        } else {
            for j in 0..per {
                let data = &packets[i * per + j];
                let mut offset = HEADER;
                for _ in 0..data[6] {
                    let record = Record::read(data, &mut offset).unwrap();
                    let length = record.fragment_length().unwrap();
                    receiver
                        .receive(
                            record,
                            &data[offset..offset + length],
                            true,
                            10000,
                            |bytes, _| {
                                delivered += bytes.len();
                                std::hint::black_box(bytes);
                                Ok(())
                            },
                        )
                        .unwrap();
                    offset += length;
                }
            }
        }
    };
    for i in 0..1000 {
        operation(i);
    }
    let mut stderr = std::io::stderr();
    stderr.write_all(b"RS_H23_POPULATION_RESET\n").unwrap();
    stderr.write_all(b"RS_H23_POPULATION_BEGIN\n").unwrap();
    let start = Instant::now();
    for i in 1000..count + 1000 {
        operation(i);
    }
    let elapsed = start.elapsed();
    stderr.write_all(b"RS_H23_POPULATION_END\n").unwrap();
    let packed_digest = if mode == "pack8" {
        Some(allegiance_server::data::canonical::sha256(&out[..224]))
    } else {
        None
    };
    println!(
        "{}",
        json!({"inputSha256":input_digest,"packedSha256":packed_digest,"mode":mode,"iterations":count,"datagrams":count*per,"nsPerDatagram":elapsed.as_nanos() as f64/(count*per)as f64,"deliveredBytes":delivered,"reservedBytes":receiver.reserved_bytes()})
    );
}
pub fn allocation_control() {
    let mut stderr = std::io::stderr();
    stderr.write_all(b"RS_H23_POPULATION_RESET\n").unwrap();
    stderr.write_all(b"RS_H23_POPULATION_BEGIN\n").unwrap();
    std::hint::black_box(vec![7u8; 4096]);
    stderr.write_all(b"RS_H23_POPULATION_END\n").unwrap();
}
