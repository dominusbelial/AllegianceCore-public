# QUEST Q1 — revive the Android head and package it for Meta Quest as a 2-D panel app

Date: 2026-11-29
Repo: worktree `wt-p1113` of AllegianceCore (branch `hermes/p1113`, base master `a13391a9f`), left in the working tree.
Scope: Q1 only — build again, Quest 2-D panel packaging, input reachability, unit proof, device hand-off.
Out of scope (per brief): VR/OpenXR, offline skirmish, bots, perf tuning, store submission/signing, new input
schemes, adding the head to `AllegianceCore.slnx`.

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 0 | Toolchain in user space (no sudo) | done | §1: .NET 10.0.404 + android workload 36.1.118, JDK 17.0.21.1+2, cmdline-tools 11076708, platforms 35/36, build-tools 35/36, platform-tools 37.0.3, `~/.android_env.sh`; `scripts/build-android-head.sh` runs with it | 12 min |
| 1 | Android head builds again, 0 warn / 0 err, signed arm64 debug APK | done | §2: two breaks + fixes; `scripts/build-android-head.sh Debug` 0/0 → 129 MB APK with `arm64-v8a` + `x86_64` | 11 min |
| 2 | Quest 2-D panel packaging | done | §3: 2D panel category, supported devices, `<layout>` panel size, landscape, arm64-only Release / x64 kept in Debug, id unchanged; every entry cited to Meta docs; `aapt2` dump in §3 | 14 min |
| 3 | Input on the Quest panel (touch + HID gamepad + connect screen) | done | §4: the pointer path was **not** reachable on a Quest (touchscreen-only probe) — fixed behind a pure seam + manifest features; HID gamepad path confirmed reachable; connect screen pointer + system keyboard confirmed usable | 14 min |
| 4 | Unit proof in the fast tier, SDK-free | done | §5: 11 new tests (4 pointer-availability + 7 packaging guards) 3× alone green, 40/40 directly affected existing tests 3× alone, three fast-tier runs (§7); no test needs the SDK | 10 min |
| 5 | Device-run hand-off | done | §6: exact build / install / launch / logcat / screencap commands | 8 min |

Total hands-on time: ~70 min plus the gate runs (builds, three full fast tiers ~10 min each, isolated flake reruns).
Started 19:20; gate and cleanup finished at ~20:50 — inside the 3-hour cap.

## 1. Toolchain (user space, no sudo)

The lane had **no** Android toolchain (no `java`, no `~/Android`, no `android` workload — verified before starting).

| Component | Version installed | Command (home paths as `~`) |
|---|---|---|
| .NET SDK (user-installed) | `10.0.404` (already present at `~/.dotnet/dotnet`) | — |
| `android` workload | `36.1.118/10.0.100` (SDK band 10.0.400) | `~/.dotnet/dotnet workload install android` |
| JDK | Microsoft OpenJDK `17.0.21.1+2` LTS | `curl -sSL -o cmdtools/../jdk17.tar.gz https://aka.ms/download-jdk/microsoft-jdk-17-linux-x64.tar.gz && tar xzf jdk17.tar.gz -C ~` (extracts to `~/jdk-17.0.21.1+2`) |
| Android cmdline-tools | build `11076708` (sdkmanager `12.0`) | `curl -sSL -o cmdtools.zip https://dl.google.com/android/repository/commandlinetools-linux-11076708_latest.zip && unzip -q cmdtools.zip -d ~/Android/Sdk/cmdline-tools/tmp && mv ~/Android/Sdk/cmdline-tools/tmp/cmdline-tools ~/Android/Sdk/cmdline-tools/latest` |
| Licences | all accepted non-interactively | `yes \| sdkmanager --licenses` |
| Android platforms | `platforms;android-35` (rev 2), `platforms;android-36` (rev 2) | `sdkmanager --install "platforms;android-35" "platforms;android-36"` |
| build-tools | `35.0.0`, `36.0.0` | `sdkmanager --install "build-tools;35.0.0" "build-tools;36.0.0"` |
| platform-tools | `37.0.3` (`adb 1.0.41`) | `sdkmanager --install "platform-tools"` |

