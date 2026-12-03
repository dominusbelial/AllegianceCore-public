# Browser HUD C1 — P1124

Started **2026-12-03 17:54:42 UTC**, base `4833deac2`. Ended **2026-12-03 20:08:28 UTC**, elapsed **2 h 13 m 46 s**, within the 4-hour cap. No commits, pushes or stash operations.

The browser now uses the desktop's C1 builders and renderers for location/orders/votes, mission clock, tips,
cargo/parts, weapons and inventory, and the collapsed minimap. Classic and Modern are supported; the browser
has no Jet option. No server, wire, DOM key-routing, expanded-map styling, or C2–C4 implementation changed.

## Brief items

Times are concurrent wall-clock spans beginning with brief inspection. End times record final qualification,
not exclusive coding time. All times below are UTC on 2026-12-03.

| Item | Status | Evidence | Start | End |
| --- | --- | --- | --- | --- |
| 1. Shared builders | done | Shared `Game1.HudInfo.cs`, `Game1.HudFeedback.cs`, `FlightMinimapInputs`, `HudGameStateInputs`; desktop uses them too. Twelve cross-head fixture comparisons pass. | 17:54:42 | 19:07:04 |
| 2. Browser feeds and minimap | done | All nine C1 adapter arguments use the shared bundle; map drawn after HUD and suppressed by `StarmapOpen`. Binding caption is **TAB** in both heads. Wiring guards pass. | 17:54:42 | 19:07:04 |
| 3. Both styles | done | Twenty final synchronized desktop/browser pairs reviewed in Classic and Modern at both sizes; zero page errors. | 17:54:42 | 19:30:07 |
| 4. Headless parity tests | done | Final focused selections pass **37 desktop / 34 browser**, each **3×**; includes actual dual-assembly builders, fixture mutations and zero warm allocations. | 17:54:42 | 19:07:04 |
| 5. Same-moment proof and cost | not done | Twenty synchronized pairs and clean same-run timing complete. Requested docked location/viewed-sector text cannot be shown: native hangar hides flight HUD and browser has no docked command view. See exact limitation below. | 17:54:42 | 19:30:07 |
| Verification gates | not done | Solution and 164 tools build cleanly; normal production publish passes. Builds and scoped checks pass; one fast tier remains red on ledgered non-task results. Full training command was stopped for the time cap; bounded Fast/Live checks pass 3×. See exact gate results. | 17:54:42 | 20:08:28 |

## Shared implementation

[`Game1.HudInfo.cs`](../../src/Allegiance.ClientCore.Game/Game1.HudInfo.cs) owns the moved desktop builders,
including console text, clock, notices, cargo/parts, inventory rows and launcher/weapon readiness. Each head
supplies explicit local flight, director/spectator, selection, booster and firing inputs through its
`Game1.HudInfoState.cs`. Browser values come from the actual session, simulation and existing controls.
Desktop-only training feedback lifetime is retained through the desktop adapter. The browser drains real
feedback events and announces incoming queued orders through the same slot owner.

[`Game1.Flight.cs`](../../src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs) supplies `notices`, `console`,
`cargoLine`, `flightPartsLine`, `inventoryPane`, `inventoryVisible`, `inventorySlide`, `missionClockSeconds`
and `missionCountdown`. Classic cargo/parts draw after the minimap as on desktop. The clock remains in the
existing **GAME STATE** container; the unused standalone clock badge was not activated. Existing console
mode actions control inventory and game-state panes. The proof used the port preset: **Shift+F4** inventory;
browser **Shift+9** game state versus desktop **Alt+F7** (existing browser binding adaptation). Starmap is **Tab**.
The minimap caption reads the active browser binding, so a remapping changes its text.

[`FlightMinimapInputs`](../../src/Allegiance.ClientCore.Game/Rendering/FlightMinimapInputs.cs) captures the same
sites/edges/current sector, warnings/flash, owners, side colours, known enemies, highlights and chat cluster for
both heads. `StarmapRenderer.DrawMini` is shared. Layout geometry is retained until topology, labels, current
sector, viewport or key caption changes. Five original warning bitmaps were added to the existing verified
`scene-b1` closure: **3,168 original bytes**, no join-pack growth or new delivery route.

Warm buffers retain console/notices, inventory and weapon snapshots; text caches retain unchanged cargo,
parts, status and fitted labels. Owners use the original count-descending/side-id-ascending tie rule without
LINQ allocations. Mutation tests verify that retained values invalidate when the actual world changes.
No C1 placeholder data was introduced: unknown mission/order/ballot/cargo/carrier data stays null, and inventory
is absent when the native visibility predicate suppresses it.

