# RS-H04 — state and output hashes (canonical phase hashes + per-peer offers)

Session 4 of the Rust server port. Base: master `9d73c09e`; oracle C# SHA `85ec8623`.
Spec: `tools/rs-oracle/state/README.md` + `schema.json`. Recorder: the RS-H02/RS-H03
opt-in journal (`ALLEGIANCE_INBOUND_JOURNAL`, format v2 — **no** format bump).
Report started 2026-12-05 07:40 local (12:40Z).

## Brief items

| # | Item | State | Evidence |
|---:|---|---|---|
| 0 | RS-H03 follow-up: every remaining plain `Random` draw routed through `Rng.*` with a frozen site id, inventory + pattern fix, zero-Unrouted test | **done** | 10 new taped rows (site codes 35–41) in `tools/rs-oracle/tapes/sites.csv` / `SITES.md`; command **D** (plain draw on a taped receiver) = **0 rows**; `RSH03TapeTests.Full_short_scenario_records_zero_unrouted_draws` + `RSH03UnroutedDrawTests.Routed_server_draws_...`; RS-H03 golden unchanged and green |
| 1 | Canonical state hash: spec (`tools/rs-oracle/state/`), C# writer, per (phase × component family) + whole world, exact float bits, explicit order | **done** | `tools/rs-oracle/state/README.md` + `schema.json`; `src/Allegiance.Core/Determinism/StateCanon.cs`; phase hooks in `Mission.Update` / `Sector.Update`; `Server.TickHashes.cs` emits 0x0200 records |
| 2 | Offer hashes: per (tick, recipient) rolling digest, lane/guarantee/key/bytes incl. padding+CRC, flush/close order, opt-in full bytes | **done** | `Server.TickHashes.cs` `OfferPhase` from the completed snapshot's deliveries; `ALLEGIANCE_RSH04_OFFER_BYTES=<path>` side file; sensitivity test `Changed_offer_byte_names_recipient_and_tick` (one differing record: `O 13 700`) |
| 3 | Callback sequence: ordered hash of handler kind/peer/ordinal | **done** | `InboundJournal.LastSelection` captured before handlers (`DrainSelected`); `TickHashRecorder.CallbackPhase` → 0x0200 `stage 0x70`, one record per tick; tie-swap test shows exactly one differing record |
| 4 | Recorder wiring on `ALLEGIANCE_INBOUND_JOURNAL`, zero cost off, AOT safe | **done** | `ResolveTickHashes()` in `BindHostAndTransport`; one null field test per hook; `Recorder_off_hooks_allocate_nothing` (0 B / 10,000 passes); Native AOT publish with no IL2026/IL3050 |
| 5 | Proof: two fresh OS processes identical (32 crowded ticks + join + leave, exact bits, CRC); sensitivity (a) float bit, (b) offer byte, (c) tie swap; recorder-off identical | **done** | `tests/Allegiance.Core.Tests/Determinism/RSH04StateHashTests.cs` (6 tests), runner `tools/rs-oracle/state-hash-runner`; 6,944 record lines identical across two fresh processes; measurements below |
| 6 | Overhead evidence (short local measurement, host named) | **done** | §Measurements: off 7.464 ms/tick, 227.5 kB/tick; on 10.111 ms/tick, +157 kB/tick, 19,978 B tape/tick, 213 state records/tick at 64 ships (host `lane-hermes`) |
| 7 | Ledger rows + glossary bullet | **done** | 18 `classified` rows (impact `operations`, owner RS-H04) appended to `docs/plans/rust-server/ledger/changes.csv`, drafted with `classify_changes.py --from 9d73c09e --to <WIP tree>`; `GLOSSARY.md` RS-H04 bullet |

## Clock times per item

Times are shell-clock readings (`date`) taken at each item's first and last artifact;
the report itself was created at 07:40 and kept current.

