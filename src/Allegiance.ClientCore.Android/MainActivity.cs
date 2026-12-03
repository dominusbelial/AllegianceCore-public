using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Allegiance.ClientCore.MonoGame;
using Microsoft.Xna.Framework;   // AndroidGameActivity

namespace Allegiance.ClientCore.Android;

/// <summary>
/// P499 — the Android head's single entry Activity. It boots the SAME shared
/// <see cref="Game1"/> the DesktopGL head runs (so the phone and the desktop
/// client speak the same protocol to the same server → cross-play), feeding it
/// an <see cref="AndroidAssetSource"/> over the packed artwork and the connect
/// target from <c>Assets/connect.json</c>.
///
/// Landscape, immersive fullscreen and keep-screen-on are applied here;
/// Bluetooth gamepads need no runtime permission (HID input arrives through
/// MonoGame's GamePad API and drives the flight controls / dock navigation
/// implemented in the shared library — see GamePadFlightRoles +
/// Game1.ApplyGamePadFlight).
///
/// Lifecycle (P499, extended by P1116 item 4): OnPause pauses a local skirmish
/// (its server, bots and loopback socket live in this process) or closes a
/// multiplayer wire session cleanly (<see cref="Game1.NotifyPaused"/>), OnResume
/// resumes the paused skirmish or offers a reconnect (<see cref="Game1.NotifyResumed"/>),
/// OnDestroy stops the local match then disposes the game, and the Activity is NOT
/// recreated on rotation (ConfigurationChanges), so players stay seated like the
/// P480 desktop path.
/// </summary>
// P1113 (Quest Q1) — a stable Java name for the activity so the Horizon OS
// panel-size manifest overlay (Properties/QuestPanelOverlay.xml) can key its
// <layout> element onto this activity instead of the generated crc64 name, and
// so it can be started by an explicit Intent for development (P1122b: an OpenXR
// failure keeps running flat in VrActivity and no longer starts this activity).
[Register("org.allegiance.client.MainActivity")]
[Activity(
    Label = "Allegiance",
    Exported = true,
    Theme = "@android:style/Theme.NoTitleBar.Fullscreen",
    ScreenOrientation = ScreenOrientation.Landscape,
    ConfigurationChanges = ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.Keyboard)]
// P1113 (Quest Q1) — the activity is a 2-D PANEL activity on Meta Horizon OS.
// The documented identifier is the intent-filter category
// com.oculus.intent.category.2D. P1117 keeps it that way and moves the LAUNCHER
// role to the immersive activity (VrActivity): Meta documents that "Horizon OS
// treats an activity that declares [com.oculus.intent.category.VR] as immersive
// rather than as a panel" (Android Manifest Settings), so the panel and the
// immersive app cannot be one activity. The filter keeps MAIN (an explicit
// Intent starts it — the development entry since P1122b stopped the automatic
// OpenXR fall-back) and DEFAULT, and drops LAUNCHER, the hybrid-app shape Meta's
// own sample uses when it adds a second, immersive activity.
[IntentFilter(
    new[] { Intent.ActionMain },
    Categories = new[]
    {
        Intent.CategoryDefault,                     // implicit-intent matching
        "com.oculus.intent.category.2D",            // this is a PANEL activity
    })]
public class MainActivity : AndroidGameActivity
{
    private Game1? _game;

    /// <summary>
    /// P501 — hardware-key forwarding, shared with the immersive activity
    /// (<see cref="VrActivity"/>) since P1122b made that activity the flat app on
    /// a phone/emulator. See <see cref="AndroidHardwareKeys"/> for the vendor-gate
    /// root cause and why the call is safe to repeat.
    /// </summary>
    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        AndroidHardwareKeys.Forward(e);
        return base.DispatchKeyEvent(e!);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Fullscreen + keep-screen-on via the window flags. (Deliberately no
        // SystemUiVisibility/ImmersiveSticky here: that triggers Android's
        // "Viewing full screen" one-shot tooltip overlay over the game and adds
        // nothing the Fullscreen flag doesn't already do for a sideloaded head.)
        var win = Window;
        win?.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.KeepScreenOn);

        // P1117 — the connect profile, the extracted server artwork and the
        // skirmish setup landing view now live in AndroidGameBoot, so the
        // immersive activity (VrActivity) boots the identical game. This
        // activity stays the P1113 2-D PANEL app and is reached by an explicit
        // `am start` for development: since P1122b an OpenXR failure keeps
        // running flat in VrActivity and no longer starts this activity.
        _game = AndroidGameBoot.Create(this);

        SetContentView((View)_game.Services.GetService(typeof(View))!);
        _game.Run();
    }

    protected override void OnPause()
    {
        // P499/P1116 — a live multiplayer session is closed cleanly on background;
        // a local skirmish is PAUSED instead (its server, bots and loopback socket
        // live in this process, so closing the wire would kill the match).
        _game?.NotifyPaused();
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _game?.NotifyResumed();  // resume the local skirmish / offer reconnect on foreground
    }

    protected override void OnDestroy()
    {
        // P1116 — stop a local skirmish cleanly (host disposed, bot loops joined,
        // loopback port released) before the game's own teardown.
        _game?.NotifyDestroyed();
        _game?.NotifyPaused();
        _game?.Dispose();
        _game = null;
        base.OnDestroy();
    }
}
