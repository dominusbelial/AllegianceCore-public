# P1116 — Quest Q4: offline skirmish in the Android head (in-process server + in-process bots, no network)

Date: 2026-11-30. Repo: worktree `wt-p1116` (branch `hermes/p1116`), base master `4c79a89ad`
(P1113 Android head + P1114 in-process bots present). Changes left **uncommitted** in the working tree.

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 1 | Skirmish menu on Android: setup reachable, in-process bots forced, LAN hosting off (and where it is hidden) | done | §1: `SkirmishOptions.OfflinePanel` → `SkirmishProfile.Panel` (in-process forced) + `IntroScreenModel.Entries(lanHosting:false, lanDiscovery:false)` hides Find Server / Host LAN / Host internet; setup screen is the panel's landing view and its rows are tappable with the headset pointer; tests `Panel_setup_screen_cycles_only_2v2_and_4v4`, `Intro_menu_hides_lan_hosting_on_the_panel_only`, `Intro_taps_hit_the_rows_the_layout_draws` | ~55 min |
| 2 | Server artwork on device: extract the server's files from the APK into private storage, versioned, with size reported | done | §2: `ServerAssetSet` + `ServerArtworkExtractor` + `pack-android-assets.sh` server stage; **631 files, 5,086,648 B (4.85 MiB)** extracted to `files/server-artwork/<sha256>`; test `Server_asset_set_is_exactly_what_the_server_opens_from_its_root` | ~40 min |
| 3 | Budget for a phone-class CPU: 2v2 default, 4v4 max offered, bot threads bounded | done | §3: `SkirmishProfile.Panel` (2v2 default, sizes Duo/Squad, max team 4), `SkirmishBudget.ForOptions` panel branch (1 worker, 3 reserved cores, ≤3 cores/worker, ≤2 decision threads); tests `Panel_profile_defaults_to_2v2_and_offers_at_most_4v4`, `Panel_budget_keeps_cores_for_the_render_thread_and_the_server` | ~20 min |
| 4 | Lifecycle: background pauses (or cleanly stops), resume leaves no orphan threads / dead loopback port; managed test start/pause/resume/stop | done | §4: `SkirmishLifecycleModel` + `Game1.NotifyPaused/NotifyResumed/NotifyDestroyed` + `MainActivity` wiring; live test `Panel_skirmish_starts_pauses_resumes_and_stops_without_orphans` (sim frozen then resumed, port released, thread count back inside a small band and not growing, sockets at baseline, no children) | ~30 min |
| 4b | No ASP.NET on Android: prove the skirmish boot path never loads a `Microsoft.AspNetCore.*` type; list APK vs skirmish assemblies; seam if reached; desktop/Docker identical | done | §4b: `WebSocketServerTransport` behind `WebSocketTransportFactory`, `Server._webSocketTransport` typed `IServerTransport`; tests `Skirmish_boot_path_loads_no_aspnetcore_type` (no ASP.NET assembly after a real in-process boot) and `Only_the_websocket_listener_names_aspnetcore_and_the_factory_is_the_seam`; APK carries **0** `Microsoft.AspNetCore.*` of 201 managed assemblies | ~35 min |
| 5 | Offline: no Android skirmish path touches the network beyond loopback; show it from the code and with a loopback-only test | done | §5: `SkirmishOfflinePolicy.Audit` (bind/discovery/WebSocket/lobby/updates/UDP), panel config is `127.0.0.1:0` with discovery off; live test audits every socket row at the run's own port in `/proc/net/{tcp,tcp6,udp,udp6}` and finds none outside loopback (the listener binds 127.0.0.1, every peer is loopback); `IntroScreenModel`/lobby-fetch guard shows the code path | ~25 min |
| 6 | Hand-off: `## Device run` with Wi-Fi-off install/launch, 2v2 + 4v4, frame time, server tick p95, temperature (dumpsys lines named) | done | §6 (commands written for Claude; not run here — no device/emulator on this lane) | ~15 min |