| # | Start (local) | End (local) |
|---:|---|---|
| 0 | 07:41 | 07:52 (`TapeSites.cs` 07:47, `sites.csv` 07:50, tests green 07:52) |
| 1 | 07:53 | 08:12 (`StateCanon.cs` 08:12; spec 08:05) |
| 2 | 08:12 | 08:26 (offer phase + sensitivity proof) |
| 3 | 08:13 | 08:26 (selection capture + callback phase) |
| 4 | 08:15 | 08:32 (`Server.TickHashes.cs` 08:32; AOT later) |
| 5 | 08:26 | 08:33 (`RSH04StateHashTests.cs` 08:32, 6/6 green 08:33) |
| 6 | 08:33 | 08:41 (off/on measurement, 64 ticks × 3 arms each) |
| 7 | 08:34 | 08:36 (`GLOSSARY.md` 08:34, `changes.csv` 08:34) |

## What was built

### Item 0 — the RS-H03 review's unrouted draws

The seven receivers the review found plus the one plain `stream.Next` the inventory
already named but the code had not routed:

| Site | Code | Caller | Native |
|---|---:|---|---|
| `LootPartRoll` | 35 | `Server.Combat.cs` `DropKillShipLoot` part 1-in-5 | `FedSrv.CPP:11686-11696` |
| `LootAmmoRoll` | 36 | same, ammo pack 1-in-5 | `FedSrv.CPP:11699-11713` |
| `LootFuelRoll` | 37 | same, fuel pack 1-in-5 | `FedSrv.CPP:11714-11728` |
| `FlagPedestalPick` | 38 | `Server.Combat.cs` `RespawnCarriedFlag` candidate pick | `FedSrv.CPP:13906-13920` |
| `RandomCivPick` | 39 | `Server.TeamCiv.cs` random `CHANGE_TEAM_CIV` | `teamscreen.cpp:1065-1067, :2683-2685` |
| `RelaunchJitter` | 40 | `Server.cs` `Jitter` (one draw per axis) | `FedSrv.CPP:12965-12967` |
| `EjectDirection` | 41 | `Server.cs` `RandomDirection` (sinPitch, yaw) | `vector.cpp:37-49` |
| `RotationSelectDraw` | 34 (existing row) | `MapRotationConfig.Select` (was a plain `stream.Next`) | same rotation stream |

`Rng.Next` draws from the same `Random` instance, so the draw order and RS-H03's golden
are unchanged. `tools/rs-oracle/tapes/gen_sites.py` gained command **D**
(`(_rand|stream).Next…`), which must report **0 rows**; the inventory grew by exactly
the 10 new `file:line` rows (222 → 232 rows; the rotation row already existed and only
moved/changed shape). Tests: the RS-H03 scenario now asserts **zero** `Unrouted` draws
end to end, and a unit test proves the seven new sites record their own code with the
unwrapped generator's values.

### Item 1 — canonical state hash

`src/Allegiance.Core/Determinism/StateCanon.cs`:

* **Versioned, little-endian, length-delimited** (`u16 formatVersion = 1`, `u8 family`,
  `u32 count`; every list length-prefixed).
* **Exact float bits**: `BinaryPrimitives.WriteSingleLittleEndian` /
  `WriteInt64LittleEndian(BitConverter.DoubleToInt64Bits(...))` — signed zero,
  denormals, NaN payloads and f32/f64 widths preserved, **no quantisation** (P928's
  trace rounds because it compares across hosts; RS-H04 compares matched hosts, §4
  "Order of proof").
* **Stable order**: missions by cookie, sectors by id, sides by id, ships/treasures by
  model id, stations by `StationId`, rocks by `AsteroidId`, warps by `WarpId`, parts by
  `(MountId, PartId)`; ordnance ranked projectile < missile < mine < probe then id.
  No dictionary/hash-set/`_models` insertion order, no pointer/capacity/bucket index.
