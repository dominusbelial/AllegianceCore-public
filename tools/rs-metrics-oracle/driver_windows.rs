use super::*;
use m::windows::{self as w, Field};
fn field<'a>(v: &'a J, key: &str) -> Field<'a> {
    match v.get(key) {
        Some(J::String(s)) => Field::Text(s),
        Some(J::Bool(b)) => Field::Bool(*b),
        Some(J::Number(n)) => n
            .as_i64()
            .map(Field::Integer)
            .unwrap_or_else(|| Field::Number(n.as_f64().unwrap())),
        _ => Field::Integer(0),
    }
}
fn line(c: &mut Context, name: &str, base: &J, extras: &[(&str, Field<'_>)]) {
    let mut fields = extras.to_vec();
    if let Some(obj) = base.as_object() {
        fields.extend(obj.keys().map(|k| (k.as_str(), field(base, k))));
    }
    writeln!(c.out.stdout, "{}", w::render(name, &fields).unwrap()).unwrap();
}
pub fn run(root: &J, c: &mut Context) {
    let mut periodic = w::Periodic::default();
    for step in arr(root, "steps") {
        c.time(step);
        match s(step, "op", "") {
            "table" => {
                let rows: Vec<_> = arr(step, "rows")
                    .iter()
                    .map(|r| w::EgressRow {
                        fmid: i(r, "fmid", 0) as i32,
                        harness: b(r, "harness", false),
                        stream: b(r, "stream", false),
                        offered_bytes: i(r, "offeredBytes", 0),
                        offered_messages: i(r, "offeredMessages", 0),
                        sent_bytes: i(r, "sentBytes", 0),
                        sent_messages: i(r, "sentMessages", 0),
                        coalesced_bytes: i(r, "coalescedBytes", 0),
                        coalesced_messages: i(r, "coalescedMessages", 0),
                        coalesced_frames: i(r, "coalescedFrames", 0),
                        dropped_bytes: i(r, "droppedBytes", 0),
                        dropped_messages: i(r, "droppedMessages", 0),
                        dropped_frames: i(r, "droppedFrames", 0),
                    })
                    .collect();
                writeln!(
                    c.out.stdout,
                    "{}",
                    w::egress_table(if b(step, "empty", false) {
                        None
                    } else {
                        Some(w::EgressWindow {
                            end_utc_ticks: i(step, "ticks", 0),
                            seconds: f(step, "seconds", 5.),
                            rows: &rows,
                        })
                    })
                )
                .unwrap();
            }
            "snapshot" => {
                let sample = w::Snapshot {
                    built: i(step, "built", 0),
                    build_ticks: i(step, "buildTicks", 0),
                    build_allocated: i(step, "buildAllocated", 0),
                    publish_ticks: i(step, "publishTicks", 0),
                    frequency: 1_000_000_000,
                    published: i(step, "published", 0),
                    coalesced: i(step, "coalesced", 0),
                    dropped: i(step, "dropped", 0),
                    failures: i(step, "failures", 0),
                    containers: i(step, "containers", 0),
                    heavy: i(step, "heavy", 0),
                    single: i(step, "single", 0),
                    light: i(step, "light", 0),
                    relative: i(step, "relative", 0),
                    publish_allocated: i(step, "publishAllocated", 0),
                };
                writeln!(c.out.stdout, "{}", w::snapshot_line(sample)).unwrap();
            }
            "reconnect" => {
                if let Some(line) = w::reconnect_line(
                    b(step, "enabled", false),
                    [
                        i(step, "parked", 0),
                        i(step, "resumed", 0),
                        i(step, "expired", 0),
                        i(step, "refused", 0),
                    ],
                    i(step, "current", 0) as usize,
                ) {
                    writeln!(c.out.stdout, "{line}").unwrap();
                }
            }
            "fire" => {
                let counters = allegiance_server::broadcast::events::Counters {
                    sent: i(step, "sent", 0) as u64,
                    hidden: i(step, "hidden", 0) as u64,
                    culled: i(step, "culled", 0) as u64,
                    initial_poses: i(step, "initial", 0) as u64,
                    refresh_poses: i(step, "refresh", 0) as u64,
                };
                writeln!(
                    c.out.stdout,
                    "{}",
                    m::cadence::fire_line(counters, i(step, "never", 0) as u64)
                )
                .unwrap();
            }
            "send" => {
                let workers = arr(step, "workers").len() as i64;
                let peers = arr(step, "peers").len() as i64;
                let common = [
                    ("workers", Field::Integer(workers)),
                    ("peers", Field::Integer(peers)),
                ];
                if let Some(r) = step.get("reliable") {
                    let mut fs: Vec<(String, Field<'_>)> = Vec::new();
                    fs.push(("seconds".into(), field(step, "seconds")));
                    fs.push(("parked".into(), field(r, "parked")));
                    fs.push(("parkedLane".into(), field(r, "parkedLane")));
                    for (name, key) in [("shed", "shed"), ("coalesced", "coalesced")] {
                        for j in 0..4 {
                            fs.push((
                                format!("{name}{j}"),
                                Field::Integer(r[key][j].as_i64().unwrap()),
                            ));
                        }
                    }
                    let refs: Vec<_> = fs.iter().map(|(k, v)| (k.as_str(), *v)).collect();
                    line(c, "reliable", &J::Null, &refs);
                }
                line(c, "send-pool", step, &common);
                for (idx, worker) in arr(step, "workers").iter().enumerate() {
                    line(
                        c,
                        "send-worker",
                        worker,
                        &[("worker", Field::Integer(idx as i64))],
                    );
                }
                for p in arr(step, "peers") {
                    if i(p, "enqueuedBytes", 0) != 0
                        || i(p, "writtenBytes", 0) != 0
                        || i(p, "queuedBytes", 0) != 0
                    {
                        line(c, "send-peer", p, &[]);
                    }
                }
                if b(step, "collapsed", false) {
                    line(c, "send-stall", step, &common);
                }
                let ct = &step["counters"];
                line(c, "server-counters", ct, &[]);
            }
            "egress" => {
                let rows: Vec<_> = arr(step, "rows")
                    .iter()
                    .map(|r| w::EgressRow {
                        fmid: i(r, "fmid", 0) as i32,
                        harness: b(r, "harness", false),
                        stream: b(r, "stream", false),
                        offered_bytes: i(r, "offeredBytes", 0),
                        offered_messages: i(r, "offeredMessages", 0),
                        sent_bytes: i(r, "sentBytes", 0),
                        sent_messages: i(r, "sentMessages", 0),
                        coalesced_bytes: i(r, "coalescedBytes", 0),
                        coalesced_messages: i(r, "coalescedMessages", 0),
                        coalesced_frames: i(r, "coalescedFrames", 0),
                        dropped_bytes: i(r, "droppedBytes", 0),
                        dropped_messages: i(r, "droppedMessages", 0),
                        dropped_frames: i(r, "droppedFrames", 0),
                    })
                    .collect();
                writeln!(
                    c.out.stdout,
                    "{}",
                    w::egress_summary(f(step, "seconds", 5.), &rows)
                )
                .unwrap();
            }
            "transport" => {
                for p in arr(step, "protocols") {
                    let disconnects = p["disconnects"]
                        .as_object()
                        .unwrap()
                        .iter()
                        .map(|(k, v)| format!("{k}:{}", v.as_i64().unwrap()))
                        .collect::<Vec<_>>()
                        .join(",");
                    line(
                        c,
                        "transport-egress",
                        p,
                        &[
                            ("seconds", field(step, "seconds")),
                            ("disconnects", Field::Text(&disconnects)),
                        ],
                    );
                }
            }
            "payload" => {
                let line = periodic.payload(w::Payload {
                    bytes: i(step, "bytes", 0),
                    packets: i(step, "packets", 0),
                    enqueued: i(step, "enqueued", 0),
                    written: i(step, "written", 0),
                    peers: i(step, "peers", 0),
                    seconds: f(step, "seconds", 5.),
                    gc: std::array::from_fn(|j| step["gc"][j].as_i64().unwrap()),
                    allocated: i(step, "allocated", 0),
                    log_drops: i(step, "logDrops", 0),
                });
                writeln!(c.out.stdout, "{line}").unwrap();
            }
            "tidi" => line(
                c,
                "tidi",
                step,
                &[("costMs", Field::Number(f(step, "cost", 0.) * 1000.))],
            ),
            "queue" => {
                if i(step, "peers", 0) != 0 {
                    line(
                        c,
                        "p634-queue",
                        step,
                        &[
                            ("maxOrderedPending", field(step, "ordered")),
                            ("maxStreamPending", field(step, "stream")),
                            ("maxQueuedBytes", field(step, "maxBytes")),
                            ("totalQueuedBytes", field(step, "totalBytes")),
                            ("maxOldestGuaranteedMs", field(step, "oldest")),
                        ],
                    );
                }
            }
            "health" => {
                if let Some(line) = periodic.health(
                    i(step, "buffered", 0),
                    i(step, "drained", 0),
                    i(step, "deferred", 0),
                    i(step, "wouldBlock", 0),
                ) {
                    writeln!(c.out.stdout, "{line}").unwrap();
                }
            }
            _ => panic!("window op"),
        }
    }
}
