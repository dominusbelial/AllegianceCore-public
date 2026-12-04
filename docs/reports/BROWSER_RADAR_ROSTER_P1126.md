# Browser radar roster — P1126

Started **2026-12-04 02:08:32 UTC**; completed **2026-12-04 03:59:31 UTC**
(1 h 50 m 59 s; within the four-hour cap). Base `519926e663cc`.
No commits, pushes or stash operations. All changes remain in the working tree.

## Brief items

All times UTC, 2026-12-04. Start records the initial brief/source review; end records
completion of the item's final evidence, rather than the first implementation.

| Item | Status | Evidence | Start | End |
| --- | --- | --- | --- | --- |
| 1. One shared roster builder | done | Both real heads compile `Game1.RadarRoster.cs`; 64 exact cross-head cases × 3. Inline browser contacts and selected-static workaround deleted. | 02:08:32 | 03:48:49 |
| 2. Radar mode and settings | done | Shared Default state and native edge cycle; browser loads `hud.json`; profile/Auto, declutter, cap and palette checks pass in both heads. | 02:08:32 | 03:48:49 |
| 3. Desktop unchanged | done | Final 1,848-image comparison has zero pixel/semantic differences; snapshot visibility and receive-rotation regressions pass ×3. Existing P1091 software-GL hashes remain red. | 02:08:32 | 03:52:27 |
| 4. Browser performance | done | Eight same-run windows, both styles/sizes; full frame and direct pass measured; zero added-pass bytes in every warmed window. | 02:08:32 | 03:13:51 |
| 5. Cross-head parity tests | done | Fast/headless, every contact field/order, resolved labels, declutter decisions and side-tag RGBA; 64 combinations × 3. | 02:08:32 | 03:48:49 |
| 6. Same-moment live proof | done | Final corrected-witness 16 pairs reviewed; exact cameras, geometry and counts; zero page errors. Per-panel differences documented. | 02:08:32 | 03:55:55 |
| Verification gates | done | Zero-warning solution; all 164 tools; 96 classes ×3; completed 17,311-case final fast sweep. Raw sweep red only on ledgered failures/overruns, isolated ×3 and detailed below; hygiene/link/parity checks pass. | 02:08:32 | 03:59:31 |

## Implementation

The desktop roster moved into [`Game1.RadarRoster.cs`](../../src/Allegiance.ClientCore.Game/Game1.RadarRoster.cs),
source-compiled by both heads. The per-head `Game1.RadarRosterState.cs` adapters
supply each actual snapshot, view/projection, viewport, own/remote render pose,
command-camera and compose state. The shared capture preserves dictionary order,
visibility, own loadout, remote ripcord timing and actual simulation epoch. Every
original contact kind, nearest-enemy selection, native LOD, bracket size, range,
clip separation, order/subject/threat/flag overlay, ore/lifetime fraction, icon,
ship side tag, proof line and declutter argument stays in that single builder.

The browser deletes its ship-only contact loop and the selected-nonship exception.
The latter's now-unused helper/list/draw wrapper is removed from shared C2 code.
Classic draws the complete native bracket/icon roster; Modern receives that same
roster. C1/C2, ship art and the simulation retain their existing paths. Browser
command camera, chat compose and investment hover have no interface yet; their
adapter supplies their actual absent state, as C3/orders remain out of scope.

There is one `_radarMode` field and shared native CycleRadar edge handling. Both
start ordinary online flight in Default; desktop training retains its All reset.
The browser loads the existing resident `hud.json` through
`ProfileStorage.Default`, including declutter, label cap, round radar, colour-safe
palette and Auto/manual density. No new browser options screen was added. Auto now
uses the desktop's shared live-sector sampler and hysteresis.

Warm-path work reuses HUD-4b caches and P1096 placement tiling: struct dictionary
iteration, indexed subject/catalogue traversal, existing attitude decoding,
retained immutable part/development tech masks, and retained colour-safe palette
arrays. These change allocation behavior without changing desktop output.

Native radar icons are included in the existing deferred `scene-b1` pack. The
builder reads the real core icon fields, handles compact launcher layouts, ignores
non-ASCII debug-fill fields, and keeps verified source provenance. This adds
195,988 raw / 56,928 gzip bytes to B1 (2,563,780 raw / 631,140 gzip total). Join
bytes are unchanged. The existing revision-aware negative asset cache retries
missing icons after promotion and retains successful GPU textures. There is no
new service, store, port, environment variable, wire message or tracked corpus art.

