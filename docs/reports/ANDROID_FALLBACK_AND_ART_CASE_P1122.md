# P1122 — Android: a safe fall-back to the panel app when OpenXR is unavailable, and case-blind art names

Date: 2026-12-02. Repo: worktree `wt-p1122` (branch `hermes/p1122`), base `79fcb64f9` (P1118+P1120 plus the P1121 WIP
commit). Changes left **uncommitted** in the working tree; nothing pushed, nothing stashed.
Corpus on this lane: artwork `/srv/corpus/Artwork`, native source `/srv/corpus/Allegiance` (`local.env`).
No native Allegiance simulation rule is ported here (VR lifecycle + client asset lookup), so no `docs/parity/*.csv` row;
the native behaviour reproduced is the Windows file system's case-blindness (cited below).

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 0 | Report created first, kept current | done | this file, written before the first code edit | 20:24 |
| 1 | Safe fall-back (A): stop the game loop before switching to `MainActivity`; post-start loss unchanged; fast-tier tests for the decision + stop/dispose order | done | §1: option (a); `VrActivity.FallBack` → `StopGameLoop()` before `StartActivity`/`Finish`; `VrFallback.Decide`/`HandOver`/`Shutdown`; `P1122*` 12/12 ×3 | 20:40–21:16 |
| 2 | Case-blind art lookup (B): index in `AndroidAssetSource` + `DirectoryAssetSource`, generator case fix, regenerated manifest, pin test | done | §2: `CaseBlindAssetIndex` (+`IAssetNameResolver`); manifest **3,600 → 3,719** (+119, +7.8 MiB), roots +42; `Misslebmp.mdl`/`Stationbmp.mdl`/`Targetedbmp.mdl` pinned; `P1122*` + packaging pins green ×3 | 20:30–21:12 |
| 3 | Build proof: Debug APK 0/0 (APK not run) | done | §3: signed APK **529,543,495 B**, 0 warnings / 0 errors, `assets/artwork/` **3,719** entries with the three case-blind names | 20:41–21:13 |
| 4 | No regression: packaging/P1116/P1117/P1121/QuestPanelPackaging/asset-source tests green, changed assertions listed | done | §4: Debug/Release 0/0, 162 tools, Android Debug 0/0, every named suite ×3 alone, one fast tier (16,936 cases, 3 failures — all ledgered and isolated); assertions changed: P1117 (1), P800 (1 test) | 21:16–21:45 |

Started 20:24 (-05); hands-on ≈ 80 m. The report was the first file written and was kept current per item.

## 1. Safe fall-back

### Choice: (a) stop the game loop, then hand over

Option (b) — keep running flat inside `VrActivity` — was rejected: the panel activity is what gives the app its
Horizon OS panel identity (`com.oculus.intent.category.2D`, P1113), its `<layout>` panel size
(`Properties/QuestPanelOverlay.xml`), its non-immersive window/orientation handling and the pointer-touch path the
P1113 report proved reachable on a Quest; a VR-category activity is treated as immersive by Horizon OS, so it
cannot double as the panel. So the app still switches; what changed is the order.

### Why the old path crashed

The crash chain in the P1121 emulator log is MonoGame's own lifecycle:

* MonoGame.IO.Android runs the game from a frame loop the view schedules:
  `MonoGameAndroidGameView.WorkerThreadFrameDispatcher` → `RunIteration` → `UpdateAndRenderFrame` →
  `AndroidGameWindow.OnUpdateFrame` → `GameView.MakeCurrent()` and `Game.Tick()`
  (MonoGame 3.8.5.1, `Platform/Android/AndroidGameWindow.cs:100-124`,
  `Platform/Android/MonoGameAndroidGameView.cs` `RunIteration`/`UpdateAndRenderFrame`).
* `AndroidGameActivity.OnDestroy` disposes the game itself (`Platform/Android/AndroidGameActivity.cs:79-88`,
  `if (Game != null) Game.Dispose()`), and `AndroidGameWindow.Dispose` drops `GameView`
  (`AndroidGameWindow.cs:315-322`).
* The frame loop only leaves that path through its state machine: `Stop()` sets `InternalState.Exiting` and cancels
  the token, after which `RunIteration` runs `Exiting` → `Exited` and the loop's `finally` destroys the GL
  surface/context without rendering (`MonoGameAndroidGameView.cs` `Stop`, `RunIteration` cases `Exiting`/
  `Exited_GameThread`).