No emulator image installed (lane has no KVM), no sudo, nothing outside `~/.dotnet`, `~/Android`, `~/jdk-*` and the
worktree's `.scratch/`. `~/.android_env.sh` (written by the lane, sourced by `scripts/build-android-head.sh`):

```sh
export JAVA_HOME="$HOME/jdk-17.0.21.1+2"
export ANDROID_HOME="$HOME/Android/Sdk"
export ANDROID_SDK_ROOT="$ANDROID_HOME"
export PATH="$JAVA_HOME/bin:$ANDROID_HOME/cmdline-tools/latest/bin:$ANDROID_HOME/platform-tools:$PATH"
```

Downloads (cmdtools 153,607,504 B, JDK 21,819,392 B) and all package downloads were public
(`dl.google.com`, `aka.ms`, NuGet). No human/licence step was needed.

Build environment, per the gate: `XDG_CONFIG_HOME` and `NUGET_PACKAGES` pointed inside `.scratch/`; every build used
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` (lane rule 2026-11-09). `.scratch/` was
deleted at the end (lane rule); the tree then re-restored from `~/.nuget/packages` and built 0/0, and the Android head
rebuilt 0/0 with the default caches.

### Asset corpus instead of the old machine's artwork path

`scripts/pack-android-assets.sh` read the artwork root recorded in `docs/reports/P498_ARTWORK_MANIFEST.json`
(`~/Development/Artwork`, this lane's corpus is `/srv/corpus/Artwork`). The packer now prefers
`$ALLEGIANCE_ARTWORK_PATH` (exported by `local.env` on this lane) and fails loudly if any manifest file is missing,
instead of silently packing a partial APK. No committed path changed.

## 2. Build again — what broke and the fix

The head compiled against the shared library unchanged for the first build attempt except for the two graph-level
breaks below (two months of shared-library changes had moved the dependency graph under it, not its API surface).

1. **NETSDK1150 — self-contained app referencing a console exe.** The shared `Game1` grew an embedded single-player
   host after P499: `Allegiance.ClientCore.Game → Allegiance.SinglePlayer → Allegiance.Server` (an `Exe`). An Android
   application is always a self-contained executable, so the SDK refused the reference.
   *Fix:* `ValidateExecutableReferencesMatchSelfContained=false` on the head (the diagnostic's documented opt-out —
   the head consumes the server for its types only and never launches a server executable).
2. **NETSDK1047 — a RID leaking into the server.** The SDK treats every `Exe` as RID-specific
   (`IsRidAgnostic=false`, `Microsoft.NET.Sdk.targets:121`), so the Android SDK's per-ABI inner builds
   (`android-arm64`, `android-x64`) pushed their `RuntimeIdentifier` **and** `SelfContained` into
   `Allegiance.Server`, whose assets file has no `net10.0/android-*` target (and which cannot target Android:
   `Microsoft.AspNetCore.App` has no Android runtime pack — declaring Android RIDs for it just moves the error to
   NETSDK1082).
   *Fix:* `<IsRidAgnostic Condition="'$(_ComputeFilesToPublishForRuntimeIdentifiers)' == 'true'">true</IsRidAgnostic>`
   in `Allegiance.Server.csproj`. That property is exactly what the Android SDK sets for its per-ABI inner build
   (`Microsoft.Android.Sdk.AssemblyResolution.targets:83`), so **only** the Android ABI build treats the server as a
   RID-agnostic reference (net10.0, framework-dependent — how the head consumes it). Every other path (Dockerfile,
   AOT publish, the desktop player bundle) leaves the property unset and keeps the RID + self-contained flow that
   ships the embedded host's own `Microsoft.AspNetCore.*` assemblies.

   Why not the simple `IsRidAgnostic=true`? It breaks the desktop bundle: `packaging/package.py` publishes the head
   self-contained, and a RID-agnostic server then fails that publish with NETSDK1150 (and would drop the 34
   `Microsoft.AspNetCore.*` assemblies the bundle carries). Measured: with the conditional fix, the desktop bundle
   publish for `linux-x64` produces **992 files, `diff` of the file list empty, and identical SHA-256 for
   `Allegiance.Server.dll`, `Allegiance.SinglePlayer.dll`, `Allegiance.ClientCore.Game.dll` and `Allegiance.Core.dll`
   versus a publish from the tree without the `Server.csproj` change** (evidence:
   `~/allegiance-evidence/P1113/desktop-bundle-parity.txt`, logs `pub-base.log`/`pub-mod.log`).

No other break appeared: `dotnet build src/Allegiance.ClientCore.Android/... -c Debug` is **0 warnings / 0 errors**, and
`scripts/build-android-head.sh Debug` produces `org.allegiance.client-Signed.apk`.

Shared-source changes (both provably behaviour-neutral for the desktop/browser heads):
- `Allegiance.Server.csproj`: a **conditional** `IsRidAgnostic` (only when `_ComputeFilesToPublishForRuntimeIdentifiers`
  is set, i.e. inside the Android per-ABI build) — build-graph metadata only, no runtime code; the desktop bundle
  publish output is identical (§ above).
- `Game1.Touch.cs` + new `Flight/TouchAvailability.cs`: the pointer-availability seam (§4). DesktopGL/browser pass
  `platformIsAndroid=false`, so `TouchAvailable()` returns exactly the old capability answer; the touch path is
  otherwise untouched. Proven by the full desktop/browser test suites (§5) and by the two new policy tests.

## 3. Quest packaging (2-D panel app)

Application id unchanged: `org.allegiance.client`. No `com.oculus.intent.category.VR` anywhere (that is Q4).

| Manifest entry | Where | Why / Meta citation |
|---|---|---|
| `<category android:name="com.oculus.intent.category.2D" />` on the launcher `MAIN`/`DEFAULT`/`LAUNCHER` filter | `MainActivity.cs` `[IntentFilter]` | The documented identifier of a **panel** activity vs. an immersive one: "use `com.oculus.intent.category.2D` for panel activities and `com.oculus.intent.category.VR` for immersive activities" — Meta, *Hybrid apps overview* (developers.meta.com/vr/documentation/spatial-sdk/hybrid-apps-overview/) |
| `android:screenOrientation="landscape"` (already set by `[Activity(ScreenOrientation = Landscape)]`) | generated activity | "landscape is recommended" for panel activities — same *Hybrid apps overview*; landscape is the required orientation for immersive apps on *Mobile Native Manifest* |
| `<meta-data android:name="com.oculus.supportedDevices" android:value="quest2\|questpro\|quest3\|quest3s" />` | `Properties/AndroidManifest.xml` | Lets Horizon OS list and run the app natively for those headsets (otherwise compatibility mode): Meta, *Create a new app → Manifest requirements* (developers.meta.com/vr/documentation/android-apps/create-app/#manifest-requirements) and *Mobile Native Manifest → Add Supported Devices* |
| `<layout android:defaultWidth="1024dp" android:defaultHeight="640dp" android:minWidth="360dp" android:minHeight="500dp" />` inside the launching `<activity>` | `Properties/QuestPanelOverlay.xml` (manifest overlay) | "Default window size … Initial size of your resizable app window" (1024×640dp documented default; 360×500dp the optional floor) — Meta, *Create a new app → Manifest requirements*; overlay because the element has no .NET Android attribute and a hand-written `<activity>` in the source manifest replaces the generated node (verified — it dropped the intent filter, so the overlay route is used) |
| `<uses-feature android:name="android.hardware.vr.headtracking" android:required="false" android:version="1" />` | manifest | Panel (2D) apps "do not require 6DoF hardware. Either omit this element, or set `android:required="false"`" — Meta, *Application Manifests for Release Builds* |
| `<uses-feature android:name="android.hardware.touchscreen" android:required="false" />`, `android.hardware.faketouch` optional | manifest | Without it the app inherits Android's default "requires a touchscreen", which a headset does not satisfy; `faketouch` is Android's documented class for pointer-driven devices ("a mouse or remote control might drive an on-screen cursor") — Android `<uses-feature>` reference |
| `android:exported="true"`, single `MAIN`/`DEFAULT`/`LAUNCHER` filter | `[Activity]` / `[IntentFilter]` | Required for a launcher activity on Android 12+: Meta, *Create a new app* example manifest (`android:exported="true"`) |
| arm64-only **Release** / `android-arm64;android-x64` **Debug** | csproj `RuntimeIdentifiers` (per `$(Configuration)`) | Quest 3 is arm64; the x64 emulator stays available only in the debug configuration (P499's build-proof path) |

Verification of the packaged result (from the signed APK, `aapt2 dump xmltree`):

```
E: manifest  package="org.allegiance.client"  (compileSdkVersion=36, minSdkVersion=24, targetSdkVersion=36)
  E: uses-feature  android:name="android.hardware.touchscreen" required=false
  E: uses-feature  android:name="android.hardware.faketouch"    required=false
  E: uses-feature  android:name="android.hardware.vr.headtracking" required=false version=1
  E: application
    E: activity  android:name="org.allegiance.client.MainActivity"
                 screenOrientation=0 (landscape) exported=true
      E: layout  defaultWidth=1024dp defaultHeight=640dp minWidth=360dp minHeight=500dp
      E: intent-filter
        E: action   android.intent.action.MAIN
        E: category android.intent.category.DEFAULT
        E: category android.intent.category.LAUNCHER
        E: category com.oculus.intent.category.2D
    E: meta-data android:name="com.oculus.supportedDevices" value="quest2|questpro|quest3|quest3s"
