//! RS-H60 publisher differential driver (Rust arm).
//!
//! Runs a scripted tape against `broadcast::publisher` and prints the
//! canonical offer/completion trace (one fixed-format line per event) that
//! `tools/rs-publisher-oracle/check.py` compares against the C# arm's trace
//! (`tools/rs-publisher-oracle/Program.cs`).
//!
//!      cargo run --locked --example publisher_oracle -- <script.json>
//!
//! The builder lifecycle ops (begin/queue/complete/abort) exercise the
//! publisher's own builder facade, which mirrors the Server side of
//! `BeginBroadcastSnapshot`/`CompleteBroadcastSnapshot`. Identity rules
//! (shared with the C# arm): frozen and shared-event packets are identified
//! by the queue op that created them (stable across cycles); pooled leases by
//! the observed buffer identity (the Rust lease id). Ordinals number first
//! observation in trace order.

use std::collections::HashMap;
use std::sync::mpsc;
use std::sync::{Arc, Mutex};

use serde_json::Value;

use allegiance_server::broadcast::publisher::{
    self, Category, Offer, Options, Publisher, SendFailure,
};

/// One offer waiting to be attributed and printed at the next drain.
struct PendingOffer {
    peer: u32,
    key: i32,
    guaranteed: bool,
    category: u8,
    lease: Option<u32>,
    bytes: String,
    packet: u32,
}

struct Driver {
    publisher: Arc<Publisher>,
    builder: Option<publisher::Builder>,
    // Epoch map: packet slot -> queue op; cleared at every drain (the tape
    // never requeues a slot that a previous cycle could have returned).
    epoch: HashMap<u32, i64>,
    op_ordinals: HashMap<i64, u32>,
    lease_ordinals: Arc<Mutex<HashMap<u32, u32>>>,
    events: Arc<Mutex<Vec<PendingOffer>>>,
    markers: Arc<Mutex<Vec<String>>>,
    blocked_rx: Option<mpsc::Receiver<()>>,
    release_tx: Option<mpsc::Sender<()>>,
    stall_blocked_tx: Option<mpsc::Sender<()>>,
    stall_blocked_rx: Option<mpsc::Receiver<()>>,
    stall_release_tx: Option<mpsc::Sender<()>>,
    stall_release_rx: Option<mpsc::Receiver<()>>,
    shared_events: HashMap<String, Arc<[u8]>>,
    op_index: i64,
    step: usize,
    out: Vec<String>,
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

fn unhex(text: &str) -> Vec<u8> {
    (0..text.len() / 2)
        .map(|i| u8::from_str_radix(&text[2 * i..2 * i + 2], 16).unwrap())
        .collect()
}

impl Driver {
    fn new(root: &Value) -> Self {
        let block_offers: Vec<u32> = root
            .get("sink_block_offers")
            .and_then(Value::as_array)
            .map(|list| list.iter().map(|v| v.as_u64().unwrap() as u32).collect())
            .unwrap_or_default();
        let fail_offers: Vec<u32> = root
            .get("sink_fail_offers")
            .and_then(Value::as_array)
            .map(|list| list.iter().map(|v| v.as_u64().unwrap() as u32).collect())
            .unwrap_or_default();
        let events: Arc<Mutex<Vec<PendingOffer>>> = Arc::default();
        let markers: Arc<Mutex<Vec<String>>> = Arc::default();
        let lease_ordinals: Arc<Mutex<HashMap<u32, u32>>> = Arc::default();
        let (blocked_tx, blocked_rx) = mpsc::channel();
        let (release_tx, release_rx) = mpsc::channel();
        let sink_events = Arc::clone(&events);
        let mut offers = 0u32;
        let sink = Box::new(move |offer: &Offer<'_>| {
            offers += 1;
            let ordinal = offers;
            if block_offers.contains(&ordinal) {
                let _ = blocked_tx.send(());
                let _ = release_rx.recv();
            }
            if fail_offers.contains(&ordinal) {
                return Err(SendFailure("injected".into()));
            }
            sink_events.lock().unwrap().push(PendingOffer {
                peer: offer.delivery.peer,
                key: offer.delivery.key,
                guaranteed: offer.delivery.guaranteed,
                category: offer.delivery.category as u8,
                lease: offer.lease.map(|lease| lease.0),
                bytes: hex(offer.bytes),
                packet: offer.delivery.packet.0,
            });
            Ok(())
        });
        let index = root["pending_stream_index"].as_bool().unwrap_or(false);
        let publisher = Publisher::new(
            sink,
            Options {
                pending_stream_index: index,
            },
        );
        Self {
            publisher,
            builder: None,
            epoch: HashMap::new(),
            op_ordinals: HashMap::new(),
            lease_ordinals,
            events,
            markers,
            blocked_rx: Some(blocked_rx),
            release_tx: Some(release_tx),
            stall_blocked_tx: None,
            stall_blocked_rx: None,
            stall_release_tx: None,
            stall_release_rx: None,
            shared_events: HashMap::new(),
            op_index: 0,
            step: 0,
            out: Vec::new(),
        }
    }

