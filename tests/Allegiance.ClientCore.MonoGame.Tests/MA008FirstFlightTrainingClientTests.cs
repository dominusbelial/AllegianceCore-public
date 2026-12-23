using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Training;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;
using static Allegiance.ClientCore.Training.TrainingMissionIds;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-008 — the client side of First Flight: prompts follow the live bindings, the native list
/// and its recommendation are untouched, and the hand-off offers exactly two choices.</summary>
[Collection("Training")]
public sealed class MA008FirstFlightTrainingClientTests
{
    private static ActionMap Map(InputLayout layout = InputLayout.Port) => new(InputActionCatalog.Definitions, layout);

    private static string Text(FirstFlightStep step, ActionMap map, bool mouse = false, JoystickBindingFrame stick = default)
        => FirstFlightPrompts.For(step, Game1.FirstFlightControlsFor(map, mouse, stick));

    [Fact]
    public void Prompt_audit_matches_the_shipped_default_keys()
    {
        Assert.Equal(Enum.GetValues<FirstFlightStep>(), TrainingPromptAudit.FirstFlight.Select(p => p.Step));
        foreach (var prompt in TrainingPromptAudit.FirstFlight)
        {
            Assert.Equal(prompt.DefaultText, Text(prompt.Step, Map()));
            foreach (string action in prompt.Actions)
                Assert.Contains(Map().LabelOf(action), prompt.DefaultText);
        }
    }

    [Fact]
    public void Rebound_keys_are_the_ones_named()
    {
        var map = Map();
        Keys[] free = [Keys.F13, Keys.F14, Keys.F15, Keys.F16, Keys.F17, Keys.F18, Keys.F19, Keys.F20, Keys.F21];
        int next = 0;
        foreach (var prompt in TrainingPromptAudit.FirstFlight)
        {
            var old = prompt.Actions.Select(map.LabelOf).ToArray();
            foreach (string action in prompt.Actions)
                map.SetBinding(action, new KeyBinding(free[next++], InputModifiers.None), force: true);
            string text = Text(prompt.Step, map);
            foreach (string action in prompt.Actions) Assert.Contains(map.LabelOf(action), text);
            foreach (string label in old) Assert.DoesNotContain($"the {label} key", text);
        }
    }

    [Fact]
    public void Classic_Allegiance_layout_names_its_mouse_and_its_autopilot_key()
    {
        var map = Map(InputLayout.Native);
        Assert.StartsWith("Move the mouse until", Text(FirstFlightStep.Turn, map, mouse: true));
        Assert.Contains("hold the left mouse button", Text(FirstFlightStep.Shoot, map, mouse: true));
        Assert.Contains($"the {map.LabelOf("ToggleAutopilot")} key", Text(FirstFlightStep.Dock, map));
        foreach (var step in Enum.GetValues<FirstFlightStep>())
            Assert.DoesNotContain("Controls menu", Text(step, map, mouse: true));
    }

    [Fact]
    public void A_connected_stick_is_named_for_what_it_controls()
    {
        var resolver = new JoystickBindingResolver();
        var frame = resolver.Resolve([new JoystickDeviceSample(0, "Any stick", new int[6], new bool[12])]);
        Assert.True(frame.SteeringBound);
        Assert.True(frame.FireBound);
        Assert.StartsWith("Move your stick", Text(FirstFlightStep.Turn, Map(), stick: frame));
        Assert.Contains("trigger on your stick", Text(FirstFlightStep.Shoot, Map(), stick: frame));
        Assert.Equal(frame.ThrottleBound, Text(FirstFlightStep.Throttle, Map(), stick: frame).Contains("throttle on your stick"));
        Assert.StartsWith("Press Up", Text(FirstFlightStep.Turn, Map(), stick: resolver.Resolve([])));
    }

    [Fact]
    public void Only_native_lessons_answer_to_natives_stock_keys()
    {
        // SPACE is native's booster key (P886); the port's default gives it to the guns.
        foreach (bool native in new[] { true, false })
        {
            var heard = new List<int>();
            new TrainingInputGate(key => { heard.Add(key); return true; }, native).Update(new KeyboardState(Keys.Space), Map());
            Assert.Equal(native, heard.Contains(KeyFireBooster));
        }
        TrainingController.BeginMission();
        Assert.True(TrainingController.NativeKeys);
        TrainingController.BeginMission(nativeKeys: false);
        Assert.False(TrainingController.NativeKeys);
        TrainingController.EndMission();
        Assert.False(TrainingController.NativeKeys);
    }

    [Fact]
    public void First_Flight_is_the_first_row_and_the_native_rows_are_unchanged()
    {
        var screen = new TrainingScreenModel();
        Assert.Equal(PortFirstFlight, TrainingScreenModel.Missions[0].MissionId);
        Assert.Equal("First Flight  [NEW]", screen.Rows()[0]);
        Assert.Contains("New in this version", TrainingScreenModel.Missions[0].Description);
        Assert.Equal("First Flight", TrainingScreenModel.NameOf(PortFirstFlight));
        Assert.Equal(
            [(1, "Introduction"), (2, "Basic Flight"), (3, "Basic Weaponry"), (4, "Enemy Engagement"),
             (5, "Command View"), (6, "Practice Arena"), (8, "Nanite")],
            TrainingScreenModel.Missions.Skip(1).Select(m => (m.MissionId, m.Name)));
        Assert.Equal(TrainingScreenModel.Missions.Skip(1).Select(m => m.Name), screen.Rows().Skip(1));
        Assert.DoesNotContain(TrainingScreenModel.Missions.Skip(1), m => m.IsNew);
    }

