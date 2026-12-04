# Browser HUD C2 — P1125

Started **2026-12-03 20:53:08 UTC**, base **2cc3f231b06a**. Implementation and qualification completed within the five-hour cap. The broad Fast gate remains red for the non-task results below. Final checks: **2026-12-04 00:01:02 UTC** (**3 h 7 min 54 s** elapsed). Changes remain in the working tree; no commits, pushes or stash operations. [Verification summary](BROWSER_HUD_C2_P1125_assets/verification.json).

## Brief items

Times are actual UTC wall-clock qualification times. Start records the shared brief/source preparation; end records the final relevant test, capture review or cost receipt.

| Item | Status | Evidence | Start | End |
| --- | --- | --- | --- | --- |
| 1. One targeting implementation | done | BrowserTargeting deleted; both heads compile the original selection/key/commit partials. Actual triads, world queues and existing targeting regressions pass 3×. | 2026-12-03 20:53:08 | 2026-12-03 23:30:52 |
| 2. Shared target HUD inputs | done | All 14 arguments, live per-style presentation settings, native selected-contact marker and side tags. 60 exact HUD comparisons plus style-switch/static-contact regressions pass. | 2026-12-03 20:53:08 | 2026-12-03 23:30:52 |
| 3. Target model preview | done | Real native WebGL previews in all 28 pairs; warm pass averages 0.269/0.261 ms, allocates exactly 0 bytes. | 2026-12-03 20:53:08 | 2026-12-03 23:50:28 |
| 4. Desktop unchanged | done | 5 × 1,848 baseline comparisons: 0 pixel/semantic differences outside existing animation masks. Existing targeting assertions and native material GPU proof pass. P1091's ledgered failures remain visible. | 2026-12-03 20:53:08 | 2026-12-03 23:35:01 |
| 5. Headless parity tests | done | 462 desktop cases pass, 1 optional HD case skips, and 62 browser cases pass in three fresh processes each. Includes 81 cross-head cases. | 2026-12-03 20:53:08 | 2026-12-03 23:30:52 |
| 6. Same-moment live proof | done | 28 reviewed pairs, both styles/sizes; full real locks and granted lead; zero JS page errors. Literal visible-chase velocity is not produced: native forbids it; extra cockpit proof is included. | 2026-12-03 20:53:08 | 2026-12-03 23:55:41 |
| Verification gate | not done | All required checks executed: solution 0 warnings/errors, all 164 tools built, affected checks 3×, one full Fast run. Fast remains red: 8 non-task failures and 7 timing offenders, each isolated 3×. | 2026-12-03 20:53:08 | 2026-12-04 00:01:02 |

## Shared implementation

`Game1.Targeting.cs` and `Game1.TargetCommands.cs` are source-compiled by both heads. They own the candidate visibility/tier rules, all nearest/forward/backward triads, role and major-base filters, native center selection, self/clear, hostile damage window, killed-target retarget and feedback. `Game1.TargetingOrders.cs` retains desktop commandee/order orchestration outside C2. `Game1.TargetingState.cs` in each head supplies its camera, lifecycle, joystick and sound seams. No browser ranking implementation remains.

`Game1.TargetCommit.cs` owns the existing native default-order/current-command payload and render-anchor resolution. One `_autoTarget` feeds selection, HUD, match speed and engaged browser autopilot; the browser's engagement flag no longer stores a second target. Changing selection while engaged changes its destination; manual disengagement preserves selection and explicit clear disengages. Hostile damage and killed-model events come from the actual `ClientWorld` queues. Empty queue drains no longer allocate lists.

