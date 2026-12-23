using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVector = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

[CollectionDefinition("MA013", DisableParallelization = true)]
public sealed class MA013Collection;

/// <summary>
/// MA-013 — the joystick page of the Controls screen. Fake devices go in as the samples the
/// flight input reads (<see cref="JoystickDeviceSample"/>); the file is a temporary one, never
/// the player's. Not run beside other tests, because one of them points the player's settings
/// at that folder.
/// </summary>
[Collection("MA013")]
public sealed class MA013JoystickPageTests : IDisposable
{
    private const string Stick = "VKB-Sim Gunfighter Modern Combat Pro Twist";
    private const string Lever = "LEFT VPC Throttle MT-50CM2";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ma013-");
    private readonly List<Fake> _plugged = [];
    private JoystickBindingResolver _live = new();

    private string FilePath => Path.Combine(_folder.FullName, "joystick.json");
    private JoystickBindingStore Store => new(FilePath);
    public void Dispose() => _folder.Delete(true);

    /// <summary>A joystick whose controls the test moves.</summary>
    private sealed class Fake(int index, string name, int axes = 4, int buttons = 12, int hats = 1)
    {
        public readonly string Name = name;
        public readonly int[] Axes = new int[axes];
        public readonly bool[] Buttons = new bool[buttons];
        public readonly JoystickHatDirection[] Hats = new JoystickHatDirection[hats];
        public JoystickDeviceSample Sample => new(index, Name, Axes, Buttons, Hats);
    }

    private Fake Plug(int index, string name, int axes = 4, int buttons = 12, int hats = 1)
    {
        var fake = new Fake(index, name, axes, buttons, hats);
        _plugged.Add(fake);
        return fake;
    }

    private List<JoystickDeviceSample> Samples => _plugged.Select(f => f.Sample).ToList();

    private JoystickBindingPage Open()
    {
        _live = _live.WithProfiles(Store.Read().Profiles);
        var page = new JoystickBindingPage(Store, () => _live, p => _live = _live.WithProfiles(p));
        Tick(page);
        return page;
    }

    private void Tick(JoystickBindingPage page, double seconds = 0.016) => page.Update(Samples, seconds);

    private static void Go(JoystickBindingPage page, JoystickRole role) => Go(page, r => r.Role == role);
    private static void Go(JoystickBindingPage page, JoystickCommand command) => Go(page, r => r.Command == command);
    private static void Go(JoystickBindingPage page, Func<JoystickPageRow, bool> row)
    {
        Assert.Equal(JoystickPagePhase.Browse, page.Phase);
        page.Move(-1000);
        for (int i = 0; i < page.Rows.Count && !row(page.Selected); i++) page.Move(1);
        Assert.True(row(page.Selected));
    }

    /// <summary>Bind an axis by moving it. An unknown pad starts on the basic layout, so its
    /// axes are in use and the page asks; the answer is yes unless the test wants the question.</summary>
    private void Push(JoystickBindingPage page, JoystickRole role, Fake fake, int axis, int value, bool ask = false)
    {
        Go(page, role);
        page.Bind();
        Tick(page);
        fake.Axes[axis] = value;
        Tick(page);
        fake.Axes[axis] = 0;
        Tick(page);
        if (!ask && page.Phase == JoystickPagePhase.Conflict) page.Answer(true);
    }

    private void Press(JoystickBindingPage page, JoystickCommand command, Fake fake, int button, bool add = false, bool ask = false)
    {
        Go(page, command);
        page.Bind(add);
        Tick(page);
        fake.Buttons[button] = true;
        Tick(page);
        fake.Buttons[button] = false;
        Tick(page);
        if (!ask && page.Phase == JoystickPagePhase.Conflict) page.Answer(true);
    }

    private static string Row(JoystickBindingPage page, JoystickCommand command) => page.BindingLabel(new(Command: command));
    private static string Row(JoystickBindingPage page, JoystickRole role) => page.BindingLabel(new(Role: role));

    private JoystickDeviceProfile Saved(string device) => new JoystickBindingResolver(Store.Read().Profiles).ProfileFor(device)!;

    // ── save and reload ──────────────────────────────────────────────────────

