# P1119 — the Android APK packs the current artwork set (the shared bundle manifest), with a drift guard

Date: 2026-12-01. Repo: worktree `wt-p1119` (branch `hermes/p1119`), base master `fa8ec6992` (P1117 +
the lazy `AssetSources` fix). Changes left **uncommitted** in the working tree; nothing pushed, nothing stashed.
Corpus on this lane: artwork `/srv/corpus/Artwork`, native source `/srv/corpus/Allegiance/src` (`local.env`).
No native Allegiance rule is ported here (packaging only), so no `docs/parity/*.csv` row.

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 0 | Report created first, kept current | done | this file, written before the first code edit, updated per item | 13:40 |
| 1 | One artwork list: `pack-android-assets.sh` copies the files in `packaging/artwork-manifest.txt` (skip `#`), fails on a missing file; server + Content stages unchanged; P498 retired as the Android input | done | §1: packer stages **3,307 files, 1,193,492,490 B** from the shared list in 0.5 s; server stage unchanged (631 files, 5,086,648 B, same token); P498 kept as the generated manifest's input recording, no other reader; test `The_android_packer_stages_exactly_the_manifest_and_fails_on_a_missing_file` | 13:41–13:50 |
| 2 | Drift guard: fast-tier test fails when the packer's input is not the shared manifest | done | §2: `tests/Allegiance.Core.Tests/AndroidArtworkPackTests.cs` (2 tests, Tier Fast by default, 64 ms); 3/3 alone ×3; includes `build.mdl` / `thrustgauge2bmp.mdl` / `fuelgauge2bmp.mdl` presence and a run of the packer on a synthetic repo + corpus | 13:46–14:05 |
| 3 | Size: Debug + Release APKs, APK size, `assets/artwork/` entry count, `.mdl`/`.png`/`.ogg` stored vs deflated, compression trade-off, Quest sideload limits (cited) | done | §3: Debug **524,162,072 B**, Release **474,197,609 B**, both **3,307** `assets/artwork/` entries; `.mdl` deflated, `.png`/`.ogg` stored (incompressible); `.mdl`-stored experiment **1,265,761,897 B**; kept compression; Meta VRC.Quest.Packaging.5 APK < 1 GB / OBB < 4 GB | 13:50–14:20 |
| 4 | No regression: P1113/P1116/P1117 packaging tests green; list the assertions adjusted | done | §4: P1116 **18/18 ×3**, Quest/P1117 **23/23 ×3**, PackagingManifest **skip** (corpus is not a git checkout); no test named the 206-file list, so none was adjusted; fast tier 16,900 tests / 3 pre-existing failures (triage in §Gate) | 14:05–14:33 |

Started 13:40 (-05); last gate run finished 14:33. Hands-on ≈ 1 h 20 m, inside the 2-hour cap. Report kept current per item.

---

## 1. One artwork list

### The packer reads the player bundles' list

`scripts/pack-android-assets.sh` used to read `docs/reports/P498_ARTWORK_MANIFEST.json` (206 files, the October
recording). It now reads **`packaging/artwork-manifest.txt`** — the list `packaging/generate-manifest.py` regenerates
and `PackagingManifestTests` guards for the desktop player bundles (3,307 entries + one `#` header, 1,138 MiB):

```
ARTWORK_LIST="$REPO/packaging/artwork-manifest.txt"
ARTWORK_ROOT="${ALLEGIANCE_ARTWORK_PATH:-}"
```

The artwork stage:

- skips `#` and blank lines and preserves POSIX relative paths (assets keep their sub-trees, e.g. `CortUI/classic/*.png`);
- copies from `ALLEGIANCE_ARTWORK_PATH` (`local.env`; the P498 JSON's `artworkRoot` fallback is gone, so no home path is
  read at build time);
- stages into a fresh `Assets/artwork.new`, then replaces `Assets/artwork/`, so a file dropped from the manifest also
  leaves the APK (the old code merged into an existing tree and kept stale files);
- **exits 1 at the artwork stage** if any listed file is missing (prints up to 10 names), and leaves the previous tree in
  place; rejects absolute/`..`/empty path components;
- exits 1 with a clear message when `ALLEGIANCE_ARTWORK_PATH` is unset or not a directory.

The **server stage (P1116)** and the **Content stage** are unchanged apart from the root variable they now share
(`$ARTWORK_ROOT` instead of parsing the JSON); the server set is byte-identical in behaviour: 631 files,
5,086,648 B, token `8512f7524293...` (the same token P1116 recorded). Real run on this lane:

