# RS-H02 — Rust server port: C# tick-input journal (opt-in recorder + replay of the drain)

- **Repo / branch:** AllegianceCore worktree, `hermes/rs-h02` (base `a7fc1468`; oracle C# SHA `85ec8623`)
- **Deliverables:** journal format (`tools/rs-oracle/journal/`), opt-in recorder in `src/Allegiance.Server/`,
  drain replay driver (`tools/rs-oracle/journal-replay.csproj`), fast-tier tests, overhead evidence, ledger + glossary.
- **Scope:** no Rust code, no wire/admission change, no client change, no CI edit, no push (all out of scope for this row).
- **Work window:** 2026-12-04 21:20 → 22:54 (−05), inside the 4 h cap (per-item times below).

## Brief items

| # | Item | Done | Evidence |
|---|---|---|---|
| 1 | Journal format: `tools/rs-oracle/journal/` spec + versioned schema, binary LE length-delimited stream, header (oracle SHA, version, config digest, peer/transport map), all plan-§4 Tick-journal records, typed RS-H03/H04 extension points, every field with its C# source line | **done** | `tools/rs-oracle/journal/README.md` (field tables with C# line + native citation), `tools/rs-oracle/journal/schema.v1.json` (machine-readable v1), writer `src/Allegiance.Server/InboundJournal.cs`. Records: PeerJoin 1 / PeerLeave 2 / SessionLost 3 / Packet 4 / TickBegin 0x30 / Drain 0x31 / TickEnd 0x32 / AdmissionParam 0x40 / AdmissionTimeout 0x41 / Stop 0xff; reserved TimeSample 0x100, RngDraw 0x101, StateHash 0x200, OfferHash 0x201. |
| 2 | Recorder hooks in C#: opt-in, default off, explicit setting, registered in compose + `config.csv`, free when off, deterministic order, bounded buffers, flush on tick end + shutdown, Native AOT safe, no behaviour change | **done** | `ServerHost.Journal` (readonly, null by default) with a single null test per event (`ServerHost.cs:2295/2331/2334/2394/2403/2412/2462/2539/2567`). Switch `journal.enabled`/`journal.path` (`ServerConfig.cs:1150-1156`, `:1303`) + `ALLEGIANCE_INBOUND_JOURNAL` (`Server.Lifecycle.cs:873`, resolved by `InboundJournal.ResolveSwitch`, `InboundJournal.cs:149`), compose comment (`docker-compose.yml:160-164`), `config.csv` rows. Flush at every `TickEnd` and in `Server.Shutdown` (`Server.Lifecycle.cs:2817`). Byte budget → explicit `Stop` marker. AOT publish clean. |
| 3 | Replay driver for the drain: C# tools project built by `tools/build-tools.sh`, feeds the real `ServerHost` admission/drain, asserts selected stream + charges + carry-over byte for byte, P1101 owned and borrowed bodies, deferral across two ticks, empty final drain | **done** | `tools/rs-oracle/journal-replay.csproj` (built by `tools/build-tools.sh`; assembly `journal-replay`), `journal-replay/Replay.cs` (independent reader + `DrainReplay.Verify` + first-divergence `tick`/`field`), `journal-replay/Program.cs` (`verify`, `dump`, `record`, `bench`). Receipt: `cli-record-dump-verify.txt` (owned+borrowed, 9 segments, carry 11→9→5→1, empty drains at tick 6/8/9, `replay OK`). |
| 4 | Tests (fast tier): record → replay equality for item 3's cases, recorder-off zero-allocation, sensitivity (one reordered/dropped record fails at the right tick and field), 3× alone | **done** | `tests/Allegiance.Core.Tests/Transport/RSH02JournalTests.cs` — 14 cases (2 replay modes × owned/borrowed, 1 recorder-off allocation, 1 reorder, 1 drop, 8 switch-resolution theory rows, 1 AOT-safe config binding/round-trip), `[Trait("Tier","Fast")]`. 3 isolated fresh-process runs: **35/35 passed each** (14 new + P1101 3 + bounded drain 2 + P1023 + P673 = 35; 448–458 ms). The config-binding case proves the `journal` section deserializes through the source-generated `ServerJsonContext` and defaults off. Sensitivity: reorder → `selected[n].body`/`carry[n].body` at the segment that first names the swapped ordinal; drop → `tick.events` at the segment whose snapshot is short. |
| 5 | Overhead evidence: recorder off vs base (no measurable difference, allocations 0) and recorder on (bytes/tick, allocations/tick), with host | **done** | Same harness source compiled against a `git archive HEAD` scratch tree and the changed tree (matched JSON rows, `docs/reports/RS_H02_assets/overhead.json`), 3 Release runs each, 64 peers × 200 ticks: **base and off are allocation-identical** (614,528 admission bytes = 48.01 B/packet; 12,864 drain bytes = 64.32 B/tick) and drain time 0.0350/0.0350/0.0357 vs 0.0350/0.0348/0.0350 ms/tick. Recorder on: **4,531 tape bytes/tick**, 67.3 records/tick, ≤ the off path's managed allocations (0 extra after warm-up), admission+drain wall within noise. Host: this container, Linux, .NET 10.0.15, 8 logical CPUs, server GC. Rows: `docs/reports/RS_H02_assets/overhead.json`. |
| 6 | Ledger + glossary | **done** | `GLOSSARY.md` Rust-server section: new "Tick-input journal (RS-H02)" bullet (glossary link check OK, 1,361 paths). `docs/plans/rust-server/ledger/changes.csv`: 19 rows for this change (drafted by `classify_changes.py --from a7fc1468 --to c77377e5`, then classified `impact=operations`/`none` for pure line shifts, owner RS-H02, fixture named, status `classified`, verifier "Claude (review)"); `config.csv` +4 rows (2 properties + section + env). `--check` → `outstanding=1 older-than=0`, exit 0. |

### Per-item clock times (−05)

Times are elapsed local work; build/test jobs overlap, so ranges overlap too.
Boundaries are the artifact mtimes (`stat`) and the command log.

| Item | Start | End |
|---|---|---|
| 0 Read brief, plan §4/§7, sequence, RS-H01, P1101, sources | 21:20 | 21:34 |
| 1 Journal format (README + schema.v1.json) | 21:44 | 22:14 |
| 2 Recorder hooks (writer, ServerHost seams, ServerConfig, boot/shutdown, compose) | 21:34 | 22:10 |
| 3 Replay driver (reader, `DrainReplay.Verify`, CLI record/dump/verify/bench) | 21:50 | 22:10 |
| 4 Tests + 3× isolation (+ fast-tier triage) | 22:00 | 22:52 |
| 5 Overhead evidence (base scratch tree, matched A/B harness) | 22:32 | 22:39 |
| 6 Ledger + glossary + report | 21:58 | 22:54 |

## What was added

### Format (`tools/rs-oracle/journal/`)

`README.md` is the authority (a new row changes the schema, never the reader's
guesswork); `schema.v1.json` is the machine-readable twin consumed by later rows.
The stream is a header plus a concatenation of `u32 payloadBytes, u16 kind, payload`
records, all little-endian, strings `u16`-length + UTF-8.

- **Header:** magic `ALJ1`, format version 1, flags (bit 0 = decoder mode), oracle
  SHA (the build's informational `<version>+<commit>`), SHA-256 config digest over
  the canonical admission settings (decoder mode, per-peer byte cap, per-event
  charge, per-peer queued-event cap — the drain budget and fair share are per tick
  in `TickBegin`, so a replay reproduces them from the tape).
- **Peer/transport map:** one `PeerJoin` per peer with transport (TCP/UDP/WS) and
  source address; the `ITransportSite` callback itself carries neither, so the
  record takes them from a join-only `PeerOriginProbe` (null in production until
  RS-H26/H30 wire it; the join record then says `unknown`).
- **Arrival order:** every queued event's ordinal is assigned under the journal's
  gate *across* the `ConcurrentQueue.Enqueue`, so ordinal order is queue order even
  with several receive workers (native does the same under `m_csMsgList`,
  `_Utility/Messages.cpp:262-315`). Arrival bodies are copied inside the gate, so a
  borrowed span's producer cannot corrupt the tape.
- **Drain boundary:** `TickBegin` takes the queue snapshot inside the same gate and
  advances the segment, so every event counted in the snapshot was recorded earlier
  and every later arrival carries the next segment. No wall-clock window is needed.
- **Selection and carry-over:** the `Drain` record is written after the
  `(peer, sequence)` sort and **before any handler runs**; a nested drain produced
  by a callback appears as its own following segment. Receives are named by ordinal
  (the body lives once, in the `Packet` record), so replay comparison is byte for
  byte without duplicating bodies.
- **End of drain:** `TickEnd` for every drain, `empty=1` for a drain that selected
  and carried nothing (the empty final drain is explicit, not an absent record).
- **Admission changes:** `AdmissionTimeout` (pre-logon deadline, `Server.Lifecycle.cs:2216`) and
  `AdmissionParam` (explicit runtime limit change; no production producer yet).
- **Extensions:** typed `TimeSample`, `RngDraw` (RS-H03) and `StateHash`,
  `OfferHash` (RS-H04) writers exist with fixed layouts; RS-H02 emits none.

### Recorder (`src/Allegiance.Server/InboundJournal.cs` + hooks)

Hand-written writers only (no reflection, AOT safe). When `ServerHost.Journal` is
null (the default) the hooks are a single `_journal is null` test on a readonly
field per event, taken before any argument work; there is no allocation, no lock,
no delegate and no virtual dispatch. When on, arrivals serialize on the journal's
gate (the price of a faithful ordinal order) and the buffer flushes at every tick
end, on overflow and at shutdown; a byte budget ends the tape with a `Stop` record
instead of growing without bound.

No admission, drain, selection or wire decision changed: the recorded values are
read from the same expressions the host already evaluates, and the header's records
are written after the decisions they describe.

### Replay (`tools/rs-oracle/journal-replay/`)

`Replay.cs` contains an independent reader (written from the README, so layout
drift is a format error, not a silent pass) and `DrainReplay.Verify`, which:

1. re-hashes the canonical admission settings and refuses a mismatched tape;
2. for each segment, injects exactly `TickBegin.snapshot` queued arrivals in
   recorded order (and the segment's refused frames, which the accounting must
   refuse again), then calls the real `ServerHost.Drain`;
3. compares the selected stream byte for byte (peer, kind, and every receive's
   full body resolved through its ordinal), the carry-over lane by lane and FIFO,
   the reservation charge (`body + PerEventOverheadBytes`) for queued and refused
   frames, the drain counts and the empty marker, and finally that every ordinal
   was fed once and every peer's reserved bytes returned to zero.

The first disagreement stops the run with `tick`, `field` and expected/actual.
The CLI (`journal-replay.csproj`) also `record`s a synthetic P1101-shaped tape
through a real `ServerHost` (no socket, no server boot) and `bench`es off vs on.

## Verification

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` (Debug) | **0 warnings / 0 errors**, 41 s |
| `tools/build-tools.sh` (every `tools/*/*.csproj`, incl. `journal-replay`) | **all 165 tool projects built**, 0 warnings / 0 errors |
| Server Native AOT publish (`-c Release -r linux-x64 --self-contained -p:PublishAot=true`) | **succeeded** with no IL2026/IL3050 (the repo builds with `TreatWarningsAsErrors=true`, so any trimming/AOT warning would have failed it); produced a 27,167,136 B `Allegiance.Server` ELF (scratch output removed at cleanup) |
| New/affected tests 3× alone (fresh processes) | RSH02JournalTests (14) + P1101IngressTests (3) + ServerHostBoundedDrainTests (2) + P1023InboundQueueAndDeadlinesTests + P673ReceiveDecouple* = **35/35 × 3 runs**, 448–458 ms each |
| One fast-tier run (`tools/run-tests.sh --tier fast`) on the final code | **FAIL: 17,569 tests, 584.4 s** — the same red set as the mid-task run (17,568 / 590.4 s): 3 failures + 3 timing offenders, every row ledgered and reproduced 3× alone. P1091 HUD-overlap 1920 default Classic+Modern fails 3/3 with the *exact* ledgered software-GL RGBA signature (`docs/TEST_FLAKES.md:23,94`; the known baseline red — no HUD/render code touched); `WarpTransitServerTests.ShipInsideWarp…` **passed 4/4 ×3** alone (load flake, `TEST_FLAKES.md:58`); the SLOW cases (P796, SC2Nanite, P814Gunner, and P999 in the first run) **passed 28/28 and 15/15 ×3** alone, inside the limit (`TEST_FLAKES.md:52-54,57`). All 6,907 other Core cases pass, including the 14 new ones. Red is the documented baseline, not this task. |
| `tools/run-tests.sh --tier fast` TMPDIR | outside the worktree (`~/allegiance-evidence/RS_H02/tmpdir`), so `ExternalPaths` cannot read this tree's `local.env` (known P644/path artefact) |
| `docker compose config` | not runnable in this container (`docker` is not installed); `docker-compose.yml` parses as YAML and carries `ALLEGIANCE_INBOUND_JOURNAL` in the server `environment` (checked with PyYAML). Flagged for Claude's compose gate. |
| `python3 tools/check-glossary-links.py` | OK (1,361 distinct paths) |
| `python3 tools/rs-oracle/classify_changes.py --check` | exit 0 (`outstanding=1 older-than=0`) |
| `git diff --check` | clean; LF only (`grep -c $'\r'` = 0 on both edited CSVs) |
| Public hygiene | no secrets, no personal email, no absolute home path in code/tests/tools; the report cites local evidence paths only |

## Overhead evidence (item 5)

Harness: `~/allegiance-evidence/RS_H02/harness/Program.cs` — the **same source**
compiled against a `git archive HEAD` scratch tree (pre-change base) and the
changed tree (recorder off); 64 peers, one owned 20-byte frame each per tick, budget
8,192 / share 256, 40-tick warm-up, 200 measured ticks, Release, server GC, 8
logical CPUs, .NET 10.0.15, Linux (this container). Three runs each (driver:
`harness/run-overhead.sh`).

| Arm | Admission B/packet | Drain B/tick | Drain ms/tick | Total ms (200 ticks) |
|---|---:|---:|---:|---:|
| base (a7fc1468) runs 1–3 | 48.01 / 48.01 / 48.01 | 64.32 / 64.32 / 64.32 | 0.0350 / 0.0350 / 0.0357 | 17.48 / 17.48 / 17.69 |
| changed, recorder off runs 1–3 | 48.01 / 48.01 / 48.01 | 64.32 / 64.32 / 64.32 | 0.0350 / 0.0348 / 0.0350 | 16.93 / 16.99 / 16.85 |

The allocation totals are **byte-identical** (614,528 B admission = 12,800 frames of
the pre-existing `ReceivedEvt`; 12,864 B drain scratch), and the drain wall differs
by less than 0.2% between arms — both inside the run-to-run spread. That is the
"off costs nothing measurable, allocations 0" claim: the recorder adds no bytes and
no time because the field is null.

Recorder **on** (same shape, `journal-replay bench`, same process does its own off
arm first): **4,531 tape bytes per tick** (≈70.8 B per admitted frame), **67.3
records/tick** (64 packets + tick begin + drain + tick end), **3,187 B/tick of
managed allocation — the same figure the off arm of the same process shows
(3,191 B/tick), i.e. the recorder adds 0 B/tick after warm-up** (one reusable
buffer; the tape write is an unmanaged synchronous flush), and drain wall
0.0411–0.0417 ms/tick (the flush at tick end). At this synthetic 64-peer rate a
recorded tick costs ~4.5 kB of tape; the byte budget (64 MiB default) bounds a long
run. Per-arm rows: `docs/reports/RS_H02_assets/overhead.json`; raw rows in
`~/allegiance-evidence/RS_H02/overhead-raw.txt`.

## Evidence files

| File | Contents |
|---|---|
| `docs/reports/RS_H02_assets/replay-receipt.txt` | `journal-replay record`/`dump`/`verify` for both decoder modes (owned + borrowed, deferral 11→9→5→1, empty drains, `replay OK`) |
| `docs/reports/RS_H02_assets/overhead.json` | the nine matched Release rows (base ×3, off ×3, on ×3) with the host and shape |
| `docs/reports/RS_H02_assets/fast-tier-triage.txt` | the 3× isolation results for the fast-tier failures/timing offenders and the exact P1091 signature |
| `~/allegiance-evidence/RS_H02/` | raw transcripts: `tests-3x.txt`, `flakes-3x.txt`, `cli-record-dump-verify.txt`, `overhead-raw.txt`, `aot-publish.log`, `fast-tier-summary*.json`, `fast-tier-logs/`, `harness/` |

Total committed assets: 16 KB (limit 2 MB). No media.

## Remaining / handed on

- **Transport and source in the peer map:** the `ITransportSite` callback carries
  neither, so production records `unknown` until RS-H26 (ingress) / RS-H30 (WS)
  install a `PeerOriginProbe`. The format already carries the field and values; the
  tests exercise all three.
- **Refused frames:** recorded with their outcome and charge; the replay re-tries
  them at the end of their segment (the accounting maximum) and requires the same
  refusal. The exact refusal moment inside a segment is RS-H26's ingress tape.
- **Console commands:** `AdmissionParam` is defined with no production producer —
  the drain limits ride in every `TickBegin`; RS-H65 (admin) owns the command path.
- **Predecode-ready cutoff:** recorded (`TickBegin.ready_through`) but not
  re-injected: the replay feeds every frame ready, so a tape recorded under
  `receive.decouple` with a frame still decoding at a drain boundary replays as
  ready and mismatches at that segment. Re-injecting a pending-until-sequence
  frame belongs to RS-H26 (which owns predecode and the tick cutoff); the fixtures
  here and any recorder-off tape are exact. Documented in the format README.
- **Config/boot path:** the switch resolution and the AOT-safe `journal` section
  binding are unit-tested (8 precedence rows + a `ServerJsonContext`
  deserialize/serialize round-trip); the boot/shutdown open/close itself is
  code-reviewed but not exercised by a booted server in this session (no Live-tier
  server boot was required or run). RS-H17 owns the per-setting config contract.
- The ledger `commit` column names the scratch WIP tree object `c77377e5` (built with
  `GIT_INDEX_FILE` + `commit-tree`, no ref moved) because the change is uncommitted;
  the dispatcher's WIP commit supersedes it.
- `docker compose config` could not run (no Docker in the container); the YAML was
  parsed and the env var is present — Claude's compose gate re-checks it.