* `Game.Exit()` is NOT a loop exit on Android: `AndroidGamePlatform.Exit()` is
  `Game.Activity.MoveTaskToBack(true)` (`Platform/Android/AndroidGamePlatform.cs:44-48`), i.e. it backgrounds the
  task and leaves the loop running.

So the old `FallBack` started the panel and called `Finish()` while the view's loop was still live; `OnDestroy`
then disposed the game (MonoGame does it even without our own `Dispose`), and the next queued frame dereferenced the
torn-down view — `NullReferenceException at MonoGameAndroidGameView.MakeCurrent ← Threading.Run ←
AndroidGameWindow.OnUpdateFrame`. `VrActivity` is the LAUNCHER activity, so this hit every launch without a runtime.

### Change

`src/Allegiance.ClientCore.Android/VrActivity.cs`:

```csharp
presenter.Unavailable = reason => RunOnUiThread(() => FallBack(reason));

private void FallBack(string reason)
{
    if (_fallbackStarted) return;
    var action = VrFallback.Decide(_presenter?.SessionStarted == true);
    if (action == VrFallbackAction.KeepRunningFlat) { /* log; keep running flat here */ return; }
    _game?.NotifyDestroyed(); _game?.NotifyPaused();   // stop the in-process skirmish first
    StopGameLoop();                                    // MonoGameAndroidGameView.Stop()
    StartActivity(new Intent(this, typeof(MainActivity)));
    Finish();
}

private void StopGameLoop()
{
    if (_loopStopped) return;
    if (_game?.Services.GetService(typeof(View)) is MonoGameAndroidGameView view) view.Stop();
}
```

`OnDestroy` now follows the same order: `NotifyDestroyed` → `NotifyPaused` → `StopGameLoop` → `Dispose` →
`base.OnDestroy` (which disposes again, idempotently). `Stop()` is safe on the UI thread before `Finish()`: the
loop's next iteration sees `Exiting`/a cancelled token and returns without rendering, even if the frame was already
queued when the panel activity took the foreground. `StopGameLoop` is idempotent and a no-op when the presenter
failed before a game existed (loader/ctor failure).

The decision and its ordering are in `src/Allegiance.ClientCore.Vr/VrFallback.cs` (`Decide`, `HandOver`,
`Shutdown`, `Steps`) so the fast tier proves them without an Android SDK:

* `SwitchToPanel` — `[StopGameLoop, StartPanel, FinishActivity]`;
* `KeepRunningFlat` — no steps (post-start session loss keeps today's behaviour: log and keep drawing flat in the
  immersive activity; its session/match teardown is the presenter's, unchanged).

### Tests (fast tier)

`tests/Allegiance.ClientCore.MonoGame.Tests/P1122AndroidFallbackAndAssetCaseTests.cs`, `P1122AndroidFallbackTests`:

1. `An_unavailable_open_xr_before_the_session_started_switches_to_the_panel` — `Decide(false)` + exact step order.
2. `A_session_lost_after_frames_were_shown_keeps_running_flat_in_place` — `Decide(true)`, no steps.
3. `The_game_loop_is_stopped_before_the_panel_starts_and_before_the_game_is_disposed` — `HandOver` has
   `StopGameLoop` first, `StartPanel` after it and `FinishActivity` after that; `Shutdown` stops before
   `DisposeGame`.
4. `The_immersive_activity_acts_in_that_order_and_decides_through_the_model` — source guard on `VrActivity.cs`
   (the activity is an Android type and cannot be instantiated on desktop, the same technique the P1117 guards
   use): `FallBack` calls `StopGameLoop()` before `StartActivity`, `OnDestroy` calls it before `_game?.Dispose()`,
   the decision goes through `VrFallback.Decide(_presenter?.SessionStarted == true)`, and the stop is
   `MonoGameAndroidGameView.Stop()` (not `Game.Exit`).

Result: the four fall-back cases pass in each of 3 runs alone (**12/12** for the whole P1122 test file; see §4).

## 2. Case-blind art names

### Native rule (cited)

Native ran on Windows, whose file system is case-insensitive, so the native sources and the IGC data write art names
in whatever case they like and the loader still found the file:

* `WinTrek/artwork.h:70` names the selected-target bracket `targetedbmp`; the tree ships `Targetedbmp.mdl`.
* `WinTrek/trekigc.cpp:2731-2744` (`LoadRadarIcon`: `LoadSurface(ZString(szName) + "bmp")`) builds radar icon names
  from the IGC `iconName`; the tree carries mixed-case spellings.
* Missile art: `Igc/missileigc.cpp` model type `misslebmp`/`Misslebmp.mdl`; station art `stationbmp` /
  `Stationbmp.mdl` (the same mixed-case pattern the P1121 report documented for the radar family).

Persisting the manifest's on-disk spelling is required (the packers copy the exact file); what was missing was the
lookup's case-blindness, on Linux (`DirectoryAssetSource`) and in the APK (`AndroidAssetSource`, case-sensitive asset
names).