## Tests and desktop evidence

The new headless fixture seeds own/friendly/allied/hostile ships; a station;
paired alephs; a missile aimed at the own ship; probe and mine lifetime fills;
ordinary treasure, flags, part tech and obsolete development tech; mined and
unmined rocks; and a selected nonship. Positive cases include orders, threat,
miner fill, detection, carried flag/artifact and remote ripcord overlays. It uses
real `ClientWorld` messages and the actual capture/build methods in each compiled
head, without a graphics device.

The 64 exact cross-head comparisons cover four modes × two styles × two viewports
× round/rectangular projection × small/400-rock worlds. Exports compare every
`HudContact` field, order, resolved label, declutter plan/selection and side tag.
Mutation checks verify changing poses and sector membership invalidate real data.
Warm capture + roster + labels allocate **0 bytes over 1,000 frames per mode** in
both heads, including the crowded/tech case. Icon promotion and pack offset tests
exercise their actual shared loaders/builders. The P1124 wiring guard now requires
the complete roster, profile and radar arguments, including round radar.

The latest three isolated invocations per class cover **96 classes / 288 runs**,
with **4,953 passes, six known P1091 failures and zero skips**; [compact class receipt](BROWSER_RADAR_ROSTER_P1126_assets/isolated-tests.json).
The initial and supplementary sweeps made 360 total invocations; overlapping classes use their latest three in that receipt. The HDR
class was repeated after its previously missing proof tool finished building:
20/20 ×3, including its real GPU proof. This includes every existing HUD/radar class found by `Hud|Radar|P624|P783|P786|P805`,
C1/C2, and related snapshot/labels/Auto checks. ModernHudTests' Live rendering
matrix also ran serially three times with artwork.

Only these existing source-text tests changed for the moved desktop roster:
`Hud13RadarBracketTests` and `Hud16RadarIconTests`, each changing
`Game1.Rendering.cs` to `Game1.RadarRoster.cs` (Hud13's adjacent location comment
also updated). Their assertions are unchanged. P1125's cross-head fixture/test
calls now read the selected static contact from the real complete roster, with
the same assertions, including radius, range, sector and zero allocation.

The baseline was built from an unmodified `git archive HEAD`, independently of
the edited source. Its metadata says dirty because the existing capture tool
finds the outer working tree; no baseline source was edited. Final comparison:
**1,848 compared, zero pixel differences, zero semantic differences, zero corrupt
images, 83 animation-only differences inside the existing unchanged masks**.
[Compact receipt](BROWSER_RADAR_ROSTER_P1126_assets/desktop-baseline.json).

Final desktop review restored the original outer visibility/own/Latest guard
before the art/camera drawing filters, now exercised by seven actual-snapshot
visibility cases. The final 1,848-image comparison is clean after that correction. Final per-class
requalification passes, including all nine P1100 cases ×3.

The two P1091 1920/default-scale cases produce Classic `C100F69A43C7A4E8…` and
Modern `1093B39B5B9BA161…` instead of their existing software-GL goldens. Both fail
identically in all three fresh isolated class runs, with the other 19 cases
passing. These exact signatures are already in `docs/TEST_FLAKES.md`; the full
unchanged-desktop comparison above is clean. No assertion, golden, timing limit,
filter or flake ledger was weakened or extended.

## Same-moment proof

The existing `tools/p1124-hud-proof` was extended with a Radar slice; no replacement
harness. One real loopback game, ordinary verified packs, ten combat bots, native
station construction, real autopilot rendezvous and native pilots supply the
scene. The proof later idles the bots through their existing routine. Scratch
camera configuration supplies the **same world-space eye and center, orientation,
FOV, aspect and projection** to both heads. Every pair asserts exact camera and
sector equality; signed zero is normalized numerically. The existing P1083 seam
pins render scale at 1 for the requested pixels while preserving the real sampler.
No pose, health, ore or HUD contact is injected.

All sixteen pairs were visually reviewed. Left is desktop, right browser. The
largest receipt gap is **176.968 ms**, all cameras match, and JavaScript page
errors are **zero**. Pilots keep their actual distinct positions, **38.496 m**
apart; the selected station's range therefore reads **3074 m / 3111 m**. Equal
camera position does not falsify own-relative range or attitude. All mode has
**15 ships, one station, two alephs, six probes, four treasures and 24 rocks** in
both heads. Default/Target/Minimal counts also match exactly. Live missiles/mines
were absent after idling; the headless matrix covers both with positive fields.

