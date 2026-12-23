using System.Numerics;
using Allegiance.ClientCore.Training;
using Xunit;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-008 — the First Flight script: every step ends on its own condition and not before, in
/// order; a lost ship or an early landing restarts the step; straying turns the ship home.</summary>
[Collection("Training")]
public sealed class MA008FirstFlightTrainingTests : IDisposable
{
    private const float Top = 90f;
    private static readonly Vector3 Station = new(1500, -250, -200);
    private static readonly TargetRef Own = new(ObjectType.Ship, 1);

    private readonly FakeTrainingSite _site = new() { TopSpeed = Top, PlayerDocked = true };
    private readonly FirstFlight _lesson;
    private FirstFlightControls _controls = new()
    {
        Launch = "L", FullThrottle = "\\", ZeroThrottle = "Backspace", TurnUp = "Up", TurnDown = "Down",
        TurnLeft = "Left", TurnRight = "Right", Fire = "Space", Autopilot = "G", MouseFlightToggle = "M",
    };

    public MA008FirstFlightTrainingTests()
    {
        TrainingClock.ResetForTests();
        TrainingController.BeginMission(nativeKeys: false);
        _site.AddObject(ObjectType.Station, FirstFlight.StationId, Station, Vector3.UnitX, 423.5f).SectorId = FirstFlight.Sector;
        Ship.Position = new(1784, -82, -217);
        Ship.Forward = Vector3.UnitY;
        Ship.SectorId = FirstFlight.Sector;
        _site.Ammo[1] = 500;
        _lesson = new FirstFlight(_site, () => _controls);
        _lesson.Start();
        Assert.True(_lesson.ShipLanded()); // the client reports the docked start; the hangar stays usable
    }

    public void Dispose()
    {
        TrainingController.EndMission();
        TrainingClock.ResetForTests();
    }

    private FakeObject Ship => (FakeObject)_site.PlayerShip;

    private bool Frames(int count = 1, float dt = .1f)
    {
        bool over = false;
        for (int i = 0; i < count; i++) { _site.Advance(dt); over = _lesson.Frame(); }
        return over;
    }

    private void Launch() { _site.PlayerDocked = false; Ship.Velocity = new(0, 50, 0); Frames(); }
    private void Speed(float speed) { Ship.Velocity = new(0, speed, 0); Frames(); }
    private void AimAt(TargetRef target)
        => Ship.Forward = Vector3.Normalize(_site.Resolve(target)!.Position - Ship.Position);
    private void ToTurn() { Launch(); Speed(80); Speed(5); }
    private void ToShoot() { ToTurn(); AimAt(_lesson.Target!.Value); Frames(8); }
    private void ToDock() { ToShoot(); _site.DestroyShip(_lesson.Target!.Value.Id); Frames(2); }

    [Fact]
    public void Steps_run_in_order_and_landing_ends_the_lesson()
    {
        var seen = new List<FirstFlightStep> { _lesson.Step };
        Launch(); seen.Add(_lesson.Step);
        Speed(80); Speed(5); seen.Add(_lesson.Step);
        AimAt(_lesson.Target!.Value); Frames(8); seen.Add(_lesson.Step);
        _site.DestroyShip(_lesson.Target!.Value.Id); Frames(); seen.Add(_lesson.Step);
        Assert.Equal(Enum.GetValues<FirstFlightStep>(), seen);
        Assert.False(Frames(20));
        Assert.False(_lesson.ShipLanded()); // the client must not open the hangar over the ending
        Assert.True(_lesson.Frame());
        Assert.Empty(_site.PlayedSounds); // text only
        Assert.Equal(seen.Select(s => FirstFlightPrompts.For(s, _controls)), _site.Messages);
    }

    [Fact]
    public void Launch_step_waits_for_the_ship_to_leave_the_station()
    {
        Ship.Velocity = new(0, 80, 0);
        Frames(50);
        Assert.Equal(FirstFlightStep.Launch, _lesson.Step);
        Launch();
        Assert.Equal(FirstFlightStep.Throttle, _lesson.Step);
        Assert.Equal(TrainingMissionIds.CameraCockpit, _site.DisplayMode);
        Assert.Equal(TrainingMissionIds.OverlaySpeed, _site.HudOverlay);
    }

    [Fact]
    public void Throttle_step_needs_speed_first_and_then_slowing_down()
    {
        Launch();            // the launch itself leaves the ship at 50 of 90
        Speed(5); Speed(59); Speed(5);
        Assert.Equal(FirstFlightStep.Throttle, _lesson.Step);
        Speed(61); Speed(40);
        Assert.Equal(FirstFlightStep.Throttle, _lesson.Step);
        Speed(17);
        Assert.Equal(FirstFlightStep.Turn, _lesson.Step);
        Assert.Equal(TrainingMissionIds.OverlayNone, _site.HudOverlay);
    }