```

`aapt2 dump badging` on the same (debug) APK:

```
package: name='org.allegiance.client' versionCode='1' versionName='0.1.0' compileSdkVersion='36'
targetSdkVersion:'36'
launchable-activity: name='org.allegiance.client.MainActivity'  label='Allegiance'
  uses-feature-not-required: name='android.hardware.faketouch'
  uses-feature-not-required: name='android.hardware.gamepad'
  uses-feature-not-required: name='android.hardware.touchscreen'
  uses-feature-not-required: name='android.hardware.vr.headtracking' version='1'
native-code: 'arm64-v8a' 'x86_64'      (Release build: 'arm64-v8a' only)
```

Panel size is declared, not guessed: Horizon OS opens the app in a 1024×640dp panel (resizable down to 360×500dp).
The activity got a stable Java name (`[Register("org.allegiance.client.MainActivity")]`; it used to be the generated
`crc64…MainActivity`) so the overlay can key onto it — and so the `am start` command in §6 is stable.

## 4. Input on the Quest panel

Two reachability questions were checked from the code, and one real break was found.

### 4.1 Pointer (controller) → P501 touch path: was NOT reachable on a Quest; fixed

`TouchPanel.GetCapabilities().IsConnected` on Android is
`PackageManager.hasSystemFeature("android.hardware.touchscreen")` (MonoGame 3.8.5.1
`Input/Touch/TouchPanelCapabilities.cs`, `#elif ANDROID`). A Quest 3 has **no touchscreen**; on a 2-D panel the
controller is a pointer, which Horizon OS delivers as ordinary Android pointer/motion events — the `faketouch` device
class ("touch emulation … a mouse or remote control might drive an on-screen cursor"). So `TouchAvailable()` returned
**false** on the target device and P501's entire touch flight path (sticks, action buttons, the overlay) was hidden
there, while the raw events were in fact arriving: `Platform/Android/AndroidGamePlatform.cs:90` sets
`GameView.TouchEnabled = true` unconditionally, `Platform/Android/MonoGameAndroidGameView.cs:141-145` (`OnTouch`)
forwards every event, and `Platform/Android/Input/Touch/AndroidTouchEventManager.cs:26-51` pushes each `MotionEvent`
into `TouchPanel` without consulting the device's feature list or the event source.

