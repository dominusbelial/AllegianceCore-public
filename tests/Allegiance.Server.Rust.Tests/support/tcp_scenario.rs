//! Loopback-only H25 proof driver. Action barriers normalize asynchronous socket
//! completion into logical steps; this is not a virtualized C# clock.
use allegiance_server::transport::tcp_read::*;
use serde_json::{Value, json};
use std::collections::{HashMap, HashSet};
use std::io::{Read, Write};
use std::net::TcpStream;
use std::time::{Duration, Instant};

pub fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}
pub fn unhex(s: &str) -> Vec<u8> {
    s.as_bytes()
        .chunks_exact(2)
        .map(|c| u8::from_str_radix(std::str::from_utf8(c).unwrap(), 16).unwrap())
        .collect()
}
fn now(start: Instant) -> i64 {
    100 + start.elapsed().as_millis() as i64
}
fn wait(mut predicate: impl FnMut() -> bool) {
    let start = Instant::now();
    while !predicate() {
        assert!(
            start.elapsed() < Duration::from_secs(10),
            "H25 loopback action barrier timed out"
        );
        std::thread::sleep(Duration::from_millis(1));
    }
}
#[derive(Default)]
struct Observed {
    joins: Vec<(u64, u32, String)>,
    packets: Vec<Vec<u8>>,
    closes: Vec<(u64, Closed)>,
    refused: Vec<(u64, Refusal)>,
    accepted: Vec<u64>,
}
impl Observed {
    fn event(&mut self, e: Event<'_>) {
        match e {
            Event::Accepted { token } => self.accepted.push(token),
            Event::Refused { token, reason } => self.refused.push((token, reason)),
            Event::Joined { token, id, name } => self.joins.push((token, id, name.into())),
            Event::Packet { bytes, .. } => self.packets.push(bytes.to_vec()),
            Event::Closed { token, closed, .. } => self.closes.push((token, closed)),
        }
    }
    fn drive(&mut self, host: &mut Listener, start: Instant) {
        host.read_ready(|| now(start), 1024, |e| self.event(e));
    }
}
pub fn run(script: &Value) -> Value {
    let s = &script["settings"];
    let settings = Settings {
        max_connections: s["maxConnections"].as_u64().unwrap() as usize,
        max_per_ip: s["maxPerIp"].as_u64().unwrap() as usize,
        max_pending: s["maxPending"].as_u64().unwrap() as usize,
        max_frame: s["maxFrame"].as_u64().unwrap() as u32,
        greet_ms: s["greetMs"].as_i64().unwrap(),
        frame_ms: s["frameMs"].as_i64().unwrap(),
        idle_ms: s["idleMs"].as_i64().unwrap(),
    };
    let start = Instant::now();
    let mut host = Listener::bind("127.0.0.1:0".parse().unwrap(), settings).unwrap();
    let address = host.local_addr().unwrap();
    let mut observed = Observed::default();
    let mut clients: HashMap<u64, TcpStream> = HashMap::new();
    let mut tokens = HashMap::new();
    let mut ids = HashMap::new();
    let mut closed = HashSet::new();
    let mut rows = Vec::new();
    for (step, action) in script["actions"].as_array().unwrap().iter().enumerate() {
        let connection = action["connection"].as_u64().unwrap();
        let op = action["op"].as_str().unwrap();
        let mut bytes = action["hex"].as_str().unwrap_or("").to_owned();
        let mut outcome = "pending".to_owned();
        let mut reason = String::new();
        let mut name = String::new();
        let mut close = false;
        match op {
            "connect" => {
                let stream = TcpStream::connect(address).unwrap();
                stream.set_nodelay(true).unwrap();
                stream.set_nonblocking(true).unwrap();
                clients.insert(connection, stream);
                wait(|| {
                    host.accept_ready(|| now(start), |e| observed.event(e))
                        .unwrap();
                    !observed.accepted.is_empty() || !observed.refused.is_empty()
                });
                if let Some((token, r)) = observed.refused.pop() {
                    tokens.insert(connection, token);
                    closed.insert(connection);
                    outcome = match r {
                        Refusal::Total => "refused-total",
                        Refusal::PerIp => "refused-per-ip",
                        Refusal::Pending => "refused-pending",
                    }
                    .into();
                    wait(|| {
                        let mut b = [0];
                        match clients.get_mut(&connection).unwrap().read(&mut b) {
                            Ok(0) => true,
                            Err(e) => e.kind() != std::io::ErrorKind::WouldBlock,
                            _ => false,
                        }
                    });
                } else {
                    tokens.insert(connection, observed.accepted.remove(0));
                    outcome = "accepted".into();
                }
            }
            "send" => {
                let data = unhex(&bytes);
                let chunk = action["chunk"].as_u64().unwrap_or(data.len().max(1) as u64) as usize;
                // Read each 1-byte send before sending the next; this guarantees
                // the Rust real-socket dribble cannot collapse into a full read.
                for part in data.chunks(chunk) {
                    clients
                        .get_mut(&connection)
                        .unwrap()
                        .write_all(part)
                        .unwrap();
                    if chunk == 1 {
                        observed.drive(&mut host, start);
                        std::thread::sleep(Duration::from_millis(1));
                    }
                }
                match action["until"].as_str().unwrap() {
                    "joined" => {
                        wait(|| {
                            observed.drive(&mut host, start);
                            !observed.joins.is_empty()
                        });
                        let (token, id, joined_name) = observed.joins.remove(0);
                        name = hex(joined_name.as_bytes());
                        assert_eq!(token, tokens[&connection]);
                        ids.insert(connection, id);
                        outcome = "joined".into();
                    }
                    "packet" => {
                        let count = action["packets"].as_u64().unwrap_or(1) as usize;
                        wait(|| {
                            observed.drive(&mut host, start);
                            observed.packets.len() >= count
                        });
                        bytes = observed
                            .packets
                            .drain(..count)
                            .map(|p| hex(&p))
                            .collect::<Vec<_>>()
                            .join("/");
                        outcome = "packet".into();
                    }
                    "closed" => close = true,
                    _ => {
                        let settle = Instant::now();
                        while settle.elapsed() < Duration::from_millis(25) {
                            observed.drive(&mut host, start);
                            std::thread::sleep(Duration::from_millis(1));
                        }
                    }
                }
            }
            "eof" => {
                clients[&connection]
                    .shutdown(std::net::Shutdown::Write)
                    .unwrap();
                close = true;
            }
            "expire" => close = true,
            "observe" => {
                let until =
                    Instant::now() + Duration::from_millis(action["delayMs"].as_u64().unwrap());
                while Instant::now() < until {
                    observed.drive(&mut host, start);
                    std::thread::sleep(Duration::from_millis(1));
                }
                if observed
                    .closes
                    .iter()
                    .any(|(t, _)| *t == tokens[&connection])
                {
                    close = true;
                }
            }
            "shutdown" => {
                host.shutdown(|e| observed.event(e));
                closed.extend(clients.keys());
                outcome = "shutdown".into();
                reason = "Shutdown".into();
            }
            _ => panic!("unknown H25 action"),
        }
        if close {
            wait(|| {
                observed.drive(&mut host, start);
                observed
                    .closes
                    .iter()
                    .any(|(t, _)| *t == tokens[&connection])
            });
            let index = observed
                .closes
                .iter()
                .position(|(t, _)| *t == tokens[&connection])
                .unwrap();
            let (_, c) = observed.closes.remove(index);
            reason = format!("{:?}", c.reason);
            outcome = "closed".into();
            closed.insert(connection);
        }
        let c = host.counters();
        rows.push(json!({"step":step,"connection":connection,"id":ids.get(&connection).copied().unwrap_or(0),
            "phase":if closed.contains(&connection) {"closed"} else if ids.contains_key(&connection) {"data"} else {"greeting"},
            "bytes":bytes,"nameUtf8":name,"outcome":outcome,"reason":reason,"pending":c.pending,"established":c.established,
            "source":host.source_count(address.ip())}));
    }
    Value::Array(rows)
}
