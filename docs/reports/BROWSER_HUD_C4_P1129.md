# Browser HUD C4 — P1129

Started **2026-12-04 17:30:19 UTC**, from base **fa7ea3cb6f24**. Finished **2026-12-04 19:35:25 UTC** (**2 h 5 min 6 s**, within the four-hour cap). The literal Classic label/countdown limit is recorded in item 2. No commits, pushes or stash operations.

## Brief items

Times are UTC on 2026-12-04. End times are filled when each item is verified.

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. One HudFrame capture | done | One shared capture with all named fields; actual-head fixtures and required render-path wiring pass 3×. | 17:30:19 | 19:16:20 |
| 2. Pod panel and oxygen | not done | Shared pod/oxygen complete and both styles captured. Classic retains its fixed B/P bitmap and bar; literal live labels/mm:ss conflict with desktop preservation. See limits. | 17:30:19 | 19:23:44 |
| 3. Death and ghost | done | Shared flags/gates plus real Classic/Modern docked-ghost banners at both sizes; existing hangar explanation retained without a command scene. | 17:30:19 | 19:23:44 |
| 4. Hit confirmation | done | Shared pilot-ID/other-target/same-sector 160 ms consumer; real per-head drains without audio and loopback hits verified. | 17:30:19 | 19:23:44 |
| 5. Last-base objectives | done | Shared brackets/bearings/aleph routing; real two-base construction/destruction fixture reaches the objective; retained pod workspace is allocation-free. | 17:30:19 | 19:23:44 |
| 6. Docked and command-view flags | done | World station/dead/ghost rules shared; browser command flag remains false. Unsupported docked command scene is explicitly recorded. | 17:30:19 | 19:23:44 |
| 7. Desktop unchanged | done | Pristine-base image matrix: 1,848 combinations × 3; zero pixel/semantic differences outside unchanged animation masks. Existing P1091 hash failures reproduce on pristine base. | 17:30:19 | 18:56:51 |
| 8. Cross-head parity tests | done | 60 exact compiled-head cases; C4/wiring selection 88/88 plus four real browser ghost-hangar cases. All seven exclusions removed; every affected class ran 3×. | 17:30:19 | 19:16:20 |
| 9. Same-moment proof and cost | done | Twenty reviewed pairs, real last-base objective, zero JS page errors; same-connection cost windows and zero warm C4 bytes. | 17:30:19 | 19:23:44 |
| Verification gates | done | Solution: 0 warnings/errors; all 164 tools; 155 classes ×3. One full Fast sweep remains red for inherited failures/timing; every affected method isolated 3×. See qualification. | 17:30:19 | 19:35:25 |

## Implementation

Both heads now compile `Game1.HudFrame.cs`, with per-head control/notice adapters in
`Game1.HudFrameState.cs`. The browser supplies all seven C4 adapter arguments and uses
the shared last-base projector and Classic `Game1.HudLifeDrawing.cs` bitmap pass.
The shared hit-confirmation consumer preserves the desktop pilot-ID / other-target /
same-sector rule and its 160 ms expiry independently of audio playback.

Focused qualification: all **88** shared C4/wiring cases and four additional browser ghost-hangar cases pass, including
**60** exact cross-head frame/model comparisons, positive flag/artifact/source-ship and
mouse-stick states, live key rebinding, real per-head event drains without audio, command
adapter truth, and static/moving zero-allocation scenarios. Nine core routing cases also
pass, including the existing P699b path rules and the retained workspace comparison.
The command-camera case feeds the same explicit context into both compiled shared
models; separate adapter tests require the real browser command flag to remain false
and the desktop flag to follow its camera state. This does not assert a browser command
screen exists. All **155** affected classes have now run three times alone (465 fresh processes): **7,308 passed / 6 inherited P1091 failures / 0 skipped**. All twenty live pairs passed; the single full Fast sweep and its required isolations are complete.

Classic has a separate native bitmap overlay pass; Modern draws its own textual pod/death
panel. Native feedback bitmaps and soft gauge already exist in the verified join closure,
so this change requires no additional artwork bytes. No product service, store, port or
environment variable was added.

## Head inputs

