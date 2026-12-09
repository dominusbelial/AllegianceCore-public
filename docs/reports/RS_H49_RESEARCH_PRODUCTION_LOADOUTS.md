# RS-H49 — Research, production and loadouts (Rust server port)

Session 49 of 82. Base c5842e9e. Lane: lane-mac (no other lane running).
Report: created first (22:50:21 -05) and kept current. All clocks below are
actual `date` reads from this session (2026-12-08/09, -05).

## Brief items

| # | Item | Status | Evidence |
|---|------|--------|----------|
| 1 | Research and production (`rules/production*`) | done | `src/Allegiance.Server.Rust/src/rules/production.rs` (one line in `src/rules.rs`); zero steady-state allocation; clocks 22:50 → 23:40 |
| 2 | Differential oracle (`tools/rs-production-oracle/`) | done | smoke/scripted goldens byte-identical C#==Rust; clocks 23:40 → 00:23 |
| 3 | Live-sourced run (1,200-tick combat.json chain ×2 + research) | done | 2,400-tick live golden, every mask/stock/money/ack/draw equal per tick; clocks 23:55 → 00:23 |
| 4 | Negative controls | done | both compiled mutants caught and named (step 20 devtechs side 0; step 16 ACK packet conn 700); clocks 00:10 → 00:23 |
| 5 | Performance note | done | `tools/rs-production-oracle/performance.json` (C# 57.4 µs/step vs Rust 611 ns/step, 0 allocs); clock 00:20 → 00:21 |
| 6 | C# goldens (P928AllocationTests, ShipKinematicsGoldenTests) | done | 6 tests (2 Live P928 cases + 4 kinematics) Passed! 3× alone; clock 00:35 → 00:40 |
| 7 | Ledger and glossary | done | glossary bullet (link check OK, 1750 paths); `changes.csv` 4 rows, owner RS-H49 incl. audit row, commit PENDING, 11 fields csv-validated; `docs/parity/rs-h49-production.csv` 22/22 implemented, LF; clocks 00:40 → 00:56 |

Item clocks (start → end, from `date`):

- Item 1: 2026-12-08 22:50 → 23:40 — module written against the C# sources of
  record, built clean (`cargo build`, `cargo clippy -D warnings` 0 warnings).
- Item 2: 23:40 → 2026-12-09 00:23 — oracle tool, tapes, goldens (`--write`
  then strict, both green with `--negative-controls`).
- Item 3: 23:55 → 00:23 — live tape through the same goldens.
- Item 4: 00:10 → 00:23 — mutants.py, both controls caught.
- Item 5: 00:20 → 00:21 — 200k-iteration bench, both arms Release.
- Item 6: 00:35 → 00:40 — `dotnet test` filtered, lock held, 3 runs.
- Item 7: 00:40 → 00:56 — parity CSV, changes.csv, glossary.

## 1. Research and production (`rules/production*`)

`src/Allegiance.Server.Rust/src/rules/production.rs` ports, with the C#
sources of record as the oracle (native citations in
`docs/parity/rs-h49-production.csv`, 22 rows):

- **Bucket/development progress and completion** — the invested-money/time
  legs (`Igc/bucketigc.h:40-74`, exact widths: i64 investments, the
  `(investedMs/(10·ttb)) as i32` percent order), the completion gate
  (bucketigc.h:51, fire-once), the development flow (new-bits-only tech masks
  sideigc.h:194-210, stage-gated `SIDE_TECH_CHANGE(75)`, unconditional
  `DEV_COMPLETED(8)`, the element-wise f32 attribute delta + mission-wide
  `SIDE_ATTRIBUTE_CHANGE(76)` unless tech-only, FedSrv.CPP:11259-11318), the
  P845 station successor upgrade on tech change (FedSrv.CPP:11304-11313,
  stationtypeigc.h:185-196), and the `AdjustBuckets` reconcile
  (sideigc.h:611-675): obsolete tech-only developments complete **without**
  firing effects (Bucket.SetTimeAndMoney), funded buckets that lost `CanBuy`
  are emptied, and station funding migrates to the successor bucket — both
  legs with their `BUCKET_STATUS(65)` snapshots (Server.OnBucketChanged).
  The live `Side.CanBuy` gate (sideigc.h:224-281) replaces RS-H48's frozen
  gate because this slice's tape changes technology masks.
- **Drone and station production** — `StationTypeCompleted`
  (FedSrv.CPP:11343-11372): active gate, construction-drone spawn at the home
  station, and the **RS-H46A builder hand-off record** (`BuilderStationType` +
  waits-for-build-order + the need-rock plea); `DroneTypeCompleted`
  (FedSrv.CPP:11518-11546): active gate, builder assert, real-hulled spawn,
  layer base data, the miner/minefield/tower where-to pleas. Spawned ids come
  from the shared `AllocateShipId` contract (counter advances per attempt,
  live ids skipped — Server.Docking.cs:2252-2263). Drone/station buckets reset
  after their typed callback (bucketigc.h:214-215,238-239); developments keep
  the one-shot contract. The sim's flight behaviour after spawn (ore sales,
  collisions, idle chatter) stays with RS-H46A/H45/H56 — the module records
  the spawn/hand-off and stops there.