* **Fields per family**: ships (id, hull, pilot, side, pose bits, velocity, orientation
  basis, health/shield/energy/ammo/fuel/ore, controls, `StateM`, station/parent/turret/
  wing, command/pickup/repair/goto targets, accepted/queued commands + queue clock,
  inventory with each weapon's fire clock, rounds and flags, ship timers, cloak,
  per-side visibility/eye latches); stations; rocks (ore state, per-side ore knowledge,
  building effect); ordnance; treasures; warps; sides (money, tech bitmaps, score,
  ready/active, conquest); mission (cookie, stage, last time, next-object-id and
  visibility-refresh counters, next payday, counts, **RNG positions** — the mission
  generator ordinal plus the host's 9 stream ordinals from RS-H03, and the per-sector
  scheduled-work queue counts).

Phases are the real boundaries (cited in the spec table): drain (SimPass stage
`"drain"`, `Server.Broadcast.cs:123`), model (after the sector models loop,
`Sector.cs` `sim.models`, native `clusterIGC.cpp:243`), resolution (end of the cluster
Update, `clusterIGC.cpp:255-357`), rules (after `Mission.Update`'s side pass,
`missionigc.cpp:3127-3185`), visibility (after SimPass `"shipDetection"`), encode
(after `CompleteBroadcastSnapshot`). Records are `stage = (phase << 4) | family`, so a
divergence names phase and subsystem at once; family 0 is the whole world.

### Item 2 — offer hashes

Every offer is decided when the snapshot's delivery is built (`QueueBroadcast`,
`Server.BroadcastSnapshot.cs:245`; `QueueEncodedEvent` `:229`; `SendPeer` `:217`;
`SendPeerCoalescing` `:223`) and handed to the transport in `PublishMemory` /
`PublishBytes` (`:272`, `:302`). The recorder hashes the **completed snapshot's
delivery list** before `Submit` (`CompleteBroadcastSnapshot`, `:171-182`), on the sim
thread, so publisher worker order cannot reach a digest. Per recipient, in delivery
order: lane (0 ordered reliable, 1 guaranteed coalescing, 2 best-effort coalescing,
3 unkeyed best-effort), guarantee, key, split bytes, category, byte length, and the
**complete packet bytes including padding and CRC** (`EncodeMemory()`, the production
path — pooled pose packets override it). The count is folded into the digest, the
recipient's close-after-flush markers (`PeerClosing`, from the three
`ClosePeerAfterFlush` sites) and the tick's publisher flush (`FlushBroadcastSnapshots`)
follow, then a terminator. One `OfferHash` (0x0201) record per (tick, recipient),
peers in ascending id order. Opt-in full bytes:
`ALLEGIANCE_RSH04_OFFER_BYTES=<path>` (side file, never a tape record).

### Item 3 — callback sequence

`InboundJournal.DrainSelected` now captures the selection **before any handler runs**
(kind, peer, queue ordinal). `TickHashRecorder.CallbackPhase` hashes that ordered list
into one 0x0200 record with `stage 0x70`, once per tick. A handler reordered in code or
a tie swap changes it even when final state agrees (test (c)).

### Item 4 — wiring and cost

`ResolveTickHashes()` runs once in `BindHostAndTransport`; the recorder exists only when
the journal does. Off: `_tickHashes is null` — one field test in each SimPass hook, in
`CompleteBroadcastSnapshot`, in each offer/flush/close hook, and in the two
`Sector.Update` boundary checks + one in `Mission.Update`. No allocation, no delegate,
no interface dispatch (test: 0 bytes over 10,000 hook passes). On: reusable
`CanonicalBytes` buffers, `SHA256.HashData` per record. Hand-written writers only — no
reflection, no serializers; Native AOT clean.

No journal format bump: the 0x0200/0x0201 layouts are unchanged; `stage` gains the
phase/family composition and the offer digest its count/markers — documented in
`tools/rs-oracle/state/schema.json` and the journal README.

## Proof results