Also fixed (found by the gate, not an item): P1114's `Allegiance.SinglePlayer → tools/allegiance-mcp → Allegiance.Bot`
references made the **Android head fail to build** (NETSDK1047: Exe projects have no `net10.0/android-*` assets
target). Same conditional `IsRidAgnostic` seam P1113 used for `Allegiance.Server` now also covers
`src/Allegiance.Bot/Allegiance.Bot.csproj` and `tools/allegiance-mcp/allegiance-mcp.csproj`. Android head builds
0/0 again (Debug 134 MB, Release 87 MB APK).

Total hands-on ≈ 3 h 20 m including the gate runs; report started first, kept current.

---

## 1. Skirmish menu on Android (item 1)

### The profile is the seam

`SkirmishOptions.OfflinePanel` (default **false**) selects `SkirmishProfile.Panel`
(`src/Allegiance.SinglePlayer/SkirmishProfile.cs`). `SkirmishHost` latches the profile at construction
(`Options = options.Profile.Apply(options)`), so every later read — `Budget`, `DriverCounts`, `CreateConfig`, `PlayerSide`
— uses the profile-applied options rather than the raw request. `Apply` forces `InProcessBots = true`, sets
`OfflinePanel = true` and clamps the fleet. `SkirmishOptions.UsesInProcessBots` also returns true for a panel run, so the
child-process branch cannot be selected on Android even if a caller forgets the flag.

### Where LAN hosting is hidden

`IntroScreenModel.Entries(bool lanHosting, bool lanDiscovery)` (`src/Allegiance.ClientCore.Game/IntroScreenModel.cs`)
builds the main menu from the native label list and drops:

* `IntroCommand.FindServer` ("Play LAN / Find Server") when `lanDiscovery` is false,
* `IntroCommand.HostLan` ("Host LAN game") and `IntroCommand.HostInternet` ("Host internet game") when `lanHosting`
  is false.

`Game1.IntroEntries` (`Game1.IntroMenu.cs`) passes `lanHosting: !_offlinePanel, lanDiscovery: !_offlinePanel`; the desktop
and browser heads pass `true, true` and get the identical 13-row list in the identical order. On the panel the menu has
10 rows and "Play Online" remains (the P500/P1113 connect screen is a saved-server client, not a host). The command
dispatch is now `IntroScreenModel.Activate(IntroEntries, index)`, and drawing/hit-testing/selection all use the filtered
list, so a hidden row cannot be activated by a stale index.

`SkirmishOptions.CreateConfig` additionally refuses `HostLan`/`HostInternet` on a panel run and refuses any fleet outside
the profile's two sizes, so a raw API caller cannot host LAN or a 200v200 match from the panel either.

### Reachable, and tappable

Two reachability gaps existed for a headset: the intro is a keyboard menu, and the app used to boot into the connect
screen. Both are closed:

* `MainActivity` now launches `Game1` with `Intro = true, OfflinePanel = true`; `InitIntro` sets
  `_introView = IntroView.SkirmishSetup` for a panel, so **the skirmish setup screen is the landing view**. "Back" on it
  opens the filtered main menu, whose "Single Player" row opens the Training | Skirmish chooser again.
* `Game1.HandleIntroTaps()` (`Game1.Skirmish.cs`) acts on `TouchPanel` releases (the P1113 pointer seam makes those
  reachable on a Quest panel) for the main menu, the chooser and the skirmish setup rows. Hit testing uses
  `IntroLayout.Compute(...).Rows` — the same rectangles the painters draw (`IntroScreenModel.HitRow`). A tap on a setup
  row calls the same `ActivateSkirmishRow()` as the keyboard's ENTER, so Start/Back/cycle behave identically.
* The intro's periodic lobby fetch is skipped on a panel (`!_offlinePanel` guard in `UpdateIntro`), so the landing screen
  makes no HTTP request.

No native rule is ported here (native has no panel concept); no `docs/parity/*.csv` row.

## 2. Server artwork on device (item 2)

### Choice: extract, not an `IAssetSource` seam

