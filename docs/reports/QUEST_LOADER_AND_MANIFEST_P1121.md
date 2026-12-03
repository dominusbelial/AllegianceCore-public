# P1121 — Quest: initialise the Android OpenXR loader through `xrGetInstanceProcAddr`, and close the artwork-manifest gap

Date: 2026-12-02. Repo: worktree `wt-p1121` (branch `hermes/p1121`), base master `a17304aca` (P1119 + the
RenderModelAudit guard). Changes left **uncommitted** in the working tree; nothing pushed, nothing stashed.
Corpus on this lane: artwork `/srv/corpus/Artwork`, native source `/srv/corpus/Allegiance` (`local.env`).
No native Allegiance rule is ported here (VR loader + packaging), so no `docs/parity/*.csv` row.

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 0 | Report created first, kept current | done | this file, written before the first code edit, updated per item | 18:31 |
| 1 | Loader init (A): fetch `xrInitializeLoaderKHR` with `xrGetInstanceProcAddr(XR_NULL_HANDLE, …)`, same `XrLoaderInitInfoAndroidKHR` chain, failure path kept, fast-tier test with a fake native context | done | §1: `AndroidLoaderInit.Initialize(XR, …)`; `P1121AndroidLoaderInitTests` 19/19 ×3 with the P1117 suite; spec §xrGetInstanceProcAddr + §12.14 `XR_KHR_loader_init` quoted below | 18:31–18:55 |
| 2 | Emulator proof for A: Debug APK builds; `nm -D`/`readelf` shows the loader lacks the export; APK not run | done | §2: Debug APK 527,899,751 B, 0 warnings/0 errors; both ABIs' `libopenxr_loader.so` export **56** symbols, `xrCreateInstance`/`xrGetInstanceProcAddr` present, **`xrInitializeLoaderKHR` absent** | 18:50–19:05 |
| 3 | Manifest gap (B): cause, generator fix, regeneration, before/after counts + MiB, fast-tier pin test | done | §3: alias rule for `<stem>bmp.mdl` + the `src/Allegiance.Core` scan scope; manifest **3,307 → 3,600** entries, **1,138.2 → 1,162.7 MiB** (+293 files, +24.5 MiB); all **114** core-named radar icons now listed (96 were absent); 3 new fast-tier tests; `--asset-census` OK (3,603 files) | 18:40–19:20 |
| 4 | No regression: `PackagingManifestTests`, `AndroidArtworkPackTests`, `P1116*`, `P1117*`, `QuestPanelPackaging*` green; list changed assertions | done | §4: 19/19 VR, 3+1 packaging, 2/2 pack, 7/7 panel and 18/18 P1116 cases ×3 alone; solution Debug/Release 0/0, 162 tools, one fast tier (16,906 cases, 5 failures all isolated and ledgered) | 19:05–19:25 |

Started 18:31 (-05); last gate run finished 19:25. Hands-on ≈ 55 m, the report was the first file
written and was kept current per item.

## 1. Loader init

### Why the old call could never work

`libopenxr_loader.so` (Khronos 1.1.65, the AAR the APK packs) is a **loader**: it exports the core OpenXR
entry points — `xrCreateInstance`, `xrGetInstanceProcAddr`, `xrEnumerateInstanceExtensionProperties`,
`xrEnumerateApiLayerProperties` and the rest of the core API, **56 exports in all** — and no extension command
(`nm -D`, §2). `xrInitializeLoaderKHR` is an extension command
of `XR_KHR_loader_init` (extension 89, revision 2, ratified). The old code asked the loader's native context for
that symbol directly — `new KhrLoaderInit(loader).InitializeLoader(…)` — which is a plain
`GetProcAddress("xrInitializeLoaderKHR")`, so it returned 0 and Silk raised
`SymbolLoadingException: Native symbol not found (Symbol: xrInitializeLoaderKHR)`. That is the emulator log in the
brief. On a Quest the same call fails the same way, so the immersive activity always fell back to flat.

### The rule (cited)

* OpenXR 1.1 spec, `xrGetInstanceProcAddr` (`https://registry.khronos.org/OpenXR/specs/1.1/man/html/xrGetInstanceProcAddr.html`):
  "`instance` is the instance that the function pointer will be compatible with, or `NULL` for functions not
  dependent on any instance … The returned function pointer is of type `PFN_xrVoidFunction`, and must be cast by
  the application to the type of the function being queried."