    [Fact]
    public void Bindings_are_saved_and_a_new_page_shows_them()
    {
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Push(page, JoystickRole.Pitch, pad, 3, 32767);
        page.ToggleInvert();
        page.ChangeDeadZone(3);
        Press(page, JoystickCommand.Fire, pad, 7);
        Assert.False(File.Exists(FilePath));   // nothing is written before Save
        page.Save();

        Assert.False(page.Changed);
        var saved = Saved("Acme Stick");
        Assert.Contains(new JoystickAxisBinding(JoystickRole.Pitch, 3, true, 0.16f), saved.Axes);
        Assert.Contains(new JoystickButtonBinding(JoystickCommand.Fire, 7), saved.Buttons);
        var again = Open();
        Assert.Equal("[1] axis 3, inverted, dead zone 16%", Row(again, JoystickRole.Pitch));
        Assert.Equal("[1] button 7", Row(again, JoystickCommand.Fire));
        Assert.Contains("your profile", again.ProfileLabel("Acme Stick"));
        Assert.False(File.Exists(FilePath + ".bak"));   // there was no old file to keep
        Assert.Single(_folder.GetFiles());
        Assert.DoesNotContain(".bak", page.Message);
    }

    [Fact]
    public void Changing_a_built_in_device_keeps_its_other_bindings()
    {
        var stick = Plug(0, Stick, 8, 128, 2);
        var page = Open();
        Press(page, JoystickCommand.Ripcord, stick, 9);
        page.Save();
        var built = JoystickBindingResolver.BuiltInFor(Stick)!;
        var saved = Saved(Stick);
        Assert.Equal(built.Axes, saved.Axes);
        Assert.Contains(new(JoystickCommand.Ripcord, 9), saved.Buttons);
        Assert.Equal(built.Buttons.Where(b => b.Command != JoystickCommand.Ripcord),
            saved.Buttons.Where(b => b.Command != JoystickCommand.Ripcord));
    }

    [Fact]
    public void Escape_keeps_the_page_until_the_player_agrees_to_lose_changes()
    {
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Press(page, JoystickCommand.Fire, pad, 7);
        page.Escape();
        Assert.Equal(JoystickPagePhase.ConfirmDiscard, page.Phase);
        page.Answer(false);
        Assert.True(page.Changed);
        page.Escape();
        page.Answer(true);
        Assert.Equal(JoystickPagePhase.Closed, page.Phase);
        Assert.False(File.Exists(FilePath));
    }

    // ── what the page does not understand ────────────────────────────────────

    private const string HandWritten = """
        // my sticks
        {
          "version": 7, /* mine */
          "devices": [
            {
              "match": "Acme", // both
              "colour": "red",
              "axes": [
                { "role": "Yaw", "axis": 0, "curve": [1, 2] },
                { "role": "Pitch", "axis": 1 }, // stiff
              ],
              "buttons": [ { "command": "Fire", "button": 0, "note": "trigger, \"first\"" }, { "command": "Ripcord", "button": 5 } ]
            },
            { "match": "Other Device", "axes": [], "future": { "a": null } }
          ],
          "Tail": true
        }
        """;

    [Theory, InlineData("\n"), InlineData("\r\n")]
    public void Unknown_fields_comments_and_other_devices_stay(string newLine)
    {
        string before = HandWritten.ReplaceLineEndings(newLine);
        File.WriteAllText(FilePath, before);
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Go(page, JoystickRole.Yaw);
        page.ToggleInvert();
        Press(page, JoystickCommand.Fire, pad, 3);
        Go(page, JoystickCommand.Ripcord);
        page.Clear();
        Push(page, JoystickRole.Throttle, pad, 2, 32767);
        page.Save();

        // Exactly these places change; every other character is as the player wrote it.
        string expected = HandWritten
            .Replace("\"axis\": 0, \"curve\": [1, 2] }", "\"axis\": 0, \"curve\": [1, 2], \"invert\": true }")
            .Replace("}, // stiff\n", "}, // stiff\n        { \"role\": \"Throttle\", \"axis\": 2, \"invert\": false }\n")
            .Replace("\"button\": 0, \"note\"", "\"button\": 3, \"note\"")
            .Replace("\"first\\\"\" }, { \"command\": \"Ripcord\", \"button\": 5 } ]", "\"first\\\"\" }  ]")
            .ReplaceLineEndings(newLine);
        Assert.Equal(expected, File.ReadAllText(FilePath));
        Assert.Equal(before, File.ReadAllText(FilePath + ".bak"));
        Assert.Null(Store.Read().Error);
    }

