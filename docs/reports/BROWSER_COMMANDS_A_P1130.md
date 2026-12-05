# Browser commands A — P1130

Started **2026-12-04 20:52:05 UTC**. Finished **2026-12-04 23:08:48 UTC**
(**2 h 16 min 43 s**, within the four-hour cap). No commits, pushes or stash operations; changes remain in the working tree.

## Brief items

Times are UTC on 2026-12-04; overlapping spans include implementation and qualification.

| Item | Status | Evidence | Start | End |
| --- | --- | --- | --- | --- |
| 1. Received orders | done | Shared received-order handlers; real serialized acknowledgement/voice/join/rescue fixtures pass across both assemblies. | 20:52:05 | 22:21:29 |
| 2. Order arrows | done | Shared native-derived arrow computation and browser model feed; current/accepted arrow fixtures pass. | 20:52:05 | 22:21:29 |
| 3. Commandee and issue order | done | Shared flight selection/default-order/fanout and pointer resolver; exact cross-head messages and real live browser-to-desktop order delivery. | 20:52:05 | 22:21:29 |
| 4. Leader-bot prompt | done | Shared leader resolver/key path; dock/launch prompts and identical ORDER_CHANGE fixture messages. | 20:52:05 | 22:21:29 |
| 5. Ripcord countdown | done | Shared countdown; six TiDi/rounding/zero/grace assertions and exact cross-head snapshots. | 20:52:05 | 22:21:29 |
| 6. Turret flag | done | Existing shared IsTurretGunner now supplied to browser model; actual boarded-state fixtures pass. | 20:52:05 | 22:21:29 |
| 7. Desktop unchanged | done | 1,848 pristine-base comparisons: zero pixel/semantic differences outside unchanged animation masks. Existing command/HUD assertions unchanged; inherited failures isolated below. | 20:52:05 | 23:03:19 |
| 8. Parity tests | done | 52 exact cross-head cases, 17 shared cases per head and both wiring guards pass 3× on final source; warm added command work allocates zero. | 20:52:05 | 22:21:29 |
| 9. Same-moment proof | done | 20 reviewed live pairs; real browser acknowledgement/issue observed over TCP; countdown in both styles/sizes; optional leader/turret limitations explicit; paired idle timings and zero added warm bytes. | 20:52:05 | 23:06:20 |
| Verification gates | done | Clean solution + 164 tools; complete repeat selections; one final-code Fast sweep with unrelated failures/timing signatures qualified below; idle live cost and zero added warm bytes. | 20:52:05 | 23:08:48 |

## Shared implementation

The actual base is `85ec8623c1cb4c50a5293a970bb340ddee1530ec`. Both heads now compile
`Game1.ReceivedOrders.cs`, `Game1.OrderArrows.cs`, `Game1.FlightCommands.cs`,
`Game1.CommandPicking.cs`, `Game1.TargetingOrders.cs` and `Game1.CommandHud.cs`.
Per-head `Game1.CommandState.cs` adapters supply audio, pause state and camera/input
ownership. `IsTurretGunner` already lived in shared `Game1.HudInfo.cs`; the browser
now supplies its result to the model. No server, wire, command-camera, Android,
service or environment setting changed.

Received orders use the same `CommandActionInput` and production session sends,
including affirmative/negative voice replies, join-wing, reciprocal rescue pickup,
queued acknowledgements and current-target updates. Browser hangar keys also reach
the shared handler. Browser commandee cycle/order/leader keys use the action map,
its existing P1074 physical DOM table and composition guards. Catalog defaults
are Home/End, Shift+PageDown, Alt+I, Ctrl+X and Ctrl+R for ripcord; no new default
binding was required. Native command IDs and target profiles remain unchanged.
The shared default-build sequence remains part of the existing flight issue path;
no commander build interface or command camera was added.

Normal flight pointer mode shares the desktop release/drag threshold and legal
pick resolver: left chooses an own-side commandee and chat subject; right targets
and engages the pilot's autopilot. Shift group recipient selection, rectangle
selection, right-click order-to-commandee, empty-space waypoint/build picks and
the command bar are command-camera-only desktop paths and remain P1131.
The browser's canvas input now preserves free-pointer mode after M turns mouse
flight off, with coordinates scaled into actual drawing-buffer pixels.