All ordinary telemetry is available from the shared world, catalogue and prediction
objects. The small head adapter supplies only controls, physical-joystick binding state
and the transient mouse-option notice. Desktop uses `_lastSentControls`; browser uses
`_ownSim.Controls`. Both retain the original source-ship speed/flag/artifact/type rules,
server resource fractions, streamed cloak and detection, actual autopilot/vector lock,
mining, warning mask, roll, afterburner power and time scale.

`MouseStick` now comes directly from each head's real `_mouseFlight` and enabled flag;
browser pointer lock sets that flag in `Game1.Flight.cs:260–262`. The only unavailable
nullable telemetry is `MouseNotice`: browser `Game1.Browser.cs:223–228` persists
sensitivity but has no transient-notice owner. It stays null. Physical joystick binding
is absent in this head; the existing shared gamepad fold remains separate. No invented
value substitutes for unknown catalogue/type data.

## Warm routing and snapshot lifetime

`LastBaseHudView` retains its public constructor, init, copy and deconstruction contract;
its internal projection coordinates advance with the current frame, following the C1/C3
buffer pattern. Moving-camera tests require zero bytes and independent record copies.
The world objective cache still checks mission, side, alliance and game-over gates on
every query. Normal-ship next-hop results invalidate with discovered aleph records.

Pod routes depend on live position and the selected station. They recompute through the
original `PodReturnNavigation` algorithm using a workspace owned by this HUD, rather than
caching a stale route. Ordinary simulation callers retain the original API. The same
routing loop serves both APIs, preserves iteration/tie rules and allocates zero bytes
when the warmed pod moves; topology and destination mutations are compared too. No
simulation or wire rule changed. The additional existing pod/navigation classes are
included in three-run qualification.

## Display limits required by desktop preservation

Desktop preservation leaves one literal pod-caption/countdown limit and a scene difference:

- Classic draws the original `conejectpoddisplaybmp` with its baked **B / P** return
  caption and O2 bar. Its bitmap pass does not render the dynamic `PodReturnInstruction`
  or a numeric mm:ss countdown. Modern renders the live **Shift + Z / G** instruction
  and countdown. The shared frame/model now supplies both values in either style;
  changing Classic's pixels would violate item 7. The literal Classic caption/countdown
  portion of item 2 remains unfulfilled.
- A real finite-lives death parks the ghost at a station. Desktop enters its existing
  docked command scene; browser retains its existing ghost hangar explanation,
  **“Ghosts cannot buy or launch again in this mission.”** The browser now draws the
  original shared HUD over that explanation with truthful docked/ghost flags and
  commandView=false. Its model gates hide flight instruments and draw the existing
  Classic/Modern death banner. No command camera or command scene is constructed.
  The backdrop difference remains for the commands slice; it does not prevent the
  requested death banner.

## Desktop regression evidence

The untouched **fa7ea3cb6f24** source was archived into
`.scratch/p1129/baseline-source` and rendered with the existing `hud2-proof` tool.
All **1,848** combinations were then compared three times against the final source:
**0 pixel differences, 0 semantic differences, 0 corrupt goldens** each time, using
unchanged animation masks (83/84/84 animation-only differences). Raw baseline images,
manifest and comparison logs remain in `.scratch/p1129/hud-baseline` and
`.scratch/p1129/hud-compare-{1,2,3}.log`.

The existing P1091 1920/default Classic and Modern hash assertions fail with exactly
the same rendered hashes on the pristine base in three isolated processes each. The
existing assertions and expected hashes are unchanged. These are inherited environment
results, not newly accepted desktop pixels; no task-code failure was added to the flake
ledger.

The only existing source-text assertions redirected for moved code are the two
`SignaturePercent: CaptureOwnSignaturePercent(` checks in
`tests/_shared/P1124HudWiringTests.cs`, formerly reading desktop `Game1.Rendering.cs`
and browser `Game1.Flight.cs`, now both reading shared `Game1.HudFrame.cs`. The
requested C4 exclusion removal and a new render-path reachability assertion are the
other changes to that class. Existing pod/death/last-base/render assertions and the
commands/desktop-option exclusion lists are unchanged.

## Same-moment live proof

