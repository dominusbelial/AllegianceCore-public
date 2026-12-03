# P1122b — Android: a pre-start OpenXR failure keeps running flat inside VrActivity (no second activity)

Date: 2026-12-02. Repo: worktree `wt-p1122b` (branch `hermes/p1122b`), base merge commit `4e67d1ac` (master `0d50e287` +
P1121 WIP + P1122 WIP). Changes left **uncommitted** in the working tree; nothing pushed, nothing stashed.
Corpus on this lane: artwork `/srv/corpus/Artwork`, native source `/srv/corpus/Allegiance` (`local.env`).
No emulator image on this lane (no KVM): the device proof is Claude's (item 4).
No native Allegiance simulation rule is ported here (Android/MonoGame lifecycle), so no `docs/parity/*.csv` row; the
MonoGame 3.8.5.1 citations in §1 are to the framework the APK builds against.

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 0 | Report created first, kept current | done | this file, written before the first code edit | 22:16 |
| 1 | Run flat in place: pre-start failure logs and keeps the game flat in `VrActivity` (no `MainActivity`, no `Finish`, no loop stop); post-start loss unchanged; `VrFallback` reduced; `StopGameLoop` only in `OnDestroy` | done | §1: `VrActivity.FallBack` only reports; `VrFallback` has one outcome, panel steps removed; `VrFrameSinkHost` drop/pacing pinned by a test; MonoGame source verified (file:line) | 22:16–22:27 |
| 2 | Diff the two activities' `[Activity]`/`[IntentFilter]` attributes and boot code; fix what a phone user would miss; Quest manifest entries untouched | done | §2: one real gap — the P501 keyboard routing — now shared (`AndroidHardwareKeys`); theme/launchMode/configChanges/categories/resizeable/window flags/no-immersive-mode accounted for; merged APK manifest checked | 22:18–22:31 |
| 3 | Fast-tier tests: pre-start → flat here / no activity start; post-start → flat here; repeated `Unavailable` idempotent; P1122 asset tests unchanged | done | §3: `P1122bAndroidFallbackTests` (7) + the P1117 fall-back assertion updated; `P1122*` 15/15 ×3 alone; asset class untouched | 22:22–22:26 |
| 4 | `## Emulator check` hand-off (logcat lines to see and not see) | done | §4 | 22:30–22:33 |

Started 22:09 (-05). The report was the first file written and is kept current per item.

## 1. Run flat in place

### Ruling and its shape

Domingo's ruling (2026-12-02): **option A** — on a failure before the session started, do not start `MainActivity`;
keep running flat inside `VrActivity` (one activity, one `Game`, one process). Post-start loss keeps its P1117
behaviour, which is the same flat continuation. `MainActivity` stays in the app as the implicit-intent / explicit
`am start` development entry; nothing starts it automatically any more.

### Why the P1122 hand-over crashed — verified in the MonoGame source this build uses

MonoGame.Framework.Android **3.8.5.1** (the version pinned in
`src/Allegiance.ClientCore.Android/Allegiance.ClientCore.Android.csproj:85`), source at tag `v3.8.5.1`:

* `MonoGame.Framework/Platform/Threading.cs:215-230` — `Threading.Run()` first calls `EnsureUIThread()` and then,
  under `#if ANDROID`, dereferences the process-wide current game:
  `((AndroidGameWindow)Game.Instance.Window).GameView.MakeCurrent();` (`:229`).
* `MonoGame.Framework/Game.cs:66` — every `Game` constructor sets the one static `_instance = this;`
  (`Game.Instance` at `:183`, field at `:182`), and `Game.cs:160` — `Dispose` sets `_instance = null`.
* `MonoGame.Framework/Platform/Android/AndroidGameWindow.cs:96-101` — `OnUpdateFrame` (the callback of whichever
  view scheduled the frame) runs `GameView.MakeCurrent(); Threading.Run();` unconditionally; `OnRenderFrame`
  (`:89-94`) does the same.
