# RS-F06: rotation seed draws use `Next()`, not `Next(Int32.MaxValue)`

- Repo: `AllegianceCore` (public)
- Base: `base/rs-f06` @ `977145ee` — "RS-H69B: coverage audit and per-family integration replay (gap inventory)"
- Owner: RS-F06
- Start: 2026-12-11 17:15:36 UTC
- End: 2026-12-11 17:49:09 UTC (cap 3 h)
- No commits, pushes or stashes; everything left in the working tree.

## Brief items

| Item | Done | Actual run evidence |
|---|---|---|
| 1. Civ seed uses `next_i32()`; C# cite in comment; unit test proving a differing seed | done | New test `seed_draws_are_next_not_next_int32_max` finds seed 249 (draw 2: `Next()`=1886695680 vs `Next(Int32.MaxValue)`=1886695679). **Pre-fix**: `assertion left == right failed: successor seed must be Next() — left: Some(1886695679), right: Some(1886695680)` at `rotation.rs:185`. **Post-fix**: `test result: ok. 11 passed; 0 failed` (`cargo test --locked --test rotation`); 3× alone: 3 × `1 passed; 0 failed`. C# cite in the `next_civ_seed` doc comment (`Server.Lifecycle.cs:1427-1439`, draw at `:1430`). |
| 2. Successor seed fixed the same way; every other `next_max(i32::MAX)` under `rules/` audited with C# counterpart + verdict | done | `drawn_seed` now `stream.next_i32()` citing `MapRotationConfig.cs:120` (`Rng.Next(state.Stream, TapeSites.RotationSeedDraw)` → `Random.Next()`); same test asserts the successor-seed side (match 2 `map_seed` == draw 2). Audit table below; one wrong site left unedited (`rules/rotation/world.rs:122`) listed as a finding. |
| 3. `tools/rs-rotation-oracle/check.py` strict + negative controls pass; new scenario fails before / passes after | done | Pre-fix (reverted `select.rs`, new scenario in place): `seed-draw-divergence: C#/Rust differ at [1].state.matchup.civSeed: 221892128 != 221892127`. Post-fix `--write`: `seed-draw-divergence.script: 8 rows / 32 rotation-plane packets byte-equal`; both controls caught; `H52B independent restart/rotation oracle clean (47 scripted rows, 228 rotation-plane packets, 8 scripts)`; default-mode rerun identical. |
| 4. Pins: repin invalidated `select.rs` pins; integration oracle before/after inventory | done (with one deviation, explained below) | Rotation oracle: its own `check.py --write`; the 7 committed goldens byte-identical (`git diff --stat -- tools/rs-rotation-oracle/goldens` empty; only the new `seed-draw-divergence.json`/`scripts/seed-draw-divergence.json` added). Integration oracle: `check.py --write` once, then `check.py` twice (the second run per the drift clause); `matchplay-rotation`'s civ-draw finding disappeared but the family keeps a finding at `rng.draws.mission[4].argumentA` — a third `next_max(i32::MAX)` site in RS-H69I-owned `src/server/world.rs:164`. Inventory below. |
| 5. Ledger rows via `classify_changes.py`, owner `RS-F06`, validated with Python `csv` (11 fields) | done | `--from base/rs-f06 --to WORKTREE --audit-clean` emitted 1 audit row (the 825-path watched set is C#/tools-only; this diff touches no watched path). Appended with 7th field `RS-F06`, commit `PENDING`. Validation: `704 rows (incl. header), all 11 fields; appended 1 row(s)`. |

## The bug

RS-H69B's `matchplay-rotation` replay recorded the civ-seed draw with `argumentA`
**0** in C# and **2147483647** in Rust. C# draws both rotation seed values with the
two-argument `Rng.Next(rng, site)` overload (`TapeSeam.cs:429-430` → `rng.Next()`),
i.e. **one raw subtractive sample**, while Rust drew
`stream.next_max(i32::MAX)` = `(next_double() * Int32.MaxValue) as i32`, which
round-trips the sample through a double and can land one off:

- `Server.Lifecycle.cs:1427-1439` `NextCivSeed` → `Rng.Next(stream, TapeSites.CivSeedDraw)` (`:1430`) — raw `Next()`.
- `MapRotationConfig.cs:104-126` `NextMap` → `Rng.Next(state.Stream, TapeSites.RotationSeedDraw)` (`:120`) — raw `Next()`.

`data/net_random.rs:80` already had `next_i32()` = `Next()`. RS-H69B's single sample
matched by chance: none of the oracle scenario seeds (424242, 9001, 31337, 5252,
5253, 6161) has a differing draw in the first four draws (verified by emulating the
port in lockstep; the rotation-oracle goldens are byte-identical after the fix).

## Item 1/2 — the fix

`src/Allegiance.Server.Rust/src/rules/rotation/select.rs`, the only production file
changed:

- `next_civ_seed`: `stream.next_max(i32::MAX).expect(...)` → `stream.next_i32()`,
  doc comment now cites `Server.Lifecycle.cs:1427-1439` and the `Random.Next()` shape.
- `next_map` `drawn_seed`: same replacement, comment cites `MapRotationConfig.cs:120`
  and `TapeSites.RotationSeedDraw`.

`tests/Allegiance.Server.Rust.Tests/rotation.rs`:

- `cycle_rotation_advances_and_consumes_one_seed_draw_every_match`: expected seed
  changed from `next_max(i32::MAX)` to `next_i32()` (seed 424242 happens not to
  diverge, so it passed either way; the expectation now names the right function).
- New `seed_draws_are_next_not_next_int32_max`: searches deterministically for a seed
  whose second raw draw differs between the two functions (finds **249**), then drives
  a `Rotation` (cycle map rotation seed 249, civ seed 249) for three matches and
  asserts match 2 `map_seed` == `Next()` draw 2 (≠ the `Next(Int32.MaxValue)` draw 2)
  and match 3 `civ_seed` == `Next()` draw 2 — exposing **both** fixed sites.

### Item 2 audit — every `next_max(i32::MAX)` under `src/Allegiance.Server.Rust/src/`

| Site | C# counterpart | Verdict |
|---|---|---|
| `rules/rotation/select.rs:573-578` (`next_civ_seed`) | `Server.Lifecycle.cs:1430` `Rng.Next(stream, CivSeedDraw)` → `Next()` | **Wrong — fixed** (in `select.rs`) |
| `rules/rotation/select.rs:707-710` (`drawn_seed`) | `MapRotationConfig.cs:120` `Rng.Next(stream, RotationSeedDraw)` → `Next()` | **Wrong — fixed** (in `select.rs`) |
| `rules/rotation/world.rs:118-123` (successor-world fixed-map seed from the mission RNG) | `Server.Lifecycle.cs:1534` and `:1659-1662` `Rng.Next(stream, MapSeedFromMission)` → `Next()` | **Wrong (same class) — NOT fixed**: outside `select.rs`; **finding for Claude** (below) |
| `server/world.rs:161-164` (`rotate`, production rotation path) | same `Server.Lifecycle.cs:1659-1662` | Out of audit scope (`src/server*` is RS-H69I's while this runs; not under `rules/`). **Finding for Claude** — it is the draw now flagged by the integration oracle (below) |

Not `next_max(i32::MAX)` and therefore correct as-is: the index draws
`select_goal`/`next_map` use `next_max(len - …)`, matching C# `Rng.Next(rng, site, max)`
→ `rng.Next(max)` (`GoalRotationConfig.cs:56-58`, `MapRotationConfig.cs:51`).

### Findings for Claude (out of RS-F06 scope)

1. `rules/rotation/world.rs:122` and `server/world.rs:164` both draw the fixed-map
   seed with `next_max(i32::MAX)`; the C# counterparts (`Server.Lifecycle.cs:1534`,
   `:1659-1662`, `TapeSites.MapSeedFromMission`) are raw `Next()`. Both should become
   `next_i32()`. `server/world.rs` is RS-H69I-owned; `rules/rotation/world.rs` is
   outside this brief's edit set. The rotation oracle never exercises the
   `world.rs` fallback (every scenario supplies an explicit map seed), so only the
   integration replay sees it — as `rng.draws.mission[4].argumentA` below.
2. `tools/rs-integration-oracle` C# reference shows run-to-run packet-arrival-order
   drift (fmids 57/214/218 swap between families across runs) — RS-F05 reproducibility
   territory; observed twice below in different families.

## Item 3 — oracle proof

No existing scenario exposes the difference (see above), so `check.py` gained one
public scenario, `seed-draw-divergence`: cycle map rotation **seed 249** (second
successor-seed draw diverges: 1886695680 vs 1886695679) and game-0 **civSeed 106**
(first civ-stream draw diverges: 221892128 vs 221892127); both divergences land on
match 2, so one rotation exposes both fixed sites. Golden generated by the oracle's
own `--write` path (`tools/rs-rotation-oracle/goldens/seed-draw-divergence.json`,
script `tools/rs-rotation-oracle/scripts/seed-draw-divergence.json`).

The `successor-seed-from-wrong-draw` negative control's search anchor moved with the
fix (`let drawn_seed = stream.next_i32();`); its mutation and both scripts are
unchanged. No existing comparison was loosened.

**Before the fix** (fix temporarily reverted in the working tree, no stash;
`python3 check.py --write --skip-controls`):

```
fixed-map-random-civs.script: 8 rows / 32 rotation-plane packets byte-equal
...
map-random-goal-random.script: 8 rows / 32 rotation-plane packets byte-equal
seed-draw-divergence: C#/Rust differ at [1].state.matchup.civSeed: 221892128 != 221892127
```

**After the fix** (`python3 check.py --write`, then `python3 check.py --no-build`):

```
seed-draw-divergence.script: 8 rows / 32 rotation-plane packets byte-equal
negative control index-does-not-advance: caught at map-cycle-goal-cycle field [1].state.homes[0][0]: 1061 != 1051
negative control successor-seed-from-wrong-draw: caught at map-cycle-goal-cycle field [0].state.matchup.map: ' map=m2xspiderw.igc mapSeed=1044504899 rotation=cycle#0 rotationMatch=1 rotationSeed=424242' != ' map=m2xspiderw.igc mapSeed=100 rotation=cycle#0 rotationMatch=1 rotationSeed=424242'
H52B independent restart/rotation oracle clean (47 scripted rows, 228 rotation-plane packets, 8 scripts)
```

## Item 4 — pins

### `tools/rs-rotation-oracle` (repin)

Repinned with its own `check.py --write` after the fix. The seven committed goldens
are byte-identical — `git diff --stat -- tools/rs-rotation-oracle/goldens` shows
nothing; the only golden change is the new `seed-draw-divergence.json` (and its
script). Repin list:

- `tools/rs-rotation-oracle/goldens/{fixed-map-random-civs,invalid-map-name,invalid-mapgen-type,many-peers,map-cycle-goal-cycle,map-one-entry,map-random-goal-random}.json` — repinned, **byte-identical** (no scenario seed diverges in its draws).
- `tools/rs-rotation-oracle/goldens/seed-draw-divergence.json` — **new**, written by the oracle's own `--write` after the fix.

### `tools/rs-integration-oracle` (one `--write`, then default mode)

`check.py --write` (after the fix; rebuilt Rust server + C#):

```
NEGATIVE_CONTROL extra-mission-draw caught family=logon-identity stream=mission expected=31 actual=32 outgoing-bytes-identical=true
INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=0
```

`--write` also rewrote `goldens/csharp.json.gz`; decompressing old vs new shows the
only change is a UDP arrival-order swap of fmids 57/218 at `matchplay-rotation`
`connections[0].packets[73..74]` — C#-side observation nondeterminism, not a
behaviour change (C# untouched).

**Before/after findings inventory** (11 families before, 11 after; all families other
than `matchplay-rotation` byte-identical in `findings.json`):

| Family | Before (`first`) | After (`first`) |
|---|---|---|
| matchplay-rotation | `rng.draws.civ[0].argumentA` — Rust 2147483647 vs C# 0 (owner RS-H52B) | `rng.draws.mission[4].argumentA` — Rust 2147483647 vs C# 0 (owner RS-H52/RS-H52B/RS-H69E) |
| admin-console, docking-transit, economy-production, fire-combat, flight-motion, join-team, metrics-output, social-chat, update-staging, visibility-broadcast | unchanged | unchanged |

**Deviation from the brief's expectation**: the civ-seed draw finding (this brief's
subject) disappeared — the civ stream now matches (`civ: 1` draw, `argumentA` 0 both
sides) — but the family does **not** leave the inventory. Its first divergence moved
one draw later to `rng.draws.mission[4].argumentA`: the successor map-seed draw from
the mission stream, produced by `src/server/world.rs:164` (`next_max(i32::MAX)`)
against C# `Server.Lifecycle.cs:1659-1662` (`Rng.Next(fileSeedStream,
MapSeedFromMission)` = `Next()`). That file is RS-H69I-owned (`src/server*`) and
outside this brief's edit set, so the residual finding is reported as a finding
above instead of fixed. The fixture (`normal-game.json`) has no `showcase.mapRotation`,
so this draw is the fixed-map mission-stream seed draw, not a `select.rs` site.

Default-mode runs (per the drift clause — run 1 reported C# reference drift in
another family, so it was re-run once; both runs reported):

```
run 1: INTEGRATION_ERROR persistent C# reference drift: {"field": "csharp-reference.economy-production.connections[0].packets[110]", ... "fmid": 218, ... "actualFmid": 176}
       INTEGRATION_ERROR first-divergence inventory differs
       INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=2

run 2: INTEGRATION_ERROR persistent C# reference drift: {"field": "csharp-reference.admin-console.connections[0].packets[33]", ... "fmid": 57, ... "actualFmid": 214}
       INTEGRATION_REPLAY families=12/12 equal=1 findings=11 errors=1
```

The drift moves between families/positions across runs (economy-production fmids
218/176, then admin-console fmids 57/214) with `equal=1` and a stable 11-finding
inventory — arrival-order nondeterminism on the C# side, RS-F05's reproducibility
subject; run 2 shows no inventory mismatch against the repinned `findings.json`.

## Item 5 — ledger

`python3 tools/rs-oracle/classify_changes.py --from base/rs-f06 --to WORKTREE
--audit-clean` emitted one row (the oracle manifest's 825-path watched set contains
no Rust paths; this diff touches none — `MapRotationConfig.cs`/`GoalRotationConfig.cs`
are watched but unmodified, C# being the oracle). Appended to
`docs/plans/rust-server/ledger/changes.csv` with the 7th field `RS-F06` on every row
(including the audit row), commit column `PENDING`:

```
PENDING,no watched path changed (9 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-F06,next review (<=2 working days),,,outstanding
```

Validated with Python `csv`: `704 rows (incl. header), all 11 fields`.

Additive glossary row: the RS-H52B entry in `GLOSSARY.md` now records the RS-F06
draw-shape rule and the new scenario; `tools/check-glossary-links.py` →
`GLOSSARY.md link check OK (1933 distinct paths checked)`.

## Verification (from `src/Allegiance.Server.Rust`)

- `cargo fmt --all --check` → clean (after one `cargo fmt --all` pass on the new test).
- `cargo clippy --workspace --all-targets --locked -- -D warnings` → clean; same with
  `--all-features` → clean.
- `TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast` →
  **binaries=119 passed=885 failed=0 ignored=2**.
- New test alone 3×: `1 passed; 0 failed` each run.
- Oracles used `ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork` (rotation oracle sets it
  itself in `check.py`); no literal `core` anywhere; no `--core` flag exists for these
  two oracles.

## Working tree at end

```
 M GLOSSARY.md
 M docs/plans/rust-server/ledger/changes.csv
 M src/Allegiance.Server.Rust/src/rules/rotation/select.rs
 M tests/Allegiance.Server.Rust.Tests/rotation.rs
 M tools/rs-integration-oracle/findings.json
 M tools/rs-integration-oracle/goldens/csharp.json.gz
 M tools/rs-rotation-oracle/check.py
?? docs/reports/RS_F06_ROTATION_SEED_DRAWS.md
?? tools/rs-rotation-oracle/goldens/seed-draw-divergence.json
?? tools/rs-rotation-oracle/scripts/seed-draw-divergence.json
```

(`RS-F06_BRIEF.md` was already untracked at start; no commits, pushes or stashes.)