    [Fact]
    public void Turn_step_needs_the_nose_held_on_the_marked_ship()
    {
        ToTurn();
        var target = _lesson.Target!.Value;
        Assert.Equal((Own.Id, TrainingMissionIds.CommandCurrent, target, TrainingMissionIds.CmdGoto), _site.IssuedCommands[^1]);
        Frames(20);
        Assert.Equal(FirstFlightStep.Turn, _lesson.Step);      // it never starts already aimed
        AimAt(target); Frames(3); Ship.Forward = Vector3.UnitY; Frames(20); // sweeping past
        Assert.Equal(FirstFlightStep.Turn, _lesson.Step);
        AimAt(target); Frames(8);
        Assert.Equal(FirstFlightStep.Shoot, _lesson.Step);
    }

    [Fact]
    public void Shoot_step_has_one_inert_target_and_guns_only_then()
    {
        ToTurn();
        Assert.Equal(0, TrainingController.ApproveActions(TrainingMissionIds.WeaponsMask));
        AimAt(_lesson.Target!.Value); Frames(8);
        Assert.Equal(TrainingMissionIds.WeaponsMask, TrainingController.ApproveActions(TrainingMissionIds.WeaponsMask));
        var drone = Assert.Single(_site.Drones);
        Assert.Equal((FirstFlight.TargetHull, 1, 10), (drone.Hull, drone.Side, drone.Pilot));
        Frames(50);
        Assert.Equal(FirstFlightStep.Shoot, _lesson.Step);
        _site.Ammo[1] = 0; Frames(20);
        Assert.Single(_site.ActionsLog, "RepairAndRearm");
        _site.DestroyShip(drone.Id); Frames();
        Assert.Equal(FirstFlightStep.Dock, _lesson.Step);
        Assert.Equal(new TargetRef(ObjectType.Station, FirstFlight.StationId), _site.CommandTargets[Own.Id]);
    }

    [Fact]
    public void A_target_rammed_before_the_shooting_step_is_replaced()
    {
        ToTurn();
        int first = _lesson.Target!.Value.Id;
        _site.DestroyShip(first); Frames(2);
        Assert.Equal(FirstFlightStep.Turn, _lesson.Step);
        Assert.NotEqual(first, _lesson.Target!.Value.Id);
    }

    [Fact]
    public void The_marked_object_stays_selected()
    {
        ToTurn();
        _site.CommandTargets[Own.Id] = new TargetRef(ObjectType.Station, FirstFlight.StationId); // the player picked something else
        Frames(12);
        Assert.Equal(_lesson.Target, _site.CommandTargets[Own.Id]);
    }

    [Theory]
    [InlineData(FirstFlightStep.Throttle)] [InlineData(FirstFlightStep.Turn)]
    [InlineData(FirstFlightStep.Shoot)] [InlineData(FirstFlightStep.Dock)]
    public void A_lost_ship_restarts_the_current_step(FirstFlightStep step)
    {
        if (step == FirstFlightStep.Throttle) { Launch(); Speed(80); }
        else if (step == FirstFlightStep.Turn) ToTurn();
        else if (step == FirstFlightStep.Shoot) ToShoot();
        else ToDock();
        _lesson.ShipDied();
        Ship.SectorId = -1; Frames(10);
        Assert.Equal(step, _lesson.Step);
        int shown = _site.Messages.Count;
        Ship.SectorId = FirstFlight.Sector; Ship.Velocity = Vector3.Zero;
        Assert.True(_lesson.RestoreShip());
        Frames(60);
        Assert.Equal(step, _lesson.Step); // slowing down alone no longer counts: the speed must be reached again
        Assert.Equal(FirstFlightPrompts.For(step, _controls), _site.Messages[shown]);
        if (step == FirstFlightStep.Throttle) { Speed(80); Speed(5); Assert.Equal(FirstFlightStep.Turn, _lesson.Step); }
    }

    [Fact]
    public void Landing_early_opens_the_hangar_and_restarts_the_step_after_the_next_launch()
    {
        Launch(); Speed(80);
        _site.PlayerDocked = true;
        Assert.True(_lesson.ShipLanded());
        Frames(5);
        Assert.Equal(FirstFlightStep.Throttle, _lesson.Step);
        Assert.Equal(FirstFlightPrompts.For(FirstFlightStep.Launch, _controls), _site.Messages[^1]);
        Launch(); Speed(5);
        Assert.Equal(FirstFlightStep.Throttle, _lesson.Step);
        Assert.Equal(FirstFlightPrompts.For(FirstFlightStep.Throttle, _controls), _site.Messages[^1]);
        Speed(80); Speed(5);
        Assert.Equal(FirstFlightStep.Turn, _lesson.Step);
    }