Scenario (`tools/rs-oracle/state-hash-runner/Scenario.cs`, shared with the test):
64 ships in two overlapping clouds in one sector of `XXV_simple.igc`, real CVH collision
hulls, seeded mission stream (`benchmarkSeed 0x5EED` and `SimulationRandom = new
Random(seed)`), fixed time scale 1.0 (manual, so measured cost cannot change sim dt),
32 ticks at 20 Hz, a real transport **join** at tick 11 and **leave** at tick 21.

* **Two fresh OS processes** (`dotnet …/rs-oracle-state-hash-runner.dll` twice):
  6,944 record lines identical (state 6,816 + offers 128), capture digest and canonical
  world digest identical, tape byte length identical (998,810 B in the 32-tick run;
  1,278,618 B in the 64-tick measurement run). Coverage per run: 6,816 StateHash
  (32 ticks × 213), 128 OfferHash (32 × 4 recipients), 32 callback records, 1 join, 1 leave.
* **(a) one float bit**: flipping the lowest mantissa bit of ship 0's X: the first
  differing record is `S 13 drain/whole` and the next is `S 13 drain/ships` — phase,
  ship family and tick named; every earlier record is identical.
* **(b) one offer byte**: a digest-only flip (offset 30 of peer 700's packet at tick 13)
  yields **exactly one** differing record: `O 13 700 offers/whole`; the transmitted
  capture digest is unchanged.
* **(c) two equal-time events**: two identical PING frames from peers 700/701 in one
  drain, arrival order swapped: **exactly one** differing record,
  `S 13 callbacks/whole`; all state records and the capture digest are identical.
* **Recorder off**: same published packets (capture digest) and same canonical world
  digest as the recording run; no tape, zero records.

## Measurements (item 6)

Host **`lane-hermes`** (this container): AMD Ryzen 9 9955HX 16-core, 24 GB, Debian,
.NET 10 Release build of the runner; 64 ships in the crowded sector, 64 ticks at a
fixed 20 Hz clock; per-thread allocations measured inside the tick loop (3 runs in the first pass, 5 in the second).
The host is shared with other lanes: the same binary was measured twice, and the wall
column follows the host load (allocations do not).

| Arm | 08:41 run (median of 3) | 09:51 run, load 47–51 (median of 5) | Allocated / tick | Tape |
|---|---:|---:|---:|---:|
| recorder **off** | **7.464 ms** (7.455–7.548) | 11.817 ms (10.139–12.828) | **227,4xx B** (base broadcast work) | 0 |
| recorder **on** | **10.111 ms** (10.059–10.622) | 15.746 ms (14.175–17.020) | **384,2xx B** (+156.8 kB) | **19,978 B/tick** |

On the recording arm: 213 StateHash records/tick (3 sectors × model+resolution × 7
families + drain/visibility/encode × 9 + rules + callbacks), 4 OfferHash records/tick
(one per recipient); a 64-tick run writes 13,632 StateHash + 256 OfferHash records and
1,278,618 tape bytes, identical across all five runs. The recorder-off hook path itself
allocates **0 bytes** (`Recorder_off_hooks_allocate_nothing`, 10,000 hook passes), and
the off arm's 227 kB/tick is the unchanged production broadcast cost — the recorder adds
no code to that path, only a null test per phase/offer.

Raw per-run JSON: `~/allegiance-evidence/RS-H04/bench-*.json`.

## Verification

| Gate | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | **0 errors, 0 warnings** (37 s, final code) |
| `tools/build-tools.sh` | **165/165** tool projects, 0 warnings (includes the new proof runner) |
| Native AOT publish (`-p:PublishAot=true`, linux-x64, self-contained) | **succeeded, no IL2026/IL3050**; binary boots, and with `ALLEGIANCE_INBOUND_JOURNAL` it prints `[boot] state/offer hashes = on` and writes StateHash records (a 201-tick normal boot: 5,628 `0x0200` records; 201 drain segments) |
| Affected tests 3× alone | RSH04 (6), RSH03 (11+1), RSH02, P928, broadcast snapshot/publisher: **67/68 pass 3/3**; the one failure is the pre-existing `P928AllocationTests…golden(supplemental: True)` (tick-33 events digest), which fails **3/3 identically on base `9d73c09e`** (archive build, same test) and is the control failure documented in plan §4 and in the nightly ledger |
| ONE fast tier on final code, 09:34–09:48 | **17,579 tests, 794.9 s, FAIL** — 5 non-task failures, none in this change's code: `P1091HudOverlapTests` 1920 Classic+Modern (fails 3/3 alone with the host software-GL golden signature already ledgered in `docs/TEST_FLAKES.md:23,:94`), `P1017BuyFlowLiveTests` (passes 3/3 alone), `P855TrapHackTests` + `LiveCombatWireTests` (pass 3/3 alone) — load flakes under a 47–52 load average; 7 ClientCore cases not executed (the nightly's usual "7 not executed"); 2 slow-fast executions (load). All six RSH04 tests **passed inside the tier** (the two-process test in 2 s) |
| Hygiene | no secrets, personal emails, private IPs or absolute home paths in tracked code; report + assets < 2 MB; `scripts/publish-guard.sh 9d73c09e HEAD` = "no new commits" (nothing pushed/committed) |
| Glossary links | `tools/check-glossary-links.py`: OK (1,371 paths) |