| Reviewed pairs | All | Default | Target | Minimal |
| --- | --- | --- | --- | --- |
| Classic 1920×1080 | [pair](BROWSER_RADAR_ROSTER_P1126_assets/All-Classic-1920.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Default-Classic-1920.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Target-Classic-1920.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Minimal-Classic-1920.png) |
| Classic 800×480 | [pair](BROWSER_RADAR_ROSTER_P1126_assets/All-Classic-800.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Default-Classic-800.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Target-Classic-800.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Minimal-Classic-800.png) |
| Modern 1920×1080 | [pair](BROWSER_RADAR_ROSTER_P1126_assets/All-Modern-1920.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Default-Modern-1920.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Target-Modern-1920.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Minimal-Modern-1920.png) |
| Modern 800×480 | [pair](BROWSER_RADAR_ROSTER_P1126_assets/All-Modern-800.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Default-Modern-800.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Target-Modern-800.png) | [pair](BROWSER_RADAR_ROSTER_P1126_assets/Minimal-Modern-800.png) |

Per-panel findings apply to each linked pair:

| Panel | Same, or visible difference with reason |
| --- | --- |
| Radar roster | Same object kinds, sites, mode gates, names, bracket tiers, side tags and native icons. All shows the complete rock/ship roster; Default reduces label tiers; Target removes ordinary friendly contacts; Minimal shows the selected station. Own-relative integer ranges differ because pilots remain 38.5 m apart. |
| Radar labels | Same Classic native tiers; same Modern priority/fade/caps. Label collisions/placements can differ with range-text widths, own identity and the desktop chat reservation, especially at 800. Existing desktop overlaps are preserved. |
| Target pane/bracket | Same real selected Garrison and projected location. Range differs as above; its shield regeneration can differ by one percent across adjacent receipt frames. |
| Status / C1 | Shared widgets; actual roll is −49° / −61°. Desktop additionally shows SIG 50%: its frame supplies `SignaturePercent`, while the browser frame still omits that existing C1 field. This roster extraction does not alter those frame inputs. Desktop also briefly shows its existing style-change toast. |
| Systems / mount rows | Same gun, ammo and readiness. Panel positions and target-readout line order can differ because the layout reserves different signature/chat/own-identity blocks; most visible at 800. |
| C2 flight marks | Same rules and actual camera; own-relative direction/velocity and marker placement reflect each pilot's actual pose. |
| 3D scene | Same fixed camera, rocks, station, alephs and ship scene. Independent animation phases and physical own-ship positions can differ. Browser cursor focus ring remains visible. |
| Chat / feedback | Desktop retains the existing C3 chat pane (including probe activity); browser has no chat pane. This also reserves different label space. C3 is outside this task. |

## Browser performance

[Compact measurements](BROWSER_RADAR_ROSTER_P1126_assets/performance.json) use one
final-source Release proof, one connection and fixed camera, **15 ships, 24
asteroids, one station, two alephs, eight probes and five treasures**. Both sizes
are actual canvas pixels, scale 1 with effects enabled. Desktop, builds and tests
were idle. Chromium 153 uses ANGLE/Vulkan SwiftShader. The existing frame probe
measures instrumented CPU submission, without GPU fences/readbacks; these are
not hardware-GPU benchmarks. Each before/after window contains **899 frames over
15 seconds**, after a retained 20-second prewarm per variant and the usual
two-second per-window warmup. Scene/network/probe are identical; the scratch
switch uses HEAD's original browser contact/drawing code for before.

| Style / pixels | Whole-frame CPU mean before → after | p95 before → after | Mean delta | Shared snapshot + roster mean / p95 | Added-pass bytes |
| --- | --- | --- | --- | --- | --- |
| Classic 800×480 | 6.421 → 8.541 ms | 7.4 → 9.5 ms | +2.120 ms | 0.329 / 0.4 ms | 0 |
| Classic 1920×1080 | 7.580 → 9.337 ms | 9.0 → 11.0 ms | +1.757 ms | 0.379 / 0.5 ms | 0 |
| Modern 800×480 | 5.775 → 7.144 ms | 6.6 → 8.2 ms | +1.369 ms | 0.314 / 0.4 ms | 0 |
| Modern 1920×1080 | 8.365 → 8.348 ms | 9.5 → 9.7 ms | −0.017 ms | 0.393 / 0.5 ms | 0 |

