# P1117 — Quest Q5: OpenXR on Android (immersive Quest app: loader, GLES/EGL binding, controllers)

Date: 2026-11-30. Repo: worktree `wt-p1117` (branch `hermes/p1117`), base master `66856f1f1` (ragesaq's VR client
+ P1112, P1113, P1114, P1115, P1116 all present). Changes left **uncommitted** in the working tree; nothing pushed,
nothing stashed.
Corpus on this lane: artwork `/srv/corpus/Artwork`, native source `/srv/corpus/Allegiance/src` (`local.env`).
No native Allegiance rule is ported here (native has no VR), so no `docs/parity/*.csv` row.

## Brief items

| # | Item | Status | Evidence | Time |
|---|---|---|---|---|
| 0 | Report created first, kept current | done | this file, written before the first code edit and updated per item | — |
| 1 | Loader: Khronos OpenXR loader for Android (`org.khronos.openxr:openxr_loader_for_android`, pinned) in the arm64 APK; `xrInitializeLoaderKHR` with the JavaVM + Activity (`XR_KHR_loader_init_android`) before `xrCreateInstance`, chaining `XrInstanceCreateInfoAndroidKHR` (`XR_KHR_android_create_instance`); Silk.NET 2.23 gaps filled | done | §1: `@(AndroidMavenLibrary)` version **1.1.65**, `Bind="false"`; `lib/arm64-v8a/libopenxr_loader.so` **1,661,048 B** in the signed APK; `AndroidLoaderInit` + `AndroidJni` (JNI slot 219 `GetJavaVM`); tests `Khronos_loader_is_pinned_and_rides_in_the_android_head`, `Loader_initialisation_precedes_the_instance_and_chains_the_android_app`, `Java_vm_comes_from_the_documented_jni_function_table_slot` | 12 min |
| 2 | Graphics binding: fourth `GlContextBinding`, `GlesAndroidBinding` (MonoGame's EGL display/config/context on the render thread, `XR_KHR_opengl_es_enable`, `XrGraphicsBindingOpenGLESAndroidKHR`); GLES-valid swapchain formats (prefer `GL_SRGB8_ALPHA8`); `GlBlitter` and the eye-image path get a GLES path | done | §2: `GlesAndroidBinding.cs` (EGL capture identical to the desktop EGL binding); `GlContextBinding.KindFor` + `SwapchainImageType`/`UsesGlEs`/`GlProc`/`CheckGraphicsRequirements`; GLES swapchain images as `XrSwapchainImageOpenGLESKHR`; `PickSwapchainFormat` (0x8C43 then 0x8058); `GlBlitter` resolver (libGLESv2/`eglGetProcAddress`) + GLES alpha-query guard; eye-image path already GLES-safe (decompiled MonoGame 3.8.5.1 Android `Texture.glTexture`); tests `Capture_choice_…`, `Android_binding_binds_the_session_…`, `Swapchain_format_…` | 16 min |
| 3 | Manifest and lifecycle: VR launch category + Horizon OS immersive entries (cited), headtracking required, controllers required; `VrSessionLifecycle` session states mapped onto Activity pause/resume together with the P1116 skirmish pause | done | §3: `VrActivity` (VR + LAUNCHER, landscape, black full-screen, singleTask, `resizeableActivity=false`), headtracking `required="true" version="1"`, `oculus.software.handtracking required="false"`, `glEsVersion 0x00030000`; `aapt2 dump xmltree` of the signed APK; `VrSessionLifecycle.OnFocus` → `OpenXrPresenter.MatchAction` → `Game1.NotifyPaused/NotifyResumed`; tests `Session_focus_maps_…`, `Every_state_that_stops_the_session_pauses_…`, `Manifest_declares_the_immersive_class_…`, `The_immersive_activity_is_the_launcher_…` | 12 min |
| 4 | Controllers: P1115's action set used unchanged on Android; Touch Plus profile confirmed for Quest 3 | done | §4: no Android-side action table; `OpenXrActionSet` builds the same `allegiance_flight` from `VrActionCatalog` (16 actions, 49 bindings); Quest 3 Touch Plus bind through `/interaction_profiles/oculus/touch_controller` by the runtime's compatibility rule (Meta, *OpenXR Actions, Action Sets, and Bindings*); test `Touch_plus_on_quest_3_uses_the_same_oculus_touch_profile_and_one_action_set` | 6 min |
| 5 | Fallback: OpenXR failure on Android runs the P1113 panel app and says why in the log | done | §5: `OpenXrPresenter.Unavailable` + `SessionStarted`; `VrActivity.FallBack` logs `[android] OpenXR unavailable (<reason>); running the 2-D panel app` and starts `MainActivity`; test `A_session_that_never_started_falls_back_to_the_panel_activity` | 6 min |
| 6 | Proof: managed tests for the binding choice and lifecycle mapping; APK builds 0/0; `## Device run` | done | §6: 16 new P1117 tests + 7 updated P1113 packaging tests (**23/23 ×3 alone**), 365 affected VR/pad tests **×3 alone**, APK Debug/Release 0/0, fast tier one run; the Gate table below; device run below | 12 min + gate |

Hands-on ≈ 1 h 25 m including the gate (started 21:57, last gate run 22:56, -05); the report was the first file written and was kept current. Well inside the 4-hour cap.

## 1. Loader

### Artifact and version

The Khronos loader for Android is the Maven artifact the OpenXR-SDK release notes name:

```
org.khronos.openxr:openxr_loader_for_android:1.1.65
```

1.1.65 is the SDK release of 2026-10-16; that release's notes say: "The Android loader can be found on Maven Central,
by adding the following line to your Android app's build.gradle dependencies section:
`implementation 'org.khronos.openxr:openxr_loader_for_android:1.1.65'`" (KhronosGroup/OpenXR-SDK-Source,
release-1.1.65). The head consumes it through the .NET Android SDK's Maven support, so no Gradle and no committed
binary:

