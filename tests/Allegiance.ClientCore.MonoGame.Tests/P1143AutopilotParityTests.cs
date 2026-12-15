using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1143 — unit proofs for the two desktop autopilot parity fixes (A-01, A-04).
///
/// A-01: native disengages the autopilot on ANY pilot control input — the six
/// thrust keys and TK_FireBooster set bits in <c>buttonsM</c> and the
/// <c>oldButtonsM != buttonsM</c> comparison fires (WinTrek.cpp:8254-8276,
/// TK_ThrustUp/Down being the vertical-strafe keys at :8261-8264), and the
/// fire / missile / booster keys ride <c>js.button1/2/3</c> (SenseJoystick maps
/// TK_FireWeapon/TK_FireMissile/TK_FireBooster onto them, WinTrek.cpp:10876-
/// 10878, 10999-11001) into the same disengage (WinTrek.cpp:8279-8280,
/// 8302-8317). The pre-P1143 desktop/browser check listed only throttle,
/// lateral strafe, pitch, yaw and roll keys — StrafeUp, StrafeDown,
/// Afterburner, Fire and MissileFire did not dump a running autopilot.
/// <see cref="FlightInputState.DisengagesAutopilot"/> is the shared, native-
/// shaped key set both clients now use.
///
/// A-04: native carries the persistent cloak bit through every autopilot frame
/// (<c>buttonsM = GetStateM() &amp; (coastButtonIGC | cloakActiveIGC)</c>,
/// WinTrek.cpp:8234) and the autopilot plan's write mask excludes
/// <c>cloakActiveIGC</c> (Igc/common.cpp:1800-1823), so a cloaked ship stays
/// cloaked while the autopilot flies. The port's autopilot frame sent the plan
/// buttons alone, and the server replaces <c>Ship.StateM</c> wholesale
/// (Server.Dispatch.cs:2596), which cleared CloakActive and decloaked the ship.
/// <see cref="FlightInput.AutopilotStateM"/> carries the latched cloak bit.
///
/// These tests fail to COMPILE against the pre-P1143 sources (the two helpers
/// did not exist), which is the "fails on the old code" direction; the live
/// end-to-end proof of A-04 (cloak survives an autopilot frame, and the old
/// stateM=0 frame decloaks) is <c>P1143CloakAutopilotLiveTests</c>.
/// </summary>
public sealed class P1143AutopilotParityTests
{
    // ── A-01 — the native disengage key set ────────────────────────────────

    /// <summary>Every held key/flag native treats as manual input. The five
    /// marked <c>[A-01]</c> are the ones the pre-P1143 check missed.</summary>
    public static TheoryData<string, FlightInputState> DisengagingKeys => new()
    {
        { "ThrottleForward", new FlightInputState(false, false, false, false, false, false, false, false, false, false) { ThrottleForward = true } },
        { "ThrottleBack",    new FlightInputState(false, false, false, false, false, false, false, false, false, false) { ThrottleBack = true } },
        { "StrafeLeft",      new FlightInputState(false, false, false, false, false, false, false, false, false, false) { StrafeLeft = true } },
        { "StrafeRight",     new FlightInputState(false, false, false, false, false, false, false, false, false, false) { StrafeRight = true } },
        { "StrafeUp [A-01]", new FlightInputState(false, false, false, false, false, false, false, false, false, false) { StrafeUp = true } },
        { "StrafeDown [A-01]", new FlightInputState(false, false, false, false, false, false, false, false, false, false) { StrafeDown = true } },
        { "PitchUp",         new FlightInputState(false, false, false, false, false, false, false, false, false, false) { PitchUp = true } },
        { "PitchDown",       new FlightInputState(false, false, false, false, false, false, false, false, false, false) { PitchDown = true } },
        { "YawLeft",         new FlightInputState(false, false, false, false, false, false, false, false, false, false) { YawLeft = true } },
        { "YawRight",        new FlightInputState(false, false, false, false, false, false, false, false, false, false) { YawRight = true } },
        { "RollLeft",        new FlightInputState(false, false, false, false, false, false, false, false, false, false) { RollLeft = true } },
        { "RollRight",       new FlightInputState(false, false, false, false, false, false, false, false, false, false) { RollRight = true } },
        { "Afterburner [A-01]", new FlightInputState(false, false, false, false, false, false, false, false, false, false) { Afterburner = true } },
        { "Fire [A-01]",     new FlightInputState(false, false, false, false, false, false, false, false, false, false) { Fire = true } },
        { "MissileFire [A-01]", new FlightInputState(false, false, false, false, false, false, false, false, false, false) { MissileFire = true } },
        // P1145 A-01b / P1146 A-01c — a throttle change is manual input (native's
        // bThrottleChange, WinTrek.cpp:8253/11015 → disengage :8302-8317): a
        // throttle key/preset stepped the axis (:10917-10961), the held
        // TK_MatchSpeed re-derived it (:10966-10975), or the stick moved past the
        // deadzone (:10862-10869). P1146: the keyboard/preset/match-speed writers
        // count even when the value does not move — see
        // P1146AutopilotThrottleWriterTests.
        { "throttle writer fired [A-01b]", FlightInputState.None with { Throttle = 0.5f, ThrottleChanged = true } },
        { "match-speed writer fired [A-01b]", FlightInputState.None with { Throttle = 1f, ThrottleChanged = true } },
    };

