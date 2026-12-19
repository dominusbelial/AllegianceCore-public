# P1154 — motion trail: native "trail" anchor + flagged per-engine ribbons (`trail.perEngine`)

Base: `origin/master` 97f8252f0. Lane: hermes (`hermes/p1154`). Worktree: `~/wt-p1154` (changes uncommitted).
Scope: client rendering only — nothing under `src/Allegiance.Core`, the server or the Rust tree was touched.

## Brief items

| # | Brief item | Status | Where |
|---|---|---|---|
| 1 | Ribbon head anchored at the model's first frame named **exactly** `"trail"`, transformed with the existing authored-frame transform (no second transform), native behaviour when a model has no `"trail"` frame found, cited and matched; everything else about the ribbon unchanged; "Port substitutions" remarks updated | Done | `Rendering/NativeFrameAnchors.cs` (new), `Rendering/ShipMotionTrailRibbons.cs`, `Rendering/NativeScene.cs` |
| 2 | `trail.perEngine` visual flag (default OFF) in `Rendering.VisualFlags`, `_visuals.IsOn(...)`, `--visuals` list, startup `visuals:` log, options UI; one ribbon per distinct `"thrust"` frame with 1 %-of-radius dedupe; 2–4 engines else single native ribbon; half-width `min(0.25·R/n, 0.45·d_min)`; MonoGame + browser share the pool; no per-frame allocations | Done | `Rendering/VisualFlags.cs`, `Rendering/ShipMotionTrailRibbons.cs`, `Game1.Rendering.cs`, `Game1.FlightInput.cs`, `Game1.Browser/Game1.Flight.cs`, `Game1.Browser/BrowserSceneEffects.cs` |
| 3 | Document both in the class remarks with native file:line, and a user-facing entry where flags are listed | Done | `ShipMotionTrailRibbons` remarks, `docs/GUIDE.md` (client flags table), `README.md` (Visuals bullet), `GLOSSARY.md`, `docs/HULL_INSPECTOR.md` |
| 4 | Tests (red on old code): anchor at an off-centre `trail` frame + native fallback for none; flag OFF identical width/timing; flag ON `fig13` and a 1-thrust and a >4-thrust fallback; browser flag-ON test; existing trail/engine tests still pass | Done (one brief premise corrected — see below) | `tests/Allegiance.ClientCore.MonoGame.Tests/P1154TrailAnchorTests.cs`, `tests/Allegiance.ClientCore.Game.Browser.Tests/P1154TrailBrowserTests.cs` |
| 5 | Visual proof: inspector both flag states for hull 410 and the off-centre-trail hull, `damage_engine_explosion` + `flyby_*` shots, one live client shot with the flag on; look at them | Done for the inspector (three hulls), live shot attempted — see "Visual proof" | `~/wt-p1154/.scratch/p1154/...` (paths below) |
| 6 | Report with Brief-items table, port+native citations, Native intent / Modern approach, hull-bucket counts, test results, screenshot paths | This file | `P1154_REPORT.md` |

### Two brief premises corrected by measurement

1. **`fig13` does not have three `"thrust"` frames.** The shipped `fig13.mdl` has six `FrameData` records:
   `lthrust (0.585, 0.587, -1.448)`, `wepemt`, `rthrust (-0.585, 0.584, -1.449)`, `trail (0, 0.554, -1.395)`,
   `rsmoke`, `lsmoke`. Only **two** names contain `"thrust"` (`lthrust`, `rthrust`); `HP_MainEngine_0..2` does not
   occur anywhere in the artwork corpus (checked by `grep -r HP_MainEngine /srv/corpus/Artwork`). The rule was
   implemented as specified (one ribbon per distinct `"thrust"` frame), so `fig13` (hulls 87/410/485/810/833/885)
   draws **two** ribbons with the flag on; the three-engine example is hull **593/595 Hvy/Troop Transport `utl202`**
   (`tthrust`, `lthrust`, `rthrust`), which the tests and screenshots use.