* `MonoGame.Framework/Platform/Android/AndroidGameActivity.cs:88-90` — `OnDestroy` disposes `Game` and nulls it, and
  `MonoGameAndroidGameView.cs:287-292` — the view's `Dispose` calls `Stop()` (`:295-311`, sets `Exiting` and cancels
  the token).

So the frame dispatched by the FIRST activity's view executes `Threading.Run` against the *current* `Game.Instance`:
with P1122's switch the process briefly had two `Game`s, and the old view's queued frame ran while `Game.Instance`
was the new game whose window was not up (or was already nulled by the first game's `Dispose`). The dereference at
`Threading.Run +0x5` is exactly `Game.Instance.Window` on a null `Game.Instance`/`Window`; `MakeCurrent` was never
reached. This confirms the brief's working hypothesis with source lines rather than a guess: MonoGame keeps
process-wide static state (`Game.Instance`, `Threading`'s `_mainThreadId`/`_queuedActions`) that assumes one game.

The fix is therefore structural: never create the second `Game`. The same view keeps running; a failed sink is
dropped by `VrFrameSinkHost`, which restores the flat pacing it saved at attach, and the game draws its normal flat
frame from then on.

### Change

`src/Allegiance.ClientCore.Vr/VrFallback.cs` (rewritten):

* `VrFallback.LogLine(bool sessionStarted, string reason)` — the two wordings, both ending
  `running flat in this activity`:
  * `[android] OpenXR start failed before the first frame: <reason>; running flat in this activity`
  * `[android] OpenXR session lost after it started: <reason>; running flat in this activity`
* `VrFallbackReporter.TryReport(sessionStarted, reason, out line)` — the failure is reported **once**; later reports
  return false with an empty line (idempotent `Unavailable` handling, testable without Android).
* `VrFallback.Shutdown` keeps the crash-safe teardown order `[StopGameLoop, DisposeGame]` for `OnDestroy`.
* Removed because they are now dead: `VrFallbackAction.SwitchToPanel`, `VrFallbackAction.KeepRunningFlat`,
  `VrFallbackStep.StartPanel`, `VrFallbackStep.FinishActivity`, `VrFallback.HandOver`, `VrFallback.Steps`,
  `VrFallback.Decide`. There is one outcome now, so an action enum with two values would be dead weight.

`src/Allegiance.ClientCore.Android/VrActivity.cs`:

```csharp
private readonly VrFallbackReporter _fallback = new();

OpenXrPresenter? presenter = null;
try { presenter = new OpenXrPresenter(...); }
catch (Exception ex) { FallBack($"the OpenXR loader could not be started: ..."); }   // no return: keep booting
_presenter = presenter;
if (presenter is not null)
{
    presenter.Unavailable = reason => RunOnUiThread(() => FallBack(reason));
    presenter.MatchAction = ...;
}
_game = AndroidGameBoot.Create(this);
if (presenter is not null) _game.AttachVrFrameSink(presenter);
SetContentView(...);
_game.Run();

private void FallBack(string reason)
{
    if (_fallback.TryReport(_presenter?.SessionStarted == true, reason, out string line))
        Console.WriteLine(line);
}
```

* The presenter-construction failure no longer `return`s from `OnCreate`: the same game is booted flat below, so the
  activity is never left black with no game (the old catch path returned before `_game` existed).
* A failure detected on the first frame (`Initialize()` → `Fail`) also just logs; the frame sink host sees
  `Failed` on the next `BeginFrame`, drops the sink and restores `FixedTimeStep`/`InactiveSleep`. Nothing in the
  activity duplicates that.
* `StopGameLoop` (`MonoGameAndroidGameView.Stop`) now has exactly one caller: `OnDestroy`, for the normal exit, and
  still runs before `_game?.Dispose()`.
* `OnPause`/`OnResume`/`OnDestroy` are unchanged; the local skirmish (server, bots, loopback port) keeps running
  through a fall-back because nothing calls `NotifyDestroyed`/`NotifyPaused` in `FallBack`.

`src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs` — only the `Unavailable` doc comment changed (it no longer says
the head drops to the panel app); no behaviour change.

## 2. What the panel activity gave

Diff of the two activities (right column = what the flat-in-`VrActivity` app has):

| Difference | `MainActivity` (panel) | `VrActivity` (flat path now) | Missed by a phone user? |
|---|---|---|---|
| Theme | `@android:style/Theme.NoTitleBar.Fullscreen` | `Theme.Black.NoTitleBar.Fullscreen` | No — both are fullscreen, no title bar; Black is a solid black window background behind the GL surface (strictly less flash at startup). Kept. |
| Orientation | Landscape | Landscape | No |
| `LaunchMode` | default (`standard`) | `singleTask` | No — better here: a second launcher tap reuses the existing activity instead of creating a second `Game` in the process. Kept. |
| `ConfigurationChanges` | Orientation, ScreenSize, KeyboardHidden, Keyboard | the same + ScreenLayout, UiMode, Density, Navigation | No — a superset: still no recreation on rotation, more config changes handled without recreation. |
| `IntentFilter` | MAIN + DEFAULT + `com.oculus.intent.category.2D` | MAIN + LAUNCHER + `com.oculus.intent.category.VR` | No on a phone/emulator: it keeps the LAUNCHER entry, so the app is launchable and is the app-drawer entry. The panel category/`<layout>` remain on `MainActivity` for Horizon OS; manifest entries untouched (out of scope). |
| `resizeableActivity` (manifest overlay) | absent (Android default: resizable) | `false` (Quest overlay, doc-driven) | No — a fullscreen landscape game; the attribute only declines Android multi-window/freeform, which the flat app cannot use meaningfully anyway. It is the immersive activity's Quest manifest entry, kept untouched per the brief. |
| Window flags in code | `Fullscreen` + `KeepScreenOn` | same | No |
| Immersive-mode code | deliberately none (`SystemUiVisibility`/`ImmersiveSticky` omitted; documented) | none | No — identical; keeping the parity avoids the "Viewing full screen" tooltip overlay. |
| **Keyboard input** | `DispatchKeyEvent` forwards hardware/virtual keys into MonoGame's `Keyboard` (P501, vendor-gate workaround) | was **missing** | **Yes** — on the emulator the virtual keyboard reports vendor/product 0, so MonoGame's view drops every key (and BACK/Escape never reach the game's menu). Fixed: the code moved to `src/Allegiance.ClientCore.Android/AndroidHardwareKeys.cs` and **both** activities call it from `DispatchKeyEvent`. MainActivity behaviour is unchanged. |
| Boot | `AndroidGameBoot.Create(this)` | same + sink attach | No — one boot, same `OfflinePanel = true`, same intro/skirmish screens (panel-only menu items are not panel-specific; the offline profile hides the LAN rows for both). |
| Lifecycle | `NotifyPaused`/`NotifyResumed`/`NotifyDestroyed` + dispose | same + `MatchAction` focus pause/resume | No — same hooks, plus VR focus. |
| Back button | Activity default (`OnBackPressed` → finish → clean `OnDestroy`) | same | No — identical path; ESC/BACK keys now reach the game where MonoGame used to drop them. |

The Quest manifest entries (`uses-feature` VR head-tracking, `com.oculus.*` metadata, the panel `<layout>`, the VR
intent category) are untouched, as the brief requires.

## 3. Tests (fast tier)

`tests/Allegiance.ClientCore.MonoGame.Tests/P1122AndroidFallbackAndAssetCaseTests.cs` — the P1122 fall-back class was
replaced by `P1122bAndroidFallbackTests` (7 tests); the asset-case class is unchanged.

1. `A_start_failure_before_the_first_frame_runs_flat_in_this_activity` — the first `TryReport(false, …)` yields
   `[android] OpenXR start failed before the first frame: …; running flat in this activity`; no `panel`, no
   `MainActivity`.
2. `A_session_lost_after_frames_were_shown_keeps_running_flat_in_this_activity` — `session lost after it started …
   running flat in this activity`.
3. `Repeated_unavailable_reports_are_idempotent` — first `TryReport` true, second and third false with empty lines.
4. `The_immersive_activity_runs_flat_and_never_starts_the_panel_or_stops_the_loop` — source guard on the `FallBack`
   body: `TryReport(_presenter?.SessionStarted == true`, and **no** `StartActivity`, `MainActivity`, `Finish()`,
   `StopGameLoop`, `NotifyDestroyed`, `NotifyPaused`; the `Unavailable` callback is still wired through
   `RunOnUiThread`.
5. `A_loader_failure_still_boots_the_same_game_flat` — `OnCreate` has no `return;`, still calls
   `AndroidGameBoot.Create(this)` and attaches the sink only when the presenter exists.
6. `The_normal_exit_stops_the_loop_before_the_game_is_disposed` — `OnDestroy` stops the loop before `_game?.Dispose()`;
   `VrFallback.Shutdown == [StopGameLoop, DisposeGame]`; the stop is `MonoGameAndroidGameView.Stop()`.
7. `A_failure_before_the_first_frame_hands_the_flat_pacing_back` — a real `VrFrameSinkHost` with a sink that reports
   `Failed` from `BeginFrame`: it is dropped/disposed and `FixedTimeStep`/`InactiveSleep` come back. This confirms
   item 1's "do not duplicate it" rather than re-testing the host's own suite.

`tests/Allegiance.ClientCore.MonoGame.Tests/P1117QuestOpenXrAndroidTests.cs` — one assertion changed:
`A_session_that_never_started_falls_back_to_the_panel_activity` →
`A_session_that_never_started_keeps_the_game_flat_in_the_immersive_activity`: it now pins `TryReport(...)` and asserts
`VrActivity` does **not** contain `StartActivity(new Intent(this, typeof(MainActivity)))` or `Finish();`.

## 4. Emulator check

Run the P1122b Debug APK on the x86_64 emulator (AVD `p499emu`, no OpenXR runtime), exactly as for P1122:
`adb install -r <Signed.apk>`, then `adb shell am start -n org.allegiance.client/.VrActivity`, and watch
`adb logcat | grep -E '\[vr\]|\[android\]|ActivityTaskManager|FATAL|AndroidRuntime'`.

**Must see** (this is the P1122b evidence — one activity, one game):

```
[vr] running flat: xrEnumerateInstanceExtensionProperties failed: ErrorRuntimeUnavailable
[android] OpenXR start failed before the first frame: xrEnumerateInstanceExtensionProperties failed: ErrorRuntimeUnavailable; running flat in this activity
[android] connect screen: <n> saved server(s), player '<name>', lobby '(none)'
... the panel content loads and the intro screen appears ...
```

The `[android]` line is the new wording from `VrFallback.LogLine`; the `[vr] running flat:` line is the presenter's.
The process must stay alive afterwards, and no later `[android]` line may mention `MainActivity` or the panel.

**Must NOT see**:

```
ActivityTaskManager: START u0 {cmp=org.allegiance.client/.MainActivity}
ActivityTaskManager: Displayed org.allegiance.client/.MainActivity
FATAL EXCEPTION: main
AndroidRuntime: ... NullReferenceException
    at Microsoft.Xna.Framework.Threading.Run
```

(No `MainActivity` START/Displayed at all, no FATAL/NullReferenceException, no `AndroidRuntime` crash dump, no second
`Displayed`.)

**Then, on the same process:**

1. **Panel menu reachable** — the flat app shows the intro screen and, from it, the offline skirmish setup
   (`[android] connect screen: …` precedes the intro; `Game1`'s intro is the landing view). Open the skirmish menu
   (touch or `adb shell input keyevent KEYCODE_ESCAPE` — the P501 routing now exists in `VrActivity`, so keys reach
   the game).
2. **Offline 2v2 start** — pick the offline profile, 2v2, start; the in-process server/bots log their normal skirmish
   lines and the game renders flat. No activity transition.
3. **Pause/resume** — `adb shell input keyevent KEYCODE_HOME`, then relaunch `org.allegiance.client/.VrActivity`
   (singleTask reuses the activity) or return from recents. The local skirmish is paused on `OnPause`, resumed on
   `OnResume`; the process is the same one and no `FATAL` appears. Rotation is locked (landscape,
   `ConfigurationChanges`), so the activity is not recreated.

## Verification (light gate)

| Check | Result |
|---|---|
| `~/.dotnet/dotnet build AllegianceCore.slnx` (Debug, lane flags) | **0 warnings, 0 errors** (final tree) |
| `tools/build-tools.sh` | **all 162 tool projects built**, exit 0 |
| Android head Debug (`scripts/build-android-head.sh Debug`) | **0 warnings, 0 errors**, signed APK **529,543,495 B**; merged manifest shows `VrActivity` MAIN+LAUNCHER+VR and `MainActivity` MAIN+DEFAULT+2D with the panel `<layout>`; the APK's Android assembly carries `AndroidHardwareKeys`/`TryReport` |
| `P1122*` ×3 alone | **15/15, 15/15, 15/15** (28–39 ms) |
| `P1117*` ×3 alone | **16/16, 16/16, 16/16** (38–47 ms) |
| `VrFrameSinkHostTests` alone | **15/15** |
| `tools/run-tests.sh --tier fast` (one run) | **16,975 cases in 584.5 s**: 16,966 passed / 2 failed / 7 not executed (calibration limit 11.515 s). The 2 failures are `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920, Classic + Modern), ledgered `docs/TEST_FLAKES.md:23` and `:94`; isolated **3/3 fail** with the exact host-GL digests (`C100F69A43C7A4E8` / `1093B39B5B9BA161` instead of `DEAF3D59…` / `28FB84…`). 5 timing offenders all passed (P814b 14.1, SC2 17.5, P796 15.4, P999 13.1, P750 11.8 s) — the ledgered load-sensitive set |
| `tools/check-glossary-links.py` | **OK**, 1,280 distinct paths |

All builds use the lane flags (`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`); `TMPDIR`
is outside the worktree (`/home/domingo/.hermes/cache/scratch`) so `ExternalPaths` does not read the repo's
`local.env`; build/test scratch lives in `.scratch/` inside the worktree (git-excluded, deleted at the end).

## Notes

* **What changed** (working tree, uncommitted):
  * `src/Allegiance.ClientCore.Vr/VrFallback.cs` — `LogLine`, `VrFallbackReporter`, `Shutdown`; panel-switch action
    and steps removed.
  * `src/Allegiance.ClientCore.Android/VrActivity.cs` — runs flat on every presenter failure; loader-construction
    failure still boots the game; `StopGameLoop` only in `OnDestroy`; P501 `DispatchKeyEvent`.
  * `src/Allegiance.ClientCore.Android/AndroidHardwareKeys.cs` (new) — the P501 routing shared by both activities.
  * `src/Allegiance.ClientCore.Android/MainActivity.cs` — delegates `DispatchKeyEvent` to the shared helper (same
    behaviour).
  * `src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs` — `Unavailable` doc only.
  * Tests: `…/P1122AndroidFallbackAndAssetCaseTests.cs` (fall-back class replaced), `…/P1117QuestOpenXrAndroidTests.cs`
    (one assertion).
  * `GLOSSARY.md` (P1117 + P1122 entries), this report.
* **Not verified here**: the emulator/device run (no emulator image on this lane — item 4 is Claude's proof). The
  MonoGame source citations above are from the exact package version the APK builds against.
* **Fast-tier failure adjudication**: the only failed cases are the P1091 HUD boundary-golden pair, which fail 3/3
  alone with the digests already ledgered for this host's software-GL rasterisation (`docs/TEST_FLAKES.md:23`,
  `:94`); the HUD renderer is untouched by this change. The five slow-fast offenders passed and are the existing
  load-sensitive family. No new ledger row was needed; `docs/TEST_FLAKES.md` was not changed.
* **Evidence** (outside the repo): `~/allegiance-evidence/P1122b/` holds `android-build.log`, `build-tools.log`,
  `fast-tier.log`, `summary.json` and the MonoGame fast-tier log with the P1091 digests. `.scratch/` is deleted at
  the end.
