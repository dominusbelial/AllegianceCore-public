use allegiance_server::net::mux::{JoinError, Mux};
use allegiance_server::net::writer::*;
use serde_json::{Value, json};
use std::io::{Read, Write};
use std::net::{TcpListener, TcpStream};
fn n(v: &Value, k: &str, fallback: u64) -> u64 {
    v[k].as_u64().unwrap_or(fallback)
}
fn b(v: &Value, k: &str) -> bool {
    v[k].as_bool().unwrap_or(false)
}
pub fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|v| format!("{v:02x}")).collect()
}
pub fn unhex(s: &str) -> Vec<u8> {
    (0..s.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
        .collect()
}
fn snapshot(sender: &Sender, id: usize) -> Value {
    let s = sender.snapshot(0);
    let lanes=sender.pending().map(|entries|entries.iter().map(|(key,guaranteed,bytes)|json!({"key":key,"guaranteed":guaranteed,"hex":hex(bytes)})).collect::<Vec<_>>());
    json!({"connection":id,"park":lanes[0],"ordered":lanes[1],"stream":lanes[2],"queuedBytes":s.queued_bytes,"inflightBytes":s.inflight_bytes,"outstandingBytes":s.outstanding_bytes,"offset":s.offset,"enqueuedBytes":s.enqueued_bytes,"writtenBytes":s.written_bytes,"superseded":s.superseded,"highBytes":s.high_bytes,"highEntries":s.high_entries,"reason":s.reason.map(|r|format!("{r:?}")),"closing":s.closing})
}
pub fn run(root: &Value, real: bool) -> Value {
    let pool = FramePool::default();
    let settings = Settings {
        mode: if root["mode"] == "legacy" {
            Mode::Legacy
        } else {
            Mode::Pool
        },
        batch_writes: b(root, "batch"),
        reliable_park: b(root, "park"),
        capacity_bytes: n(root, "capacity", 8 * 1024 * 1024) as usize,
        hard_cap_bytes: n(root, "hardCap", 32 * 1024 * 1024) as usize,
        send_timeout_ms: 100,
        ..Settings::default()
    };
    let mut mux = Mux::with_cursor(n(root, "cursor", 0) as u32);
    for _ in 0..n(root, "listeners", 1) {
        mux.add_listener();
    }
    let mut writers: Vec<_> = (0..n(root, "connections", 1))
        .map(|i| {
            let w = Writer::new(settings, pool.clone(), 0);
            let id = mux.joined(0, i as u32 + 1).unwrap();
            mux.bind_sender(id, w.sender());
            w
        })
        .collect();
    let mut sockets: Vec<(TcpStream, TcpStream)> = Vec::new();
    if real {
        for _ in 0..writers.len() {
            let listener = TcpListener::bind(("127.0.0.1", 0)).unwrap();
            let client = TcpStream::connect(listener.local_addr().unwrap()).unwrap();
            let (accepted, _) = listener.accept().unwrap();
            sockets.push((accepted, client));
        }
    }
    let mut rows = Vec::new();
    let mut clocks = vec![0i64; writers.len()];
    for (step, a) in root["actions"].as_array().unwrap().iter().enumerate() {
        let op = a["op"].as_str().unwrap();
        let connection = n(a, "connection", 1) as usize;
        let mut result = None::<String>;
        let mut calls = Vec::new();
        let mut events = Vec::new();
        let mut routes = Vec::new();
        match op {
            "enqueue" | "fanout" => {
                let body = unhex(a["hex"].as_str().unwrap());
                let frame = pool.data(&body);
                let key = a["key"].as_i64().unwrap_or(0) as i32;
                let guaranteed = b(a, "guaranteed");
                // C# public Send's ordinary default here is false too.
                let targets = if op == "fanout" {
                    a["targets"]
                        .as_array()
                        .unwrap()
                        .iter()
                        .map(|x| x.as_u64().unwrap() as u32)
                        .collect::<Vec<_>>()
                } else {
                    vec![connection as u32]
                };
                for &id in &targets {
                    mux.send(
                        id,
                        &frame,
                        guaranteed,
                        key,
                        clocks
                            .get(id.wrapping_sub(1) as usize)
                            .copied()
                            .unwrap_or(0),
                    );
                }
                for id in targets {
                    if let Some(r) = mux.route(id) {
                        routes.push(json!({"listener":r.listener,"inner":r.inner,"hex":hex(&body),"guaranteed":guaranteed,"key":key}));
                    }
                }
            }
            "drain" => {
                let status=writers[connection-1].drain(0,|segments| {
                    let offered:Vec<u8>=segments.iter().flat_map(|s|s.iter().copied()).collect();
                    let limit=(n(a,"bytes",offered.len() as u64) as usize).min(offered.len());
                    let outcome=a["outcome"].as_str().unwrap_or("sent");let accepted=if outcome=="sent" {&offered[..limit]}else{&[]};
                    calls.push(json!({"segments":segments.iter().map(|s|s.len()).collect::<Vec<_>>(),"offered":hex(&offered),"written":hex(accepted)}));
                    if real && !accepted.is_empty() {let (server,client)=&mut sockets[connection-1];server.write_all(accepted).unwrap();let mut received=vec![0;accepted.len()];for (i,byte) in received.iter_mut().enumerate(){client.read_exact(std::slice::from_mut(byte)).unwrap();if i&15==0 {std::thread::yield_now();}}assert_eq!(received,accepted);}
                    match outcome {"blocked"=>Outcome::Blocked,"timeout"=>Outcome::Timeout,"error"=>Outcome::Error,_=>Outcome::Sent(limit)}
                });
                result = Some(format!("{status:?}"));
            }
            "flush" => mux.close_after_flush(connection as u32, 0),
            "expire" => writers[connection - 1].sender().poll_time(150),
            "stale" => {
                clocks[connection - 1] += 31000;
            }
            "overflow" => {
                clocks[connection - 1] += 6000;
            }
            "human" => writers[connection - 1].sender().set_human(b(a, "value")),
            "join" => {
                let listener = n(a, "listener", 0) as usize;
                let inner = n(a, "inner", 0) as u32;
                match mux.joined(listener, inner) {
                    Ok(outer) => events.push(json!({"event":"join","outer":outer})),
                    Err(JoinError::DuplicateInner) => result = Some("DuplicateInner".into()),
                    Err(JoinError::Exhausted) => routes
                        .push(json!({"listener":listener,"inner":inner,"close":"ProtocolError"})),
                    Err(e) => panic!("{e:?}"),
                }
            }
            "leave" => {
                if let Some(outer) = mux.left(n(a, "listener", 0) as usize, n(a, "inner", 0) as u32)
                {
                    events.push(json!({"event":"leave","outer":outer}));
                }
            }
            "receive" => {
                if let Some(outer) =
                    mux.outer(n(a, "listener", 0) as usize, n(a, "inner", 0) as u32)
                {
                    events.push(json!({"event":"receive","outer":outer,"hex":a["hex"]}));
                }
            }
            _ => panic!("unknown op {op}"),
        }
        rows.push(json!({"step":step,"connection":connection,"op":op,"result":result,"calls":calls,"peers":writers.iter().enumerate().map(|(i,w)|snapshot(&w.sender(),i+1)).collect::<Vec<_>>(),"cursor":mux.cursor(),"events":events,"routes":routes}));
    }
    json!(rows)
}