Stable commandee/ripcord/leader labels retain their exact text, the received-order
reply delegate is retained, and empty deferred-build ticks return the empty array.
These changes avoid new warm-frame allocations while preserving desktop output.
Two original compiled cues (`accept` and `vo_sal_autopilotengage`) join the existing
verified flight closure through `tools/p1051-browser-packs.py`; the starter menu
closure is unchanged. The two cues add 142,546 original bytes / 130,597 gzip bytes. The verified join plus published runtime remains 14,217,939 bytes versus the 20 MiB transfer budget; [asset receipt](BROWSER_COMMANDS_A_P1130_assets/assets.json).

Initial headless run: 72 desktop assertions passed (17 shared command cases, three wiring guards and 52 exact cross-head
state/model/serialized-wire cases). Both actual assemblies are loaded separately;
no graphics device is constructed. The main 192-class isolated matrix has completed three selections per class.
Final focused checks pass three separate runs on the viewport-correct source;
the final Fast sweep completed on that source with unrelated failures qualified below.
The complete supplementary training class now passes 17/17 in three fresh
processes, including all six Live cases per process.
Large raw logs, identity receipts, binaries and captures stay in `.scratch/p1130/`.

The only existing assertion edited so far is the source-path string in
`Hud12bSourceGuardTests.Self_target_and_command_selection_do_not_resolve_a_default_order`
(the assertion text is unchanged): `Game1.Orders.cs` → `Game1.ReceivedOrders.cs`.
`P1124HudWiringTests` is updated as expressly required by item 8; it now requires
all five command fields and leaves only the five P1131 command-view names excluded.

## Same-moment live proof

The existing `tools/p1124-hud-proof` now has a scratch-only `Commands` slice.
The loopback fixture uses authenticated WebSocket and TCP pilots in the same
PCore001 battle, ordinary bot routines, native station construction and actual
session sends. The 20 final pairs are **desktop | browser**. Both heads use the
same live station and exact world-space eye/view/projection. Model receipt gaps
are **73–116 ms**; camera matrices and accepted/current arrow inputs are identical
in every pair. No ship pose, order slot, countdown state or HUD value is injected.
Raw host/client/identity receipts and rejected runs remain in `.scratch/p1130/`;
the accepted capture run is `.scratch/p1130/live-qualified/`.

A real authored teleport station is constructed at home through the existing
fixture because the ordinary Garrison has no `SabmRipcord` capability. Browser
Ctrl+R and ordinary desktop ripcord requests start the server countdown; requests
cancel it after each capture. Catalog key presses span at least two actual browser
frames so the software-rendered fixture observes the held state. Early scratch
runs with a Garrison anchor, or a sub-frame tap under concurrent build load, are
rejected evidence.

| Situation | Classic 1920×1080 | Classic 800×480 | Modern 1920×1080 | Modern 800×480 |
| --- | --- | --- | --- | --- |
| Received order + arrow | [pair](BROWSER_COMMANDS_A_P1130_assets/received-Classic-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/received-Classic-800.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/received-Modern-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/received-Modern-800.png) |
| Browser accepted + acknowledgement | [pair](BROWSER_COMMANDS_A_P1130_assets/accepted-Classic-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/accepted-Classic-800.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/accepted-Modern-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/accepted-Modern-800.png) |
| Commandee selected | [pair](BROWSER_COMMANDS_A_P1130_assets/commandee-Classic-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/commandee-Classic-800.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/commandee-Modern-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/commandee-Modern-800.png) |
| Browser issue delivered | [pair](BROWSER_COMMANDS_A_P1130_assets/issued-Classic-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/issued-Classic-800.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/issued-Modern-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/issued-Modern-800.png) |
| Ripcord countdown | [pair](BROWSER_COMMANDS_A_P1130_assets/ripcord-Classic-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/ripcord-Classic-800.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/ripcord-Modern-1920.png) | [pair](BROWSER_COMMANDS_A_P1130_assets/ripcord-Modern-800.png) |