```xml
<AndroidMavenLibrary Include="org.khronos.openxr:openxr_loader_for_android" Version="1.1.65" Bind="false" />
```

`Bind="false"`: the AAR carries **no** `classes.jar` (only `jni/<abi>/libopenxr_loader.so`, the prefab headers and a
manifest), so there is nothing to bind; the head calls the C API. Measured AAR (`.scratch/loader/`): 4,171,691 B;
`libopenxr_loader.so` per ABI: arm64-v8a 1,661,048 B, armeabi-v7a 823,968 B, x86 1,864,324 B, x86_64 1,754,520 B.
The AAR's own manifest (minSdk 24, `org.khronos.openxr.permission.OPENXR`/`OPENXR_SYSTEM`, the runtime-broker
`<queries>`) merges into the app's manifest — visible in the APK dump of §3.

The cache lives inside the worktree: `scripts/build-android-head.sh` exports
`MavenCacheDirectory=$REPO/.scratch/maven` (MSBuild reads the variable as a property) and now also passes the lane's
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` flags. The download is from
`repo1.maven.org` (public); no loader binary or APK is committed.

### What Silk.NET 2.23 exposes, and the gaps

Inspected in `silk.net.openxr` / `silk.net.openxr.extensions.khr` 2.23.0:

| Needed | Silk.NET 2.23 | Where |
|---|---|---|
| `XrLoaderInitInfoAndroidKHR` | present (`LoaderInitInfoAndroidKHR`: Type/Next/ApplicationVM/ApplicationContext) | `Silk.NET.OpenXR` |
| `xrInitializeLoaderKHR` | present, generic: `new KhrLoaderInit(INativeContext).InitializeLoader(LoaderInitInfoBaseHeaderKHR*)` | `Silk.NET.OpenXR.Extensions.KHR.KhrLoaderInit` |
| `XrInstanceCreateInfoAndroidKHR` | present (Type/Next/ApplicationVM/ApplicationActivity) | `Silk.NET.OpenXR` |
| `XrGraphicsBindingOpenGLESAndroidKHR` | present | `Silk.NET.OpenXR` |
| `XrSwapchainImageOpenGLESKHR`, `XrGraphicsRequirementsOpenGLESKHR` | present | `Silk.NET.OpenXR` |
| `xrGetOpenGLESGraphicsRequirementsKHR` | present: `KhrOpenglEsEnable.GetOpenGlesgraphicsRequirements` | `…Extensions.KHR` |

Gaps filled with the minimal interop the brief allows, in the head (which alone knows Android):

* `AndroidJni.JavaVm()` — .NET Android exposes the JNIEnv pointer
  (`Java.Interop.JniEnvironment.EnvironmentPointer`) but no JavaVM accessor. The VM is read out of the
  `JNINativeInterface` function table: slot **219** is `GetJavaVM(JavaVM**)` in `jni.h` (JNI 1.6; verified against the
  JDK's own header on this lane, and the layout is the same on ART). A failed read throws, and the head falls back to
  the panel app rather than guessing.
* `AndroidLoaderInit` — builds the `XrLoaderInitInfoAndroidKHR` chain, calls `xrInitializeLoaderKHR` on the loader
  handle and throws `VrUnavailableException` with the XR result when the loader refuses.

### Order of calls

`OpenXrPresenter.Initialize` (P1117):

1. `LoadApi()` — `libopenxr_loader.so` from the APK (VrOptions' Android candidate), keeps the loader's native context;
2. **Android only:** `AndroidLoaderInit.Initialize` → `xrInitializeLoaderKHR` with the JavaVM and the Activity. The
   Khronos loader finds the headset's runtime through the system runtime broker, which needs the app; this precedes
   even `xrEnumerateInstanceExtensionProperties`;
3. `GlContextBinding.Capture()` → `GlesAndroidBinding`;
4. instance extensions checked, `xrCreateInstance` with `XR_KHR_opengl_es_enable` and
   `XR_KHR_android_create_instance` enabled and `InstanceCreateInfoAndroidKHR` chained (the JavaVM + Activity again);
5. system, eye size, `xrGetOpenGLESGraphicsRequirementsKHR`, session.

The APK ships what the loader needs:

```
lib/arm64-v8a/libopenxr_loader.so   1,661,048 B
lib/x86_64/libopenxr_loader.so      1,754,520 B     (Debug keeps the x64 emulator ABI; Release is arm64 only)
lib/arm64-v8a/lib_Allegiance.ClientCore.Vr.dll.so
lib/arm64-v8a/lib_Silk.NET.OpenXR.dll.so, lib_Silk.NET.OpenXR.Extensions.KHR.dll.so
```

`Allegiance.ClientCore.Vr.csproj` now references `MonoGame.Framework.DesktopGL` with `PrivateAssets="All"` (the repo's
shared-library pattern), so the Android head keeps supplying `MonoGame.Framework.Android` and no DesktopGL native
payload rides into the APK.

## 2. Graphics binding

`src/Allegiance.ClientCore.Vr/GlesAndroidBinding.cs` is the fourth binding (WGL, GLX, EGL, **GLES/Android**):

* capture, on the render thread with MonoGame's context current: `eglGetCurrentDisplay`, `eglGetCurrentContext`,
  `eglQueryContext(display, context, EGL_CONFIG_ID)` then `eglChooseConfig` (the same read-back the desktop EGL
  binding uses, because the runtime wants the config the context was created with), plus the current draw/read
  surfaces for `MakeCurrent`;
* `Extensions` = `XR_KHR_opengl_es_enable` **and** `XR_KHR_android_create_instance` — the latter is required because
  the instance create chains the app (`XR_KHR_android_create_instance` defines no entry points, only the struct);
* session: `XrGraphicsBindingOpenGLESAndroidKHR { Display, Config, Context }`;
* swapchains: images enumerated as `XrSwapchainImageOpenGLESKHR` (the runtime validates the chain's structure type);
* requirements: `xrGetOpenGLESGraphicsRequirementsKHR` via `KhrOpenglEsEnable`;
* entry points for the copy: `libGLESv2` exports first, `eglGetProcAddress` second (SDL is not in an Android app).

`GlContextBinding` grew the pieces the presenter needs to stay platform-agnostic: `KindFor(windows, linux, android)`
(the pure, testable binding choice), `SwapchainImageType`, `UsesGlEs`, `GlProc`, and a virtual
`CheckGraphicsRequirements` (desktop GL in the base, GLES in the Android subclass).

**Why the copy works on GLES.** MonoGame's Android view creates the highest GLES context the device reports
(`GLESVersion.GetSupportedGLESVersions` yields 3.2, 3.1, 3.0, then 2.0 when `libGLESv2` is loadable;
`MonoGameAndroidGameView.CreateGLContext`, MonoGame.Framework.Android 3.8.5.1), so a Quest 3 gets a GLES 3.2 context.
`GlBlitter` copies with `glBlitFramebuffer`, core in GLES 3.0, and `glGetIntegerv(GL_READ/DRAW_FRAMEBUFFER_BINDING)`,
`glGenFramebuffers`, `glCheckFramebufferStatus` and `GL_FRAMEBUFFER_SRGB` are all GLES 3 core. The one desktop-only
query is `GL_BACK_LEFT` + `GL_FRAMEBUFFER_ATTACHMENT_*` on the default framebuffer (`BackBufferAlphaBits`); GLES 3 has
no queryable default-framebuffer attachment, so the GLES blitter reports `-1` instead of raising a GL error.

**Formats.** `OpenXrPresenter.PickSwapchainFormat` prefers `GL_SRGB8_ALPHA8` (0x8C43) — the brief's preference — and
falls back to `GL_RGBA8` (0x8058); both are valid GLES 3 internal formats and both are swapchain formats the Quest
runtime offers. Both the eye swapchains and the flat quad use the same choice; the log line now says which API
(`GLES`/`GL`) and format. The swapchain-format choice is a pure function so a test pins it without a session.

**Eye-image path.** `Game1.GlTextureName` reads `Texture2D`'s base-class field `glTexture` by reflection. Decompiling
MonoGame.Framework.Android 3.8.5.1 shows `Microsoft.Xna.Framework.Graphics.Texture` declares
`internal int glTexture = -1;` with the same name and type as the DesktopGL build, so the reflection path works on
Android unchanged; no second code path was needed. The framing and HUD drawing (`BasicEffect`, `SpriteBatch`) is the
portable XNA surface.

**Risk recorded for the device run:** GLES restricts `glBlitFramebuffer` to compatible read/draw formats. Copies are
RGBA8 render target → sRGB8_ALPHA8 swapchain; if Horizon OS's GLES driver rejects that pair, the blit raises
`GL_INVALID_OPERATION`, which surfaces as `[vr] running flat: glBlitFramebuffer into the swapchain failed (GL error
0x…0502)` in logcat. The device checklist (step 5) names the one-line change (use `GL_RGBA8`), which
is why the format is logged per swapchain.

## 3. Manifest and lifecycle

### Horizon OS entries (all cited)

| Entry | Value / where | Citation |
|---|---|---|
| `<category android:name="com.oculus.intent.category.VR" />` on the launcher filter | `VrActivity.cs` `[IntentFilter]`, with MAIN + LAUNCHER | Meta, *Application Manifests for Release Builds*: "For OpenXR apps, an additional category named com.oculus.intent.category.VR is required under intent-filter" |
| `android.hardware.vr.headtracking required="true" version="1"` | `Properties/AndroidManifest.xml` | same page: "Immersive (VR) apps require 6DoF head tracking hardware, so the following line must appear" |
| `oculus.software.handtracking required="false"` (controllers are the input) | manifest | Meta, *Add Spatial SDK to an existing 2D app* — the immersive `quest/AndroidManifest.xml` declares it beside the head-tracking line |
| `android:glEsVersion="0x00030000" required="true"` | manifest | the same sample declares `android:glEsVersion="0x00030001"`; 3.0 is this renderer's floor (`glBlitFramebuffer`, `GL_SRGB8_ALPHA8`) |
| landscape, `@android:style/Theme.Black.NoTitleBar.Fullscreen`, `configChanges` (density, keyboard, keyboardHidden, navigation, orientation, screenLayout, screenSize, uiMode), `launchMode="singleTask"`, `resizeableActivity="false"` | `[Activity]` in `VrActivity.cs` + `Properties/QuestPanelOverlay.xml` for the one attribute with no .NET equivalent | Meta, *Android Manifest Settings* (immersive segment) |
| panel activity keeps `com.oculus.intent.category.2D`, `<layout>` 1024×640dp, and loses LAUNCHER | `MainActivity.cs`, `QuestPanelOverlay.xml` | same page: "If you're building a 2D Android app that opens in a panel, don't declare the com.oculus.intent.category.VR category. Horizon OS treats an activity that declares it as immersive rather than as a panel." — hence two activities, the shape Meta's hybrid sample uses |

The APK (`aapt2 dump xmltree AndroidManifest.xml`, signed Debug APK) — the merged result:

```
manifest package=org.allegiance.client (compileSdk 36, minSdk 24, targetSdk 36)
  uses-feature android.hardware.vr.headtracking required=true version=1
  uses-feature oculus.software.handtracking required=false
  uses-feature glEsVersion=0x00030000 required=true
  uses-permission org.khronos.openxr.permission.OPENXR, …OPENXR_SYSTEM   (merged from the loader AAR)
  queries provider org.khronos.openxr.runtime_broker;…system_runtime_broker
  activity org.allegiance.client.MainActivity     landscape(0) exported=true configChanges=0x4b0
    layout defaultWidth=1024dp defaultHeight=640dp minWidth=360dp minHeight=500dp
    intent-filter: MAIN, DEFAULT, com.oculus.intent.category.2D          (no LAUNCHER — the panel app)
  activity org.allegiance.client.VrActivity       landscape(0) exported=true launchMode=2 (singleTask)
                                                  resizeableActivity=false configChanges=0x17f0
    intent-filter: MAIN, LAUNCHER, com.oculus.intent.category.VR         (the immersive launcher)
  meta-data com.oculus.supportedDevices = quest2|questpro|quest3|quest3s
