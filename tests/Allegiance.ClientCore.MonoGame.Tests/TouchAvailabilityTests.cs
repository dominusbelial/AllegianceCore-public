using Allegiance.ClientCore.MonoGame.Flight;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1113 (Quest Q1) — fail-first tests for the pointer-availability rule behind
/// the P501 touch path. On a Meta Quest 2-D panel the controller is a pointer:
/// Horizon OS reports no touchscreen for the headset, yet MonoGame delivers the
/// pointer's motion events to <c>TouchPanel</c>. The old probe
/// (<c>TouchPanel.GetCapabilities().IsConnected</c> = FEATURE_TOUCHSCREEN only)
/// therefore hid the entire touch path on the very device Q1 targets.
/// </summary>
public class TouchAvailabilityTests
{
    [Fact]
    public void Phone_with_a_touchscreen_keeps_the_P501_touch_path()
    {
        Assert.True(TouchAvailability.IsPointerInputAvailable(
            platformReportsTouchscreen: true, platformIsAndroid: true));
    }

    [Fact]
    public void Quest_panel_without_a_touchscreen_still_has_the_pointer_path()
    {
        // Quest 3 reports no android.hardware.touchscreen; the controller pointer
        // arrives as MotionEvents and AndroidGamePlatform enables TouchPanel
        // unconditionally, so the touch path must stay reachable.
        Assert.True(TouchAvailability.IsPointerInputAvailable(
            platformReportsTouchscreen: false, platformIsAndroid: true));
    }

    [Theory]
    [InlineData(true, false)]   // desktop with a touchscreen (Windows tablet)
    [InlineData(false, false)]  // DesktopGL / browser: no touch, keyboard base layer untouched
    public void Non_Android_heads_keep_the_exact_capability_answer(bool reportedTouchscreen, bool isAndroid)
    {
        Assert.Equal(reportedTouchscreen,
            TouchAvailability.IsPointerInputAvailable(reportedTouchscreen, isAndroid));
    }
}