Fix, behind a pure seam: new `Flight/TouchAvailability.IsPointerInputAvailable(platformReportsTouchscreen,
platformIsAndroid) = platformReportsTouchscreen || platformIsAndroid`, used by `Game1.TouchAvailable()`. DesktopGL and
browser pass `false` for Android, so their behaviour is byte-identical (the tests below prove the policy, the suites
prove the heads). The manifest also declares touchscreen/faketouch as not required (§3).

Reachability now, by code path:
- pointer tap → `MonoGameAndroidGameView.OnTouch` → `AndroidTouchEventManager` → `TouchPanel` (all MotionEvents, any
  source — mouse-sourced pointer events included) → `TouchPanel.GetState()` in `Game1.Touch.cs` / `Game1.ConnectScreen.cs`.
- `TouchAvailable()` = true on Android → `ApplyTouchFlight` and `DrawTouchOverlay` run (precedence unchanged:
  active gamepad → touch → keyboard).

### 4.2 HID gamepad → P499/P501 gamepad path: reachable

- Buttons: `Platform/Android/MonoGameAndroidGameView.cs:1168-1206` `OnKeyDown/OnKeyUp` → `IsGamePad(device)`
  (`MonoGameAndroidGameView.cs:1150-1157`: source `GAMEPAD|JOYSTICK` **and** non-zero vendor/product — a real Bluetooth
  HID pad has both) → `GamePad.OnKeyDown`.