```

### Lifecycle

`VrSessionLifecycle.OnFocus(state)` is the pure rule (P1117) beside the existing `OnStateChanged`:

| Session state | `OnStateChanged` | `OnFocus` (the match) |
|---|---|---|
| `IDLE` | None | None |
| `READY` | Begin (`xrBeginSession`) | **Resume** |
| `SYNCHRONIZED`, `VISIBLE`, `FOCUSED` | None | None (same run of frames — no second resume) |
| `STOPPING` | End (`xrEndSession`) | **Pause** |
| `EXITING`, `LOSS_PENDING` | TearDown | **Pause** |

`OpenXrPresenter.PollEvents` calls `OnFocus` for each state change and hands the result to `MatchAction`, which
`VrActivity` wires to `Game1.NotifyPaused()` / `Game1.NotifyResumed()` — the very same P1116 latch the Activity
lifecycle uses (`SkirmishLifecycleModel`, queue-serialized pause commands), so a headset that takes the app away
without an `onPause` still freezes the local skirmish, and a session that comes back resumes it once. `VrActivity`'s
`OnPause`/`OnResume`/`OnDestroy` keep P1116's rules (pause the local match, keep the loopback session, stop on destroy)
and dispose the VR sink on destroy.

## 4. Controllers

Nothing about the controllers is Android-specific: `OpenXrPresenter` constructs `OpenXrActionSet`, which builds
`allegiance_flight` from `VrActionCatalog` — P1115's single table, unchanged (16 actions, 49 suggested bindings over
four profiles). The Android head contains no action table of its own (asserted by test).

**Touch Plus on Quest 3.** Quest 3's Touch Plus controllers are served by the runtime through
`/interaction_profiles/oculus/touch_controller`, which the catalog already carries with every flight action
(`thumbstick/x|y`, `trigger/value`, `squeeze/value`, `menu/click`, `x/click`, `a/click`, `b/click`, `thumbstick/click`,
`aim/pose`, `output/haptic`). Meta's *OpenXR Actions, Action Sets, and Bindings* states the rule: "If the app runs on
a system with an input device without suggested bindings, the runtime can run the app in compatibility mode for any
interaction profile with suggested bindings", and "if the app suggests bindings for an interaction profile that refers
to the exact hardware of the user, then that interaction profile will almost always be picked". Meta's Unity input
docs add that "devices can fulfill multiple different interaction profiles, and may fall back to using one that is
supported by your application even if they are not that exact device". Meta's own OpenXR sample (`XrHandsAndControllers`)
suggests the same `oculus/touch_controller` path alongside the Touch Plus profile, so the Touch path is the
compatibility binding Quest 3 uses when only it is suggested. No catalog change, per the brief; the device run checks
it by flying.

## 5. Fallback

Two failure points, one rule: *a session that never started is not a mode the user should be left in.*

* Construction (`JavaVm()` read or the presenter's ctor) throwing → `VrActivity` logs and starts the panel.
* `OpenXrPresenter.Fail` now raises `Unavailable(reason)` once. `VrActivity` subscribes and, if
  `presenter.SessionStarted` is false (no headset frame has ever been shown), posts `FallBack(reason)` to the UI
  thread: the log line is
  `[android] OpenXR unavailable (<reason>); running the 2-D panel app` (the presenter's own reason line is
  `[vr] running flat: <reason>`), then `StartActivity(new Intent(this, typeof(MainActivity)))` and `Finish()`.
  `MainActivity` is the P1113 panel app, unchanged in behaviour (same game, same boot), reachable by explicit Intent.
* A failure **after** frames were shown (a lost session) keeps the game running flat in the immersive activity and logs
  `[android] OpenXR session lost after it started: <reason>` — restarting the game would throw away a match in flight.

Both activities boot the same game through the new `AndroidGameBoot.Create(activity)` (connect-profile seed, server
artwork extraction, skirmish setup landing view), so the panel fallback is literally the P1113 app and the two cannot
drift.

## 6. Proof

New tests, all managed, SDK-free, in the fast tier:
`tests/Allegiance.ClientCore.MonoGame.Tests/P1117QuestOpenXrAndroidTests.cs` — 16 cases:

* binding choice: `KindFor` for Windows/Linux/Android/other; the Android binding's name, `UsesGlEs`, its two
  extensions, its `XrSwapchainImageOpenGLESKHR` image type;
* swapchain format: sRGB preferred, RGBA8 fallback on both APIs, and the failure message when neither is offered;
* lifecycle: the `OnStateChanged` table, the `OnFocus` table, and a sweep over **every** `SessionState` value
  requiring every ending state to pause the match and `READY` to resume it;
* packaging: immersive manifest features, the VR-category launcher + the panel activity without LAUNCHER, the panel
  `<layout>` and the immersive `resizeableActivity=false`, the pinned loader + `Bind="false"` + the Vr project
  reference + `PrivateAssets="All"`, loader-init before `xrCreateInstance` + the chained Android struct + the JNI slot,
  the presenter's `MatchAction` wiring, the fallback path, the one shared boot, and the Touch profile + single action
  set.

`QuestPanelPackagingTests` (P1113) is updated for the new app class (7 cases): head-tracking now required, the panel
activity no longer a launcher, the overlay selector keyed by activity name.

Results (full logs in §7): 23/23 in each of 3 runs alone; 365 directly affected (`Vr*` + `GamePadFlight*`) in each of
3 runs; the whole-solution builds and the APK builds 0/0.

APK sizes this tree: Debug **136 MB** (`arm64-v8a` + `x86_64`, with the packed artwork/Content and the extracted
server set), Release **88 MB** (`arm64-v8a`, AOT); both build 0/0. The signed Debug APK reports
`launchable-activity: org.allegiance.client.VrActivity`, `native-code: 'arm64-v8a' 'x86_64'`,
`uses-feature: android.hardware.vr.headtracking version='1'`, `uses-feature-not-required:
oculus.software.handtracking`, and carries `lib/arm64-v8a/libopenxr_loader.so` (1,661,048 B) +
`lib_Allegiance.ClientCore.Vr.dll.so`; the Release APK the same loader, `libaot-Allegiance.ClientCore.Vr.dll.so`
and `native-code: 'arm64-v8a'` only.

## Device run

Claude runs this on the Quest 3 (developer mode, USB debugging accepted). Nothing here was run on this lane: no
device, no emulator image (no KVM).

```sh
# 0. build + install (the script stages the artwork/Content and the server set, then builds)
source ~/.android_env.sh
export ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork          # workstation equivalent on Claude's box
bash scripts/build-android-head.sh Debug
APK=src/Allegiance.ClientCore.Android/bin/Debug/net10.0-android/org.allegiance.client-Signed.apk
adb devices -l
adb install -r "$APK"

