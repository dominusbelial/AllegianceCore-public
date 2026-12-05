# Browser docked command models — P1131B

Started **2026-12-05 17:07:42 UTC**; finished **2026-12-05 18:11:49 UTC**
(1 h 4 min 7 s, within the two-hour cap). No commits, pushes or stash.

## Brief items

Times are UTC on 2026-12-05.

| Item | Status | Evidence | Start | End |
| --- | --- | --- | --- | --- |
| 1. Root cause | done | Flight-only hull upload step and 10 km asteroid rejection, detailed below. | 17:07:42 | 17:15:08 |
| 2. Fix and transfer budget | done | Scene updates precede the flight-only return; command collection uses the existing camera frustum. Added artwork transfer: 0 bytes. | 17:09:03 | 17:28:22 |
| 3. Headless regression | done | 16 cross-head scene cases and four browser cases pass ×3, including a projection-corner regression; removing the fixes fails all four browser cases. | 17:07:42 | 17:28:22 |
| 4. Paired captures and performance | done | Four reviewed replacement pairs; 24 resident asteroid models / seven drawn ship meshes each, zero page errors; 0 B warm preparation and measured frame cost below. | 17:07:42 | 18:05:12 |
| Verification | done | Solution/tools, affected ×3 tests and pristine desktop pass. One full fast run completed; all non-task failures/timing exceptions qualified against the existing ledger with ×3 isolation. | 17:07:42 | 18:11:49 |

## Root cause and fix

At base `ba32ca6430968f40937d01024753934827ace980`, browser
`Game1.Flight.cs:361` returns when `!Flying`, ahead of the hull upload budget at
`:424` and asteroid spin advance at `:426`. Docked/ghost command views still
gather ships and request their packs in the draw path, but newly resident hulls
never leave their stand-ins. Launched views reach that upload step each update.

Separately, `Game1.Flight.cs:720` calls `BattleShipScene.RockInView` with its
default 10,000-unit eye-distance cutoff (`BattleShipScene.cs:42`). The command
camera can be 20,000 units above its focus, with an 80,000-unit projection. At
that zoom, even resident asteroid geometry is rejected. This distance bug can
also affect launched tactical views; it is not intrinsically a docked-only rule.
The old launched screenshots' prominent radar markers do not establish that
every underlying mesh was drawn.

`Game1.Scene.cs:13` now advances the same one-hull-per-update upload budget and
the **rendered** sector's spins; `Game1.Flight.cs:363` calls it before the
flight-only return. `Game1.Scene.cs:23` collects the real visible ship roster and
frustum-visible asteroids. While a command camera is active, the shared camera's
existing 80 km projection determines clipping without an additional radial sphere
that would cut its visible corners. Draw consumes that retained list. No desktop
production source is changed.

The suspected missing sector-pack request was not the cause:
`Game1.Scene.cs` already calls `RequestSectorArt(RenderSector(...))` when drawing
the command scene, and `BattleShipScene.Gather` already requests visible hull
packs. Those request paths, manifests, priorities, grace clock and budgets are
unchanged. **Additional artwork transfer is exactly 0 bytes**, at join and while docked.
Previously requested art now becomes visible; it still arrives on demand when
the actual command sector is drawn. Ordinary hangar-only requests stay unchanged.

## Tests and proof

`P1131BSceneFixture` compiles against both actual heads. It applies real exported
asteroids and same-side preview ship updates after a confirmed view, then compares
the production browser collection with desktop `FlightRenderSnapshot.CaptureSector`
and `CaptureDrawShips`. Sixteen cases cover docked/ghost, Classic/Modern,
1920×1080/800×480 and home/remote preview sectors. Every case requires four
asteroids and a nonempty ship set and excludes the docked reference itself.
Three asteroids are on the sector plane; the fourth lies inside the projection
but beyond an 80 km radial sphere, preventing an incomplete distance-only fix.
Four browser tests also cover upload progress, the one-hull budget and zero warm
update/collection allocations. A scratch mutation restoring 10 km clipping and
removing the docked upload step fails **4/4** cases (zero collected rocks / zero
uploads); final code passes **4/4 ×3** and the cross-head comparison **16/16 ×3**.

The affected sweep completed **123 fresh class invocations**, all passing, across
both heads' P1124–P1131 cross-head, command and scene classes. Three additional
isolated `P1065BattleTests` invocations also pass: **126 hosts / 2,115 test
executions**, with no missing cases or failed hosts. This includes the existing
P1129 command-camera assertion, already corrected on the dispatch base.

The Commands proof accepts `prepare.py --slice Commands --scene-models` and
`run.sh ... commands-b-models`. This keeps all P1131 HUD/input work enabled in
both windows and switches only model preparation to its previous behavior for
the before measurement. It uses the ordinary two-client authenticated fixture,
real bay docking and command camera, and captures just the four requested pairs.

All four replacement pairs were visually reviewed: the browser now shows the
asteroid surfaces across the grid and the native ship meshes. The models remain
small at the real 20 km camera distance, especially at 800×480. Camera matrices,
confirmed sector and actual dock station agree in both heads. Each browser case
collects **24 asteroids**, all **24/24 model-resident**, and draws **seven ship
meshes**, with no pending hull uploads. Per-head shading, spin phase, font metrics
and inherited small-window crowding remain visible differences.

| Style | 1920×1080 per head | 800×480 per head |
| --- | --- | --- |
| Classic | [pair](BROWSER_COMMANDS_B_P1131_assets/docked-command-Classic-1920.png) | [pair](BROWSER_COMMANDS_B_P1131_assets/docked-command-Classic-800.png) |
| Modern | [pair](BROWSER_COMMANDS_B_P1131_assets/docked-command-Modern-1920.png) | [pair](BROWSER_COMMANDS_B_P1131_assets/docked-command-Modern-800.png) |