The wiring test has an explicit exclusion list for the existing desktop fields outside C1:

| Scope | Excluded adapter arguments |
| --- | --- |
| C2 / commands | `velocityMarker`, `chaseAim`, `orderArrows`, `flightReference`, `leaderCommand`, `ripcord`, `commandee`, `turret`, `targetPane`, `centreHudVisible`, `targetHudVisible`, `targetPaneSlide`, `selectionBracket`, `radarPulse`, `missileTrack`, `commandPaneSlide`, `commandWing`, `commandRecipientColumn`, `commandVerb` |
| C3 / C4 | `chatHistoryVisible`, `chat`, `commandLines`, `lastBaseObjectives`, `hitConfirmation`, `podReturnInstruction`, `docked`, `dead`, `commandView`, `ghost` |
| Desktop options, VR, training | `centreReticleInWorld`, `flightReferenceInWorld`, `diagnostics`, `hidden`, `trainingOverlayId`, `roundRadar`, `showJoystickIndicator`, `controlHint` |

## Real proof

The proof uses the P1109/P1110 host, real authenticated browser and DesktopGL pilots on side 0, ordinary combat
bots, and the ordinary warp/dock autopilots. Both fly in **Ixion**, then dock in **Ceto** in the same loopback
battle (**seed=1051**). No ship pose, sector, inventory or HUD text is fabricated. Reciprocal real chat commands produce
`NEW COMMAND RECEIVED - [Home] to accept`. Each full-size pair is **desktop | browser** with a four-pixel divider.
Receipts verify equal live sector, exact backbuffer/canvas dimensions, settled inventory slides, visible clock, and notice slots. After both pilots reach the requested state, the desktop image is refreshed; recorded builder timestamps differ by **108–301 ms**, including docking.

Reproduction: [`tools/p1124-hud-proof/README.md`](../../tools/p1124-hud-proof/README.md). Scratch-only partials
add switches/receipts to a proof publish; a separate normal Release publish was checked for absence of
`ReviewHudInfo`, `ReviewC1Enable` and `ReviewOrderDesktop` in both production assemblies. Desktop resizing uses
Xvfb; SDL offscreen clipped its physical drawable at 1920 and those rejected images are not final evidence.
The browser is Chromium **153.0.8010.0**, SwiftShader; desktop uses software GL. There are **zero JavaScript page
errors**. The anonymous identity-page 401 console response is expected before registration.

| Scenario | Classic 1920×1080 | Classic 800×480 | Modern 1920×1080 | Modern 800×480 |
| --- | --- | --- | --- | --- |
| Flight | [pair](BROWSER_HUD_C1_P1124_assets/flight-Classic-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/flight-Classic-800.png) | [pair](BROWSER_HUD_C1_P1124_assets/flight-Modern-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/flight-Modern-800.png) |
| Clock | [pair](BROWSER_HUD_C1_P1124_assets/clock-Classic-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/clock-Classic-800.png) | [pair](BROWSER_HUD_C1_P1124_assets/clock-Modern-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/clock-Modern-800.png) |
| Inventory | [pair](BROWSER_HUD_C1_P1124_assets/inventory-Classic-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/inventory-Classic-800.png) | [pair](BROWSER_HUD_C1_P1124_assets/inventory-Modern-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/inventory-Modern-800.png) |
| Notice | [pair](BROWSER_HUD_C1_P1124_assets/notice-Classic-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/notice-Classic-800.png) | [pair](BROWSER_HUD_C1_P1124_assets/notice-Modern-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/notice-Modern-800.png) |
| Docked hangar | [pair](BROWSER_HUD_C1_P1124_assets/docked-Classic-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/docked-Classic-800.png) | [pair](BROWSER_HUD_C1_P1124_assets/docked-Modern-1920.png) | [pair](BROWSER_HUD_C1_P1124_assets/docked-Modern-800.png) |

