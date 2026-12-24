using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-039 — the option, the sign, the list and the playback controls, without graphics. The real window is
/// driven by <c>tools/ma039-recording-proof</c>, in Classic and Modern.</summary>
public sealed class MA039MatchRecordingScreensTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ma039-ui-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(_folder, "player.json");
    public MA039MatchRecordingScreensTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private static MatchRecordingEntry Entry(string name, string? problem = null) => new("/x/" + name, new DateTime(2026, 12, 23, 14, 5, 0),
        "spider", TimeSpan.FromSeconds(754), MatchResult.Won, 1000, problem);

    [Fact]
    public void The_option_is_off_by_default_and_saved_per_player()
    {
        var prefs = IntroPreferences.Load(Settings);
        Assert.False(prefs.RecordMatches);
        Assert.Equal(500, prefs.RecordingLimitMb);
        prefs.RecordMatches = true;
        prefs.RecordingLimitMb = 1000;
        prefs.Save(Settings);
        var again = IntroPreferences.Load(Settings);
        Assert.Equal((true, 1000), (again.RecordMatches, again.RecordingLimitMb));
        File.WriteAllText(Settings, "{\"RecordMatches\":true,\"RecordingLimitMb\":-5}");
        Assert.Equal(500, IntroPreferences.Load(Settings).RecordingLimitMb);
        Assert.Equal(Path.Combine(_folder, "recordings"), Game1.RecordingsFolder(Settings));
    }

    [Fact]
    public void Game_options_offer_it_only_where_matches_can_be_recorded()
    {
        var menu = new OptionsMenuModel();
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, .1f);
        menu.Activate(state);
        while (menu.Current != OptionsMenuModel.Page.Game) { menu.Reset(); menu.Row0 = 2; menu.Activate(state); }
        int native = menu.Rows(state).Count;
        var rows = menu.Rows(state with { RecordMatches = false, RecordingLimitMb = 500 });
        Assert.Equal(native + 2, rows.Count);
        Assert.Equal("Record my matches: off (chat is not included)", rows[^2].Label);
        Assert.Contains("500 MB", rows[^1].Label);
        Assert.Equal(rows.Count, rows.Select(r => r.Hotkey).Distinct().Count());
        Assert.Equal(OptionsMenuModel.OptionsCommand.ToggleRecordMatches, menu.CommandForHotkey('r', state with { RecordMatches = true }));
    }

    [Fact]
    public void The_menu_row_comes_last_and_only_when_asked_for()
    {
        var with = IntroScreenModel.Entries(true, true, recordings: true);
        Assert.Equal(new IntroEntry("Watch a recording", IntroCommand.WatchRecording), with[^1]);
        Assert.Equal(IntroScreenModel.Entries(true, true), with[..^1]);
        // On the smallest window the column still ends above the pilot field.
        var layout = IntroLayout.Compute(800, 480, with.Length);
        Assert.True(layout.LastRowBottom <= IntroLayout.PilotField(800, 480).Y);
    }

    [Fact]
    public void Off_attaches_nothing_and_on_records_beside_the_settings_but_not_in_training()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        FieldInfo Field(string name) => typeof(Game1).GetField(name, hidden)!;
        using var session = new ConnectionSession();
        Field("_session").SetValue(game, session);
        Field("_playerPrefsPath").SetValue(game, Settings);
        Field("_recordingSign").SetValue(game, new MatchRecordingSign());
        MatchRecorder? Start(bool training)
        {
            typeof(Game1).GetMethod("StartMatchRecording", hidden)!.Invoke(game, [training, "host", "password", "spider.igc"]);
            return (MatchRecorder?)Field("_matchRecorder").GetValue(game);
        }
        Assert.Null(Start(training: false));
        Assert.Null(session.Recording);
        new IntroPreferences { RecordMatches = true }.Save(Settings);
        Assert.Null(Start(training: true));
        Assert.False(Directory.Exists(Path.Combine(_folder, "recordings")));
        var recorder = Start(training: false)!;
        Assert.Same(recorder, session.Recording);
        typeof(Game1).GetMethod("FinishMatchRecording", hidden)!.Invoke(game, [true]);
        Assert.Null(session.Recording);
        Assert.Equal(MatchRecorderState.Closed, recorder.State);
    }

    [Fact]
    public void The_sign_shows_recording_and_says_why_it_stopped_for_a_while()
    {
        var sign = new MatchRecordingSign();
        sign.Update(MatchRecorderState.Waiting, 0, 0);
        Assert.Null(sign.Current);
        sign.Update(MatchRecorderState.Recording, 0, 1);
        Assert.Equal(("REC", true), sign.Current);
        sign.Update(MatchRecorderState.Recording, 1, 2);
        Assert.Equal(("REC - Size limit: oldest recording deleted", true), sign.Current);
        sign.Update(MatchRecorderState.Recording, 1, 13);
        Assert.Equal(("REC", true), sign.Current);
        foreach (var (state, text) in new[] { (MatchRecorderState.DiskFull, "disk is full"), (MatchRecorderState.SizeLimit, "size limit"), (MatchRecorderState.Failed, "cannot be written") })
        {
            sign.Update(state, 1, 20);
            Assert.False(sign.Current!.Value.Recording);
            Assert.Contains(text, sign.Current.Value.Text);
            sign.Update(state, 1, 31);
            Assert.Null(sign.Current);
        }
    }

    [Theory]
    [InlineData(1920f, 1080f)] [InlineData(800f, 480f)]
    public void The_list_scrolls_with_the_selection_and_hits_the_row_it_draws(float w, float h)
    {
        var list = new RecordingsScreenModel();
        Assert.True(list.BackSelected);
        list.Load(Enumerable.Range(0, 60).Select(i => Entry("m" + i)).ToArray());
        list.Step(-5);
        Assert.Equal(0, list.Selected);
        list.Move(-1);
        Assert.True(list.BackSelected);
        list.Move(1);
        for (int i = 0; i < 61; i++)
        {
            var (first, count) = list.Window(h);
            Assert.InRange(list.Selected, first, first + count - 1);
            var band = RecordingsScreenModel.Band(list.Selected - first, w);
            Assert.Equal(list.Selected, list.Hit(band.CenterX, band.CenterY, w, h));
            Assert.True(band.Bottom < h - 112, "above the footer");
            list.Step(1);
        }
        Assert.Equal(-1, list.Hit(w / 2, h - 60, w, h));
        list.Select(7);
        list.Load([Entry("new"), Entry("m7")]);     // a refresh keeps the selected file
        Assert.Equal(1, list.Selected);
    }

    [Fact]
    public void A_row_tells_date_map_length_and_result_in_the_fonts_letters()
    {
        Assert.Equal(["2026-12-23 14:05", "spider", "12:34", "Won"], RecordingsScreenModel.Cells(Entry("a")));
        Assert.Equal(["2026-12-23 14:05", "spider", "-", "Cannot be played"], RecordingsScreenModel.Cells(Entry("a", "No.")));
        Assert.Equal("1:00:05", RecordingsScreenModel.Clock(TimeSpan.FromSeconds(3605)));
        Assert.Equal("M?p", RecordingsScreenModel.Ascii("Mäp"));
        foreach (var result in Enum.GetValues<MatchResult>()) Assert.NotEmpty(RecordingsScreenModel.ResultText(result));
        Assert.Contains("Chat is not included", RecordingsScreenModel.ChatLine);
        Assert.Contains("oldest", RecordingsScreenModel.StateLine(true, 500));
    }

    /// <summary>MA-039b.</summary>
    [Fact]
    public void A_recording_of_another_version_says_so_in_its_row_and_below_the_list()
    {
        var other = Entry("a") with { OtherVersion = "1.2.3" };
        Assert.Equal("Made by version 1.2.3; may look different.", RecordingsScreenModel.VersionNote(other));
        Assert.Equal("Won (made by version 1.2.3; may look different)", RecordingsScreenModel.ResultCell(other, t => t.Length * 8, 552));
        Assert.Equal("Won (v1.2.3)", RecordingsScreenModel.ResultCell(other, t => t.Length * 8, 216));
        Assert.Contains("may look different", RecordingsScreenModel.Label(other));
        // Not for this version's own files, and a file that is refused already has its sentence.
        Assert.Equal(("", "Won"), (RecordingsScreenModel.VersionNote(Entry("a")), RecordingsScreenModel.ResultCell(Entry("a"), t => t.Length, 9999)));
        var refused = other with { Problem = "No." };
        Assert.Equal(("", "Cannot be played"), (RecordingsScreenModel.VersionNote(refused), RecordingsScreenModel.ResultCell(refused, t => t.Length, 9999)));
        // The version is text from the file; the fonts throw on a letter they do not have.
        Assert.Equal("Won (v?)", RecordingsScreenModel.ResultCell(Entry("a") with { OtherVersion = "\u00e4" }, _ => 1, 0));
    }

    [Theory]
    [InlineData(1920f)] [InlineData(800f)] [InlineData(640f)]
    public void Playback_pauses_changes_speed_and_view_and_every_button_can_be_clicked(float width)
    {
        var controls = new RewatchControls();
        Assert.Equal((1, false), (controls.Rate, controls.Director));
        controls.Press(RewatchButton.Speed);
        Assert.Equal(2, controls.Rate);
        controls.Press(RewatchButton.Pause);
        Assert.Equal((0, 2), (controls.Rate, controls.Speed));
        controls.Press(RewatchButton.Pause);
        for (int i = 0; i < 3; i++) controls.Press(RewatchButton.Speed);
        Assert.Equal(1, controls.Rate);
        controls.Press(RewatchButton.View);
        Assert.True(controls.Director);
        float last = 0;
        foreach (var button in RewatchControls.Buttons)
        {
            var r = RewatchControls.Rect(button, width);
            Assert.True(r.X >= last && r.Right <= width);
            last = r.Right;
            Assert.Equal(button, RewatchControls.Hit(r.CenterX, r.CenterY, width));
        }
        Assert.Equal(RewatchButton.None, RewatchControls.Hit(width / 2, 300, width));
        // SD1 — which sound mix plays is on its button; the button for the last seconds does not touch pause or speed.
        Assert.Equal(("M mix: TODAY'S", "M mix: NEW", "one sound mix"), (controls.Label(RewatchButton.Mix, false, false),
            controls.Label(RewatchButton.Mix, false, true), controls.Label(RewatchButton.Mix, false)));
        controls.Press(RewatchButton.Again);
        controls.Press(RewatchButton.Mix);
        Assert.Equal((1, true), (controls.Rate, controls.Director));
    }

    [Fact]
    public void A_start_second_can_be_typed_in_the_list()
    {
        var list = new RecordingsScreenModel();
        Assert.Equal((0, ""), (list.StartSecond, list.StartLine));
        foreach (char c in "0x142") list.TypeStart(c);
        Assert.Equal(142, list.StartSecond);
        Assert.Contains("second 142 (2:22)", list.StartLine);
        list.EraseStart();
        Assert.Equal(14, list.StartSecond);
        foreach (char c in "99999") list.TypeStart(c);
        Assert.Equal(14999, list.StartSecond);
        for (int i = 0; i < 9; i++) list.EraseStart();
        Assert.Equal(0, list.StartSecond);
    }
}