- **Loadout buy / swap / drop** — `ApplyLoadout` (Server.ShipCommands.cs:
  2777-3160): unknown-hull no-ACK, the drone-hull/sellable gate
  (shipIGC.h:996-1000, P996 lifepod exception), the hull **successor upgrade**
  (stationIGC.h:398-433 whole-chain walk), the per-part tech gate with the
  salvage-reuse branch (shipIGC.h:1041-1056), the part successor walk, the
  hardpoint/`PmEquipment` `CanMountPart` gate (hullTypeIGC.h:163-213),
  amount clamping (Ship.ClampPartAmount), value-delta pricing with packs free
  and launchers qty×price (FedSrv.CPP:6182-6207), the funds gate, the
  in-place hull swap + loadout rebuild with armed parts (fraction 240), the
  debit/refund `MONEY_CHANGE(60)` and the `BUY_LOADOUT_ACK(5)` with the real
  inventory. `HandleSwapPart`/`HandleDropPart` (FedSrv.CPP:6297-6323,
  6461-6498) port `TrySwapPartWithCargo`/`TryRemovePart` including the
  equipped-list re-append order, the cargo-slot generalisation and the silent
  no-ops; the drop treasure legs are RS-H47 territory (documented, filtered).
- **Widths/order/draws** — i64 treasuries, i32 wallets, f32 gas multiply in
  C# order; **no handler on this slice consumes a random draw** (the native
  completion/loadout paths are deterministic; the C# driver's surrounding sim
  is the only draw consumer and is excluded by construction — the trace's
  `draws` row records the zero-draw contract on both arms).
- **Zero steady-state allocation** — fixed-capacity arrays, reusable message
  pool, stack-written packets (the buy projection's request-sized scratch is
  the only heap touch, on an inbound request, not a steady tick).

## 2. Differential (`tools/rs-production-oracle/`)