| Panel | Assessment across both styles and sizes |
| --- | --- |
| Collapsed map | **Same** sector names, graph and current-sector marker/footer. Dynamic warning/enemy flash can differ with each client’s local flash clock and adjacent frames. Expanded map retains its existing browser renderer. |
| Current location | **Same** `Ixion` in flight; shared console has the same side colour. |
| Systems/weapons | **Same** gun, ammo and readiness content. Position can differ because desktop C2 radar/contact labels reserve different space; at 800 the existing desktop layout can overlap the map. Browser retains the same shared placement rules with its available labels. |
| Cargo / parts | **Same** actual group/boost/mounted-gun line; no selected cargo on these live pilots. Headless fixtures exercise nonempty cargo and selection changes. Existing width truncation is retained. |
| Inventory | **Same** Adv Scout, gun and empty cargo rows; original Classic artwork/Modern rows and slide rules. |
| Clock | **Same** game-state pane and elapsed/countdown rules. Adjacent live captures may cross a one-second boundary; frozen cross-head fixtures compare exact clock values, including countdown. |
| Queued order / ordinary notice | **Same content:** defend-Garrison order and new-command notice once delivered to each pilot. Placement can differ under the shared overlap resolver because desktop C2 labels occupy different regions. |
| Critical tips | Same slot/lifetime/format rules; live discovery events can name the other pilot on desktop and say “You've” to the discovering browser pilot. They are different recipients of the real event; adjacent captures can also straddle tip arrival/expiry. |
| Docked location / viewed sector | **On-screen proof unavailable**, not a flight-HUD capture: both hangars suppress these fields. Their actual shared builder values are `Ceto` / `Ceto`; headless docked fixtures also exercise a distinct viewed sector. |

Scene poses/effects, radar/target/chat overlays, and hangar door/launch-prompt presentation show existing head differences outside C1. The desktop regression tests retain their original assertions and image manifest.

