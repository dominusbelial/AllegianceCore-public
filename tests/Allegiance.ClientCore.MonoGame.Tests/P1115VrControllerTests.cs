using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.ClientCore.Vr;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>P1115 — the touch controller's mapping onto the flight path and the
/// menu pointer, proven without an OpenXR runtime: the action table, the stick
/// and grip roles (through the pad mapper and the same dead zone/latch), the
/// strafe threshold, the menu hold, the ray-to-quad hit and its pixels.</summary>
public sealed class P1115VrControllerTests
{
    private static VrControllerState State(
        float throttle = 0f, float strafe = 0f, float pitch = 0f, float yaw = 0f,
        float rollLeft = 0f, float rollRight = 0f, bool select = false, bool missile = false,
        bool afterburner = false, bool next = false, bool previous = false, bool nearest = false,
        bool menu = false, bool aimValid = false, Vector3? aimOrigin = null, Vector3? aimDirection = null) =>
        new(Tracked: true, Throttle: throttle, Strafe: strafe, Pitch: pitch, Yaw: yaw,
            RollLeft: rollLeft, RollRight: rollRight, Select: select, Missile: missile,
            Afterburner: afterburner, NextTarget: next, PreviousTarget: previous,
            NearestTarget: nearest, Menu: menu, Recenter: false,
            AimValid: aimValid, AimOrigin: aimOrigin ?? Vector3.Zero,
            AimDirection: aimDirection ?? -Vector3.UnitZ);

    // ── the action table ─────────────────────────────────────────────────────

    [Fact]
    public void ActionTable_IsConsistent()
    {
        Assert.Empty(VrActionCatalog.Validate());
    }

    [Theory]
    [InlineData(VrActionCatalog.OculusTouch)]
    [InlineData(VrActionCatalog.MixedReality)]
    [InlineData(VrActionCatalog.WindowsMixedReality)]
    public void FlightProfiles_CarryEveryFlightAction(string profile)
    {
        var bound = VrActionCatalog.ForProfile(profile);
        foreach (string action in new[]
                 {
                     VrActionCatalog.Throttle, VrActionCatalog.Strafe, VrActionCatalog.Pitch, VrActionCatalog.Yaw,
                     VrActionCatalog.RollLeft, VrActionCatalog.RollRight, VrActionCatalog.Select,
                     VrActionCatalog.Missile, VrActionCatalog.Menu, VrActionCatalog.Recenter, VrActionCatalog.Aim,
                 })
            Assert.Contains(bound, b => b.Action == action);
    }

    [Fact]
    public void SimpleController_CarriesSelectMenuGripAndAim()
    {
        var bound = VrActionCatalog.ForProfile(VrActionCatalog.Simple);
        foreach (string action in new[]
                 {
                     VrActionCatalog.Select, VrActionCatalog.Menu, VrActionCatalog.RollLeft,
                     VrActionCatalog.RollRight, VrActionCatalog.Aim,
                 })
            Assert.Contains(bound, b => b.Action == action);
        // Its three controls cannot carry sticks or face buttons; the touch
        // profile is the full one.
        Assert.DoesNotContain(bound, b => b.Action == VrActionCatalog.Throttle);
        Assert.DoesNotContain(bound, b => b.Action == VrActionCatalog.NextTarget);
    }

    [Fact]
    public void EveryBindingUsesAnAbsoluteComponentPath()
    {
        foreach (var binding in VrActionCatalog.Bindings)
        {
            Assert.StartsWith("/user/hand/", binding.Path);
            Assert.True(binding.Path.Contains("/input/") || binding.Path.Contains("/output/"), binding.Path);
        }
    }

    // ── the flight mapping ───────────────────────────────────────────────────

    [Fact]
    public void Sticks_MapToThePadRoles()
    {
        // Left stick = throttle (y) + strafe (x); right stick = yaw (x) + pitch (y).
        var axes = VrFlightMapping.Axes(State(throttle: 0.8f, strafe: 0.6f, yaw: -0.5f, pitch: 0.4f));
        var pad = GamePadFlightRoles.Gather(0f, 0.8f, -0.5f, 0.4f, GamePadFlightRoles.DefaultLayout);
        Assert.Equal(pad, axes);
    }

    [Fact]
    public void Grips_RollRightPositive()
    {
        Assert.Equal(1f, VrFlightMapping.Axes(State(rollRight: 1f)).Roll);
        Assert.Equal(-1f, VrFlightMapping.Axes(State(rollLeft: 1f)).Roll);
        Assert.Equal(0f, VrFlightMapping.Axes(State(rollLeft: 0.4f, rollRight: 0.4f)).Roll);
        // Both grips at once cancel, so a grab-and-turn does not roll.
        Assert.Equal(0f, VrFlightMapping.Axes(State(rollLeft: 1f, rollRight: 1f)).Roll);
    }