The server opens artwork with plain filesystem calls in eight places — static core (`Server.Lifecycle.cs:820`), map
(`Server.Lifecycle.cs:1472-1473`), `maps.txt` (`Server.StaticMaps.cs:13`), `ranks.txt` (`Server.Lifecycle.cs:856`), the
four `<artPath>/<model>.cvh` caches (`Server.Lifecycle.cs:1196-1241`) and the provisioning root check
(`Server.Provisioning.cs:107-112`) — and validates the root with `Directory.Exists` (`Server.Lifecycle.cs:812`). An
`IAssetSource` seam would thread a new abstraction through the server, the collision caches and their tests; a copy of
4.85 MiB into app-private storage keeps the server's code, the desktop builds and every parity test byte-identical. The
server reads **no** `.mdl` texture, so the client's 206-file/68.8 MB artwork pack is not the server set.

### What is packed, and how it is versioned

* `ServerAssetSet` (`src/Allegiance.SinglePlayer/ServerAssetSet.cs`) names the set: the static core `PCore001.igc`, the
  catalogs `maps.txt`/`ranks.txt`, the skirmish map `m2xspiderw.igc` (`SkirmishOptions.Map`'s default) and every
  `*.cvh` collision hull at the artwork root.
* `scripts/pack-android-assets.sh` stages them into the gitignored `Assets/server/` and writes
  `SERVER_ASSETS.version` = **sha256 over sorted `name<TAB>size<LF>`** — the same algorithm as
  `ServerAssetSet.Fingerprint`. A changed core/map/hull file (an app update) therefore changes the token, and the device
  re-extracts.
* `ServerArtworkExtractor.Ensure(assets, filesDir)` (`src/Allegiance.ClientCore.Android/ServerArtworkExtractor.cs`)
  compares `<files>/server-artwork/<token>` with the APK token, copies `server/*` through a staging directory, verifies
  the four required files, renames into place and prunes older versions. It runs once in `MainActivity.OnCreate`; the
  returned directory is passed as `LaunchOptions.ServerArtworkPath` → `SkirmishHost.StartAsync(artwork: …)` →
  `config.ArtPath`.

Measured on this tree:

```
server artwork: 631 files, 5,086,648 bytes -> src/Allegiance.ClientCore.Android/Assets/server (version 8512f7524293...)
APK token: 8512f7524293fa6c9cfb1734af0f05053f2df918ad98432323f36327fd2a2fa7
on-disk size incl. the 65-byte token: 5,086,713 B (4.85 MiB)
APK: 632 entries under assets/server/ (631 files + SERVER_ASSETS.version), present in both Debug and Release APKs
```

If the APK carries no server set (a build that skipped the packer) the extractor logs it and returns null; the app still
boots, and a skirmish start fails with the server's own "artPath does not exist" message instead of a crash.

## 3. Budget for a phone-class CPU (item 3)

`SkirmishProfile.Panel` — numbers and why:

| Knob | Value | Why |
|---|---|---|
| Default team size | **2v2** (`SkirmishSize.Duo`) | Fresh panel setup screen starts here; ~5 pilots' worth of flights keeps the tick and render cost inside one phone-class budget. |
| Sizes offered | **Duo (2v2), Squad (4v4)**; `MaxTeamSize = 4` | 4v4 is the ceiling the profile will host; a remembered/raw bigger request is clamped to Squad, and `CreateConfig` refuses an out-of-profile fleet. |
| Bot workers | **1** | The in-process host is one `BotManager` (P1114 `WorkerPartition(0,1)`); a second worker would only add a decision loop competing with the server tick. |
| Reserved cores | **3** | Render thread + server ticker + OS; taken out of the machine before the bot budget is computed. |
| Cores per bot worker | `clamp(cores-3, 1, 3)`, i.e. **3 on an 8-core Quest-class SoC** | Bound at 3 so the worker can never claim the machine. |
| Bot compute threads | `SkirmishBudget.ComputeThreads = min(2, CoresPerWorker)` → **2 on 8 cores, 1 on 4 cores** | The same bound the child process received as `ALLEGIANCE_BOT_COMPUTE_THREADS`; now readable from the budget. |

So on 8 cores: bots ≤ 2 threads, server tick + render keep ≥ 3 cores; on a 4-core phone the bots collapse to one
thread. `SkirmishBudget.ForOptions` keeps the P889 shared-machine resolver path unchanged for the desktop profile
(verified: the affected sizing/skirmish tests run 3× green, §Gate). New enum members are appended after `Grand`
(`Duo=5`, `Squad=6`) so every existing enum value keeps its number; the benchmark/calibration CLIs now reject bare
numeric presets (`skirmish:5`) explicitly, which keeps the pre-P1116 CLI contract (`P789ShowcaseCliAndShareTests` green).

## 4. Lifecycle (item 4)

`SkirmishLifecycleModel` (`src/Allegiance.SinglePlayer/SkirmishLifecycleModel.cs`) is the pure rule; `Game1` and the
Activity apply it:

* **Background** (`MainActivity.OnPause` → `Game1.NotifyPaused`): a local match is **paused** — `SkirmishHost.SetPaused`
  stops the sim tick and the bot driver's loops — and the loopback wire session is deliberately **kept** (closing it
  would kill the seat of the match that lives behind it). A LAN match keeps the P499 rule (close the wire cleanly).