`Game1.TargetHud.cs` contains the moved desktop lock, selection, pane, bearing, lead, velocity, flight-reference and chase-aim builders. Each head supplies its real rendered view/projection/eye, viewport and interpolated poses. Shared `Game1.TargetHudDrawing.cs` also supplies native selected-contact geometry/surface separation and the selected non-ship contact missing from the browser's ship-only roster. Classic draws that selected contact with the existing desktop `RadarBracketRenderer`; Modern already uses that renderer. The shared `HudSkinRenderer.ApplyTargetPresentation` applies preview and selection-box settings every frame, fixing the browser's stale Classic option and missing Modern box after style switches. It collects on-screen ship side tags, applies the existing Modern color-blind palette with retained storage, and draws the same no-match feedback. All requested arguments are supplied to `HudModelAdapter.Create`: `lockBracket`, `lead`, `target`, `bearing`, `targetPane`, `targetPaneSlide`, `selectionBracket`, `velocityMarker`, `chaseAim`, `flightReference`, `missileTrack`, `radarPulse`, `centreHudVisible`, `targetHudVisible`.

The target-pane camera mask is shared through `PaneSlideTracker.FlightCamera`; external camera views retain the desktop's hidden pane. Browser `ViewChase` uses the existing unbound catalog toggle and shared cockpit camera, with no new default binding. Own hull/contact suppression follows cockpit mode.

`Game1.TargetPreview.cs` shares target identity/source, eligibility, pose, art keys, normalization, camera basis and draw calls. The browser uses the existing 256×256 depth render target and native ship/station/asteroid/treasure/warp renderers before beginning its scene. Content revision invalidates missed preview art after verified asset promotion. The native selection chime is included in the ordinary join pack (22,889 compiled bytes); no source artwork bundle is checked in.

The existing bounded, thread-local `HudStringCache` now retains exact target ASCII/name results. `HudWireValues` keys read-only HUD attitudes by the exact compact orientation bytes and retains the original codec arithmetic. Unboxed dictionary iteration and scratch collections avoid frame enumeration allocations. The native mesh renderer retains texture delegates; its HD-disabled path bypasses HD lazy-buffer closures while issuing the same material draws. Browser renderers explicitly share an HD-disabled material owner: the previous `HdTexturesEnabled=false` property did not set the private material mode, so even an empty HD pack entered its closure path. Browser packs contain native art; desktop HD choices remain unchanged. No server/wire rule, new service, product environment variable or port was added; compose files are unchanged. Training logic was not changed.

## Keys and browser adaptations

Selection uses the shared `InputActionCatalog` and existing P1074 binding map. No new conflicts or replacements were introduced. Tab remains the existing starmap command. The port's quote/semicolon center/clear defaults are retained. `ViewChase` remains unbound by default in both heads. These are **all existing reserved-default differences**, applied only when the original chord is reserved; saved overrides remain overrides:

| Action/default family | Browser default |
| --- | --- |
| FireMissile, Port LeftControl | CapsLock |
| VoteNo, Ctrl+N | Alt+N |
| TeamPane / native TargetFriendlyPrev, Ctrl+T | Alt+T in their respective layouts |
| ViewFlyby, F5 or Shift+F5 | Shift+5 |
| Native ToggleInvestmentPane, F5 | Shift+8 |
| ViewExternalStation, F11 | Shift+6 |
| Credits, F12 | Shift+F9 |
| CycleHudSkin, Shift+F12 | Shift+0 |
| IncreaseTMClockSpeed, Ctrl+F11 | Shift+Num Add |
| ResetTMClockSpeed, Ctrl+F12 | Shift+Num Decimal |
| ScreenShot, PrintScreen | Shift+F2 |
| ConModeCombat, Alt+F2 | Shift+F1 |
| ConModeGameState, Alt+F7 | Shift+9 |
| ConModeMiniTeam, Alt+F6 | Shift+7 |
| Quit, Alt+F4 | Shift+F8 |

The only targeting-family reserved adaptation is native `TargetFriendlyPrev`. Browser sound still requires its existing user audio gesture. Physical DOM/focus routing and the adaptation table are unchanged; see the [P1074 report](BROWSER_KEYBOARD_PARITY_P1074.md).

## Tests and desktop pixels