```
artwork: 3307 files, 1193492490 bytes -> .../Assets/artwork (list .../packaging/artwork-manifest.txt, root /srv/corpus/Artwork)
content: 709 files, 67055233 bytes -> .../Assets/Content
server artwork: 631 files, 5086648 bytes -> .../Assets/server (version 8512f7524293...)
```

### P498: kept as a historical recording, no other reader

`docs/reports/P498_ARTWORK_MANIFEST.json` is **kept**. It is no longer an Android input, but
`packaging/generate-manifest.py:25-29` still reads it as the recorded P498 session that the shareable manifest is unioned
with (documented in `packaging/README.md` §Manifest coverage); deleting it would change the generated manifest. A search
for `P498_ARTWORK_MANIFEST` finds only that generator, the historical reports (`P499`, `P498`, `P1113`, the P738 asset
inventory) and this report — nothing in `src/`, `tests/`, `scripts/` or `tools/` reads it.

### Documentation touched

- `scripts/build-android-head.sh` — the echo now says the artwork comes from the shared manifest.
- `src/Allegiance.ClientCore.Android/AndroidAssetSource.cs` — doc comment names `packaging/artwork-manifest.txt` (P1119)
  instead of the P498 manifest.
- `packaging/README.md` §Manifest coverage — states the Android head packs the same manifest and names the guard test.
- `GLOSSARY.md` — the P1116 offline-skirmish entry names the shared list and the guard test
  (`tools/check-glossary-links.py`: 1,265 paths OK).
- `.gitignore` — the Assets comment names the shared manifest and the two new `.new` staging trees are ignored.

## 2. Drift guard

`tests/Allegiance.Core.Tests/AndroidArtworkPackTests.cs` (no `Tier` trait → **Fast**, 64 ms, no corpus needed):

1. `The_android_packer_reads_the_shared_artwork_manifest_and_no_other_list` — reads the script **with comments
   stripped** (only executable lines are inputs) and asserts:
   - it names `$REPO/packaging/artwork-manifest.txt`;
   - it does not name `P498` or `docs/reports`;
   - the only `.txt`/`.json` literals in the script are that manifest, `connect.json` (printed, ships committed) and the
     two server catalogues `maps.txt`/`ranks.txt` — a second artwork list fails here;
   - the shared manifest itself is non-trivial (> 3,000 entries) and names `build.mdl` (the P1117 emulator crash) and
     `thrustgauge2bmp.mdl`/`fuelgauge2bmp.mdl` (the missing HUD gauges);
   - the script filters `#` lines, reads `ALLEGIANCE_ARTWORK_PATH` and aborts on a missing file.
2. `The_android_packer_stages_exactly_the_manifest_and_fails_on_a_missing_file` — copies the real script into a
   temporary repo, builds a synthetic artwork root + compiled-Content dir, runs it with `bash`:
   - `Assets/artwork/` ends up with **exactly** the two listed files (a nested path included), and a pre-existing
     `stale.mdl` is gone;
   - the server stage still writes `PCore001.igc` and a 64-hex `SERVER_ASSETS.version`;
   - deleting one listed file makes the run exit non-zero with `MISSING`, and the previous complete tree survives.

Both tests pass 3× alone: `Passed 2, Failed 0, Skipped 0` ×3 (63, 63, 64 ms). The first test is the drift guard: change
the packer back to any other artwork list and it fails at merge time.

## 3. Size

### Measurements (Release = arm64 only, Debug = arm64 + x64)

| Build | APK bytes | APK MiB | zip entries | `assets/artwork/` entries | artwork raw → packed |
|---|---|---|---|---|---|
| Debug | 524,162,072 | 499.9 | 5,119 | **3,307** | 1,193,492,490 → 399,128,452 |
| Release | 474,197,609 | 452.2 | 4,751 | **3,307** | 1,193,492,490 → 399,128,452 |

Release payload: `assets/` 1,265,634,505 raw → 459,851,471 packed; `lib/` 25,742,568 → 13,269,411. The whole
`Assets/artwork/` tree on disk is 1.2 GiB (3,307 files) and the server set is 6.1 MiB.

### Stored vs deflated (`unzip -v` + zip central directory)

| ext | entries | raw bytes | packed bytes | method |
|---|---|---|---|---|
| `.mdl` | 1,313 | 1,051,573,022 | 260,271,694 | **Deflated** 1,212, Stored 101 |
| `.png` | 260 | 103,665,613 | 103,665,613 | **Stored** 260 |
| `.ogg` | 1,144 | 34,328,568 | 34,328,568 | **Stored** 1,144 |
| `.mml` | 186 | 354,078 | 152,980 | Deflated 182, Stored 4 |
| `.cvh` | 393 | 2,193,890 | 549,417 | Deflated 393 |
| `.igc` | 8 | 1,368,240 | 158,128 | Deflated 8 |

