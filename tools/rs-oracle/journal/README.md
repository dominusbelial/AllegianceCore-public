# tools/rs-oracle/journal — C# tick-input journal (RS-H02)

A binary, self-describing tape of **what the C# server admitted and selected each
drain, in what order**, and the replay that proves a second C# process reproduces
that selected stream byte for byte. This is the input half of the differential
proof in `docs/plans/RUST_SERVER_PLAN.md` §4 ("Tick journal"): the oracle decides
admission and ordering, the tape freezes it, and every later row (Rust ingress
RS-H26, clocks/RNG RS-H03, state/offers RS-H04, the multi-stage runner RS-H05)
compares against it.

* **Format version:** `3` (this file; RS-H05). v2 changed only the two extension
  kinds reserved in v1 — `TimeSample` (0x0100) and `RngDraw` (0x0101) now carry a
  numeric **site id**, and `TimeSample` carries its clock **source** instead of five
  fixed fields. v3 adds the RS-H05 injected-external records (`LateReady` 0x0005,
  `ConsoleCommand` 0x0300, `HttpExchange` 0x0301, `WriterProgress` 0x0302,
  `CompletionBarrier` 0x0303, `TimerFire` 0x0304, `Cancellation` 0x0305). Every
  v1/v2 record keeps its layout byte for byte. The reader accepts 1, 2 and 3 and
  refuses any other version instead of guessing; `schema.v1.json` and
  `schema.v2.json` are kept frozen, `schema.v3.json` is the current layout.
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

Boot prints `[boot] inbound journal = on -> '<path>' (RS-H02; config <digest8>)` and,
when the tape is installed, `[boot] time/RNG tape = on (RS-H03; ...)` — the time and
RNG records ride this same switch and this same file (no second env var);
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
| `magic` | 4 B | ASCII `ALJ1` (`InboundJournal.cs:50`) |
| `format_version` | u16 | `2` (`InboundJournal.cs:49`) |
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

## `0x0100` TimeSample — one clock read (RS-H03)

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | drain segment the sample was taken in (`InboundJournal._segment`) |
| `source` | u8 | 0 monotonic ticks (`Stopwatch.GetTimestamp`), 1 UTC ticks, 2 sim dt seconds (f64 bits), 3 time scale (f64 bits), 4 monotonic milliseconds (`Environment.TickCount64`) — `Determinism/TimeSources.cs` |
| `site` | u16 | `TapeSites` value = that caller's `site_code` in `tools/rs-oracle/tapes/sites.csv` |
| `value_bits` | i64 | the raw value the site read (clock ticks, or the IEEE-754 binary64 pattern for sources 2/3) |

Producers: `TapeClock.Monotonic/MonotonicSeconds/UtcTicks/MillisecondCount` (a real
read, recorded) and `TapeClock.Sample/SampleLong` (a value the site computed —
sim dt, time scale, the time-dilation wall delta). With no recorder installed the
clock source is `null` and each helper is master's own OS read plus one null test;
nothing is written. The monotonic-tick reads port the reference engine's tick clock
(`FedSrv/FedSrv.CPP` main loop); the sim dt/time scale pair is the P612/P618 model
(`src/Allegiance.Server/Server.Timescale.cs:310`, applied per tick).

## `0x0101` RngDraw — one random draw (RS-H03)

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | drain segment the draw happened in |
| `stream` | u16 | generator stream (`Determinism/TapeStreams.cs`): 1 mission, 2 warp, 3 map, 4 civ, 5 goals, 6 cadence, 7 timescale, 8 cookie, 9 rotation |
| `site` | u16 | `TapeSites` value = the caller's `site_code` in `sites.csv` (weapon spread, treasure choice, chatter, hull placement, ...) |
| `ordinal` | u64 | per-**stream** call index, 0-based and contiguous — the value a playback provider checks, so a skipped or added draw is a mismatch at the caller |
| `operation` | u32 | 1 `Next()`, 2 `Next(max)`, 3 `Next(min,max)`, 4 `NextDouble()`, 5 `NextSingle()`, 6 `NextBytes(count)`, 7 `NextInt64()`, 8 `Guid.NewGuid()` (`RngOperations`) |
| `argument_a` | i64 | `max` / `min` / byte count / the GUID's high 64 bits |
| `argument_b` | i64 | `max` of `Next(min,max)`; 0 otherwise; the GUID's low 64 bits |
| `result_bits` | u64 | returned bit pattern (int zero-extended, f32/f64 raw bits, GUID low half) |