    [Fact]
    public void Strafe_IsDigitalPastTheThreshold()
    {
        Assert.Equal(0, VrFlightMapping.StrafeBits(0.2f));
        Assert.Equal(0, VrFlightMapping.StrafeBits(-0.49f));
        Assert.Equal(ShipControlState.RightButton, VrFlightMapping.StrafeBits(0.5f));
        Assert.Equal(ShipControlState.RightButton, VrFlightMapping.StrafeBits(1f));
        Assert.Equal(ShipControlState.LeftButton, VrFlightMapping.StrafeBits(-0.5f));
        Assert.Equal(ShipControlState.LeftButton, VrFlightMapping.StrafeBits(-1f));
    }

    [Fact]
    public void DeadZoneAndThrottleLatch_AreTheSameAsThePad()
    {
        // The controller the game feeds: the pad's own JoystickFlightController.
        var vr = new JoystickFlightController();
        var pad = new JoystickFlightController();

        var tiny = VrFlightMapping.Axes(State(yaw: 0.02f, pitch: -0.02f));
        var vrTiny = vr.Update(tiny);
        var padTiny = pad.Update(GamePadFlightRoles.Gather(0f, 0f, 0.02f, -0.02f, GamePadFlightRoles.DefaultLayout));
        Assert.False(vrTiny.YawActive);
        Assert.False(vrTiny.PitchActive);
        Assert.Equal(padTiny, vrTiny);

        // The first throttle sample only sets the pad's baseline (native's
        // latch, WinTrek.cpp:10855-10882): the keys keep the throttle.
        Assert.Null(vr.Update(VrFlightMapping.Axes(State())).ThrottleOverride);
        // A stick past the dead zone seizes it; the pad and the controller agree.
        var axesFull = VrFlightMapping.Axes(State(throttle: 1f));
        var vrFull = vr.Update(axesFull);
        var padFull = pad.Update(GamePadFlightRoles.Gather(0f, 1f, 0f, 0f, GamePadFlightRoles.DefaultLayout));
        Assert.Equal(padFull, vrFull);
        Assert.Equal(1f, vrFull.ThrottleOverride!.Value, 3);
        Assert.True(vrFull.TurnAxesActive == false);
    }

    [Fact]
    public void NothingHeld_KeepsTheCommandAlone()
    {
        var axes = VrFlightMapping.Axes(VrControllerState.None);
        Assert.Equal(JoystickAxes.None, axes);
        Assert.False(VrControllerState.None.AnyFlightInput);
        Assert.True(State(select: true).AnyFlightInput);
        Assert.True(State(throttle: 0.1f).AnyFlightInput);
    }

    // ── the menu button ──────────────────────────────────────────────────────

    [Fact]
    public void MenuTap_OpensTheMenu()
    {
        var button = new VrMenuButton();
        Assert.Equal(new VrMenuButton.Edges(false, false), button.Observe(true, 0.0));   // press
        Assert.Equal(new VrMenuButton.Edges(false, false), button.Observe(true, 0.2));   // held briefly
        Assert.Equal(new VrMenuButton.Edges(true, false), button.Observe(false, 0.1));   // release = tap
        Assert.Equal(new VrMenuButton.Edges(false, false), button.Observe(false, 0.1));
    }

    [Fact]
    public void MenuHold_RecentresOnce()
    {
        var button = new VrMenuButton();
        button.Observe(true, 0.0);
        button.Observe(true, 0.5);
        Assert.Equal(new VrMenuButton.Edges(false, false), button.Observe(true, 0.1));
        Assert.Equal(new VrMenuButton.Edges(false, true), button.Observe(true, 0.3));    // past 0.8 s
        Assert.Equal(new VrMenuButton.Edges(false, false), button.Observe(true, 1.0));   // only once
        Assert.Equal(new VrMenuButton.Edges(false, false), button.Observe(false, 0.1)); // no menu tap
    }

    [Fact]
    public void MenuHold_AcrossAFrameDropStillRecentres()
    {
        var button = new VrMenuButton();
        button.Observe(true, 0.0);
        Assert.Equal(new VrMenuButton.Edges(false, true), button.Observe(true, 2.0));
    }

    // ── the pointer ──────────────────────────────────────────────────────────

    private static readonly (Vector3 TopLeft, Vector3 TopRight, Vector3 BottomLeft, Vector3 BottomRight) Flat =
        VrScreenPointer.FlatCorners(1280, 720);

    [Fact]
    public void RayThroughTheCentre_HitsTheCentrePixel()
    {
        Assert.True(VrScreenPointer.TryHit(Vector3.Zero, -Vector3.UnitZ, Flat.TopLeft, Flat.TopRight,
            Flat.BottomLeft, Flat.BottomRight, out var uv));
        Assert.Equal(0.5f, uv.X, 3);
        Assert.Equal(0.5f, uv.Y, 3);
        Assert.Equal((640, 360), VrScreenPointer.Pixel(uv, 1280, 720));
    }