The direct legacy pass averages 0.076–0.121 ms; the full shared pass costs about
0.23–0.29 ms more. Whole-frame deltas include drawing many new labels/icons and
software-driver/runtime noise; the nearly flat Modern 1920 pair is not a claim
that more contacts are free. The Classic cost is material, so this implementation
already reuses the desktop caches/tiling, retained snapshots and immutable masks.
It does not reduce browser contacts or introduce a second label budget.
Classic submits roughly 157 → 238/240 draws per frame; Modern roughly
138/139 → 146/151. The extra Classic draw work is visible in its CPU delta.

**All eight measured roster windows allocate exactly zero bytes**, including
maximum per-frame zero, over 907–911 directly counted frames per window (adjacent
bookkeeping frames extend past the 899-frame probe windows). The separate shared
20-second prewarm also allocated zero. A preliminary run with only two-second
warmups caught one 144-byte legacy event and one 192-byte shared event in its
first Classic 800 pair; its remaining six windows were zero. Those early-window
observations remain in `.scratch/p1126/timing-final2/`, along with the final
prewarm counters (legacy 408 bytes, shared zero). The longer prewarm precedes all
reported final windows; no individual measured frame was discarded.

Whole-process bytes include the existing scene/network/runtime and proof queries:
legacy **48.6–52.6 KB/frame**, shared **44.9–53.8 KB/frame**. This is not a claim of
whole-scene zero allocation. The zero-byte checks measure the added snapshot and
roster directly, plus the headless warm roster/labels tests. Final raw frames and
counters are in `.scratch/p1126/timing-warm/`; the earlier publish without the local
host's required client-version metadata stopped at Join unavailable and supplied
no measurement.

## Gates and retained evidence

- Final `dotnet build AllegianceCore.slnx`: **zero warnings, zero errors** after the desktop visibility correction (`solution-complete.log`).
- Final `tools/build-tools.sh`: **all 164 tool projects built**, zero warnings/errors (03:48:02).
- Glossary links (**1,312 paths**), parity scorecard and `git diff --check` pass.
  Working-tree text scans find no secrets, personal email or home paths in code;
  all 16 new media pairs were reviewed. [Compact verification](BROWSER_RADAR_ROSTER_P1126_assets/verification.json).
- Full fast suite on final code: **completed**, 17,311 cases / 968.3 s;
  **17,301 passed, four failed, six skipped**. All seven projects completed. Both quarantine cases, all nine infrastructure
  checks and coverage accounting pass.
  The raw gate remains **red** on the four cases and two timing overruns below.
  [Compact full-suite/isolation receipt](BROWSER_RADAR_ROSTER_P1126_assets/fast-suite.json).
  The preliminary pre-fix sweep was stopped; a later parallel attempt ended with
  exit 143 before two projects emitted TRX. Neither is claimed as a completed
  sweep. The completed serial run includes the final visibility guard and all
  seven regression cases. No production code changed after it.

| Final-sweep failure / overrun | Existing ledger signature | Three isolated runs |
| --- | --- | --- |
| P1091 Classic and Modern 1920/default pixels | Existing exact hashes; `docs/TEST_FLAKES.md:11679` | Both fail with the same hashes in each of three fresh hosts; the other 19 cases pass each time. |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | One queued `AsteroidMined`; ledger :8698/:11682 | pass / pass / pass, 1.78 / 1.77 / 1.78 s |
| `NpcAutoLaunchLiveTests.Docked_npc_miner_auto_undocks_after_cooldown_then_mines` | Ore zero after auto-undock; ledger :1880 | pass / pass / pass, 3.13 / 3.01 / 3.16 s |
| `P999CivStrategyTests.Every_profile_is_reachable_in_catalog_and_actual_side_buy_gates`, civ 5 | Assertions pass but 12.635 s exceeds calibrated 11.516 s; ledger :11402 | all ten theory rows pass in each repeat; slowest row 4.560 / 4.505 / 4.506 s |

The six Fast skips are existing preconditions: three optional private-art tests,
one packaging-pin check because the corpus is not a Git checkout, and two map
fixtures with no enemy station in the same sector.

Core/server/tests in those last three rows are unchanged by this task. NPC's
30.747-second failed sweep case is also a timing overrun. No flake ledger was
added to or changed.

