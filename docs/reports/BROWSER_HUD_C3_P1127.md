# Browser HUD C3 — P1127

Started **2026-12-04 04:45:04 UTC**, from base `6ee1dcb8d2a9`. Completed **2026-12-04 07:36:28 UTC** (2 h 51 min 24 s, within the four-hour cap). No commits, pushes or stash operations.

## Brief items

Times are UTC on 2026-12-04; overlapping spans include the initial brief/source audit and final verification.

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Shared chat implementation | done | Shared Chat/ChatSubjects/DirectoryChat partials, head adapters and both original renderers; 175-class qualification. | 04:45:04 | 07:06:35 |
| 2. Kill and event feed | done | Receive/placement/colour/lifetime audit below; real new probe destruction and three credited bot deaths; equal ordinary slots in all pairs. | 04:45:04 | 07:36:28 |
| 3. Browser compose and wire send | done | Real team/all/wing/sector/individual sends, both directions, scroll/filter/history controls, quick-chat entry and neutral composing input; zero page errors. | 04:45:04 | 07:36:28 |
| 4. Desktop unchanged | done | Existing assertions unchanged except two moved P770 paths; affected classes/matrix ×3. Exact baseline pixel failures and other ledgered flakes judged with fresh ×3 isolation. | 04:45:04 | 07:25:24 |
| 5. Signature percent | done | Both HUDs call the shared source-ship/streamed-control rule; identical fixtures and actual SIG 50% in all 16 pairs. | 04:45:04 | 07:36:28 |
| 6. Cross-head parity tests | done | All 39 new cases ×3; same models/wire bytes, warm work, exact Web JSON and public record-init/copy contracts. Wiring guard requires C3/signature. | 04:45:04 | 07:06:35 |
| 7. Same-moment proof and cost | done | Sixteen reviewed Classic/Modern 1920×1080/800×480 pairs; exact shared camera; same-run before/after/compose timings, all warm C3 scopes 0 bytes. | 04:45:04 | 07:36:28 |
| Verification gates | done | Solution 0 warnings/errors; all 164 tools plus four updated browser dependents; 175 classes ×3; one completed 17,350-case final-source fast sweep. Raw red verdict retained and ledgered cases isolated ×3. Hygiene, links and parity checks pass. | 04:45:04 | 07:36:28 |

## Implementation and source audit

Both heads compile `Game1.Chat.cs`, `Game1.ChatSubjects.cs` and `Game1.DirectoryChat.cs`.
The shared partial owns capture, system/station notices, per-line sender colours and leader flags,
recipient labels, pane configuration, compose state/animation, history/filter controls, shell handling,
typed wire sends and quick-chat navigation/resolution. The adapters provide desktop profile/briefing hooks,
browser identity/cookie HTTP context and the native text-key cue. The directory HTTP DTOs use source-generated JSON metadata for browser trimming while retaining the desktop contract. The browser uses the original Classic
`ChatRenderer` and Modern chat draw pass. History visibility remains a menu preference, exposed through
a browser toolbar button; its state/toggle now live in the shared partial.

The browser text bridge runs the same compose handler synchronously for key events, then consumes text
before flight/page shortcuts. Enter opens/sends; Escape cancels; empty-buffer Tab cycles the shared
recipient ring; typing after Tab retains the desktop's name-completion limitation. The browser recipient
selector feeds the same individual/channel subject state. Quick chat uses the desktop repository's exact
`quickchat.mdl` and `sounddef.mdl` data, embedded in the application assembly; its wire path remains shared.
The native text-key wave is delivered through the existing verified join closure and audio gesture gate; its original MIT-licensed XNB adds 3,433 raw bytes. No new service, port or product environment variable was added; Docker files and compose remain unchanged. Training lesson/simulation rules are unchanged.

The shared capture and projection retain bounded formatted-line caches and frame-owned lists.
`HudSnapshotBuffers.CaptureChat` copies lines, colours and leader flags into owned buffers; immutable
snapshots without buffers retain their original copying behavior. Chat wrapper clocks advance in place
only for frame-owned sources. Classic/Modern text caches preserve their original fitting calculations.
The shared action lookup now queries its two alternate-binding sources directly instead of allocating
a combined list on every idle poll. Signature resolution retains its part delegate and indexes the same
mounted-part list in the same order. Headless warm checks cover chat capture/projection/snapshot,
history, compose animation and the actual signature calculation at **0 bytes / 1,000 steps per head/style**.