    [Theory]
    [InlineData("""{ "devices": [] }""")]
    [InlineData("""{ "devices": null, "keep": 1 }""")]
    [InlineData("""{ }""")]
    [InlineData("""{ "keep": 1 // last""" + "\n}")]
    [InlineData("""{"DEVICES":[{"match":"Zed"}]}""")]
    [InlineData("""{"devices":[{"match":"Acme","axes":[/* none */],"buttons":null}],}""")]
    public void Every_shape_of_file_takes_a_new_binding(string text)
    {
        File.WriteAllText(FilePath, text);
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Push(page, JoystickRole.Roll, pad, 2, -32767);
        Press(page, JoystickCommand.DropChaff, pad, 4);
        page.Save();
        Assert.Contains("Saved", page.Message);
        Assert.Contains(new(JoystickRole.Roll, 2, true), Saved("Acme Stick").Axes);
        Assert.Contains(new(JoystickCommand.DropChaff, 4), Saved("Acme Stick").Buttons);
        string after = File.ReadAllText(FilePath);
        foreach (var kept in new[] { "keep\": 1", "// last", "Zed", "/* none */" })
            Assert.Equal(text.Contains(kept), after.Contains(kept));
    }

    // ── broken file, failed writes ───────────────────────────────────────────

    [Fact]
    public void A_broken_file_is_reported_and_replaced_only_after_a_yes()
    {
        byte[] broken = [.. "{ \"devices\": [ oops "u8, 0xFF];
        File.WriteAllBytes(FilePath, broken);
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Assert.NotNull(page.FileError);
        Press(page, JoystickCommand.Fire, pad, 7);
        page.Save();
        Assert.Equal(JoystickPagePhase.ConfirmReplace, page.Phase);
        page.Answer(false);
        Assert.True(page.Changed);
        Assert.Equal(broken, File.ReadAllBytes(FilePath));
        Assert.Single(_folder.GetFiles());

        page.Save();
        page.Answer(true);
        Assert.Null(page.FileError);
        Assert.Contains(new(JoystickCommand.Fire, 7), Saved("Acme Stick").Buttons);
        Assert.Equal(broken, File.ReadAllBytes(FilePath + ".bak"));
    }

    [Fact]
    public void A_file_broken_while_the_page_is_open_is_not_overwritten()
    {
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Press(page, JoystickCommand.Fire, pad, 7);
        File.WriteAllText(FilePath, "{");
        page.Save();
        Assert.Equal(JoystickPagePhase.ConfirmReplace, page.Phase);
        Assert.Equal("{", File.ReadAllText(FilePath));
    }

    [Fact]
    public void A_failed_write_leaves_the_file_and_the_changes()
    {
        File.WriteAllText(FilePath, HandWritten);
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Press(page, JoystickCommand.Fire, pad, 7);
        Directory.CreateDirectory(FilePath + ".tmp");   // the temporary file cannot be made
        page.Save();
        Assert.StartsWith("NOT SAVED", page.Message);
        Assert.True(page.Changed);
        Assert.Equal(HandWritten, File.ReadAllText(FilePath));
    }

    [Fact]
    public void One_backup_is_kept_the_file_before_the_last_save()
    {
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Press(page, JoystickCommand.Fire, pad, 3);
        page.Save();
        string first = File.ReadAllText(FilePath);
        Press(page, JoystickCommand.Fire, pad, 4);
        page.Save();
        Assert.Equal(first, File.ReadAllText(FilePath + ".bak"));
        Assert.Equal(2, _folder.GetFiles().Length);
    }

    // ── conflicts ────────────────────────────────────────────────────────────

