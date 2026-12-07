#![allow(dead_code)]
use allegiance_server::data::canonical;
use allegiance_server::net::udp_frame::*;
use serde_json::{Value, json};
use std::collections::HashMap;
use std::net::SocketAddrV6;

pub fn hex(data: &[u8]) -> String {
    data.iter().map(|b| format!("{b:02x}")).collect()
}
pub fn unhex(s: &str) -> Vec<u8> {
    s.as_bytes()
        .chunks_exact(2)
        .map(|b| u8::from_str_radix(std::str::from_utf8(b).unwrap(), 16).unwrap())
        .collect()
}
pub fn n(a: &Value, k: &str, default: u64) -> u64 {
    a[k].as_u64().unwrap_or(default)
}
pub fn b(a: &Value, k: &str, default: bool) -> bool {
    a[k].as_bool().unwrap_or(default)
}
pub fn endpoint(a: &Value) -> SocketAddrV6 {
    a["endpoint"]
        .as_str()
        .unwrap_or("[::ffff:127.0.0.1]:41000")
        .parse()
        .unwrap()
}
pub fn body(bytes: &[u8]) -> Value {
    json!({"length":bytes.len(),"sha256":canonical::sha256(bytes),"hex": if bytes.len() <= 32 { Some(hex(bytes)) } else { None }})
}
pub fn data(a: &Value) -> Vec<u8> {
    a["hex"].as_str().map(unhex).unwrap_or_else(|| {
        (0..n(a, "size", 0))
            .map(|i| (i * 17 + n(a, "fill", 3)) as u8)
            .collect()
    })
}
pub fn hello(a: &Value, kind: u8) -> Vec<u8> {
    let mut d = vec![0; 64];
    d[..4].copy_from_slice(&MAGIC.to_le_bytes());
    d[4] = kind;
    for i in 0..16 {
        d[8 + i] = (n(a, "nonce", 160) + i as u64) as u8;
    }
    d
}
fn state(host: &Host) -> Value {
    let mut peers: Vec<_> = host.peers().collect();
    peers.sort_by_key(|p| p.id);
    let peers:Vec<_>=peers.iter().map(|p| {
        let r=&p.receiver;
        let mut assemblies:Vec<_>=r.assemblies().collect();assemblies.sort_by_key(|a|(a.key,a.sequence));
        let assemblies:Vec<_>=assemblies.iter().map(|a|json!({"key":a.key,"seq":a.sequence,"size":a.size,"remaining":a.remaining,"greet":a.greet,"reliable":a.reliable,"created":a.created,"progress":a.last_progress,"data":body(a.data),"seen":a.seen.iter().map(|b|if *b==0 {'0'}else{'1'}).collect::<String>()})).collect();
        let pairs=|m: &HashMap<i32,u64>| { let mut v:Vec<_>=m.iter().collect();v.sort_by_key(|(k,_)|**k);v.into_iter().map(|(k,s)|json!({"key":k,"seq":s})).collect::<Vec<_>>() };
        json!({"peer":p.id,"endpoint":p.endpoint.to_string(),"token":hex(&p.token),"published":p.published,"created":p.created,"lastReceive":p.last_receive,"ordered":r.ordered(),"receiveBytes":r.reserved_bytes(),"assemblies":assemblies,"delivered":pairs(r.delivered()),"newest":pairs(r.newest()),"acks":p.pending_acks().collect::<Vec<_>>()})
    }).collect();
    let mut retired: Vec<_> = host.retired().iter().collect();
    retired.sort_by_key(|(token, _)| hex(*token));
    json!({"peers":peers,"nextId":host.next_id(),"budgetBits":format!("{:016x}",host.challenge_budget().to_bits()),"retired":retired.into_iter().map(|(t,v)|json!({"token":hex(t),"until":v})).collect::<Vec<_>>()})
}
#[derive(Default)]
pub struct Capture {
    pub send_success: bool,
    pub datagrams: Vec<Value>,
    pub events: Vec<Value>,
    pub refusals: Vec<Value>,
    pub challenges: HashMap<SocketAddrV6, Vec<u8>>,
    pub published: HashMap<u32, bool>,
}
impl Sink for Capture {
    fn event(&mut self, event: Event<'_>) -> bool {
        match event {
            Event::Datagram { endpoint, bytes } => {
                self.datagrams
                    .push(json!({"endpoint":endpoint.to_string(),"hex":hex(bytes),"sent":self.send_success}));
                if bytes[4] == 2 {
                    self.challenges.insert(endpoint, bytes.to_vec());
                }
            }
            Event::Joined { peer, name } => {
                self.published.insert(peer, true);
                self.events
                    .push(json!({"event":"join","peer":peer,"name":String::from_utf8_lossy(name)}));
            }
            Event::Delivered { peer, bytes } => self
                .events
                .push(json!({"event":"receive","peer":peer,"body":body(bytes)})),
            Event::Dropped { peer, reason, code } => {
                self.refusals
                    .push(json!({"peer":peer,"reason":reason,"code":code}));
                if self.published.remove(&peer).is_some() {
                    self.events.push(json!({"event":"leave","peer":peer}));
                }
            }
            _ => {}
        }
        self.send_success
    }
}
pub fn scenario(script: &Value) -> Value {
    let s = &script["settings"];
    let client = b(s, "client", false);
    let settings = Settings {
        max_connections: n(s, "maxConnections", 1024) as usize,
        max_pending: n(s, "maxPending", 256) as usize,
        max_per_ip: n(s, "maxPerIp", 64) as usize,
        receive: ReceiveSettings {
            frame_cap: n(s, "frameCap", 65536) as usize,
            byte_cap: n(s, "byteCap", 524288) as usize,
            reliable_timeout_ms: n(s, "reliableMs", 5000) as i64,
        },
        handshake_timeout_ms: n(s, "handshakeMs", 3000) as i64,
        idle_timeout_ms: n(s, "idleMs", 30000) as i64,
    };
    let mut clock = Clock {
        monotonic_ms: 10000,
        unix_seconds: 1700000000,
    };
    let mut entropy = |bytes: &mut [u8]| {
        for (i, b) in bytes.iter_mut().enumerate() {
            *b = i as u8;
        }
        Ok(())
    };
    let mut host = Host::new(settings, clock, &mut entropy).unwrap();
    let mut nonce = |bytes: &mut [u8]| {
        for (i, b) in bytes.iter_mut().enumerate() {
            *b = (160 + i) as u8;
        }
        Ok(())
    };
    let mut handshake = ClientHandshake::new(endpoint(s), b"Proof", &mut nonce).unwrap();
    let mut capture = Capture::default();
    let mut rows = Vec::new();
    for (step, a) in script["actions"].as_array().unwrap().iter().enumerate() {
        if let Some(now) = a["now"].as_i64() {
            clock.monotonic_ms = now;
        }
        if let Some(utc) = a["utc"].as_i64() {
            clock.unix_seconds = utc;
        }
        let op = a["op"].as_str().unwrap();
        let ep = endpoint(a);
        capture.send_success = b(a, "send", true);
        capture.datagrams.clear();
        capture.events.clear();
        capture.refusals.clear();
        let mut progress = HandshakeProgress::Ignored;
        let mut input = match op {
            "hello" => Some(hello(a, 1)),
            "confirm" => {
                let from = a["from"].as_str().map(|s| s.parse().unwrap()).unwrap_or(ep);
                let mut d = capture.challenges[&from].clone();
                d[4] = 3;
                Some(d)
            }
            "raw" => {
                let mut d = unhex(a["hex"].as_str().unwrap());
                if b(a, "token", true)
                    && d.len() >= 24
                    && let Some(p) = host.peer(ep)
                {
                    d[8..24].copy_from_slice(&p.token);
                }
                Some(d)
            }
            "challenge" => {
                let mut d = hello(a, 2);
                d[24..32].copy_from_slice(&170000000i64.to_le_bytes());
                for i in 0..16 {
                    d[32 + i] = i as u8;
                }
                Some(d)
            }
            "accept" => {
                let mut d = handshake.pending().unwrap().to_vec();
                d[4] = 4;
                Some(d)
            }
            "expire" => {
                host.expire(clock, &mut capture);
                None
            }
            "pack" => {
                pack(a, ep, &host, &mut capture);
                None
            }
            _ => panic!("unknown op {op}"),
        };
        if let Some(d) = input.as_mut() {
            if let Some(i) = a["xorOffset"].as_u64() {
                d[i as usize] ^= n(a, "xor", 1) as u8;
            }
            if let Some(len) = a["truncate"].as_u64() {
                d.resize(len as usize, 0);
            }
            if client {
                progress = handshake.receive(d, ep);
            } else {
                host.receive(d, ep, clock, !b(a, "blocked", false), &mut capture);
            }
        }
        let snapshot = if client {
            json!({"connected":handshake.token().is_some(),"pending":handshake.pending().map(|d|hex(d)),"token":handshake.token().map(|t|hex(&t)),"greetingReserved":handshake.reserved_greeting().is_some()})
        } else {
            state(&host)
        };
        let mut row = json!({"step":step,"op":op,"state":snapshot,"datagrams":capture.datagrams,"events":capture.events,"refusals":capture.refusals});
        if client {
            row["handshakeProgress"] = json!(match progress {
                HandshakeProgress::Ignored => "ignored",
                HandshakeProgress::ConfirmReady => "confirmReady",
                HandshakeProgress::Accepted => "accepted",
            });
        }
        rows.push(row);
    }
    json!(rows)
}
pub fn pack(a: &Value, ep: SocketAddrV6, host: &Host, capture: &mut Capture) {
    let token = a["token"]
        .as_str()
        .map(|s| unhex(s).try_into().unwrap())
        .unwrap_or_else(|| host.peer(ep).unwrap().token);
    let frames: Vec<_> = a["frames"]
        .as_array()
        .unwrap()
        .iter()
        .map(|f| (f, data(f)))
        .collect();
    let mut fragments = Vec::new();
    for (f, data) in &frames {
        for index in 0..data.len().div_ceil(PAYLOAD).max(1) {
            fragments.push((
                Record {
                    flags: u8::from(b(f, "reliable", true))
                        | if b(f, "greet", false) { 2 } else { 0 },
                    key: f["key"].as_i64().unwrap_or(0) as i32,
                    sequence: n(f, "seq", 0),
                    size: data.len(),
                    index,
                },
                data,
            ));
        }
    }
    let mut packet = n(a, "packet", 1);
    let mut cursor = 0;
    let mut out = [0; MTU];
    while cursor < fragments.len() {
        let mut builder = PacketBuilder::new(
            &mut out,
            token,
            packet,
            &[],
            n(a, "limit", MTU as u64) as usize,
        )
        .unwrap();
        while let Some((r, data)) = fragments.get(cursor) {
            let start = r.index * PAYLOAD;
            let len = r.fragment_length().unwrap();
            if !builder.push(*r, &data[start..start + len]).unwrap() {
                break;
            }
            cursor += 1;
        }
        assert_ne!(
            builder.record_count(),
            0,
            "fragment cannot fit selected MTU"
        );
        capture.event(Event::Datagram {
            endpoint: ep,
            bytes: builder.bytes(),
        });
        packet += 1;
    }
}