* OpenXR 1.1 spec §12.14 `XR_KHR_loader_init` (`xrspec.html#XR_KHR_loader_init`, PDF 1.0.34 p. 315): the command
  exists to give the loader platform parameters **before** anything else runs; `xrInitializeLoaderKHR` has no
  instance, so it can only be obtained from the loader's dispatch table with `XR_NULL_HANDLE`.
* Khronos' own loader implements exactly that: `OpenXR-SDK-Source/src/loader/loader_core.cpp`,
  `LoaderXrGetInstanceProcAddr` returns `LoaderXrInitializeLoaderKHR` when `name == "xrInitializeLoaderKHR"`
  even though `instance == XR_NULL_HANDLE` (the null-instance branch runs before the handle check).
* Khronos' `hello_xr` sample (`OpenXR-SDK-Source/src/tests/hello_xr/main.cpp`) does the same on Android:
  `xrGetInstanceProcAddr(XR_NULL_HANDLE, "xrInitializeLoaderKHR", (PFN_xrVoidFunction*)(&initializeLoader))`,
  then `initializeLoader((const XrLoaderInitInfoBaseHeaderKHR*)&loaderInitInfoAndroid)`.
* Meta Horizon OS, *Creating Instances and Sessions*: "Apps must first get a function pointer for
  `xrInitializeLoaderKHR` through `xrGetInstanceProcAddress` with a null instance pointer, and then call
  `xrInitializeLoaderKHR` with the `XrLoaderInitInfoAndroidKHR` struct defined in `XR_KHR_loader_init_android`."

### Change

`src/Allegiance.ClientCore.Vr/AndroidLoaderInit.cs`:

```csharp
PfnVoidFunction entry = default;
Result lookup = xr.GetInstanceProcAddr(default(Instance), InitializeLoaderName, &entry);   // XR_NULL_HANDLE
if (lookup < 0) throw new VrUnavailableException(…);
if (entry.Handle == null) throw new VrUnavailableException(…);                            // loader without the command
var initializeLoader = (delegate* unmanaged<LoaderInitInfoBaseHeaderKHR*, Result>)entry.Handle;
Result result = initializeLoader((LoaderInitInfoBaseHeaderKHR*)&info);                     // same Android chain
if (result < 0) throw new VrUnavailableException($"xrInitializeLoaderKHR failed: {result}");
```

* Signature `Initialize(XR xr, OpenXrAndroidApp app, Action<string> log)` — the presenter already owns the `XR`
  wrapper built over the loader's native context, so no second loader handle is created.
