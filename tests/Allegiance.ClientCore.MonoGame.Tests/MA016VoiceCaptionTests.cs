using System.Diagnostics;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Audio;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-016 — captions for voice lines.</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class MA016VoiceCaptionTests
{
    private const string Routine1 = "vo_player_affirmative", Routine2 = "vo_player_acknowledged", Routine3 = "vo_player_aintnothin",
        Urgent1 = "vo_player_attackbase", Urgent2 = "vo_player_needhelp", Urgent3 = "vo_player_retreat";

    private static VoiceCaptions Captions() => new(VoiceCaptionCatalog.Load(Shipped)) { Enabled = true };
    private static string Text(string stem) => VoiceCaptionCatalog.Load(Shipped).Captions[stem];
    private static string[] Shown(VoiceCaptions c) => c.Visible.Select(v => v.Text).ToArray();

    // ── the shipped file ─────────────────────────────────────────────────────

    [Fact]
    public void Shipped_file_and_list_agree()
    {
        var expected = new Dictionary<string, string>();
        var silent = new List<string>();
        foreach (string row in File.ReadLines(Path.Combine(Root, "docs", "VOICE_LINES.md")))
        {
            if (Regex.Match(row, @"^\| `(vo_\w+)\.ogg` \|") is not { Success: true } match) continue;
            var cells = row.Split('|');
            var words = Regex.Matches(cells[3], "\"(.*?)\"(?=<br>|\\s*$)").Select(m => m.Groups[1].Value).Distinct().ToArray();
            if (cells[5].Trim() == "text from data" && words.Length == 1) expected[match.Groups[1].Value] = words[0];
            else silent.Add(match.Groups[1].Value);
        }
        Assert.Equal(486, expected.Count + silent.Count);
        var shipped = VoiceCaptionCatalog.Load(Shipped).Captions;
        Assert.Equal(expected.OrderBy(e => e.Key, StringComparer.Ordinal), shipped.OrderBy(e => e.Key, StringComparer.Ordinal));
        Assert.DoesNotContain(silent, shipped.ContainsKey);
        // The client's own copy is the same file.
        Assert.Contains("Content/voice-captions.json\" CopyToOutputDirectory",
            File.ReadAllText(Path.Combine(Root, "src", "Allegiance.ClientCore.MonoGame", "Allegiance.ClientCore.MonoGame.csproj")));
    }

    [Theory]
    [InlineData("vo_sal_hullcritical")]   // needs listening
    [InlineData("vo_player_attack")]      // four wordings for one recording
    [InlineData("vo_not_a_line")]
    public void A_line_without_certain_text_shows_nothing(string stem)
    {
        var c = Captions();
        c.LineStarted(1, stem, "Pilot");
        c.Update(0);
        Assert.Empty(c.Visible);
        Assert.False(c.Busy);
    }

    [Fact]
    public void A_missing_file_means_no_captions() =>
        Assert.Empty(VoiceCaptionCatalog.Load(Path.Combine(Root, "no-such-file.json")).Captions);

    // ── the option ───────────────────────────────────────────────────────────

    [Fact]
    public void Off_by_default_and_saved_with_the_player()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ma016-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "player.json");
        string? before = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
        try
        {
            Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", path);
            Assert.False(new IntroPreferences().VoiceCaptions);
            Assert.False(IntroPreferences.Load(path).VoiceCaptions);
            new IntroPreferences { VoiceCaptions = true }.Save(path);
            Assert.True(IntroPreferences.Load(path).VoiceCaptions);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", before);
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Sound_page_has_the_row_only_where_captions_exist()
    {
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, false, 0);
        var menu = new OptionsMenuModel { Row0 = 1 };
        menu.Activate(state);
        Assert.DoesNotContain(menu.Rows(state), r => r.Command == OptionsMenuModel.OptionsCommand.ToggleVoiceCaptions);
        Assert.Null(menu.CommandForHotkey('C', state));
        var rows = menu.Rows(state with { VoiceCaptionsOn = false });
        Assert.Equal("Voice Captions: off", rows[^1].Label);
        Assert.Equal("Voice Captions: on", menu.Rows(state with { VoiceCaptionsOn = true })[^1].Label);
        Assert.Equal(OptionsMenuModel.OptionsCommand.ToggleVoiceCaptions, menu.CommandForHotkey('C', state with { VoiceCaptionsOn = false }));
        Assert.Equal(rows.Count, rows.Select(r => r.Hotkey).Distinct().Count());
    }

    [Fact]
    public void Off_ignores_lines_and_turning_off_clears_them()
    {
        var c = Captions();
        c.LineStarted(1, Routine1, null);
        c.Update(0);
        Assert.Single(c.Visible);
        c.Enabled = false;
        Assert.Empty(c.Visible);
        c.LineStarted(2, Routine1, null);
        c.Update(1);
        Assert.False(c.Busy);
        Assert.Empty(c.Visible);
    }

    // ── time ─────────────────────────────────────────────────────────────────

    [Fact]
    public void A_short_recording_keeps_its_text_long_enough_to_read()
    {
        foreach (string text in VoiceCaptionCatalog.Load(Shipped).Captions.Values)
            Assert.InRange(VoiceCaptions.ReadingSeconds(text.Length), Math.Max(2, text.Length / 15.0), 8);

        var c = Captions();
        c.LineStarted(1, Routine1, null);
        c.LineEnded(1);                      // over before it was ever drawn
        c.Update(10);
        double read = VoiceCaptions.ReadingSeconds(Text(Routine1).Length);
        c.Update(10 + read - .01);
        Assert.Single(c.Visible);
        c.Update(10 + read + .01);
        Assert.Empty(c.Visible);
        Assert.False(c.Busy);
    }

    [Fact]
    public void A_long_recording_keeps_its_text_until_it_ends()
    {
        var c = Captions();
        c.LineStarted(1, Routine1, null);
        c.Update(0);
        c.Update(30);
        Assert.Single(c.Visible);
        c.LineEnded(1);
        c.Update(30.1);
        Assert.Empty(c.Visible);
    }

    [Fact]
    public void A_line_cut_off_takes_its_text_along()
    {
        var c = Captions();
        c.LineStarted(1, Routine1, null);
        c.Update(0);
        c.LineCut(1);
        c.Update(.1);
        Assert.Empty(c.Visible);
        c.LineStarted(2, Routine1, null);
        c.LineCut(2);
        c.Update(.2);
        Assert.Empty(c.Visible);
    }

    // ── priority ─────────────────────────────────────────────────────────────

    [Fact]
    public void At_most_two_and_an_urgent_line_is_never_pushed_out_by_a_routine_one()
    {
        var c = Captions();
        c.LineStarted(1, Routine1, null);
        c.LineStarted(2, Routine2, null);
        c.Update(0);
        Assert.Equal([Text(Routine1), Text(Routine2)], Shown(c));
        c.LineStarted(3, Urgent1, null);     // takes the older routine place at once
        c.Update(.1);
        Assert.Equal([Text(Routine2), Text(Urgent1)], Shown(c));
        c.LineStarted(4, Urgent2, null);
        c.Update(.2);
        Assert.Equal([Text(Urgent1), Text(Urgent2)], Shown(c));
        Assert.All(c.Visible, v => Assert.True(v.Urgent));
        for (int i = 0; i < 20; i++) c.LineStarted(10 + i, Routine3, null);
        for (double t = .3; t < 60; t += .1)   // both still speaking
        {
            c.Update(t);
            Assert.Equal([Text(Urgent1), Text(Urgent2)], Shown(c));
        }
        Assert.Equal(2, VoiceCaptions.MaxVisible);
    }

    [Fact]
    public void A_line_waits_for_a_place_until_the_older_one_was_readable()
    {
        var c = Captions();
        c.LineStarted(1, Urgent1, null); c.LineStarted(2, Routine1, null);
        c.LineEnded(1); c.LineEnded(2);
        c.Update(0);
        c.LineStarted(3, Routine2, null);
        c.Update(.1);
        Assert.DoesNotContain(Text(Routine2), Shown(c));
        c.Update(VoiceCaptions.ReadingSeconds(Text(Routine1).Length) + .1);
        Assert.Contains(Text(Routine2), Shown(c));

        // Between urgent lines the same holds; nothing stale appears long afterwards.
        c = Captions();
        c.LineStarted(1, Urgent1, null); c.LineStarted(2, Urgent2, null);
        c.Update(0);
        c.LineStarted(3, Urgent3, null);
        c.Update(.1);
        Assert.Equal([Text(Urgent1), Text(Urgent2)], Shown(c));
        c.Update(3);
        Assert.Contains(Text(Urgent3), Shown(c));
        c = Captions();
        c.LineStarted(1, Urgent1, null); c.LineStarted(2, Urgent2, null);
        c.Update(0);
        c.LineStarted(3, Routine1, null);
        for (double t = 0; t <= 5; t += .1) c.Update(t);
        c.LineEnded(1); c.LineEnded(2);
        c.Update(6);
        Assert.Empty(c.Visible);
    }

    [Fact]
    public void Urgent_is_natives_top_queue_priority_and_the_computers_alarms()
    {
        foreach (var cue in NativeVoiceCatalog.Definitions.Values.Where(c => c.Priority >= 20))
            Assert.True(VoiceCaptions.IsUrgent(cue.Stem), cue.Stem);
        Assert.True(VoiceCaptions.IsUrgent("vo_attack_garrison"));
        Assert.True(VoiceCaptions.IsUrgent("vo_sal_hullcritical"));
        Assert.False(VoiceCaptions.IsUrgent("vo_sal_welcomehome"));
        Assert.False(VoiceCaptions.IsUrgent(Routine1));
        // Every alarm named in the model is a real shipped line.
        string source = File.ReadAllText(Path.Combine(Root, "src", "Allegiance.ClientCore.Game", "Audio", "VoiceCaptions.cs"));
        string body = source[source.IndexOf("public static bool IsUrgent", StringComparison.Ordinal)..source.IndexOf("public static string? SpeakerOf", StringComparison.Ordinal)];
        string sounds = Path.Combine(Root, "src", "Allegiance.ClientCore.MonoGame", "Content", "Sounds");
        foreach (Match m in Regex.Matches(body, "\"(vo_\\w+)\"").Where(m => !m.Groups[1].Value.EndsWith('_')))
            Assert.True(File.Exists(Path.Combine(sounds, m.Groups[1].Value + ".ogg")), m.Value);
    }

    // ── duplicates ───────────────────────────────────────────────────────────

    [Fact]
    public void Text_already_on_the_screen_is_not_shown_twice()
    {
        string text = Text(Urgent2);
        string[] chat = ["[TEAM] Longflight: " + text];
        var c = Captions();
        c.LineStarted(1, Urgent2, "Longflight");
        c.Update(0, chat);
        Assert.Empty(c.Visible);
        c.Update(1);                         // the chat line scrolls away: no late echo
        Assert.Empty(c.Visible);
        c.LineStarted(2, Urgent2, "Someone else");
        c.Update(2, chat);
        Assert.Single(c.Visible);            // another pilot's words are not on screen
        c.Update(2.1, [.. chat, "[TEAM] Someone else: " + text.ToUpperInvariant()]);
        Assert.Empty(c.Visible);             // and yield once they are
        c.LineStarted(3, Urgent2, "Longflight");
        c.Update(3, chat, _ => false);
        Assert.Single(c.Visible);            // a chat line cut short does not count
    }

    [Fact]
    public void The_same_words_from_one_speaker_keep_one_caption()
    {
        var c = Captions();
        c.LineStarted(1, Routine1, "Pilot");
        c.Update(0);
        c.LineEnded(1);
        c.LineStarted(2, Routine1, "Pilot");
        c.Update(1.9);
        Assert.Single(c.Visible);
        c.Update(3.8);
        Assert.Single(c.Visible);
        c.LineEnded(2);
        c.Update(4.5);
        Assert.Empty(c.Visible);
    }

    // ── who speaks ───────────────────────────────────────────────────────────

    [Fact]
    public void The_speaker_is_named_only_when_known()
    {
        Assert.Equal(VoiceCaptions.StationComputer, VoiceCaptions.SpeakerOf("vo_sal_welcomehome", null));
        Assert.Equal(VoiceCaptions.StationComputer, VoiceCaptions.SpeakerOf("vo_attack_garrison", "Miner 3"));
        Assert.Equal("Longflight", VoiceCaptions.SpeakerOf(Urgent1, "Longflight"));
        Assert.Null(VoiceCaptions.SpeakerOf(Urgent1, " "));
        Assert.Null(VoiceCaptions.SpeakerOf("vo_player_foundenemybase", null));
        Assert.Equal(VoiceCaptions.Training, VoiceCaptions.SpeakerOf("vo_miner_report4duty", VoiceCaptions.Training));
    }

    [Theory]
    [InlineData(11, "Longflight")]
    [InlineData(77, null)]                   // a sender the client does not know
    public void A_chat_line_brings_its_sender(short sender, string? expected)
    {
        var world = new ClientWorld();
        world.Apply(new ExportShip { ShipId = 11, SideId = 0, CharacterName = "Longflight" });
        world.TakeSoundEvents();
        var (index, sonic) = NativeVoiceCatalog.SonicChats.First(s => s.Value.Cue.Stem == Urgent2);
        world.ReceiveChat(new ChatMessage
        {
            SidSender = sender, ChatTarget = (int)Allegiance.Core.Sim.ChatTarget.Everyone,
            VoiceOver = index, CommandID = -1, MessageIsAbsent = true,
        });
        var voice = Assert.Single(world.TakeSoundEvents(), e => e.Kind == ClientSoundEventKind.ChatVoiceOver).Voice!;
        Assert.Equal(expected, voice.Speaker);
        Assert.Equal(sonic.Cue, voice with { Speaker = null });   // the recording is unchanged
    }

    [Fact]
    public void A_queued_line_keeps_its_own_speaker()
    {
        var queue = new SerializedVoiceQueue();
        var a = NativeVoiceCatalog.Definitions.Values.First(c => c.Stem == Urgent1) with { Speaker = "A" };
        var b = NativeVoiceCatalog.Definitions.Values.First(c => c.Stem == Urgent2) with { Speaker = "B" };
        Assert.Equal("A", queue.Enqueue(a, 0)!.Speaker);
        Assert.Null(queue.Enqueue(b, 0));
        Assert.Null(queue.Enqueue(a with { Speaker = "C" }, 0));   // native still refuses the line that plays
        Assert.Equal("B", queue.Complete(a.Mutex, 1)!.Speaker);
        Assert.Null(queue.Complete(a.Mutex, 1));
    }

    // ── cost and layout ──────────────────────────────────────────────────────

    [Fact]
    public void Nothing_is_allocated_while_no_caption_shows()
    {
        var on = Captions();
        var off = new VoiceCaptions();
        var layout = new HudTextLayout();
        string[] chat = ["[TEAM] Pilot: hello"];
        void Frame(int i)
        {
            on.Update(i * .016, chat);
            off.Update(i * .016);
            layout.Reset(1920, 1080);
            layout.KeepCaptionsOff(new Rectangle(i, 10, 50, 50));
            layout.EndLabels();
        }
        on.LineStarted(1, Routine1, null);   // one caption came and went
        on.Update(-20); on.LineEnded(1); on.Update(-1);
        for (int i = 0; i < 100; i++) Frame(i);
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) Frame(i);
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void A_caption_takes_the_nearest_free_place_or_none()
    {
        var layout = new HudTextLayout();
        layout.Reset(800, 480);
        layout.BeginCaptionRoom();
        var wish = new Point(400, 355);
        var first = layout.FreeCaptionPlace(200, 40, wish)!.Value;
        Assert.InRange(first.Center.X, 392, 408);
        Assert.InRange(first.Center.Y, 347, 363);
        layout.Reserve(first);
        layout.KeepCaptionsOff(new Rectangle(0, 0, 800, 300));
        var second = layout.FreeCaptionPlace(200, 40, wish)!.Value;
        Assert.False(second.Intersects(first));
        Assert.True(second.Top >= 300);
        layout.KeepCaptionsOff(new Rectangle(0, 0, 800, 480));    // a wash is not an obstacle
        Assert.NotNull(layout.FreeCaptionPlace(200, 40, wish));
        layout.Reserve(new Rectangle(0, 300, 800, 180));
        Assert.Null(layout.FreeCaptionPlace(200, 40, wish));
        // Radar labels go around a caption; other text does not notice it.
        layout.Reset(800, 480);
        layout.LabelsYieldTo(new Rectangle(100, 100, 200, 40));
        Assert.False(layout.PlaceBlock("label", new Rectangle(120, 110, 80, 14)).Intersects(new Rectangle(100, 100, 200, 40)));
        Assert.Equal(new Point(400, 110), layout.Place("text", new(80, 14), new(400, 110)).Location);
        Assert.Equal(new Point(120, 110), layout.Place("warning", new(80, 14), new(120, 110)).Location);
    }

    public static TheoryData<string, string, string> Windows
    {
        get
        {
            var cases = new TheoryData<string, string, string>();
            foreach (string size in new[] { "800x480", "1280x720", "1920x1080", "2560x1440" })
                foreach (string style in new[] { "Classic", "Modern" }) cases.Add(size, style, "1");
            cases.Add("800x480", "Modern", "1.5");
            return cases;
        }
    }

    /// <summary>Every HUD scene (flight, combat, training, docked, command, pod, radar
    /// modes, …) drawn by the production renderers: silent captions change no pixel, and
    /// visible ones cover none. See tools/hud2-proof/CaptionProof.cs.</summary>
    [SkippableTheory, MemberData(nameof(Windows)), Trait("Requires", "Gpu")]
    public async Task Captions_cover_nothing_the_hud_draws(string size, string style, string scale)
    {
        string log = await Proof("--voice-captions", size, style, scale);
        Require.GraphicsDevice(log);
        Assert.Contains("errors=0", log);
        Assert.Contains("CAPTION flight [", log);
    }

    /// <summary>Quick chat, own-ship warnings, station events, the match timer, numeric
    /// ids and training slides through the real sound manager; muted, dropped and refused
    /// lines report nothing. See tools/hud2-proof/CaptionSourceProof.cs.</summary>
    [SkippableFact, Trait("Requires", "Gpu")]
    public async Task Every_source_of_voice_lines_reports_what_really_plays()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string log = await Proof("--caption-sources",
            Path.Combine(Root, "src", "Allegiance.ClientCore.MonoGame", "bin", configuration, "net10.0", "Content"));
        Skip.If(log.Contains("SOURCES_NO_AUDIO_DEVICE"), "no OpenAL on this machine");
        Assert.Contains("SOURCES_DONE errors=0", log);
    }

    private static async Task<string> Proof(params string[] arguments)
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Root,
            ArgumentList = { Path.Combine(Root, "tools", "hud2-proof", "bin", configuration, "net10.0", "hud2-proof.dll") },
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["SDL_VIDEODRIVER"] = "offscreen";
        start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment["LIBGL_ALWAYS_SOFTWARE"] = "1";
        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try { await child.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { child.Kill(true); Assert.Fail("caption proof timed out"); }
        string log = await stdout + await stderr;
        Assert.DoesNotContain("_FAIL", log);
        return log;
    }

    private static string Shipped => Path.Combine(Root, "src", "Allegiance.ClientCore.MonoGame", "Content", "voice-captions.json");

    private static readonly string Root = FindRoot();
    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("repository root");
    }
}