    [Fact]
    public void The_list_opens_on_First_Flight_until_a_lesson_is_finished_or_native_moves_on()
    {
        var property = typeof(TrainingScreenModel).GetProperty(nameof(TrainingScreenModel.RecommendedMission))!;
        int before = TrainingScreenModel.RecommendedMission;
        try
        {
            property.SetValue(null, Tm1Introduction);
            var screen = new TrainingScreenModel();
            screen.SelectRecommendation(finishedALesson: false);
            Assert.Equal(PortFirstFlight, screen.Selected.MissionId);
            screen.SelectRecommendation(finishedALesson: true);
            Assert.Equal(Tm1Introduction, screen.Selected.MissionId);
            screen.RecommendNext(Tm1Introduction); // started the Introduction: native recommends Basic Flight next
            screen.SelectRecommendation(finishedALesson: false);
            Assert.Equal(Tm2BasicFlight, screen.Selected.MissionId);
        }
        finally { property.SetValue(null, before); }
    }

    [Fact]
    public void A_finished_lesson_is_remembered_and_older_profiles_count_as_not_finished()
    {
        string path = Path.Combine(Path.GetTempPath(), "ma008-player-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "pilot": "old", "showStartupTrainingSuggestion": false }""");
            var prefs = IntroPreferences.Load(path);
            Assert.Equal("old", prefs.Pilot);
            Assert.False(prefs.FinishedTraining);
            prefs.FinishedTraining = true;
            prefs.Save(path);
            Assert.True(IntroPreferences.Load(path).FinishedTraining);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Recommendation_keeps_natives_sequence_and_ignores_First_Flight()
    {
        var property = typeof(TrainingScreenModel).GetProperty(nameof(TrainingScreenModel.RecommendedMission))!;
        int before = TrainingScreenModel.RecommendedMission;
        try
        {
            property.SetValue(null, Tm1Introduction);
            var screen = new TrainingScreenModel();
            Assert.Equal(Tm1Introduction, screen.Selected.MissionId); // the first selection is still the Introduction
            var sequence = new List<int>();
            for (int i = 0; i < 8; i++)
            {
                screen.RecommendNext(PortFirstFlight);
                screen.SelectRecommendation();
                sequence.Add(screen.Selected.MissionId);
                screen.RecommendNext(screen.Selected.MissionId);
            }
            Assert.Equal([1, 2, 3, 4, 5, 6, 8, 8], sequence); // trainingscreen.cpp:168-179
        }
        finally { property.SetValue(null, before); }
    }

    [Fact]
    public void Hand_off_has_two_choices_and_a_small_easy_match()
    {
        Assert.Equal(["Start an Easy skirmish", "Back to training"], TrainingHandoffModel.Rows);
        var model = new TrainingHandoffModel();
        model.Move(1); Assert.Equal(TrainingHandoffModel.BackRow, model.Selected);
        model.Move(1); Assert.Equal(TrainingHandoffModel.SkirmishRow, model.Selected);
        model.Move(-1); Assert.Equal(TrainingHandoffModel.BackRow, model.Selected);
        Assert.Equal(new SkirmishOptions { Size = SkirmishSize.Small, Difficulty = SkirmishDifficulty.Easy }.ToString(),
            Game1.HandoffSkirmish.ToString());
        Assert.False(Game1.HandoffSkirmish.StartAsSpectator);
    }

    [Fact]
    public void Id_is_outside_natives_range_and_builds_First_Flight()
    {
        Assert.True(PortFirstFlight > 10); // Training.h:21-32 ends at 10
        // No voice of its own: only the shared sounds the catalog gives every id.
        Assert.Equal(TrainingSoundCatalog.Stems(999), TrainingSoundCatalog.Stems(PortFirstFlight));
        var c = new Allegiance.ClientCore.Session.ConnectionSession();
        using (c)
        {
            var site = new ClientTrainingSite(new ClientTrainingFacilities { World = () => c.World, Session = c });
            Assert.IsType<FirstFlight>(Game1.CreateTrainingMission(PortFirstFlight, site));
        }
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Host_starts_docked_in_the_shipped_sector_and_the_targets_fit_it()
    {
        Require.Artwork();
        using var host = TrainingHost.Start(TrainingHost.FirstFlight);
        var site = new TrainingHostSite(host);
        Assert.True(site.PlayerDocked);
        Assert.Equal(412, host.PlayerShip.HullType.HullId);
        Assert.InRange(site.GetTopSpeed(site.PlayerShip.Ref), 80f, 100f);
        Assert.NotNull(site.Resolve(new TargetRef(ObjectType.Station, FirstFlight.StationId)));
        var sector = host.Mission.Sectors.Single(s => s.Id == FirstFlight.Sector);
        foreach (var spot in FirstFlight.TargetSpots)
            foreach (var rock in sector.Mineable)
            {
                var at = new System.Numerics.Vector3(rock.Data.Position[0], rock.Data.Position[1], rock.Data.Position[2]);
                Assert.True(System.Numerics.Vector3.Distance(spot, at) > rock.Radius + 400, $"{spot} is too close to rock {rock.Data.AsteroidId}");
            }
        // Basic Flight still starts in flight (mission2.cpp:96-99).
        using var native = TrainingHost.Start(TrainingHost.BasicFlight);
        Assert.False(new TrainingHostSite(native).PlayerDocked);
    }

    [Theory]
    [InlineData(800)]
    [InlineData(1280)]
    [InlineData(1920)]
    public void In_flight_instruction_stays_left_of_chat(int width)
    {
        var box = Game1.FirstFlightPromptArea(width);
        Assert.True(box.X >= 0 && box.Width >= 200);
        Assert.True(box.Right < ChatPaneLayout.Left(width));
    }
}
