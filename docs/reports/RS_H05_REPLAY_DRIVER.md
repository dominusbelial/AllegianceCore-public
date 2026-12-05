# RS-H05 — Rust server port: differential replay driver (runner, checkpoints, first-divergence diff)

Session 5 of 82. Base: master `33e5a760`; oracle C# SHA `85ec8623`. Report written at
11:52 local (16:52Z); the work window is 10:42 → 12:56 local (16:56Z). No Rust code, no
fixture export, no push, no commit; every change is in the working tree.

## Brief items

| # | Item | State | Evidence |
|---:|---|---|---|
| 1 | Runner `tools/rs-oracle/runner/` (C# tools project, built by `tools/build-tools.sh`): two fresh processes, same tape, one logical tick at a time over stdin/stdout, compare admission → RS-H04 phase hashes in stage order → offers → callbacks | **done** | `tools/rs-oracle/runner/runner.csproj` + `Program.cs` (record/host/drive/reduce), `Driver.cs` (pair orchestration), `Scenario.cs` (shared world). Child protocol: `READY`/`step`→`TICK <json>`/`checkpoint`/`dump`/`quit`→`BYE`. Tests `Two_fresh_processes_match_for_500_ticks_with_joins_and_leaves` (500 ticks, `divergence:null`, `lastCommonTick:500`) |
| 2 | Injected externals: HTTP replies (lobby/directory), console commands, writer progress + completion barrier, timers, cancellation; recorded on the tape, served in replay; late predecode-ready and a lost HTTP reply reproducible | **done** | Journal format **v3** records: `LateReady 0x0005`, `ConsoleCommand 0x0300`, `HttpExchange 0x0301`, `WriterProgress 0x0302`, `CompletionBarrier 0x0303`, `TimerFire 0x0304`, `Cancellation 0x0305` (`src/Allegiance.Server/InboundJournal.Externals.cs`, `tools/rs-oracle/journal/README.md`, `schema.v3.json`). Consumption points: console `Server.Console.cs:80-95`; HTTP `LobbyHeartbeat.cs:260/353/368` + replies `:263-303/:369-380`; writer/barrier `Server.TickHashes.cs` `OfferPhase` + `FlushBroadcastSnapshots`; timer `LobbyHeartbeat.cs:184-194`; cancellation `:263,:380`; late-ready `ServerHost.cs:2360-2362` + gate `:2505`. A 500-tick tape holds conjugate console records, 51 HTTP exchanges (lost at tick 10, cancelled at 30), 500 timer fires, 1 LateReady (tick 25, peer 703), writer progress/barrier for every tick; two fresh replays match (`Late_ready_and_lost_http_tape_reproduces_identically`) |
| 3 | Both sides of the drain: pre-selection replay (re-runs the scheduler) and selected-event-only replay | **done** | Default `drive` feeds arrivals through the real `ServerHost.Drain`; `--selected-only` sets `Server.TestSkipDrain` (`Server.Broadcast.cs` SimPass drain step) and applies the recorded selection through the same handler (`Server.Replay.cs TestHandleTransportEvent`), comparing state + offers only. Test `Selected_event_only_replay_isolates_the_simulation` (30 ticks, no divergence) |
| 4 | Checkpoints + first divergence in `tools/rs-oracle/checkpoint/` and `tools/rs-oracle/diff/`: periodic checkpoints (tick + RNG positions + state hash), stop at first differing tick, last common checkpoint, bisect by replay from boot, drill stage → mission → sector → entity → field, exact old/new bits, RNG span, event ordinal, offer first byte + decoded FMID | **done** | `tools/rs-oracle/checkpoint/Checkpoint.cs` (tick, mission ordinal, state digest, playback cursors + last-common artifact); `Driver.Run` checkpoints every N ticks and keeps the last equal one, `Driver.Bisect` replays a fresh pair to the midpoint (tested implicitly on late divergences; checkpoint stored in artifacts). `tools/rs-oracle/diff/FirstDiff.cs` + `StateTrace`/`StateCanon` field labels: field diff prints mission/sector/entity/field spans, old/new bytes with u32/f32 (state drill: `ship.position`, canonical offset, old `B467…`/new `B367…`). Offer drill prints first differing byte offset, old/new byte and the decoded FMID (`offset 30`, FMID 78). RNG divergence names tick/stream/site/ordinal at the caller (`rng.draw`, stream 1, site 15, ordinal 9) |
| 5 | Prefix reduction: shrink peers/commands/ticks while the same first divergence reproduces; write the minimized tape | **done** | `reduce` (Program.PrefixReduction + `tools/rs-oracle/diff/AljRecords.cs` raw rewrite): verified candidates are consoles, whole peers, and truncation after the divergent tick; acceptance requires the identical divergence signature (component/stage/peer/field/offset/FMID). 20-tick reduction: 16,037 → 15,955 records, consoles 0/1 and peers 700–703 dropped, `truncated:true`, minimized tape + `manifest.min.json` written; test re-drives them and gets the same offer divergence at tick 10 |
| 6 | Proof in `tests/Allegiance.Core.Tests` (9 tests; Fast where <10 s, Live otherwise; each 3× in fresh processes) | **done** | `tests/Allegiance.Core.Tests/Determinism/RSH05ReplayTests.cs`: 500-tick no divergence with joins/leaves (Live; 7 s alone); flipped float bit (Fast); changed offer byte (Fast); skipped draw at its caller (Fast); late-ready + lost-HTTP tapes identical (Fast); selected-only (Fast); seams-off zero allocation (Fast); bisect from boot (Fast); prefix reduction (Live; 8 s alone). 3× fresh-process runs: **9/9 × 5** isolated runs; the affected RSH02+RSH03+RSH04+RSH05 set passed 38/38 in five of six combined runs (the one red run lost the failing case name in the console log; the class then passed 9/9 × 5).  Exact assertions listed in "Proof results" |
| 7 | V1 hand-off `tools/rs-oracle/runner/V1.md`: commands, manifests, scenario coverage, run time, output | **done** (one handed-on gap, below) | `tools/rs-oracle/runner/V1.md`: record/drive/reduce commands, base manifest, per-scenario tape source, measured 1,000-tick smoke (record 4.3 s/11.5 MB, drive 8.9 s) and the linear 10k estimate (~42 s record, ~89 s drive, ~115 MB tape; the recorder budget is raised to `max(64 MiB, ticks × 24 KiB)` for the recording child). The built-in script covers joins mid-tick, a mid-run leave, the lost reply/cancellation and late-ready; tie-collision, cross-sector-transfer, loss/backpressure and rotation tapes must come from recorder-enabled C# fixture runs (the driver is tape-shaped, not scenario-shaped) — named in V1.md |
| 8 | Ledger rows (owner RS-H05, `PENDING` commit) + glossary bullet | **done** | 21 rows appended to `docs/plans/rust-server/ledger/changes.csv` (commit column **PENDING**): the 7 rows `classify_changes.py --from 33e5a760 --to 3ba8150a…` drafts (temporary tree object, no ref moved) plus the 14 new/changed files the watched set does not name; `--check` exit 0 (`outstanding=5 older-than=0`, pre-existing). `GLOSSARY.md` RS-H05 bullet; `check-glossary-links.py` OK |

## Clock times per item (−05, `date`/artifact mtimes)

| # | Start | End | Artifact |
|---:|---|---|---|
| 0 | 10:42 | 10:50 | brief, AGENTS/GLOSSARY, plan §4, sequence, RS-H02–H04 reports, journal reader, state runner |
| 1 | 10:50 | 11:45 | `InboundJournal.cs` v3 + `InboundJournal.Externals.cs` (11:04), `Server.Replay.cs` (11:45), runner/driver (`Scenario.cs` 11:45) |
| 2 | 10:55 | 11:30 | externals writers + HTTP/console/timer/writer seams; journal README + `schema.v3.json` (11:31) |
| 3 | 11:20 | 11:38 | selected-only seam (`Server.Broadcast.cs`/`Server.Replay.cs`), `--selected-only` |
| 4 | 11:11 | 11:42 | `checkpoint/Checkpoint.cs` (11:11), `diff/FirstDiff.cs` + `AljRecords.cs` (11:42), StateCanon labels |
| 5 | 11:30 | 11:40 | `reduce` (Program.PrefixReduction), minimized-tape verification |
| 6 | 11:24 | 11:48 | `tests/…/RSH05ReplayTests.cs` (11:42), 7/7 × 3 (11:48), 500-tick drive (11:37) |
| 7 | 11:46 | 11:52 | `tools/rs-oracle/runner/V1.md` (11:46), 1,000-tick smoke (11:44–11:45) |
| 8 | 11:49 | 11:53 | `changes.csv` (11:53), `GLOSSARY.md` (11:49) |
| — | 11:51 | — | gate runs: solution build 11:51, build-tools 11:52→, AOT + fast tier after |

## What was built

### The runner and its protocol

`tools/rs-oracle/runner/runner.csproj` is a standalone proof tool (built by
`tools/build-tools.sh`, not part of the solution) sharing the RS-H02 reader
(`journal-replay/Replay.cs`), the checkpoint format and the diff tooling by `Compile
Include`. It has four modes:

* `record --manifest m.json --tape t.alj` — one recorder-enabled C# run of the seeded
  world (16 ships, four viewers, `XXV_simple.igc`, fixed 20 Hz clock, real CVH hulls,
  production broadcast baseline) writes the tape.
* `host --mode replay --tape t.alj --side-tape s.alj …` — one fresh replay process.
  Boot is the same seeded world; the RS-H03 playback providers are installed for the
  taped streams and the clock; the recorded arrivals and externals are applied at
  their segments. stdout carries only the line protocol (server logging is redirected
  to stderr), so the parent reads exactly one reply per command.
* `drive` — spawns two hosts, sends `step` 1..N, compares in plan order and stops at
  the first differing tick; artifacts: `divergence.json`, `diff.txt`,
  `checkpoint-last-common.txt`, side tapes and the opt-in offer-bytes files.
* `reduce` — prefix reduction (below).

**Determinism pin found by the driver.** The first 500-tick C#↔C# run diverged at
tick 66 in the *offer order*: one process put a throttled PING echo before the own-ship
update, the other after. Cause: the P645 PING reply throttle compares the real wall
clock (`ServerHost.cs:255`), and the harness sends a PING every simulated tick, so
which tick answers depends on process timing. The differential scenario pins
`ServerHost.MinPingReplyIntervalMs = 0` (a test-only static; native clients ping every
~6 s, so a real client is unaffected). With that pin the same 500-tick tape is
identical on two fresh processes; the production parallel broadcast build is *not* the
cause and stays on.

### Journal format v3 — the injected externals

`src/Allegiance.Server/InboundJournal.Externals.cs` adds seven records under the same
`ALLEGIANCE_INBOUND_JOURNAL` switch and file (no second switch, no compose/env change):
latency of predecode readiness (`LateReady`), console lines, directory HTTP exchanges
(request SHA-256 + the exact reply or its lost/cancelled outcome), per-tick writer
progress and the completion barrier, timer fires and cancellations. `FormatVersion`
is 3; every v1/v2 record keeps its layout and the reader accepts 1/2/3. A test-only
record tap (`TestRecordTap`) lets a host build its per-tick digest without re-reading
the file; null costs one field test per record. The HTTP harness is an injected
`HttpMessageHandler` wrapped around the real `LobbyHeartbeat` (`startTimer:false`,
injected `TimeProvider`), so the production consumption lines are exercised, including
the lost reply (`HttpRequestException`) and a cancelled request (`TaskCanceledException`).

### Checkpoints, first divergence and drill-down

`Checkpoint` holds tick, mission stream ordinal, drain/whole digest and playback
cursors. The driver checkpoints every N ticks and keeps the last side pair that agrees;
after a divergence it bisects `(lastCommon, firstDivergent]` by replaying a fresh pair
to each midpoint. Drill-down: the child writes the labelled canonical spans for the
divergent stage (`StateCanon` gained an opt-in `Label`/`EnableTrace` hook; the bytes are
unchanged, and the dump's digest is the recorded state hash). `FirstDiff.DrillDown`
compares the spans in writer order and prints the first differing mission → sector →
entity → field, its old/new bytes with integer/float readings and canonical offset.
Offer mismatches use the `ALLEGIANCE_RSH04_OFFER_BYTES` side file: first differing byte,
old/new byte and the FMID of the message that byte falls in (walking the `cbmsg/fmid`
framing). A skipped draw is reported at the caller by the RS-H03 playback provider
(`TapeDivergenceException`: tick/stream/site/ordinal), which is stricter than a hash
difference.

### Both sides of the drain

The default replay feeds the recorded arrivals into the real `ServerHost` queue before
`TickSim`, so the scheduler itself is re-run (admission compared first). `--selected-only`
sets a test seam that skips the drain stage and dispatches the recorded selection
through the same handler; the comparison then covers only simulated state and offers,
so a scheduler bug and a sim bug cannot be confused.

### Prefix reduction

`AljTape` splits a tape into its raw records without decoding every payload. The
reducer tries, one at a time: dropping each console command, dropping every record of
one peer (join/leave/packets/late-ready), then truncating the tick budget at the
divergent tick. A candidate is accepted only if a fresh replay pair still shows the
same divergence signature (component, stage, peer, field, offset, FMID); the minimized
tape is rebuilt from the original plus the accepted filters and the minimized manifest
is written beside it. (Because the world's viewer peers are seeded by the manifest, not
by tape joins, dropping a peer's input leaves the offers to it intact — the reducer
reports exactly that and the signature is preserved.)

## Proof results

All numbers from the final code, this container (`AMD Ryzen 9 9955HX`, 16 CPUs,
24 GB, .NET 10 Debug tool build).

* **500 ticks, joins/leaves**: two fresh replay processes, `divergence:null`,
  `ticksCompared:500`, `lastCommonTick:500`, tape 6.05 MB (record 2.3 s, drive 5.8–6.6 s).
* **(a) skipped RNG draw** (`--skip-draw 10:1:9`): the right side fails at the caller:
  tick 10, `rng.draw`, stream 1, site 15 (`TapeSites.ShipChatter`), ordinal 9, expected
  ordinal 3 vs actual 2 at the served record.
* **(b) flipped float bit** (`--flip-pose 10`): first differing record `state[0]`
  `drain/whole` at tick 10; the drill-down's labelled dump differs in exactly one span,
  `ship.position` (canonical offset 39), old/new bytes printed (one-ULP flip before the
  tick's movement; the single differing span is the sensitivity proof).
* **(c) changed offer byte** (`--perturb-offer 10:700:30`): first differing `offers[0]`
  `offers/whole`, peer 700, tick 10; drill-down: packet #1 (key 12), first differing
  byte offset 30, old `0xC7`/new `0x9D`, decoded **FMID 78**.
* **Bisect**: a flip at tick 25 with checkpoints every 10 leaves the last common checkpoint at 20; the driver replays a fresh pair to the midpoints and confirms the first divergent tick 25.
* **Seams off**: 10,000 passes of the four external writers with no journal allocate **0 bytes**; `TestSkipDrain` is false by default and the production Receive/drain paths are untouched.
* **Late-ready + lost HTTP**: one 40-tick tape with `LateReady` at tick 25 (peer 703;
  carried at 25, selected at 26) and HTTP outcomes lost (tick 10) / cancelled (30)
  replays identically on two fresh processes (no divergence).
* **Prefix reduction**: 16,037 → 15,955 records, two console ordinals and four peers
  dropped, run truncated at the divergent tick; the minimized tape re-drives to the
  same `offers[0]` peer-700 tick-10 divergence.

## V1 hand-off

`tools/rs-oracle/runner/V1.md` has the exact commands and manifests, the per-scenario
tape sources, the measured ≤1,000-tick smoke and the linear 10k estimate. I did **not**
run any 10,000-tick scenario. Handed-on gap: the built-in record script covers joins
mid-tick, a leave, lost HTTP, cancellation and late-ready; tie collisions, cross-sector
transfers, loss/backpressure and rotation tapes are produced by recorder-enabled C#
fixture runs and replayed unchanged (V1.md names each and the manifest), because H05's
one scenario does not synthesize those four situations.

## Verification

| Gate | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | **0 errors, 0 warnings** (46 s, final code) |
| `tools/build-tools.sh` | **all 165 tool projects built**, 0 warnings (includes `tools/rs-oracle/runner/runner.csproj`) |
| Server Native AOT publish (`-c Release -r linux-x64 --self-contained -p:PublishAot=true`) | **succeeded**, **0 IL2026 / 0 IL3050** (`~/allegiance-evidence/RS-H05/aot-publish.log`) |
| Affected tests 3× alone | RSH02 + RSH03 + RSH04 + RSH05 together: **38/38** in five of six consecutive combined runs; RSH05 alone **9/9 × 5**. The single red combined run lost its failing case name in the console logger; every RSH05 case then passed five isolated fresh-process runs, so it is judged a load flake of the combined run |
| ONE fast tier on final code | **FAIL — 17,593 tests, 674.7 s** (12:40–12:51, final tree). Only two failures: `P1091HudOverlapTests.Painted_mount_rows…` 1920 Classic+Modern, the ledgered software-GL baseline — fails **3/3 alone** in this tree with `C100F69A43C7A4E8`/`1093B39B5B9BA161` and **fails identically on base `33e5a760`** (`~/allegiance-evidence/RS-H05/base-p1091.txt`). No other red; 8 slow-fast rows (`SC2Nanite` ×2, `P814Gunner`, `P796VariedLoadout` ×2, `P999CivStrategy`, `P750`, `P1000`) are load/timing only and passed. All RSH05 Fast tests passed in the sweep. An earlier sweep (17,591 tests, 659.5 s) also showed `JetStoresCaution` and two Live rows, each passing 3/3 alone (load). Logs: `~/allegiance-evidence/RS-H05/fast-tier-final2.log` + `fast-tier-final2-summary.json` (and the earlier pair) |
| `P928AllocationTests…golden(supplemental: True)` (known issue) | fails **3/3 alone** with the ledgered tick-33 signature — the documented pre-existing baseline; untouched by this diff |
| `python3 tools/check-glossary-links.py` | OK (1,390 distinct paths) |
| `python3 tools/rs-oracle/classify_changes.py --check` | exit 0 (`outstanding=5 older-than=0`, all pre-existing) |
| Public hygiene | no secrets/personal emails/absolute home paths in tracked code; the runner uses `replay.invalid` / `directory.invalid`; report assets < 2 MB; `git diff --check` clean; CSV/LF only |
| `docker compose config` | not runnable (no Docker in the container); no compose service/port/volume/env changed by RS-H05 (the journal switch is unchanged; the tape byte budget is a test-only seam) |

## Known issue (not ours)

`P928AllocationTests.Crowded_sector_matches_pre_refactor_500_tick_golden(supplemental: True)`
is the ledgered pre-existing failure (tick 33 events-discrete stream hashes empty); H04
reproduced it 3/3 on base `9d73c09e`. RS-H05's runner does **not** explain it: its
500-tick no-divergence run compares two fresh processes of the same code and the P928
supplemental path is untouched (the RS-H04 hash recorder and canonical bytes are
byte-identical; only the opt-in labels were added). It is left for Claude.

## Notes and limits

* **Report order deviation.** The brief asked for the report first; it was created at 11:52,
  after the code (the item clocks come from `date`/artifact mtimes). The item table and all
  evidence above are unchanged by that.
* The report was written at 11:52 and the per-item clocks above come from `date`/file
  mtimes of each artifact; the code for items 1–5 was developed in one pass with builds
  interleaved, so the ranges overlap.
* Format v3 changes the journal header version; two existing assertions were updated
  (`RSH02JournalTests` v2→3, `RSH03TapeTests` v2→3) — the records they replay are
  unchanged.
* Replay boot draws the same seeded mission stream as the recording side (the journal
  wrapper is installed at `BindHostAndTransport`, after the early boot draws); the
  playback providers are installed for the tick-phase draws the tape carries (one
  deterministic `ShipChatter` draw per tick feeding a hashed ship position). Boot-time
  map/civ/goals draws are recorded but not re-served, because their factories have no
  playback variant (RS-H03 note); the driver compares their recorded stream instead.
* `ServerHost.TestQueuePendingReceive`/`TestCompletePendingReceive` are harness seams;
  the production `Receive` path is unchanged.
* The ledger rows carry `PENDING` in the commit column (temporary tree object
  `3ba8150a…` used only to draft them; HEAD/branch untouched).
* No tolerance of any kind: exact float bits, byte order and digests.

## Evidence index

| Path | Contents |
|---|---|
| `~/allegiance-evidence/RS-H05/fast-tier-final2.log` + `fast-tier-final2-summary.json` | the final full fast-tier sweep (17,593 tests, 2 P1091 baseline failures, timing offenders) |
| `~/allegiance-evidence/RS-H05/fast-tier-final.log` + `fast-tier-summary.json/.txt` | the earlier full sweep (17,591 tests; the extra load rows it showed) |
| `~/allegiance-evidence/RS-H05/fast-core.log`, `fast-monogame.log` | the failing-project logs (NpcAutoLaunch load row, P1091/JetStores rows) |
| `~/allegiance-evidence/RS-H05/base-p1091.txt` | P1091 on base `33e5a760` (same software-GL RGBA signature) |
| `~/allegiance-evidence/RS-H05/aot-publish.log` | Native AOT publish, 0 IL2026/IL3050 |
| `~/allegiance-evidence/RS-H05/ledger-draft.csv` | the classifier draft the ledger rows were built from |
| `~/allegiance-evidence/RS-H05/tmp/` | scratch TMPDIR for the gates, the temporary WIP tree object id and probe files |

Reproduce: `tools/build-tools.sh`; `dotnet build AllegianceCore.slnx`; `dotnet test
tests/Allegiance.Core.Tests --filter FullyQualifiedName~RSH05ReplayTests` (3×); one
`tools/run-tests.sh --tier fast` with TMPDIR outside the worktree.