| Event | Existing source and presentation, now shared by both heads |
| --- | --- |
| Player / server chat | `ClientWorld.Callbacks.cs:249–290` records CHATMESSAGE(23), resolves sonic captions and emits ChatReceived. `CaptureChatWindow` reads the bounded EventLog and applies the existing pane/all-chat filters. |
| Kills, deaths, ejections | `ClientWorld.cs:4996–5084` receives KILL_SHIP(105); `State/EjectFeedback.cs:35–65` produces own/killer critical lines or observer ordinary lines. They go to the shared feedback/tip slots, not a second chat-feed renderer. |
| Teleport probes | `Server.ProbeNotifications.cs:13–44` sends real server CHATMESSAGE(23), sender -1, Individual recipient and critical/noncritical voice sentinel. `ClientWorld.Callbacks.cs:287–289` also queues its feedback tip; the history line remains in Events.Chats. |
| Base events | `Server.Combat.cs:1126–1140` creates mission system chat; the non-victory destruction call is `:1632–1643`. Under-attack and capture paths also send the existing server chat/feedback notices. No browser substitute is generated. |
| Miner/drone events | `Server.Economy.cs:914–954` sends team CHATMESSAGE through BroadcastDroneChat; `Server.Lifecycle.cs:921` connects it to the simulation. `Sim/Ship.cs:8781`, `:8803`, `:8825` produce native drone requests/chatter. Miner deaths use the same KILL_SHIP feedback path. Rendering invents no event from entity deletion. |
| Local station-model notices | Both scene paths call shared `RecordMissingStationModel`; the existing `StationFallbackWarnings.Take` formats and deduplicates them. They project into this frame's pane and persist to the producing world's system history after drawing. |
| Directory lines | The existing authenticated HTTP relay and `DirectoryChatLog` feed the same flight projection; browser calls use the page's same-origin authenticated cookie. This is an existing port extension. |

There is no new server or wire rule. Ordinary tips retain the native three-slot newest-first behavior;
critical tips retain the existing four slots and non-training lifetime. Chat history retains its bounded
log and paused/autoscroll behavior. The shared implementation is `Game1.Chat.cs:273` (capture), `:404` (station notices), `:423` (model), `:479` (signature), `:524` (compose), `:661` (history), `:885` (text). Browser wiring is `Game1.Flight.cs:708,729,742`; desktop wiring is `Game1.Rendering.cs:2490,2564`.

## Browser key and focus adaptations