### Change

* `src/Allegiance.ClientCore.Game/Assets/CaseBlindAssetIndex.cs` (new) — one lower-cased index of a source's names.
  Rules: exact spelling wins; otherwise a unique case-only fold resolves; two spellings folding together are
  **ambiguous**: the lookup resolves nothing and the reason is reported
  (`[assets] '<name>' is ambiguous case-insensitively file name: A, B; not guessing (the exact name is absent)`).
  `Build(IEnumerable<string>)` indexes a name set; `BuildTree(listDirectory, openFile)` indexes an APK-shaped tree
  the way `AssetManager.List`/`Open` expose it (a name that opens is a file, one that does not is a directory).
* `DirectoryAssetSource` — builds the index lazily (first case-only lookup) from a recursive walk of the artwork
  root; `Exists`/`OpenRead` consult it only when the exact path is absent, and `Enumerate` resolves a case-only
  directory the same way. Constructor gained an optional `log` sink (default `Console.WriteLine`).
* `AndroidAssetSource` — same index over the packed `Assets/artwork` names, built lazily on the first miss. The walk
  only calls `AssetManager.List` (opening an asset in the APK would decompress it, and the pack is > 1 GB); a listed
  name without an extension is a directory (`IsDirectoryName`), and a case-only hit is opened once to prove it is a
  file, so a directory name can never read as an existing asset. `Exists`, `OpenRead` and `Enumerate` fall back to
  the index; exact hits never pay for the walk. Constructor gained an optional `log` sink.
* `IAssetNameResolver` (new, optional) — implemented by `DirectoryAssetSource`, `AndroidAssetSource`,
  `ManifestAssetSource` and `LayeredAssetSource`: `ResolveName(path)` gives the source's real spelling of what it
  would open, or null. `HangarArt.ResolvePath` asks for it, so a reporting caller still gets `BtnQuitbmp.mdl` for a
  `btnquitbmp` request now that `Exists` answers case-blindly (without it the probe would return the request's
  casing). Sources without the interface behave exactly as before.
* `packaging/generate-manifest.py` — alias keys are compared case-insensitively for artwork suffixes (`.mdl`, `.cvh`,
  `.png`, `.ogg`, `.jpg`, `.mml`, `.json`, `.igc`) so a token `misslebmp` selects `Misslebmp.mdl`. Scoped to artwork
  suffixes on purpose: an all-caps token inside a binary core (e.g. `LICENSE`) must not pull a non-art file into the
  pack. `packaging/README.md` §Manifest coverage documents the rule.

### Consequence outside the lookup itself (recorded for review)

`P800EveryHullRendersTests` used to expect exactly two texture-stem gaps: the utl22 lifepod hulls, whose only import
is `ilpodbmp`, while the tree ships `ILPODbmp.mdl` — a case-sensitive Linux lookup missed it. Native ran on Windows'
case-blind file system and found it, so the case-blind source now resolves the texture and no hull gaps remain (the
two lifepods render their real texture instead of lit-solid). The test was renamed to
`RealCore_every_hull_texture_stem_resolves_under_case_blind_lookup` and its expected set changed from the two
lifepod rows to none. Visible change in the desktop client and the Android panel — flagged here because the
brief keeps renderer behaviour out of scope: this is the required lookup rule applied to an existing asset, not a
renderer change.

### Manifest delta

