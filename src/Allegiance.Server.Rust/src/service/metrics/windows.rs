//! Window layouts: P604b/P619/P634/P646/P661/P813d/P866/P907.
//! `Server.Egress.cs:18-111`, `Server.Timescale.cs:186-229`,
//! `Server.Broadcast.cs:595-627`. Runtime/transport facts stay with their owners.
use super::number as n;
use std::fmt::Write as _;

#[derive(Clone, Copy)]
pub enum Field<'a> {
    Integer(i64),
    Unsigned(u64),
    Number(f64),
    Text(&'a str),
    Bool(bool),
}
/// Named window schema. Supplying an absent field is an error, never a silently
/// shifted CSV field. Host code passes facts, not preformatted fragments.
pub fn render(name: &str, fields: &[(&str, Field<'_>)]) -> Result<String, String> {
    let template = match name {
        "server-counters" => {
            "[server-counters] cTimeouts={timeouts} cTimeoutsPerSecond={timeoutsPerSecond:0.000} cPacketsOut={packets} cPacketsOutPerSecond={packetsPerSecond:0.000} cBytesOut={bytes} cBytesOutPerSecond={bytesPerSecond:0.000}"
        }
        "transport-egress" => {
            "[transport-egress] windowSecs={seconds:0.000} protocol={protocol} sends={sends} bytes={bytes} drops={drops} droppedBytes={droppedBytes} queueBytesHighWater={queueBytesHighWater} queueEntriesHighWater={queueEntriesHighWater} disconnects={disconnects}"
        }
        "send-pool" => {
            "[send-pool] windowSecs={seconds:0.000} workers={workers} peers={peers} enqueuedBytes={enqueuedBytes} writtenBytes={writtenBytes} queuedBytes={queuedBytes} queueGrowthBytes={queueGrowthBytes}"
        }
        "send-worker" => {
            "[send-worker] worker={worker} state={state} writeCalls={writeCalls} busyWriteMs={busyWriteMs:0.###} longestWriteMs={longestWriteMs:0.###} currentWriteMs={currentWriteMs:0.###}"
        }
        "send-peer" => {
            "[send-peer] peer={peer} enqueuedBytes={enqueuedBytes} writtenBytes={writtenBytes} queuedBytes={queuedBytes} noProgressMs={noProgressMs} inflightBytes={inflightBytes} supersededFrames={supersededFrames} pollBlocked={pollBlocked}"
        }
        "send-stall" => {
            "[send-stall] windowSecs={seconds:0.000} enqueuedBytes={enqueuedBytes} writtenBytes={writtenBytes} queuedBytes={queuedBytes} queueGrowthBytes={queueGrowthBytes} workers={workers} peers={peers}"
        }
        "reliable" => {
            "[reliable] windowSecs={seconds:0.000} oneShotParked={parked} oneShotParkedLane={parkedLane} shed=[oneShot={shed0} relStream={shed1} bestStream={shed2} bestOrdered={shed3}] coalesced=[oneShot={coalesced0} relStream={coalesced1} bestStream={coalesced2} bestOrdered={coalesced3}]"
        }
        "tidi" => "[tidi] scale={scale:0.####} cost={costMs:0.#}ms mode={mode}",
        "p634-queue" => {
            "[p634-queue] peers={peers} maxOrderedPending={maxOrderedPending} maxStreamPending={maxStreamPending} maxQueuedBytes={maxQueuedBytes} totalQueuedBytes={totalQueuedBytes} maxOldestGuaranteedMs={maxOldestGuaranteedMs}"
        }
        "p646" => {
            "[p646] drained=+{drained} deferred=+{deferred} wouldBlockCatches=+{wouldBlockCatches}"
        }
        "egress" => {
            "[egress] window: payloadOfferedBytes={payloadOfferedBytes} packetsOffered={packetsOffered} enqueuedBytes={enqueuedBytes} writtenBytes={writtenBytes} peers={peers} windowSecs={seconds:0.###} enqueued-per-peer-bps={enqueuedPerPeerBps:0.0} written-per-peer-bps={writtenPerPeerBps:0.0} gc={{gen0={gen0},gen1={gen1},gen2={gen2}}} allocMB={allocMb:0.##} logDrops={logDrops}"
        }
        _ => return Err(format!("unknown telemetry window {name}")),
    };
    let mut out = String::new();
    let mut rest = template;
    while !rest.is_empty() {
        if let Some(s) = rest.strip_prefix("{{") {
            out.push('{');
            rest = s;
            continue;
        }
        if let Some(s) = rest.strip_prefix("}}") {
            out.push('}');
            rest = s;
            continue;
        }
        if let Some(s) = rest.strip_prefix('{') {
            let (token, tail) = s.split_once('}').expect("static schema");
            let (key, format) = token.split_once(':').unwrap_or((token, ""));
            let value = fields
                .iter()
                .find(|(k, _)| *k == key)
                .ok_or_else(|| format!("{name}: missing field {key}"))?
                .1;
            match (value, format) {
                (Field::Number(v), f) if !f.is_empty() => {
                    let places = f.split_once('.').map_or(0, |(_, s)| s.len());
                    out.push_str(&n(v, places, f.contains('#')));
                }
                (Field::Number(v), _) => out.push_str(&super::json::float(v)),
                (Field::Integer(v), f) if !f.is_empty() => {
                    let places = f.split_once('.').map_or(0, |(_, s)| s.len());
                    out.push_str(&n(v as f64, places, f.contains('#')));
                }
                (Field::Integer(v), _) => write!(out, "{v}").expect("string"),
                (Field::Unsigned(v), _) => write!(out, "{v}").expect("string"),
                (Field::Bool(v), _) => out.push_str(if v { "True" } else { "False" }),
                (Field::Text(v), _) => out.push_str(v),
            }
            rest = tail;
        } else {
            let ch = rest.chars().next().expect("nonempty");
            out.push(ch);
            rest = &rest[ch.len_utf8()..];
        }
    }
    Ok(out)
}
#[derive(Clone, Debug, Default)]
pub struct EgressRow {
    pub fmid: i32,
    pub harness: bool,
    pub stream: bool,
    pub offered_bytes: i64,
    pub offered_messages: i64,
    pub sent_bytes: i64,
    pub sent_messages: i64,
    pub coalesced_bytes: i64,
    pub coalesced_messages: i64,
    pub coalesced_frames: i64,
    pub dropped_bytes: i64,
    pub dropped_messages: i64,
    pub dropped_frames: i64,
}
pub const OVERHEAD_FMID: i32 = 65536;
/// P661: group by numeric message id, keep overhead in the denominator, stable
/// byte-descending/id-ascending top 10. C# FormatEgressSummary:86-111.
pub fn egress_summary(seconds: f64, rows: &[EgressRow]) -> String {
    let offered: i64 = rows.iter().map(|r| r.offered_bytes).sum();
    let sent: i64 = rows.iter().map(|r| r.sent_bytes).sum();
    let coalesced: i64 = rows.iter().map(|r| r.coalesced_bytes).sum();
    let dropped: i64 = rows.iter().map(|r| r.dropped_bytes).sum();
    let overhead: i64 = rows
        .iter()
        .filter(|r| r.fmid == OVERHEAD_FMID)
        .map(|r| r.sent_bytes)
        .sum();
    let splits = [false, true]
        .into_iter()
        .flat_map(|harness| {
            [false, true]
                .into_iter()
                .map(move |stream| (harness, stream))
        })
        .map(|(h, s)| {
            format!(
                "{}/{}={}",
                if h { "harness" } else { "human" },
                if s { "stream" } else { "ordered" },
                rows.iter()
                    .filter(|r| r.harness == h && r.stream == s)
                    .map(|r| r.sent_bytes)
                    .sum::<i64>()
            )
        })
        .collect::<Vec<_>>()
        .join(",");
    let mut grouped = std::collections::BTreeMap::<i32, EgressRow>::new();
    for r in rows.iter().filter(|r| r.fmid != OVERHEAD_FMID) {
        let g = grouped.entry(r.fmid).or_insert_with(|| EgressRow {
            fmid: r.fmid,
            ..EgressRow::default()
        });
        g.offered_bytes += r.offered_bytes;
        g.offered_messages += r.offered_messages;
        g.sent_bytes += r.sent_bytes;
        g.sent_messages += r.sent_messages;
        g.coalesced_frames += r.coalesced_frames;
        g.dropped_frames += r.dropped_frames;
    }
    let mut sent_rows: Vec<_> = grouped.values().filter(|r| r.sent_bytes > 0).collect();
    sent_rows.sort_by_key(|r| (std::cmp::Reverse(r.sent_bytes), r.fmid));
    let mut offered_rows: Vec<_> = grouped.values().filter(|r| r.offered_bytes > 0).collect();
    offered_rows.sort_by_key(|r| (std::cmp::Reverse(r.offered_bytes), r.fmid));
    let secs = seconds.max(1e-9);
    let top_sent = sent_rows
        .into_iter()
        .take(10)
        .map(|r| {
            format!(
                "{}:{} bytes={} pct={} msgs/s={} avg={} coalescedFrames={} droppedFrames={}",
                r.fmid,
                egress_type_name(r.fmid),
                r.sent_bytes,
                n(
                    if sent > 0 {
                        100. * r.sent_bytes as f64 / sent as f64
                    } else {
                        0.
                    },
                    1,
                    false
                ),
                n(r.sent_messages as f64 / secs, 1, false),
                n(
                    if r.sent_messages > 0 {
                        r.sent_bytes as f64 / r.sent_messages as f64
                    } else {
                        0.
                    },
                    1,
                    false
                ),
                r.coalesced_frames,
                r.dropped_frames
            )
        })
        .collect::<Vec<_>>()
        .join(";");
    let top_offered = offered_rows
        .into_iter()
        .take(10)
        .map(|r| {
            format!(
                "{} bytes={} pct={} msgs/s={} avg={}",
                r.fmid,
                r.offered_bytes,
                n(
                    if offered > 0 {
                        100. * r.offered_bytes as f64 / offered as f64
                    } else {
                        0.
                    },
                    1,
                    false
                ),
                n(r.offered_messages as f64 / secs, 1, false),
                n(
                    if r.offered_messages > 0 {
                        r.offered_bytes as f64 / r.offered_messages as f64
                    } else {
                        0.
                    },
                    1,
                    false
                )
            )
        })
        .collect::<Vec<_>>()
        .join(";");
    format!(
        "[egress-by-type] windowSecs={} offeredBytes={offered} sentBytes={sent} coalescedBytes={coalesced} droppedBytes={dropped} overheadSentBytes={overhead} sentScope=socket-accepted-including-framing offeredScope=enqueued-including-framing sentSplit=[{splits}] topSent=[{top_sent}] topOffered=[{top_offered}]",
        n(seconds, 3, false)
    )
}
fn egress_type_name(id: i32) -> &'static str {
    match id {
        2 => "FM_S_LOGONACK",
        7 => "FM_S_SET_CLUSTER",
        20 => "FM_S_SHIP_DELETE",
        26 => "FM_S_EXPORT",
        38 => "FM_S_MISSIONDEF",
        65 => "FM_S_BUCKET_STATUS",
        57 => "FM_S_STATIONS_UPDATE",
        78 => "FM_S_SINGLE_SHIP_UPDATE",
        90 => "FM_S_SHIP_STATUS",
        92 => "FM_S_PROBES_UPDATE",
        95 => "FM_S_JOINED_MISSION",
        175 => "FM_S_LIGHT_SHIPS_UPDATE",
        176 => "FM_S_HEAVY_SHIPS_UPDATE",
        179 => "FM_S_ASTEROIDS_UPDATE",
        211 => "SideRoster",
        214 => "ClusterWarningUpdate",
        853 => "MineStrength",
        991 => "TimescaleUpdate",
        _ => "fmid",
    }
}

/// Contiguous window endpoints, C# Server.Broadcast.cs:595-623 and
/// Server.Timescale.cs:213-229. All deltas include events between reports.
#[derive(Default)]
pub struct Periodic {
    gc: [i64; 3],
    allocated: i64,
    dropped: i64,
    health: [i64; 3],
}
#[derive(Clone, Copy, Default)]
pub struct Payload {
    pub bytes: i64,
    pub packets: i64,
    pub enqueued: i64,
    pub written: i64,
    pub peers: i64,
    pub seconds: f64,
    pub gc: [i64; 3],
    pub allocated: i64,
    pub log_drops: i64,
}
impl Periodic {
    pub fn payload(&mut self, s: Payload) -> String {
        let out = render(
            "egress",
            &[
                ("payloadOfferedBytes", Field::Integer(s.bytes)),
                ("packetsOffered", Field::Integer(s.packets)),
                ("enqueuedBytes", Field::Integer(s.enqueued)),
                ("writtenBytes", Field::Integer(s.written)),
                ("peers", Field::Integer(s.peers)),
                ("seconds", Field::Number(s.seconds)),
                (
                    "enqueuedPerPeerBps",
                    Field::Number(if s.peers > 0 {
                        s.enqueued as f64 / s.seconds / s.peers as f64
                    } else {
                        0.
                    }),
                ),
                (
                    "writtenPerPeerBps",
                    Field::Number(if s.peers > 0 {
                        s.written as f64 / s.seconds / s.peers as f64
                    } else {
                        0.
                    }),
                ),
                ("gen0", Field::Integer(s.gc[0] - self.gc[0])),
                ("gen1", Field::Integer(s.gc[1] - self.gc[1])),
                ("gen2", Field::Integer(s.gc[2] - self.gc[2])),
                (
                    "allocMb",
                    Field::Number((s.allocated - self.allocated) as f64 / 1048576.),
                ),
                ("logDrops", Field::Integer(s.log_drops - self.dropped)),
            ],
        )
        .expect("fixed fields");
        self.gc = s.gc;
        self.allocated = s.allocated;
        self.dropped = s.log_drops;
        out
    }
    pub fn health(
        &mut self,
        buffered: i64,
        drained: i64,
        deferred: i64,
        would_block: i64,
    ) -> Option<String> {
        if buffered == 0 && drained == 0 {
            return None;
        }
        let now = [drained, deferred, would_block];
        let out = render(
            "p646",
            &[
                ("drained", Field::Integer(now[0] - self.health[0])),
                ("deferred", Field::Integer(now[1] - self.health[1])),
                ("wouldBlockCatches", Field::Integer(now[2] - self.health[2])),
            ],
        )
        .expect("fixed fields");
        self.health = now;
        Some(out)
    }
}

/// P608/P788/P813 publication counters are lifetime totals. Timing inputs are
/// observations from the publisher owner; H71 owns their budget instrumentation.
#[derive(Clone, Copy, Debug, Default)]
pub struct Snapshot {
    pub built: i64,
    pub build_ticks: i64,
    pub build_allocated: i64,
    pub publish_ticks: i64,
    pub frequency: i64,
    pub published: i64,
    pub coalesced: i64,
    pub dropped: i64,
    pub failures: i64,
    pub containers: i64,
    pub heavy: i64,
    pub single: i64,
    pub light: i64,
    pub relative: i64,
    pub publish_allocated: i64,
}
pub fn snapshot_line(s: Snapshot) -> String {
    format!(
        "[broadcast-snapshot] built={} buildMeanMs={} buildBytesPerTick={} publishMeanMs={} published={} coalesced={} droppedStreams={} failures={} containers={} heavyEncodes={} singleEncodes={} lightEncodes={} relativePositions={} publishAllocatedBytes={}",
        s.built,
        n(
            s.build_ticks as f64 * 1000. / s.frequency as f64 / s.built.max(1) as f64,
            3,
            true
        ),
        s.build_allocated / s.built.max(1),
        n(
            s.publish_ticks as f64 * 1000. / s.frequency as f64 / s.published.max(1) as f64,
            3,
            true
        ),
        s.published,
        s.coalesced,
        s.dropped,
        s.failures,
        s.containers,
        s.heavy,
        s.single,
        s.light,
        s.relative,
        s.publish_allocated
    )
}
pub fn reconnect_line(enabled: bool, totals: [i64; 4], parked: usize) -> Option<String> {
    enabled.then(||format!("[reconnect-summary] window: parkedTotal={} resumedTotal={} expiredTotal={} refusedTotal={} currentlyParked={parked}",totals[0],totals[1],totals[2],totals[3]))
}

/// P661 admin egress dump: a read-only last-window snapshot. Timestamp precision
/// matches DateTimeOffset (100ns); row bytes are not drained by an admin read.
pub struct EgressWindow<'a> {
    pub end_utc_ticks: i64,
    pub seconds: f64,
    pub rows: &'a [EgressRow],
}
pub fn egress_table(window: Option<EgressWindow<'_>>) -> String {
    let Some(w) = window else {
        return "[egress-by-type-table] no completed window; enable profiler and wait one report interval".into();
    };
    use super::json::Value as J;
    let rows = J::Array(
        w.rows
            .iter()
            .map(|r| {
                J::Object(vec![
                    ("fmid".into(), J::Int(r.fmid as i64)),
                    (
                        "peerKind".into(),
                        J::from(if r.harness { "harness" } else { "human" }),
                    ),
                    (
                        "lane".into(),
                        J::from(if r.stream { "stream" } else { "ordered" }),
                    ),
                    ("offeredBytes".into(), J::Int(r.offered_bytes)),
                    ("offeredMessages".into(), J::Int(r.offered_messages)),
                    ("sentBytes".into(), J::Int(r.sent_bytes)),
                    ("sentMessages".into(), J::Int(r.sent_messages)),
                    ("coalescedBytes".into(), J::Int(r.coalesced_bytes)),
                    ("coalescedMessages".into(), J::Int(r.coalesced_messages)),
                    ("coalescedFrames".into(), J::Int(r.coalesced_frames)),
                    ("droppedBytes".into(), J::Int(r.dropped_bytes)),
                    ("droppedMessages".into(), J::Int(r.dropped_messages)),
                    ("droppedFrames".into(), J::Int(r.dropped_frames)),
                ])
            })
            .collect(),
    );
    format!(
        "[egress-by-type-table] {{\"windowEndUtc\":{},\"windowSeconds\":{},\"rows\":{}}}",
        super::json::utc_ticks(w.end_utc_ticks),
        super::json::float(w.seconds),
        rows.text()
    )
}