- Sticks/triggers/hat: `MonoGameAndroidGameView.cs:1209-1215` `OnGenericMotionEvent` → `GamePad.OnGenericMotionEvent`
  (`Platform/Input/GamePad.Android.cs:281-337`: `Axis.X/Y`, `Z/Rz`, `Brake/Gas`, `HatX/HatY`) — an analog pad's
  sticks arrive as motion events, not as keys.
- `GamePad.Android.cs:38` sets `capabilities.IsConnected = true` when a pad connects, which is what
  `ApplyGamePadFlight` (`!gp.IsConnected`) and `HandleConnectGamepad` gate on.
- No runtime permission is needed for HID input on Android 7+ (manifest note P499).

### 4.3 Connect screen (P500) with a pointer and the system keyboard: usable

- **Pointer:** `Game1.ConnectScreen.HandleConnectTouch()` reads `TouchPanel.GetState()` and acts on
  `TouchLocationState.Released` over the exact rects drawn (`ConnectScreenLayout.RowRect`, `ComputeButtons`), so a tap
  on a server row selects it and a tap on CONNECT/ADD/EDIT/DEL/NAME/LOBBY runs that action. The handler is gated only
  on "a connect store exists" (the Android head supplies one), not on `TouchAvailable()`, so it worked even before the
  fix — and it now runs on the Quest pointer for the same reason as §4.1.
- **System keyboard:** the head passes `TextPrompt = null`, so `Game1` uses MonoGame's default `KeyboardInput.Show(...)`;
  MonoGame 3.8.5.1's Android implementation (`Platform/Input/KeyboardInput.Android.cs`) creates an `AlertDialog` with an
  `EditText` and shows it — an `EditText` gaining focus raises Horizon OS's system keyboard. Nothing to add for Q1.
- **Also reachable:** gamepad navigation (`HandleConnectGamepad`: A connect, Y add, X edit) and the DPAD/Enter keys
  routed by `MainActivity.DispatchKeyEvent` (P501's virtual-keyboard fix, still in place — it reflects the
  `internal static bool Keyboard.KeyDown/KeyUp(Keycode)` at `Platform/Android/Input/Keyboard.cs:18,30`, so the
  internal members it targets still exist in the 3.8.5.1 package).

No new input scheme was added — one capability decision was corrected.

## 5. Unit proof (fast tier, no Android SDK)