`stream` follows the **generator**, not the subsystem: native seeds one process-wide
`rand()` per mission (`zlib/zmath.h:114-129`, `FedSrv/FedSrv.CPP:10245`), so weapon
spread, treasure placement and chatter draws all come from the mission stream and
must keep one ordinal sequence to be replayable. The subsystem is the `site`; the
`sites.csv` row for each site names both (logical stream and `tape_stream_id`).
`NextBytes` has no taped producer (the byte draws in the process are discovery
nonces and UDP secrets — security entropy); its `result_bits` is an FNV-1a-64
fingerprint and a playback provider refuses to serve it. A GUID is OS entropy: with
the recorder on it is recorded as its two 64-bit halves (and does not advance the
wrapped generator), so a replay reconstructs the same value; with the recorder off
it is `Guid.NewGuid()` exactly as master.

Producers: `Determinism/RecordingRandom` (mission, warp, civ, goals, rotation),
`RecordingMapRandom` (`MapGen/MapRandom.cs`) and `Rng.Next(...)` for the ambient
`Random.Shared` boot draws. Each wrapper draws from the **same** `System.Random`
instance it wraps, so outputs are byte-identical to a recorder-off run with the
same seed; it only adds one record per draw.

## Extension points for RS-H04 (state/offers)

| Kind | Record | Fields |
|---|---|---|
| `0x0200` | StateHash | `tick u64`, `stage u8`, `hash u64 × 4` (256-bit canonical, versioned by the hashing row) |
| `0x0201` | OfferHash | `tick u64`, `stage u8`, `peer u32`, `hash u64 × 4` |

RS-H04 filled these in (same layout, no format bump — `tools/rs-oracle/state/`
is the authority). `stage` is `(phase << 4) | family`: phase 1 drain, 2 model,
3 resolution, 4 rules, 5 visibility, 6 encode, 7 callbacks, 8 offers; family 0
whole world, 1 ships, 2 stations, 3 rocks, 4 ordnance, 5 treasures, 6 warps,
7 sides, 8 mission. The callback sequence is a `0x0200` record with
`stage = 0x70`. An `OfferHash` digest folds in the offer count and the
recipient's flush/close markers (see the state README); the opt-in full-bytes
debug file is `ALLEGIANCE_RSH04_OFFER_BYTES=<path>`, a side file — never a tape
record.

## `0x0005` LateReady — a predecode-ready that landed after a drain boundary (RS-H05)

| Field | Type | Meaning / C# source |
|---|---|---|
| `tick` | u64 | segment where readiness landed (the drain that saw the frame pending is `tick - 1`) |
| `peer` | u32 | the peer whose receive completed |
| `sequence` | i64 | the decode sequence published (`ServerHost.cs:2360-2362`), compared by the drain's eligibility gate (`ServerHost.cs:2505`: `pending.ReadySequence > readyThrough`) |

Producer: `ServerHost.TestCompletePendingReceive` (RS-H05 harness seam). The frame's
body lives once, in its `Packet` record (recorded when it was queued pending).

## `0x0300`–`0x0305` — injected externals (RS-H05)

These are the inputs a differential replay cannot take from the wire. Every record
carries `tick u64` (the segment in progress) and a per-kind `ordinal u64` in tape
order, so a replay serves them in exactly the recorded sequence.

