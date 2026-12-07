#![allow(dead_code)]
use allegiance_server::{
    data::canonical,
    net::{
        udp_frame::*,
        udp_schedule::{self as schedule, Event, Frame, Peer, Settings, traversal::*},
    },
};
use serde_json::{Value, json};
use std::{
    collections::BTreeMap,
    net::{SocketAddr, SocketAddrV6},
};
#[path = "udp_scenario.rs"]
mod common;
use common::{b, body, data, endpoint, hex, n, unhex};
use schedule::Sink as _;
fn l(a: &Value, k: &str, default: i64) -> i64 {
    a[k].as_i64().unwrap_or(default)
}
fn bits(f: f64) -> String {
    format!("{:016x}", f.to_bits())
}
fn frame(f: &Frame) -> Value {
    json!({"key":f.key,"seq":f.sequence,"body":body(&f.data),"reliable":f.reliable,"guaranteed":f.guaranteed,"greet":f.greet,"created":f.created,"count":f.count,"next":f.next_fragment,"acked":f.acked})
}
struct State {
    p: Peer,
    t: Traversal,
    deadlines: schedule::deadlines::Deadlines,
    deadline_peers: BTreeMap<u32, Peer>,
    delay: schedule::telemetry::ReceiveDelay,
    status: Option<&'static str>,
    cancelled: bool,
}
impl State {
    fn snapshot(&self, now: i64) -> Value {
        let p = &self.p;
        let s = &p.stats;
        let mut result = json!({"active":p.active,"stats":{
            "packetCounts":s.packet_counts,"packetBytes":s.packet_bytes,"written":s.written+self.t.written,"enqueued":s.enqueued,"received":s.received,"retransmits":s.retransmits,"dataRecords":s.data_records,"dataHeaders":s.data_headers,"ackBytes":s.ack_bytes,"retransmitBytes":s.retransmit_bytes,"sendWaitCount":s.send_wait_count,"sendWaitMs":s.send_wait_ms,"sendWaitOver1Ms":s.send_wait_over_1ms}});
        if p.active {
            let assemblies:Vec<_>=p.receiver.assemblies().map(|a|json!({"key":a.key,"seq":a.sequence,"size":a.size,"remaining":a.remaining,"greet":a.greet,"reliable":a.reliable,"created":a.created,"progress":a.last_progress,"data":body(a.data),"seen":a.seen.iter().map(|v|if *v==0{'0'}else{'1'}).collect::<String>()})).collect();
            let mut assemblies = assemblies;
            assemblies.sort_by_key(|v| (v["key"].as_i64().unwrap(), v["seq"].as_u64().unwrap()));
            let fields = json!({"published":p.published,"created":p.created,"lastReceive":p.last_receive,"lastSend":p.last_send,"lastPace":p.last_pace,"recoveryUntil":p.recovery_until,"ackDue":p.ack_due,"closing":p.closing,"closeDeadline":p.close_deadline,"nextClose":p.next_close,"closeSent":p.close_sent,"cwnd":bits(p.cwnd),"srtt":bits(p.srtt),"variance":bits(p.variance),"rto":bits(p.rto),"budget":bits(p.budget),"nextOrdered":p.next_ordered,"nextPacket":p.next_packet,"streamCursor":p.stream_cursor,"streamTurn":p.stream_turn,"buffered":p.buffered,"inFlight":p.in_flight,"nextDue":p.next_due(now),"acks":p.pending_acks.iter().map(|(id,_)|id).collect::<Vec<_>>(),"ordered":p.ordered.iter().map(|i|frame(p.frames[*i].as_ref().unwrap())).collect::<Vec<_>>(),"streams":p.streams.iter().map(|(_,i)|frame(p.frames[*i].as_ref().unwrap())).collect::<Vec<_>>(),"sendSequence":p.send_sequence.iter().map(|(key,seq)|json!({"key":key,"seq":seq})).collect::<Vec<_>>(),"flight":p.flight.iter().map(|(_,s)|json!({"packet":s.id,"length":s.length,"wireLength":s.last_wire_length,"lastSent":s.last_sent,"retries":s.retries,"fragments":s.fragments.iter().map(|f|json!({"index":f.index,"frame":f.frame.map(|i|frame(p.frames[i].as_ref().unwrap()))})).collect::<Vec<_>>()})).collect::<Vec<_>>(),"receiveOrdered":p.receiver.ordered(),"receiveBytes":p.receiver.reserved_bytes(),"assemblies":assemblies});
            result
                .as_object_mut()
                .unwrap()
                .extend(fields.as_object().unwrap().clone());
        }
        let t = &self.t;
        result["traversal"] = json!({"running":t.running,"status":self.status,"error":t.error,"binding":t.binding.as_ref().map(|b|json!({"server":b.server.to_string(),"request":hex(&b.request)})),"observation":t.observation.as_ref().map(observation),"introductions":t.introductions.iter().map(|(ep,i)|json!({"endpoint":ep.to_string(),"token":hex(&i.token),"expires":i.expires,"received":i.received,"replies":i.replies})).collect::<Vec<_>>()});
        result
    }
}
fn observation(o: &Observation) -> Value {
    json!({"endpoint":o.endpoint.to_string(),"receipt":o.receipt.map(|r|hex(&r).to_uppercase())})
}
struct Capture<'a> {
    peer: &'a str,
    packets: &'a mut Vec<Value>,
    events: &'a mut Vec<Value>,
    drops: &'a mut Vec<Value>,
    all: &'a mut Vec<Vec<u8>>,
    success: bool,
    host: bool,
    published: bool,
}
impl schedule::Sink for Capture<'_> {
    fn event(&mut self, event: Event<'_>) -> bool {
        match event {
            Event::Datagram(bytes) => {
                self.packets
                    .push(json!({"peer":self.peer,"hex":hex(bytes),"sent":self.success}));
                if self.success {
                    self.all.push(bytes.to_vec());
                }
            }
            Event::Joined(bytes) => {
                self.published = true;
                self.events.push(
                    json!({"event":"join","peer":self.peer,"name":String::from_utf8_lossy(bytes)}),
                );
            }
            Event::Delivered(bytes) => self
                .events
                .push(json!({"event":"receive","peer":self.peer,"body":body(bytes)})),
            Event::Dropped { reason, code } => {
                self.drops
                    .push(json!({"peer":self.peer,"reason":reason,"code":code}));
                if self.host && self.published {
                    self.events.push(json!({"event":"leave","peer":self.peer}));
                } else if !self.host {
                    self.events.push(json!({"event":"lost","peer":self.peer}));
                }
            }
        }
        self.success
    }
}
fn entropy(bytes: &mut [u8]) -> std::io::Result<()> {
    for (i, b) in bytes.iter_mut().enumerate() {
        *b = (160 + i) as u8;
    }
    Ok(())
}
pub fn scenario(script: &Value) -> Value {
    let mut peers = BTreeMap::new();
    for (name, s) in script["peers"].as_object().unwrap() {
        let host = b(s, "host", true);
        let settings = Settings {
            host,
            max_buffered_bytes: n(s, "byteCap", 32 * 1024 * 1024) as usize,
            max_bytes_per_second: n(s, "rate", 2 * 1024 * 1024) as u32,
            keepalive_ms: l(s, "keepaliveMs", 2000),
            idle_ms: l(s, "idleMs", 30000),
            handshake_ms: l(s, "handshakeMs", 3000),
            receive: ReceiveSettings {
                frame_cap: if host { 65536 } else { MAX_FRAME },
                byte_cap: n(
                    s,
                    if host { "receiveCap" } else { "byteCap" },
                    if host { 512 * 1024 } else { 32 * 1024 * 1024 },
                ) as usize,
                reliable_timeout_ms: l(s, "reliableMs", 5000),
            },
        };
        peers.insert(
            name.clone(),
            State {
                p: Peer::new(
                    1,
                    std::array::from_fn(|i| i as u8),
                    b(s, "published", true),
                    10000,
                    settings,
                ),
                t: Traversal::new(
                    true,
                    b(s, "requireIntroductions", false),
                    b(s, "allowLoopback", false),
                ),
                deadlines: {
                    let mut d = schedule::deadlines::Deadlines::default();
                    d.add(1);
                    d
                },
                deadline_peers: BTreeMap::new(),
                delay: schedule::telemetry::ReceiveDelay::new(1_000_000_000),
                status: None,
                cancelled: false,
            },
        );
    }
    let mut rows = Vec::new();
    let mut all: Vec<Vec<u8>> = Vec::new();
    let mut now = 10000;
    for (step, a) in script["actions"].as_array().unwrap().iter().enumerate() {
        let op = a["op"].as_str().unwrap();
        let name = a["peer"]
            .as_str()
            .unwrap_or_else(|| peers.keys().next().unwrap())
            .to_string();
        now = l(a, "now", now);
        let mut packets = Vec::new();
        let mut events = Vec::new();
        let mut drops = Vec::new();
        let error: Option<String> = None;
        let mut result = Value::Null;
        let input = if op == "deliver" {
            Some(all[n(a, "packet", 0) as usize].clone())
        } else if op == "raw" {
            Some(unhex(a["hex"].as_str().unwrap()))
        } else {
            None
        };
        let state = peers.get_mut(&name).unwrap();
        let mut sink = Capture {
            peer: &name,
            packets: &mut packets,
            events: &mut events,
            drops: &mut drops,
            all: &mut all,
            success: b(a, "success", true),
            host: state.p.settings.host,
            published: state.p.published,
        };
        match op {
            "send" => {
                state
                    .p
                    .enqueue(
                        &data(a),
                        b(a, "guaranteed", true),
                        l(a, "key", 0) as i32,
                        b(a, "greet", false),
                        now,
                        &mut sink,
                    )
                    .unwrap();
            }
            "tick" => state.p.tick(now, &mut sink),
            "deliver" | "raw" => state.p.receive(input.as_ref().unwrap(), now, &mut sink),
            "ack" => state.p.ack(n(a, "packet", 0), now),
            "queueAck" => state.p.queue_ack(n(a, "packet", 0), now, &mut sink),
            "close" => state.p.close_after_flush(now),
            "set" => {
                let p = &mut state.p;
                p.budget = a["budget"].as_f64().unwrap_or(p.budget);
                p.cwnd = a["cwnd"].as_f64().unwrap_or(p.cwnd);
                p.rto = a["rto"].as_f64().unwrap_or(p.rto);
                p.srtt = a["srtt"].as_f64().unwrap_or(p.srtt);
                p.variance = a["variance"].as_f64().unwrap_or(p.variance);
                p.last_send = l(a, "lastSend", p.last_send);
                p.last_receive = l(a, "lastReceive", p.last_receive);
                p.last_pace = l(a, "lastPace", p.last_pace);
                p.stream_cursor = n(a, "streamCursor", p.stream_cursor as u64) as u32;
                p.next_packet = n(a, "nextPacket", p.next_packet);
                p.next_ordered = n(a, "nextOrdered", p.next_ordered);
            }
            "discover" => {
                state.status = Some("pending");
                state
                    .t
                    .discover(
                        endpoint(a),
                        now,
                        &mut entropy,
                        &mut |bytes: &[u8], _: SocketAddrV6| sink.event(Event::Datagram(bytes)),
                    )
                    .unwrap();
                if state.t.error.is_some() {
                    state.status = Some("error");
                }
            }
            "advance" => {
                for entry in peers.values_mut() {
                    entry.t.service(now, &mut |bytes: &[u8], _: SocketAddrV6| {
                        sink.event(Event::Datagram(bytes))
                    });
                    if entry.cancelled {
                        entry.status = Some("cancelled");
                        entry.t.error = None;
                        entry.t.binding = None;
                    } else if entry.t.error.is_some() {
                        entry.status = Some("error");
                    } else if entry.t.observation.is_some()
                        || entry.t.punch.as_ref().is_some_and(|p| p.complete)
                    {
                        entry.status = Some("success");
                    }
                }
            }
            "stunReply" => {
                if let Some(binding) = state.t.binding.as_ref() {
                    let req = binding.request;
                    let ep = if b(a, "wrongSource", false) {
                        normalize("127.0.0.1:1".parse().unwrap())
                    } else {
                        binding.server
                    };
                    let mapped: SocketAddr = a["mapped"]
                        .as_str()
                        .unwrap_or("203.0.113.7:42000")
                        .parse()
                        .unwrap();
                    let receipt: [u8; 16] = std::array::from_fn(|i| (32 + i) as u8);
                    let mut d = [0; 256];
                    let n = write_success(&req, mapped, &receipt, &mut d);
                    if let Some(i) = a["xorOffset"].as_u64() {
                        d[i as usize] ^= 1;
                    }
                    state
                        .t
                        .receive(&d[..n], ep, now, &mut |bytes: &[u8], _: SocketAddrV6| {
                            sink.event(Event::Datagram(bytes))
                        });
                    state.t.service(now, &mut |bytes: &[u8], _: SocketAddrV6| {
                        sink.event(Event::Datagram(bytes))
                    });
                    if state.t.observation.is_some() {
                        state.status = Some("success");
                    }
                }
            }
            "punch" => {
                state.status = Some("pending");
                state.t.start_punch(
                    SocketAddr::V6(endpoint(a)),
                    a["secret"]
                        .as_str()
                        .unwrap_or("00112233445566778899aabbccddeeff"),
                    a["remaining"].as_f64().unwrap_or(10000.0),
                    now,
                    &mut |bytes: &[u8], _: SocketAddrV6| sink.event(Event::Datagram(bytes)),
                );
                if state.t.error.is_some() {
                    state.status = Some("error");
                }
            }
            "probe" => {
                let ep = endpoint(a);
                let mut d = [0; 32];
                d[..4].copy_from_slice(&PROBE_MAGIC.to_le_bytes());
                d[4] = 1;
                d[5] = n(a, "kind", 2) as u8;
                if let Some(i) = state.t.introductions.get(ep) {
                    d[8..24].copy_from_slice(&i.token);
                }
                if let Some(i) = a["xorOffset"].as_u64() {
                    d[i as usize] ^= 1;
                }
                state
                    .t
                    .receive(&d, ep, now, &mut |bytes: &[u8], _: SocketAddrV6| {
                        sink.event(Event::Datagram(bytes))
                    });
                state.t.service(now, &mut |bytes: &[u8], _: SocketAddrV6| {
                    sink.event(Event::Datagram(bytes))
                });
            }
            "canIntroduce" => {
                result = json!(state.t.can_introduce(
                    endpoint(a),
                    endpoint(a) == endpoint(&script["peers"][&name]),
                    now
                ))
            }
            "stop" => state.t.running = false,
            "cancel" => {
                state.cancelled = true;
                state.status = Some("cancelled");
                state.t.cancel_all();
            }
            "stun" => result = stun_codec(a),
            "fallback" => result = fallback(a),
            "stable" => result = stable_result(a),
            "natConnect" => result = nat_connect(a),
            "clientClock" => result = client_clock(a),
            "mux" => result = mux(a),
            "delayRecord" => state.delay.record(l(a, "ticks", 0)),
            "delayDrain" => {
                let (w, s) = state.delay.drain();
                result = json!({"samples":w.samples,"mean":bits(w.mean_ms),"p95":bits(w.p95_upper_ms),"max":bits(w.max_ms),"synchronous":s});
            }
            "schedule" => {
                let id = n(a, "id", 1) as u32;
                let p = if id == 1 {
                    &mut state.p
                } else {
                    state.deadline_peers.entry(id).or_insert_with(|| {
                        state.deadlines.add(id);
                        Peer::new(id, [0; 16], true, now, state.p.settings.clone())
                    })
                };
                p.last_send = l(a, "lastSend", p.last_send);
                let due = p.next_due(now);
                state.deadlines.schedule(id, due);
            }
            "ready" => state.deadlines.mark_ready(n(a, "id", 1) as u32),
            "collect" => {
                state.deadlines.collect_due(now);
                let mut ready = Vec::new();
                state.deadlines.drain_ready(|id| ready.push(id));
                result = json!({"ready":ready,"heapCount":state.deadlines.heap_len(),"nextWait":state.deadlines.next_wait(now,state.t.running,false,0).unwrap_or(-1)});
            }
            "forget" => {
                let id = n(a, "id", 0) as u32;
                state.deadlines.remove(id);
                state.deadline_peers.remove(&id);
            }

            _ => panic!("unknown op {op}"),
        }
        let state: serde_json::Map<_, _> = peers
            .iter()
            .map(|(k, v)| (k.clone(), v.snapshot(now)))
            .collect();
        rows.push(json!({"step":step,"op":op,"peer":name,"state":state,"datagrams":packets,"events":events,"drops":drops,"error":error,"result":result}));
    }
    json!(rows)
}
fn stun_codec(a: &Value) -> Value {
    let req = a["request"]
        .as_str()
        .map(unhex)
        .unwrap_or_else(|| request(&mut entropy).unwrap().to_vec());
    let mut out = vec![0; n(a, "outSize", 256) as usize];
    let receipt: Vec<_> = (0..n(a, "receiptLength", 16))
        .map(|i| (32 + i) as u8)
        .collect();
    let mapped: SocketAddr = a["mapped"]
        .as_str()
        .unwrap_or("203.0.113.7:42000")
        .parse()
        .unwrap();
    let len = write_success(&req, mapped, &receipt, &mut out);
    let mut response = a["response"]
        .as_str()
        .map(unhex)
        .unwrap_or_else(|| out[..len].to_vec());
    if let Some(i) = a["xorOffset"].as_u64() {
        response[i as usize] ^= 1;
    }
    let o = read_success(&response, if req.len() >= 20 { &req[8..20] } else { &[] });
    json!({"request":hex(&req),"isRequest":is_request(&req),"response":hex(&response),"success":o.is_some(),"endpoint":o.as_ref().map(|o|o.endpoint.to_string()),"receipt":o.and_then(|o|o.receipt.map(|r|hex(&r).to_uppercase()))})
}
fn fallback(a: &Value) -> Value {
    use schedule::fallback::*;
    let f = match a["failure"].as_str().unwrap_or("timeout") {
        "timeout" => Failure::Timeout,
        "io" => Failure::Io,
        "socket" => Failure::Socket,
        "cancelled" => Failure::Cancelled,
        "argument" => Failure::Argument,
        _ => Failure::Other,
    };
    let decision = match failed_udp(
        f,
        b(a, "cancelled", false),
        b(a, "established", false),
        b(a, "internet", false),
    ) {
        Decision::Tcp => "tcp",
        Decision::Propagate => "propagate",
        Decision::SessionLost => "sessionLost",
    };
    let decision = if a["failure"].as_str() == Some("success") {
        "udp"
    } else {
        decision
    };
    json!({"decision":decision,"selectedPort":selected_port(n(a,"port",2300)as u16,a["explicitPort"].as_u64().map(|p|p as u16),a["environmentPort"].as_u64().map(|p|p as u16)),"callbacks":[]})
}
fn stable_result(a: &Value) -> Value {
    let primary: SocketAddr = a["primary"]
        .as_str()
        .unwrap_or("203.0.113.7:42000")
        .parse()
        .unwrap();
    let secondary: SocketAddr = a["secondary"]
        .as_str()
        .unwrap_or("203.0.113.7:42000")
        .parse()
        .unwrap();
    let result = stable(
        Observation {
            endpoint: primary,
            receipt: Some([0; 16]),
        },
        Observation {
            endpoint: secondary,
            receipt: Some([0; 16]),
        },
    );
    json!({"endpoint":result.as_ref().ok().map(|o|o.endpoint.to_string()),"error":result.err()})
}
pub fn bytes(script: &Value) -> Vec<u8> {
    canonical::bytes(&scenario(script))
}

