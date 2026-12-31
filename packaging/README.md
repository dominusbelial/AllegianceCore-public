# Player bundle maintenance

Use Python 3.11+, git and .NET SDK 10.0.405. On Linux install FreeType for MGCB
(the fonts themselves are bundled in the repo, so no system font package is
needed — see `src/Allegiance.ClientCore.MonoGame/Content/Fonts/`). DesktopGL
Content is
platform-independent, so CI cross-publishes all three RIDs on Ubuntu and executes
the Windows apphost on Windows and the arm64 app on macos-latest. No MonoGame
graphics/audio objects are constructed by the self-check. P727 adds a 60-second
Small skirmish smoke with a real auto-pilot client, embedded loopback server,
and owned bot supervisor/workers. It verifies the match stays running, all nine
bot pilots remain live, and the pilot moves. The server and research plans ship
with the player; `bot-driver/` holds the self-contained bot runtime.
`Allegiance --skirmish-smoke 60 [Small|Medium|Large|Epic]` is also a headless
local benchmark; its JSON reports wall/sim time, combat, and pilot travel.

```
python3 packaging/fetch-appimage-tools.py /tmp/allegiance-appimage-tools
python3 packaging/package.py --rid linux-x64 --format all --version 1.2.3 \
  --appimagetool /tmp/allegiance-appimage-tools/appimagetool \
  --appimage-runtime /tmp/allegiance-appimage-tools/runtime-x86_64
python3 packaging/package.py --rid win-x64 --format portable --version 1.2.3
python3 packaging/package.py --rid osx-arm64
python3 packaging/smoke.py dist/Allegiance-linux-x64.tar.xz
# On Windows with Inno Setup on PATH:
python packaging/package.py --rid win-x64 --format installer --version 1.2.3 \
  --from-portable dist/Allegiance-win-x64.zip
python packaging/smoke.py dist/Allegiance-win-x64.zip
# On an Apple silicon Mac:
python3 packaging/smoke.py dist/Allegiance-osx-arm64.zip
```

The packer fetches exact `sources.json` commits, verifies them and copies only
tracked files. For offline builds use `--artwork-path /path/to/Artwork
--planets-path /path/to/planets --nuget-source /path/to/.nuget/packages`.
The half-size planets (`tools/planet-pack/half_size.py`) come from `--planets-path`, or from the
release archive that a `planets` entry (`url`, `sha256`) in `sources.json` pins. Without either the
bundle has no planets, the packer says so, and players see the maps' own planet pictures.
Overrides must have the pinned HEAD and no tracked modifications; untracked
files are ignored. No copy silently skips a missing file. Generated archives,
checksums and byte-count metadata live in ignored `dist/`. Archives at or above
2 GiB fail the build rather than producing an unpublishable release asset.
The old sky pack (telescope pictures, galaxies) is not in the bundles since 1.0.0:
every sector has a computed sky. The `bundle-files.sha256` inventory covers artwork, planets and MGCB
Content; `sources.json` records the external provenance. Packaging also checks
that every fixed `Sounds/...` reference in the live SoundManager has a compiled
XNB, so a missing cue cannot silently disable the rest of audio initialization.
The optional music beds are excluded from this required-content gate.

## Installer formats and release smoke

`--format portable|installer|all` defaults to `portable` for existing callers.
Linux installer means `Allegiance-linux-x64.AppImage`; Windows installer means
`Allegiance-win-x64-setup.exe`. macOS retains its existing .app ZIP in all modes.
`--format all` stages the payload once and wraps the same bytes, including the
manifest/inventory, in each format. `--from-portable` with `--format installer`
verifies the adjacent archive SHA256 and every inventory entry before repackaging
on another host, without republishing .NET or downloading art. Use it only on
trusted local/CI archives. Each artifact has its own SHA256, JSON byte counts and
2 GiB limit. The AppImage build tool and type2 runtime use versioned URLs plus
SHA256 pins in `appimage-tools.json`; the build never implicitly fetches a runtime.

Windows requires Inno Setup (`iscc`, or `--iscc /path/to/ISCC.exe`). `windows.iss`
uses one permanent AppId and the numeric `--version` (three or four components;
release tags must be `v` followed by a numeric version greater than 0.0.0).
Default non-admin mode resolves `{autopf}` to `%LOCALAPPDATA%\Programs`; selecting all users resolves
to Program Files and requests elevation. Start-menu/optional desktop shortcuts
launch `Allegiance.exe` without arguments. The license page contains LICENSE,
NOTICE, CREDITS.md and README-PLAYERS.txt. Only installed files/shortcuts are
uninstalled; no user-data deletion rules exist. `/CURRENTUSER` or `/ALLUSERS`
select the mode silently. Upgrades in the same mode reuse the install path and
uninstall registration. Switching modes requires uninstalling the old mode first.

