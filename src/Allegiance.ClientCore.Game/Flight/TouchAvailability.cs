namespace Allegiance.ClientCore.MonoGame.Flight;

/// <summary>
/// P1113 (Quest Q1) — decides whether the platform has a usable POINTER input
/// path for the P501 touch controls (<see cref="TouchLayout"/> /
/// <see cref="TouchFlightInput"/>) and the menu tap targets.
///
/// MonoGame's Android probe (<c>TouchPanelCapabilities.Initialize</c>) asks only
/// <c>PackageManager.FEATURE_TOUCHSCREEN</c> ("the device's display has a touch
/// screen"). A Meta Quest 3 has no touchscreen: on a 2-D panel app the
/// controller is a pointer, which Horizon OS delivers as ordinary Android
/// pointer/motion events — the documented <c>android.hardware.faketouch</c>
/// class ("The device does not have a touch screen, but does support touch
/// emulation... a mouse or remote control might drive an on-screen cursor",
/// Android <c>&lt;uses-feature&gt;</c> docs). MonoGame still forwards those
/// events: <c>AndroidGamePlatform</c> sets <c>GameView.TouchEnabled = true</c>
/// unconditionally, and <c>AndroidTouchEventManager.OnTouchEvent</c> pushes
/// every <c>MotionEvent</c> into <c>TouchPanel</c> without consulting the
/// feature list. So on Android the pointer path is reachable regardless of the
/// touchscreen probe; on every other head the probe is the whole truth (the
/// browser and DesktopGL builds stay exactly as they were).
///
/// Pure and MonoGame-free so both rules are unit-tested.
/// </summary>
public static class TouchAvailability
{
    /// <summary>
    /// True when the pointer/touch path should be treated as available on this
    /// platform: a reported touchscreen (phone/tablet/emulator), or the Android
    /// head — whose panel pointer arrives as MotionEvents even though the
    /// headset reports no touchscreen.
    /// </summary>
    public static bool IsPointerInputAvailable(bool platformReportsTouchscreen, bool platformIsAndroid)
        => platformReportsTouchscreen || platformIsAndroid;
}
