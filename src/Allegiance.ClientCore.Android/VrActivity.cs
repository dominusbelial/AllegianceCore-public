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
/// Fallback (P1122b, option A): every OpenXR failure keeps the game running flat
/// in THIS activity — one activity, one <c>Game</c>, one process. A start failure
/// never starts the panel activity, never finishes this activity and never stops
/// the frame loop; the failed frame sink is dropped by the game's
/// <c>VrFrameSinkHost</c>, which puts back the flat pacing. On a phone or emulator
/// this activity is an ordinary fullscreen landscape LAUNCHER app; on a Quest an
/// OpenXR runtime exists, so the refused-runtime case is the non-Quest one.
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
    private readonly VrFallbackReporter _fallback = new();
    private Game1? _game;
    private OpenXrPresenter? _presenter;
    private bool _loopStopped;

    /// <summary>
    /// P501/P1122b — the flat path is this activity's only path on a phone or
    /// emulator, so it needs the same hardware-key forwarding the panel activity
    /// has: MonoGame's Android view drops keys from devices with vendor/product 0
    /// (the emulator's virtual keyboard, which also carries BACK). See
    /// <see cref="AndroidHardwareKeys"/>.
    /// </summary>
    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        AndroidHardwareKeys.Forward(e);
        return base.DispatchKeyEvent(e!);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var win = Window;
        win?.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.KeepScreenOn);

        OpenXrPresenter? presenter = null;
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
            // P1122b — even a presenter that cannot be constructed is a failure
            // before the session started: log it and still boot the same game
            // flat below. No return: this activity stays the app.
            FallBack($"the OpenXR loader could not be started: {ex.GetType().Name}: {ex.Message}");
        }
        _presenter = presenter;

        if (presenter is not null)
        {
            // P1122b — every presenter failure runs the game flat HERE. A failure
            // before the first frame must not start MainActivity, finish this
            // activity or stop the loop: the P1122 hand-over briefly gave the
            // process two Games, and MonoGame's process-wide state (Game.Instance,
            // Threading) then crashed the frame still queued for the first view.
            // The flat pacing comes back from the VrFrameSinkHost's drop.
            presenter.Unavailable = reason => RunOnUiThread(() => FallBack(reason));

            // The headset's focus gates the local match exactly as the Activity
            // pause does (P1116): the presenter reports the session states as
            // pause/resume.
            presenter.MatchAction = action =>
            {
                if (action == VrMatchAction.Pause) _game?.NotifyPaused();
                else if (action == VrMatchAction.Resume) _game?.NotifyResumed();
            };
        }

        _game = AndroidGameBoot.Create(this);
        if (presenter is not null) _game.AttachVrFrameSink(presenter);

        SetContentView((View)_game.Services.GetService(typeof(View))!);
        _game.Run();
    }

    /// <summary>
    /// P1122b — the presenter is unavailable, before or after the first frame.
    /// Log the reason once and keep the game running flat in this activity:
    /// nothing is stopped and nothing is started. The decision, its wording and
    /// its idempotence live in <see cref="VrFallback"/> /
    /// <see cref="VrFallbackReporter"/> so the fast tier can prove them.
    /// </summary>
    private void FallBack(string reason)
    {
        if (_fallback.TryReport(_presenter?.SessionStarted == true, reason, out string line))
            Console.WriteLine(line);
    }

    /// <summary>
    /// P1122b — cancels MonoGame's frame loop for this activity, on the NORMAL
    /// exit only (<see cref="OnDestroy"/>): a fall-back keeps running, so it must
    /// not stop the loop. On Android, <c>Game.Exit()</c> only backgrounds the task
    /// (<c>AndroidGamePlatform.Exit</c> → <c>MoveTaskToBack</c>), so the loop the
    /// view schedules keeps calling <c>AndroidGameWindow.OnUpdateFrame</c> →
    /// <c>GameView.MakeCurrent()</c> · <c>Game.Tick</c>.
    /// <c>MonoGameAndroidGameView.Stop</c> is the supported way out: it sets the
    /// loop state to <c>Exiting</c> and cancels its token, and a queued frame then
    /// runs <c>Exiting</c> → <c>Exited</c> without touching the GL surface. Safe to
    /// call twice and when no game exists yet.
    /// </summary>
    private void StopGameLoop()
    {
        if (_loopStopped) return;
        _loopStopped = true;
        try
        {
            if (_game?.Services.GetService(typeof(View)) is MonoGameAndroidGameView view)
                view.Stop();
        }
        catch (Exception ex)
        {
            // Disposal may already have dropped the view; the loop is gone then.
            Console.WriteLine($"[android] could not stop the game loop: {ex.GetType().Name}: {ex.Message}");
        }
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
        // P1116 match teardown, then P1122's order for the normal exit: stop the
        // loop before the game is disposed (AndroidGameActivity.OnDestroy disposes
        // it as well). This is the only caller of StopGameLoop since P1122b.
        _game?.NotifyDestroyed();
        _game?.NotifyPaused();
        StopGameLoop();
        _game?.Dispose();          // disposes the VR sink (session, swapchains, blitter)
        _game = null;
        _presenter = null;
        base.OnDestroy();
    }
}