The existing P1124 tool completed the final `c4` run on one loopback host with two
ordinary authenticated pilots, Chromium **153.0.8010.0**, both styles and both sizes.
The camera eye/view/projection are identical for each flight pair; each pilot keeps its
real position, resources, target and input state. Pair handoff gaps are **82–167 ms**.
Judgments below cover the requested C4 presentation. Relative radar ranges, selected
objects, roll/speed, recipient feedback and resulting text reservations vary with the
real pilot state; the 60 exact-state headless cases separately prove identical outputs
for identical inputs.

All **20** PNG pairs were visually reviewed. The fixtures use authored projectile models
and production collision/damage callbacks, real ship-to-pod-to-ghost transitions, and
construction/destruction of a second restart base. The last-base objective was reached.
No HUD value or client packet is injected. There were **0 JavaScript page errors**; the
expected pre-authentication identity 401 is a resource response, not a page exception.

| Scene / style | 1920×1080 per head | 800×480 per head | Review of both panels |
| --- | --- | --- | --- |
| flying / Classic | [pair](BROWSER_HUD_C4_P1129_assets/flying-Classic-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/flying-Classic-800.png) | same: C4 pod/death/hit/objective overlays inactive; live pilot telemetry, selected target and radar ranges differ |
| flying / Modern | [pair](BROWSER_HUD_C4_P1129_assets/flying-Modern-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/flying-Modern-800.png) | same: C4 overlays inactive; live pilot telemetry, selected target and radar ranges differ |
| hit / Classic | [pair](BROWSER_HUD_C4_P1129_assets/hit-Classic-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/hit-Classic-800.png) | same: hit flag true in both; existing Classic renderer has no confirmation-tick draw pass |
| hit / Modern | [pair](BROWSER_HUD_C4_P1129_assets/hit-Modern-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/hit-Modern-800.png) | same: white centre confirmation diagonals visible in both |
| last-base / Classic | [pair](BROWSER_HUD_C4_P1129_assets/last-base-Classic-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/last-base-Classic-800.png) | same objective text and DEFEND bearing; 800 text placement differs with live reservations |
| last-base / Modern | [pair](BROWSER_HUD_C4_P1129_assets/last-base-Modern-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/last-base-Modern-800.png) | same objective text and bearing model; measured text placement differs with live reservations |
| pod / Classic | [pair](BROWSER_HUD_C4_P1129_assets/pod-Classic-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/pod-Classic-800.png) | same native bitmap and oxygen bar; inherited fixed B/P captions and no numeric countdown remain |
| pod / Modern | [pair](BROWSER_HUD_C4_P1129_assets/pod-Modern-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/pod-Modern-800.png) | same pod identity, Shift + Z / G instruction and matching oxygen countdown; measured text positions differ |
| death / Classic | [pair](BROWSER_HUD_C4_P1129_assets/death-Classic-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/death-Classic-800.png) | same native death bitmap; different backdrop: desktop command scene and browser existing ghost hangar explanation |
| death / Modern | [pair](BROWSER_HUD_C4_P1129_assets/death-Modern-1920.png) | [pair](BROWSER_HUD_C4_P1129_assets/death-Modern-800.png) | same YOU WERE KILLED text; placement and backdrop differ with desktop command reservations and browser ghost hangar |

Receipts: [capture index](BROWSER_HUD_C4_P1129_assets/captures.json),
[per-panel review](BROWSER_HUD_C4_P1129_assets/image-review.json),
[pristine desktop comparisons](BROWSER_HUD_C4_P1129_assets/desktop-baseline.json).
The four capture groups are 3.7–3.8 KB each. The twenty pairs total 5.75 MB.

## Browser frame cost and allocation

The final run keeps the same browser connection, software-rendered scene, desktop
witness, camera, 1920×1080 viewport and frame probe for both variants. The scratch
switch selects the exact P1127 browser frame expression for “before” and the shared
capture/objective/model wiring for “after”. Each style receives 15 s prewarm and each
15 s measurement has a further 2 s settling window. No build or test ran during these
windows. The ordinary SDK publish is without the optional wasm-tools optimization.

| Style | Whole managed tick mean before → after (ms) | Tick p95 before → after (ms) | Shared capture mean after (ms) | Warm C4 bytes, total / max frame |
| --- | --- | --- | --- | --- |
| Classic | 10.3592 → 10.1320 | 11.6 → 11.4 | 0.0866 | **0 / 0**, 910 capture frames |
| Modern | 8.8853 → 8.9260 | 10.2 → 10.2 | 0.0856 | **0 / 0**, 911 capture frames |