`python3 packaging/generate-manifest.py --artwork /srv/corpus/Artwork` (the corpus on this lane is a plain directory,
not a git checkout, so `git ls-files` was answered by a temporary shim under `.scratch/` from the tree itself; the
generator code ran unchanged).

| Set | before (`79fcb64f9`) | after | delta |
|---|---|---|---|
| `artwork-manifest.txt` | 3,600 files / 1,162.7 MiB | 3,719 files / 1,170.5 MiB | **+119 files, +7.8 MiB** |
| `artwork-roots.txt` | 2,791 roots | 2,833 roots | **+42 roots** |

Added: 102 `.mdl`, 16 `.png`, 1 `.cvh`; removed: 0. The full list is
`docs/reports/P1122_assets/manifest-added.txt` (119 lines, 4 KB) — every line is a case-only match of a name the
client/generator already references (`Misslebmp.mdl`, `Stationbmp.mdl`, `Targetedbmp.mdl`, the `Btn*`/`cmd*`/`combo*`
HUD art, `teamscreen*`, `loadoutgauge*`, `saturn.mdl`/`saturn.cvh`, the CortUI glass-HUD pngs, …).

As in P1121, three files the lane corpus carries are **not** in the pinned artwork checkout
(`giant-objects.json`, `hdsky/stars/stars_equirect_2048x1024.png`,
`hdsky/stars/stars_android/stars_equirect_1024x512.png`); they are excluded from the regenerated files so the
committed manifest stays the pin's set plus this change, and `--check` cannot pass on this lane (it could not
before either — the pin test skips here).

### Tests (fast tier)

`P1122CaseBlindAssetTests` (8) and one new `PackagingManifestTests` case:

* `DirectoryAssetSource_prefers_the_exact_name` — two spellings on disk; each exact request opens its own file.
* `DirectoryAssetSource_resolves_a_case_only_hit` — `misslebmp.mdl` → `Misslebmp.mdl`,
  `HDSKY/stars_equirect.png` → `hdsky/Stars_Equirect.png`.
* `DirectoryAssetSource_reports_a_miss_and_never_guesses_an_ambiguous_name` — `Ambig.mdl` + `aMBig.mdl`: `Exists`
  false, `OpenRead` throws, the log line names both spellings; a plain miss stays silent.
* `DirectoryAssetSource_names_the_real_spelling_of_a_case_only_match` — `ResolveName("btnquitbmp.mdl")` →
  `BtnQuitbmp.mdl`, exact request kept, miss null.
* `DirectoryAssetSource_resolves_a_case_only_directory_for_enumeration` — `Enumerate("subdir")`/`("SUBDIR")`.
* `The_android_asset_managers_name_walk_indexes_files_and_directories` — the exact code `AndroidAssetSource`
  delegates to (`CaseBlindAssetIndex.BuildTree`) over an in-memory APK tree: exact, case-only file, case-only
  directory, miss. (`AndroidAssetSource` itself needs a Java `AssetManager` and cannot be constructed in a desktop
  test; its bindings are in the APK build, §3.)
* `The_asset_managers_name_walk_reports_an_ambiguous_fold` — two packed spellings folding together over the same
  walk: nothing resolves and both spellings are reported.
* `The_packed_name_set_resolves_the_three_case_only_art_names` — builds the index from
  `packaging/artwork-manifest.txt` (exactly what the APK packs, P1119) and resolves `misslebmp.mdl` →
  `Misslebmp.mdl`, `stationbmp.mdl` → `Stationbmp.mdl`, `targetedbmp.mdl` → `Targetedbmp.mdl`; asserts no two
  packed names fold together.
* `PackagingManifestTests.The_manifest_lists_the_packed_spelling_of_the_case_blind_art_names` — pins the three
  names in the manifest and the no-fold-collision property.

Result: **12/12 total in each of 3 runs alone** for the P1122 classes, and the packaging case 4 pass + 1 skip
(Pin) ×3 (see §4).

## 3. Build proof