    [Fact]
    public void AimedAtTheTopLeftCorner_LandsOnPixelZero()
    {
        var target = Flat.TopLeft + (Flat.TopLeft - Vector3.Zero) * 0.0f; // the corner itself
        var direction = Vector3.Normalize(target - new Vector3(-0.1f, 0.1f, 0f));
        Assert.True(VrScreenPointer.TryHit(new Vector3(-0.1f, 0.1f, 0f), direction, Flat.TopLeft, Flat.TopRight,
            Flat.BottomLeft, Flat.BottomRight, out var uv));
        Assert.Equal(0f, uv.X, 3);
        Assert.Equal(0f, uv.Y, 3);
        Assert.Equal((0, 0), VrScreenPointer.Pixel(uv, 1280, 720));
    }

    [Fact]
    public void RayPastTheEdge_Misses()
    {
        // Aimed left of the screen: it crosses the plane outside the quad.
        var aim = Vector3.Normalize(new Vector3(-3f, 0f, -2f));
        Assert.False(VrScreenPointer.TryHit(Vector3.Zero, aim, Flat.TopLeft, Flat.TopRight,
            Flat.BottomLeft, Flat.BottomRight, out _));
        // The flat quad is 2.4 m wide at 2 m, so 3 m to the left at the plane is outside it.
        Assert.Equal(1.2f, Flat.TopRight.X, 3);
        Assert.Equal(-2f, Flat.TopLeft.Z, 3);
    }

    [Fact]
    public void RayAwayFromTheScreen_Misses()
    {
        Assert.False(VrScreenPointer.TryHit(Vector3.Zero, Vector3.UnitZ, Flat.TopLeft, Flat.TopRight,
            Flat.BottomLeft, Flat.BottomRight, out _));
    }

    [Fact]
    public void ParallelRay_Misses()
    {
        Assert.False(VrScreenPointer.TryHit(new Vector3(0f, 0f, -2f), Vector3.UnitX, Flat.TopLeft, Flat.TopRight,
            Flat.BottomLeft, Flat.BottomRight, out _));
    }

    [Fact]
    public void ModalPanel_IsWhereDockedScreensAreDrawn()
    {
        var modal = VrScreenPointer.ModalCorners(1280, 720);
        Assert.Equal(0f, modal.TopLeft.Z + Allegiance.ClientCore.Vr.VirtualScreen.DistanceMetres, 3);
        Assert.Equal(VrHudZones.ModalPanel.WidthMetres / 2f, modal.TopRight.X, 3);
        Assert.True(VrScreenPointer.TryHit(Vector3.Zero, -Vector3.UnitZ, modal.TopLeft, modal.TopRight,
            modal.BottomLeft, modal.BottomRight, out var uv));
        Assert.Equal(0.5f, uv.X, 3);
    }

    [Fact]
    public void FlatQuad_MatchesThePresentersVirtualScreen()
    {
        // The presenter builds the flat quad from VirtualScreen's constants; the
        // pointer must hit the same quad, so the two sets of numbers are pinned.
        Assert.Equal(Allegiance.ClientCore.Vr.VirtualScreen.DistanceMetres, VrScreenPointer.FlatDistanceMetres);
        Assert.Equal(Allegiance.ClientCore.Vr.VirtualScreen.WidthMetres, VrScreenPointer.FlatWidthMetres);
        var (width, height) = Allegiance.ClientCore.Vr.VirtualScreen.SizeMetres(1280, 720);
        Assert.Equal(width / 2f, Flat.TopRight.X, 3);
        Assert.Equal(height / 2f, Flat.TopLeft.Y, 3);
    }

    [Fact]
    public void PixelMapping_StaysInsideTheImage()
    {
        Assert.Equal((1279, 719), VrScreenPointer.Pixel(new Vector2(1f, 1f), 1280, 720));
        Assert.Equal((0, 0), VrScreenPointer.Pixel(new Vector2(0f, 0f), 1280, 720));
    }

    // ── the seam ─────────────────────────────────────────────────────────────

    private sealed class Pacing : IVrPacingTarget
    {
        public bool FixedTimeStep { get; set; } = true;
        public TimeSpan InactiveSleep { get; set; } = TimeSpan.FromMilliseconds(20);
        public void DisableVsync() { }
    }

    private sealed class ControllerSink : IVrFrameSink
    {
        public VrControllerState Controllers { get; set; } = VrControllerState.None;
        public bool Failed => false;
        public VrStereoFrame? BeginFrame() => null;
        public void SubmitFrame(int backBufferWidth, int backBufferHeight, VrEyeImages eyes) { }
        public void Dispose() { }
    }

    [Fact]
    public void TheHostPassesTheControllersThrough()
    {
        var host = new VrFrameSinkHost(new Pacing(), _ => { });
        Assert.Equal(VrControllerState.None, host.Controllers);
        var sink = new ControllerSink { Controllers = State(throttle: 0.5f) };
        host.Attach(sink);
        Assert.Equal(0.5f, host.Controllers.Throttle);
    }
}