| Panel / action | Assessment and reason |
| --- | --- |
| Received order and arrow | **Same** defend-Garrison queued slot and current-target arrow; notice expiry can differ during live readback. The independent desktop current verb remains Goto while the browser current verb is Defend, both to the same station; arrow geometry depends on the target. Shared native slot rules do not draw a queued-only arrow: each pilot also selects the ordered station through the ordinary target path. |
| Browser accept | **Same** accepted/current target and arrows after Home. The desktop witnesses ship 8118's `CmdAccepted` / Defend (3) / station 9187 broadcast over its real TCP connection. Ordinary Affirmative replies appear in the histories. |
| Commandee label | **Same format and placement rule.** The reciprocal selection case intentionally names the other actual pilot, so names/IDs differ. The issued case cycles both heads to the same ordinary friendly ship and has the same caption. The inherited `[Insert]` caption remains unchanged although the active Port issue binding is Alt+I; the live key reference shows the actual binding. |
| Browser issue | **Same resolver and send path.** Alt+I addresses the selected desktop pilot; the desktop receives Goto (5), Station / 9187 as a real queued command. Its queued line differs from the sender's empty queue because the pilots are different recipients. |
| Ripcord | **Same** label rules and real active state. At 800 both read 9; at 1920 desktop reads 9 and browser 8 because the browser request starts earlier. Cross-head frozen fixtures compare the same timeline exactly, including TiDi, zero pin and grace. |
| Leader / turret | **Unavailable on screen in this ordinary scout fixture:** neither pilot is the elected native-drone commander or a boarded gunner. Null/false are truthful. Shared headless fixtures cover dock/launch text and key messages and actual parent/turret state; existing live leader/turret classes are included in the isolated matrix. |
| Other HUD / scene | **Same shared presentation rules.** Distinct real pilot positions explain ranges, own-relative roll/radar and self markers. Arrival/expiry of notices and different reciprocal chat senders can change transient lines. At 800 the inherited shared layout is crowded and can overlap notices/commandee/countdown; desktop pixels are unchanged. |

All 20 full pairs were visually reviewed in four contact sheets plus a full-size
received-order pair. **Zero JavaScript page errors.** The expected anonymous
identity-page 401 is a resource response before registration, not a page exception.
Sanitized evidence: [capture index](BROWSER_COMMANDS_A_P1130_assets/captures.json)
and the four linked group receipts there. Only reviewed PNG pairs and compact
JSON summaries are retained under the report assets.

## Browser frame cost and warm allocations

The final idle run is `.scratch/p1130/timing-final/`, using one browser connection,
one real desktop witness and one battle at 1920×1080. Each style warms for ten
seconds; each 15-second sample has a two-second settle. The scratch **before**
switch omits command input/update and the five new model inputs; **after** enables
the production shared paths. Accepted/current target and commandee remain real.
No readbacks, fences or per-frame serialization occur inside the timing windows.

| Style / variant | Frames | Whole managed tick mean / p95 (ms) | Added input capture mean / p95 (ms) | Capture bytes / maximum per frame |
| --- | ---: | ---: | ---: | ---: |
| Classic before | 900 | 11.105 / 12.700 | 0.002 / 0.000 | 0 / 0 |
| Classic after | 897 | 11.658 / 13.000 | 0.030 / 0.100 | 0 / 0 |
| Modern before | 899 | 9.913 / 11.600 | 0.001 / 0.000 | 0 / 0 |
| Modern after | 899 | 10.079 / 11.800 | 0.034 / 0.100 | 0 / 0 |

Both added shared captures allocate **0 bytes across every warm sample**, as do
the separate headless warm command handlers/build tick/labels/arrows/turret tests
in both heads. The retained capture counter excludes HUD drawing. Whole-window
managed allocations still include existing scene/network/framework work
(34.2–42.4 MB per window); those totals are recorded separately, not presented as
command allocations. Whole-tick changes include added drawing and live-scene
variation. These software-rendered submission measurements do not establish GPU
performance on other hardware. [Compact timing receipt](BROWSER_COMMANDS_A_P1130_assets/performance.json).
**Zero JavaScript page errors** in both the final image run and timing run.

## Desktop preservation

An unmodified `git archive` of base `85ec8623` was built independently under
`.scratch/p1130/baseline-source/`. The existing `hud2-proof` captured 1,848 pristine
combinations and compared the current renderers: **0 pixel differences, 0 semantic
differences, 0 corrupt goldens**, with **84 animation-only differences** inside the
existing unchanged masks. Evidence: [desktop baseline](BROWSER_COMMANDS_A_P1130_assets/desktop-baseline.json).
The archived source has no `.git`; the harness's commit metadata discovers the
parent working tree and prints `+dirty`. That metadata does not describe an edit
to the archived source. Raw baseline/compare images and logs remain in scratch.

The two P1091 1920/default hash assertions also reproduce on the pristine base:
**19 passed / 2 failed in each of three fresh processes**. Their expected hashes
and assertions are unchanged. Final qualification is recorded below, including the completed three-run matrix
and failed full Fast sweep with isolated controls.

## Final verification

The final source has a clean solution/tool build and passing command parity
checks. **The complete Fast gate is not green**: six unrelated assertion failures
and five timing outliers are qualified below. No production assertion, timeout,
golden, tier, quarantine or transport workaround was changed. The idle browser frame-cost windows also pass, with zero added warm capture bytes.