fn mux(a: &Value) -> Value {
    let mut dual = schedule::fallback::Dual::new();
    let mut rows = Vec::new();
    for a in a["actions"].as_array().unwrap() {
        let mut events = Vec::new();
        let mut routes = Vec::new();
        let udp = n(a, "listener", 0) == 1;
        let inner = n(a, "inner", 0) as u32;
        match a["op"].as_str().unwrap() {
            "join" => {
                let outer = dual.joined(udp, inner).unwrap();
                events.push(json!({"event":"join","outer":outer}));
            }
            "leave" => {
                if let Some(outer) = dual.mux.left(if udp { dual.udp } else { dual.tcp }, inner) {
                    events.push(json!({"event":"leave","outer":outer}));
                }
            }
            "receive" => {
                if let Some(outer) = dual.source(udp, inner) {
                    events.push(json!({"event":"receive","outer":outer,"hex":a["hex"]}));
                }
            }
            "send" => {
                if let Some(route) = dual.route(n(a, "outer", 0) as u32) {
                    routes.push(
                        json!({"listener":route.listener,"inner":route.inner,"hex":a["hex"]}),
                    );
                }
            }
            _ => unreachable!(),
        }
        rows.push(json!({"events":events,"routes":routes}));
    }
    json!(rows)
}

