# RS-H47 — Rust server port: treasure and goal objects (spawn/respawn, swept pickup, artifact/flag attribution)

Started **2026-12-08T05:30:58Z**; finished **2026-12-08T07:58:05Z** (UTC, actual `date` readings in the
receipts). Base `56fe8c81`; lane-mac lane; no commits, pushes or stash — changes remain in the working
tree. The five-hour cap is respected. Production C# and clients are unchanged; no Rust process backend
is enabled; no new dependency was needed (the brief's stop-condition never triggered).
`#![forbid(unsafe_code)]` stays (the allocation meter's unsafe forwarding lives only in its test binary,
the established pattern).

## Brief items

| # | Item | Status | Evidence (actual run output) | Start UTC | End UTC |
|---|------|--------|------------------------------|-----------|---------|
| 1 | Treasure port in `src/sim/treasure*` | done | `src/Allegiance.Server.Rust/src/sim/treasure.rs` (+ one declaration line in `src/sim.rs`): generation/respawn (weighted set choice, native placement + `TooClose`, amount normalization, fractional accumulator, neutral artifact respawn), analytical drift/expiry, the swept pickup pass + 128-unit grid, ordered candidates/winners, award tree, artifact/flag attribution, death drops. `cargo test --test treasure` 9/9, `--test treasure_alloc` 1/1 (zero steady-state allocation over 1000 tick+resolve cycles, 40 treasures, 2 ships) | 2026-12-08T05:30:58Z | 2026-12-08T07:12:40Z |
| 2 | Differential `tools/rs-treasure-oracle/` | done | strict `check.py --write` then strict: smoke 22 steps `b6fe4e7c…`, scripted 97 steps `7f5ce75d…`, live 2,418 steps `cf37dbb7…`; "all C#/Rust canonical bytes and owned source/golden hashes match". Cases: simultaneous pickup by two ships, indexed-grid corridor order, sector-boundary sweep, artifact carried then dropped on death, flag capture + own-side/carry refusals, respawn timer edges (accumulator + ExpireAt-exact), every treasure kind, award gates, wallet clamps, drops | 2026-12-08T05:55:00Z | 2026-12-08T07:55:38Z |
| 3 | Live-sourced run | done | the public RS-H36 1,200-tick `v1/combat.json` control/clock fixture (no world data of its own) re-targeted onto synthetic ships with treasure lines: 2,418 steps bit-equal C# vs Rust; 9 pickup events, 9 awards, 3 mid-run expiries; every treasure state and ship pose compared per tick (trace SHA `cf37dbb7…`) | 2026-12-08T06:20:00Z | 2026-12-08T07:55:38Z |
| 4 | Negative controls | done | compiled mutants (disposable crates, tree never patched): `swapped-candidate-order` caught at step 90 / ship 0 / field `pick` (expected `pick\|90\|0\|0\|5495\|1`, actual `…5497…`); `skipped-boundary-check` caught at step 95 / ship 0 / field `scan` (expected `scan\|95\|0\|0\|0\|a5511\|a5512`, actual `…\|1\|c23\|c24\|…`) | 2026-12-08T06:40:00Z | 2026-12-08T07:55:38Z |
| 5 | Performance note | done | [performance.json](RS_H47_assets/performance.json): treasure tick + sector resolve — Rust 53.90-55.03 ns/step, 0 allocations (counting-allocator proof + 4 KiB sensitivity control); C# 245.66-384.5 ns/step (contention-sensitive), 360 managed B/step (includes the bench harness's per-sector `ToArray` snapshots and reflection-`Invoke` boxing — the production pass reuses the grid; noted, not netted out) | 2026-12-08T07:05:00Z | 2026-12-08T07:15:19Z |
| 6 | C# goldens | done | `P928AllocationTests` (both Live cases) + `ShipKinematicsGoldenTests` 3× alone under the tiers lock: `Passed! - Failed: 0, Passed: 6, Skipped: 0, Total: 6` on all three runs (`.scratch/rs-h47/goldens-{1,2,3}.log`) | 2026-12-08T06:44:00Z | 2026-12-08T06:52:00Z |
| 7 | Ledger and glossary | done | glossary bullet (`tools/check-glossary-links.py`: OK, 1682 paths); [rs-h47-treasure.csv](../parity/rs-h47-treasure.csv) 20 test-only rows, LF only, `parity-scorecard.py`: 20/20 eligible+implemented; `changes.csv` 4 new rows (3 change rows + the classifier audit row), every row 11 fields (Python `csv` validated), commit `PENDING`, owner `RS-H47` incl. the audit row | 2026-12-08T07:00:00Z | 2026-12-08T07:14:00Z |

## Implementation and provenance

`src/Allegiance.Server.Rust/src/sim/treasure.rs` (one line in `src/sim.rs`) ports the C# treasure
slice at identical float widths and expression order — no FMA, no reassociation:

- **Motion**: the analytical constant-deceleration curves
  (`TreasureMotion.cs`; native `Igc/treasureIGC.cpp:18,221-259`), including the C# clamp-then-cast
  order and the `Vector::operator/` reciprocal-multiply division baked into `motion::Vector`.
- **Per-treasure state**: the `Treasure` constructor's created-at/expiry/`data with { Time0,
  CreateNow }` normalization and the `Model.Update` forward-clock guard with the model's own
  `last_update` as the sweep divisor (the differential caught a first-draft port that divided by
  a caller-supplied dt instead — fixed, and the corrected rule is what the goldens pin).
- **Generation** (`Mission.Treasure.cs:31-131`; native `missionigc.cpp:4125-4214`,
  `treasuresetigc.h:100-117`, `treasureIGC.cpp:46-92`): weighted set-entry choice, the fixed
  5000-radius placement with 1.05 expansion and the 3-tries/unlimited-flags refusal, the
  ship/mine/probe/ordnance + rock/station/warp `TooClose` forms, the cash/launcher/pack amount
  normalization, the 10-day flag vs 300+300u ambient lifetimes, the `NextObjectId` 71000
  namespace with the 65536 live-id scan, the fractional regeneration accumulator and the
  neutral artifact respawn (native's one-argument `Next(max)` draw form kept explicit through
  `TreasureRandom::next_max`).
- **Pickup pass** (`Sector.cs:1941-2013`): the eligibility gate, the lazy grid build, the
  ordered candidate walk with first-touch break + linear tail, the `Done` dedupe, the relative
  swept-segment test (including crossing trajectories, `treasureIGC.cpp:239-259`) and the
  rebuild-on-touch flag. The per-sector `_pendingTreasurePickups` queue lives on the sector
  (the differential caught a first-draft shared queue that lost one sector's pickups).
- **Grid** (`TreasurePickupGrid.cs`): 128-unit cells, the 16-treasure threshold, the 2^20
  domain bound, the 512-cell cap, sorted unique candidates — a pure accelerator (indexed ≡
  scalar within the domain guarantee; the negative control proves the guard's observation
  surface).
- **Awards** (`Server.Docking.cs:1066-1200`; native `FedSrv.CPP:13562-13641`): the flag refusal
  gates (`ServerHost.cs:1560-1569`), flag attribution (`ship.Flag = treasureId`), the one-shot
  part offer gate, the powerup pools through the RS-H40 resource view (`Ship.cs:531-548`), the
  cash wallet clamp for RS-H48 (`FedSrv.CPP:13609`), the flag/artifact secure counters
  (`Server.Combat.cs:3102-3121`; `FedSrv.CPP:13111-13159`) and the death drops
  (`Ship.cs:4614-4750`; `FedSrv.CPP:4380-4396,11694-11753`) with the native-order contact
  dispatch's treasure gate (`Sector.TickOrder.cs:228-235`) as a pure function — the contact
  queue's consumer wiring lands with RS-H39.

The C# driver links the **unchanged** production Core and calls real entrypoints
(`GenerateTreasure`/`PopulateTreasures`/`RespawnArtifact`, the private `RegenerateTreasures`,
`Treasure` motion via `Model.Update`, `Sector.ResolveTreasurePickups` +
`DrainTreasurePickups`, `Ship.CreateDropTreasure/CreateFlagTreasure/ApplyPowerup`, the Side
counters). Private/internal members are reached by reflection only. The production
`TreasurePickupGrid` is re-asked (Build/Query) to observe the pass's `built`/`queried`
decisions, then restored to the pass's post-finally state — a first-draft observation leaked
entries into the next pass and the differential caught it (stale ghost pickups). The only
mirrored host lines are the two cited Server one-liners (wallet clamp; secure counters).

## Exact transcripts

Canonical LF rows: `step|N|mode|outcome`, per-step `clock`/`sector`/`treasure`/`ship`/`side`/`grid`
dumps, `draw|N|op|min|max|bits` draw records (TapeSites order made explicit), `pick|N|sector|ship|
objectId|accepted` site-call order, `scan|N|sector|ship|queried|c…|a…` candidate/winner records,
`award|N|ship…|obj…|kind|…`, `destroyed|N|objectId|sector`. Floats are 8-hex IEEE f32 bits; times
16-hex f64 bits. No tolerance, quantization or NaN normalization anywhere.

| Tape | Steps/rows | SHA-256 (trace) |
|------|-----------:|-----------------|
| smoke | 22 | `b6fe4e7c9186691b2ef39e0cc7540495255b5f953c73bb0b4041df74eb21fd9f` |
| scripted | 97 | `7f5ce75dadd4dcb3effc0b7154a892eab1e132964e2b0a90cba4555f74167493` |
| live | 2,418 (1,200 ticks, 9 pickups, 9 awards, 3 expiries) | `cf37dbb7b09e99d20ab56cc6a48d70e960efc922a59795c3b84da9301e8d95fa` |

## Verification

- `cargo fmt --check` clean; `cargo clippy --workspace --all-targets --locked -- -D warnings` clean;
  `TMPDIR=/tmp cargo test --workspace --locked` 3× — 360 passing test results, 0 failures each run;
  `cargo deny --locked check`: advisories ok, bans ok, licenses ok, sources ok.
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: 0 Warning(s), 0 Error(s);
  `tools/build-tools.sh` green.
- C# goldens: `P928AllocationTests` (both Live cases) + `ShipKinematicsGoldenTests` 3× alone,
  6/6 passed each run.
- Existing oracle checks: see the sweep results below.
- Public repo hygiene: no secrets, no personal emails, no absolute home paths (evidence under
  `.scratch/...`), no private game data.

### Existing-oracle sweep

Every oracle the brief names, run from this worktree (`.scratch/rs-h47/oracles/summary*.txt`):

| Group | Result |
|-------|--------|
| strict `check.py`: rs-equipment, rs-fire, rs-economy, rs-contacts, rs-stage, rs-motion, rs-broadphase, rs-narrowphase, rs-tcp, rs-ingress, rs-output, rs-udp, rs-ws, rs-directory, rs-crypto-vectors | all OK |
| `check.py --write` once then strict: rs-team, rs-identity, rs-logon, rs-join (the brief's four; each had missing goldens on a fresh worktree — the writes added only the missing goldens, no tracked file changed) | all WRITE-OK + STRICT-OK |
| rs-igc `check.py` + `check_h24.py`, rs-cvh, rs-oracle/bundles, rs-oracle/schema | all OK |
| rs-udp-oracle/schedule | OK |
| `live.py`: rs-directory, rs-join, rs-team | all OK |

No existing oracle's pin of a C# source was stale on this base; no pin was refreshed. The new
`tools/rs-treasure-oracle/` is green under `--write`, strict and `--negative-controls`.

## Scope limits and notes

- The native-order collision-queue treasure dispatch (`Sector.TickOrder.cs:228-235`) is ported
  as the pure gate function `native_contact_pick`; the contact-queue consumer itself belongs to
  the RS-H39 wiring.
- The C# `NextObjectId` live-id scan covers every mission model; the Rust scan covers the
  mission's treasures only — the oracle's ships live in their own id namespace (900+) and can
  never collide with the 71000-seeded treasure sequence within any reachable allocation count.
- The powerup shield leg is gated on a mounted shield exactly like the C# `_parts.Any(Shield)`;
  the oracle ships carry no parts, so the leg is covered by the unit test, not the tapes.
- The C# bench number includes harness artifacts (per-sector treasure snapshots, reflection
  `Invoke` boxing); it is a note, not a like-for-like claim.
- No oracle manifest pins a shared file: `check.py`'s `owned_sources()` covers only
  `tools/rs-treasure-oracle/*`, `src/Allegiance.Server.Rust/src/sim/treasure.rs` and this
  lane's two test targets. No existing oracle's C# pin was stale on this base; none refreshed.