The shared P1125 fixture feeds actual wire updates, catalog hull roles/weapons, key dispatch, current-command commit, hostile events and kills into each real head. It compares 20 triads (nearest/next/previous), the center/self/hostile/killed→rescue/clear sequence, and all C2 HUD values across five worlds × two sizes × three cameras × two styles. Assertions also require meaningful selected IDs, pane/bracket/lock/lead presence and cache invalidation. Warm builders and empty event drains allocate **0 bytes over 1,000 steps**, in both heads. Browser regression also verifies engaged autopilot follows the shared selection.

Final affected qualification also includes native ship/station/asteroid resolution, HD material/PBR and side-tag regressions: **462 passed / 1 optional HD-pack case skipped ×3** on desktop and **62 passed ×3** on browser. New regressions cover live Classic/Modern selection settings, same-sector native static contacts and their zero-allocation warm path. The native fallback material GPU proof passes all 24 cases each run.

All existing targeting assertions remain intact. The HUD-21 source-location guard follows the moved preview method; its assertions are unchanged. `P1124HudWiringTests` removes every C2 field from exclusions. Remaining names explicitly belong to commands, C3, C4 or desktop/VR/training options. [Affected runs](BROWSER_HUD_C2_P1125_assets/affected-tests.json) retain case outcomes.

The desktop baseline was built from an exact `git archive` of HEAD in an isolated source directory. Its `Dirty` metadata reflects discovery of the outer working tree, not modified baseline sources. The same llvmpipe renderer compared **1,848 combinations in each of five fresh processes**: **0 pixel differences, 0 semantic differences, 0 corrupt goldens**. The existing animated-badge masks account for 84/84/83/84/84 animation-only cases. No new masks or tolerances were added. [Filename/hash manifest](BROWSER_HUD_C2_P1125_assets/desktop-baseline-manifest.json), [comparison receipts](BROWSER_HUD_C2_P1125_assets/desktop-comparisons.json). The manifest names the ignored baseline PNGs/snapshots; those 1,848 files are not added to the repo. P1091's existing 1920/default overlap hashes still fail exactly as ledgered below; this is not an all-goldens-green claim.

## Full Fast qualification

The one broad run preceded the final native-mesh allocation refactor, live presentation/static-contact adapter fixes and external-camera/non-ship/style-switch fixture additions; those changes received the final isolated qualifications above. Exactly **one** full `tools/run-tests.sh --tier fast --no-build` sweep ran with artwork: **17,162 passed / 8 failed / 7 not executed**, **661.112 s**. All 9 infrastructure checks passed. The calibrated Fast limit was **11.532891 s**; seven otherwise-passing executions exceeded it. The Fast gate is **red**, not waived. [Full sanitized summary](BROWSER_HUD_C2_P1125_assets/fast-summary.json), [three isolated outcomes for every failure/timing family](BROWSER_HUD_C2_P1125_assets/isolated-non-task.json).

| Failure family | Three fresh isolated processes |
| --- | --- |
| P1091 painted mount/entity readouts | 19 passed / 2 failed each run; same ledgered Classic `C100F69A43C7A4E8…` and Modern `1093B39B5B9BA161…` hashes |
| FullSession join/ready/loadout/launch/movement/chat | 1/1 passed ×3; broad initial-side assertion was -2 vs 0 |
| PartMaskArming missing-compatible-weapon diagnostic | 1/1 passed ×3; broad capture contained another parallel test's P847 output |
| P855 out-of-range wing traphack rate limit | 1/1 passed ×3 |
| WarpTransit ship-inside-warp peer receipt | 1/1 passed ×3 |
| MissionRotation finished mission/new joiner | 1/1 passed ×3 |
| Chaff mounted mine-launcher receipt | 1/1 passed ×3 |

The six other families were already in `docs/TEST_FLAKES.md`. A new **non-task** Console-capture observation was added for the untouched PartMaskArming/Core code only, with its three passing runs; process-global output interference is an inference, not a fix. No task failure was ledgered.