Each frame-probe window contains 899–900 ticks; mean presentation gap is 16.66 ms.
C4 capture p95 is 0.2 ms. These are comparative CPU submission measurements on this
software-rendering host. Whole-window allocations remain about 40–41 MB from existing
scene/network/framework work. The isolated capture/objective/instruction path is zero
bytes after warmup; the old positional-frame path measured 120 bytes per capture.
Headless static and moving-camera/pod-route tests independently require zero bytes.
[Compact timing receipt](BROWSER_HUD_C4_P1129_assets/performance.json).

## Reproduction and retained raw evidence

Use `tools/p1124-hud-proof/prepare.py OUT --slice C4`, publish with its scratch targets,
build the same witness with those targets into an isolated artifacts directory, stage
the existing verified packs and finalize with client version 2.0.0. Then use the existing
`run.sh GENERATION NPM_PROJECT OUTPUT HTTPS_PORT c4 WITNESS_RUNTIME` and
`collect.py OUTPUT REPORT_ASSETS` (full instructions in the tool README). The optional
host lives setting selects the existing mission rule; it does not change server rules.
The normal Release assemblies were checked for absent proof exports:
[production receipt](BROWSER_HUD_C4_P1129_assets/production-hooks.json).

Large raw receipts, credentials, pack generations and rejected exploratory fixtures stay
under ignored `.scratch/p1129/`. The accepted live run is `live-accepted/`; isolated
TRX files are in `affected/` and `supplemental/`; raw paired timing samples are in the
accepted run's `review.json`. Earlier incomplete fixture runs are excluded from the
reported matrix. No new service, store, port, environment variable or training behavior
was introduced, so the Compose and Live-training conditional gates do not apply.

## Qualification

`dotnet build AllegianceCore.slnx` completed with **0 warnings / 0 errors**, using the
normal NuGet audit setting. Early exploratory restores used the permitted audit-off
option and scratch caches; the final plain solution gate did not need it.
`tools/build-tools.sh` built **all 164 tools** on final production source. Glossary
validation checks **1,334** paths, the parity validator accepts all six reuse rows,
Python/JavaScript syntax and `git diff --check` pass, and the working-tree hygiene
scan finds no secret, personal-email or code home-path issue. All twenty new media
files were reviewed. No existing assertion, expected hash, timeout, tier, quarantine
or calibration was relaxed; no flake-ledger entry was added.

The isolated inventory contains every existing pod/lifepod/death/ghost/last-base/HUD
class, including pod classes stored under differently named files, all HUD skins and
both client heads. **155 classes ×3 = 465 fresh processes**, **7,308 passed / 6 failed /
0 skipped**. The six failures are the same two P1091 raster assertions in each run;
pristine-base reproduction and the unchanged pixel matrix are described above.
After the final browser-only ghost-hangar addition, every browser affected class and
the shared source guard were rerun three times. The desktop production sources and
baseline comparison remained unchanged.

Exactly **one full final-code Fast sweep** ran:
`tools/run-tests.sh --tier fast --no-build --results-dir .scratch/p1129/fast-final`.
Result: **17,469 executions in 580.5 s: 17,458 passed / 5 failed / 6 not executed**.
Infrastructure passes **9/9** in 0.036 s. Four passing cases exceeded the unchanged
calibrated **11.532 s** limit. Coverage matched discovery with no missing cases.
**The broad Fast verdict remains red.** The light gate's required classification is
complete; isolated passes do not turn the sweep green or establish fixes.

All eight distinct failed/over-limit methods ran **three times alone afterwards**, in
24 fresh processes, including every theory row: **123 passed / 6 P1091 failures /
0 skipped**. Each signature is already in [the flake ledger](../TEST_FLAKES.md).