- `dotnet build AllegianceCore.slnx`: **0 warnings / 0 errors**, normal NuGet audit.
  `tools/build-tools.sh`: **164/164 projects built, zero warnings**, normal audit.
  The first repeat runner was interrupted during tool builds. The resumed tool
  pass used `--disable-build-servers` and a writable temporary runtime directory;
  build-server shutdown had hit the sandbox's read-only `/run/user` directory.
  Earlier scratch restores used `-p:NuGetAudit=false`; final gates need no audit exception.
- Normal Release browser publish passes. [Production assembly checks](BROWSER_COMMANDS_A_P1130_assets/production.json)
  confirm the normal Game, Browser and Page assemblies contain no command-proof
  review exports. All switches/counters are isolated scratch overlays.
- Main repeat matrix: **192 classes × 3 separate processes**, covering the named
  order/command/commandee/ripcord/leader/turret/HUD families, skins, target, radar
  and chat contracts across both heads, ClientCore and Core. Supplemental
  input/compose/binding and gunner classes also have three passing runs. The
  **15 final focused processes / 276 test executions pass**, including every
  new cross-head/command case and both wiring guards after the viewport fix.
- `tools/check-glossary-links.py`, `scripts/parity-scorecard.py` and
  `git diff --check` pass. DOM suites `p1051-input-tests.cjs`,
  `p1074-keyboard-input-tests.cjs` and `p1127-chat-input-tests.cjs` pass unchanged.
  New `p1130-command-input-tests.cjs`: **3/3 cases ×3 processes** (free pointer,
  both canvas sizes and locked relative steering).
- One full Fast sweep on the final source: **17,555 cases; 17,543 passed,
  6 failed, 6 skipped**, **612.233 s**. Infrastructure **9/9 pass**;
  calibrated per-case limit **11.530 s**. All P1130 cases pass. The 41 changed source/test/tool files retain the frozen
  fingerprint after this gate. [Final Fast receipt](BROWSER_COMMANDS_A_P1130_assets/fast-final.json).
  An earlier pre-resize diagnostic sweep remains in `fast-pre-resize/`; it is
  not presented as the final-code gate and was not rerun after the final sweep.

| Final Fast exception | Qualification / judgment |
| --- | --- |
| P1091 Classic and Modern 1920/default RGBA hashes (two failed executions) | **19 passed / 2 failed ×3** isolated class runs on current source and **the same results ×3 on pristine base**. Same ledgered `C100F69A…` / `1093B39B…` software-GL digests; no golden changed. The independent 1,848-combination desktop comparison has zero unmasked pixel/semantic differences. |
| `DeadLatchRespawnLiveTests.Remote_client_sees_victim_again_after_death_and_respawn` | Missing remote death latch after 2,500 polls. Exact existing ledger signature. Method **passes 3×**; complete two-case class **passes 3×**. |
| `P855TrapHackTests.Out_of_range_wing_id_emits_one_traphack_event_and_flood_is_rate_limited` | Nine events against an eight-event wall-clock burst bound. Exact existing ledger signature. Method **passes 3×**; complete six-case class **passes 3×**. |
| `DroneSpawnLoadoutTests.Spawned_wingman_defends_a_charge_and_damages_a_threat_without_manual_arming` | Enemy fraction 1 after 20,000 ticks. Exact existing ledger signature. Method **passes 3×**; complete three-case class **passes 3×**. No server/drone code changed. |
| `P1017BuyFlowLiveTests.Spawn_ship_refund_shown_is_the_refund_applied_Live` | `traded.Complete` false at line 502. **This exact assertion is not already ledgered** (other buy-flow receipts are). Method **passes 3×**, whole seven-case class **passes 3×**, and exact method in the independent pristine build **passes 3×**. This fixture directly exercises unchanged shop/purchase models; it never constructs Game1 or invokes command handlers. Recorded as an unrelated suite-only observation, without adding a ledger entry or claiming a green full sweep. |
| Five timing outliers | P814 turret-hull preference, P796 varied loadout (civ 35), SC2 support (civ 25), P750 native rocks and the failed wingman method above. Every method **passes 3× alone below 11.530 s**; all P796/SC2 theory rows are included. Existing ledger timing signatures; no threshold changed. |

