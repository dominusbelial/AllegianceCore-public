# TF7 — the rest of the memory tests that the garbage collector can disturb

The guard is unchanged: `tests/Allegiance.ClientCore.MonoGame.Tests/NoGcAllocationWindow.cs` (16 MB
reservation, one warmed measurement, `GC.EndNoGCRegion` on dispose). Only the two
`GC.GetAllocatedBytesForCurrentThread()` reads and the frame loop moved inside it; warm-up, frames,
output and assertions stay outside. Nothing in `src/` changed and no csproj changed: the guard is
already linked into all four test projects (`Allegiance.Core.Tests.csproj:43`,
`Allegiance.ClientCore.MonoGame.Tests.csproj` — it lives here,
`Allegiance.ClientCore.Tests.csproj:36`, `Allegiance.ClientCore.Game.Browser.Tests.csproj:14`).

Every measurement below still asserts exactly zero, and every one of them **passed**: no test had to be
left as it was, and no number of bytes had to be reported.

## Table

| file | changed | why |
|---|---|---|
| `tests/Allegiance.Core.Tests/P991ShipStatusChangeGateTests.cs` | yes | one `Equal(0)` (`:486` before) — swept 200 ship detections inside the guard at `:485`; class already in `LiveNetwork` (nonparallel) |
| `tests/Allegiance.ClientCore.Tests/P911TrainingArenaTests.cs` | yes | one `Equal(0)` — 10 000 `HandlePickDefaultOrder` calls and the ns/call timing moved inside the guard at `:211`; class already in `Training` (nonparallel) |
| `tests/Allegiance.Core.Tests/P869bReviewTests.cs` | yes | three identical 500-tick windows (`:41-47` before) collapsed to one guarded window at `:43`; class already in `LiveNetwork` |
| `tests/Allegiance.Core.Tests/MA041MovementReportTests.cs` | yes | `Measure()` helper measured twice; only the asserted call is inside the guard (`:428`), the warm-up call stays outside |
| `tests/Allegiance.Core.Tests/MA043HitLocationTests.cs` | yes | same helper shape; the asserted call is inside the guard (`:373`); the third call (log on, asserts 1 000 hits) allocates by design and stays outside |
| `tests/Allegiance.ClientCore.Game.Browser.Tests/P1069EngineSceneTests.cs` | yes | retry-until-zero loop (`:262-270` before) replaced by one guarded 1 000-step round (`:264`); the 300-step warm-up is unchanged; class got `[Collection(AllocationMeasurementCollection.Name)]` (`:17`) |
| `tests/Allegiance.ClientCore.MonoGame.Tests/Hud21TargetModelPreviewTests.cs` | yes | up-to-10 rounds of 10 000 frames replaced by one guarded round (`:578`); 200-frame warm-up unchanged; collection added (`:24`) |
| `tests/Allegiance.ClientCore.MonoGame.Tests/P1154TrailAnchorTests.cs` | yes | up-to-3 rounds of 1 000 frames replaced by one guarded round (`:374`); 600-step warm-up unchanged; collection added (`:27`) |
| `tests/Allegiance.ClientCore.MonoGame.Tests/MA027CockpitInteriorTests.cs` | yes | min-of-20-rounds replaced by one guarded `Fill()` (`:242`); 50 warm-up fills unchanged; collection added (`:10`) |
| `tests/Allegiance.ClientCore.MonoGame.Tests/MA028CockpitDisplayTests.cs` | yes | min-of-20-rounds replaced by one guarded `All()` (`:184`); 50 warm-up passes unchanged; collection added (`:12`) |
| `tests/Allegiance.ClientCore.MonoGame.Tests/P836HudLevelTests.cs` | yes | best-of-5 windows per level replaced by one guarded 120-frame window (`:393`); 20 warm-up selects unchanged; collection added (`:16`) |
| `tests/Allegiance.Core.Tests/Transport/P661EgressAccountingTests.cs` | yes | best-of-3 windows replaced by one guarded 100 000-event window (`:140`); the ns/event timing is taken inside the same window; 20 000-event warm-up unchanged; collection added (`:11`) |
| `tests/_shared/P1124HudInfoTests.cs` | yes | measurement wrapped (`:75`), the per-step diagnostics kept verbatim below it; class got the collection (`:10`) |
| `tests/_shared/P1125TargetTests.cs` | yes | it opened its own `GC.TryStartNoGCRegion(16 MB)`/`EndNoGCRegion` pair; now uses the guard (`:192`), and the second measured site in the same file (`:163`) was wrapped too |
| `tests/_shared/P1127ChatTests.cs` | yes | measurement wrapped (`:97`), diagnostics kept; class already in `P1125` (nonparallel) |
| `tests/_shared/P1129HudFrameTests.cs` | yes | both measured sites wrapped (`:104` with the diagnostics kept, and `:131`, which the brief's list did not name); class already in `P1125` |
| `tests/_shared/P1131CommandViewTests.cs` | yes | all four compressed one-line measurements wrapped (`:106`, `:136`, `:161`, `:177`); class already in `P1125` |
| `tests/Allegiance.Core.Tests/P777bAlephTriggerPerfTests.cs` | no | the brief excludes it (memory mixed with timing) |

The four `_shared` files and `P1125TargetTests.cs` are compiled into both
`Allegiance.ClientCore.MonoGame.Tests` (`Allegiance.ClientCore.MonoGame.Tests.csproj:37-52`) and
`Allegiance.ClientCore.Game.Browser.Tests` (`Allegiance.ClientCore.Game.Browser.Tests.csproj:18-33`),
and both projects link the guard, so one edit covers both assemblies.

## Brief vs code

- **The retry loops were not all retry-until-zero.** `MA027`/`MA028`/`P836`/`P661` take the minimum of
  several fixed rounds, and `P869b` ran three identical windows; the effect is the same (a collection
  landing between the two counter reads is discarded), and each is now one guarded measurement.
- **`P1129HudFrameTests` has two measurement sites**, not one: the brief lists only the one with the
  per-step diagnostics. Both are wrapped.
- **`P1125TargetTests` has two measurement sites**, not one: besides the raw
  `GC.TryStartNoGCRegion` block, the fixed-contact test at `:162` (before) had no guard either. Both are
  wrapped.
- `MA043HitLocationTests`' helper feeds a third call with the hit log on; that one allocates a hit record
  per iteration on purpose and its result is not asserted as zero, so it stays outside the guard.
- Line numbers: the "before" columns above are the line numbers in TF5's table; the guards are cited at
  their current lines.

## Verification

Logs: `~/allegiance-evidence/TF7/` (`build.log`, `core-classes.log`, `clientcore-classes.log`,
`monogame-classes.log`, `browser-classes.log`, and `<tag>-run1..3.log` per test). The harness is
`.scratch/tf7-one-test.sh` (scratch, not committed). `TMPDIR` was `.scratch/tmp` inside the worktree,
`ALLEGIANCE_PLAYER_SETTINGS` pointed at `.scratch/player/lane-player.json`, artwork came from `local.env`.
Every build/test used `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`.

- Builds, 0 warnings / 0 errors: `Allegiance.Core.Tests`, `Allegiance.ClientCore.MonoGame.Tests`,
  `Allegiance.ClientCore.Tests`, `Allegiance.ClientCore.Game.Browser.Tests`.
- The changed measurement 3 times alone, all 3/3 passed:
  - `Allegiance.Core.Tests`: `P991 Flag_on_gate_state_stays_constant…`, `P869b Projectile_emission_…`,
    `MA041 Watching_a_normal_update_allocates_nothing`, `MA043 Off_allocates_nothing_in_the_hit_path`,
    `P661 Hot_path_allocates_zero_bytes_for_all_events`.
  - `Allegiance.ClientCore.Tests`: `P911 No_training_site_has_no_policy_allocation…`.
  - `Allegiance.ClientCore.MonoGame.Tests`: `Hud21 Steady_state_preview_cache_step_allocates_nothing`,
    `P1154 Per_engine_steady_state_frames_allocate_no_bytes`, `MA027 Filling_a_frame_makes_no_garbage`,
    `MA028 Only_a_shown_change_is_a_change…`, `P836 The_level_selection_paths_allocate_nothing_per_frame`,
    `P1124 Warm_C1_builders…`, `P1127 Warm_chat_capture…`, `P1129 Warm_shared_capture…` and
    `Moving_objective_projection…`, `P1131`'s four measured tests, `P1125`'s two measured tests.
  - `Allegiance.ClientCore.Game.Browser.Tests`: `P1069 Warm_engine_preparation_for_thrusting_ships…`
    (3 theory cases per run).
- The changed classes together, once per project — all passed:
  `Allegiance.Core.Tests` 73 tests (48 s), `Allegiance.ClientCore.Tests` 16 (13 s),
  `Allegiance.ClientCore.MonoGame.Tests` 201 (4 m 4 s),
  `Allegiance.ClientCore.Game.Browser.Tests` 106 (2 s, the `_shared` classes plus `P1069`).
- Every guarded assertion read zero on every run. The 16 MB reservation was never touched.

## Not checked

- The fast suite, the whole assemblies, bots, AOT and the Live tier were not run (the brief forbids them;
  they are Claude's gate).
- Tests outside the changed classes were not run, and no other test in the tree was re-measured.
- No screenshot or rendering check (these are allocation guard changes; nothing visual changed).

## Other finds (one line each)

- `P777bAlephTriggerPerfTests` still mixes its allocation minimum with timings (brief excludes it).
- `MA043HitLocationTests`' helper is reusable only because the log-on call is not asserted as zero.
- The `.git/info/exclude` of this worktree resolves to the shared repo's `info/exclude`; `.scratch/` is
  already listed there (several lanes), so nothing was appended and nothing in the repo was touched.

## Corrected at the review

`P1069`, `Hud21`, `P836`, `P1154` and `P661` repeated their round for two reasons. The guard removes one of them (a collection). The other is the runtime's compiler, which
can allocate once in the middle of a round; it was seen on GitHub, and no guard prevents it. They repeat again, with the guard around every round. The brief was wrong
about this.