fn nat_connect(a: &Value) -> Value {
    use schedule::fallback::Failure;
    let mut path = DirectPath::default();
    let mut sent = Vec::new();
    if path.configure(
        b(a, "enabled", true),
        l(a, "primaryPort", 3478) as i32,
        l(a, "secondaryPort", 3479) as i32,
    ) {
        if b(a, "stunTimeout", false) {
            sent.extend(["stun"; 4]);
            path.network_failure(Failure::Timeout, TIMEOUT);
        } else {
            sent.extend(["stun"; 2]);
            let p: SocketAddr = a["primary"]
                .as_str()
                .unwrap_or("203.0.113.7:42000")
                .parse()
                .unwrap();
            let q: SocketAddr = a["secondary"]
                .as_str()
                .unwrap_or("203.0.113.7:42000")
                .parse()
                .unwrap();
            path.observe(Observation {
                endpoint: p,
                receipt: if b(a, "noReceipt", false) {
                    None
                } else {
                    Some([0; 16])
                },
            });
            if path.observe(Observation {
                endpoint: q,
                receipt: Some([0; 16]),
            }) {
                let target = if b(a, "empty", false) {
                    Ok(None)
                } else {
                    schedule::traversal::endpoint(
                        a["address"].as_str().unwrap_or("203.0.113.9"),
                        l(a, "port", 42000) as i32,
                    )
                    .map(Some)
                };
                match target {
                    Err(error) => path.fail(error),
                    Ok(target) => {
                        if path.introduce(target) {
                            let mut t = Traversal::new(true, false, true);
                            let ep = normalize(target.unwrap());
                            t.start_punch(
                                target.unwrap(),
                                a["secret"]
                                    .as_str()
                                    .unwrap_or("00112233445566778899aabbccddeeff"),
                                a["remaining"].as_f64().unwrap_or(10000.0),
                                10000,
                                &mut |_: &[u8], _: SocketAddrV6| {
                                    sent.push("probe");
                                    true
                                },
                            );
                            if !b(a, "punchFailure", false) && t.error.is_none() {
                                let intro = t.introductions.get(ep).unwrap();
                                let mut d = [0; 32];
                                d[..4].copy_from_slice(&PROBE_MAGIC.to_le_bytes());
                                d[4] = 1;
                                d[5] = 2;
                                d[8..24].copy_from_slice(&intro.token);
                                t.receive(&d, ep, 10000, &mut |_: &[u8], _: SocketAddrV6| true);
                            }
                            for i in 1..=26 {
                                if t.error.is_some() || t.punch.as_ref().is_some_and(|p| p.complete)
                                {
                                    break;
                                }
                                t.service(10000 + 100 * i, &mut |_: &[u8], _: SocketAddrV6| {
                                    sent.push("probe");
                                    true
                                });
                            }
                            if let Some(error) = t.error {
                                path.fail(error);
                            } else {
                                path.punched();
                                match a["joinFailure"].as_str().unwrap_or("success") {
                                    "success" => path.joined(),
                                    "timeout" | "socket" => {
                                        path.network_failure(Failure::Timeout, "")
                                    }
                                    "io" => {
                                        path.network_failure(Failure::Io, "I/O error occurred.")
                                    }
                                    "cancelled" => path.network_failure(
                                        Failure::Cancelled,
                                        "The operation was canceled.",
                                    ),
                                    _ => unimplemented!(),
                                }
                            }
                        }
                    }
                }
            }
        }
    }
    json!({"error":path.error,"running":!path.shutdown,"sent":sent})
}

