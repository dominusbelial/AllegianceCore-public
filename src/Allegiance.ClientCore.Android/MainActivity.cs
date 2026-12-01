using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Allegiance.ClientCore.MonoGame;
using Microsoft.Xna.Framework;   // AndroidGameActivity
using System.Reflection;
using XnaKeyboard = Microsoft.Xna.Framework.Input.Keyboard;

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
// so P1117 can launch it by an explicit Intent when OpenXR never started.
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
// Intent starts it — the OpenXR fallback) and DEFAULT, and drops LAUNCHER, the
// hybrid-app shape Meta's own sample uses when it adds a second, immersive
// activity.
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

    // P501 — cached reflection handles for MonoGame.Android's INTERNAL
    // Keyboard.KeyDown/KeyUp (they take an Android View Keycode). See
    // DispatchKeyEvent for why reflection is needed (the vendor-gate workaround).
    private static MethodInfo? _kbKeyDown;
    private static MethodInfo? _kbKeyUp;

    /// <summary>
    /// P501 — fixes the blocker where Android hardware-keyboard events never
    /// reach MonoGame's <c>Keyboard.GetState()</c> (observed 2026-10-02: an
    /// injected <c>adb shell input keyevent KEYCODE_Y</c> produced no ready-check
    /// log line while the same key worked on desktop).
    ///
    /// Root cause (inspected in MonoGame.Framework.Android 3.8.5.1's
    /// <c>MonoGameAndroidGameView.OnKeyDown/OnKeyUp</c>): keys are forwarded to
    /// MonoGame's <c>Keyboard</c> only when <c>IsKeyboard(device)</c> passes —
    /// that requires the event's device to report <c>SOURCE_KEYBOARD|SOURCE_DPAD</c>
    /// <b>and</b> a NON-ZERO vendor/product id. The <c>adb</c>/emulator "virtual"
    /// keyboard (and several cheap keyboards) report vendor/product = 0, so the
    /// gate silently drops every injected key. A real Bluetooth keyboard (nonzero
    /// vendor/product) does pass the gate and reaches the view's focus (MonoGame
    /// requests it on resume) — so real keyboards mostly worked — but the virtual
    /// keyboard that the emulator/ADB and some devices present never did.
    ///
    /// Fix: intercept key events at the Activity's <c>DispatchKeyEvent</c> (the
    /// entry point for every hardware key, virtual or real) and feed the keycode
    /// straight into MonoGame's <c>Keyboard</c> state for ANY keyboard-class
    /// device, bypassing the faulty vendor gate. The call is idempotent (KeyDown
    /// sets a pressed bit; KeyUp clears it), so real keyboards that ALSO reach the
    /// view's OnKeyDown are not double-processed — the state is simply set twice
    /// to the same value. A Bluetooth keyboard thus works too.
    /// </summary>
    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        try
        {
            var device = e?.Device;
            bool isKeyboard = device is not null
                && (device.Sources & InputSourceType.Keyboard) != 0;
            if (isKeyboard)
            {
                _kbKeyDown ??= typeof(XnaKeyboard).GetMethod(
                    "KeyDown", BindingFlags.Static | BindingFlags.NonPublic);
                _kbKeyUp ??= typeof(XnaKeyboard).GetMethod(
                    "KeyUp", BindingFlags.Static | BindingFlags.NonPublic);
                var m = e!.Action == KeyEventActions.Down ? _kbKeyDown : _kbKeyUp;
                m?.Invoke(null, new object[] { e.KeyCode });
            }
        }
        catch
        {
            // Never let input routing take down the game; fall back to base.
        }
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
        // activity stays the P1113 2-D PANEL app and is reached either from the
        // app's own fallback (an OpenXR session that never started) or by an
        // explicit `am start`.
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