The existing [P1074 adaptation table](BROWSER_KEYBOARD_PARITY_P1074.md#3-browser-reserved-keys)
remains authoritative. C3 adds no reserved-chord replacement. The physical keys still resolve through
`BrowserKeyboard.State` and the live shared `InputActionCatalog` / `KeyBindingStore`.

| Input | Browser behavior and desktop comparison |
| --- | --- |
| Enter / numpad Enter | Same StartChat action: open, send, or close an empty compose. A DOM event drives the shared state synchronously before it can activate a focused page control. |
| Escape | Same cancel / quick-chat back action while composing. Outside compose the existing browser reference/toolbar Escape behavior remains. The recipient HTML select uses its own Escape to return focus to the canvas. |
| Tab / Shift+Tab | While composing, the shared empty-buffer recipient cycle owns Tab; typed Tab retains the existing no-completion behavior. Outside compose, P1074 Shift+Tab leaves the canvas for the toolbar and normal Tab navigates controls. |
| Printable text, slash, backtick/tilde, exclamation | DOM `event.key` supplies printable characters to the shared OnTextInput path. Slash is text after compose opens; it does not open compose by itself on desktop either. Backtick/tilde switches to quick chat and leading ! selects the existing shell. Backspace uses the shared raw text-edit edge. |
| Page Up / Down, Ctrl+Page Up / Down, filter chord | Same catalog history and filter handler. Compose-consumed events also reach history and retain their edge state across frame updates. A browser/OS-reserved Ctrl+Page chord cannot be guaranteed; ordinary Page Up / Down remain available. |
| R / native quick-chat binding and menu keys | Same action map, authored menu, navigation, recipient subject state, captions/order resolver and outgoing CHATMESSAGE. The existing desktop Ctrl-letter command-entry gap is retained. |
| Alt+Enter / Ctrl / Alt / Meta / OS chords | Alt+Enter retains the browser fullscreen gesture outside compose; inside compose it follows the shared StartChat matching (including send) and suppresses fullscreen. Modified printable events do not insert shortcut letters. Deliverable compose keys stop propagation and browser defaults. The OS/browser can still reserve a chord before delivery, as in P1074. |
| Recipient/history controls | An accessible channel/individual selector and a history toggle adapt desktop selection/menu surfaces. Native HTML picker navigation and type-ahead retain focus; choosing a value returns focus to flight. Text editors elsewhere keep their own keys. |
| Audio | The exact native text cue is in the verified join pack. Browser audio still requires the existing trusted gesture gate. Sonic voice playback is outside C3. |

While compose owns keys, browser flight processing uses neutral keyboard input and neutralizes mouse/gamepad
turn/movement/fire contributions, retaining throttle as desktop does. Its pad fold is skipped while composing, and composing mouse/pad movement cannot disengage an already active autopilot; the autopilot itself continues through the existing steering path. F1 and flight/HUD commands cannot
consume the typed characters. The real-wire proof verifies zero authoritative yaw, pitch, roll, weapon and
movement bits while typing `P1127 composing wads / gm`, plus F1 and Tab.

## Event placement, filtering and visibility

Both heads drain real feedback into the shared `Game1.HudFeedback.cs:22–74` slots: three ordinary tips,
newest first and retained until overwritten, and four critical tips with **7.5 s** lifetime (**30 s** in
training; `Rendering/HudConsoleText.cs:112–124`). `Game1.Feedback.cs:41–85` is the desktop drain;
`Game1.HudInfoState.cs:38–45` is the browser drain. The same Classic/Modern renderers choose their positions,
side colour and critical colour. A death line belongs in those slots; C3 does not manufacture a second kill log.

Chat retains the existing 500-entry log, seven-line default projection, configured pane geometry, pause
and ten-second autoscroll resume. Sender side tint is the desktop's **0.75 × side colour for self** and
**0.85 × for others**, with the existing leader flag/format. System and directory lines retain neutral
formatting. The existing desktop all-chat preference defaults on and also suppresses senderless Everyone/system history in this port; proof sets
the same existing filter option off on both heads so those real lines are visible.

No message class was found missing only in the browser receive path. Different recipients can legitimately
receive different lines: probe notifications require ownership or side discovery and use owner/allied
criticality (`Server.ProbeNotifications.cs:21–39`); drone chatter is side-scoped (`Server.Economy.cs:925–930`);
ordinary chat follows the same Team/Wing/Sector/Individual/Everyone routes. Earlier messages sent before one
pilot joined are not replayed. Those are server recipient/history rules, not browser omissions.

## Same-moment proof

The final run is `.scratch/p1127/final-live`, using the existing P1124 harness with its C3 scratch overlay,
real loopback host, authenticated DesktopGL/TCP and browser sessions, original verified artwork, and
P1126's ordinary warp/rendezvous method. Both pilots reach **Ixion** and stop within the shared waypoint
radius. The exact eye/view/projection matrices match in every pair; own positions remain genuine and
are retained in the [capture index](BROWSER_HUD_C3_P1127_assets/captures.json).

All **16 pairs** are actual backbuffer/canvas captures, **desktop left / browser right**, taken
**07:28:25.594–07:28:58.292 UTC**. Pair handoff gaps are **95.299–193.600 ms**. Every receipt requires
identical history text, ordinary-tip arrays, signature, camera and pixel dimensions, plus identical
recipient/input/state while composing. A real notice arriving during handoff can trigger a read-only
refresh after both clients receive it. No chat text, kill packet, pose, sector or HUD value is injected.

| Style / actual pixels per head | History | Recipient compose | Browser send arrives | Desktop send arrives |
| --- | --- | --- | --- | --- |
| Classic 1920×1080 | [pair](BROWSER_HUD_C3_P1127_assets/history-Classic-1920.png) | [pair](BROWSER_HUD_C3_P1127_assets/compose-Classic-1920.png) | [pair](BROWSER_HUD_C3_P1127_assets/browser-send-Classic-1920.png) | [pair](BROWSER_HUD_C3_P1127_assets/desktop-send-Classic-1920.png) |
| Classic 800×480 | [pair](BROWSER_HUD_C3_P1127_assets/history-Classic-800.png) | [pair](BROWSER_HUD_C3_P1127_assets/compose-Classic-800.png) | [pair](BROWSER_HUD_C3_P1127_assets/browser-send-Classic-800.png) | [pair](BROWSER_HUD_C3_P1127_assets/desktop-send-Classic-800.png) |
| Modern 1920×1080 | [pair](BROWSER_HUD_C3_P1127_assets/history-Modern-1920.png) | [pair](BROWSER_HUD_C3_P1127_assets/compose-Modern-1920.png) | [pair](BROWSER_HUD_C3_P1127_assets/browser-send-Modern-1920.png) | [pair](BROWSER_HUD_C3_P1127_assets/desktop-send-Modern-1920.png) |
| Modern 800×480 | [pair](BROWSER_HUD_C3_P1127_assets/history-Modern-800.png) | [pair](BROWSER_HUD_C3_P1127_assets/compose-Modern-800.png) | [pair](BROWSER_HUD_C3_P1127_assets/browser-send-Modern-800.png) | [pair](BROWSER_HUD_C3_P1127_assets/desktop-send-Modern-800.png) |

| Panel | Review result in all four style/size combinations |
| --- | --- |
| Chat pane | **Same** text, ordering, filtering, seven-line window and geometry. Self-sent text deliberately uses 0.75× side colour on its own head and 0.85× on the other head; both palettes are retained in the JSON. Neutral system lines and sender/leader rules are shared. |
| Compose | **Same** resolved individual recipient, typed text, compose state and pane. Browser F1 and Tab do not escape compose; authoritative yaw/pitch/roll and weapon/movement bits remain zero while typing `P1127 composing wads / gm`. |
| Kill/ejection tips | **Same** three ordinary observer slots, contents, colour and placement. Three fresh real bot deaths fill the slots so earlier recipient-relative self/ejection feedback cannot obscure the comparison. |
| Probe/system lines | **Same** actual activation/destruction history. The host deploys authored Teleport Probe 2 (type 600), waits its real 15 s activation, then applies positive authored damage: result Killed, fraction 0. Critical-tip lifetime remains the shared 7.5 s rule. |
| Signature | **Same**, SIG **50%** in every pair, from the actual streamed-control/source-ship calculation. |
| Other telemetry/scene | Per-pilot range, roll, self labels, ship position/loadout/readiness and scene details can differ. The pilots are separate live ships; the shared camera does not replace either pose. No whole-image pixel equality is claimed. |

Both histories contain real browser **team, all, wing, sector and individual** messages and desktop all/team
messages, with their actual sender, target and recipient fields in the compact index. Quick chat opens
and cancels through its real menu. Page Up/Down scrolls the actual pane; the visible history button hides
and restores it; the live filter chord changes ALL → PLAYERS → ALL. All those controls pass, and the
entire combined run records **zero JavaScript page errors**. Source regression fixtures also send the
actual authored quick-chat leaf and compare outgoing bytes across heads.

## Browser cost and warm allocations

[Compact performance receipt](BROWSER_HUD_C3_P1127_assets/performance.json) comes from the **same final
combined run and browser connection** as the pairs. The desktop is stopped before timing; builds, tests,
image sweeps and other proofs are idle. Chromium 153 uses ANGLE/Vulkan SwiftShader, scale 1 and effects on.
All six windows use an actual **1920×1080** canvas with **12 drawn ships**. Each contains **899–900 frames
across 15 s**, following 15 s prewarm and the existing two-second warmup. The scratch switch changes only
C3 presentation/history/signature; the existing frame probe has no GPU fence/readback. These are
instrumented CPU submission measurements, not hardware-GPU benchmarks.

| Style | Whole-frame CPU mean before → after | p95 before → after | Mean delta | Capture/projection/owned-copy mean / p95 | Warm added-work bytes |
| --- | --- | --- | --- | --- | --- |
| Classic | 8.754 → 8.893 ms | 10.3 → 10.5 ms | +0.139 ms | 0.077 / 0.199 ms | **0** |
| Modern | 8.150 → 8.203 ms | 9.3 → 9.6 ms | +0.053 ms | 0.073 / 0.199 ms | **0** |

With the long compose line open, whole-frame means/p95 are **9.362 / 10.7 ms Classic** and
**8.364 / 9.7 ms Modern**; the corresponding capture/copy means are **0.080 / 0.079 ms**. Both compose
windows also allocate **exactly zero bytes** in capture/projection/owned-copy and chat drawing.
All six measured source scopes and all exercised drawing scopes have zero total and maximum allocation.
The capture instrument includes a conservative extra owned snapshot copy to measure that stage; direct
counter frames include adjacent bookkeeping outside the 899–900-frame probe window.

Classic submits about **225.9 → 228.9** draws/frame; Modern **156.9 → 159.9**. Whole-process allocations
remain about **35–40 KB/frame** from scene, network, framework and directory polling, and are retained in
the JSON. Their lower after totals do not imply C3 reduces whole-scene allocation. The precise zero-byte
claims are the direct warmed C3 scopes and the shared headless builder/history/animation/signature tests,
**0 bytes over 1,000 steps in each head/style and idle/compose state**. New input or incoming data may
create new strings/cache entries; steady frames reuse them. No text/contact budget or effect quality is reduced.

## Verification

- Final affected qualification: **175 classes / 525 fresh class processes**, **7,467 passed / nine failed /
  zero skipped**. [Class index](BROWSER_HUD_C3_P1127_assets/qualification.json) links eight compact receipts.
  UI/receiver classes run in full; core/wire classes retain the selected chat-method intersection,
  each class alone in three fresh processes. All **39 new cases ×3** and **32 DOM cases ×3** pass.
- The full **1,848-scenario Classic/Modern render matrix ×3** passes (98.147 / 96.504 / 96.506 s per
  five-test class host). Six qualification failures are the two baseline P1091 pixel cases ×3; the
  other three are the ledgered readout-allocation, Live training-wire and full-session ordering families.
- **ONE completed full fast sweep on final production code:** **17,350 cases**, **17,341 passed / three
  failed / six skipped**, **946.718 s**. All seven projects complete; all 19 quarantine cases and all
  nine infrastructure checks pass. One passing P999 civ-5 case takes **12.555 s**, above the unchanged
  calibrated **11.538 s** limit. The raw gate remains **FAIL**, with only the existing failures/overrun below.
  [Full-suite summary](BROWSER_HUD_C3_P1127_assets/fast-suite.json) links every fresh isolation receipt.

| Non-task failure / overrun | Existing ledger | Three fresh method-only hosts |
| --- | --- | --- |
| P1091 Classic/Modern 1920/default pixels | `TEST_FLAKES.md:23,94` | Each repeats the same Classic `C100F69A43C7A4E8…` / Modern `1093B39B5B9BA161…` signatures; other 19 theory rows pass each time. |
| Hud12b formatted-readout allocation (7,792 B, qualification) | `TEST_FLAKES.md:1178,3174` | **1/1/1 pass**, 0.007 s each. Formatter source is unchanged. |
| P910 self-chat training receive guard (qualification, Classic expected -1 / got 0) | `TEST_FLAKES.md:795` | **2/2/2 pass**, slowest 0.395 s. This calls unchanged ConnectionSession directly. |
| FullSession receipt order (qualification, expected -2 / got 0) | `TEST_FLAKES.md:113,3013` | **1/1/1 pass**, slowest 1.625 s. |
| MinerDecisionCycle did not dock/sell (fast sweep) | `TEST_FLAKES.md:1964,2377` | **1/1/1 pass**, slowest 1.006 s. Core mining code is unchanged. |
| P999 civ-5 timing overrun | `TEST_FLAKES.md:57,119` | **10/10/10 pass**, slowest case 4.467 s, below the same 11.538 s limit. |

No flake ledger, assertion, test deadline, tier, quarantine policy or calibration rule was changed.
Existing chat/compose/quick-chat/render/layout assertions remain unchanged. The only existing source-test
path edits are P770ChatKeySoundTests' two `Source(...)` arguments, from `Game1.Session.cs` /
`Game1.FlightInput.cs` to `Game1.Chat.cs`; P1124 wiring assertions are extended as requested. The original
desktop graphics-menu toggle statement remains for its unchanged source guard.

The final solution builds with **0 warnings / 0 errors** in **9.05 s**. All **164 tools** build, with the
four browser-dependent tools rebuilt after the last input gate. Normal trimmed publish succeeds and
its uninstrumented assemblies contain no review hooks. Initial cache preparation used NuGetAudit=false;
the final solution build did not. The pre-contract sweep was interrupted before completion and remains
under `.scratch/p1127/fast-pre-contract`; it is not used as final qualification.

The final sweep command is `tools/run-tests.sh --tier fast --no-build --parallel 1 --results-dir .scratch/p1127/fast-final`.
The pre/post source fingerprints match: `535ca36612ed4bc2f2de17b079e321328b4ff7228639a15bbfde5e3d02a776bb`
for all **47 changed/new source files**. No production changes followed that sweep.

[Final verification receipt](BROWSER_HUD_C3_P1127_assets/verification.json) records the source hash, zero-warning build,
normal publish hook absence and working-tree checks. `git diff --check`, all 1,321 glossary links and both
parity matrices pass. The working-tree equivalent of the publish guard scans 70 text artifacts with no
secret/personal-email/home-path hits; all 16 PNGs were reviewed for native/public artwork and private content.
The supplied brief remains an untracked input and is excluded from that artifact scan. No new media was pushed.

Raw build, test, browser, identity and host receipts remain under ignored `.scratch/p1127/`: final class
runs in `final-all-qualification`, the full sweep in `fast-final`, fresh failure/overrun repeats in
`fast-isolation`, and the accepted combined live run in `final-live`. Earlier debug/interrupted runs remain
there and are not final evidence. Retained JSON files are each **0.6–3.9 KB**; only the report, reviewed PNG
pairs and compact summaries accompany the source/test/tool changes. Everything remains in the working tree.

## Native classification

**Design reused:** Enter/escape/backspace/quick-chat/shell gates (`WinTrek/console.cpp:2335–2431`), empty-buffer
Tab cycling (`:2747–2755`), persistent team default (`:537,644`), resolved recipient names (`:1299–1338`),
per-subject sends (`:1448–1507`), sender/leader colours (`WinTrek/trekigc.cpp:4492–4498,4736–4741`),
chat-pane filtering/autoscroll (`WinTrek/chatpane.cpp:167–198,226–233,255–297,299–358`), and native signature
(`WinTrek/console.cpp:845,865–866`; `Igc/shipIGC.h:268–270`) are reused from the desktop port.

**Inherited port design:** the combined console/chat surface defaults players-only filtering off; native's separate chat pane defaults it on (`WinTrek/chatpane.cpp:146`) and sends filtered chatter to its plain-text console. C3 retains the desktop choice (`Rendering/ChatPaneModel.cs:39–44`).

**Era constraint / existing port presentation:** the browser routes physical DOM keys and text events to the
shared action catalog, requires an audio gesture, and uses an accessible recipient selector in place of a
command-camera mouse pick. The original Classic/Modern pane geometry and text remain unchanged.

**Existing port gaps/bugs retained:** typed-name completion on Tab, native Ctrl-letter command entry, alliance/
child-ship/empty-sector refinements to the recipient cycle, and the complete native shell are outside the
existing desktop implementation. System lines retain the desktop neutral formatting instead of native HQ
sender treatment (`trekigc.cpp:4743–4750`). The desktop all-chat filter also drops senderless Everyone
lines; native applies that filter inside its player-sender branch (`trekigc.cpp:4470–4493`). The browser still has no command-view UI; native subject brackets are command-camera-only
(`WinTrek/radarimage.cpp:570–574,651`). Its radar now reads real compose subjects and that same camera gate. The existing port also retains its self/other tint convention, rather than native's fuller addressed-to-me/command colour distinctions, and Classic's original ellipsis fitting behavior. These are retained presentation differences, not new browser rules.
No new native parity credit is claimed; the parity CSV marks these as reused rules.

## Modern option considered

A separate HTML chat pane would duplicate channel rules, history filtering, line colours and lifetimes.
The implementation instead retains one shared model and the original two renderers; HTML provides only
browser input/focus and recipient/history controls. Cached frame-owned snapshots retain the existing
rendering while avoiding steady chat allocations. The measured warm paths allocate zero bytes without changing either visual style or the desktop rules.