New tests, all pure/managed and SDK-free:

- `tests/Allegiance.ClientCore.MonoGame.Tests/TouchAvailabilityTests.cs` — 4 cases: phone with a touchscreen keeps the
  P501 path; **Quest panel without a touchscreen still has the pointer path** (the headline failing-first case);
  desktop with/without a touchscreen keeps the exact capability answer.
- `tests/Allegiance.ClientCore.MonoGame.Tests/QuestPanelPackagingTests.cs` — 7 cases reading the head's committed
  project/manifest sources: application id unchanged, `supportedDevices`, panel class (`headtracking required=false`,
  no VR category), touchscreen/faketouch optional, `<layout>` default 1024×640dp + floor 360×500dp,
  activity is a landscape 2-D panel launcher with the documented Java name, Release arm64-only / Debug arm64+x64.

Results (full detail in §7):

```
--filter TouchAvailabilityTests|QuestPanelPackagingTests
Passed: 11, Failed: 0   (34 ms)   ×3 consecutive runs
tools/run-tests.sh --tier fast     → see §7
```

Existing Android-head tests: there is no separate Android test project (the head is outside the solution by design),
and the P499–P501 seams it uses are the shared pure modules already covered by `TouchFlightInputTests`,
`GamePadFlightRolesTests`, `ConnectScreenLayoutTests`, `ConnectProfileTests` in
`Allegiance.ClientCore.MonoGame.Tests` — those run in the fast tier too and were unaffected.

**Tests that need the Android SDK and are skipped cleanly:** none exist in the repo, and none were added. The head's
build itself (`scripts/build-android-head.sh`) is the only SDK-dependent step; it is not a test and is not in the fast
tier. The two new test classes read committed files only, so they pass on a machine with no SDK/JDK at all.

## 6. Device run (Claude runs this on the Quest; not run here)

All from the repository root; the Quest must be in developer mode with USB debugging accepted.

```sh
# 0. toolchain (already on the lane; on Claude's workstation set the same vars)
source ~/.android_env.sh

# 1. build the arm64 debug APK (assets are regenerated by the script)
export ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork          # this lane; Claude uses the workstation path
bash scripts/build-android-head.sh Debug
APK=src/Allegiance.ClientCore.Android/bin/Debug/net10.0-android/org.allegiance.client-Signed.apk

# 2. verify the device and install (replace with -r on re-install)
adb devices -l
adb install -r "$APK"

# 3. launch the panel activity (package/activity are stable, see §3)
adb shell am start -n org.allegiance.client/org.allegiance.client.MainActivity

# 4. logcat: the head logs every lifecycle/connect/input decision under [android] / [monogame]
adb logcat -c
adb logcat -s Allegiance:D Mono:D monogame:V AndroidRuntime:E DEBUG:V | grep -iE "android|monogame|connect|touch|pad|logon|join|FATAL|Exception"

# 5. screenshot the panel (PNG straight to the workstation)
adb exec-out screencap -p > quest_q1_panel.png

# 6. the loopback server Claude uses for the connect test (on the workstation)
#    dotnet run --project src/Allegiance.Server -- --config server.example.json   (or the usual dev-stack server)
#    then point the in-app connect screen at the workstation's address, or:
adb reverse tcp:2326 tcp:2326      # phone's 127.0.0.1:2326 -> workstation, only if the panel dials loopback
```

What to look for on the headset: the app opens as a flat panel (~1024×640dp), the connect screen lists the saved
server, a controller pointer tap selects a row and CONNECT joins, the server log shows `peer N 'android' joined` →
`logon validated` → auto-seat, and `adb logcat` shows `[android] connect screen: … saved server(s)` and
`[monogame] logged on`. With a paired Bluetooth pad, the flight sticks/buttons work; without one, the P501 touch
overlay is drawn on the panel and its sticks are draggable with the pointer.

If `adb logcat` shows no `[android]` line at all, the activity did not start — check
`adb shell pm list packages | grep allegiance` and the exact `am start` component name.