    [Theory, InlineData('Y'), InlineData('B'), InlineData('N')]
    public void A_used_button_asks_and_the_player_chooses(char answer)
    {
        var stick = Plug(0, Stick, 8, 128, 2);
        var page = Open();
        Press(page, JoystickCommand.Ripcord, stick, 0, ask: true);   // the trigger, which fires
        Assert.Equal(JoystickPagePhase.Conflict, page.Phase);
        Assert.Contains("Fire", page.Message);
        if (answer == 'B') page.KeepBoth(); else page.Answer(answer == 'Y');

        Assert.Equal(answer == 'Y' ? "" : "[1] button 0", Row(page, JoystickCommand.Fire));
        Assert.Equal(answer == 'N' ? "[1] button 5" : "[1] button 0", Row(page, JoystickCommand.Ripcord));
        Assert.Equal(answer != 'N', page.Changed);
    }

    [Fact]
    public void A_used_axis_asks_too()
    {
        var stick = Plug(0, Stick, 8, 128, 2);
        var page = Open();
        Push(page, JoystickRole.Roll, stick, 0, 32767, ask: true);
        Assert.Equal(JoystickPagePhase.Conflict, page.Phase);
        Assert.Contains("Yaw", page.Message);
        page.Answer(true);
        Assert.Equal("", Row(page, JoystickRole.Yaw));
        Assert.StartsWith("[1] axis 0", Row(page, JoystickRole.Roll));
    }

    [Fact]
    public void Clearing_one_side_of_a_thumb_stick_warns_that_the_other_goes_too()
    {
        Plug(0, Lever, 6, 76, 0);
        var page = Open();
        Go(page, JoystickCommand.StrafeLeft);
        page.Clear();
        Assert.Equal(JoystickPagePhase.Conflict, page.Phase);
        Assert.False(page.CanKeepBoth);
        Assert.Contains("Strafe right", page.Message);
        page.Answer(true);
        Assert.Equal("", Row(page, JoystickCommand.StrafeRight));
        Assert.Equal("[1] axis 1 -", Row(page, JoystickCommand.StrafeUp));
    }

    [Fact]
    public void A_thumb_stick_binds_both_sides_from_one_push()
    {
        var pad = Plug(0, "Acme Stick", 6);
        var page = Open();
        Go(page, JoystickCommand.StrafeLeft);
        page.Bind();
        pad.Axes[5] = 32767;   // this stick sends left as positive
        Tick(page);
        Assert.Equal("[1] axis 5 +", Row(page, JoystickCommand.StrafeLeft));
        Assert.Equal("[1] axis 5 -", Row(page, JoystickCommand.StrafeRight));
    }

    [Fact]
    public void Add_keeps_the_first_button_and_a_plain_bind_replaces_both()
    {
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Press(page, JoystickCommand.Fire, pad, 7, add: true);
        Assert.Equal("[1] button 1  [1] button 7", Row(page, JoystickCommand.Fire));
        Press(page, JoystickCommand.Fire, pad, 8);
        Assert.Equal("[1] button 8", Row(page, JoystickCommand.Fire));
    }

    // ── capture ──────────────────────────────────────────────────────────────

    [Fact]
    public void What_is_held_when_capture_starts_does_not_count()
    {
        var pad = Plug(0, "Acme Stick");
        pad.Buttons[4] = true;                       // a latched switch
        pad.Hats[0] = JoystickHatDirection.Up;       // a hat that reads up at rest
        pad.Axes[2] = -32767;                        // a trigger at its low end
        var page = Open();
        Go(page, JoystickCommand.Fire);
        page.Bind();
        for (int i = 0; i < 30; i++) Tick(page);
        Assert.Equal(JoystickPagePhase.Capture, page.Phase);
        pad.Buttons[4] = false;
        Tick(page);
        pad.Buttons[4] = true;
        Tick(page);
        Assert.Equal("[1] button 4", Row(page, JoystickCommand.Fire));
    }

    [Fact]
    public void The_direction_moved_sets_invert_and_a_small_move_is_not_taken()
    {
        var pad = Plug(0, "Acme Stick");
        pad.Axes[3] = 32767;   // idle at the top, as many throttles send it
        var page = Open();
        Go(page, JoystickRole.Throttle);
        page.Bind();
        pad.Axes[3] = 6000;
        Tick(page);
        Assert.Equal(JoystickPagePhase.Capture, page.Phase);
        pad.Axes[3] = -32767;
        Tick(page);
        page.Answer(true);     // the basic layout had yaw on it
        Assert.Equal("[1] axis 3, inverted, dead zone 10%", Row(page, JoystickRole.Throttle));
        Assert.Equal("100%", page.LiveLabel(new(Role: JoystickRole.Throttle)));
    }

