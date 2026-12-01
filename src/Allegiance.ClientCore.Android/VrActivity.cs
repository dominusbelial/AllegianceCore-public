using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.Vr;
using Microsoft.Xna.Framework;   // AndroidGameActivity

namespace Allegiance.ClientCore.Android;

/// <summary>
/// P1117 (Quest Q5) — the immersive Meta Horizon OS activity. It runs the same
/// <see cref="Game1"/> the panel activity runs, with an <see cref="OpenXrPresenter"/>
/// attached: MonoGame's own EGL/GLES context is handed to the Quest's OpenXR
/// runtime (<c>XR_KHR_opengl_es_enable</c>), and the game draws the scene and the
/// HUD once per eye into the headset's projection layer, flown by the P1115 Touch
/// controller action set unchanged.
///
/// Manifest shape (all cited in the report): the LAUNCHER filter carries
/// <c>com.oculus.intent.category.VR</c> — "For OpenXR apps, an additional category
/// named com.oculus.intent.category.VR is required under intent-filter" (Meta,
/// Application Manifests for Release Builds) — landscape, the black full-screen
/// theme, <c>singleTask</c> and the configuration-change set Meta documents for
/// immersive activities (Android Manifest Settings; the document also notes that
/// Horizon OS treats an activity declaring that category as immersive rather than
/// a panel, which is why the 2-D panel stays in <see cref="MainActivity"/>).
///
/// Fallback: an OpenXR session that never shows a frame is not a start failure the
/// user should be left inside, so the activity logs why and hands over to the
/// P1113 panel app (this activity finishes).
/// </summary>
[Register("org.allegiance.client.VrActivity")]
[Activity(
    Label = "Allegiance",
    Exported = true,
    Theme = "@android:style/Theme.Black.NoTitleBar.Fullscreen",
    ScreenOrientation = ScreenOrientation.Landscape,
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.ScreenLayout
        | ConfigChanges.UiMode
        | ConfigChanges.Density
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.Keyboard
        | ConfigChanges.Navigation)]
[IntentFilter(
    new[] { Intent.ActionMain },
    Categories = new[]
    {
        Intent.CategoryLauncher,                  // the Horizon OS library entry
        "com.oculus.intent.category.VR",          // an IMMERSIVE OpenXR activity
    })]
public class VrActivity : AndroidGameActivity
{
    private Game1? _game;
    private OpenXrPresenter? _presenter;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var win = Window;
        win?.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.KeepScreenOn);

        OpenXrPresenter presenter;
        try
        {
            // VR is this activity's mode, not a switch: no --vr, no env var. The
            // loader is the Khronos AAR's libopenxr_loader.so inside the APK, and
            // it must be told the app's JavaVM and Activity before any other call.
            presenter = new OpenXrPresenter(
                new VrOptions(Enabled: true, LoaderPath: null),
                new OpenXrAndroidApp(AndroidJni.JavaVm(), Handle));
        }
        catch (Exception ex)
        {
            FallBack($"the OpenXR loader could not be started: {ex.GetType().Name}: {ex.Message}");
            return;
        }
        _presenter = presenter;

        // A failure after the headset has shown frames is a lost session, not a
        // failed start; the game keeps running flat in this activity and the log
        // says so. A failure before that means OpenXR never took the app, and the
        // panel app is what the user should see.
        presenter.Unavailable = reason =>
        {
            if (presenter.SessionStarted)
            {
                Console.WriteLine($"[android] OpenXR session lost after it started: {reason}");
                return;
            }
            RunOnUiThread(() => FallBack(reason));
        };

        // The headset's focus gates the local match exactly as the Activity pause
        // does (P1116): the presenter reports the session states as pause/resume.
        presenter.MatchAction = action =>
        {
            if (action == VrMatchAction.Pause) _game?.NotifyPaused();
            else if (action == VrMatchAction.Resume) _game?.NotifyResumed();
        };

        _game = AndroidGameBoot.Create(this);
        _game.AttachVrFrameSink(presenter);

        SetContentView((View)_game.Services.GetService(typeof(View))!);
        _game.Run();
    }

    /// <summary>Logs the reason and runs the app as the P1113 2-D panel app.</summary>
    private void FallBack(string reason)
    {
        Console.WriteLine($"[android] OpenXR unavailable ({reason}); running the 2-D panel app");
        try
        {
            StartActivity(new Intent(this, typeof(MainActivity)));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[android] could not start the panel app: {ex.GetType().Name}: {ex.Message}");
        }
        Finish();
    }

    protected override void OnPause()
    {
        // P1116 — close a multiplayer wire cleanly / pause a local skirmish; the
        // runtime moves the session to STOPPING on its own and the presenter ends
        // it when it next polls.
        _game?.NotifyPaused();
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _game?.NotifyResumed();
    }

    protected override void OnDestroy()
    {
        _game?.NotifyDestroyed();
        _game?.NotifyPaused();
        _game?.Dispose();          // disposes the VR sink (session, swapchains, blitter)
        _game = null;
        _presenter = null;
        base.OnDestroy();
    }
}
