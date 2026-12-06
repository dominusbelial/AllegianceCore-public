//! Canonical H26 observations; the scheduler is production Rust, not a model.
use allegiance_server::net::ingress::{
    Event, Ingress, Limits, Pending, Producer, Refusal, Settings,
};
use allegiance_server::wire::{frame::Frame, messages::Ping, messages_001_035::LogonRequest};
use serde_json::{Value, json};
use std::collections::{BTreeSet, HashMap};

pub fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}
pub fn unhex(s: &str) -> Vec<u8> {
    s.as_bytes()
        .chunks_exact(2)
        .map(|b| u8::from_str_radix(std::str::from_utf8(b).unwrap(), 16).unwrap())
        .collect()
}
fn integer(v: &Value, key: &str, default: i64) -> i64 {
    v[key].as_i64().unwrap_or(default)
}

pub fn decode(body: &[u8]) -> Value {
    let frame = match Frame::unpack(body) {
        Ok(frame) => frame,
        Err(error) => return json!({"class":error.class(),"error":error.message(),"messages":[]}),
    };
    let messages: Vec<_> = frame.messages().map(|message| {
        let bad = message.len() < 4;
        let id = if bad {0} else {u16::from_le_bytes([message[2],message[3]])};
        let error = match id {
            35 => Ping::decode(message).map(|_| ()).err(),
            1 => LogonRequest::decode(message).map(|_| ()).err(),
            _ => None,
        };
        json!({"id":id,"badHeader":bad,"class":error.as_ref().map(|e|e.class()),"error":error.map(|e|e.message())})
    }).collect();
    json!({"class":null,"error":null,"messages":messages})
}
fn view(event: &Event<'_, Value>, delivered: bool) -> Value {
    match event {
        Event::Joined { peer, name } => json!({"kind":"join","peer":peer,"name":name}),
        Event::Left { peer } => json!({"kind":"leave","peer":peer}),
        Event::SessionLost => json!({"kind":"lost","peer":u32::MAX}),
        Event::Packet {
            peer,
            body,
            prepared,
        } => {
            let mut v = json!({"kind":"packet","peer":peer,"hex":hex(body),"bytes":body.len(),"ready":true});
            if delivered {
                v["prepared"] = json!(prepared.is_some());
                v["decode"] = prepared.cloned().unwrap_or_else(|| decode(body));
            }
            v
        }
    }
}
pub struct Context {
    pub producer: Producer<Value>,
    pub peers: BTreeSet<u32>,
    pub settings: Settings,
    pending: HashMap<String, Pending<Value>>,
    deliveries: Vec<Value>,
    hook: Option<Value>,
    depth: usize,
    failures: usize,
    limits: Limits,
}
impl Context {
    pub fn new(queue: &Ingress<Value>, settings: Settings) -> Self {
        Self {
            producer: queue.producer(),
            peers: BTreeSet::new(),
            settings,
            pending: HashMap::new(),
            deliveries: Vec::new(),
            hook: None,
            depth: 0,
            failures: 0,
            limits: Limits::default(),
        }
    }
    pub fn apply(&mut self, a: &Value) -> &'static str {
        let peer = a["peer"].as_u64().unwrap_or(0) as u32;
        if !a["peer"].is_null() {
            self.peers.insert(peer);
        }
        match a["op"].as_str().unwrap() {
            "join" => self.producer.joined(
                peer,
                a["name"]
                    .as_str()
                    .map(str::to_owned)
                    .unwrap_or_else(|| format!("P{peer}")),
            ),
            "leave" => self.producer.left(peer),
            "lost" => self.producer.session_lost(),
            "remove" => self.producer.remove_peer_accounting(peer),
            "packet" => {
                let mut body = unhex(a["hex"].as_str().unwrap());
                let result = if a["pending"].as_bool().unwrap_or(false) {
                    self.pending.insert(
                        a["token"].as_str().unwrap().to_owned(),
                        self.producer.begin_pending_owned(peer, body).unwrap(),
                    );
                    return "accepted";
                } else if a["owned"].as_bool().unwrap_or(false) {
                    self.producer.receive_owned(peer, body, decode)
                } else {
                    let result = self.producer.receive_borrowed(peer, &body, decode);
                    body.fill(0);
                    result
                };
                return match result {
                    Ok(()) => "accepted",
                    Err(e) => match e.reason {
                        Refusal::Bytes => "bytes",
                        Refusal::Events => "events",
                        Refusal::Closed => "closed",
                    },
                };
            }
            "ready" => {
                let pending = self.pending.remove(a["token"].as_str().unwrap()).unwrap();
                let prepared = decode(pending.body());
                pending.complete(prepared);
            }
            "mass" => {
                for peer in 1..=a["count"].as_u64().unwrap() {
                    self.apply(&json!({"op":"join","peer":peer}));
                    self.apply(&json!({"op":"packet","peer":peer,"hex":a["hex"],"owned":true}));
                    self.apply(&json!({"op":"leave","peer":peer}));
                }
            }
            op => panic!("unknown action {op}"),
        }
        "lifecycle"
    }
    pub fn snapshot(&self, queue: &Ingress<Value>, mut row: Value) -> Value {
        row["charges"]=self.peers.iter().map(|peer| {
            let charge=self.producer.charge(*peer);
            json!({"peer":peer,"bytes":charge.bytes,"events":charge.events,"remainingBytes":self.settings.max_bytes_per_peer-charge.bytes,"remainingEvents":self.settings.max_events_per_peer-charge.events})
        }).collect();
        let mut carried = Vec::new();
        queue.visit_carried(|_, event, ready, len| {
            let mut v = view(&event, false);
            if matches!(event, Event::Packet { .. }) {
                v["bytes"] = json!(len);
                v["ready"] = json!(ready);
                if !ready {
                    v["hex"] = Value::Null;
                }
            }
            carried.push(v);
        });
        row["carried"] = json!(carried);
        row["arrivals"] = json!(self.producer.arrivals());
        let totals = queue.totals();
        row["totals"] = json!({"drained":totals.drained,"deferred":totals.deferred,"packets":totals.packets_received});
        row
    }
    pub fn drain(&mut self, queue: &mut Ingress<Value>, a: &Value) -> Value {
        self.limits = Limits {
            events: integer(a, "budget", 8192),
            per_peer: integer(a, "share", 256) as i32,
        };
        self.hook = a.get("hook").cloned();
        self.failures = 0;
        self.deliveries.clear();
        let limits = self.limits;
        let boundary = a.get("boundary").and_then(Value::as_array);
        let cell = std::cell::RefCell::new(&mut *self);
        let result = queue.drain_with_boundary(
            limits,
            |_| {
                if let Some(actions) = boundary {
                    for a in actions {
                        cell.borrow_mut().apply(a);
                    }
                }
            },
            |q, e| handle(q, e, &mut cell.borrow_mut()),
        );
        let mut counts = std::collections::BTreeMap::<u32, usize>::new();
        for v in &self.deliveries {
            if v["depth"] == 0 {
                *counts
                    .entry(v["peer"].as_u64().unwrap() as u32)
                    .or_default() += 1;
            }
        }
        let budgets: Vec<_>=counts.iter().map(|(peer,n)|json!({"peer":peer,"events":n,"remaining":limits.per_peer as i64-*n as i64})).collect();
        self.snapshot(queue,json!({"op":"drain","processed":result.processed,"failures":self.failures,"deliveries":self.deliveries,"remainingBudget":limits.events-result.processed as i64,"peerBudget":budgets}))
    }
}
fn handle(
    queue: &mut Ingress<Value>,
    event: Event<'_, Value>,
    ctx: &mut Context,
) -> Result<(), ()> {
    let peer = event.peer();
    let mut v = view(&event, true);
    let charge = ctx.producer.charge(peer);
    v["depth"] = json!(ctx.depth);
    v["chargedBytesAtHandler"] = json!(charge.bytes);
    v["chargedEventsAtHandler"] = json!(charge.events);
    let kind = v["kind"].clone();
    ctx.deliveries.push(v);
    if matches!(event, Event::Left { .. }) {
        ctx.producer.remove_peer_accounting(peer);
    }
    if ctx
        .hook
        .as_ref()
        .is_some_and(|hook| hook["peer"] == peer && hook["kind"] == kind)
    {
        let hook = ctx.hook.take().unwrap();
        if let Some(actions) = hook["actions"].as_array() {
            for a in actions {
                ctx.apply(a);
            }
        }
        if hook["nested"].as_bool().unwrap_or(false) {
            ctx.depth += 1;
            queue.drain(ctx.limits, |q, e| handle(q, e, ctx));
            ctx.depth -= 1;
        }
        if hook["fail"].as_bool().unwrap_or(false) {
            ctx.failures += 1;
            return Err(());
        }
    }
    Ok(())
}
pub fn settings(value: &Value) -> Settings {
    Settings {
        predecode: value["predecode"].as_bool().unwrap_or(false),
        max_bytes_per_peer: integer(value, "maxBytes", 4194304),
        overhead_bytes: integer(value, "overhead", 96),
        max_events_per_peer: integer(value, "maxEvents", 2048) as i32,
    }
}
pub fn run(script: &Value) -> Value {
    let settings = settings(&script["settings"]);
    let mut queue = Ingress::new(settings);
    let mut ctx = Context::new(&queue, settings);
    let mut rows = Vec::new();
    for action in script["actions"].as_array().unwrap() {
        if action["op"] == "drain" {
            rows.push(ctx.drain(&mut queue, action));
        } else {
            let admission = ctx.apply(action);
            rows.push(ctx.snapshot(
                &queue,
                json!({"op":action["op"],"peer":action["peer"],"admission":admission}),
            ));
        }
    }
    json!(rows)
}