All seven timing families passed three isolated processes: P814 turret carrier (1 case/run), SC2 Nanite support (2), P796 varied loadouts (3), NPC dodge (1), P1000 civ profile (10), P750 research rocks (1), P999 civ strategy (10). They are already ledgered. The seven skips are the corpus packaging-pin check (installed art lacks Git metadata), two P760 map cases without an enemy station in the same sector, one audio-device lesson check and three optional private Meshy-pack checks. There were no missing discovered results or aborted test hosts in this sweep.

Builds use a writable scratch NuGet package cache with the installed package directory as fallback. Normal restore/audit worked; `NuGetAudit=false` was not used. Solution builds report 0 warnings/errors; `tools/build-tools.sh` built all 164 tool projects. Browser Release publishing succeeds; optional `wasm-tools` optimization is unavailable on this lane, so the published proof is the SDK's ordinary unoptimized WASM build.

## Live proof and cost

The existing [P1124 harness](../../tools/p1124-hud-proof/README.md#c2-targeting-proof) is extended with `prepare.py --slice C2`; no replacement harness or production review API was added. The final capture run has **28/28 valid pairs, no missing cases and zero JavaScript page errors**, collected from Chromium **153.0.8010.0** and a real DesktopGL witness against one authenticated loopback host. All 28 native previews are present in both heads. The largest receipt timestamp gap is **198.204 ms**. [Receipts and PNG hashes](BROWSER_HUD_C2_P1125_assets/captures.json), [all 28 panel assessments](BROWSER_HUD_C2_P1125_assets/panel-review.json).

Both pilots buy the same compatible kit in the human faction's terminal stealth fighter (hull 17), through real loadout requests. It has the native lead capability missing from the default scout. They launch and navigate real warps. After the bots actually reach the battle, the driver pushes their ordinary `idle` routine to stop fresh gunfire during paired handoffs. Server flight, collision, damage and visibility remain live. No pose, sector, health, lock fraction, granted lead or HUD value is injected. A read-only camera frames the same live object for ship/off-screen/crowd/station cases; lock and velocity use actual pilot cameras. Velocity steering follows a real clear-space goal to avoid driving directly into the selected ship.

Every pair below is **desktop | browser**, at full per-head resolution. All were opened for review. “Same” refers to C2 behavior/content; the recorded differences explain why these live images are not pixel equality tests. Exact-world, exact-vector equality is covered by the headless fixtures. Live XNA vector fields serialize as empty objects through the bridge, so the live receipts establish presence/state/scalars and the PNGs establish placement.

| Situation | Classic 1920 / 800 | Modern 1920 / 800 | Per-panel assessment |
| --- | --- | --- | --- |
| Selected enemy ship | [1920](BROWSER_HUD_C2_P1125_assets/ship-Classic-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/ship-Classic-800.png) | [1920](BROWSER_HUD_C2_P1125_assets/ship-Modern-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/ship-Modern-800.png) | Same pane, native marker, native preview and style-specific box; own ranges differ by the pilots’ real positions. |
| Off-screen enemy | [1920](BROWSER_HUD_C2_P1125_assets/offscreen-Classic-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/offscreen-Classic-800.png) | [1920](BROWSER_HUD_C2_P1125_assets/offscreen-Modern-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/offscreen-Modern-800.png) | Same pane and bearing; the selection box correctly disappears off screen. Additional desktop radar objects/annotations differ. |
| Crowded side tags | [1920](BROWSER_HUD_C2_P1125_assets/crowd-Classic-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/crowd-Classic-800.png) | [1920](BROWSER_HUD_C2_P1125_assets/crowd-Modern-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/crowd-Modern-800.png) | Same tag geometry and side colors. Extra desktop non-target annotations and independent pulse phase differ. |
| Missile lock + lead | [1920](BROWSER_HUD_C2_P1125_assets/lock-Classic-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/lock-Classic-800.png) | [1920](BROWSER_HUD_C2_P1125_assets/lock-Modern-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/lock-Modern-800.png) | Both heads have full lock (1.0) and granted lead in all four pairs. Different actual ranges/noses produce different scene scale, lead/flower placement and preview basis. |
| Chase velocity | [1920](BROWSER_HUD_C2_P1125_assets/velocity-Classic-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/velocity-Classic-800.png) | [1920](BROWSER_HUD_C2_P1125_assets/velocity-Modern-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/velocity-Modern-800.png) | Same native absence of the velocity direction marker. Actual speed/vector/roll, collision wash and scene overlays differ. |
| Cockpit velocity | [1920](BROWSER_HUD_C2_P1125_assets/cockpit-velocity-Classic-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/cockpit-velocity-Classic-800.png) | [1920](BROWSER_HUD_C2_P1125_assets/cockpit-velocity-Modern-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/cockpit-velocity-Modern-800.png) | The native velocity marker is present in all four pairs in both heads; its position follows each real velocity. Collision/roll and the other scene overlays differ. |
| Friendly station | [1920](BROWSER_HUD_C2_P1125_assets/station-Classic-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/station-Classic-800.png) | [1920](BROWSER_HUD_C2_P1125_assets/station-Modern-1920.png) / [800](BROWSER_HUD_C2_P1125_assets/station-Modern-800.png) | Same Garrison pane, native selected marker and native model preview. Range/closure and own-ship status differ; extra desktop radar/command annotations remain. |

The desktop's additional non-target radar objects, contact annotations and command/notice overlays remain visible differences outside these C2 computations. They also change layout obstacles for surrounding panels. These captures claim target HUD parity, not completion of every remaining browser HUD field. Local animation phase is intentionally not fabricated to make independently started clients look synchronized.

**Native chase-marker constraint:** `WinTrek/indicator.cpp:130-148` and `HudModel.VelocityMarkerVisible` render velocity only in cockpit mode. Thus the literal requested **visible marker in chase** is not produced; the chase pairs prove its absence in both heads and the extra cockpit pairs prove the actual marker. Enabling it in chase would change desktop/native behavior contrary to item 4 and scope. Lead rendering is likewise cockpit-only. All lock pairs use a real mounted launcher and actual full-lock/granted-lead state.

The final timing run uses one browser connection, a real stationary friendly station, both styles at **1280×670**, and six **15-second** windows after two-second warm-ups. Other builds/image sweeps were idle and the desktop witness was stopped. The existing P1109 probe counts actual managed ticks/GL calls with no GPU fence or readback. These are **instrumented CPU submission** measurements under **ANGLE/Vulkan SwiftShader**, not hardware GPU benchmarks. [Complete sanitized timing](BROWSER_HUD_C2_P1125_assets/performance.json).

| Style / C2 state | Frames | CPU mean / p95 (ms) | GL draws/frame |
| --- | ---: | ---: | ---: |
| Classic off | 899 | 3.848 / 4.700 | 78.11 |
| Classic on, preview off | 899 | 4.400 / 5.200 | 90.13 |
| Classic on, preview on | 899 | 4.552 / 5.400 | 93.11 |
| Modern off | 899 | 4.300 / 5.100 | 85.13 |
| Modern on, preview off | 899 | 4.876 / 5.700 | 96.11 |
| Modern on, preview on | 899 | 4.959 / 6.000 | 99.13 |

All-on minus off mean cost is **+0.704 ms Classic / +0.659 ms Modern**. Direct warm preview instrumentation reports **0.269 / 0.261 ms mean**, **0.299 ms median**, **0.400 ms p95**, and **exactly 0 allocated bytes** (mean/median/p95 and capture/bind/draw/restore stages). It observed 907/909 preview draws, including adjacent bookkeeping frames outside the 899-frame probe windows. No texture uploads or framebuffer readbacks occurred in any measured window.

Whole-frame allocation totals include the pre-existing scene/network/runtime path: all-on is about **18.38 / 18.31 KB per frame**, versus **18.34 / 18.34 KB off**. The Classic no-preview window has a transient higher whole-process total (22.95 KB/frame); it is retained in the JSON and is not used to claim whole-scene zero allocation. The precise added-path assertions are the zero-byte warmed builder/static-contact tests and the zero-byte direct preview measurements. Native drawing retains its buffers/delegates; color-blind tags reuse a list.

A normal Release publish was separately built without custom targets. [Production WASM hashes](BROWSER_HUD_C2_P1125_assets/production-hooks.json) confirm the C1/C2 review hooks are absent. Only reviewed PNG pairs and sanitized receipts are retained here; raw accounts, passwords, host state, artwork packs and runtime binaries stay in ignored scratch.

## Remaining limits

The Fast gate remains red for the non-task failures/timing documented above. The literal visible-chase velocity capture conflicts with the preserved native/desktop camera gate; its exact source and supplemental cockpit evidence are above. Existing native deviations below are preserved to keep desktop behavior unchanged. C3/C4/commands and the other existing radar annotations remain outside this change. No new task failure was hidden or ledgered.

## Native classification

Native references use the locally inspected FreeAllegiance/Allegiance source. The [parity ledger](../parity/p1125-browser-hud-c2.csv) records eleven reused rules; they are `n/a` for new native credit, rather than claiming a second implementation.

| Classification | Difference and disposition |
| --- | --- |
| Design | Existing P256 general in-view ship/warp/station/rock tiers differ from native angular `FindTarget` (`Igc/common.cpp:509-640`); preserved in both heads. Explicit center retains the native angular picker. |
| Design | Existing port side chevrons add an indicator to native side-colored contacts (`WinTrek/radarimage.cpp:682-685`); both heads share them, with no new hull tint. |
| Design | Native velocity/lead camera gates (`WinTrek/indicator.cpp:130-148,183-405`) are retained, including absent chase velocity. Modern keeps the existing port renderer/pane presentation; no redesign. |
| Era constraint | The existing port transports owner-only lock/warning snapshots instead of native local IGC (`WinTrek/trekigc.cpp:5025-5071`); the same snapshots feed both heads. No server/wire change. |
| Era constraint | Browser-reserved OS/tab chords and the existing audio-gesture boundary require the listed P1074 adaptations; native command identity and desktop defaults remain unchanged. |
| Design | The existing P436 centered no-match line lasts 2.5 seconds; native `TrekFindTarget` commits its result without this overlay (`WinTrek/WinTrek.cpp:8957-9024`). Quote/semicolon center/clear defaults are existing port choices. |
| Era constraint | Existing scanner/sector fallbacks apply when catalogue data is missing, and allied-viz replication is not modeled (`TargetVisibility.cs`; native `Igc/shipIGC.h:341-389`). Both heads reuse the same fallback. |
| Bug, existing and preserved | Empty center selection logs and leaves the old port target; native always calls `SetTarget(m)` and clears on null (`WinTrek/WinTrek.cpp:10127-10152`). The angular candidate ranking remains native-derived. |
| Bug, existing and preserved | Native preview uses camera `m_orientation` without head-look (`WinTrek/WinTrek.cpp:426,438`); the port's existing view includes head yaw. Only the near-vertical fallback basis can differ; the shared preview comment records it. Fixing desktop geometry here would violate scope. |

Target pane/default command/source/eligibility retain their existing citations: `WinTrek/consoledata.cpp:40-277`, `WinTrek/WinTrek.cpp:8783-8854`, `Igc/shipIGC.h:2071-2161`, `effect/thinggeo.cpp:367-381`. No new gameplay rule was introduced.

## Modern option considered

A separate browser targeting/HUD implementation, a flat preview icon or new visual indicators would create another behavior to maintain. The chosen option source-compiles the desktop partials, retains the existing native mesh preview and both existing HUD styles, with narrow head adapters and bounded presentation caches. Native camera gates and reserved-key adaptations remain explicit rather than hidden behind new visual flags.