* `default(Instance)` is `XR_NULL_HANDLE` (`Instance.Handle == 0`); Silk's `XR.GetInstanceProcAddr(Instance,
  string, PfnVoidFunction*)` marshals the UTF-8 name and returns the `Result`.
* The chain is unchanged: `XrLoaderInitInfoAndroidKHR { Type = LoaderInitInfoAndroidKhr, ApplicationVM,
  ApplicationContext }`, and `XR_KHR_android_create_instance` still chains the same pair for `xrCreateInstance`.
* `Silk.NET.OpenXR.Extensions.KHR.KhrLoaderInit` is **not** used any more (its `INativeContext` lookup is the
  failing path); the type is still referenced in the XML doc to say why.
* Ordering unchanged: `OpenXrPresenter.Initialize` calls `AndroidLoaderInit.Initialize` immediately after
  `LoadApi()` and **before** `GlContextBinding.Capture()`, `InstanceExtensions` and `CreateInstance` — the
  `XR_KHR_loader_init` rule that it precedes every other OpenXR call.
* Failure path unchanged: a missing command, a failing dispatch lookup and a negative command result all throw
  `VrUnavailableException`, which the presenter turns into `Fail` → `Unavailable` → `VrActivity` starts
  `MainActivity` (P1117 §5).

### Proof (fast tier, fake native loader)

`tests/Allegiance.ClientCore.MonoGame.Tests/P1121AndroidLoaderInitTests.cs` (3 tests, no device, no SDK).
`LamdaNativeContext` answers exactly one symbol, `xrGetInstanceProcAddr`; everything else returns 0, exactly like
a loader that does not export the command. The fake dispatch records every call.

1. `The_loader_init_command_is_fetched_through_get_instance_proc_addr_with_a_null_instance` —
   * the loader handle was asked for **only** `xrGetInstanceProcAddr` (asserted as the exact list), and never for
     `xrInitializeLoaderKHR` → the old direct lookup is gone;
   * the dispatch call carried instance handle **0** and name **`xrInitializeLoaderKHR`**;
   * the returned pointer was called once, with `StructureType.LoaderInitInfoAndroidKhr` and the same JavaVM /
     Activity pointers the Android head captured;
   * the log line names `XR_KHR_loader_init_android`.
2. `A_loader_without_the_command_falls_back_instead_of_crashing` — dispatch succeeds but returns a null pointer:
   `VrUnavailableException` naming the command, command never called.
3. `A_failing_dispatch_lookup_or_command_result_is_a_vr_unavailable_error` — `XR_ERROR_EXTENSION_NOT_PRESENT` from
   the dispatch and `XR_ERROR_RUNTIME_UNAVAILABLE` from the command both surface as `VrUnavailableException`
   (the flat fallback's input), with the command called exactly once in the second case.

Result: the two test classes together **19/19 in each of 3 runs alone** (see §Gate). `AllowUnsafeBlocks`
was added to that test project (unmanaged function-pointer fakes); no production project gained unsafe code.

## 2. Emulator proof

`bash scripts/build-android-head.sh Debug` (artwork root `ALLEGIANCE_ARTWORK_PATH`, Maven cache under
`.scratch/maven`): **0 warnings / 0 errors**, signed APK **527,899,751 B (503.4 MiB)**,
`src/Allegiance.ClientCore.Android/bin/Debug/net10.0-android/org.allegiance.client-Signed.apk`, with
`assets/artwork/` **3,600** entries (exactly the manifest) — `dn_hiconbmp.mdl` and `Targetedbmp.mdl` present.

The two loader copies were extracted from the APK and inspected (full `nm -D` listings in
`~/allegiance-evidence/P1121/`):

```
lib/arm64-v8a/libopenxr_loader.so   1,661,048 B   ELF 64-bit LSB shared object, ARM aarch64, Android 24
lib/x86_64/libopenxr_loader.so      1,754,520 B   ELF 64-bit LSB shared object, x86-64, Android 24, NDK r23c
nm -D --defined-only  →  56 exported symbols each
  xrCreateInstance                                    present
  xrEnumerateApiLayerProperties                       present
  xrEnumerateInstanceExtensionProperties              present
  xrGetInstanceProcAddr                               present
  xrInitializeLoaderKHR                               NOT EXPORTED
```

`readelf -d` confirms both are the loader shared objects (`NEEDED libdl.so`, `liblog.so`), not the runtime.
This is the premise the new call is built on and the reason the old direct lookup could not work.

The APK was **not run** — Claude runs it on the emulator and the Quest (out of scope here).

## 3. Artwork-manifest gap

### Cause 1 — names built at run time (`iconName + "bmp"`)

Native loads every radar contact's surface as the model type's IGC `iconName` + `"bmp"`:
`WinTrek/trekigc.cpp:2731-2744`, `LoadRadarIcon` → `LoadSurface(ZString(szName) + "bmp", true)`. The port does
the same (`src/Allegiance.ClientCore.Game/Rendering/RadarIconNames.cs`, `SurfaceStem`), and the same pattern
covers hull icons (`hullTypeIGC.cpp:51`), station (`stationIGC.cpp:240-244`), missile/probe/mine
(`missileigc.cpp:50,60`, `probeigc.cpp:114`, `mineigc.cpp:103`) and asteroids (`asteroidigc.cpp:35`).

`packaging/generate-manifest.py` matched tokens against an alias table built from **file names**: a token
`dn_hicon` only resolved `dn_hicon.mdl`, never `dn_hiconbmp.mdl`. The file name appears in no source text, so
the entire family was invisible to the closure — 96 of the 114 `dn_*` icons the client's core names were absent,
and with them the other `*bmp` icon families (hull/station/part/treasure icons and HUD art). The Android head
packs exactly this list, so it logged `hud-16 radar icon 'dn_hiconbmp' missing … procedural fallback` for each.

**Fix** (`generate-manifest.py`, alias table): a file `<stem>bmp.mdl` also answers to `<stem>`, which is exactly
native's loader rule:

```python
if name.endswith('bmp.mdl'):
    aliases.setdefault(name[:-len('bmp.mdl')], set()).add(name)