`bash scripts/build-android-head.sh Debug` (artwork root `ALLEGIANCE_ARTWORK_PATH`, Maven cache under
`.scratch/maven`): **0 warnings / 0 errors**, signed APK **529,543,495 B (505.0 MiB)**,
`src/Allegiance.ClientCore.Android/bin/Debug/net10.0-android/org.allegiance.client-Signed.apk`, staged artwork
**3,719 files, 1,227,349,658 B** — exactly the regenerated manifest. The APK's `assets/artwork/` carries **3,719**
entries, including `Misslebmp.mdl`, `Stationbmp.mdl`, `Targetedbmp.mdl` (the case-blind art), `teamscreenbmp.mdl`
and `saturn.cvh`/`saturn.mdl` (new case-only additions).

The APK was **not run** — Claude runs it on the emulator and the Quest (out of scope here). What the device run
should show: on a device/emulator without an OpenXR runtime the process stays alive, the log reads
`[android] OpenXR unavailable (<reason>); running the 2-D panel app`, and the panel activity appears with no
`FATAL EXCEPTION`; the artwork lines for `misslebmp.mdl`/`stationbmp.mdl`/`targetedbmp.mdl` disappear (resolved
case-only) and the `[assets] … ambiguous …` line never appears (no two packed names fold together — pinned in §2).


## 4. No regression and gate

### Assertions changed (complete list)

1. `tests/Allegiance.ClientCore.MonoGame.Tests/P1117QuestOpenXrAndroidTests.cs`,
   `A_session_that_never_started_falls_back_to_the_panel_activity`: the old
   `Assert.Contains("if (presenter.SessionStarted)", activity)` pinned the inline branch that P1122 moved into
   `VrFallback`; it now pins `VrFallback.Decide(_presenter?.SessionStarted == true)`. The rest of the assertion
   (Unavailable wiring, `StartActivity`, `Finish`, the log line) is unchanged.
2. `tests/Allegiance.ClientCore.MonoGame.Tests/P800EveryHullRendersTests.cs`, the texture-gap test:
   renamed `RealCore_the_only_texture_gaps_are_the_two_lifepod_hulls_native_also_cannot_texture` →
   `RealCore_every_hull_texture_stem_resolves_under_case_blind_lookup`, expected set `[444 Lifepod, 844 Lifepod]` →
   empty (reason in §2 "Consequence"). The other P800 case (hull population) is untouched.
3. No other assertion changed. `P945HangarArtTests` passes unchanged because `HangarArt.ResolvePath` keeps returning
   the real spelling through `IAssetNameResolver`; `AssetSourceTests`, `AndroidArtworkPackTests`,
   `PackagingManifestTests` (P1121 cases), `P1116*`, `P1121*` and `QuestPanelPackaging*` are untouched.

### Gate

| Check | Result |
|---|---|
| `~/.dotnet/dotnet build AllegianceCore.slnx` (Debug) | **0 warnings, 0 errors** (exit 0) |
| `~/.dotnet/dotnet build AllegianceCore.slnx -c Release` | **0 warnings, 0 errors** (exit 0) |
| `tools/build-tools.sh` | **all 162 tool projects built**, exit 0 |
| Android head Debug (`scripts/build-android-head.sh Debug`) | **0 warnings, 0 errors**, signed APK 529,543,495 B, 3,719 artwork entries |
| `P1122*` ×3 alone | **12/12, 12/12, 12/12** (~40 ms) |
| `P1117*` ×3 alone | **16/16 ×3** (~45 ms) |
| `P1121*` ×3 alone | **3/3 ×3** (~19 ms) |
| `QuestPanelPackagingTests` ×3 alone | **7/7 ×3** (~20 ms) |
| `AssetSourceTests` + `LayeredAssetSourceTests` ×3 alone | **8/8 ×3** (~65 ms) |
| `PackagingManifestTests` ×3 alone | **4 pass + 1 skip ×3** (~38 ms; the corpus-pin test skips: the lane corpus is not a git checkout) |
| `AndroidArtworkPackTests` ×3 alone | **2/2 ×3** (~63 ms) |
| `P1116*` ×3 alone | **18/18 ×3** (21–22 s) |
| `P800EveryHullRendersTests` + `P945HangarArtTests` ×3 alone | **5/5 and 16/16 ×3** (the two tests this change made resolve differently) |
| `tools/run-tests.sh --tier fast` | one run of the final tree: **16,936 cases in 640.5 s**, 16,930 passed / 3 failed / 7 not executed, calibration limit 13.596 s |
| Client `--asset-census` with the new manifest | **OK** — 447 hulls, 143 stations, 3,722 artwork files, no unlisted asset |
| `tools/check-glossary-links.py` | **OK**, 1,275 distinct paths |
| `packaging/test_packaging.py` | **OK**, 20 tests |

