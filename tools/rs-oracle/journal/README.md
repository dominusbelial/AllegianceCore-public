# tools/rs-oracle/journal — C# tick-input journal (RS-H02)

A binary, self-describing tape of **what the C# server admitted and selected each
drain, in what order**, and the replay that proves a second C# process reproduces
that selected stream byte for byte. This is the input half of the differential
proof in `docs/plans/RUST_SERVER_PLAN.md` §4 ("Tick journal"): the oracle decides
admission and ordering, the tape freezes it, and every later row (Rust ingress
RS-H26, clocks/RNG RS-H03, state/offers RS-H04, the multi-stage runner RS-H05)
compares against it.

* **Format version:** `1` (this file). A field layout change bumps
  `InboundJournal.FormatVersion` and adds `schema.v2.json`; readers refuse an
  unknown version instead of guessing.
* **Writer (production):** `src/Allegiance.Server/InboundJournal.cs`, attached to
  `ServerHost.Journal`. Off by default.
* **Reader + replay driver:** `tools/rs-oracle/journal-replay/` (project
  `tools/rs-oracle/journal-replay.csproj`, built by `tools/build-tools.sh`).
* **Machine-readable schema:** `schema.v1.json` (field names, widths, order,
  record kinds, enum values).

## Enabling the recorder (default off)

```jsonc
// server.json
"journal": { "enabled": true, "path": "inbound-journal.alj" }
```

| Switch | Values |
|---|---|
| `journal.enabled` / `journal.path` | config property (`src/Allegiance.Server/ServerConfig.cs:1141`) |
| `ALLEGIANCE_INBOUND_JOURNAL` | `1`/`true`/`on` → `inbound-journal.alj` in the working dir; `0`/`false`/`off` → off; any other value → that path |

Boot prints `[boot] inbound journal = on -> '<path>' (RS-H02; config <digest8>)`;
a tape that cannot be opened logs the reason and leaves the server running with
the recorder off. The tape is flushed at every tick end and closed in
`Server.Shutdown` (`src/Allegiance.Server/Server.Lifecycle.cs:2817`).

### Cost when off

One `_journal is null` test on a readonly field per event, before any record work
(`ServerHost.cs:2412`, `:2462`, `:2539`, `:2567`). No allocation, no lock, no
delegate, no virtual dispatch; `Journal` defaults to null. When **on**, arrivals
serialize on the journal's gate so the recorded ordinal equals the queue order —
that serialization is the only behaviour-visible effect, and it is limited to the
opt-in recorder.

## File layout

```
header
record*            // length-delimited, concatenated until EOF
```

All integers are **little-endian**. `u8/u16/u32/u64` are unsigned; `i64` is the
same 8 bytes read as signed. Strings are `u16 byteLength` + UTF-8 bytes (a name is
capped at 4 KiB by the transport greet; no NUL terminator). `flags` bit values are
fixed by the schema.

### Header (fixed, before the first record)

| Field | Type | Value and C# source |
|---|---|---|
| `magic` | 4 B | ASCII `ALJ1` (`InboundJournal.cs:46`) |
| `format_version` | u16 | `1` (`InboundJournal.cs:45`) |
| `flags` | u16 | bit 0 set = `ServerHost.ReceiveDecouple` (`ServerHost.cs:66`, resolved at `Server.Lifecycle.cs:861-864`) |
| `oracle_sha_len` | u8 | byte length of the oracle string |
| `oracle_sha` | bytes | the build's informational version (SDK stamps `<version>+<commit>`), `InboundJournal.BuildVersion` |
| `config_digest_len` | u32 | always 32 |
| `config_digest` | 32 B | SHA-256 of `ServerHost.JournalConfig(decouple)` (`ServerHost.cs:205-215`): format version, decoder mode, per-peer byte cap, per-event overhead, per-peer queued-event cap (the drain budget and fair share are per tick, in `TickBegin`) |

The peer/transport map is record kind `1` (one row per join), not a header table:
peers are only known when they join. The replay refuses a tape whose
`config_digest` differs from its own host's (loudly, before any record compare),
and warns when `oracle_sha` differs.

### Record framing

`u32 payload_bytes` (payload length, excluding the 4-byte length and the 2-byte
kind) `u16 kind` `payload`. Records are written whole: a record never spans a
buffer flush, and a record that cannot fit the remaining byte budget is dropped
and the tape ends with `0x00ff Stop` (the reader treats bytes after `Stop` as
absent).

## Records (v1)

Every "C# source" below is the line that **decides** the field; the native cite is
the rule that line ports (native tree `FreeAllegiance/Allegiance`).