| Kind | Record | Fields | C# consumption point |
|---|---|---|---|
| `0x0300` | ConsoleCommand | `tick, ordinal, line string` | `Server.RequestConsoleCommand` → `ProcessConsoleCommands` → `ExecuteConsoleCommand` (`Server.Console.cs:80-95`) |
| `0x0301` | HttpExchange | `tick, ordinal, method u8 (0 GET/1 POST/2 DELETE), path string, request_len u32, request_sha256 32 B, outcome u8 (0 ok/1 lost/2 cancelled), status u16, response_len u32, response bytes` | LobbyHeartbeat: register POST (`:260`), games GET (`:353`), claim POST (`:368`); the reply/exception at `:263-303`, `:369-380`; cancellation catch `:263`, `:380` |
| `0x0302` | WriterProgress | `tick, ordinal, packets u32, bytes u32, cumulative u64, flushed u8` | the completed snapshot's deliveries (`Server.TickHashes.cs` `OfferPhase`) and the publisher flush (`FlushBroadcastSnapshots`) |
| `0x0303` | CompletionBarrier | `tick, ordinal, marker u64, pending u64` | `FlushBroadcastSnapshots` (`Server.BroadcastSnapshot.cs`) |
| `0x0304` | TimerFire | `tick, ordinal, timer u16, at_bits i64` | `LobbyHeartbeat.Fire` → `PumpAsync` (`LobbyHeartbeat.cs:184-194`); production producer is the heartbeat timer (`:173-174`) |
| `0x0305` | Cancellation | `tick, ordinal, source u16, reason u8` | the heartbeat's `TaskCanceledException` branches (`:263`, `:380`) |

The request body is carried as a SHA-256 (the replay proves it sent the same bytes
and journals their hash); the reply body is carried whole because it is what the
replay serves. `LateReady` is listed with the arrival records because it modifies
an arrival's eligibility, not a tick's external work.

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

## Playback providers (test-only, RS-H03)

`Determinism/PlaybackRandom` (a `Random`), `PlaybackClock` and
`journal-replay`'s `TapePlayback` (`IDrawSource`, built from the tape bytes) serve
**recorded** values, never a generator's: a playback run of the same code asks for
the next recorded draw of its stream and refuses — at that call — an extra draw
(nothing recorded left / an ordinal past the end), a missing draw (the next
record's ordinal is ahead) or a differently typed/bounded draw (operation or
`argument_a/b` differ). The exception is `TapeDivergenceException` and carries
`Stream`, `Site`, `Ordinal`, `Expected` and `Actual`. No production caller
constructs a playback provider.

## Tests

`tests/Allegiance.Core.Tests/Transport/RSH02JournalTests.cs` records with the real
`ServerHost`, replays through the same code and asserts equality for the P1101
owned and borrowed bodies, deferral across two ticks and an empty final drain; it
also proves the off path's cost and that one reordered/dropped record fails at the
right tick/field. The replay engine it uses is
`tools/rs-oracle/journal-replay/Replay.cs`, compiled into the test project with
`<Compile Include>` (the P895 fixture pattern), so the test and the CLI run the
same code.

`tests/Allegiance.Core.Tests/Determinism/RSH03TapeTests.cs` records the RS-H03
scenario (seed → warp exits → weapon fire with dispersion → treasure spawn → a map
generation → clock samples) twice and compares the two tapes byte for byte (the
cookie GUID's 24 argument/result bytes, OS entropy by design, are the only masked
bytes); replays the tape through `PlaybackRandom` and reproduces the same sim
outputs; proves a skipped draw, an added draw and a rebound draw each fail at the
caller with the stream/site/ordinal; proves the recorder-off weapon draw path
allocates zero bytes; and compares the first draws of every seeded stream against
a golden generated from base `0c8624df` (`Fixtures/RSH03RngGolden.txt`). The
per-site inventory those records' `site` values name is
`tools/rs-oracle/tapes/SITES.md` + `sites.csv`.

## Everything here is synthetic

The tests use four literal captured frame bodies (P1101's) and synthetic peer ids.
No artwork, account, credential or private-corpus byte is in a tape, the reader or
the tests.