```

### Cause 2 — a client code tree outside the literal scan

The generator scanned `src/Allegiance.ClientCore.Game`, `src/Allegiance.Core/MapGen` and
`src/Allegiance.SinglePlayer` only. HUD/effects surface literals also live in the shared library — e.g.
`src/Allegiance.Core/Rendering/LensFlareElements.cs` names `f104bmp`, `f106bmp` (native `WinTrek/artwork.h:284-285`)
— and those were absent too. The scan now covers **`src/Allegiance.Core`** (which contains `MapGen`), the shared
library the client renders from. Measured effect: 49 further files (game-creation UI art, the missing lens-flare
rings and their MDL/MML closure), all real references.

### `targetedbmp`

HUD-13's selected-target bracket is **already** in the manifest as `Targetedbmp.mdl` — the corpus spelling;
native's stem is lowercase (`WinTrek/artwork.h:70`) and Windows loaded it case-insensitively. The client tries
both spellings (`src/Allegiance.ClientCore.Game/Rendering/StatusTextures.cs:112-117`,
`TryDecodeMdl(…, "targetedbmp") ?? TryDecodeMdl(…, "Targetedbmp")`), so the emulator's
`status art 'targetedbmp' missing (targetedbmp.mdl) — text fallback` line is the **first probe** of the lowercase
spelling, followed by a successful load of `Targetedbmp.mdl`; it is not a missing file. The manifest cannot carry
a second spelling (the packer would fail on a file the corpus does not have), so the guard pins the corpus
spelling case-insensitively (§Tests).

### Regeneration and numbers

```
python3 packaging/generate-manifest.py --artwork /srv/corpus/Artwork
Artwork: 3603 files, 1,223,058,338 bytes (1166.4 MiB); 2794 roots
```
(the run scans a corpus root that is not a git checkout on this lane; `git ls-files` was served by a temporary
index/object dir under `.scratch/art.git` with `GIT_WORK_TREE=/srv/corpus/Artwork`, so the real generator code
ran unchanged.)

| Manifest set | files | size |
|---|---|---|
| before (HEAD `a17304aca`) | 3,307 | 1,138.2 MiB |
| after | 3,600 | 1,162.7 MiB |
| delta | **+293** | **+24.5 MiB** |

Breakdown of the 293 added: 253 `*bmp.mdl` (100 `dn_*` files — 96 of them core-named radar icons, 4 more
map-core icon names — plus 153 hull/station/part/treasure/HUD bitmaps), 34 `.png` (game-creation UI art), 1
`.igc` (`XXV_simple.igc`, named by runtime code), 2 `.x` (lens definitions). `artwork-roots.txt` grew
2,272 → 2,791 entries (the alias lets tokens select their `*bmp` file directly). Radar: **114** `dn_*` icons
named by `PCore001.igc`, **96 absent before → 0 absent after**.

The full list of names that were absent and are now in the manifest: `docs/reports/P1121_assets/manifest-added.txt`
(293 lines, 5 KB).

**Three files left out on purpose.** The lane corpus has three files the packaging pin's artwork checkout does
not carry — `giant-objects.json`, `hdsky/stars/stars_equirect_2048x1024.png`,
`hdsky/stars_android/stars_equirect_1024x512.png` (sky-pack content; the pin's generated manifest has never
listed them, and the sky pack ships separately). The regenerated files exclude them, so the committed manifest
stays exactly the pin's set plus this change. Consequence recorded honestly: `generate-manifest.py --check`
cannot pass **on this lane** (neither could it before this change — the corpus is a plain directory, not the
pinned checkout, which is why `PackagingManifestTests`' pin test skips here). The git diff against HEAD is
therefore the proof that only the intended entries changed: **+293 / −0**.

### Tests (fast tier)

`tests/Allegiance.Core.Tests/PackagingManifestTests.cs`, three new cases (the existing pin test is unchanged):

1. `The_manifest_lists_the_runtime_built_radar_icons_and_the_targeted_bracket` (no corpus needed) — pins
   `dn_hiconbmp.mdl`, `dn_hicsmbmp.mdl`, `dn_hisctbmp.mdl`, `dn_hifigadvbmp.mdl`, the fixed treasure/tech icons
   (`icontechbmp`, `cashiconbmp`, `iconpubmp`, `flagbmp`, `articonbmp`), the `dn_hifig` family count, and a
   case-insensitive `targetedbmp.mdl`.
2. `Every_radar_icon_the_client_core_names_is_in_the_manifest` (skips without the corpus) — reads `PCore001.igc`,
   extracts its name tokens, and requires every `dn_*bmp.mdl` whose stem the core names (114 today, floor 100) to
   be listed. This is the test that would have caught the 112 missing icons.
3. `Every_native_surface_name_built_by_appending_bmp_resolves_in_the_manifest` (skips without the corpus) — spot
   check of the builders that concatenate in code (`dn_hicon`, `dn_hicsm`, `dn_hisct`, `dn_hifigadv`, `f104`,
   `Targeted`).

### Client census against the new list

`dotnet run --project src/Allegiance.ClientCore.MonoGame -- --asset-census --manifest
packaging/artwork-manifest.txt --roots packaging/artwork-roots.txt` (deterministic, no server/GL/audio):
**`Asset census OK: 447 hulls, 143 stations, 3603 artwork files`**, exit 0, and the manifest guard recorded
**no unlisted asset** — every root, catalogue reference and mode closure (training core + maps) still opens with
the enlarged list, so the 293 additions do not break the client's own asset resolution.

## 4. No regression and gate

### Assertion changed

`tests/Allegiance.ClientCore.MonoGame.Tests/P1117QuestOpenXrAndroidTests.cs`,
`Loader_initialisation_precedes_the_instance_and_chains_the_android_app`: the old
`Assert.Contains("InitializeLoader((LoaderInitInfoBaseHeaderKHR*)&info)", loader)` pinned the failing Silk call.
It now pins the new path —
`GetInstanceProcAddr(default(Instance), InitializeLoaderName, &entry)` and
`initializeLoader((LoaderInitInfoBaseHeaderKHR*)&info)` — plus the same order/chain assertions. Nothing else was
changed: no test named the missing artwork, and `AndroidArtworkPackTests`, `P1116*` and `QuestPanelPackaging*`
are untouched.

### Gate

| Check | Result |
|---|---|
| `~/.dotnet/dotnet build AllegianceCore.slnx` (Debug) | **0 warnings, 0 errors** (exit 0) |
| `~/.dotnet/dotnet build AllegianceCore.slnx -c Release` | **0 warnings, 0 errors** (exit 0) |
| `tools/build-tools.sh` | **all 162 tool projects built**, exit 0 |
| Android head Debug (`scripts/build-android-head.sh Debug`) | **0 warnings, 0 errors**, signed APK 527,899,751 B, 3,600 artwork entries |
| New tests ×3 alone (`P1121AndroidLoaderInitTests` + `P1117QuestOpenXrAndroidTests` = 19) | **19/19, 19/19, 19/19** (47–50 ms) |
| `PackagingManifestTests` ×3 alone (3 pass + 1 skip) | **3/3, 3/3, 3/3** (36–41 ms; the pin test skips: corpus is not a git checkout) |
| `AndroidArtworkPackTests` ×3 alone | **2/2 ×3** (68–72 ms) |
| `QuestPanelPackagingTests` ×3 alone | **7/7 ×3** (19–26 ms) |
| `P1116*` (offline skirmish / packer server stage) ×3 alone | **18/18, 18/18, 18/18** (21–22 s) |
| `tools/run-tests.sh --tier fast` | **one run of the final tree**: 16,906 cases in 586.4 s, **16,894 passed / 5 failed / 7 not executed**; all 5 triaged below (4 already ledgered, 1 newly ledgered) |
| Client `--asset-census` with the new manifest | **OK** — 447 hulls, 143 stations, 3,603 artwork files, no unlisted asset |
| `tools/check-glossary-links.py` | **OK**, 1,267 distinct paths |
| `packaging/test_packaging.py` | **OK** (exit 0) |

All builds use the lane flags (`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`);
`XDG_CONFIG_HOME`, the NuGet HTTP cache and the Android Maven cache lived under `.scratch/` (deleted at the end).
The NuGet *global packages* folder stayed the already-warm default cache — every package was present, so the gate
restored without downloading anything into the home directory.

### Fast tier — the five failures and isolation (rule: 3× alone, match `docs/TEST_FLAKES.md`)

| Test | Sweep observation | Isolated 3× | Ledger |
|---|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920, Classic and Modern) | RGBA digests `C100F69A43C7A4E8…` / `1093B39B5B9BA161…` vs goldens `DEAF3D5912741439…` / `28FB84F3BD41A188…` | **fail 3/3**, same digests, 19 passed / 2 failed each run | `docs/TEST_FLAKES.md:67` — this host's software-GL rasterisation, same signature as P1096/P1098/P1115 |
| `P975ReceiveContainmentTests.MalformedLogonAck_Is_Mandatory_And_DeliberatelyDisconnects` | `Assert.True` at the 5 s `SpinWait` for the receive thread's `SessionLost`, 5 s | **pass 3/3** (20/20/19 ms) | **new row added** under the P1121 section — timeout under load only; not this change |
| `SpectatorFrameLiveTests.Translates_ARealWorldAndARealKillShip` | Victim never died inside the tick budget, 9 s | **pass 3/3** (~1 s) | `docs/TEST_FLAKES.md:144` |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | Extra queued `ASTEROID_MINED` after the capacity receipt, 1 s | **fail / pass / pass** (~1 s) | Ledgered intermittent mining-receipt family (`:28`, `:144` and many rows above) |

Seven assertion-passing cases exceeded the calibrated 11.518 s limit (SC2 19.3, P814b 19.4, P796 13.4, P832b
11.8, P942 11.7, P999 21.6, P750 11.7 s) — the ledgered load-sensitive set, all passed. One new ledger row was
added (`P975ReceiveContainmentTests…`); nothing else in `docs/TEST_FLAKES.md` changed.

## Notes

* **What changed** (working tree, uncommitted):
  * `src/Allegiance.ClientCore.Vr/AndroidLoaderInit.cs` — `xrInitializeLoaderKHR` fetched through
    `xrGetInstanceProcAddr(XR_NULL_HANDLE, …)` and called through the returned pointer; `Initialize(XR, …)`.
  * `src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs` — passes the `XR` wrapper to the loader init (comment
    updated); no behaviour change elsewhere.
  * `packaging/generate-manifest.py` — the `<stem>bmp.mdl` alias rule and the `src/Allegiance.Core` scan scope.
  * `packaging/artwork-manifest.txt`, `packaging/artwork-roots.txt` — regenerated (+293 / −0).
  * `packaging/README.md` §Manifest coverage — the runtime-built `<stem>bmp` rule and the scan scope.
  * `tests/Allegiance.ClientCore.MonoGame.Tests/P1121AndroidLoaderInitTests.cs` (new, 3 tests),
    `…/P1117QuestOpenXrAndroidTests.cs` (one assertion), `…/Allegiance.ClientCore.MonoGame.Tests.csproj`
    (`AllowUnsafeBlocks`), `tests/Allegiance.Core.Tests/PackagingManifestTests.cs` (3 new tests).
  * `GLOSSARY.md` — the Android OpenXR entry names the dispatch-table fetch and the new test file.
  * `docs/TEST_FLAKES.md` — one new row (`P975ReceiveContainmentTests.MalformedLogonAck…`, timeout under load).
  * `docs/reports/QUEST_LOADER_AND_MANIFEST_P1121.md` + `docs/reports/P1121_assets/manifest-added.txt`.
* **Not verified here** (no device, no emulator image — Claude runs the APK): that Meta's runtime serves
  `xrInitializeLoaderKHR` from `xrGetInstanceProcAddr` on Horizon OS, and that the session then starts. The spec,
  Khronos' loader/sample and Meta's own note say it does; the emulator/Quest run is the device proof.
* **Packaging follow-up for Claude:** the release job's `generate-manifest.py --check` runs against the pinned
  artwork checkout, where the three sky files do not exist; if it ever reports them, the corpus copy on a lane
  carried sky-pack content — nothing to do with this change.
* **Evidence:** `~/allegiance-evidence/P1121/` (outside the repo) holds the Android head build log, both
  `nm -D` export lists, the fast-tier `summary.json`, the isolation log and the gate build log; the added-name
  list ships in `docs/reports/P1121_assets/manifest-added.txt`.