## 7. Gate results

| Gate step | Result |
|---|---|
| `~/.dotnet/dotnet build AllegianceCore.slnx` (Debug) | **0 warnings, 0 errors** (47.5 s full; 17.7 s incremental after the last change) |
| `~/.dotnet/dotnet build AllegianceCore.slnx -c Release` | **0 warnings, 0 errors** (56.9 s full; 25.7 s incremental) |
| `tools/build-tools.sh` | **all 161 tool projects built**, 0 failures |
| `scripts/build-android-head.sh Debug` | **0 warnings, 0 errors**; signed APK 129 MB, `arm64-v8a` + `x86_64`, 206 artwork + 709 Content assets |
| Android head `-c Release` | **0 warnings, 0 errors**; signed APK 84 MB, `arm64-v8a` only |
| AOT publish of the server (lane rule: `Allegiance.Server.csproj` touched) | `dotnet publish src/Allegiance.Server … -r linux-x64 -p:PublishAot=true` → **0 IL2026 / 0 IL3050**, native binary 27,138,000 B |
| New tests ×3 alone | `TouchAvailabilityTests` + `QuestPanelPackagingTests`: **11/11 passed in each of 3 runs** |
| Directly affected existing tests ×3 alone | `TouchFlightInputTests|GamePadFlightRolesTests|ConnectScreenLayoutTests|ConnectProfileTests`: **40/40 passed in each of 3 runs** |
| `tools/run-tests.sh --tier fast` | **3 runs** (see below); the final run: Browser 52/52, Game.Browser 333/333, Update 55/55, Lobby 327/327, ClientCore 2630/2633, MonoGame 6125/6131 (+4 skipped), Core 6867/6888 (+3 skipped) |

**Fast tier — three runs of this change** (16,419 fast tests; runs 1–2 were taken before the last `Server.csproj`
tweak, which only changes the Android per-ABI reference graph and cannot affect these suites; run 3 is the final
tree). Every failure below is a documented host/load flake, re-run 3× in isolation:

| Run | Result | Failures (all pre-existing / host) |
|---|---|---|
| 1 | FAIL | `P1091HudOverlapTests…(1920, Classic\|Modern, default)` ×2 (software-GL hash baseline, ledgered in P1096/P1098); `LivePositionRequestTests.Empty_side_request_auto_accepts` (ledgered, load) |
| 2 | FAIL | `P1091…` ×2; `ThreePeerSeededSessionTests.SeedThreePeers…` (ledgered logon-drain order); `P477E2eMiningRateDevLiveTests…` + `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` (ledgered live-wire) |
| 3 (final tree) | FAIL | `P1091…` ×2; `DeadLatchRespawnLiveTests.Remote_client_sees_victim_again_after_death_and_respawn`; `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` |

Isolation reruns (rule: fails once, passes 3/3 alone = load flake; fails 3/3 = mine to fix):