    // ── hats ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(JoystickHatDirection.Up)] [InlineData(JoystickHatDirection.UpRight)]
    [InlineData(JoystickHatDirection.Right)] [InlineData(JoystickHatDirection.DownRight)]
    [InlineData(JoystickHatDirection.Down)] [InlineData(JoystickHatDirection.DownLeft)]
    [InlineData(JoystickHatDirection.Left)] [InlineData(JoystickHatDirection.UpLeft)]
    public void A_hat_direction_binds_saves_and_reloads(JoystickHatDirection direction)
    {
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Go(page, JoystickCommand.TargetEnemy);
        page.Bind();
        Tick(page);
        pad.Hats[0] = direction;
        for (int i = 0; i < 12; i++) Tick(page);
        pad.Hats[0] = JoystickHatDirection.Centered;
        Tick(page);
        page.Save();
        Assert.Equal([new JoystickHatBinding(0, direction, JoystickCommand.TargetEnemy)], Saved("Acme Stick").Hats);
        Resolve();
        pad.Hats[0] = direction;
        Assert.True(Resolve().HoldsAction("TargetEnemy"));
    }

    [Theory, InlineData(12), InlineData(4)]   // held long enough to settle, and a quick tap
    public void A_diagonal_is_not_mistaken_for_the_direction_it_passes(int frames)
    {
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Go(page, JoystickCommand.TargetEnemy);
        page.Bind();
        pad.Hats[0] = JoystickHatDirection.Up;
        Tick(page);
        pad.Hats[0] = JoystickHatDirection.UpRight;
        for (int i = 0; i < frames; i++) Tick(page);
        pad.Hats[0] = JoystickHatDirection.Centered;
        Tick(page);
        Assert.Equal("[1] hat 0 up-right", Row(page, JoystickCommand.TargetEnemy));
    }

    // ── split devices ────────────────────────────────────────────────────────

    [Fact]
    public void A_separate_stick_and_throttle_are_bound_together_and_both_fly()
    {
        var stick = Plug(0, "Acme Stick");
        var lever = Plug(1, "Zeta Lever", 2, 4, 0);
        var page = Open();
        // The basic layout reads the throttle from the first device; moving the lever takes it over.
        Push(page, JoystickRole.Throttle, lever, 1, 32767);
        Assert.Equal("[2] axis 1, dead zone 10%", Row(page, JoystickRole.Throttle));
        Press(page, JoystickCommand.Booster, lever, 2);
        page.Save();

        stick.Axes[0] = 32767;
        lever.Axes[1] = 32767;
        var frame = Resolve();
        Assert.Equal(1f, frame.Axes.Roll);       // the stick kept what the basic layout gave it
        Assert.Equal(1f, frame.Axes.Throttle);
        lever.Buttons[2] = true;
        Assert.True(Resolve().Booster);
        _plugged.Reverse();                      // the order can change between runs
        Assert.Equal(1f, Resolve().Axes.Throttle);
    }

    [Fact]
    public void An_unedited_stick_keeps_the_basic_layout_when_only_the_throttle_is_saved()
    {
        var stick = Plug(0, "Acme Stick");
        var lever = Plug(1, "Zeta Lever", 2, 4, 0);
        var page = Open();
        Press(page, JoystickCommand.DropChaff, lever, 3);
        page.Save();
        stick.Axes[1] = 32767;
        Assert.Equal(1f, Resolve().Axes.Pitch);
    }

    [Fact]
    public void One_entry_that_matches_two_devices_is_split_when_one_changes()
    {
        File.WriteAllText(FilePath, """
            { "devices": [
              { "match": "Acme", "mine": 1, "buttons": [ { "command": "Fire", "button": 1 } ] }
            ] }
            """);
        Plug(0, "Acme Left");
        var right = Plug(1, "Acme Right");
        var page = Open();
        Press(page, JoystickCommand.Ripcord, right, 6);
        page.Save();
        Assert.Equal([new(JoystickCommand.Fire, 1)], Saved("Acme Left").Buttons);
        Assert.Contains(new(JoystickCommand.Ripcord, 6), Saved("Acme Right").Buttons);
        Assert.Equal(2, File.ReadAllText(FilePath).Split("\"mine\": 1").Length - 1);
    }