    [Fact]
    public void Straying_turns_the_ship_home_and_gives_the_controls_back()
    {
        ToTurn();
        Ship.Position = Station + new Vector3(9000, 0, 0); Frames();
        Assert.NotEqual(TrainingControlState.Na, TrainingControlState.SetInputControls[TrainingControlState.AxisYaw]);
        Ship.Position = Station + new Vector3(7700, 0, 0); Frames(); // edge to edge: 7000 to 7500 m
        Assert.Equal(TrainingControlState.Na, TrainingControlState.SetInputControls[TrainingControlState.AxisYaw]);
        Assert.Equal(FirstFlightStep.Turn, _lesson.Step);
    }

    [Fact]
    public void Autopilot_key_works_only_in_the_docking_step()
    {
        ToShoot();
        Assert.False(_lesson.RecordKeyPress(TrainingMissionIds.KeyToggleAutoPilot));
        _site.DestroyShip(_lesson.Target!.Value.Id); Frames(2);
        Assert.True(_lesson.RecordKeyPress(TrainingMissionIds.KeyToggleAutoPilot));
        Assert.False(_lesson.RecordKeyPress(TrainingMissionIds.KeySuicide));
    }

    [Fact]
    public void Instruction_repeats_every_30_seconds_and_follows_a_new_binding_at_once()
    {
        Launch();
        int count = _site.Messages.Count;
        Frames(290); Assert.Equal(count, _site.Messages.Count);
        Frames(15); Assert.Equal(count + 1, _site.Messages.Count);
        _controls = _controls with { FullThrottle = "F9" }; Frames();
        Assert.Equal("Press the F9 key for full speed, then the Backspace key to slow down.", _site.Messages[^1]);
    }

    [Fact]
    public void Every_target_spot_can_be_seen_and_reached()
    {
        foreach (var (from, forward) in new[] { (new Vector3(1784, -82, -217), Vector3.UnitY),
            (new Vector3(1215, -438, -227), -Vector3.UnitY), (new Vector3(1784, 1500, -217), Vector3.UnitY),
            (new Vector3(1500, 5000, 0), Vector3.UnitX) })
        {
            var spot = FirstFlight.ChooseSpot(from, forward, Station, 423.5f);
            float angle = MathF.Acos(Vector3.Dot(forward, Vector3.Normalize(spot - from))) * 180 / MathF.PI;
            Assert.True(angle >= 40, $"{from}: only {angle} degrees");
            Assert.True(Vector3.Distance(from, spot) >= 300);
            Assert.True(Vector3.Distance(spot, Station) > 423.5f + 300);
        }
    }

    // ── texts ───────────────────────────────────────────────────────────────

    [Fact]
    public void Stick_and_mouse_players_get_their_own_words()
    {
        var stick = _controls with { StickSteers = true, StickThrottle = true, StickFires = true };
        Assert.Equal("Push the throttle on your stick fully forward, then pull it back to slow down.", FirstFlightPrompts.For(FirstFlightStep.Throttle, stick));
        Assert.Equal("Move your stick until the marked ship is in the center of your screen.", FirstFlightPrompts.For(FirstFlightStep.Turn, stick));
        Assert.Equal("Fly close to the marked ship and hold the trigger on your stick to destroy it.", FirstFlightPrompts.For(FirstFlightStep.Shoot, stick));
        // A stick without a throttle axis or fire button keeps the keyboard for those.
        var plain = _controls with { StickSteers = true };
        Assert.Contains("the \\ key", FirstFlightPrompts.For(FirstFlightStep.Throttle, plain));
        Assert.Contains("the Space key", FirstFlightPrompts.For(FirstFlightStep.Shoot, plain));
        var mouse = _controls with { MouseFlight = true, Fire = "Mouse Left" };
        Assert.StartsWith("Move the mouse until", FirstFlightPrompts.For(FirstFlightStep.Turn, mouse));
        Assert.Contains("the left mouse button", FirstFlightPrompts.For(FirstFlightStep.Shoot, mouse));
        Assert.Contains("the M key", FirstFlightPrompts.For(FirstFlightStep.Shoot, mouse with { MouseFlight = false }));
    }

    [Fact]
    public void Every_text_is_one_printable_sentence_even_with_nothing_bound()
    {
        var bare = new FirstFlightControls();
        var all = new[] { _controls, bare, _controls with { MouseFlight = true }, bare with { ThrottleUp = "Wheel Up", ThrottleDown = "Wheel Down" },
            bare with { ThrottleUp = "=", ThrottleDown = "-" }, bare with { MouseFlightToggle = "V" }, _controls with { Launch = "Ctrl + L" } };
        foreach (var controls in all)
            foreach (var step in Enum.GetValues<FirstFlightStep>())
            {
                string text = FirstFlightPrompts.For(step, controls);
                Assert.EndsWith(".", text);
                Assert.Single(text, c => c == '.');
                Assert.All(text, c => Assert.InRange(c, ' ', '~'));
                Assert.DoesNotContain("  ", text);
                Assert.DoesNotContain("the  key", text);
            }
    }
}