fn client_clock(a: &Value) -> Value {
    let ep = "[::ffff:127.0.0.1]:41000".parse().unwrap();
    let mut client =
        schedule::client::Client::new(ep, b"Proof", &mut entropy, Settings::default()).unwrap();
    let mut rows = Vec::new();
    let mut challenge = [0; 64];
    let mut now = 10000;
    for a in a["actions"].as_array().unwrap() {
        now = l(a, "now", now);
        let mut emitted = Vec::new();
        let mut sink = |event: Event<'_>| {
            if let Event::Datagram(d) = event {
                emitted.push(hex(d));
            }
            true
        };
        let op = a["op"].as_str().unwrap();
        if op == "service" {
            client.service(now, &mut sink);
        } else {
            let mut d = [0; 64];
            if op == "challenge" {
                d[..4].copy_from_slice(&MAGIC.to_le_bytes());
                d[4] = 2;
                entropy(&mut d[8..24]).unwrap();
                for (i, b) in d[32..48].iter_mut().enumerate() {
                    *b = i as u8;
                }
                challenge = d;
            } else {
                d = challenge;
                d[4] = 4;
            }
            client.receive(&d, ep, now, &mut sink);
        }
        rows.push(json!({"op":op,"lastHandshake":client.last_handshake,"pending":client.handshake.pending().map(|d|hex(d)),"connected":client.peer.is_some(),"nextWait":client.next_wait(now).unwrap_or(-1),"nextOrdered":client.peer.as_ref().map_or(0,|p|p.next_ordered),"datagrams":emitted}));
    }
    json!(rows)
}