- Normal production browser publish succeeds. Both normal Wasm assemblies contain
  none of the review methods/legacy switch: [hash receipt](BROWSER_RADAR_ROSTER_P1126_assets/production-hooks.json).
  Proof-only overlays are scratch-source substitutions. `NuGetAudit=false` was
  **not** used; restored packages/audit used a writable scratch cache and fallback.
- No training behavior changed, so no new lesson gate. No new service/configuration
  surface; Docker files are unchanged.

Raw receipts stay ignored under `.scratch/p1126/`: `qualification/`,
`qualification-final/`, `qualification-complete/`, `qualification-hdr/`, `hud-base/`, `hud-compare-complete.log`, `live-final/`, production
and proof publish/build logs, and full frame samples. Preliminary live/setup
attempts are retained separately and are not mixed into the final 16 pairs. Only
reviewed PNG pairs (~4 MiB), this report and compact JSON summaries are retained
as task evidence. The user's `P1126_BRIEF.md` is untouched.

## Native classification

The eleven rows in [`p1126-browser-radar-roster.csv`](../parity/p1126-browser-radar-roster.csv)
track reused native rules with `n/a` credit; this extraction does not claim new native implementation credit.
Native references below were inspected in the local FreeAllegiance source.

| Classification | Existing difference and disposition |
| --- | --- |
| Design | Modern's priority/nearest-N declutter, camera-distance fade, accessibility colours and measured label placement are existing port options. Native has no declutter and its distance-alpha code is commented out (`WinTrek/radarimage.cpp:689-700`). Classic retains full-opacity native tiers. Both heads read the same saved options. |
| Design | Port side chevrons supplement the native side-coloured model icons (`WinTrek/radarimage.cpp:678-685`); fixed horizontal stat bars and the existing font substitutions differ from native's coloured bar stack (`:1372-1441`). No new visual treatment was added. |
| Design | The existing desktop roster groups objects by kind; native walks its model list (`WinTrek/radarimage.cpp:585-595`). The grouped order is preserved exactly in both heads. Missing/blank native icons retain the port's existing procedural fallback; native skips a model without an icon (`:591-595`). |
| Bug, existing and preserved | The port's pre-projection sparse-mode presence gates treat selection as the ordinary important-contact exception. Native first promotes accepted/queued orders, threats, carried flags/artifacts and highlighted treasures into its important label branch (`WinTrek/radarimage.cpp:703-736`). This pre-existing desktop difference was not changed; the shared builder preserves its exact gates. |
| Bug, existing browser C1 gap | The browser flight frame does not supply `SignaturePercent`; desktop shows its computed 50% in these pairs. Native supplies that value (`WinTrek/console.cpp:865-866`). This non-roster input remains unchanged and is called out in the panel review. |
| Era constraint | Native reads local IGC visibility, damage and simulation time. The port consumes replicated owner/side-visible state, raw own-side Detected status and a PING-seeded simulation epoch. The shared snapshot retains those existing transport boundaries; no server or wire rule changes. Native lifetime sources: `Igc/probeigc.h:271-279`, `Igc/mineigc.h:183-191`; remote ripcord: `clintlib/appmsg.cpp:953-970`. |
| Design / existing browser scope | Browser has no command camera, command/chat compose surface or investment-bucket hover. Its adapter supplies their actual absent state; desktop supplies its real state. Those C3/command interfaces remain outside this brief. Native sources: `WinTrek/radarimage.cpp:523-524,572-574,651`; `WinTrek/console.cpp:2327-2333`. |
| Era constraint | Browser artwork arrives through verified deferred packs. Negative icon lookups now use the same promotion-revision retry boundary as the other native renderers; successful textures stay resident. Native loads model icons at creation (`WinTrek/trekigc.cpp:2731-2744`). |
| Design | Range and surface clipping remain relative to each actual pilot, while declutter distance and projection use the render camera (`WinTrek/radarimage.cpp:626-636`; existing P828 camera-distance option). Equal proof cameras do not replace the pilots' physical positions. |


## Modern option considered

Modern keeps the existing desktop priority/nearest-N declutter and colour-safe palette,
using the same persisted profile values in the browser. The chosen implementation
source-compiles the full desktop roster and reuses its label caches and P1096
placement tiling. A separate browser contact budget would require another set of
visibility rules and was rejected. The native Classic presentation and desktop
output remain the reference.