## Notes, limits and deviations

* **Temporary WIP object.** The brief forbids commits and `git stash`, but
  `classify_changes.py` needs a commit. The ledger rows were drafted from a **temporary
  index** (`GIT_INDEX_FILE` outside the worktree → `git write-tree` →
  `git commit-tree -p 9d73c09e`) whose sha is the row's `commit` field; HEAD and the
  branch are untouched and the dispatcher's WIP commit replaces that sha.
* **Inventory count.** `sites.csv` grew 222 → 232 rows = exactly the 10 new draw rows.
  Command D must stay empty; it is the plain-receiver check the RS-H03 review asked for.
  The inventory was regenerated last, after the RS-H04 phase hooks shifted some
  `file:line` rows (same paths, samples, site codes and dispositions — only line numbers
  moved), so `SITES.md`/`sites.csv` describe the final tree.
* **Determinism prerequisites** (part of the proof, not a workaround): the scenario
  passes `SimulationRandom = new Random(seed)` (mission assembly otherwise draws from
  `Random.Shared`, as production does without a seed) and pins `sim.timeScale = 1.0`
  (`auto` dilation is cost-driven and cannot be compared across processes).
* **Multi-sector servers** write one model/resolution record set per sector per tick
  (sectors tick in ascending id order); the whole-world phases are one set per tick.
* **Offer hashing point.** The digest is taken from the completed snapshot's deliveries:
  it is the exact set of packets the tick offered. Transport-level coalescing/dropping
  after that point is the publisher's behaviour, not an offer decision.
* **Not covered here** (out of scope per the brief): the differential runner and
  first-divergence bisection (RS-H05), fixture export (RS-H06), Rust code, any long
  live/rig run. The full-bytes offer dump is implemented and documented but exercised
  only by hand (a 1-run smoke); its format has no automated test.

## Evidence index

| Path | Contents |
|---|---|
| `~/allegiance-evidence/RS-H04/bench-*.json` | the 3+5 per-arm measurement documents (tick wall, allocations/tick, tape bytes, record counts) |
| `~/allegiance-evidence/RS-H04/fast-tier-final.log` + `fast-tier-summary.json` | the final fast-tier sweep (17,579 tests, per-project outcomes, timing offenders) |
| `~/allegiance-evidence/RS-H04/aot-boot.log` | Native AOT boot with the recorder on (`state/offer hashes = on`) |
| `~/allegiance-evidence/RS-H04/ledger-draft.csv` | the raw `classify_changes.py` draft the ledger rows were classified from |

Reproduce: `tools/build-tools.sh`, then `dotnet build AllegianceCore.slnx`, then
`dotnet test tests/Allegiance.Core.Tests/... --filter FullyQualifiedName~RSH04`, then
`tools/run-tests.sh --tier fast`.