    [Fact]
    public void A_name_inside_another_name_does_not_take_over_the_other_device()
    {
        var small = Plug(0, "Gunfighter");
        Plug(1, Stick, 8, 128, 2);   // its name holds the first one's
        var page = Open();
        Press(page, JoystickCommand.TargetHostile, small, 2);
        page.Save();
        Assert.True(JoystickBindingStore.SameBindings(JoystickBindingResolver.BuiltInFor(Stick)!, Saved(Stick)), File.ReadAllText(FilePath));
    }

    // ── reset ────────────────────────────────────────────────────────────────

    [Fact]
    public void Reset_goes_back_to_the_built_in_profile_and_leaves_other_devices()
    {
        var stick = Plug(0, Stick, 8, 128, 2);
        var lever = Plug(1, Lever, 6, 76, 0);
        var page = Open();
        Press(page, JoystickCommand.Ripcord, stick, 9);
        Press(page, JoystickCommand.TargetHostile, lever, 9);
        page.Save();
        Go(page, r => r.DeviceName == Stick);
        page.RequestReset();
        page.Answer(false);
        Assert.False(page.Changed);
        page.RequestReset();
        page.Answer(true);
        page.Save();
        Assert.Same(JoystickBindingResolver.BuiltInFor(Stick), Saved(Stick));
        Assert.Contains(new(JoystickCommand.TargetHostile, 9), Saved(Lever).Buttons);
    }

    [Fact]
    public void Reset_of_a_device_without_a_built_in_profile_restores_the_basic_layout()
    {
        var pad = Plug(0, "Acme Stick");
        var page = Open();
        Press(page, JoystickCommand.Fire, pad, 9);
        page.Save();
        page.RequestReset();
        page.Answer(true);
        Assert.Equal("[1] button 1", Row(page, JoystickCommand.Fire));
        page.Save();
        Assert.Empty(Store.Read().Profiles);
        Assert.Contains("basic layout", page.ProfileLabel("Acme Stick"));
        Assert.Equal("[1] button 1", Row(page, JoystickCommand.Fire));
    }

    // ── unplugging ───────────────────────────────────────────────────────────

    [Fact]
    public void Unplugging_at_any_step_is_safe_and_keeps_the_changes()
    {
        var stick = Plug(0, Stick, 8, 128, 2);
        var page = Open();
        Press(page, JoystickCommand.Ripcord, stick, 9);

        Go(page, JoystickCommand.Fire);
        page.Bind();
        _plugged.Clear();
        Tick(page);
        Assert.Equal(JoystickPagePhase.Browse, page.Phase);
        Go(page, JoystickRole.Yaw);
        page.Bind();
        page.ToggleInvert();
        page.RequestReset();
        Assert.Equal(JoystickPagePhase.Browse, page.Phase);
        Assert.Equal(JoystickBindingPage.NoDevices, page.Message);

        _plugged.Add(stick);
        Tick(page);
        Assert.Equal("[1] button 9", Row(page, JoystickCommand.Ripcord));
        Press(page, JoystickCommand.DropChaff, stick, 0, ask: true);
        Assert.Equal(JoystickPagePhase.Conflict, page.Phase);
        _plugged.Clear();
        Tick(page);
        Assert.Equal(JoystickPagePhase.Browse, page.Phase);
        page.Save();   // while unplugged
        Assert.Contains(new(JoystickCommand.Ripcord, 9), Saved(Stick).Buttons);
    }

    [Fact]
    public void The_throttle_going_away_during_capture_leaves_the_stick_to_answer()
    {
        var stick = Plug(0, Stick, 8, 128, 2);
        var lever = Plug(1, Lever, 6, 76, 0);
        var page = Open();
        Go(page, r => r.DeviceName == Lever);
        _plugged.Remove(lever);
        Tick(page);
        Assert.False(page.Selected.IsDevice);
        Go(page, JoystickCommand.TargetEnemy);
        page.Bind();
        Tick(page);
        stick.Buttons[20] = true;
        Tick(page);
        Assert.Equal("[1] button 20", Row(page, JoystickCommand.TargetEnemy));
    }