`unzip -v` samples (Release, full listing in `.scratch/apk-release-verbose.txt`):

```
   10960  Defl:N     4084  63%  ...  assets/artwork/build.mdl
     628  Defl:N      242  62%  ...  assets/artwork/Alephbmp.mdl
    11066  Stored    11066   0%  ...  assets/artwork/EF1005.ogg
      211  Stored      211   0%  ...  assets/artwork/CortUI/classic/armingbar.png
```

Nothing sets a no-compress list: `AndroidStoreUncompressedFileExtensions` is empty by default in the .NET Android SDK
(`Microsoft.Android.Sdk.Linux/36.1.118/tools/Xamarin.Android.Common.targets` only adds `.so`/`.dex`/`.blob` for embedded
DSOs/dex/assembly stores). The build deck deflates every asset and the zip writer stores an entry only when deflate does
not shrink it — the 101 stored `.mdl` are 18-byte placeholder files (`custom1hullinfobmp.mdl` etc.) that zlib level 6
turns into 26 bytes; `.png`/`.ogg` are already compressed formats, so they come out `Stored` at 100%.

### Compression experiment and choice

The alternative the brief names — forcing `.mdl` to be stored — was built with the SDK property on the same sources:

```
dotnet build src/Allegiance.ClientCore.Android/Allegiance.ClientCore.Android.csproj -c Release \
  -p:AndroidStoreUncompressedFileExtensions=".mdl"
```

| Release config | APK bytes | `.mdl` method |
|---|---|---|
| default (deflate attempted) | **474,197,609** (452.2 MiB) | Deflated 1,212 / Stored 101 |
| `.mdl` stored uncompressed | 1,265,761,897 (1,207.1 MiB) | **Stored 1,313** |

**Decision: keep the default (deflated `.mdl`).** Storing `.mdl` costs **+791.6 MB (2.67× the APK)** for the same
files. Deflate is also safe for load time here: the artwork reads go through `AssetManager.Open`, and the loaders read a
whole asset into memory rather than random-accessing the packed bytes (`MdlFile.Parse(byte[])` —
`src/Allegiance.Core/Data/MdlFile.cs:135-138`), so a deflated asset costs one sequential inflate per open; Android's
"compressed assets have no file descriptor / random access" constraint is never exercised by this asset source (it opens
a `Stream`, `AndroidAssetSource.OpenRead`). The 101 stored `.mdl` show the writer already avoids deflating incompressible
files, so there is no size to win back. The P1117 emulator run used a 206-file APK built the same way (deflated `.mdl`)
and got past startup — it failed only on files that were *missing* from the old list — so deflated `.mdl` streams decode
in this asset path; this change is not a new runtime behaviour.

### Quest limits for an APK of this size (cited)

- **VRC.Quest.Packaging.5** (Meta, last updated 2024-07-31): "APK files must be less than 1 GB in size, but can be
  accompanied by multiple expansion files up to 4 GB each." — required for **both immersive and panel (2D) apps**
  (`https://developers.meta.com/vr/resources/vrc-quest-packaging-5/`).
- **Uploading your Meta Quest apps** (Meta, last updated 2025-10-01): "The APK may be up to 1 GB in size. The expansion
  file (if one is being used) may be up to 4 GB in size." (`https://developers.meta.com/horizon/resources/publish-upload-overview/`).

This APK is **sideloaded** (`adb install` / Meta Quest Developer Hub, no Store upload), so the 1 GB Store validator does
not gate it — but it is the number that matters the moment the app goes to the Store, and it is what decides the packing
choice: Release at 452 MiB sits **548 MiB under** the 1 GB APK limit with the whole artwork set inside it; the
`.mdl`-stored variant at 1,207 MiB would fail VRC.Quest.Packaging.5 outright (and would need an OBB/asset pack, explicitly
out of scope here). On device the footprint tracks the APK: assets are read in place from the package, `lib/` is extracted
at install (`android:extractNativeLibs=true`, 25.7 MB raw / 13.3 MB packed in the arm64 Release) and the 6.1 MB server
set is unpacked to app storage on first launch, so a sideload moves 500 MiB (Debug) / 452 MiB (Release) over USB and keeps
about that on storage, versus ~1.21 GiB for the stored variant.

## 4. No regression