All builds use the lane flags (`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`);
`XDG_CONFIG_HOME`, the NuGet HTTP cache and the Android Maven cache lived under `.scratch/`, `TMPDIR` outside the
worktree (a TMPDIR inside it makes `ExternalPaths` read the repo's `local.env` and breaks
`PlayerBundlePathsTests`). The NuGet global-packages folder stayed the warm default cache.

### Fast tier — the three failures and isolation (3× alone, match `docs/TEST_FLAKES.md`)

| Test | Sweep observation | Isolated 3× | Ledger |
|---|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920 default, Classic **and** Modern) | RGBA digests differ from the goldens | **fail 3/3** (19 passed / 2 failed each run, same digests) | `docs/TEST_FLAKES.md:23` and `:94` — this host's software-GL rasterisation, same signature as P1096/P1098/P1115 |
| `LiveCombatWireTests.Real_Bot_class_observes_its_own_kill_over_the_wire` | Kill credit not observed, 31.4 s inside the loaded sweep | **pass 3/3** (0.40 / 0.43 / 0.43 s) | `docs/TEST_FLAKES.md:825` — the same test and symptom, already ledgered (kill credit under load) |

Five assertion-passing cases exceeded the calibrated 13.596 s limit (SC2 22.4, P814b 17.5, P796 17.9,
LiveCombatWire 31.4, P999 23.2 s), the ledgered load-sensitive set. **No new ledger row was needed** and
`docs/TEST_FLAKES.md` was not changed.

## Notes

* **What changed** (working tree, uncommitted):
  * `src/Allegiance.ClientCore.Vr/VrFallback.cs` (new) — `Decide`, `HandOver`, `Shutdown`, `Steps`.
  * `src/Allegiance.ClientCore.Android/VrActivity.cs` — `FallBack` decides through the model, stops the skirmish
    and the frame loop (`StopGameLoop` → `MonoGameAndroidGameView.Stop`) before starting `MainActivity`/`Finish`;
    `OnDestroy` stops before disposing.
  * `src/Allegiance.ClientCore.Game/Assets/CaseBlindAssetIndex.cs` (new),
    `IAssetNameResolver.cs` (new); `DirectoryAssetSource.cs`, `AndroidAssetSource.cs`, `ManifestAssetSource.cs`,
    `LayeredAssetSource.cs`, `Rendering/HangarArt.cs`.
  * `packaging/generate-manifest.py` (case-insensitive artwork token aliases), `packaging/artwork-manifest.txt`,
    `packaging/artwork-roots.txt` (regenerated, +119 / +42), `packaging/README.md`.
  * Tests: `tests/Allegiance.ClientCore.MonoGame.Tests/P1122AndroidFallbackAndAssetCaseTests.cs` (new, 12),
    `…/P1117QuestOpenXrAndroidTests.cs` (one assertion), `…/P800EveryHullRendersTests.cs` (one test renamed and its
    expectation narrowed), `tests/Allegiance.Core.Tests/PackagingManifestTests.cs` (one new case).
  * `GLOSSARY.md` (P1122 entry), this report and `docs/reports/P1122_assets/manifest-added.txt` (119 names, 4 KB).
* **Not verified here** (no device, no emulator image — Claude runs the APK): that the process now survives the
  fall-back on a real device and that the panel shows. The reasoning is MonoGame 3.8.5.1's own state machine
  (§1) and the tests pin the decision and order; the device run is the proof.
* **Manifest regeneration on this lane** used a temporary `git` shim under `.scratch/` (the corpus is a plain
  directory); `--check` therefore cannot pass here (unchanged from P1121), and the diff against HEAD (+119 / −0) is
  the review artefact.
* **Evidence:** the raw build/tier logs and the fast-tier `summary.json` + failing-project logs live in
  `~/allegiance-evidence/P1122/` (outside the repo); the added-name list ships in
  `docs/reports/P1122_assets/manifest-added.txt`. `.scratch/` (NuGet/XDG/Maven caches, the artwork `git` shim) and
  `TestResults/` were deleted at the end.