### `0x0001` PeerJoin — the peer/transport map entry

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | drain segment the join was recorded in (see "Segment" below) |
| `peer` | u32 | connection id (`ServerHost.cs:2297`, `OnPeerJoined`) |
| `ordinal` | u64 | queue ordinal (arrival order under the gate, `InboundJournal.cs:204-244`) |
| `transport` | u8 | 0 unknown, 1 TCP, 2 UDP, 3 WS — from `PeerOriginProbe` (`ServerHost.cs:74-77`); the site callback itself carries no transport (native `DPN_MSGID_CREATE_PLAYER`, `_Utility/Messages.cpp:262-272`) |
| `source` | string | peer source address; empty when no probe is installed (port-only enrichment, filled by RS-H26/H30) |
| `name` | string | greet name (`ServerHost.cs:2295`) |

### `0x0002` PeerLeave

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | segment |
| `peer` | u32 | `ServerHost.cs:2328/2331` |
| `ordinal` | u64 | queue ordinal — a leave stays behind that peer's receives (P646b, `ServerHost.cs:2385-2400`) |

Native: `_Utility/Messages.cpp:278-281` (destroy-player pushed under the list lock;
applied on the game thread).

### `0x0003` SessionLost

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | segment |
| `ordinal` | u64 | queue ordinal (`ServerHost.cs:2333-2334`) |

Native: `_Utility/Messages.cpp:290-296`.

### `0x0004` Packet — one inbound frame with its reservation outcome

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | segment the arrival was recorded in |
| `peer` | u32 | sender connection id |
| `ordinal` | u64 | queue ordinal; `0xFFFFFFFFFFFFFFFF` = the frame never entered the queue (refused) |
| `reservation` | u8 | 0 queued (reservation held), 1 refused by the per-peer byte budget, 2 refused by the per-peer un-handled-event cap (`ServerHost.cs:2393`, `:2403`) |
| `charge` | u32 | bytes reserved = `data.Length + PerEventOverheadBytes` (`ServerHost.cs:2389`; P315/P1023) |
| `body_kind` | u8 | 0 owned body (`OnReceiveOwned`, P1101), 1 borrowed span (`OnReceive`) |
| `body_len` | u32 | frame length in bytes |
| `body` | bytes | the complete framed packet exactly as admitted (CRC included) |

The body is copied inside the recorder's gate before the transport thread returns,
so a borrowed producer that overwrites its span cannot corrupt the tape (native
copies the DirectPlay buffer for the same reason: `_Utility/Messages.cpp:305-315`).

**Disposition.** `accepted` = reservation `0` and the ordinal appears in the same
segment's `Drain.selected`; `deferred` = reservation `0` and the ordinal appears in
`Drain.carry`; `refused` = reservations 1/2. The replay derives all three and
checks them.

### `0x0030` TickBegin — the drain boundary

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | drain segment (1-based; 0 = arrivals recorded before the first drain) |
| `ready_through` | i64 | predecode-ready cutoff (`ServerHost.cs:2447`, `Volatile.Read(ref _decodeSequence)`) |
| `budget` | u64 | per-tick event budget used this drain (`DrainBudgetEvents`, `ServerHost.cs:171`) |
| `fair_share` | u32 | per-peer cap used this drain (`DrainFairShareEvents`, `ServerHost.cs:172`) |
| `snapshot` | u32 | events present in the shared queue at the boundary (`ServerHost.cs:2461-2464`) — the replay injects exactly this many queued events for the segment |

The snapshot is taken under the recorder's ordinal gate, so every event counted in
it was recorded earlier and every later arrival carries the next segment: the tape
and the replay agree on the drain boundary without a wall-clock window.

### `0x0031` Drain — selected order + carry-over (written before any handler runs)

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | segment |
| `selected_count` | u32 | events handled by this drain |
| `selected[]` | entries | the exact service order after `selected.Sort((peer, seq))` (`ServerHost.cs:2534-2536`, hook `:2539`) |
| `lane_count` | u32 | peers still holding carried-over work |
| `lanes[]` | (peer u32, count u32, entries) | lanes in rotation order (`_pendingOrder`), events in per-peer FIFO order (`ServerHost.cs:2400-2430`) |

An **entry** is `kind u8` (0 receive, 1 join, 2 leave, 3 session-lost) `peer u32`
`ordinal u64`. A receive's bytes are not duplicated here: the replay resolves the
ordinal to the packet record it fed, so the comparison is still byte for byte over
the full body. Entries that are not receives carry ordinal 0. The **per-lane
sequence** of a receive is its entry index inside its lane (the recorded FIFO order,
which is the `Sequence` field of the host's selection tuple,
`ServerHost.cs:2454-2476`); the ordinal is the global arrival order across peers.

Written before `HandleDrainedEvent` runs, so handler side effects and a nested
drain (a callback that drains again) cannot reorder the recorded selection; a
nested drain appears as its own segment immediately after.

### `0x0032` TickEnd — end-of-drain marker

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | segment |
| `selected` | u32 | events handled (`ServerHost.cs:2567-2568`) |
| `deferred` | u32 | events left in lanes (`ServerHost.cs:2560-2563`, phase 3) |
| `drained_total` | u64 | cumulative `EventsDrained` |
| `deferred_total` | u64 | cumulative `EventsDeferred` |
| `empty` | u8 | 1 = this drain handled and carried nothing (an **empty final drain** is a `TickEnd` with `empty = 1`) |