    [Theory]
    [MemberData(nameof(DisengagingKeys))]
    public void HeldManualKey_DisengagesAutopilot(string key, FlightInputState input)
        => Assert.True(input.DisengagesAutopilot(), $"holding {key} is manual input (native WinTrek.cpp:8254-8280)");

    /// <summary>Latched client state and modifiers are NOT manual input: native
    /// carries cloak/coast across frames (WinTrek.cpp:8234) and only compares
    /// the freshly-sensed thrust/fire bits — a held cloak or vector lock must
    /// not dump a running autopilot.</summary>
    [Theory]
    [MemberData(nameof(NonDisengagingStates))]
    public void NonManualState_DoesNotDisengageAutopilot(string name, FlightInputState input)
        => Assert.False(input.DisengagesAutopilot(), $"{name} is not manual input");

    public static TheoryData<string, FlightInputState> NonDisengagingStates => new()
    {
        { "neutral", FlightInputState.None },
        { "cloak latched", FlightInputState.None with { Cloak = true } },
        { "vector lock latched", FlightInputState.None with { VectorLock = true } },
        { "single-weapon selection", FlightInputState.None with { GroupFire = false, SelectedMount = 2 } },
        { "roll modifier held alone", FlightInputState.None with { RollModifier = true } },
        // P1145 A-01b — a RESTING throttle axis is not pilot input: native's edge
        // test needs the axis to actually move (bThrottleChange is the
        // fabs(new − old) > deadzone comparison at WinTrek.cpp:10862-10869, not a
        // non-zero value), so a held stick or a value left from an earlier frame
        // must not dump — or keep from engaging — the autopilot.
        { "throttle axis at rest", FlightInputState.None with { Throttle = 0.5f } },
        { "throttle axis at full, at rest", FlightInputState.None with { Throttle = 1f } },
    };

    /// <summary>P1146 A-01c — native's throttle-change flag now comes from an
    /// explicit per-frame WRITER set, not from comparing the axis value: the
    /// keyboard/preset/match-speed writers count whether or not the value moves
    /// (WinTrek.cpp:10917-10975, returned at :11015 into <c>bControlsInUse</c> at
    /// :8253), and only the analogue stick's take-over is an edge (:10862-10869).
    /// The writer matrix lives in <c>P1146AutopilotThrottleWriterTests</c>;
    /// this row pins the flag's carrier semantics on the state struct.</summary>
    [Fact]
    public void ThrottleChanged_carrier_is_the_native_disengage_input()
    {
        var changed = FlightInputState.None with { Throttle = 1f, ThrottleChanged = true };
        var resting = FlightInputState.None with { Throttle = 1f };
        Assert.True(changed.DisengagesAutopilot());
        Assert.False(resting.DisengagesAutopilot());
    }

    // ── A-04 — the autopilot frame carries the cloak bit ───────────────────

    [Fact]
    public void AutopilotStateM_CarriesLatchedCloakBit()
        => Assert.Equal(ShipControlState.CloakActive, FlightInput.AutopilotStateM(0, cloakLatched: true));

    [Fact]
    public void AutopilotStateM_NoCloakWhenNotLatched()
        => Assert.Equal(0, FlightInput.AutopilotStateM(0, cloakLatched: false));

    [Fact]
    public void AutopilotStateM_PreservesMovementButtonsAndAddsOnlyCloak()
    {
        const int movement = ShipControlState.ForwardButton | ShipControlState.UpButton;
        int sent = FlightInput.AutopilotStateM(movement, cloakLatched: true);
        Assert.Equal(movement | ShipControlState.CloakActive, sent);
        // nothing else rides along (no weapon/fire/coast bits).
        Assert.Equal(ShipControlState.CloakActive, sent & ~movement);
    }

    /// <summary>The cloak bit the autopilot frame carries is the SAME bit the
    /// manual frame's <see cref="FlightInput.Translate"/> folds in for the
    /// latched cloak toggle — so toggling F mid-autopilot still decloaks on the
    /// next frame (the latch, not the plan, owns the bit).</summary>
    [Fact]
    public void AutopilotStateM_MatchesTranslateCloakBit()
    {
        var manual = FlightInput.Translate(FlightInputState.None with { Cloak = true });
        Assert.Equal(manual.StateM & ShipControlState.CloakActive,
            FlightInput.AutopilotStateM(0, cloakLatched: true) & ShipControlState.CloakActive);
        Assert.NotEqual(0, manual.StateM & ShipControlState.CloakActive);
    }
}