    // ── the game ─────────────────────────────────────────────────────────────

    private JoystickBindingFrame Resolve() => _live.Resolve(Samples);

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(Game1 game, string field, object? value) => typeof(Game1).GetField(field, Private)!.SetValue(game, value);
    private static T Get<T>(Game1 game, string field) => (T)typeof(Game1).GetField(field, Private)!.GetValue(game)!;

    /// <summary>The real game's joystick code without a window. Its profile path is a temporary one.</summary>
    private Game1 Headless()
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        Set(game, "_joystickFlight", new JoystickFlightController());
        Set(game, "_joystickSamples", new List<JoystickDeviceSample>());
        Set(game, "_joystickFrameTicks", -1L);
        Set(game, "_joystickDevicesLogged", "");
        Set(game, "_groupFire", true);
        Set(game, "_joystickBindings", new JoystickBindingResolver(Store.Read().Profiles));
        game.JoystickSource = () => Samples;
        return game;
    }

    private static FlightCommand Fly(Game1 game, ref long tick)
    {
        var time = new GameTime(TimeSpan.FromTicks(++tick), TimeSpan.FromSeconds(0.05));
        var frame = (JoystickBindingFrame)typeof(Game1).GetMethod("CurrentJoystickFrame", Private)!.Invoke(game, [time])!;
        return (FlightCommand)typeof(Game1).GetMethod("ApplyJoystickFlight", Private)!
            .Invoke(game, [new FlightCommand(ControlData.Neutral, 0), frame, null, null, null])!;
    }

    /// <summary>One second of the ship's own motion rules with a held command.</summary>
    private static (Orientation Heading, SimVector Velocity) Sail(FlightCommand command)
    {
        var heading = Orientation.Identity;
        var velocity = SimVector.Zero;
        var rates = new float[3];
        var inputs = new ShipKinematics.Inputs(command.Controls, command.StateM, 1000f, 100f, 10f, 0.5f, 0.5f,
            1f, 1f, 1f, 100f, 100f, 100f, 0f, 0f, false);
        for (int i = 0; i < 20; i++) ShipKinematics.Step(inputs, ref velocity, heading, rates, 0.05f);
        return (heading, velocity);
    }

    [Fact]
    public void A_saved_binding_moves_the_ship_the_way_the_page_says()
    {
        var pad = Plug(0, "Acme Stick", 6);
        var page = Open();
        Push(page, JoystickRole.Yaw, pad, 4, 32767);
        Push(page, JoystickRole.Pitch, pad, 5, 32767);
        Push(page, JoystickRole.Throttle, pad, 3, 32767);
        page.Save();

        var game = Headless();   // reads the file the page wrote
        long tick = 0;
        pad.Axes[3] = -32767;
        Fly(game, ref tick);     // the lever's resting place

        pad.Axes[4] = 32767;     // the way the page asked for "turn right"
        Assert.StartsWith("turn right", Live(page, JoystickRole.Yaw));
        var (heading, _) = Sail(Fly(game, ref tick));
        Assert.True(heading.GetForward() * Orientation.Identity.GetRight() > 0.3f, "the nose did not go right");

        pad.Axes[4] = 0;
        pad.Axes[5] = 32767;     // "pull back"
        Assert.StartsWith("nose up", Live(page, JoystickRole.Pitch));
        (heading, _) = Sail(Fly(game, ref tick));
        Assert.True(heading.GetForward() * Orientation.Identity.GetUp() > 0.3f, "the nose did not go up");

        pad.Axes[5] = 0;
        pad.Axes[3] = 32767;     // "full"
        var (_, velocity) = Sail(Fly(game, ref tick));
        Assert.True(velocity * Orientation.Identity.GetForward() > 20f, "the ship did not go forward");
    }

    private string Live(JoystickBindingPage page, JoystickRole role)
    {
        Tick(page);
        return page.LiveLabel(new(Role: role));
    }

    [Fact]
    public void Each_axis_has_its_own_dead_zone_in_flight()
    {
        File.WriteAllText(FilePath, """
            { "devices": [ { "match": "Acme", "axes": [ { "role": "Yaw", "axis": 0, "deadZone": 0.5 }, { "role": "Roll", "axis": 1 } ] } ] }
            """);
        var pad = Plug(0, "Acme Stick");
        var game = Headless();
        long tick = 0;
        pad.Axes[0] = pad.Axes[1] = 13107;   // 40%
        var controls = Fly(game, ref tick).Controls;
        Assert.Equal(0f, controls.Yaw);
        Assert.Equal(-1f / 3f, controls.Roll, 3);
    }

    [Theory, InlineData("-0.1"), InlineData("0.95")]
    public void A_dead_zone_outside_its_range_is_reported(string value)
    {
        var (_, error) = JoystickBindingFile.Parse(
            $$"""{ "devices": [ { "match": "A", "axes": [ { "role": "Yaw", "axis": 0, "deadZone": {{value}} } ] } ] }""");
        Assert.Contains("deadZone", error);
    }

    /// <summary>The keys, through the game's own Controls popup handler.</summary>
    [Fact]
    public void The_page_opens_from_the_controls_screen_saves_beside_the_profile_and_flies_at_once()
    {
        string? before = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(_folder.FullName, "player.json"));
        try
        {
            var game = Headless();
            var map = new ActionMap(InputActionCatalog.Definitions);
            Set(game, "_keyBindController", new KeyBindingController(map));
            Set(game, "_keyBindLayoutSeen", map.Layout);
            Set(game, "_keyBindVisible", true);
            void Frame(params Keys[] keys) => typeof(Game1).GetMethod("UpdateKeyBindingPopup", Private)!
                .Invoke(game, [new KeyboardState(keys), 0.016]);
            void Tap(Keys key) { Frame(key); Frame(); }

            Frame();
            Assert.Equal(JoystickBindingPage.NoDevices, typeof(Game1).GetProperty("JoystickLine", Private)!.GetValue(game));
            Tap(Keys.J);
            Assert.Null(Get<JoystickBindingPage?>(game, "_joystickPage"));   // no stick, no page

            var pad = Plug(0, "Acme Stick");
            Tap(Keys.J);
            var page = Get<JoystickBindingPage>(game, "_joystickPage");
            while (page.Selected.Command != JoystickCommand.Fire) Tap(Keys.Down);
            Tap(Keys.Enter);
            pad.Buttons[7] = true;
            Frame();
            Tap(Keys.Space);
            Assert.Contains(new(JoystickCommand.Fire, 7), Saved("Acme Stick").Buttons);

            Tap(Keys.Escape);
            Assert.Null(Get<JoystickBindingPage?>(game, "_joystickPage"));
            Assert.True(Get<bool>(game, "_keyBindVisible"));   // back on the Controls screen
            long tick = 0;
            Assert.Equal(0, Fly(game, ref tick).StateM);       // still held from the page: no shot
            pad.Buttons[7] = false;
            Fly(game, ref tick);
            pad.Buttons[7] = true;
            Assert.NotEqual(0, Fly(game, ref tick).StateM);
        }
        finally { Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", before); }
    }

    /// <summary>The real game on a local server with a fake stick and a fake throttle: open the page
    /// with the keys, bind, save, load the file again and fly. The proof prints each miss.</summary>
    [SkippableTheory, Trait("Requires", "Gpu"), Trait("Requires", "Artwork"), Trait("Tier", "Live")]
    [InlineData("classic")]
    [InlineData("modern")]
    public async Task The_real_game_binds_saves_and_flies_two_devices(string skin)
    {
        Require.Artwork();
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo != null && !File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx"))) repo = repo.Parent;
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = repo!.FullName, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { Path.Combine(repo.FullName, "tools", "ma013-joystick-proof", "bin", configuration, "net10.0",
                "ma013-joystick-proof.dll"), _folder.FullName, "--skin", skin }
        };
        start.Environment["SDL_VIDEODRIVER"] = "offscreen";
        start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment["LIBGL_ALWAYS_SOFTWARE"] = "1";
        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try { await child.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { child.Kill(true); Assert.Fail("the joystick proof timed out"); }
        string log = await stdout + await stderr;
        Require.GraphicsDevice(log);
        Assert.True(child.ExitCode == 0, log);
        Assert.Contains("MA013_PASS", log);
    }
}
