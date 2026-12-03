using System.IO;
using System.Linq;
using System.Xml.Linq;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.ClientCore.Vr;
using Silk.NET.OpenXR;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1117 (Quest Q5) — the managed proof for the Android OpenXR step: which
/// <see cref="GlContextBinding"/> a platform chooses, the GLES contract of the
/// Android one, the swapchain-format choice, the session-state mapping onto the
/// P1116 match pause, and the packaging guards (pinned Khronos loader, immersive
/// manifest, loader-init order, panel fallback, one shared action set). No
/// Android SDK, EGL display or headset is involved, so these run in the fast tier.
/// </summary>
public class P1117QuestOpenXrAndroidTests
{
    private static readonly XNamespace Android = "http://schemas.android.com/apk/res/android";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(RepoRoot(), relative));

    private static string HeadSource(string relative) => Source("src/Allegiance.ClientCore.Android/" + relative);

    // ── item 2: the binding choice ────────────────────────────────────────────

    [Fact]
    public void Capture_choice_per_platform_is_wgl_glx_egl_or_the_android_gles_binding()
    {
        Assert.Equal(GlContextBinding.Kind.Wgl, GlContextBinding.KindFor(windows: true, linux: false, android: false));
        Assert.Equal(GlContextBinding.Kind.GlxOrEgl, GlContextBinding.KindFor(windows: false, linux: true, android: false));
        Assert.Equal(GlContextBinding.Kind.GlesAndroid, GlContextBinding.KindFor(windows: false, linux: false, android: true));
        Assert.Equal(GlContextBinding.Kind.Unsupported, GlContextBinding.KindFor(windows: false, linux: false, android: false));

        // Android is its own branch: it must never fall into the desktop GLX/EGL
        // probe (that would look for libEGL.so.1 and the MNDX extension).
        Assert.NotEqual(GlContextBinding.Kind.GlxOrEgl, GlContextBinding.KindFor(windows: false, linux: false, android: true));
    }

    [Fact]
    public void Android_binding_binds_the_session_with_gles_and_the_android_instance_extension()
    {
        // Handles are never dereferenced by the properties read here.
        var binding = new GlesAndroidBinding(1, 2, 3, 4, 5, 0);

        Assert.Equal("EGL/GLES (Android)", binding.Name);
        Assert.True(binding.UsesGlEs);
        Assert.Equal(GlContextBinding.OpenGlEsExtension, binding.Extensions[0]);
        Assert.Equal("XR_KHR_opengl_es_enable", binding.Extensions[0]);
        Assert.Equal("XR_KHR_android_create_instance", binding.Extensions[1]);
        Assert.Equal(2, binding.Extensions.Count);

        // The runtime validates the swapchain image chain's own structure type.
        Assert.Equal(StructureType.SwapchainImageOpenglESKhr, binding.SwapchainImageType);
    }

    [Fact]
    public void Swapchain_format_prefers_srgb_and_falls_back_to_rgba8_on_both_apis()
    {
        var log = new System.Collections.Generic.List<string>();

        Assert.Equal(0x8C43L, OpenXrPresenter.PickSwapchainFormat([0x8058L, 0x8C43L], gles: true, log.Add));
        Assert.Equal(0x8C43L, OpenXrPresenter.PickSwapchainFormat([0x8C43L], gles: true, log.Add));
        Assert.Equal(0x8058L, OpenXrPresenter.PickSwapchainFormat([0x8058L], gles: true, log.Add));
        Assert.Equal(0x8058L, OpenXrPresenter.PickSwapchainFormat([0x8058L], gles: false, log.Add));

        var thrown = Assert.Throws<VrUnavailableException>(
            () => OpenXrPresenter.PickSwapchainFormat([0x1234L], gles: true, _ => { }));
        Assert.Contains("GL_SRGB8_ALPHA8", thrown.Message);
    }

    // ── item 3: the session-state mapping ────────────────────────────────────

    [Fact]
    public void Session_states_map_to_begin_end_and_teardown()
    {
        Assert.Equal(VrSessionAction.Begin, VrSessionLifecycle.OnStateChanged(SessionState.Ready));
        Assert.Equal(VrSessionAction.End, VrSessionLifecycle.OnStateChanged(SessionState.Stopping));
        Assert.Equal(VrSessionAction.TearDown, VrSessionLifecycle.OnStateChanged(SessionState.Exiting));
        Assert.Equal(VrSessionAction.TearDown, VrSessionLifecycle.OnStateChanged(SessionState.LossPending));
        Assert.Equal(VrSessionAction.None, VrSessionLifecycle.OnStateChanged(SessionState.Idle));
        Assert.Equal(VrSessionAction.None, VrSessionLifecycle.OnStateChanged(SessionState.Synchronized));
        Assert.Equal(VrSessionAction.None, VrSessionLifecycle.OnStateChanged(SessionState.Visible));
        Assert.Equal(VrSessionAction.None, VrSessionLifecycle.OnStateChanged(SessionState.Focused));
    }

    [Fact]
    public void Session_focus_maps_onto_the_p1116_match_pause_latch()
    {
        // READY is where the headset hands the app back; the states after it are
        // the same run of frames and must not resume a second time.
        Assert.Equal(VrMatchAction.Resume, VrSessionLifecycle.OnFocus(SessionState.Ready));
        Assert.Equal(VrMatchAction.None, VrSessionLifecycle.OnFocus(SessionState.Synchronized));
        Assert.Equal(VrMatchAction.None, VrSessionLifecycle.OnFocus(SessionState.Visible));
        Assert.Equal(VrMatchAction.None, VrSessionLifecycle.OnFocus(SessionState.Focused));
        Assert.Equal(VrMatchAction.None, VrSessionLifecycle.OnFocus(SessionState.Idle));

        Assert.Equal(VrMatchAction.Pause, VrSessionLifecycle.OnFocus(SessionState.Stopping));
        Assert.Equal(VrMatchAction.Pause, VrSessionLifecycle.OnFocus(SessionState.Exiting));
        Assert.Equal(VrMatchAction.Pause, VrSessionLifecycle.OnFocus(SessionState.LossPending));
    }

    [Fact]
    public void Every_state_that_stops_the_session_pauses_the_match_too()
    {
        foreach (SessionState state in System.Enum.GetValues<SessionState>())
        {
            VrSessionAction session = VrSessionLifecycle.OnStateChanged(state);
            VrMatchAction match = VrSessionLifecycle.OnFocus(state);
            if (session is VrSessionAction.End or VrSessionAction.TearDown)
                Assert.Equal(VrMatchAction.Pause, match);
            if (session == VrSessionAction.Begin)
                Assert.Equal(VrMatchAction.Resume, match);
        }
    }

    // ── item 3: manifest and lifecycle wiring ────────────────────────────────

    [Fact]
    public void Manifest_declares_the_immersive_class_headtracking_and_controllers()
    {
        var doc = XDocument.Load(Path.Combine(RepoRoot(), "src/Allegiance.ClientCore.Android/Properties/AndroidManifest.xml"));
        var features = doc.Descendants("uses-feature").ToList();

        // Meta, "Application Manifests for Release Builds": immersive (VR) apps
        // require 6DoF head tracking, required="true" version="1".
        var head = features.Single(e => (string?)e.Attribute(Android + "name") == "android.hardware.vr.headtracking");
        Assert.Equal("true", (string?)head.Attribute(Android + "required"));
        Assert.Equal("1", (string?)head.Attribute(Android + "version"));

        // The input is the Touch pair (P1115), so hand tracking is not required.
        var hands = features.Single(e => (string?)e.Attribute(Android + "name") == "oculus.software.handtracking");
        Assert.Equal("false", (string?)hands.Attribute(Android + "required"));

        // glBlitFramebuffer + GL_SRGB8_ALPHA8 are core in GLES 3.0.
        var gles = features.Single(e => (string?)e.Attribute(Android + "glEsVersion") == "0x00030000");
        Assert.Equal("true", (string?)gles.Attribute(Android + "required"));
    }

    [Fact]
    public void The_immersive_activity_is_the_launcher_and_the_panel_activity_is_not()
    {
        var vr = HeadSource("VrActivity.cs");
        Assert.Contains("[Register(\"org.allegiance.client.VrActivity\")]", vr);
        Assert.Contains("com.oculus.intent.category.VR", vr);
        Assert.Contains("Intent.CategoryLauncher", vr);
        Assert.Contains("Intent.ActionMain", vr);
        Assert.Contains("ScreenOrientation = ScreenOrientation.Landscape", vr);
        Assert.Contains("LaunchMode = LaunchMode.SingleTask", vr);
        Assert.Contains("Theme = \"@android:style/Theme.Black.NoTitleBar.Fullscreen\"", vr);

        // The panel keeps the documented 2-D category but no longer claims the
        // launcher role (Horizon OS treats a VR-category activity as immersive,
        // so one activity cannot be both).
        var panel = HeadSource("MainActivity.cs");
        Assert.Contains("com.oculus.intent.category.2D", panel);
        Assert.Contains("Intent.CategoryDefault", panel);
        Assert.DoesNotContain("Intent.CategoryLauncher", panel);
        Assert.Contains("[Register(\"org.allegiance.client.MainActivity\")]", panel);
    }

    [Fact]
    public void Panel_size_overlay_still_carries_the_documented_panel_size()
    {
        var doc = XDocument.Load(Path.Combine(RepoRoot(), "src/Allegiance.ClientCore.Android/Properties/QuestPanelOverlay.xml"));
        var panel = doc.Descendants("activity")
            .Single(e => (string?)e.Attribute(Android + "name") == "org.allegiance.client.MainActivity");
        var layout = panel.Element("layout");
        Assert.NotNull(layout);
        Assert.Equal("1024dp", (string?)layout!.Attribute(Android + "defaultWidth"));
        Assert.Equal("640dp", (string?)layout.Attribute(Android + "defaultHeight"));

        // The immersive activity's one attribute without a .NET equivalent.
        var immersive = doc.Descendants("activity")
            .Single(e => (string?)e.Attribute(Android + "name") == "org.allegiance.client.VrActivity");
        Assert.Equal("false", (string?)immersive.Attribute(Android + "resizeableActivity"));
    }

    [Fact]
    public void Presenter_pauses_and_resumes_the_match_from_the_session_events()
    {
        var source = Source("src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs");
        Assert.Contains("VrSessionLifecycle.OnFocus(changed->State)", source);
        Assert.Contains("RaiseMatchAction(match)", source);
        Assert.Contains("public Action<VrMatchAction>? MatchAction", source);

        var activity = HeadSource("VrActivity.cs");
        Assert.Contains("presenter.MatchAction = action =>", activity);
        Assert.Contains("_game?.NotifyPaused()", activity);
        Assert.Contains("_game?.NotifyResumed()", activity);
    }

    // ── item 1: the loader ───────────────────────────────────────────────────

    [Fact]
    public void Khronos_loader_is_pinned_and_rides_in_the_android_head()
    {
        var csproj = HeadSource("Allegiance.ClientCore.Android.csproj");
        Assert.Contains("<AndroidMavenLibrary Include=\"org.khronos.openxr:openxr_loader_for_android\" Version=\"1.1.65\"", csproj);
        Assert.Contains("Bind=\"false\"", csproj);
        Assert.Contains("../Allegiance.ClientCore.Vr/Allegiance.ClientCore.Vr.csproj", csproj);

        // The VR project must not leak DesktopGL's native payload into the APK:
        // the Android head supplies MonoGame.Framework.Android itself.
        var vr = Source("src/Allegiance.ClientCore.Vr/Allegiance.ClientCore.Vr.csproj");
        Assert.Contains("<PackageReference Include=\"MonoGame.Framework.DesktopGL\" Version=\"3.8.5.1\" PrivateAssets=\"All\"", vr);
    }

    [Fact]
    public void Loader_initialisation_precedes_the_instance_and_chains_the_android_app()
    {
        var source = Source("src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs");
        int init = source.IndexOf("AndroidLoaderInit.Initialize", System.StringComparison.Ordinal);
        int create = source.IndexOf("CreateInstance(xr);", System.StringComparison.Ordinal);
        Assert.True(init >= 0 && create >= 0);
        Assert.True(init < create, "xrInitializeLoaderKHR must run before xrCreateInstance");

        Assert.Contains("InstanceCreateInfoAndroidKHR", source);
        Assert.Contains("info.Next = &androidInfo", source);
        Assert.Contains("AndroidLoaderInit.InstanceCreateInfo(_android)", source);

        var loader = Source("src/Allegiance.ClientCore.Vr/AndroidLoaderInit.cs");
        Assert.Contains("LoaderInitInfoAndroidKhr", loader);
        // P1121: the command is an extension entry point, so it is fetched from
        // the loader's dispatch table with XR_NULL_HANDLE (a direct library
        // export lookup finds nothing in libopenxr_loader.so) and then called.
        Assert.Contains("GetInstanceProcAddr(default(Instance), InitializeLoaderName, &entry)", loader);
        Assert.Contains("initializeLoader((LoaderInitInfoBaseHeaderKHR*)&info)", loader);
        Assert.Contains("StructureType.InstanceCreateInfoAndroidKhr", loader);
    }

    [Fact]
    public void Java_vm_comes_from_the_documented_jni_function_table_slot()
    {
        var jni = HeadSource("AndroidJni.cs");
        Assert.Contains("GetJavaVmSlot = 219", jni);
        Assert.Contains("JniEnvironment.EnvironmentPointer", jni);
        Assert.Contains("new OpenXrAndroidApp(AndroidJni.JavaVm(), Handle)", HeadSource("VrActivity.cs"));
    }

    // ── item 5: the panel fallback ───────────────────────────────────────────

    [Fact]
    public void A_session_that_never_started_keeps_the_game_flat_in_the_immersive_activity()
    {
        var activity = HeadSource("VrActivity.cs");
        Assert.Contains("presenter.Unavailable = reason =>", activity);
        // P1122b — the pre-start failure runs the game flat in this activity: the
        // wording/idempotence moved into VrFallback, and the activity no longer
        // starts the panel or finishes. (P1122's hand-over crashed the process by
        // giving it a second Game.)
        Assert.Contains("TryReport(_presenter?.SessionStarted == true", activity);
        Assert.Contains("running flat in this activity", Source("src/Allegiance.ClientCore.Vr/VrFallback.cs"));
        Assert.DoesNotContain("StartActivity(new Intent(this, typeof(MainActivity)))", activity);
        Assert.DoesNotContain("Finish();", activity);
        Assert.Contains("[android] OpenXR", Source("src/Allegiance.ClientCore.Vr/VrFallback.cs"));

        Assert.Contains("public Action<string>? Unavailable { get; set; }", Source("src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs"));
        Assert.Contains("public bool SessionStarted", Source("src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs"));
    }

    [Fact]
    public void Both_activities_run_the_same_game_through_one_boot()
    {
        Assert.Contains("AndroidGameBoot.Create(this)", HeadSource("MainActivity.cs"));
        Assert.Contains("AndroidGameBoot.Create(this)", HeadSource("VrActivity.cs"));
        var boot = HeadSource("AndroidGameBoot.cs");
        Assert.Contains("Intro = true", boot);
        Assert.Contains("OfflinePanel = true", boot);
        Assert.Contains("ServerArtworkPath = serverArtwork", boot);
    }

    // ── item 4: the controllers ──────────────────────────────────────────────

    [Fact]
    public void Touch_plus_on_quest_3_uses_the_same_oculus_touch_profile_and_one_action_set()
    {
        // Quest 3's Touch Plus controllers speak the OpenXR Touch profile; the
        // catalog is P1115's and is not changed for Android.
        Assert.Equal("/interaction_profiles/oculus/touch_controller", VrActionCatalog.OculusTouch);
        var bindings = VrActionCatalog.Bindings.Where(b => b.Profile == VrActionCatalog.OculusTouch).ToList();
        Assert.Contains(bindings, b => b.Action == VrActionCatalog.Throttle && b.Path == "/user/hand/left/input/thumbstick/y");
        Assert.Contains(bindings, b => b.Action == VrActionCatalog.Select && b.Path == "/user/hand/right/input/trigger/value");
        Assert.Contains(bindings, b => b.Action == VrActionCatalog.Aim && b.Path == "/user/hand/right/input/aim/pose");

        // One action set: the presenter builds it from the shared catalog on every
        // platform, and the Android head adds no table of its own.
        Assert.Contains("new OpenXrActionSet(", Source("src/Allegiance.ClientCore.Vr/OpenXrPresenter.cs"));
        foreach (string head in new[] { "VrActivity.cs", "AndroidGameBoot.cs" })
            Assert.DoesNotContain("VrActionCatalog", HeadSource(head));
    }
}