AppImage `AppRun` executes the bundled runtime in `usr/lib/AllegianceCore` with
arguments intact and a writable per-user config directory as cwd (including
relative screenshot output). No install directory writes are needed. It supports
FUSE, `APPIMAGE_EXTRACT_AND_RUN=1`, and `--appimage-extract` followed by
`squashfs-root/AppRun`. The SVG icon and .desktop file live at AppDir root.

CI builds on Linux, compiles Inno Setup on `windows-latest` from its portable ZIP,
then silently installs version 0.0.0, upgrades to the release version, verifies
the single uninstall registration, every installed payload file and
shortcut, runs `--check-assets`, uninstalls, and checks that player.json/keymap.json
survive, in both per-user and all-users modes. Linux CI uses the two smoke
Dockerfiles (stock Ubuntu 24.04 and Fedora 43, system libraries only) and runs:

```sh
docker build -f packaging/Dockerfile.smoke-ubuntu -t allegiance-smoke packaging
docker run --rm --network none --read-only --user 1000:1000 \
  --tmpfs /tmp:exec,mode=1777 \
  -v "$PWD/dist:/artifacts:ro" -v "$PWD/packaging:/packaging:ro" \
  allegiance-smoke sh /packaging/smoke-appimage.sh /artifacts/Allegiance-linux-x64.AppImage --intro
```

Repeat with `Dockerfile.smoke-fedora`, omitting `--intro`. The runtime check,
explicit extraction, inventory verification and 60-second skirmish run with
networking disabled; loopback remains available to the embedded server. Ubuntu
also renders an intro frame through Xvfb/software GL with an unreachable lobby
and exits automatically, proving network calls do not block the menu. Containers
run as a regular user and extracted app files become read-only for the checks.
All five downloads publish together only after every smoke gate; workflow_dispatch
builds artifacts without tags/releases. Player install steps, unsigned Windows
SmartScreen handling and optional Linux desktop integration are in README-PLAYERS.

## macOS layout and icon

`Allegiance-osx-arm64.zip` contains `AllegianceCore.app` and a visible copy of
`README-PLAYERS.txt`. The app's `Contents/MacOS/Allegiance` launcher changes to
`Contents/Resources` and executes the self-contained arm64 runtime there. All
managed/native runtime files, Content, artwork, planets, catalogues, manifests and
licenses stay together in Resources, preserving executable-relative resolution.
Arguments (including paths/pilot names with spaces) pass through unchanged.
`Info.plist` declares an APPL bundle, icon, Retina support and macOS 14 minimum.