The main repeat matrix also had the expressly out-of-scope socketless
`BotFixRegressionTests` keepalive abort once (`TcpTransport.Send:609 →
KeepAliveLoop:597`), with 297 methods reported before the host abort. The other
two full selections pass all 304. Each of the seven unreported methods then
**passes three fresh individual processes**; raw ledger signature is preserved.
A separate gunner Live repeat was interrupted without a TRX and replaced by a
fresh passing process, yielding three completed passing Live runs.

The supplementary full `P881aTrainingMissionsTests` class legitimately takes over
ten minutes. The scratch wrapper's initial 540-second bound was too short; two
hosts eventually produced 17/17 passing results after that bound, while the
third attempt was interrupted. Three fresh complete runs now pass **17/17 each**, including all six Live
cases per run, without that short wrapper bound. [Complete training receipts](BROWSER_COMMANDS_A_P1130_assets/training-complete.json). Its 11 Fast command/binding cases already
pass three separate processes. No training lesson, mask or completion rule changed.

Compact [validation index](BROWSER_COMMANDS_A_P1130_assets/validation.json),
[final focused checks](BROWSER_COMMANDS_A_P1130_assets/final-focused.json),
[final failure isolation](BROWSER_COMMANDS_A_P1130_assets/final-isolation.json),
[complete failure classes](BROWSER_COMMANDS_A_P1130_assets/final-failure-classes.json)
and [earlier isolation receipts](BROWSER_COMMANDS_A_P1130_assets/isolation.json)
retain counts and durations. Raw logs/TRX/binaries remain in `.scratch/p1130/`:
`build-final.log`, `build-tools-final.log`, `production-final-publish.log`,
`affected/`, `final-focused/`, `supplemental/`, `gunners/`, `gunner-final/`,
`socketless-isolation/`, `fast-isolation/`, `fast-final/`,
`fast-final-isolation/`, `final-failure-classes/` and `training-complete/`.

## Native classification

**Design:** received-order slot semantics and voice replies, role/target default
orders, the own-side commandee pick, source/self/visibility/sector arrow gates,
leader/drone eligibility, GA-adjusted ripcord duration and native double-half-second
rounding are the desktop port's existing native-derived rules, reused without a
new game rule. Native citations for every reused rule are in
[native rule ledger](../parity/p1130-browser-commands-a.csv). The port supplies flat arrows and a
commandee caption rather than the original spinning 3-D pointer and native
command-compose UI. Flight picks retain the desktop’s fixed normalized 0.085
radius approximation; native uses each model’s projected screen bounds
(console.cpp:1893-1899). Individual per-recipient fanout, deferred cross-sector
Goto/Build sequencing, the two-second ripcord safety grace and TimeScale are
inherited port adaptations. Native instead pins ripcord at zero until server movement.

**Era constraint:** DOM physical key codes, cancellable browser shortcuts,
trusted pointer-lock gestures and canvas coordinate scaling replace the native
window input API. Existing P1074 defaults and live labels remain authoritative.
Command-camera-only interactions remain for P1131, as required by this brief.

**Bug (inherited desktop differences, preserved):** the shared desktop arrow
projector drops targets outside the FOV, whereas native indicator.cpp:411-457
uses the ThingSite screen direction after its visibility/cluster gates. The
existing desktop command-position resolver also omits buoy targets; its target-kind
coverage is preserved. The flight picker also retains its existing
ships/stations/asteroids/warps candidate set (without probe/treasure/buoy picks)
and first-candidate equal-distance tie break; native scans all pickable models
and chooses the later equal-distance candidate (console.cpp:1869-1904). The
existing `IsTurretGunner` predicate tests ParentId, so a parented observer also
sets this flag; native console.cpp:797-804 distinguishes observer and gunner
BoardState. The static `[Insert]` commandee and `[X]` leader captions are also inherited
port UI defects with the current Alt+I / Ctrl+X Port bindings. Native's drone context menu also checks StayDocked and distinguishes
carrier Dock/Flee behavior; the existing port resolver exposes its simpler
DOCK/LAUNCH prompt. P1130 changes none of those desktop decisions.

## Modern option considered

A separate browser command model, browser-only countdown, or new DOM command
buttons would make behavior drift and bypass the existing catalog handlers.
The chosen option compiles the same partials and keeps only platform input/audio
ownership in each head. Stable-label/delegate retention preserves the desktop
text and wire order while avoiding new warm allocations. Rebinding-aware
commandee/leader captions, replacing the inherited observer predicate, broader
arrow projection and a redesigned command camera were considered and deferred:
this slice requires desktop output unchanged and reserves the camera work for P1131.