# 1. clear logs, launch from the library (the immersive activity is the LAUNCHER)
adb logcat -c
adb shell am start -n org.allegiance.client/org.allegiance.client.VrActivity
adb logcat -s Allegiance:D Mono:D monogame:V AndroidRuntime:E DEBUG:V \
  | grep -E "\[vr\]|\[android\]|FATAL|Exception"

#    the lines that prove each step of the session start:
#    [vr] OpenXR loader: libopenxr_loader.so
#    [vr] Android OpenXR loader initialised with the JavaVM and the Activity (XR_KHR_loader_init_android)
#    [vr] OpenGL context: EGL/GLES (Android)
#    [vr] OpenXR runtime: <Meta runtime name> <version>
#    [vr] headset: <Quest 3>
#    [vr] eye image <W>x<H> (runtime recommendation)
#    [vr] runtime needs OpenGL ES 3.0.0 or newer
#    [vr] session state: Ready … Synchronized … Visible … Focused
#    [vr] action set 'allegiance_flight': 16 actions, 49 bindings suggested (touch, mixed reality, simple)
#    [vr] left eye swapchain <W>x<H>, GLES format 0x8C43, N images        (0x8058 = the RGBA8 fallback, §2)
#    [vr] right eye swapchain …
#    [vr] first frame: display period 13.89 ms                            (72 Hz)
#    [vr] first stereo frame: eyes <W>x<H>, HUD drawn in the eye images