The exact missing capture is the **docked command-view location/“Currently viewing” HUD at both sizes and styles**.
Desktop [`Game1.Rendering.cs:1532`](../../src/Allegiance.ClientCore.Game/Game1.Rendering.cs#L1532) constructs a hidden
HUD for the native hangar. Browser [`Game1.Hangar.cs:245`](../../src/Allegiance.ClientCore.Game.Browser/Game1.Hangar.cs#L245)
has no command-view scene. Adding that scene is outside C1; the four genuine hangar pairs are explicitly labelled,
and do not substitute for the unavailable command-view proof.

## Frame and allocation evidence

The clean run used one live connection, a **1280×670 canvas** in a 1280×800 browser viewport, warmed assets,
and sequential 15-second windows. Only C1 presentation changes through the scratch switch. Combat continues,
so contact counts and event traffic naturally vary. No overlapping builds/tests or captures ran inside the measured windows; the probe performs no readbacks or GPU fences. These are software-rendered CPU submission measurements, not hardware GPU timings.

| Style / C1 | Frames | Tick mean ms | Tick p95 ms | Tick max ms | Frame-gap p95 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| Classic off | 899 | 4.217 | 5.4 | 6.7 | 16.9 |
| Classic on | 899 | 5.606 | 8.1 | 16.8 | 16.8 |
| Modern off | 898 | 5.000 | 6.1 | 32.0 | 16.8 |
| Modern on | 899 | 6.068 | 7.6 | 11.2 | 16.9 |

Mean added cost: **1.388 ms Classic / 1.068 ms Modern**. Full-process allocated-byte deltas were respectively
24,975,688 / 30,441,360 / 59,327,240 / 26,870,408. Those include the evolving battle, framework and resource
work; they do not establish zero allocation for the whole game or isolate allocation caused by C1 drawing.
The dedicated headless check warms 1,000 steps then measures 1,000 actual shared-builder/map/snapshot/geometry
steps (including the browser feedback owner) at **0 bytes in each head**, passing three times. The existing
P1066 guards also pass; empty feedback polling and map measurement no longer create a new allocation per frame.

Sanitized receipts: [captures and SHA-256 hashes](BROWSER_HUD_C1_P1124_assets/captures.json),
[frame/allocation summary](BROWSER_HUD_C1_P1124_assets/performance.json),
[validation and isolation receipts](BROWSER_HUD_C1_P1124_assets/validation.json). Raw identity state, credentials,
artwork bundles, host logs and measurements remain under ignored `.scratch/p1124/`.

## Verification

- `dotnet build AllegianceCore.slnx`: **0 warnings / 0 errors**, 29.29 s on final production sources.
  Initial exploratory restores used `NuGetAudit=false`; the final solution build and production publish did not.
- `tools/build-tools.sh`: **all 164 tool projects built**. Final proof-tool revision also builds with zero warnings.
- Normal Release browser publish: **pass**; the lane reports the existing optional missing `wasm-tools` optimization
  workload message. No scratch proof hooks are present in the normal assemblies.
- Focused final tests **3×**: desktop **37/37**, browser **34/34**. Broader affected selections **3×**:
  desktop **1044 pass / 2 ledgered P1091 failures**, browser **55/55**; scene closure **3/3** and JS probe **2/2** each run.
- The existing `Hud15CommandIconTests` source-path guard now reads `Game1.HudFeedback.cs`; its assertions are unchanged.
- Original desktop 1,848-image HUD comparison matrix: **pass 3× in fresh isolated hosts**, unchanged assertions and filename manifest.
- Exactly one full fast tier: **17,071 executed, 17,058 passed / 7 failed / 6 not executed**, 691.5 s;
  calibrated limit 12.553 s. ClientCore host crash leaves **12 missing cases**. Infrastructure: **9/9**.
  This gate remains **red**; isolated passes do not turn the broad result green.
- Every failed/over-limit method ran **3×** in fresh hosts. The known P1091 method repeats **19 pass / 2 fail**;
  all other failed methods pass **1/1 ×3**, P999 passes **10/10 ×3**, and P750 passes **1/1 ×3**.
  Slowest isolated P999 theory row is 8.191 s; every isolated timing result is below the calibrated limit.
- The crash is `TcpTransport.Send:609 → ConnectionSession.Send:1398 → SendPing:638 → KeepAliveLoop:597`.
  The existing P1104c cost fixture marks 130 transports connected without sockets; its phases can reach the
  6-second keepalive. The missing-case group reproduces the crash in **2/3** runs; adding the P974 lifecycle
  class also reproduces it in **2/3**. Exact P1104c alone passes **1/1 ×3**, and the other eleven missing tests
  pass **11/11 ×3**. This non-task fixture issue is documented in [TEST_FLAKES.md](../TEST_FLAKES.md), with the
  other ledgered failures, and remains open. No fixture, transport behavior, timeout or golden was altered.
- Full artwork training command `tools/run-training-tests.sh --no-build --repeat 3` was started, then
  **stopped at 19:33 UTC**. ClientCore pass 1 completed **131/131**; MonoGame pass 1 was interrupted and
  produced no completed TRX. The recorded P1050 P912 window-class duration alone is **3.80 hours per pass**,
  so three full passes cannot fit this brief's **4-hour total cap**. This full gate is **not qualified**.
  The feedback move preserves the existing training lifetime branch; no lesson behavior was changed.
- Additional bounded training selection: the same two projects and Fast/Live filter, excluding only
  `P912TrainingWindowTests`, serially **3×**: **131/131 ClientCore and 257/257 MonoGame each run**, zero skips.
  `TR5TrainingMissions810Tests.Mission8_RunsToCompletion_AgainstTheRealEmbeddedHost` passes in all three,
  as do the real-loopback M2/M3/M4 completions and Classic/Modern P918 windows. This is explicitly
  narrower than the full training command and does not substitute a full-gate success.
- Glossary **1,295 paths**, parity CSV **6 reuse/N/A rows**, proof-script syntax, report links and whitespace: **pass**.
- Working-tree equivalent of the commit-range publish guard: **pass**, no secret/personal-email/absolute-home-path
  code hits or prohibited Meshy paths; all **20 PNG pairs reviewed**. The guard itself accepts commit ranges;
  no commits were created. The user-owned brief remains untouched. All owned loopback clients/hosts are stopped.

## Native classification

**Design:** console location/view/carrier/orders/lives/kills/ballot rules (`WinTrek/console.cpp:802–821,870–909,954–956`),
three retained ordinary tips and four expiring critical slots (`console.cpp:723–729,913–932,1047–1060`), inventory
source/rows/visibility (`WinTrek/inventoryimage.cpp:141–169,238–346,356–393`), and map ownership/flash/warnings/chat
(`WinTrek/sectormap.cpp:11–49,729–740,1043–1099`; `clintlib/clintlib.h:998–1009`) are reused through the existing port.
Native feeds its game-state clock container at `WinTrek/WinTrek.cpp:8128–8143`; keeping the clock there is intentional.

**Era constraint / existing port presentation:** the compact corner-map caption and weapon/cargo text are existing
modern-port conventions, now shared with the browser. No new native parity credit is claimed; all six rows in
[`docs/parity/p1124-browser-hud-c1.csv`](../parity/p1124-browser-hud-c1.csv) are reuse/N/A. The missing browser docked
command view is an existing port coverage gap, not a native design difference.

**Bug retained:** the desktop's secondary `BuildTipNotices` path interprets the critical tuple's `SetAt` value as
`expiresAt`; the console critical-tip path correctly uses slot pruning and supplies the visible critical messages.
This extraction preserves both existing outputs rather than changing desktop behavior within C1. The software-GL
P1091 golden mismatch is separately ledgered; its existing expected hashes were not changed.

## Modern option considered

A browser-specific panel implementation or permanently visible clock would be easy to diverge from the desktop.
The chosen implementation shares the desktop's builders, renderers, native visibility and pane actions, retains
Classic and Modern presentation, and reuses warm data/geometry. A docked command-view scene and C2–C4 panels remain
separate work; adding them here would change the requested scope and proof scenario.