**Zero JavaScript page errors.** The pre-sign-in identity probe returns the
expected HTTP 401; no page exception is suppressed.
[Capture receipt](BROWSER_DOCKED_COMMAND_MODELS_P1131B_assets/captures.json).
The four original P1131 PNGs and their recorded hashes are replaced together.

## Docked frame cost

One browser connection, actual docked station, top-down tactical camera open at
1920×1080. Each style warms for 10 seconds; each Before/After window settles for
two seconds and samples for 15 seconds. The desktop witness stops before timing.
The proof holds the shared test-runner lock; other task builds/tests/graphics
are idle. These are software-WebGL CPU submission measurements, without a GPU fence.

| Style | Before CPU mean / p95 ms | After CPU mean / p95 ms | After RAF mean ms | Warm model update/collection total / maximum B |
| --- | --- | --- | --- | --- |
| Classic | 5.007 / 5.8 | 5.702 / 6.5 | 16.666 | 0 / 0 |
| Modern | 4.942 / 6.0 | 5.806 / 6.6 | 16.666 | 0 / 0 |

The after windows contain 899 frames each. Model preparation records **1,826
update/collection samples per style**, all zero bytes, as are the retained
input/grid/chrome scopes. The headless warm loops also allocate zero bytes.
Whole live runtime/network allocations are nonzero and reported separately;
the zero-byte claim covers the P1066 preparation scopes.

Before retains all camera/HUD work but restores the old model-preparation gates:
**zero asteroid models collected**, versus **24 after**. Seven previously uploaded
ship meshes remain available in both warm windows. The separate regression
tests prove newly resident hulls advance while docked/ghost, within the existing
one-hull-per-update budget. Added artwork transfer remains **0 bytes**.
[Timing receipt](BROWSER_DOCKED_COMMAND_MODELS_P1131B_assets/performance.json).

## Verification

- Final solution build: **0 warnings, 0 errors**, with `-p:NuGetAudit=false`.
- `tools/build-tools.sh`: **all 166 tool projects built**, with `NuGetAudit=false`.
- Affected/new tests: **126 isolated hosts / 2,115 passed test executions**, every class ×3.
- Pristine `git archive HEAD` desktop baseline: **1,848 combinations, zero pixel
  differences, zero semantic differences, zero corrupt goldens**. The tool's
  existing masks account for 84 animation-only differences. No mask was changed.
  The archived sources are pristine; the tool discovers the parent worktree and
  labels its manifest “dirty.” [Receipt](BROWSER_DOCKED_COMMAND_MODELS_P1131B_assets/desktop-baseline.json).
- Glossary links, parity CSV validation and whitespace checks pass.
- One final full fast tier: **17,677 passed / four failed / six existing skips**, **645.641 s**.
  Infrastructure and discovery/coverage checks pass. Seven executions exceeded
  the calibrated **11.796 s** budget. All assertion/timing exceptions match
  existing ledger families, qualified by the ×3 isolations below. The raw full-fast
  runner exit remains 1; no assertion, skip or flake ledger entry was changed.

The unchanged full-fast exceptions are judged against `docs/TEST_FLAKES.md`:

| Case | Sweep signature | ×3 isolation |
| --- | --- | --- |
| P1091 default 1920 Classic/Modern hashes | `C100F69A43C7A4E8…` / `1093B39B5B9BA161…`, exact ledgered software-GL hashes | 19 pass / two known failures in each of three hosts, with the same hashes |
| NPC docking-path test | `maxLineDeviation=342.5`; exact method is ledgered in the P991 review sweep | pass / pass / pass, 0.550–0.561 s |
| P817 native miner repeated cycle | cycle 1 never began mining, zero sells; 45.369 s; exact ledgered signature, also a timing offender | pass / pass / pass, 4.621–5.735 s |
| SC2 support, P796 varied loadout, P814 gunner, P999 civ-profile reachability | Six passing executions above the calibrated budget; existing timing rows | All method/theory cases pass ×3; maximum per-case durations 4.271 / 5.548 / 3.227 / 4.494 s respectively |

[Validation receipt](BROWSER_DOCKED_COMMAND_MODELS_P1131B_assets/validation.json).
[Isolation receipt](BROWSER_DOCKED_COMMAND_MODELS_P1131B_assets/isolation.json).
All source/test/tool fingerprints remain unchanged across the final full sweep,
proof and isolations. Rust-port and desktop production sources are untouched.
Raw logs, TRX files, pristine source, publications and superseded/interrupted
attempts remain under ignored `.scratch/p1131b/`; partial attempts are excluded
from the reported gates and measurements.

## Native classification (design / era constraint / bug)

**Bug:** browser-specific upload scheduling and asteroid distance culling
suppressed existing models. No game or wire rule changes. Native chooses command
clipping separately from normal flight (`WinTrek/WinTrek.cpp:8073-8077`); the port
retains its existing desktop 80 km projection rather than porting native's dynamic
clip calculation. Spin uses the existing mission-clock rule
(`Igc/modelIGC.cpp:85-99`). Tracked in `docs/parity/p1131-browser-command-view.csv`.
**Design:** existing desktop camera and model rendering are the oracle.
**Era constraint:** none introduced.

## Modern option considered

Considered preloading every sector's model closure on dock. Rejected because the
existing request path already covers the drawn sector and global preload adds
transfer without addressing the frozen upload queue or erroneous clipping.
Retained demand-driven verified packs and the existing one-hull upload budget.