# 2. what to look at, in order
#    a. session starts, both eyes render: the scene and the HUD are visible with both eyes open
#       (stereo depth), no monoscopic duplicate; the first-stereo line above is the log proof.
#    b. HUD panel visible: the HUD (zones, target pane, flight block) is drawn into the eye images —
#       it moves with the head, it is not a flat quad floating in the room (that would be the flat path,
#       which logs no "first stereo frame" line).
#    c. controllers fly: on the skirmish setup screen the right trigger clicks a row (pointer), Start Skirmish
#       boots the 2v2; left stick latches throttle, right stick pitches/yaws, grips roll, trigger fires
#       ([vr] controllers: … and [vr] flight input: … lines change as you move).
#    d. 2v2 offline skirmish frame time at 72 Hz:
adb shell dumpsys gfxinfo org.allegiance.client framestats \
  | grep -E "Total frames rendered|Janky frames|50th percentile|90th percentile|95th percentile|99th percentile"
adb logcat -d -s Allegiance:D Mono:D | grep "\[perf\]"
#    expected: [perf] <kind> <secs>s frames N: frame p50/p95/p99 a/b/c ms, server tick p95 d.dd ms, tidi min 100%
#    (same measurement P1116 uses; the purposeful reading is that p95 stays under the 13.89 ms frame period,
#     i.e. ~72 Hz, for the 2v2 with in-process bots)