| Method / family | Full sweep | Three isolated runs (maximum case seconds per host) |
| --- | --- | --- |
| P1091 `Painted_mount_rows_and_entity_readouts_are_distinct` | Classic/Modern 1920/default expected-hash mismatch | Same two failures each time; exact RGBA hashes also reproduce on pristine base |
| `TurretGunnerFireLiveTests.Gunner_send_loop_makes_the_server_create_projectiles_along_its_orientation` | No turret projectile in its live receipt window | pass/pass/pass; 1.435 / 1.419 / 1.443 |
| `P890OwnAimLoopbackTests.Turning_and_firing_preserve_client_aim` | Existing skirmish/native sustained-aim drift | 4/4 cases each; 0.498 / 0.496 / 0.505 |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | Queued mining receipt: expected 1, got 2 | pass/pass/pass; 1.744 / 1.742 / 1.741 |
| P814b turret-carrier loadout | Passed, 15.645 s | pass/pass/pass; 3.246 / 3.232 / 3.268 |
| SC2 Nanite support selection | Civ 25 passed, 17.820 s | 2/2 cases each; 4.118 / 4.110 / 4.180 |
| P796 varied loadouts | Civ 35 passed, 13.784 s | 3/3 cases each; 5.358 / 5.381 / 5.407 |
| P1000 immutable civ profiles | Civ 3 passed, 12.573 s | 10/10 cases each; 1.796 / 1.789 / 1.533 |

The six skips are the three existing private Meshy-pack cases, the packaging-pin check
against an artwork corpus without its pinned git checkout, and two P760 ChangeStation
fixtures whose map has no same-sector enemy station. They are the existing six-skip
configuration recorded in the P1050 ledger entry. No new task test is skipped. The
socketless keepalive crash did not occur in this sweep and was not changed.

Compact evidence: [validation](BROWSER_HUD_C4_P1129_assets/validation.json) and
[method isolations](BROWSER_HUD_C4_P1129_assets/fast-isolation.json), each under 4 KB.
Raw Fast logs/TRX and isolation results remain in `.scratch/p1129/fast-final/` and
`.scratch/p1129/fast-isolation/`. The owned live host and witness completed their normal
stop/wait cleanup. Changes remain in the working tree; the user-owned brief is untouched.

## Native classification (design / era constraint / bug)

**Design:** native pod panel/endurance art (`Artwork/dialog.mdl:1926–1996,5436`),
ghost-only death banner (`dialog.mdl:1998–2003,5438–5439`; `Igc/shipIGC.h:2465–2469`),
and the existing flight/command instrument gates are reused. Modern's textual pod panel,
mm:ss countdown and 160 ms confirmation ticks are existing port presentations; Classic
retains the existing bitmap panel and has no confirmation-tick draw pass. The existing pod route improvement minimizes full flight distance to the selected
station; native orders the initial mouths by distance during its hop search
(`Igc/common.cpp:917–1008`). The retained workspace changes neither rule. The P745b
last-base text/bracket/bearing objective is also a port presentation over native elimination
rules (`FedSrv/fsmission.cpp:3698–3713,5318–5378`).

**Era constraint:** browser command/docked-sector screens are absent; no command camera
is constructed by this slice. The pointer-lock controller supplies its real integrated mouse-stick value through the
shared capture. The browser has no transient mouse-option notice owner (its sensitivity
handler only persists the setting), so `MouseNotice` is null; it has no physical-joystick
binding. Gamepad input uses the existing shared fold.

**Existing port presentation bug retained:** the Classic bitmap's B/P captions do not
follow the port's live bindings. The native bitmap matches its original defaults;
Modern's existing dynamic labels are the considered remedy. Classic's original
endurance bar and port gauge remain unchanged, without adding a numeric countdown.

**Existing bug retained:** the desktop confirmation predicate keys the pilot's ship ID,
while native credited-damage feedback uses `GetShip()->GetSourceShip()`
(`WinTrek/trekigc.cpp:4284–4302`). This extraction preserves desktop behavior, including
the boarded-gunner limitation, as required by item 7. Native has no matching screen-space
tick presentation to port; it registers physical hits and force feedback (`:4308–4321`).

## Modern option considered

Keep Modern's existing textual pod panel, dynamic key labels, oxygen countdown and ticks,
with the same shared telemetry and visibility model as Classic. A browser-only panel,
Classic redesign or new command-camera screen would change the desktop comparison;
those options were rejected for this slice. Warm capture, key text and objective geometry
reuse retained storage; the original render coordinates, text and draw order are preserved.