Every drain writes one, including drains with no events, so a replay can tell "no
drain happened" from "a drain selected nothing". The tape is flushed here.

### `0x0040` AdmissionParam — an explicit runtime change of an admission limit

| Field | Type | Meaning |
|---|---|---|
| `tick` | u64 | segment |
| `name` | string | `drainBudget` / `fairShare` |
| `from`, `to` | i64 | previous, new value |

No production caller in RS-H02: every drain's limits already ride in its
`TickBegin`. Reserved for the RS-H65 admin row and for harnesses that change the
limits mid-run.

### `0x0041` AdmissionTimeout — a timeout that removes a peer from admission

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | segment |
| `peer` | u32 | the peer closed |
| `deadline_seconds` | u64 | configured deadline (`Server.Lifecycle.cs:2204-2219`, pre-logon sweep; the close then raises the peer's leave record) |

### `0x00ff` Stop

`u64 bytes_flushed` — the tape hit its byte budget (`InboundJournal.cs` `Stop`);
no record follows. Readers stop at this kind.

## Extension points for RS-H03 (time/RNG) and RS-H04 (state/offers)

Typed writers already exist in `InboundJournal.cs`; RS-H02 emits none of them. A
later row attaches at its own site and does not change this layout.

| Kind | Record | Fields |
|---|---|---|
| `0x0100` | TimeSample | `tick u64`, `monotonic_ns i64`, `utc_ticks i64`, `sim_seconds u64`*, `dt_seconds u64`*, `time_scale u64`* (*raw IEEE-754 f64 bit patterns) |
| `0x0101` | RngDraw | `tick u64`, `stream u16`, `ordinal u64`, `operation u32`, `arguments u64`, `result_bits u64` |
| `0x0200` | StateHash | `tick u64`, `stage u8`, `hash u64 × 4` (256-bit canonical, versioned by the hashing row) |
| `0x0201` | OfferHash | `tick u64`, `stage u8`, `peer u32`, `hash u64 × 4` |

## Replay contract

`journal-replay verify <tape>` re-drives the real `ServerHost` admission and drain
code from the tape and compares, per segment:

1. **Selected stream, byte for byte and in order** — peer, event kind and the full
   body bytes of every selected receive (resolved through the ordinal to the body
   the replay fed), against `Drain.selected`.
2. **Carry-over** — every lane's peer and FIFO entries (`PendingLaneSnapshot`),
   against `Drain.carry`.
3. **Reservation charges** — each packet's `charge == body_len +
   PerEventOverheadBytes`, the recorded `reservation` outcome reproduced by
   admission (refused frames are injected at the end of their segment, where the
   accounting is at its maximum, and must be refused there), and every peer's
   reserved bytes back to 0 once its events are handled (`BufferedBytesForPeer`).
4. **Counts and the empty marker** — `TickEnd.selected/deferred/empty` against the
   host's return value, `EventsDeferred` delta and the lane snapshot.
5. **Consumption** — every queued ordinal fed exactly once and, after the last
   segment, both the queue and every lane empty.

The first disagreement stops the run and reports `tick`, `field`
(e.g. `selected[2].body`, `carry[1].peer`, `tick.events`, `refused[0]`), and the
expected/actual values. A reordered record moves a body earlier, a dropped record
leaves a segment short of its snapshot, and both fail at the segment they broke.

**Known limit — the predecode cutoff.** The replay injects every frame *ready*
(`TickBegin.ready_through` is recorded for the diagnostics, not re-injected). A
tape recorded with `receive.decouple` where a frame was still decoding at a drain
boundary — deferred by `ReadySequence > readyThrough` — therefore replays as if it
were ready and reports a selection mismatch at that segment. Reproducing that
cutoff (a pending-until-sequence seam, and per-packet ready sequence) is the
ingress row RS-H26, which owns predecode and the tick cutoff; RS-H05's runner
consumes its tape. Synchronous decode (the tests, a recorder-off tape) is exact.

```sh
dotnet build tools/rs-oracle/journal-replay.csproj
dotnet run --project tools/rs-oracle/journal-replay.csproj -- verify <tape> [--json]
dotnet run --project tools/rs-oracle/journal-replay.csproj -- dump <tape>
```

## Tests

`tests/Allegiance.Core.Tests/Transport/RSH02JournalTests.cs` records with the real
`ServerHost`, replays through the same code and asserts equality for the P1101
owned and borrowed bodies, deferral across two ticks and an empty final drain; it
also proves the off path's cost and that one reordered/dropped record fails at the
right tick/field. The replay engine it uses is
`tools/rs-oracle/journal-replay/Replay.cs`, compiled into the test project with
`<Compile Include>` (the P895 fixture pattern), so the test and the CLI run the
same code.

## Everything here is synthetic

The tests use four literal captured frame bodies (P1101's) and synthetic peer ids.
No artwork, account, credential or private-corpus byte is in a tape, the reader or
the tests.