| Test | Isolated 3× |
|---|---|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (whole class) | **3/3 runs: 2 failed, 19 passed** — deterministic software-GL values, identical to the ledgered `C100F69A43C7A4E8` / `1093B39B5B9BA161` prefixes vs the goldens `DEAF3D5912741439` / `28FB84F3BD41A188` |
| `LivePositionRequestTests.Empty_side_request_auto_accepts` | **3/3 passed** (374/347/355 ms) — ledgered |
| `ThreePeerSeededSessionTests.SeedThreePeers_TwoSameSide_OneCrossSide_DeterministicVisibility` | **3/3 passed** — ledgered logon-drain order |
| `P477E2eMiningRateDevLiveTests.Completing_dev_145_raises_real_mining_accrual` + `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | **3/3 passed** (2 tests each run) — ledgered |
| `DeadLatchRespawnLiveTests.Remote_client_sees_victim_again_after_death_and_respawn` | **3/3 passed** — ledgered |

None of these touch the input seams or the head; each failure signature matches an existing `docs/TEST_FLAKES.md` row, so
no new ledger entries were added. Four to six "SLOW FAST" executions per run exceeded the calibrated 10 s limit (all
passed, 11.9–26.1 s) — the runner's load-sensitivity while builds/other lanes shared the host, same family the ledger
describes.

**Evidence:** logs, APK `aapt2` dumps, the desktop-bundle parity diff and the test-run logs are in
`~/allegiance-evidence/P1113/` (outside the repo); the fast-tier TRX/log trees are
`TestResults/tiers-2026…/` in the worktree during the run.


## 8. Notes, divergences, follow-ups

- **What changed (working tree, uncommitted):**
  - `src/Allegiance.ClientCore.Android/Allegiance.ClientCore.Android.csproj` — `ValidateExecutableReferencesMatchSelfContained=false`,
    per-configuration `RuntimeIdentifiers` (Debug arm64+x64, Release arm64), manifest-overlay item.
  - `src/Allegiance.ClientCore.Android/MainActivity.cs` — stable Java name, `Exported`, `MAIN`/`DEFAULT`/`LAUNCHER`
    + `com.oculus.intent.category.2D` filter.
  - `src/Allegiance.ClientCore.Android/Properties/AndroidManifest.xml` — `supportedDevices`, `vr.headtracking`
    (panel), touchscreen/faketouch optional.
  - `src/Allegiance.ClientCore.Android/Properties/QuestPanelOverlay.xml` (new) — `<layout>` panel size.
  - `src/Allegiance.ClientCore.Game/Flight/TouchAvailability.cs` (new) + `Game1.Touch.cs` — pointer-availability seam.
  - `src/Allegiance.Server/Allegiance.Server.csproj` — conditional `IsRidAgnostic` for the Android per-ABI build only.
  - `scripts/pack-android-assets.sh` — `ALLEGIANCE_ARTWORK_PATH` override + fail on missing artwork.
  - `tests/Allegiance.ClientCore.MonoGame.Tests/TouchAvailabilityTests.cs`, `QuestPanelPackagingTests.cs` (new).
  - `docs/reports/QUEST_Q1_ANDROID_HEAD_P1113.md` (this report).
- **Release APK trimming.** The Release head links with `androidlinkmode=sdkonly` (verified in the generated
  `build.props`), so only framework assemblies are trimmed — the app and `MonoGame.Framework` assemblies (including
  the non-public `Keyboard.KeyDown/KeyUp` the P501 `DispatchKeyEvent` workaround reflects into) are untouched. The
  device run in §6 uses the Debug APK, which is not linked at all.
- **Release signing.** `-Signed.apk` in Release is signed with the generated debug keystore; real signing keys are out
  of scope (no store submission in Q1).
- **Store-release-only manifest entries deliberately absent:** `android:excludeFromRecents="true"`,
  `android:debuggable="false"` and the 6DoF `vr.headtracking required="true"` are *submission* requirements for
  immersive apps (Meta, *Application Manifests for Release Builds*); Q1 is a sideloaded panel app, so adding them
  would only make the hand-off harder. They belong with the Q4/store step.
- **`uses-feature android.hardware.screen.landscape`** appears in `aapt2 badging` as *required* — Android derives it
  from `screenOrientation="landscape"`; Horizon OS satisfies it on a panel.
- **Not verified on hardware here** (no device, no emulator on this lane by design): that Horizon OS really delivers
  the controller pointer as motion events to `TouchPanel` on a Quest 3, that it honours the 1024×640dp `<layout>`, and
  that the system keyboard appears for the `AlertDialog`+`EditText` prompt. §6 is exactly the run that proves those;
  the logcat filter in §6 shows the `[android]`/`[monogame]` lines that make each one visible.
- **Follow-ups:** Q2/Q3 (offline skirmish/bots), Q4 (`com.oculus.intent.category.VR` + OpenXR activity and the
  immersive manifest set), touch HUD scaling for the smaller panel, Bluetooth-pad sign calibration on hardware.