| Test set | Result (alone, 3 runs) |
|---|---|
| `AndroidArtworkPackTests` (new, item 2) | 2/2 ×3 |
| `PackagingManifestTests` | skip ×3 (see below) |
| `P1116*` (offline skirmish / packer server stage) | **18/18 ×3** (21 s each) |
| `QuestPanelPackagingTests` + `P1117*` | **23/23 ×3** (40 ms each) |

`PackagingManifestTests.Artwork_manifest_matches_the_code_and_the_pinned_corpus` **skips** on this lane: `/srv/corpus/Artwork`
is a plain directory, not a git checkout, so the pin check (`packaging/sources.json` commit `4a60aa63…`) cannot run. That
is the same skip the base commit produces, not a regression; the `--check` regeneration itself is exercised by CI/other
lanes with a pinned corpus.

No test named the old 206-file list: a search for `206`/`P498` in `tests/` finds only the explanatory comment in the new
guard test, so **no assertion was adjusted**. The only assertions that touch the packer are P1116's, and they still hold
(script names `ServerAssetSet.RequiredFiles`, `.cvh`, `SERVER_ASSETS.version`, `server`).

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` (Debug) | **0 warnings / 0 errors**, 1 m 10 s |
| `dotnet build AllegianceCore.slnx -c Release` | **0 / 0**, 36 s |
| `tools/build-tools.sh` | **0 / 0**, all 162 tool projects |
| Android head Debug (`scripts/build-android-head.sh Debug`) | **0 / 0**, 2 m 34 s, signed APK 500 MiB |
| Android head Release (`scripts/build-android-head.sh Release`) | **0 / 0**, 2 m 49 s, signed APK 452 MiB |
| `tools/check-glossary-links.py` | OK (1,265 paths) |
| `packaging/test_packaging.py` | OK |
| New/affected tests 3× alone | see §4 |
| `tools/run-tests.sh --tier fast` | 16,900 tests, 602 s — **3 failures, all pre-existing** (triage below) |

Builds used `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`, NuGet cache and `XDG_CONFIG_HOME`
under `.scratch/`, the Android Maven cache under `.scratch/maven/`. APKs and staged artwork are gitignored build outputs
(`src/Allegiance.ClientCore.Android/bin/`, `Assets/artwork|Content|server/`); nothing is committed.

### Fast-tier triage (nothing here is this change)

Run 2 (the runner as `tools/run-tests.sh` is normally invoked) reported **16,900 tests in 602.2 s, 3 failed**:

| Case | Signature | 3× alone | Verdict |
|---|---|---|---|
| `WarpTransitServerTests.ShipInsideWarp_GetsTransited_AndPeerSeesSectorChange` | peer collection held only old-sector `SHIP_STATUS` | **pass 3/3** (323/328/341 ms) | ledgered warp-receipt load flake (five rows in `docs/TEST_FLAKES.md`) |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(1920, Classic, default)` and `(1920, Modern, default)` | RGBA goldens `C100F69A43C7A4E8` / `1093B39B5B9BA161` vs `DEAF3D5912741439` / `28FB84F3BD41A188` | **fail 3/3** (19/21 rows pass) | the exact signature already ledgered in `docs/TEST_FLAKES.md:67` as *"this host's software GL rasterisation, not a layout error and not this change"* |

Five cases exceeded the calibrated 10 s limit (`P814GunnerTests`, `P796VariedLoadoutTests`, `SC2NaniteSupportTests`,
`P750NativeAsteroidTypesTests`, `P999CivStrategyTests`, 17–21 s vs 10 s) — the ledgered load-sensitive set on this
shared host; all five **passed**. No new flakes, so `docs/TEST_FLAKES.md` was not changed.

Run 1 was made with `TMPDIR` inside the worktree (`.scratch/tmp`, the lane scratch rule) and additionally showed
`PlayerBundlePathsTests` 5/9 failing: `ExternalPaths.Resolve` walks up from the test's temp directory and finds
`AllegianceCore.slnx` + the lane's `local.env`, so `/srv/corpus/Artwork` leaks into a path-resolution test. That class
passes **9/9 ×3** with `TMPDIR=/tmp` (the runner's default) and does not touch this change; it is a lane-setup artefact,
not a flake. Run 1 also had the four ledgered NPC/bot/mining load flakes (`NpcWingmanDefendLive`, `NpcPilotTypeGate`,
`BotFlightTests`, `AsteroidMinedLive`) — all **pass 3/3 alone** — and `Hud12bReviewFixTests.Hostile_damage…` (7,432 B
over 10,000 calls, **pass 3/3 alone**, the ledgered allocation-under-load family).