2. **A model without a `"trail"` frame is anchored nowhere — native draws no ribbon at all.** `SetTrailColor`
   resets `m_vecTrailOffset` to zero (`effect/thinggeo.cpp:929`) but creates the `TrailGeo` **only inside** the
   `m_strName == "trail"` branch (`:938-946`, `break` at `:949`), and the render pass is gated on
   `m_pgeoTrail != nullptr` (`:1601`). So the offset never even reaches the ribbon position value
   (`UpdateTrailPosition` returns early when `m_pvectorPositionTrail` is null, `:1151-1159`) and nothing is drawn —
   the centre is **not** a native fallback. The port now matches that: a model with frames but no `"trail"` frame
   draws no ribbon. 19 of the 447 hull models in PCore001 are in this class (e.g. hull 622 Cruiser `cap08`,
   lifepods, Observer, Cargo Container); the flag-OFF/ON screenshots of hull 622 both show no ribbon, and the pixel
   diff between the two states is **0 changed pixels** (every other hull's diff is 392–14,497 pixels).

## Native intent

- **Ribbon anchor = authored `"trail"` frame — native design, not a constraint.** `SetTrailColor` walks the model's
  `FrameData` list and takes the **first** frame whose name equals `"trail"` exactly (case-sensitive `ZString ==`,
  `effect/thinggeo.cpp:934`, `break` `:949`) and stores its local position in `m_vecTrailOffset` (`:936`). Every
  authored hardpoint then goes through the same `ThingGeoImpl::TransformOffset`: RY(π) flip of X and Z
  (`m_bFlip`), the uniform native scale `m_scale = radius / m_radiusMesh` (`:1185-1187`) and the ship orientation
  (`vec * m_orientation`, `orientation.h:190`) — `thinggeo.cpp:1064-1076`. The ribbon head is
  `m_vecPosition + TransformOffset(m_vecTrailOffset)` (`UpdateTrailPosition`, `:1151-1159`), and the half-width is
  `orient.GetRight() * m_radius * 0.25` (`SetOrientation`, `:1160-1183`). One ribbon per ship, 16 sections of 0.5 s,
  colour tapering to the tail (`efgeo.cpp:489-661`). This is deliberate art direction: the artist authored where the
  wake leaves the hull.
- **No `"trail"` frame = no ribbon — native design, and a cheap one.** The effect is created inside the match, which
  is both an era constraint (object-graph creation at model load, no lazy re-creation) and the intended "this hull
  leaves no wake" statement — lifepods, containers and the old Cruiser do not leave ribbons in native.
- **One nozzle glow per `"thrust"` frame — native design.** `RenderGlow` loops every `FrameData` whose name contains
  `"thrust"` (`m_strName.Find("thrust") != -1`, case-sensitive, `thinggeo.cpp:1432`) and draws one decal per frame
  (`:1426-1443`). Native therefore *knows* each engine individually but deliberately draws only one ribbon
  (`TrailGeo`) — the 1999 cost model (one 34-vertex strip per ship, `efgeo.cpp:492-661`) is an era constraint for a
  2–4-engine hull.
- **Port substitution removed (P1154).** The old remark ("anchor at the ship centre") existed only because the
  client drew Meshy hulls whose frames did not match the native `.mdl` (P363 note). Native `.mdl` hulls render now
  (P566/P1069), so the substitution no longer holds and was replaced by the authored frame. The one remaining
  port-only case is a hull with **no resident native model** (Meshy/placeholder stand-in): native has no analogue
  (every native hull has a `.mdl`), so a stand-in keeps the documented centre anchor (`frames: null`).

## Modern approach (`trail.perEngine`, flag, default OFF)

- Same `TrailGeo` geometry, timing, taper and colour as native, **one strip per distinct engine**, keyed on the same
  frames native already uses for per-engine nozzle glows (`"thrust"`, `thinggeo.cpp:1426-1443`), deduped at
  **1 % of the hull radius** (welded/duplicated nozzle frames are one engine).
- Half-width per ribbon `min(0.25·R/n, 0.45·d_min)` with `d_min` the smallest **lateral** (perpendicular to the
  ship's forward axis) separation between two thrust frames: the set is never wider than the native ribbon and
  neighbouring ribbons cannot overlap.
- **2..4 engines** draw per-engine ribbons; **fewer than 2 or more than 4** fall back to the single native ribbon
  (capitals stay bounded: 11 hulls in the core have 5–6 thrust frames).
- The flag is one row in the `VisualFlags` table, so the profile group, `--visuals trail.perEngine=on`, the Options →
  Visuals page (hotkey **N**) and the startup `visuals:` line are all wired by the table. Visual only: no game rule
  reads it.

## Changed files (port : native)

| Port site | Native rule |
|---|---|
| `src/Allegiance.ClientCore.Game/Rendering/NativeFrameAnchors.cs` (new) — `WorldOffset`, `TrailLocalOffset`, `DistinctThrustLocalOffsets` | `thinggeo.cpp:1064-1076` (`TransformOffset`), `thinggeo.cpp:929-950` (exact `"trail"` frame), `thinggeo.cpp:1426-1443` (`"thrust"` frames) |
| `src/Allegiance.ClientCore.Game/Rendering/ShipMotionTrailRibbons.cs` — `SetShip`, `ResolveRibbonHeads`, `RibbonCountFor`, `PerEngineHalfWidth`, `SeedRibbon`, up to 4 ribbons per ship | `thinggeo.cpp:921-954,1064-1076,1149-1183,1601`; `efgeo.cpp:489-661`; `thinggeo.cpp:1426-1443` |
| `src/Allegiance.ClientCore.Game/Rendering/NativeScene.cs` — `AppendMotionTrail` frames overload, `AftWorldOffset` now calls the one shared transform, `TrailWidthFraction` = the pool's constant | `thinggeo.cpp:1064-1076,1149-1183` |
| `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs` — `TrailPerEngineKey` row (default OFF, hotkey `N`) + `VisualOptions.TrailPerEngine` | visual flag (no native analogue; native path stays the default) |
| `src/Allegiance.ClientCore.Game/Game1.Rendering.cs` — `NativeShipFramesFor`, `UpdateMotionTrail` | `thinggeo.cpp:921-954,1149-1183,1601` |
| `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs` — remote-ship gather passes frames/scale/flag | same |
| `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs` — `EngineTrailFrames`; `BrowserSceneEffects.GatherEngines` takes frames/scale and reads `VisualFlags.TrailPerEngineKey` | same (browser shares the pool — no duplicated logic) |
| `src/Allegiance.ClientCore.Game/Game1.Inspector.cs` — ribbon proof view (`DrawInspectRibbons`, `--inspect-vfx ribbon`, `--inspect-yaw`, demo engine step framed three-quarter) | `thinggeo.cpp:921-954,1064-1076,1149-1183` |
| `src/Allegiance.ClientCore.MonoGame/Program.cs`, `Game1.Session.cs`, `Game1.cs` — `--inspect-yaw`, `--inspect-vfx` plumbing | — |
| `tools/p1154-trail-buckets/Program.cs` (new) | census of `PCore001.igc` + native `.mdl` frames |
| `docs/GUIDE.md`, `README.md`, `GLOSSARY.md`, `docs/HULL_INSPECTOR.md`, `docs/parity/effect-matrix.csv` (EFX-0017/EFX-0018) | user docs + parity tracking |

## Hull census (`tools/p1154-trail-buckets`, PCore001.igc + the native `.mdl` corpus)

447 hulls have a model; all decode. Distinct `"thrust"` frames after the 1 %-of-radius dedupe:

| bucket | hulls |
|---|---|
| 0 or 1 thrust frame | **145** (0 → 34, 1 → 111) |
| 2–4 thrust frames | **291** (2 → 187, 3 → 23, 4 → 81) |
| more than 4 | **11** (5 → 5, 6 → 6: `fig23` stealth variants, `utl27b`, `dregtt` troop transports) |

Also: **19 of the 447** hull models have **no** `"trail"` frame (lifepods `dreghpod`/`tfpod`/`acs01`/`utl94`,
`SmallRip`, `Recon Drone`, `Observer`, Cruiser `cap08`, `Derelict Hull`, `Cargo Container`, …). Those draw no ribbon
in either flag state, exactly as native.

The most off-centre authored `"trail"` frames in the inspector's hull list: hull **162 Fighter/Bomber `tffig`**
(trail `(0, 2.132, -3.981)`, between the two thrust frames at `x = ±0.374` — 23 % of the hull radius off the
centreline) and hull **593 Hvy Troop Transport `utl202`** (trail `(-1.650, 1.011, -7.913)`, lateral 1.94 m, 3 thrust
frames). Miner `dminr` has the largest lateral trail offset in the core (`(-2.243, 0, -1.112)`, 2.24 m) but is not in
the inspector's per-civ hull list.

## Tests

Commands (lane pattern, `flock /tmp/allegiance-test-tiers.lock dotnet test ... --no-build --disable-build-servers`):

- New: `tests/Allegiance.ClientCore.MonoGame.Tests/P1154TrailAnchorTests.cs` — 14 tests (10 hermetic + 4 corpus).
- New: `tests/Allegiance.ClientCore.Game.Browser.Tests/P1154TrailBrowserTests.cs` — 3 tests.
- Existing re-run: `ShipMotionTrailRibbonsTests`, `P1069EngineExtractionTests`, `P698FlightEffectsTests`,
  `VisualFlagsTests`, `P997ConstructionRenderTests`, `RendererDisposalGuardTests` (49 tests) and browser
  `P1069EngineSceneTests` (11 tests).
- `VisualFlagsTests.Defaults_follow_the_table...` had its `Describe()` golden string updated for the new row
  (`trail.perEngine=off` before `compactHud=on`) — the startup-log golden is table-driven by design.

Results (logs in `~/allegiance-evidence/P1154/`):

| run | result |
|---|---|
| `green-monogame-{1,2,3}.log` | **14/14 passed, 3×** |
| `green-browser-{1,2,3}.log` | **3/3 passed, 3×** |
| existing suite (49 tests) 3× | **49/49 passed, 3×** |
| existing browser `P1069EngineSceneTests` + new, 3× | **14/14 passed, 3×** |
| final tree re-run (P1154 + `ShipMotionTrailRibbonsTests` + `P1069EngineExtractionTests` + `P698FlightEffectsTests` + `VisualFlagsTests`), 3× | **54/54 passed, 3×** |
| final tree re-run (browser `P1154TrailBrowserTests` + `P1069EngineSceneTests`), 3× | **14/14 passed, 3×** |
| **red run** (`red-monogame.log`, `red-browser.log`) | temporary behavioural revert of the anchor/per-engine path: **11/14** anchor tests fail, **3/3** browser tests fail |

The red run was produced by temporarily restoring the pre-P1154 behaviour inside `ResolveRibbonHeads` (single
centre-anchored ribbon, no per-engine split), rebuilding, running, then restoring the file (sha256 verified identical
before/after). The tests that stay green on old code are the three that do not depend on the anchor decision: the
stand-in centre anchor (unchanged by design), the corpus frame-scan (`TrailLocalOffset` values) and the
allocation test.

## Visual proof

All images are real backbuffer screenshots from the client (Xvfb/SDL software GL, 1280×720); scratch dir
`~/wt-p1154/.scratch/p1154/`.

**Demo shots per the brief** (`--inspect --inspect-hull <id> --inspect-demo --inspect-native-only`,
flag off / `--visuals trail.perEngine=on`):

```
hull410-off/screenshots/inspect_damage_engine_explosion_410_Scout_2026-12-19_07-56-30_196.png
hull410-off/screenshots/inspect_flyby_approach_410_Scout_2026-12-19_07-56-32_453.png
hull410-off/screenshots/inspect_flyby_close_410_Scout_2026-12-19_07-56-32_612.png
hull410-off/screenshots/inspect_flyby_recede_410_Scout_2026-12-19_07-56-32_772.png
hull410-on/screenshots/inspect_damage_engine_explosion_410_Scout_2026-12-19_07-56-36_498.png
hull410-on/screenshots/inspect_flyby_approach_410_Scout_2026-12-19_07-56-38_787.png
hull410-on/screenshots/inspect_flyby_close_410_Scout_2026-12-19_07-56-38_949.png
hull410-on/screenshots/inspect_flyby_recede_410_Scout_2026-12-19_07-56-39_107.png
hull162-off/screenshots/inspect_damage_engine_explosion_162_Fighter_Bomber_2026-12-19_07-56-42_983.png
hull162-off/screenshots/inspect_flyby_approach_162_Fighter_Bomber_2026-12-19_07-56-45_199.png
hull162-off/screenshots/inspect_flyby_close_162_Fighter_Bomber_2026-12-19_07-56-45_380.png
hull162-off/screenshots/inspect_flyby_recede_162_Fighter_Bomber_2026-12-19_07-56-45_550.png
hull162-on/screenshots/inspect_damage_engine_explosion_162_Fighter_Bomber_2026-12-19_07-56-49_408.png
hull162-on/screenshots/inspect_flyby_approach_162_Fighter_Bomber_2026-12-19_07-56-51_667.png
hull162-on/screenshots/inspect_flyby_close_162_Fighter_Bomber_2026-12-19_07-56-51_830.png
hull162-on/screenshots/inspect_flyby_recede_162_Fighter_Bomber_2026-12-19_07-56-51_993.png
hull593-off/screenshots/inspect_damage_engine_explosion_593_Hvy_Troop_Transport_2026-12-19_07-56-55_891.png
hull593-off/screenshots/inspect_flyby_approach_593_Hvy_Troop_Transport_2026-12-19_07-56-58_101.png
hull593-off/screenshots/inspect_flyby_close_593_Hvy_Troop_Transport_2026-12-19_07-56-58_268.png
hull593-off/screenshots/inspect_flyby_recede_593_Hvy_Troop_Transport_2026-12-19_07-56-58_433.png
hull593-on/screenshots/inspect_damage_engine_explosion_593_Hvy_Troop_Transport_2026-12-19_07-57-02_327.png
hull593-on/screenshots/inspect_flyby_approach_593_Hvy_Troop_Transport_2026-12-19_07-57-04_527.png
hull593-on/screenshots/inspect_flyby_close_593_Hvy_Troop_Transport_2026-12-19_07-57-04_698.png
hull593-on/screenshots/inspect_flyby_recede_593_Hvy_Troop_Transport_2026-12-19_07-57-04_867.png
hull622-off/screenshots/inspect_damage_engine_explosion_622_Cruiser_2026-12-19_07-57-08_774.png
hull622-off/screenshots/inspect_flyby_approach_622_Cruiser_2026-12-19_07-57-10_998.png
hull622-off/screenshots/inspect_flyby_close_622_Cruiser_2026-12-19_07-57-11_208.png
hull622-off/screenshots/inspect_flyby_recede_622_Cruiser_2026-12-19_07-57-11_359.png
hull622-on/screenshots/inspect_damage_engine_explosion_622_Cruiser_2026-12-19_07-57-15_214.png
hull622-on/screenshots/inspect_flyby_approach_622_Cruiser_2026-12-19_07-57-17_418.png
hull622-on/screenshots/inspect_flyby_close_622_Cruiser_2026-12-19_07-57-17_636.png
hull622-on/screenshots/inspect_flyby_recede_622_Cruiser_2026-12-19_07-57-17_793.png
```

**Ribbon-only proof views** (`--inspect-vfx ribbon`, no exhaust/glow clutter; `top` = yaw 0 / pitch 78,
`side` = yaw 90 / pitch 12):

```
rib410-off/top/screenshots/inspect_410_Scout_2026-12-19_08-04-44_912.png
rib410-off/side/screenshots/inspect_410_Scout_2026-12-19_08-04-48_355.png
rib410-on/top/screenshots/inspect_410_Scout_2026-12-19_08-04-51_829.png
rib410-on/side/screenshots/inspect_410_Scout_2026-12-19_08-04-55_266.png
rib162-off/top/screenshots/inspect_162_Fighter_Bomber_2026-12-19_08-04-58_808.png
rib162-off/side/screenshots/inspect_162_Fighter_Bomber_2026-12-19_08-05-02_242.png
rib162-on/top/screenshots/inspect_162_Fighter_Bomber_2026-12-19_08-05-05_746.png
rib162-on/side/screenshots/inspect_162_Fighter_Bomber_2026-12-19_08-05-09_265.png
rib593-off/top/screenshots/inspect_593_Hvy_Troop_Transport_2026-12-19_08-05-12_776.png
rib593-off/side/screenshots/inspect_593_Hvy_Troop_Transport_2026-12-19_08-05-16_284.png
rib593-on/top/screenshots/inspect_593_Hvy_Troop_Transport_2026-12-19_08-05-19_797.png
rib593-on/side/screenshots/inspect_593_Hvy_Troop_Transport_2026-12-19_08-05-23_219.png
rib622-off/top/screenshots/inspect_622_Cruiser_2026-12-19_08-05-26_806.png
rib622-off/side/screenshots/inspect_622_Cruiser_2026-12-19_08-05-30_328.png
rib622-on/top/screenshots/inspect_622_Cruiser_2026-12-19_08-05-33_842.png
rib622-on/side/screenshots/inspect_622_Cruiser_2026-12-19_08-05-37_411.png
```

**Pixel-diff masks** (white = exactly the pixels the flag adds; `diff-<hull>-<view>.png` in the same dir):
`diff-410-top.png`, `diff-410-side.png`, `diff-162-top.png`, `diff-162-side.png`, `diff-593-top.png`,
`diff-593-side.png`, `diff-622-top.png`, `diff-622-side.png`.

What the images show (each opened and read with the vision model; numbers cross-checked against the pixel
analysis above):

- **hull 410 (fig13), flag OFF**: one ribbon, starting at the hull's rear `trail` point on the centreline and
  running back along the aft axis. (The astern default camera foreshortened it to a point — the engine demo step
  now frames three-quarter for this reason.)
- **hull 410, flag ON**: **two** ribbons, each leaving a rear engine nozzle (the two `"thrust"` frames), visibly
  starting outside the hull silhouette and running parallel aft.
- **hull 162 (tffig), flag OFF**: one ribbon exactly on the centreline between the two nozzles; **flag ON**:
  two ribbons, one per nozzle, left/right of the centreline (top-down view).
- **hull 593 (utl202), flag ON**: **three** ribbons — two from the mid-hull flanks (`lthrust`/`rthrust`) and one
  from the rear centre (`tthrust`); the top-down difference mask resolves into three separate streak regions;
  flag OFF has one ribbon at the authored rear-centre `trail` point.
- **hull 622 (cap08 Cruiser)**: no ribbon in either state; the flag OFF/ON pixel difference is **0** pixels.

Live client shot: **not obtained** — see "Unfinished".

## Gate

- `dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`
  → **0 warnings, 0 errors** (`.scratch/p1154/gate-build.log`).
- `tools/build-tools.sh` → **all 221 tool projects built**, exit 0 (same log; includes the new
  `tools/p1154-trail-buckets`). No `src/Allegiance.Core` or server change, so no AOT publish is in scope.
- **ONE Fast-tier sweep** (`tools/run-tests.sh --tier fast`, `.scratch/p1154/gate-fast.log`):
  18,020 cases, 18,010 passed / 6 failed / 4 not executed, 649.7 s. All six reds are already-ledgered
  families on code this task does not touch — `P1091HudOverlapTests` 1920/default (exact recorded
  software-GL signature) and `Skins.JetTargetLockTests…allocates_nothing` (**pass 3/3 alone**), plus
  `KillBonusLiveTests`, `BotFlightTests.Bot_trajectory…` and `AsteroidMinedLiveTests` in
  Allegiance.Core.Tests (**each pass 3/3 alone**). Six executions exceeded the calibrated 12.395 s
  limit (all ledgered heavy fixtures). Recorded in `docs/TEST_FLAKES.md` (P1154 section).
- **Showcase never-parks 5×** (`P700ShowcaseLiveTests`, Live tier, `~/allegiance-evidence/P1154/showcase-1..5.log`):
  **4 green / 1 red** (16 m 17 s / 18 m 05 s / 14 m 42 s / 10 m 57 s / 18 m 24 s). The single red
  (`P924_swapped…`, run 5) is the ledgered arrival-window objective `reached=19/30` at the 480 s wall-clock
  cap — the 5-second never-park predicate itself held (1.510 s). Same base rate shape as the
  P1141/P1145/P1146/P1149/P1150/P1151 entries; the test drives the server sim + `BotManager` only and never
  constructs `Game1`, so a client-side trail change cannot reach it. Recorded in `docs/TEST_FLAKES.md`.

## Unfinished / deviations

- **Live client shot — not obtained.** Local dev-stack attempts: with `debugMode: true` the mission auto-starts and
  bots fly (`KILL_SHIP` receipts), but the joining client never leaves the `SELECT SIDE` screen — the server logs
  `[launch] peer 'p1154' pending side-select (launch deferred to side choice)` then
  `[posreq] 6: POSITIONREQ side 0 recorded for pending side-select peer`, and the capture at 40-70 s is still the
  side-select screen (`~/wt-p1154/.scratch/p1154/live/live-perEngine.png`). With `debugMode: false` the mission
  never starts (bots do not ready-up), so the client cannot fly either. `xdotool` is not installed, so the side
  confirm could not be keyed. A rig run (or a dev-stack client auto-seat change) is needed for that shot. The
  inspector images above are real backbuffer renders of the same pool + renderer; the live flight path is covered
  by the browser test (`GatherEngines` → pool → `Enumerate`) and by the desktop gather sites.
- `fig13` has two `"thrust"` frames, not three (see "Two brief premises corrected").
- **Inspector proof tooling added** (dev tool, no gameplay path): `--inspect-yaw`, `--inspect-vfx ribbon`.
  `Game1.Inspector.cs` step 3 (damage+engine+explosion) now frames the ship three-quarter, because the astern default
  looks straight down the ribbon's axis and foreshortens it to a point — without that, the engine proof shot cannot
  show the trail. `docs/HULL_INSPECTOR.md` documents all of it.
- `P1091HudOverlapTests` 1920/default was not re-isolated: the sweep's hash signature is exactly the one already
  recorded as a 3/3 host software-GL characterization in `docs/TEST_FLAKES.md` (5 prior task entries).
