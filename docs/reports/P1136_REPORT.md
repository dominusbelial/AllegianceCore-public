# P1136 — .NET 10.0.16 security update (GHSA-rqwp-67g9-2w53 / CVE-2026-136568)

Base: `base/p1136` = `ba32e3b3e Merge P1135: C# spectator broadcast race, TCP wake, profiler boundary, missile-warning gather, counters`

Start: 2026-12-12T15:34:37-05:00. Worktree branch `hermes/p1136`; nothing committed or pushed.
End: 2026-12-12T16:23:12-05:00 (48 min 35 s).

## Precondition

`dotnet --list-sdks` on this lane:

```
10.0.404 [~/.dotnet/sdk]
10.0.405 [~/.dotnet/sdk]
```

SDK **10.0.405** is present → the precondition holds and the task proceeds. `dotnet --version` prints
`10.0.405` (no `global.json` in the repo), and `dotnet --list-runtimes` shows
`Microsoft.AspNetCore.App 10.0.16` / `Microsoft.NETCore.App 10.0.16` installed beside 10.0.15.

## Brief items

| # | Item | Status | Evidence |
|---|------|--------|----------|
| 1 | Pins → SDK 10.0.405 / `aspnet:10.0.16` / WebAssembly+DevServer 10.0.16 | done | §1: 15 tracked files changed, 0 C# sources; `git diff --stat` = 50+/24- |
| 2 | Audit on: restore solution + every `tools/*/*.csproj`, `tools/build-tools.sh` | done | §2: solution restore 0 `NU190x`; 219/219 tool restores 0 `NU190x`; build-tools 219/219, each 0 warnings 0 errors (12 m 33 s) |
| 3 | Server + Lobby publish on 10.0.16 | done | §3: AOT publish 0 warnings / no IL2026/IL3050; `downloadDependencies` = ASP.NET `10.0.16`, NETCore `10.0.16`, ILCompiler `10.0.16`; lobby resolves ASP.NET 10.0.16 at runtime and listens |
| 4 | Docker images | not done | §4: no `docker`/`podman` binary and no `/var/run/docker.sock` on this lane; not installed, per brief |
| 5 | Light test gate | done | §5: transport 3× (431/432, one ledgered batch-context case, 3/3 alone), lobby 3× 335/338 (3 optional PG skips), isolated 3/3 ×5, browser projects 69/69 + 567/567; fast tier 1× = FAIL (red) with 7 ledgered failures + 7 limit offenders |
| 6 | Deployment list (report only) | done | §6 |
| 7 | Glossary bullet | done | `GLOSSARY.md` §9 “Rig / runner / CI”; `tools/check-glossary-links.py` OK (1973 paths) |

## 1. Version pins

SDK pins → `10.0.405`, runtime → `10.0.16`, browser package → `10.0.16`:

| File | Change |
|------|--------|
| `.github/workflows/ci.yml:37,40` | step label + `dotnet-version: '10.0.405'` |
| `.github/workflows/release.yml:22,53,173` | all three `dotnet-version` pins → `10.0.405` |
| `.github/workflows/rust.yml:38` | `dotnet-version: '10.0.405'` (the C# oracle build in that job) |
| `src/Allegiance.Server/Dockerfile:37-40` | `sdk:10.0.403` → `sdk:10.0.405` (+ comment naming the advisory) |
| `src/Allegiance.Lobby/Dockerfile:11-13` | `sdk:10.0.403` → `sdk:10.0.405` |
| `src/Allegiance.Lobby/Dockerfile:39` | final image `aspnet:10.0.14` → `aspnet:10.0.16` |
| `src/Allegiance.ClientCore.Browser/Dockerfile:3` | `sdk:10.0.403` → `sdk:10.0.405` |
| `tools/vizfight/Dockerfile:24` | `sdk:10.0.400` → `sdk:10.0.405` |
| `tools/vizfight/Dockerfile:50` | floating `aspnet:10.0` → `aspnet:10.0.16` |
| `src/Allegiance.ClientCore.Browser/Allegiance.ClientCore.Browser.csproj:34-35` | `Microsoft.AspNetCore.Components.WebAssembly` / `.DevServer` `10.0.10` → `10.0.16` |
| `src/Allegiance.ClientCore.Game.Browser/Allegiance.ClientCore.Game.Browser.csproj` | **new** `PackageReference Microsoft.Extensions.Validation 10.0.16` (see below) |
| `README.md:188,195`, `docs/GUIDE.md:13`, `QUICKSTART.md:9`, `packaging/README.md:3` | documented dev SDK `10.0.403` → `10.0.405` |
| `tools/p1109-browser-review/README.md:3` | run instruction `10.0.404` → `10.0.405` |

**Why `Microsoft.Extensions.Validation` is pinned in `ClientCore.Game.Browser`.** Bumping the
`ClientCore.Browser` WebAssembly packages fixed that project, but `dotnet restore AllegianceCore.slnx`
with the audit on then still failed:

```
tests/Allegiance.ClientCore.Game.Browser.Tests/...csproj : error NU1903: Warning As Error:
Package 'Microsoft.Extensions.Validation' 10.0.10 has a known high severity vulnerability,
https://github.com/advisories/GHSA-rqwp-67g9-2w53 [AllegianceCore.slnx]
```

`src/Allegiance.ClientCore.Game.Browser` does not reference the Blazor WebAssembly SDK packages at
all; its 10.0.10 `Validation` comes through
`nkast.Kni.Platform.Blazor.GL 4.3.9001 → nkast.Wasm.* 10.0.3 → Microsoft.AspNetCore.Components(.Web) 10.0.10`.
Per the brief's "bump only to the lowest patched version", the flagged package itself is pinned to
10.0.16 (no KNI/nkast move, no WebAssembly build props in a plain library). The pin also covers
`tests/Allegiance.ClientCore.Game.Browser.Tests` through the project reference — both now resolve
`Microsoft.Extensions.Validation/10.0.16`, and `ClientCore.Browser` resolves
`WebAssembly/10.0.16`, `.DevServer/10.0.16`, `Validation/10.0.16` in its `project.assets.json`.

**Search result — left as they are, with reasons** (no other `10.0.4xx` SDK pin exists; `global.json`
is absent; nothing in `scripts/`, `docker/`, `docker-compose.yml` or `packaging/*.py` pins an SDK
band):

| Found | Decision |
|-------|----------|
| `src/Allegiance.Server/Dockerfile:86` `runtime-deps:10.0` (floating) | kept — final stage of a Native AOT binary: no managed runtime ships, so no ASP.NET Core pack is embedded there |
| `src/Allegiance.Lobby/Allegiance.Lobby.csproj` `Microsoft.Data.Sqlite 10.0.11`, `Microsoft.AspNetCore.Authentication.Google 10.0.11` | kept — not ASP.NET runtime packs; restore with the audit on does not flag them |
| `tools/p1048b-browser-host`, `tools/p1051-browser-host`: `Microsoft.AspNetCore.Mvc.Testing 10.0.11` | kept — not flagged by the audit (they run on the installed 10.0.16 shared framework) |
| `docs/reports/*` (many `10.0.400/10.0.403/10.0.404` mentions) | kept — historical measurement records, not pins |
| `docs/DESIGN_NOTES.md:27,61` (`10.0.400`) | kept — that file is the design log “kept verbatim from the original README” (its header says every word is preserved) |
| `docs/ALLEGIANCE_LOBBY_STAGE3_P177.md`, `docs/NATIVE_AOT_P185.md`, `docs/prompts/p410-vizfight-headless-buildable-prompt.md`, `docs/plans/rust-server/RS1R_HERMES_REVIEW.md` | kept — historical design/prompt/review records of decisions taken at the time |

## 2. NuGet audit on

Restores below run with the SDK default (`NuGetAudit=true`) — no `-p:NuGetAudit=false` anywhere, no
`NuGet.config` and no `Directory.Packages.props` in the repo.

- `dotnet restore AllegianceCore.slnx` (SDK 10.0.405, `--disable-build-servers -nodeReuse:false`):
  all projects restored, **0 `NU1901`–`NU1904`**. Before the `ClientCore.Game.Browser` pin the same
  command reported the `NU1903` above and failed two projects — that is the regression the pin
  removes.
- Every `tools/*/*.csproj` restored one by one with the audit on (log `~/allegiance-evidence/P1136/restore-tools.log`):
  **219 projects, 219 rc=0, 0 `NU190` lines**, 3 m 50 s. This includes the four proof tools the brief
  names (`p1065-battle-proof`, `p1066-scene-proof`, `p1067-watch-proof`, `p1069-scene-proof`) — all
  four reference `src/Allegiance.ClientCore.Game.Browser`, i.e. the project that carried the
  transitive 10.0.10 `Validation`, and all four now build with the audit on (previously only with
  `-p:NuGetAudit=false`).
- `tools/build-tools.sh` (no `-p:NuGetAudit=false`): **219/219 built**, and every one of the 219
  builds printed `0 Warning(s)` / `0 Error(s)`; total 12 m 33 s (log `~/allegiance-evidence/P1136/build-tools.log`).
- Resulting versions: `Microsoft.Extensions.Validation 10.0.16` in the global package cache
  (downloaded this run) plus 10.0.10 still present from before.

**`-p:NuGetAudit=false` inventory in `tools/rs-*`** (left untouched, as the brief requires):
**144 occurrences across 111 files** (`check.py`/`bench.py`/`live.py`/`verify.py`/`README.md`).
Two more sit outside `tools/rs-*`: `packaging/package.py:302,314` (player-bundle publish) and
`tools/p982-space-proof/README.md:11`.

*One-line recommendation:* now that the only affected first-party package graph is patched, drop
`-p:NuGetAudit=false` from the `rs-*` checkers and `packaging/package.py` so a future advisory fails
the oracle/release build instead of being skipped silently (keep only the `TMPDIR`/cache pins).

## 3. The server really ships 10.0.16

**Server (Native AOT, exactly the Dockerfile's publish).**

```
dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release -r linux-x64 \
  --self-contained -p:PublishAot=true -o <scratch>/publish/server \
  --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
```

- **Success**, 1 m 4 s. Publish log (`~/allegiance-evidence/P1136/publish-server.log`): **0 warnings**, no `IL2026`
  and no `IL3050` (both greps return 0 matches).
- Output `<scratch>/publish/server/Allegiance.Server` (scratch tree removed after the run; log kept): a 27 MB ELF x86-64 executable; it runs
  (`--version` prints its own argument error, i.e. the native binary boots).
- The RID restore records the runtime packs it will embed — `src/Allegiance.Server/obj/project.assets.json`,
  `project.frameworks.net10.0.downloadDependencies`:

```
Microsoft.AspNetCore.App.Runtime.linux-x64        [10.0.16, 10.0.16]
Microsoft.NETCore.App.Runtime.linux-x64           [10.0.16, 10.0.16]
Microsoft.NETCore.App.Runtime.NativeAOT.linux-x64 [10.0.16, 10.0.16]
runtime.linux-x64.Microsoft.DotNet.ILCompiler     [10.0.16, 10.0.16]
```

  (before this task the same file's ILCompiler was `10.0.15`; the 10.0.16 packs were downloaded into
  the package cache during this publish.) The SDK's own framework definition agrees:
  `~/.dotnet/sdk/10.0.405/Microsoft.NETCoreSdk.BundledVersions.props` gives
  `KnownFrameworkReference Microsoft.AspNetCore.App … LatestRuntimeFrameworkVersion="10.0.16"`.

**Lobby (framework-dependent, as its Dockerfile publishes).**

```
dotnet publish src/Allegiance.Lobby/Allegiance.Lobby.csproj -c Release -o <scratch>/publish/lobby
```

- **Success**, 14 s, **0 warnings** (`~/allegiance-evidence/P1136/publish-lobby.log`).
  `Allegiance.Lobby.runtimeconfig.json` targets
  `Microsoft.NETCore.App 10.0.0` + `Microsoft.AspNetCore.App 10.0.0` (framework-dependent, roll-forward
  on patches), which is exactly what the `aspnet:10.0.16` final image satisfies.
- Proof of the roll-forward on this lane: running the published app with `COREHOST_TRACE=1` writes
  `framework:'Microsoft.AspNetCore.App', lowest requested version='10.0.0', found version='10.0.16'`,
  `Chose FX version [.../shared/Microsoft.AspNetCore.App/10.0.16]` (and `Microsoft.NETCore.App`
  → 10.0.16), and the app logs `Now listening on: http://127.0.0.1:5391` /
  `Application started`. Trace: `~/allegiance-evidence/P1136/host-trace.txt`, app log `~/allegiance-evidence/P1136/lobby-run.log`.

**Rust oracles.** No `-p:NuGetAudit=false` removal and no repin was needed: every `tools/rs-*/*.csproj`
compiled under SDK 10.0.405 with audit on inside the 219/219 `tools/build-tools.sh` run (and the
oracle scripts keep their own `NuGetAudit=false` flags untouched, §2).

## 4. Docker images

**Docker is not available on this lane** — `docker`, `docker-compose`, `podman` and `nerdctl` are all
absent from `PATH` and `/var/run/docker.sock` does not exist. Per the brief the images were **not**
built and Docker was **not** installed. The Dockerfile changes in §1 are therefore unexercised; the
same publish commands those Dockerfiles run were exercised directly (§3), and `docker compose config`
could not be validated either.

## 5. Tests

All .NET runs used `--disable-build-servers`, were serialized against `/tmp/allegiance-test-tiers.lock`
(each loop checked `flock -n` first), and used `TMPDIR` outside the worktree (the worktree `TMPDIR`
makes `PlayerBundlePathsTests` read the repo's own `local.env`).

**Targeted transport / WebSocket (3×).** `Allegiance.Core.Tests`, filter
`(FullyQualifiedName~Transport|FullyQualifiedName~WebSocket)&Tier!=Live`, **432 cases**, 3 runs
(1 m 28 / 1 m 27 / 1 m 27):

| Run | Result |
|-----|--------|
| 1 | 431 passed, 1 failed |
| 2 | 431 passed, 1 failed |
| 3 | 431 passed, 1 failed |

The same single case each time: `ConsoleVerbosityLiveTests.Plain_WriteLine_on_the_sim_path_does_not_block_a_stalled_stdout`
(“peers must keep receiving per-tick updates while stdout is stalled”). It is the ledgered
shared-`Console.Out`/Perf case (`docs/TEST_FLAKES.md:1030-1040`, table rows at 7247/7615), and it
**passed 3/3 alone** in this session (TRX `isolation-1..3.trx`), so it is a batch-context flake, not
this change (no product code changed).

**Lobby (3×).** `Allegiance.Lobby.Tests`: 335 passed / 0 failed / 3 skipped (optional PostgreSQL) in
each run — 33 s, 32 s, 33 s. Includes the browser-hosting, route-security, quick-play and identity
suites the lobby image ships.

**Browser client projects (once each, as briefed).** `Allegiance.ClientCore.Browser.Tests`
**69/69 passed**; `Allegiance.ClientCore.Game.Browser.Tests` **567/567 passed** (this is the project
whose transitive `Microsoft.Extensions.Validation` the new pin covers).

**Fast tier (once).** `tools/run-tests.sh --tier fast --no-build` → **FAIL** (red), 11 m 26 s wall,
17,769 tests, 678.9 s of test execution, 9/9 infrastructure checks PASS.

| Project | Result |
|---------|--------|
| ClientCore.Browser.Tests | 69 passed |
| ClientCore.Game.Browser.Tests | 567 passed |
| Lobby.Tests | 332 passed |
| Update.Tests | 55 passed |
| ClientCore.MonoGame.Tests | 7119 passed, 2 failed, 4 not executed |
| ClientCore.Tests | 2656 passed, 3 failed (+2 quarantine passed) |
| Core.Tests | 6938 passed, 2 failed, 3 not executed (+17 quarantine passed) |

7 failures, every one a ledgered non-task family — **all 5 non-golden methods passed 3/3 alone** in
this session:

| Failure | Signature | Isolation |
|---------|-----------|-----------|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920, Classic **and** Modern, default) | `Assert.Contains` on the RGBA goldens | **not isolated — documented persistent red on this host**: `docs/TEST_FLAKES.md:167,238,11647` record the same `C100F69A43C7A4E8` / `1093B39B5B9BA161` prefixes failing 3/3 in three isolated class runs on software GL (llvmpipe), baseline assembly included |
| `P985RemoteTimelineTests.Pose_queries_allocate_no_managed_bytes` | `Assert.Equal` (allocated bytes ≠ 0) | **3/3 pass** (13–14 ms each); ledgered allocation-under-load family (`TEST_FLAKES.md:1293`) |
| `MissileTrackWarningLiveTests.Warning_routes_by_the_source_ship_for_pilot_and_gunner(gunner: True)` | “gunner must be warned about a missile homing on the carrier” | **3/3 pass** (both theory rows, 2 s each); ledgered warning-receipt load family (`TEST_FLAKES.md:762,3179,4599` — the ledgered row is the `gunner: False` case) |
| `P974SessionOwnershipTests.Reconnect_expiry_notifies_outside_the_world_lock_so_loss_can_dispose` | `TimeoutException` | **3/3 pass** (125 ms each); class already ledgered for deadline/timeout signatures (`TEST_FLAKES.md:697,11841`) |
| `WarpTransitServerTests.ShipInsideWarp_GetsTransited_AndPeerSeesSectorChange` | `Assert.Contains`: old-sector status only | **3/3 pass** (0.38 s each); ledgered 33× (`TEST_FLAKES.md:202,284,322,350`) |
| `LiveShieldRegenBroadcastTests.Stationary_ship_streams_its_regenerating_shield_over_the_wire` | “target shield never dropped below 0.74 (ended 1)” | **3/3 pass** (3 s each); ledgered exactly (`TEST_FLAKES.md:2526,4469`) |

The tier also flagged **7 cases over the calibrated 10 s Fast limit** — all in the same
load-sensitive purchase/civ/NPC set (`P796VariedLoadoutTests` civ 25/35, `SC2NaniteSupportTests`
civ 3/25, `P814GunnerTests`, `P999CivStrategyTests` civ 5, `MissileTrackWarning…(gunner: True)`),
consistent with the ledger's “calibrated-limit offenders” rows and with a host shared with other
lanes (the base sweep of 2026-12-11 was already red with 4 failures and 10 offenders).

Logs/TRX: `~/allegiance-evidence/P1136/` (`fast-tier.log`, `tiers/summary.json`,
`trx/*.trx`, `isolate-failures.log`, `targeted-tests.log`, `isolation-browser.log`).

## 6. Deployments that embed the old runtime (report only — nothing deployed)

Every one of these carries the pre-patch ASP.NET Core runtime (10.0.14 from SDK 10.0.403, or
`Microsoft.Extensions.Validation 10.0.10` in the browser generation), so each needs a rebuild after
the merge:

| Deployment | Why it is affected | Rebuild after merge |
|-----------|--------------------|---------------------|
| **Rig acceptance server** (400-bot A/B host, Linux Native AOT binary) | binary was published with SDK 10.0.403 → ASP.NET Core 10.0.14 embedded | `dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=true -o <dir>` then swap the binary and restart the server process (Claude runs rig work) |
| **Public host stack** (`docker/public/docker-compose.yml`: Caddy + lobby + server + artwork + browser generation) | lobby image on `aspnet:10.0.14`; server image built by `sdk:10.0.403`; generation ships `Microsoft.Extensions.Validation 10.0.10` | `docker build -f src/Allegiance.Lobby/Dockerfile -t allegiance-lobby:<release> .`; `docker build -f src/Allegiance.Server/Dockerfile -t allegiance-server:<release> .`; republish the generation (`tools/p1053-browser-publish.py --client-version <release>` or `BROWSER_CLIENT_VERSION=<release>`); `docker save … | gzip > images-<release>.tgz`, ship + `docker load`, `rsync` `docker/public/`, then `docker compose up -d --force-recreate lobby server` (a generation-only swap is `docker compose up -d --no-deps --force-recreate lobby`) — `docs/BROWSER_HOSTING.md` §Deploy |
| **Live-test host** (`~/allegiance-test`, `docker/README.md` recovery workflow) | server image built on the host from `src/Allegiance.Server/Dockerfile` (old SDK stage) | `git pull` in the deployed checkout, `docker compose build server`, `docker compose up -d --force-recreate server` |
| **Player release artifacts** (`release.yml` player-release: `Allegiance-linux-x64.tar.gz`, `Allegiance-win-x64.zip`, `Allegiance-osx-arm64.zip`, Windows Inno installer + signed feed) | self-contained per-RID bundles embed `Microsoft.AspNetCore.App.Runtime.<rid>` (the embedded single-player host framework reference), built by SDK 10.0.403 | re-run the `player-release` workflow on merged master (`packaging/package.py --rid <rid> --format portable --version <v>` per RID, then the installer/feed jobs) and publish the new version |
| **Browser bundle image** (`src/Allegiance.ClientCore.Browser/Dockerfile`, one-shot exporter) | publishes the WASM generation that carried `Microsoft.Extensions.Validation 10.0.10` | `docker build -f src/Allegiance.ClientCore.Browser/Dockerfile -t allegiance-browser-bundle:<release> .`, export `wwwroot/`, upload beside the lobby generation |
| *(optional)* `tools/vizfight` image | was `sdk:10.0.400` + floating `aspnet:10.0` | only if a rig box uses the container: `docker build -f tools/vizfight/Dockerfile -t vizfight .` |

## 7. Glossary

`GLOSSARY.md` §9 “Rig / runner / CI” gained one additive bullet, **“.NET 10.0.16 security baseline
(P1136)”**, naming the advisory, every pinned file, the two runtime images, the browser package pins
and the Native AOT `runtime-deps:10.0` exception. `python3 tools/check-glossary-links.py` →
`GLOSSARY.md link check OK (1973 distinct paths checked)`.

## Notes

- Solution restore was also run with `--force` (all **63/63** projects re-restored, SDK 10.0.405):
  rc=0, **0** `NU190` lines, **0** error lines (`~/allegiance-evidence/P1136/restore-solution-force.log`).
- Public-repo hygiene on the working-tree diff against `base/p1136`: 0 secret-pattern hits, 0 personal
  emails, 0 `/home/<user>/` lines in `src tests scripts tools docker .github`, no new media, no brief
  files staged. `scripts/publish-guard.sh` itself needs a commit range, which this lane may not create,
  so those checks were replicated on `git diff base/p1136` instead.
- Scope respected: **no C# source change** (only two `.csproj` package pins), nothing under
  `src/Allegiance.Server.Rust`, no Rust oracle manifest/golden touched, no `git stash`, no commit, no
  push, no deploy, no network write to any remote host. Scratch trees (`.scratch/`, `TestResults/`)
  were removed; the raw logs/TRX the report cites live in `~/allegiance-evidence/P1136/`.

## Unfinished / open points

- **Docker images (§4) not built** — Docker is absent on this lane by design of the brief. The
  Dockerfile edits are therefore reviewed but unexercised; `docker compose config` is likewise unrun.
- **Fast tier is red** (7 ledgered failures + 7 calibrated-limit offenders on a host shared with other
  lanes); the same families are already recorded in `docs/TEST_FLAKES.md`, and each was isolated 3/3
  green here — nothing in this change is implicated and no assertion/limit was touched.
- `docs/DESIGN_NOTES.md` still says SDK `10.0.400` on purpose (verbatim historical log); if it should
  track the current SDK it needs a separate decision.
- The `-p:NuGetAudit=false` flags in `tools/rs-*` (144 occurrences / 111 files) and
  `packaging/package.py` are untouched per the brief; the one-line recommendation is in §2.
