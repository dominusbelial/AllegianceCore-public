using Android.Views;
using System.Reflection;
using XnaKeyboard = Microsoft.Xna.Framework.Input.Keyboard;

namespace Allegiance.ClientCore.Android;

/// <summary>
/// P501 — feeds Android hardware-key events into MonoGame's <c>Keyboard</c>
/// state, bypassing MonoGame's vendor gate. Both of the head's activities use
/// it: the panel activity (<see cref="MainActivity"/>) and the immersive one
/// (<see cref="VrActivity"/>) — since P1122b the immersive activity is the flat
/// app on a phone or emulator, so it needs the same keyboard routing.
///
/// <para><b>Why.</b> Observed 2026-10-02: an injected
/// <c>adb shell input keyevent KEYCODE_Y</c> produced no ready-check log line
/// while the same key worked on desktop. Root cause (inspected in
/// MonoGame.Framework.Android 3.8.5.1's
/// <c>MonoGameAndroidGameView.OnKeyDown/OnKeyUp</c>): keys are forwarded to
/// MonoGame's <c>Keyboard</c> only when <c>IsKeyboard(device)</c> passes — that
/// requires the event's device to report <c>SOURCE_KEYBOARD|SOURCE_DPAD</c>
/// <b>and</b> a NON-ZERO vendor/product id. The <c>adb</c>/emulator "virtual"
/// keyboard (and several cheap keyboards) report vendor/product = 0, so the gate
/// silently drops every injected key. A real Bluetooth keyboard (nonzero
/// vendor/product) does pass the gate and reaches the view's focus (MonoGame
/// requests it on resume) — so real keyboards mostly worked — but the virtual
/// keyboard that the emulator/ADB and some devices present never did.</para>
///
/// <para><b>Fix.</b> Intercept key events at the Activity's
/// <c>DispatchKeyEvent</c> (the entry point for every hardware key, virtual or
/// real) and feed the keycode straight into MonoGame's <c>Keyboard</c> state for
/// ANY keyboard-class device, bypassing the faulty vendor gate. The call is
/// idempotent (KeyDown sets a pressed bit; KeyUp clears it), so real keyboards
/// that ALSO reach the view's OnKeyDown are not double-processed — the state is
/// simply set twice to the same value. A Bluetooth keyboard thus works too.</para>
/// </summary>
internal static class AndroidHardwareKeys
{
    // Cached reflection handles for MonoGame.Android's INTERNAL
    // Keyboard.KeyDown/KeyUp (they take an Android Keycode; P501).
    private static MethodInfo? _keyDown;
    private static MethodInfo? _keyUp;

    /// <summary>Forwards one key event when it comes from a keyboard-class
    /// device. Never throws: input routing must not take the game down.</summary>
    public static void Forward(KeyEvent? e)
    {
        try
        {
            var device = e?.Device;
            bool isKeyboard = device is not null
                && (device.Sources & InputSourceType.Keyboard) != 0;
            if (!isKeyboard) return;

            _keyDown ??= typeof(XnaKeyboard).GetMethod(
                "KeyDown", BindingFlags.Static | BindingFlags.NonPublic);
            _keyUp ??= typeof(XnaKeyboard).GetMethod(
                "KeyUp", BindingFlags.Static | BindingFlags.NonPublic);
            var method = e!.Action == KeyEventActions.Down ? _keyDown : _keyUp;
            method?.Invoke(null, new object[] { e.KeyCode });
        }
        catch
        {
            // Never let input routing take down the game; the base activity still
            // sees the event.
        }
    }
}