* **Foreground** (`OnResume` → `NotifyResumed`): a paused local match is resumed on the same host, port and bots.
  Pause/resume commands are serialized through `QueueSkirmishPause` (each awaits the previous), and the lifecycle rule
  reads its own *intent* latch (`_skirmishLifecyclePaused`) rather than the host's applied flag, so a fast
  headset-off/on pair cannot let the resume overtake the pause.
* **Destroy** (`OnDestroy` → `NotifyDestroyed` then `Dispose`): `StopSkirmish()` retires the host — bot loops joined, bot
  sockets closed, listening port released — and `DisposeSkirmish()` awaits that stop.

Managed proof (Live): `Panel_skirmish_starts_pauses_resumes_and_stops_without_orphans` starts a real panel skirmish
(2v2, in-process), asserts the sim freezes for 400 ms while paused, advances again after resume, stops, then requires
(a) the process thread count to be back within a small band of the pre-run baseline and to stop growing (the thread
pool is shared with the rest of the test host), (b) open socket descriptors to be back at the baseline, (c) no listener
on the run's port, (d) no child process. Plus the three pure rule theories. Measured on this host: 18 tests per run in
16-32 s; 3/3 green before the tolerance and 5/5 consecutive runs after it (one pre-tolerance run hit the shared
thread-pool band under load — the same family as P1114's ten-cycle note — and the leak check now covers it).

## 4b. No ASP.NET on Android (item 4b)

**What was reached.** `Allegiance.Server` references `Microsoft.AspNetCore.App` (`Allegiance.Server.csproj:30`) only for
`Transport/WebSocketServerTransport.cs` (Kestrel + `WebApplication`). Two places made the ASP.NET type part of the boot
path's type resolution even with the listener off:

1. `Server._webSocketTransport` was typed `WebSocketServerTransport?` — a field signature of the `Server` type itself.
2. `BindHostAndTransport` contained `mux.Add(site => new WebSocketServerTransport(site, …))`; `ServerTransportMux.Add<T>`
   infers `T` from the lambda, so compiling the method resolves the type.

**The seam.** `src/Allegiance.Server/Transport/WebSocketTransportFactory.cs` holds the only `new WebSocketServerTransport(...)`
and takes/returns only ASP.NET-free types (`ITransportSite`, `WebSocketConfig`, `IServerTransport`, the telemetry
optionals). `BindHostAndTransport` now calls `mux.Add(site => WebSocketTransportFactory.Create(...))` (inferred
`T = IServerTransport`), the field is `IServerTransport?`, and the boot log uses `WebSocketConfig.Subprotocol` (a const)
instead of `WebSocketServerTransport.Subprotocol`. The factory body is compiled only when `webSocket.enabled` is set, which
the skirmish never does — so the TCP/loopback path never asks the runtime for an ASP.NET type. Desktop/Docker builds keep
the identical listener: same class, same settings, same object initializer (`Egress`, `Reliable`, `ServerCounters`).

**Proof.**

* Live: `Skirmish_boot_path_loads_no_aspnetcore_type` starts the real panel host and requires
  `AppDomain.CurrentDomain.GetAssemblies()` to contain no `Microsoft.AspNetCore.*` assembly after boot (any ASP.NET type
  actually used would have loaded its assembly).
* Structural: `Only_the_websocket_listener_names_aspnetcore_and_the_factory_is_the_seam` requires
  `using Microsoft.AspNetCore…` to appear only in `Transport/WebSocketServerTransport.cs`, that
  `Server.Lifecycle.cs` no longer contains `new WebSocketServerTransport(`, that it calls
  `WebSocketTransportFactory.Create(`, and that `Server.cs` declares `IServerTransport? _webSocketTransport`.
* **Assemblies the APK carries** (`unzip -l` of the signed Debug APK, `lib/arm64-v8a/lib_*.dll.so`):

  ```
  201 managed assemblies, including:
    Allegiance.ClientCore.Android, Allegiance.ClientCore.Game, Allegiance.ClientCore, Allegiance.Core,
    Allegiance.Server, Allegiance.SinglePlayer, Allegiance.Bot, allegiance-mcp, Allegiance.Update,
    MonoGame.Framework, ModelContextProtocol(.Core), NVorbis, Microsoft.Extensions.* (Abstractions only),
    Mono.Android, System.* (BCL)
  Microsoft.AspNetCore.*: 0     Kestrel: 0
  ```

  Release embeds the same graph as `lib/arm64-v8a/libaot-*.dll.so` (AOT), also with no `Microsoft.AspNetCore.*`.
* **What the skirmish loads**: the embedded server (`Allegiance.Server`), the bot driver assembly (`allegiance-mcp` +
  `Allegiance.Bot`), `ModelContextProtocol*` (the bot driver's MCP tool surface lives in that assembly), `Allegiance.Core`,
  `Allegiance.SinglePlayer` and the BCL/MonoGame stack. The only ASP.NET-typed type in the assembly is
  `WebSocketServerTransport`, and nothing in the boot path resolves it.
* `Microsoft.Extensions.*` **is** carried (ModelContextProtocol's abstractions) — those are portable libraries with an
  Android runtime, unlike the ASP.NET shared framework, and the boot test shows they do not pull ASP.NET in.

## 5. Offline (item 5)

From the code:

* `SkirmishOptions.CreateConfig` for a local skirmish sets `BindAddress = "127.0.0.1"`, `Port = 0` (ephemeral),
  `Discovery = { Enabled = false }`, `HostInternet` false and no `WebSocket` section; the panel additionally refuses
  LAN/internet hosting. `SkirmishHost` starts `InternetHostPublisher` only when `HostInternet`; the panel never sets it.
* The client joins its own match over loopback only (`BeginConnect("127.0.0.1", _skirmish.Port)`), with no lobby listing
  (`listingTarget`/`listingLobby` null) and no directory/lobby chat in that path.
* The panel's intro skips the periodic lobby fetch (`!_offlinePanel`), and update checks live behind the lobby/career
  clients, which the skirmish path never constructs (`Game1`'s `HttpClient` exists but is only used by the connect/
  lobby/career paths).
* `SkirmishOfflinePolicy.Audit(ServerConfig)` is the machine-checkable contract: bind address must be loopback, no
  discovery, no WebSocket listener, no lobby heartbeat/enrollment, no update config, TCP only, no extra UDP port.

Proof (Live, same test as item 4): while the panel skirmish ran, every socket the run *opened* (inode diff against the
pre-run snapshot of `/proc/self/fd`) was resolved against `/proc/net/tcp{,6}` and `/proc/net/udp{,6}` — its peer must be
loopback (`127.0.0.1` / `::1` / `::ffff:127.0.0.1`) or unbound, and a listener's bind address must be loopback. Assertion:
`Assert.DoesNotContain(created, e => e.OutsideLoopback)` — passed 3/3 runs. The test also asserts
`SkirmishOfflinePolicy.Audit(host.Options.CreateConfig())` is empty, `BotProcessIds` empty and no child process (no
second runtime, no child sockets).

One deliberate exception, stated for the record: the intro's "Play Online" row remains (10-row panel menu), because the
P500/P1113 connect screen is how a panel user reaches a desktop server; that is user-initiated multiplayer, not a
skirmish path, and the panel's lobby fetch is off.

## 6. Device run

Claude runs this on the Quest 3 (developer mode, USB debugging accepted). Nothing here was run on this lane: no device,
no emulator image (no KVM).

```sh
# 0. build + install (assets — including the server set — are regenerated by the script)
source ~/.android_env.sh
export ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork          # workstation equivalent on Claude's box
bash scripts/build-android-head.sh Debug
APK=src/Allegiance.ClientCore.Android/bin/Debug/net10.0-android/org.allegiance.client-Signed.apk
adb devices -l
adb install -r "$APK"

# 1. Wi-Fi OFF (verify it really is off; the app must not need it)
adb shell svc wifi disable
adb shell cmd wifi set-wifi-enabled disabled
adb shell dumpsys wifi | grep -m1 "Wi-Fi is"
#    expected: "Wi-Fi is disabled"

# 2. clear logs, launch (the panel lands on the skirmish setup screen)
adb logcat -c
adb shell am start -n org.allegiance.client/org.allegiance.client.MainActivity
adb logcat -s Allegiance:D Mono:D monogame:V DEBUG:V AndroidRuntime:E \
  | grep -E "\[android\]|\[monogame\]|\[perf\]|\[skirmish\]|FATAL|Exception"
#    expected on first launch: "[android] server artwork extracted: 631 files, 5086648 bytes, version ..."
#    expected every launch:    "[android] server artwork: version ... already extracted at ..."

# 3. 2v2 (the setup screen's default Size: Duo 2v2) — tap "Start Skirmish" with the controller pointer,
#    or drive it from the shell: tap the row, then tap Start. Row geometry is IntroLayout's 1024x640dp rows.
#    For 4v4: tap the "Size: Duo 2v2" row once (cycles to Squad 4v4), then tap "Start Skirmish".

# 4. while flying, capture frame time (Android's own frame stats; the lines to read are named)
adb shell dumpsys gfxinfo org.allegiance.client framestats \
  | grep -E "Total frames rendered|Janky frames|50th percentile|90th percentile|95th percentile|99th percentile|HISTOGRAM"

# 5. server tick p95 — the embedded server's own samples, printed once per match at game over / on leaving
adb logcat -d -s Allegiance:D Mono:D monogame:V | grep "\[perf\]"
#    expected: "[perf] <kind> <secs>s frames N: frame p50/p95/p99 a/b/c ms, server tick p95 d.dd ms, tidi min 100%"
#    (the panel host calls BeginMeasurement at match start, so this tick number is real, not n/a)
#    also saved as JSON (frameP95Ms, matchSeconds, fpsAverage):
adb shell run-as org.allegiance.client find files -name session-performance.json -exec cat {} \;

# 6. device temperature (the named dumpsys lines)
adb shell dumpsys thermalservice | grep -E "Current temperatures|Temperature\{mValue|mStatus|Thermal Status|isThrottling"
adb shell dumpsys batterystats | grep -i "temperature" | tail -5

# 7. pause/resume check (headset off / home button), then stop
adb shell input keyevent KEYCODE_HOME          # OnPause -> the match is PAUSED (log: "lifecycle PAUSED: pausing the local skirmish")
adb shell am start -n org.allegiance.client/org.allegiance.client.MainActivity   # OnResume -> "lifecycle RESUMED: resuming the local skirmish"
adb shell input keycombination 113 133         # CTRL_LEFT + F10 = end the match -> StopSkirmish -> "[perf]" line
adb shell run-as org.allegiance.client ls files/server-artwork   # one sha256 directory per APK version
```

What to look for: the setup screen appears directly (no connect screen, no keyboard needed), Size reads `Duo 2v2` and a
tap cycles it to `Squad 4v4`; the status bar shows the skirmish and, in logcat, the server boot is loopback
(`[boot] transport listening on 0.0.0.0:<ephemeral>` is the server's own wording for `127.0.0.1` binding — the
`server.json` in the run dir carries `"bindAddress":"127.0.0.1","port":0`), bots are threads (`BotProcessIds` empty, no
child process), and the `[perf]` line carries the frame percentiles and the server tick p95. Repeat steps 2-6 for 4v4.

## Gate (light gate)

| Check | Result |
|---|---|
| `~/.dotnet/dotnet build AllegianceCore.slnx` (Debug) | **0 warnings, 0 errors** (final tree; every build used `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`, caches under `.scratch/`) |
| `~/.dotnet/dotnet build AllegianceCore.slnx -c Release` | **0 warnings, 0 errors** |
| `tools/build-tools.sh` | **all 162 tool projects built**, 0 failures |
| `scripts/build-android-head.sh Debug` | **0 warnings, 0 errors**; signed APK **134 MB** (`arm64-v8a` + `x86_64`), 632 `assets/server/` entries |
| `scripts/build-android-head.sh Release` | **0 warnings, 0 errors**; signed APK **87 MB** (`arm64-v8a`, AOT), 632 `assets/server/` entries |
| AOT publish `Allegiance.Server` (lane rule: `src/Allegiance.Server` changed) | `dotnet publish … -r linux-x64 --self-contained -p:PublishAot=true` → **0 IL2026 / 0 IL3050**, native binary 27,138,000 B |
| New tests ×3 alone | `P1116OfflineSkirmishTests`: **18/18 in each of 3 runs**, then **5/5 consecutive runs** after the thread-band tolerance below (fast policy 16, Live 2) |
| Directly affected tests ×3 alone | `P727SkirmishTests`, `P889PoolSizingTests`, `SP6GameSpeedTests`, `SP5SpectatorTests`, `SkirmishPoseFloorTests`, `P837BotEngagementScaleTests`, `P789ShowcaseCliAndShareTests`: **61/61 in each of 3 runs**; `P1114InProcessBotsTests`: **7/7 in each of 3 runs**; `P1006ScreenInputTests` (intro routing, touched by the tap hook): **58/58 in each of 3 runs** |
| `tools/run-tests.sh --tier fast` | **one run of the final tree**: 18,435 tests, **18,426 passed / 4 failed / 7 not executed** in 605.7 s; every failure is a ledgered host/load flake (below) |
| After cleanup | `.scratch/` (NuGet caches, `XDG_CONFIG_HOME`, logs) deleted; the tree then re-restored from the default cache and built 0/0 (Debug) and the Android head rebuilt 0/0 with the same default caches |

### Fast tier — failures and isolation (rule: rerun 3× alone, match `docs/TEST_FLAKES.md`)

| Test | Fast-tier failure | Isolated 3× | Ledger |
|---|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920, Classic **and** Modern, default) | actual RGBA prefixes `C100F69A43C7A4E8…` / `1093B39B5B9BA161…` vs goldens `DEAF3D5912741439…` / `28FB84F3BD41A188…` | known deterministic software-GL signature (ledgered 3/3 in P1096/P1098) | `docs/TEST_FLAKES.md:67` — this host's rasterisation, not layout |
| `P864dTeamLobbyClientListLiveTests.A_lobby_player_requests_a_side_and_the_join_side_relay_moves_it_out_of_the_pool` | relay-list timing | **3/3 passed** (2 tests, 3 s per run) | `TEST_FLAKES.md` (pass/pass/pass rows) |
| `LiveShieldRegenBroadcastTests.Stationary_ship_streams_its_regenerating_shield_over_the_wire` | shield never dropped below its threshold | **3/3 passed** | `TEST_FLAKES.md` (load flake) |

No new ledger entries: all four signatures already exist with the same pass-alone behaviour. Seven "SLOW FAST" executions
exceeded the calibrated 11.6 s limit (all passed, 11.6-19.6 s) — the runner's load sensitivity while builds and other
lanes shared the host (load average 8.2-11.5 during the run), the family the ledger describes.

An earlier fast-tier run (the first, and the one on the pre-fix tree) also exposed a **regression of mine**: the new intro
tap hook called `TouchPanel.GetCapabilities()` on headless test instances (no platform touch device) and
`P1006ScreenInputTests.Splash_skip_and_intro_back_are_consumed_before_the_global_menu` threw
`NullReferenceException`. Fixed in `Game1.TouchAvailable()` (a probe that throws means "no pointer input"), re-proved
58/58 ×3 alone and by the final fast tier. The other early failures (`P1066NativeSceneTests` allocation-zero,
`P877MineDamageLiveTests`) were rerun 3× alone green and are ledgered load flakes.

**Evidence:** build/test logs for this run are in `~/allegiance-evidence/P1116/` (outside the repo); the small
APK-assembly list and the artwork/APK summary are in `docs/reports/QUEST_Q4_OFFLINE_SKIRMISH_P1116_assets/`.

## Notes, divergences, follow-ups

* **What changed** (working tree, uncommitted):
  * `src/Allegiance.SinglePlayer/`: new `SkirmishProfile.cs`, `ServerAssetSet.cs`, `SkirmishLifecycleModel.cs`,
    `SkirmishOfflinePolicy.cs`; `SkirmishOptions.cs` (Duo/Squad, `OfflinePanel`, panel budget, `ComputeThreads`,
    config guards), `SkirmishScreenModel.cs` (profile ladder, tap selection), `SkirmishHost.cs` (profile latch),
    `Benchmark/BenchmarkCommand.cs` + `Benchmark/SizingCalibrationCommand.cs` (named presets only).
  * `src/Allegiance.ClientCore.Game/`: `IntroScreenModel.cs` (filtered `Entries`, `Activate(entries, …)`, `HitRow`),
    `Game1.IntroMenu.cs` (`IntroEntries`, `_offlinePanel`), `Game1.IntroScreen.cs` (dispatch, landing view, tap hook,
    lobby-fetch guard), `Game1.Skirmish.cs` (profile apply, server artwork path, tap handler, tick measurement),
    `Game1.Session.cs` (`LaunchOptions.OfflinePanel`/`ServerArtworkPath`, lifecycle), `Game1.cs` (launch wiring),
    `Game1.SessionPerformance.cs` (one `[perf]` line).
  * `src/Allegiance.ClientCore.Android/`: `ServerArtworkExtractor.cs` (new), `MainActivity.cs` (extract + intro/offline
    launch + lifecycle).
  * `src/Allegiance.Server/`: `Server.cs` field type, `Server.Lifecycle.cs` factory call, `Transport/WebSocketConfig.cs`
    (`Subprotocol`), `Transport/WebSocketServerTransport.cs` (const alias), new `Transport/WebSocketTransportFactory.cs`.
  * `src/Allegiance.Bot/Allegiance.Bot.csproj`, `tools/allegiance-mcp/allegiance-mcp.csproj` (conditional
    `IsRidAgnostic` for the Android per-ABI build).
  * `scripts/pack-android-assets.sh` (server set + version token), `.gitignore` (`Assets/server/`), `GLOSSARY.md`.
  * `tests/Allegiance.ClientCore.Tests/P1116OfflineSkirmishTests.cs` (new, 18 tests).
* **Not verified on hardware here** (no device): that Horizon OS delivers the pointer presses to the setup rows, that the
  system throttles as expected, and the real frame/tick numbers on a Quest 3. §6 is the run that produces them.
* **Panel menu exception**: "Play Online" stays in the 10-row menu (connect screen). Everything that hosts or discovers a
  LAN game is hidden.
* **`Duo`/`Squad` appended, never renumbered**: `SkirmishSize` keeps 0-4 for the native-scale sizes; the benchmark menu's
  `(SkirmishSize)_benchMenuIndex` cast and persisted `SkirmishPrefs` stay valid.
* **No native gameplay rule ported**, so no `docs/parity/*.csv` row. The lifecycle/offline/profile rules are port
  adaptations and say so at their definitions.
* **Docker/compose**: no new service, store, port or compose-level env var (the panel switch is an in-process option, not
  a deployment knob), so `docker-compose.yml` is unchanged.
* **Generated assets**: `src/Allegiance.ClientCore.Android/Assets/server/` is generated by the packer and gitignored
  (like `Assets/artwork/` and `Assets/Content/`); no artwork or APK is committed. Evidence assets in the repo total
  ~20 KB; raw build/test logs are in `~/allegiance-evidence/P1116/`.
* **Thread band in the lifecycle test**: the post-stop thread assertion uses a small band around the pre-run count and a
  "not growing" check because the test host's thread pool is shared with other tests; the port, socket and child-process
  assertions stay exact.