# 3. pause/resume with the headset (P1116 + the session focus rule)
adb shell input keyevent KEYCODE_HOME     # onPause -> "[monogame] lifecycle PAUSED: pausing the local skirmish"
adb shell am start -n org.allegiance.client/org.allegiance.client.VrActivity
#    expected on return: [vr] session state: Ready -> "[monogame] lifecycle RESUMED: resuming the local skirmish"
#    (if the runtime instead sends Stopping without an onPause, the same two lines appear through
#     VrSessionLifecycle.OnFocus)

# 4. the panel fallback (only to prove it exists; uninstall nothing)
adb shell am start -n org.allegiance.client/org.allegiance.client.MainActivity
#    the P1113 panel app opens flat in a panel, the skirmish setup screen is its landing view
#    a real failure path looks like: [android] OpenXR unavailable (<reason>); running the 2-D panel app

# 5. if the sRGB blit is rejected (§2's recorded risk)
#    symptom: [vr] running flat: glBlitFramebuffer into the swapchain failed (GL error 0x0502)
#    quick check: the swapchain line says "GLES format 0x8C43" (sRGB8_ALPHA8); 0x8058 (RGBA8) is the fallback
#    fix (Claude applies, one line): OpenXrPresenter.PickSwapchainFormat — prefer GL_RGBA8 on GLES.
```

If `adb logcat` shows no `[vr]` line at all, the activity did not start — check
`adb shell pm list packages | grep allegiance` and the exact component name (the immersive activity is
`org.allegiance.client.VrActivity`).

## Gate

| Check | Result |
|---|---|
| `~/.dotnet/dotnet build AllegianceCore.slnx` (Debug) | **0 warnings, 0 errors** |
| `~/.dotnet/dotnet build AllegianceCore.slnx -c Release` | **0 warnings, 0 errors** |
| `tools/build-tools.sh` | **all 162 tool projects built**, 0 warnings, 0 errors |
| `scripts/build-android-head.sh Debug` | **0 warnings, 0 errors**; signed APK **136 MB**, `arm64-v8a` + `x86_64`, loader + Vr assembly present |
| `scripts/build-android-head.sh Release` | **0 warnings, 0 errors**; signed APK **88 MB**, `arm64-v8a` only, loader + AOT Vr assembly present |
| New + updated tests ×3 alone (`P1117QuestOpenXrAndroidTests` + `QuestPanelPackagingTests`) | **23/23, 23/23, 23/23** (39–52 ms) |
| Directly affected tests ×3 alone (`Vr*` + `GamePadFlight*`) | **365/365, 365/365, 365/365** |
| `tools/run-tests.sh --tier fast` | **one run of the final tree**: 16,898 fast tests, **16,888 passed / 3 failed / 7 not executed** in 631 s (the project counts fold in the 19 quarantine passes: 2 in ClientCore.Tests, 17 in Core.Tests); all three failures are ledgered host/load flakes (below) |
| `tools/check-glossary-links.py` | **OK**, 1,263 paths checked |

All builds and test runs used `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`; `NuGet`
caches, `XDG_CONFIG_HOME` and the Maven loader cache lived under `.scratch/`.

### Fast tier — the three failures and isolation (rule: rerun 3× alone, match `docs/TEST_FLAKES.md`)

| Test | Sweep observation | Isolated 3× | Ledger |
|---|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920, Classic **and** Modern, default) | RGBA digests `C100F69A43C7A4E8…` / `1093B39B5B9BA161…` vs goldens `DEAF3D5912741439…` / `28FB84F3BD41A188…` | **failed 3/3, 2 failed / 19 passed each run**, same digests | `docs/TEST_FLAKES.md:67` — this host's software-GL rasterisation, same signature as P1096/P1098/P1115 |
| `MinerDecisionCycleLiveTests.Idle_npc_autonomously_mines_full_bag_and_sells_at_friendly_station` | "NPC should have begun mining, got ore 0", 30.3 s (also over the limit) | **passed 3/3** (2 cases, ~1 s each) | `docs/TEST_FLAKES.md:1284` — existing NPC miner decision-cycle family, load-only under the concurrent sweep |

No new ledger entry was needed: both signatures are already in `docs/TEST_FLAKES.md` with the same pass-alone/fail-alone
behaviour, and neither file (HUD rasterisation, NPC mining) was touched by this change. Six "SLOW FAST" executions
exceeded the 12.075 s calibrated limit (all passed except the miner row: SC2 20.0 s, P814b 21.3 s, P796 15.4 s,
P832b 13.0 s, P999 21.5 s) — the runner's usual load sensitivity while builds and other lanes shared the host.

**Evidence:** build/test logs, the `aapt2 badging`/manifest dumps and the APK loader listing are in
`~/allegiance-evidence/P1117/` (outside the repo, 4.9 MB), together with the fast-tier `summary.json` and the two
failing projects' logs; the full TRX tree lived in the worktree's gitignored `TestResults/tiers-20261201T034506.769422Z/`
during the run and was deleted with the scratch cleanup.

## Notes, divergences, follow-ups

* **What changed** (working tree, uncommitted):
  * `src/Allegiance.ClientCore.Vr/`: new `GlesAndroidBinding.cs`, `AndroidLoaderInit.cs` (`OpenXrAndroidApp`);
    `GlContextBinding.cs` (`KindFor`, `SwapchainImageType`, `UsesGlEs`, `GlProc`, `CheckGraphicsRequirements`,
    Android capture branch); `GlBlitter.cs` (entry-point resolver, GLES alpha guard); `OpenXrPresenter.cs` (loader
    init, Android instance chain, GLES images, `PickSwapchainFormat`, `Unavailable`, `SessionStarted`,
    `MatchAction`); `VrSessionLifecycle.cs` (`VrMatchAction`, `OnFocus`); `VrOptions.cs` (Android loader name);
    `Allegiance.ClientCore.Vr.csproj` (MonoGame reference `PrivateAssets="All"`).
  * `src/Allegiance.ClientCore.Android/`: new `VrActivity.cs`, `AndroidJni.cs`, `AndroidGameBoot.cs`;
    `MainActivity.cs` (boot moved out, LAUNCHER dropped); `Allegiance.ClientCore.Android.csproj` (Vr reference, the
    pinned `AndroidMavenLibrary`, `AllowUnsafeBlocks`); `Properties/AndroidManifest.xml` (immersive features);
    `Properties/QuestPanelOverlay.xml` (`resizeableActivity` for the immersive activity).
  * `scripts/build-android-head.sh` (`MavenCacheDirectory` under `.scratch/`, lane MSBuild flags).
  * `tests/Allegiance.ClientCore.MonoGame.Tests/P1117QuestOpenXrAndroidTests.cs` (new, 16 tests) and
    `QuestPanelPackagingTests.cs` (updated for the immersive app class).
  * `GLOSSARY.md` §16 (the Android OpenXR entry) and this report.
* **Two activities, not one.** Meta documents that a VR-category activity is immersive and a panel app must not
  declare it, so the fallback panel has to be its own activity; the panel lost the LAUNCHER role (Meta's hybrid-app
  sample does the same). `am start …MainActivity` still works for the P1113 check.
* **No `XR_META_touch_controller_plus`.** The Touch Plus profile (and its extension) is not enabled: the brief keeps
  P1115's action set unchanged, and Meta's compatibility rule serves Touch Plus controllers through the Touch profile.
  If a future task wants the Touch Plus profile's extra paths (thumb rest, trigger proximity), it is one catalog
  profile plus a conditional instance extension.
* **Not verified on hardware here** (no device, no emulator): that libEGL/handles MonoGame created are the ones
  Horizon OS accepts, that the sRGB (`0x8C43`) blit passes the driver's format-compatibility rule (§2's risk), that
  the runtime really activates the Touch profile for Touch Plus, and the real frame time at 72 Hz. §Device run is
  exactly the run that produces those.
* **Docker/compose:** no service, store, port or compose env var changed, so `docker-compose.yml` is unchanged.
* **Evidence:** build/test logs, the APK `aapt2` dumps and the fast-tier summary are in
  `~/allegiance-evidence/P1117/` (outside the repo); the manifest dump, APK listing and summary numbers are also
  quoted inline above. Task scratch (`.scratch/`, incl. the Maven loader cache) was deleted at the end.