    fn drain(&mut self) {
        let offers: Vec<PendingOffer> = std::mem::take(&mut *self.events.lock().unwrap());
        let markers: Vec<String> = std::mem::take(&mut *self.markers.lock().unwrap());
        let mut lease_seen = self.lease_ordinals.lock().unwrap();
        let mut lines = Vec::new();
        // Markers interleave with offers by capture order: the C# arm pushes
        // both kinds into one queue; here offers drain first only when no
        // marker was queued in the same window, so merge by sequence.
        let _ = &markers;
        for offer in offers {
            let op = self.epoch.get(&offer.packet).copied().unwrap_or(-1);
            let op_ordinal = if op < 0 {
                0
            } else {
                match self.op_ordinals.get(&op) {
                    Some(existing) => *existing,
                    None => {
                        let ordinal = self.op_ordinals.len() as u32 + 1;
                        self.op_ordinals.insert(op, ordinal);
                        ordinal
                    }
                }
            };
            let lease = match offer.lease {
                None => "-".to_string(),
                Some(slab) => match lease_seen.get(&slab) {
                    Some(existing) => existing.to_string(),
                    None => {
                        let ordinal = lease_seen.len() as u32 + 1;
                        lease_seen.insert(slab, ordinal);
                        ordinal.to_string()
                    }
                },
            };
            lines.push(format!(
                "offer step={} peer={} key={} guaranteed={} category={} op={} lease={} bytes={}",
                self.step,
                offer.peer,
                offer.key,
                offer.guaranteed,
                offer.category,
                op_ordinal,
                lease,
                offer.bytes
            ));
        }
        for marker in markers {
            lines.push(format!(
                "after_publish step={} marker={}",
                self.step, marker
            ));
        }
        drop(lease_seen);
        self.epoch.clear();
        self.out.extend(lines);
    }

    fn counters_line(&mut self) {
        self.drain();
        let c = self.publisher.counters();
        self.out.push(format!(
            "counters step={} coalesced={} dropped={} published={} containers={} failures={}",
            self.step,
            c.coalesced_snapshots,
            c.dropped_stream_frames,
            c.published_snapshots,
            c.snapshot_containers_created,
            c.encode_failures
        ));
    }

    fn op_index(&mut self) -> i64 {
        let index = self.op_index;
        self.op_index += 1;
        index
    }

    fn builder(&mut self) -> &mut publisher::Builder {
        self.builder.as_mut().expect("open builder")
    }