The checked-in `allegiance.icns` is derived from the original `allegiance.svg`;
128/256/512/1024-pixel PNG representations retain transparency. To regenerate,
run `python3 packaging/generate-icon.py` with an FFmpeg build that has librsvg.
Ordinary packaging needs no image-conversion tool. Python ZIP writing preserves
Unix modes; Finder/ditto extract both launchers as executable. `smoke.py` also
restores ZIP modes (Python's extractor otherwise drops them), validates the app
layout and runs the real app launcher with `--check-assets` from outside the repo.
CI additionally extracts with `ditto` and runs the headless census a second time.
The app is unsigned/unnotarized; player instructions explain Gatekeeper.

## Manifest coverage

`artwork-manifest.txt` is a conservative dependency closure, not a claim of a
mathematically smallest set. `generate-manifest.py` combines:

- The real P498 recording (`docs/reports/P498_ARTWORK_MANIFEST.json`), covering
  boot, HUD, shop, flight and combat.
- Source references throughout the game, the shared library and the map
  generator (`src/Allegiance.ClientCore.Game`, `src/Allegiance.Core`,
  `src/Allegiance.SinglePlayer`), including lobby, menus, HUD and native effects.
- The PCore001 catalogue's model/texture/icon strings and every map's ASCII
  asset references, plus generated globe/background families. Alternate static
  cores are server data; the client currently always reads PCore001.
- Runtime-built surface names: native loads a radar/bracket/HUD surface as
  `<stem>bmp` (`LoadRadarIcon`, `WinTrek/trekigc.cpp:2731-2744`), so the file
  name never appears in source text. The generator registers the stem as an
  alias of its `<stem>bmp.mdl` file, which is how the whole hud-16 radar-icon
  family (`dn_hiconbmp.mdl`, …) reaches the bundles. P1121 — pinned by
  `tests/Allegiance.Core.Tests/PackagingManifestTests.cs`.
- Case-blind names: native ran on Windows, whose file system is case-insensitive,
  so source and data files name art in any case (`misslebmp` in
  `WinTrek/artwork.h` vs `Misslebmp.mdl` in the tree). Token aliases are matched
  case-insensitively for artwork suffixes, so the closure selects those files
  (P1122); the manifest always keeps the on-disk spelling, and the client's asset
  sources resolve a differently-cased request to it (`CaseBlindAssetIndex`).
- Every original Ogg (rare voice lines are cheap compared with missing audio).
- Recursive MDL/MML references. For large compiled MDLs only the first 64 KiB
  containing the import table is scanned, avoiding image pixels. This is a
  conservative reference scan, not a new native MDL/IGC decoder.

`artwork-roots.txt` preserves the initial selection separately from its closure.
The Android head packs this same `artwork-manifest.txt` (`scripts/pack-android-assets.sh`) into the
APK's `Assets/artwork/`, so its set cannot drift from the player bundles; the fast-tier
`tests/Allegiance.Core.Tests/AndroidArtworkPackTests.cs` fails when the packer names any other artwork list.
The client `--asset-census` loads ShopCatalog, walks the inspector catalogue
including drones and all stations, touches string references in every core
table (projectiles/expendables/parts/civs), then opens every root and dependency
through P498 RecordingAssetSource. The resulting recording can be retained as
CI evidence. This deterministic pass requires no server, GL device or sound.
A full-source census tests against the complete pinned checkout; new catalogue
references fail even when a renderer would otherwise swallow a loading error.

```
python3 packaging/generate-manifest.py --artwork /path/to/Artwork
# Review both text-file diffs, then:
python3 packaging/generate-manifest.py --artwork /path/to/Artwork --check
dotnet run --project src/Allegiance.ClientCore.MonoGame -- \
  --asset-census --manifest packaging/artwork-manifest.txt \
  --roots packaging/artwork-roots.txt --asset-manifest /tmp/census.json
```

Packaged launches automatically guard artwork OpenRead calls against the
manifest. Sky overrides have their own layer. Unlisted artwork opens
are remembered even if a loader catches the exception; the client exits 2.
Missing optional probes retain the normal fallback. `--check-assets` runs the
same census and verifies the SHA256 inventory, including all planet/Content files.
CI extracts outside the repository and clears ALLEGIANCE_* environment overrides
so the check cannot accidentally borrow a developer's configured art directory.
It is an asset-resolution smoke, not proof that a GPU rendered or a server
connection succeeded. No new live-session coverage is claimed by this task.

Optional content omitted from player bundles: the private Meshy pack. Native
art is the supported fallback. The old sky pack is left out as well: a player who wants its telescope
sky downloads it and sets `ALLEGIANCE_SKY_PACK_PATH`.

## Release signing (P810 auto-update feed)

The auto-update client and server refuse unsigned feeds. Create the signing
key once, outside the repo (the publish guard scans for secrets):

    openssl ecparam -name prime256v1 -genkey -noout -out signing.pem
    openssl pkcs8 -topk8 -nocrypt -in signing.pem -out signing-pkcs8.pem

- `signing-pkcs8.pem` becomes the repository secret
  `RELEASE_UPDATE_SIGNING_KEY_PEM` (release.yml's `feed` job reads it; the file
  never enters the tree or an artifact).
- The public half (derive with `openssl ec -in signing.pem -pubout`) is what
  clients pin: it is `packaging/feed-public.pem` in this repository, and `package.py`
  puts it into every bundle as `<app>/autoupdate/feed-public.pem`. A new key pair needs
  a new game release first: older games refuse what the new key signs. For tests,
  set `ALLEGIANCE_UPDATE_PUBLIC_KEY` / `ALLEGIANCE_UPDATE_PUBLIC_KEY_FILE`.
- The feed itself: release.yml's `feed` job unpacks each verified portable
  bundle and runs `tools/feedbuild` (manifest of every application file with
  SHA-256 + Unix mode, ECDSA P-256 signature over the exact manifest bytes,
  `latest.json` index). On GitHub Releases the assets are flat, so the job
  passes `--asset-prefix feed-<rid>-` and the feed base URL ends with that
  prefix; a plain static tree (nginx, GH Pages) needs neither. The HD texture
  pack (`packs/`, `hd/`) is excluded from every feed by design.
- Build/dry-run a feed by hand: `dotnet run --project tools/feedbuild` (no
  arguments prints the usage). `--verify` re-downloads the produced feed
  through the real client code path against `--base-url`.

## Complete edition

One download with everything in it, for players who do not want to fetch the ships later:

1. `dotnet run --project tools/remodel-pack -- cook --folder <standard pack folder> --out <new folder> --round-meshes`. The rounding clears digits
   nobody can see; that is what keeps the file below GitHub's 2 GiB.
2. `packaging/package.py` as usual, with `--remodel-path <new folder>`. The pack goes into `remodel/` beside the game.

The game shows these ships from the first start and offers no small download. A pack the player downloads (the full one) is used instead.

## Publishing a remodel pack (RP1)

The remodelled ships are not in any installer. Players get them from the game's menu, which reads one fixed GitHub release:
the tag `remodel-packs` of the public repository (`RemodelPackSource.Official` in `src/Allegiance.Update/Remodel/RemodelPackSource.cs`).
Until a manifest lies there the game says "not published yet". A pack folder is the same thing `ALLEGIANCE_REMODEL_PACK_PATH` points to.

Packs are signed with the same key as the update feed (see "Release signing" above). The game checks them with `autoupdate/feed-public.pem`, which every
bundle holds since 1.0.0; older released games say "not in this version" and download nothing. The key also switches on the automatic update for lobbies
that advertise a feed.

**For every pack**, on the machine that has the pack folder and the private key:

0. `dotnet run --project tools/remodel-pack -- cook --folder <working pack> --out <pack folder>` makes the folder to publish: links become files.
   Always add `--picture 512`: the plain pictures show only until the HD maps are loaded, but lie uncompressed on the graphics card (1.2 GB for
   two factions at 2048 pixels). For the standard pack add `--map 1024 --surface 512` as well: an HD map already holds its smaller sizes, so the large ones are cut off and
   nothing is compressed again. The meshes stay whole. `--no-planets` leaves the planet maps out, `--text LICENSE.txt` puts a licence or
   read-me text into the pack.
1. `dotnet run --project tools/remodel-pack -- build --folder <pack folder> --out <new folder> --kind standard --version 1.0.0 --key signing-pkcs8.pem`
   (`--kind full` for the full pack). It refuses links, files that do not belong in a pack, and parts of 2 GiB or more.
2. `dotnet run --project tools/remodel-pack -- check --folder <new folder> --kind standard --public-key feed-public.pem` unpacks everything once and
   compares it, exactly as the game does.
3. Try it in the game with a private HTTPS address first, if there is one: `ALLEGIANCE_UPDATE_FEED=<address>`.
4. First pack only: make the release `remodel-packs` and mark it as a **pre-release**, so that it never becomes "latest" and hides the game's own release.
5. Upload all parts and the `.files.txt`; upload `remodel-pack-<kind>.json` **last**. It is the switch: from then on players see the pack.
6. Run the workflow `remodel-pack-check` by hand. It downloads what is published and checks signature and checksums. It never publishes.

**A new version** has a higher number and therefore new file names. Upload the new parts beside the old ones, then replace the `.json`. Delete the old parts
some days later: a player who is in the middle of the old one is moved to the new one as soon as a part is gone. **Taking a pack back**: delete its
`.json`; installed packs stay as they are.

A release holds at most 1000 files of less than 2 GiB each; both packs together need about ten.

## Release checklist for Claude

1. Review the working-tree diff/report and run the full socket/live suite.
   Verify the private-to-public publish filter includes `packaging/` and
   `.github/workflows/release.yml`, as well as the P498 input recording.
2. Build all five downloads; on Linux run the extracted client against a local
   server using the live smoke below. Check the new, native and black sky, the shop, every
   inspector hull/station, effects, lobby/menus, F1/F6 and audio. Look for
   unlisted-artwork failures or unavailable sky messages. Confirm user config
   survives replacing the install folder.
3. On the public repo run `workflow_dispatch`. It must upload three portable archives and two installers,
   individual checksums, sizes/provenance and census artifacts without creating
   a GitHub Release. Inspect the native Windows and macOS smoke jobs.
4. Only after review, Claude creates/pushes an annotated `v*` tag over SSH.
   This Codex lane never creates a tag, push or release. The workflow's publish
   job accepts only public-repo tag push events, uses job-scoped contents:write
   and GITHUB_TOKEN, and waits for tests and all platform smokes.
5. Verify the GitHub Release contains all five downloads, `SHA256SUMS.txt`, byte-count
   metadata and player notes. Download all three archives fresh, check SHA256SUMS and
   start on clean Linux/Windows/macOS machines without .NET, git or art checkouts.

Local Linux live smoke (requires a running loopback server and working GL):

```
packaging/smoke-live.sh /absolute/path/Allegiance-linux-x64 127.0.0.1 6073
```

The server must already be running; this launches capture for 30 seconds with
the computed sky, manifest enforcement and a recording. Xvfb can provide a virtual display
on a machine with working Mesa/OpenGL. Keep the log/frames, verify connection
and visible layers, and inspect the manifest. The script rejects unavailable
assets. Ordinary native-art launches do not emit private Meshy-pack notices.
Music loads real content beds when available and stays silent otherwise; the
pinned artwork has no music beds. Native names:
`~/Development/Allegiance/src/WinTrek/artwork.h:284-285`; unused score slots:
`~/Development/Allegiance/src/Igc/sounds.h:118-132`.