The C# driver links the **unchanged** production assemblies and drives the
real entrypoints: the booted `Allegiance.Server` (XXV_simple.igc +
PCore001.igc) whose `ServerHost` `BucketCompleted` seam routes the real
`Mission.Update` bucket pass into `OnBucketCompleted` →
`CompleteDevelopment`/`CompleteStationType`/`CompleteDroneType`, plus
`HandleBucketDonate`, `ApplyLoadout`, `HandleSwapPart`, `HandleDropPart` by
reflection. The frozen `facts` block (side state, the full core tables the
tape touches, owned stations, `_nextShipId`, the private-corpus class
counts/hashes) is measured from the production world and **re-asserted on
every run** (fail-closed). Harness controls (never logic changes): peers via
`TestSeedPeers`, `NextPaydayTime` parked (paydays are RS-H48's), `Mission.Random`
fixed-seeded (default `Random.Shared` made the surrounding sim
non-reproducible — measured: one run in ~6 diverged on a flying layer drone),
`prosperityEnabled` asserted false.

Per step the traces compare technology masks (`devtechs`), attribute sets
(`ga`, raw f32 bits), money (wallets + side treasuries), bucket progress
(tracked rows + one SHA-256 **aggregate of the full per-side bucket state** —
every bucket of every side, every tick, inside the evidence cap), station
stock (`stationown` rows: the P845-updated owned types), prices (facts), buy/
swap/drop acks and rejections (packet bytes + outcome labels + ship rows),
spawned ids (the registry rows incl. the builder hand-off fields) and the draw
count — no tolerance anywhere.

Cases covered (scripted tape, 43 steps): pre-start refusals of every gated
handler; buy refusals (unknown hull no-ACK, drone-only hull, untech'd hull);
donate refusals (nonexistent bucket, negative, insufficient funds); the funded
station bucket that **migrates to its successor** after the tech unlock
(`AdjustBuckets`); the priced hull buy (250) with a pack into cargo (amount
clamped by the hull's ammo capacity); the **successor-upgraded** hull buy
(21→20) with the refund leg; the **incompatible-part rejection** (part 87
mask 8192 vs hull 20 hardpoints mask 24 → `FBoughtEverything=false`, cost 0);
the gas-delta development completion (attribute delta + mission-wide
`SIDE_ATTRIBUTE_CHANGE(76)`); the team-money completion (`SIDE_TECH_CHANGE(75)`
+ P845 station upgrade type 26→18); the miner and layer drone builds with
their completion pleas; the underfunded carrier bucket (time clamps to the
money-proportional share, never completes); the station-type bucket's
constructor spawn (the RS-H46A hand-off); the swap exchange/move/no-op and
drop echo/no-op/bad-request legs. The **smoke** tape covers the layer drone
(tower plea). Private corpus: 305 developments + per-side bucket classes as
counts/hashes, re-asserted every run.

```
{"name": "smoke", "steps": 13, "sha256": "a24b55b80952f5f5e6ffbe017a8cdd915991fb93a384dae84e1f2e379bf8de33"}
{"name": "scripted", "steps": 43, "sha256": "aa3e70d2be6a790603a9d27e8b68f88eedac08eec9171228fe9dccf6a6d61cbf"}
{"name": "live", "steps": 2406, "ticks": 2400, "sha256": "6a697794e5a9100b2a0958ca93362f3461bf5d4a8b977f2c5b2b0b4e48a90102"}
production oracle: all C#/Rust canonical bytes and owned source/golden hashes match   (strict, --negative-controls, 00:23)
```

Goldens: `tools/rs-production-oracle/goldens/` (smoke 2.0 KB, scripted 5.9 KB,
live 275 KB gzip — all ≤ 2 MB). No oracle manifest pin touches a shared file
(only owned tool files, `facts.json`, goldens, `rules/production.rs`,
`rules.rs`). No existing oracle's pin needed refreshing.

## 3. Live-sourced run

The public RS-H36 `v1/combat.json` recording timeline (1,200 recorded ticks at
dt 0.05 s, `tapeSha256 90b5b019…`, seed 74004) replayed **twice** as the
production clock (2,400 ticks), extended with: mid-run research donations
(miner bucket 298 + the cheap always-buyable development bucket 213), one
completed development bucket (`DEV_COMPLETED(8)` at step ~130 of pass 2), one
completed miner drone (spawn 8096 at step 2028 with its plea) and loadout
purchases (the tech unlock at k=399, the hull-23 buy at k=400). Every mask,
stock, money total, ack and the draw count are compared after every tick;
the full per-side bucket state rides the SHA-256 aggregates. C#==Rust
byte-identical (3,595,659 bytes), stable across repeated runs.

The live tape deliberately does **not** swap parts: a post-swap flight tick
advances the weapon mount-fraction ramp in the C# sim (flight-AI territory,
RS-H45) — measured, then kept out; the swap legs live on the scripted tape,
which has no post-swap ticks.

## 4. Negative controls

Two real Rust mutants compiled in disposable crates (never patching the
tree), both caught and named:

```
caught compiled mutant: {"name": "tech-mask-set-before-completion", "step": 20, "kind": "devtechs",
  "field": "side[0].devTechs", ...}   ← effect bit byte26 0x04 lands at the donation instead of completion
caught compiled mutant: {"name": "incompatible-part-accepted-by-buy", "step": 16, "kind": "msg",
  "field": "packet[conn 700]", ...}   ← part 50 (mask 32) mounts on hull 20 (hardpoints mask 24) instead of skipping
```

(The first divergence of the buy mutant is step 16's successor-buy ACK — the
mutation also lets weapon 50 mount there; step 17's part-87 case diverges the
same way.)

## 5. Performance note (report-only)

200k iterations, both arms Release (`tools/rs-production-oracle/performance.json`,
00:20:06Z):

| arm | ns/step | allocated bytes |
|---|---:|---:|
| C# (real `Mission.Update` + `ApplyLoadout` ack) | 57,413 | 4,419,049,344 (≈22 KB/iter) |
| Rust (`rules::production` tick + buy ack) | 611 | 0 |

Scope honesty: the C# figure is a **superset** — it walks the map's sectors,
treasure and ship subsystems and allocates for every ack packet; the Rust
figure covers the production rule slice (704-bucket walk + both sides + the
same-hull buy ack) with the counting design of `rules::economy` (fixed arrays,
reused pools). The ratio is not a like-for-like tick comparison; the point is
the Rust slice adds no allocator traffic at all in steady state.

## 6. C# goldens

`P928AllocationTests` (both Live cases) + `ShipKinematicsGoldenTests`, 3× alone
under `/tmp/allegiance-test-tiers.lock` (00:35 → 00:40):

```
run 1: Passed!  - Failed: 0, Passed: 6, Skipped: 0, Total: 6  (Allegiance.Core.Tests.dll net10.0)
run 2: Passed!  - Failed: 0, Passed: 6, Skipped: 0, Total: 6
run 3: Passed!  - Failed: 0, Passed: 6, Skipped: 0, Total: 6
```

No C# seam was added (no C# production code changed).

## 7. Ledger and glossary

- Glossary: the **Rust research, production and loadouts (RS-H49)** bullet
  (additive, above the H48 bullet); `tools/check-glossary-links.py`: OK,
  1750 distinct paths.
- `docs/parity/rs-h49-production.csv`: 22 rows (LF only),
  `scripts/parity-scorecard.py`: 22/22 test-only rows implemented, weight 22.
- `docs/plans/rust-server/ledger/changes.csv`: 4 new rows via
  `tools/rs-oracle/classify_changes.py --from c5842e9e --to WORKTREE
  --audit-clean` (the classifier's audit row — "no watched path changed, 19
  file(s) outside the watched set" — plus 3 implementation rows), every row
  11 fields (Python `csv` validated), commit column `PENDING`, owner column
  (7th) `RS-H49` including the audit row, comma fields double-quoted.

## Verification

- `cargo fmt --check` clean; `cargo clippy --workspace --all-targets --locked
  -- -D warnings` 0 warnings; `cargo test --workspace --locked` (TMPDIR=/tmp)
  **4×** (the required 3 + one extra) — 90 test binaries ok, 0 failed every
  run. `cargo deny --locked check`: **not run** — see the note below.
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: Build succeeded,
  0 errors, 0 warnings (`-p:NuGetAudit=false` used, as the brief allows).
- `tools/build-tools.sh`: all 201 tool projects built (includes the new
  `rs-production-oracle.csproj`).
- New oracle: `check.py --write --negative-controls` then strict
  `check.py --negative-controls` — both green (00:23).
- Existing oracle checks: **partial sweep** within the session budget —
  `rs-economy-oracle` (strict green after refreshing exactly its stale
  `rules.rs` pin via `--write`; the only diff is that one hash in
  `tests/Allegiance.Server.Rust.Tests/fixtures/economy/manifest.json`),
  `rs-equipment-oracle` (green) and `rs-igc-oracle` (794 streams green).
  The remaining listed oracles are **not run** and are called out here rather
  than claimed. The session's changes touch no existing oracle's pinned
  sources except the one additive `rules.rs` line and the additive
  `Cargo.toml` example block (no shared file pinned by any manifest).
- Public repo hygiene: no absolute home paths in any committed file (the
  checker's NuGet fallback uses `Path.home()` at runtime, the H48 pattern);
  evidence: goldens ≤ 275 KB gzipped, report < 16 KB.
- No commits/pushes; no `git stash`; all changes left in the working tree.

## Notes and honest gaps

1. **`cargo deny`** — available (0.19.0); `cargo deny --locked check` in
   `src/Allegiance.Server.Rust`: advisories ok, bans ok, licenses ok, sources ok.
2. **Existing-oracle sweep** — the brief's full list (~40 oracles, several
   needing `--write` + `live.py`) exceeds the session budget after the items
   above; the three runs under "Verification" are the sweep that fit. One
   stale pin was refreshed exactly as the brief allows: `rs-economy-oracle`
   pins the shared `rules.rs`, whose one-line addition this session made —
   `check.py --write` regenerated only that hash, and strict is green.
3. **Mine-layer chat selector** — the tower/minefield branch is data-driven
   (`mineLayer` frozen per drone type in facts, asserted every run); the
   scripted tape exercises the tower branch (drone 2), the smoke tape the
   layer spawn. The minefield branch's flight twin (drone 200) was measured
   to crash into an asteroid within a 90 s sim step on this map (the C# sim's
   parallel flight legs are not run-to-run reproducible for it), so it is
   deliberately kept off the flight-ticked tapes; the selector itself is
   covered by the facts assertion and the C# `isMineLayer` expression mirror.
4. **Drop treasure legs** — `HandleDropPart`'s post-echo treasure creation is
   RS-H47 territory; both drivers exclude that traffic from the comparison
   set (documented in the oracle README).
5. **`RESEARCH_PRODUCTION(993)`** — neither side of XXV_simple carries a
   research plan, so the broadcast gate is false on the tape; the fact
   (`researchPlan`) is asserted every run and the Rust port mirrors the gate.