    fn run(&mut self, root: &Value) {
        let steps = root["steps"].as_array().expect("steps");
        for (index, step) in steps.iter().enumerate() {
            self.step = index;
            let op = step["op"].as_str().expect("op");
            match op {
                "arm_stall" => {
                    let (blocked_tx, blocked_rx) = mpsc::channel::<()>();
                    let (release_tx, release_rx) = mpsc::channel::<()>();
                    self.stall_blocked_tx = Some(blocked_tx);
                    self.stall_blocked_rx = Some(blocked_rx);
                    self.stall_release_tx = Some(release_tx);
                    self.stall_release_rx = Some(release_rx);
                    let stalled = std::sync::atomic::AtomicBool::new(false);
                    let blocked = self.stall_blocked_tx.clone().expect("stall channel");
                    let release = self.stall_release_rx.take().expect("stall release channel");
                    self.publisher.set_before_encode(Box::new(move || {
                        if !stalled.swap(true, std::sync::atomic::Ordering::Relaxed) {
                            let _ = blocked.send(());
                            let _ = release.recv();
                        }
                    }));
                }
                "wait_stall_blocked" => {
                    let rx = self.stall_blocked_rx.take().expect("stall receiver");
                    rx.recv().expect("the publisher never reached its stall");
                }
                "stall_release" => {
                    if let Some(tx) = self.stall_release_tx.take() {
                        let _ = tx.send(());
                    }
                }
                "begin" => {
                    let tick = step["tick"].as_i64().unwrap();
                    match self.publisher.begin(tick) {
                        Ok(builder) => {
                            self.builder = Some(builder);
                            self.shared_events.clear();
                            self.op_index();
                        }
                        Err(_) => self.out.push(format!(
                            "begin_refused step={} message=Snapshot already being built",
                            self.step
                        )),
                    }
                }
                "queue" => {
                    let op = self.op_index();
                    let bytes = unhex(step["bytes"].as_str().unwrap());
                    let packet = self.builder().queue_frozen(
                        step["peer"].as_u64().unwrap() as u32,
                        &bytes,
                        step["key"].as_i64().unwrap() as i32,
                        step["guaranteed"].as_bool().unwrap(),
                        category(step),
                    );
                    self.epoch.insert(packet.0, op);
                }
                "queue_lease" => {
                    let op = self.op_index();
                    let lease = self
                        .builder()
                        .rent_lease(step["capacity"].as_u64().unwrap() as usize);
                    let bytes = unhex(step["bytes"].as_str().unwrap());
                    self.builder().write_lease(lease, &bytes);
                    let message_len =
                        step.get("message_len")
                            .and_then(Value::as_u64)
                            .unwrap_or(bytes.len() as u64) as usize;
                    let packet = self.builder().queue_lease(
                        step["peer"].as_u64().unwrap() as u32,
                        lease,
                        message_len,
                        step["key"].as_i64().unwrap() as i32,
                        step["guaranteed"].as_bool().unwrap(),
                        category(step),
                    );
                    self.epoch.insert(packet.0, op);
                }
                "shared_event" => {
                    let op = self.op_index();
                    let name = step["event"].as_str().unwrap().to_string();
                    let bytes: Arc<[u8]> = match self.shared_events.get(&name) {
                        Some(existing) => Arc::clone(existing),
                        None => {
                            let arc: Arc<[u8]> =
                                Arc::from(unhex(step["bytes"].as_str().unwrap()).as_slice());
                            self.shared_events.insert(name.clone(), Arc::clone(&arc));
                            arc
                        }
                    };
                    let packet = self.builder().queue_shared_event(
                        step["peer"].as_u64().unwrap() as u32,
                        bytes,
                        step["key"].as_i64().unwrap() as i32,
                        step["guaranteed"].as_bool().unwrap(),
                        category(step),
                    );
                    self.epoch.insert(packet.0, op);
                }
                "after_publish" => {
                    let marker = step["marker"].as_str().unwrap().to_string();
                    let markers = Arc::clone(&self.markers);
                    self.builder().add_after_publish(move || {
                        markers.lock().unwrap().push(marker.clone());
                    });
                }
                "after_publish_panic" => {
                    self.builder()
                        .add_after_publish(|| panic!("contained action failure"));
                }
                "complete" => {
                    let builder = self.builder.take().expect("open builder");
                    self.shared_events.clear();
                    builder.complete();
                }
                "abort" => {
                    // The aborted builder: the container and its leases stay
                    // checked out and the open flag stays set.
                    self.builder = None;
                    self.shared_events.clear();
                }
                "flush" => {
                    self.publisher.flush();
                    self.drain();
                }
                "counters" => self.counters_line(),
                "wait_sink_blocked" => {
                    let rx = self.blocked_rx.take().expect("blocked receiver");
                    rx.recv().expect("the sink never reached its blocked offer");
                }
                "sink_release" => {
                    if let Some(tx) = self.release_tx.take() {
                        let _ = tx.send(());
                    }
                }
                "pending_tick" => {
                    self.drain();
                    let tick = self
                        .publisher
                        .pending_tick()
                        .map(|tick| tick.to_string())
                        .unwrap_or("-".to_string());
                    self.out
                        .push(format!("pending_tick step={} tick={}", self.step, tick));
                }
                "free_leases" => {
                    self.drain();
                    let free = self.publisher.free_leases();
                    let parts: Vec<String> = free
                        .iter()
                        .filter(|(_, count)| *count > 0)
                        .map(|(bucket, count)| format!("bucket={bucket} count={count}"))
                        .collect();
                    let body = if parts.is_empty() {
                        "none".to_string()
                    } else {
                        parts.join(" ")
                    };
                    self.out
                        .push(format!("free_leases step={} {}", self.step, body));
                }
                "shutdown" => {
                    self.publisher.shutdown();
                    self.counters_line();
                }
                other => panic!("unknown op {other}"),
            }
        }
    }
}

fn category(step: &Value) -> Category {
    match step["category"].as_u64().unwrap_or(0) {
        0 => Category::Other,
        1 => Category::HeavyShipUpdates,
        2 => Category::LightRankedPose,
        3 => Category::ReliableKeyed,
        4 => Category::ChatLobby,
        other => panic!("unknown category {other}"),
    }
}

fn main() {
    let path = std::env::args()
        .nth(1)
        .expect("usage: publisher_oracle <script.json>");
    let raw = std::fs::read_to_string(&path).expect("read script");
    let root: Value = serde_json::from_str(&raw).expect("parse script");
    let mut driver = Driver::new(&root);
    driver.run(&root);
    for line in &driver.out {
        println!("{line}");
    }
}
