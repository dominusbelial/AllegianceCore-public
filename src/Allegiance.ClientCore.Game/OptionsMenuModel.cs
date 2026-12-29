using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// P806 — the intro screen's OPTIONS MENU as a native menu tree
/// (<c>WinTrek::ShowOptionsMenu</c>, <c>WinTrek/WinTrek.cpp:4429-4442</c>, and
/// the submenus <c>GetSubMenu</c> builds at <c>:4502-4590</c>).
///
/// <para><b>Native shape.</b> The root menu has four entries; two of them open
/// SUBMENUS rather than toggling anything: <c>idmSoundOptions</c> ("Sound
/// Options", 'S') and <c>idmGameOptions</c> ("Game Options", 'G') both pass
/// <c>m_psubmenuEventSink</c> (WinTrek.cpp:4437-4440), so a click opens a nested
/// menu whose items are the real switches. The port previously ran one-press
/// toggles for Sound/Game instead — the row's behaviour gap. This model restores
/// the native tree:</para>
/// <code>
/// root : Graphics Options | Sound Options &gt; | Game Options &gt; | Map Keys and Controls
/// sound: Music on/off | (port) Music in Online Matches | Music Volume Up | Music Volume Down | (port) 3D Sound | Quality | Voice Captions | Volumes &gt; | Sound mix
/// volumes: (port, SD1) All sounds | Effects | Own ship | Voices and warnings | Music, each 0 to 100 %
/// game : Chat/Mute/Filter &gt; | Linear Controls | Dead Zone | Flip Y | Virtual Joystick | Map Keys and Controls
/// chat : Filter Chats To All | Mute/Unmute &lt;newest directory sender&gt;
/// mouse: Raise Mouse Sensitivity to NN % | Lower Mouse Sensitivity to NN %
/// </code>
///
/// <para><b>What each leaf drives.</b> Only items the port genuinely implements
/// are listed, and each maps to the port's real control rather than a stored
/// dummy: Music on/off and volume are the music planner (<c>Audio.Music</c>,
/// the native <c>idmToggleMusic</c>/<c>idmMusicVolumeUp/Down</c> items,
/// WinTrek.cpp:4492-4500); the Game Options items are the native
/// <c>idmToggleLinearControls</c> ('L'), <c>idmToggleLargeDeadZone</c> ('Z'),
/// <c>idmToggleFlipY</c> ('Y') and <c>idmToggleVirtualJoystick</c> ('J')
/// switches (WinTrek.cpp:4533-4540) over the same <c>MouseFlightController</c>
/// state the in-flight keys drive; "Map Keys and Controls" is native's
/// <c>idmConfigure</c> ('C', WinTrek.cpp:4544); and the Chat/Mute/Filter
/// submenu is native's <c>idmMuteFilterOptions</c> ('M', :4569) holding the
/// switch the port really has, "Filter Chats To All"
/// (<c>idmFilterChatsToAll</c>, :4572, the pane's <c>m_bPlayerChatsOnly</c>) plus
/// (P871b) native's per-player mute toggle (<c>idmContextMutePlayer</c> 'M',
/// :4310 → <c>WinTrek.cpp:3731-3734</c>) acting on the newest directory-chat
/// sender.
/// P871 restores native's Force Feedback switch
/// (<c>idmToggleEnableFeedback</c> 'E', :4599, default on) now that the port
/// drives a real rumble device. Native's era-specific items with no port
/// control — hardware acceleration, DirectSound8 usage, the separate SFX and
/// voice-over mixers and the mouse-acceleration/wheel-delay submenu — are
/// omitted rather than faked; the P806 report lists them.</para>
///
/// <para>Pure (no MonoGame types): the screen feeds a live
/// <see cref="OptionsState"/> snapshot and executes the returned
/// <see cref="OptionsCommand"/>.</para>
/// </summary>
public sealed class OptionsMenuModel
{
    /// <summary>P982 table pages fit their navigation hint in short windows.
    /// Existing pages keep their original spacing whenever it fits.</summary>
    public static (float FirstY, float RowStep) LayoutRows(float height, int count)
    {
        float step = MathF.Min(40f, MathF.Max(24f, (height - 174f) / Math.Max(1, count)));
        return (MathF.Min(height * 0.36f, height - count * step - 54f), step);
    }

    /// <summary>The band of a row, for drawing and for the pointer.</summary>
    public static IntroRect Band(float rowY, float width) => new(60, rowY - 4, width - 120, 30);

    /// <summary>VP1 — one page's drawn rows: where they start, how tall a row
    /// is, and WHICH rows the window shows. <see cref="Scrolls"/> false means
    /// the whole page fits and the layout is exactly <see cref="LayoutRows"/>'s
    /// (the pre-VP1 pixels); true means the page scrolls and only
    /// [<see cref="First"/>, <see cref="First"/>+<see cref="Count"/>) is drawn.
    /// <see cref="MoreAbove"/>/<see cref="MoreBelow"/> drive the "there is more"
    /// sign, the same duty GD1's details panel gives its last line.
    /// <paramref name="extraLine"/> is the benchmark-sharing line under the
    /// hint: it reserves room so the sign and the hint stay free.</summary>
    public readonly record struct ScrollWindow(
        float FirstY, float RowStep, int First, int Count,
        bool MoreAbove, bool MoreBelow, bool Scrolls);

    /// <summary>VP1 — the scroll top: under the title (y 28) and the subtitle
    /// (y 82), the same band the challenge list keeps its rows out of
    /// (<c>ChallengeScreenModel.TextTop</c>, ChallengeScreenModel.cs:168).</summary>
    public const float ScrollTop = 112f;

    private int _first;

    /// <summary>VP1 — the window of the current page at this height, keeping
    /// <see cref="Row0"/> in view. The clamp is the challenge list's
    /// (<c>ChallengeScreenModel.Window</c>, ChallengeScreenModel.cs:183-190):
    /// the highlight is never above the window's first row nor below its last.
    /// When the page fits, the window is the whole page at <see cref="LayoutRows"/>'
    /// geometry — the pre-VP1 layout, unchanged. VP2 — <paramref name="detailRoom"/>
    /// is the extra room kept for a cut row's wrapped explanation at the
    /// bottom (0 when nothing on the page was cut, so a page that fits keeps the
    /// pre-VP1 pixels in every case).</summary>
    public ScrollWindow Scroll(OptionsState state, float height, bool extraLine, float detailRoom = 0f)
    {
        int count = Rows(state).Count;
        var (firstY, step) = LayoutRows(height, count);
        // The fit check counts the rows and the hint only: the sharing line is
        // an addition that may clip at the bottom exactly as it does today, so
        // a page that fits keeps the pre-VP1 pixels in every case.
        // Rows that would start under the title do not fit: the Visuals page's
        // 40 rows ran through it at 1920x1080.
        bool fits = count == 0 || (firstY >= ScrollTop && firstY + count * step + 44f + detailRoom <= height);
        if (fits)
        {
            _first = 0;
            return new ScrollWindow(firstY, step, 0, count, false, false, false);
        }
        // Scrolled: the sign under the rows, the hint under that, and (when the
        // sharing line draws) its two lines too. VP2 — plus the wrapped
        // explanation's room, only on pages where something was cut.
        float bottom = (extraLine ? 92f : 48f) + detailRoom;
        int visible = Math.Max(1, (int)((height - bottom - ScrollTop) / step));
        _first = Math.Clamp(_first, Math.Max(0, Row0 - visible + 1), Row0);
        _first = Math.Clamp(_first, 0, Math.Max(0, count - visible));
        int shown = Math.Min(visible, count - _first);
        return new ScrollWindow(ScrollTop, step, _first, shown, _first > 0, _first + shown < count, true);
    }

    /// <summary>VP1 — the row a pointer position lands on, or -1. The bands are
    /// the very rectangles <c>DrawPrivacySettings</c> paints (x 60..width-60,
    /// 30 tall from the row's y - 4), so a click hits the row drawn there even
    /// when the page is scrolled.</summary>
    public int HitRow(float width, float height, float x, float y, OptionsState state, bool extraLine, float detailRoom = 0f)
    {
        var window = Scroll(state, height, extraLine, detailRoom);
        for (int place = 0; place < window.Count; place++)
        {
            var band = Band(window.FirstY + place * window.RowStep, width);
            if (x >= band.X && x <= band.Right && y >= band.Y && y < band.Y + MathF.Min(window.RowStep, band.Height))
                return window.First + place;
        }
        return -1;
    }

    /// <summary>VP2 — one row as it will be drawn, after cutting. <see cref="Cut"/>
    /// says the explanation was shortened; <see cref="Detail"/> is then the row's
    /// WHOLE explanation, which the screen shows wrapped under the rows for the
    /// selected row.</summary>
    public readonly record struct DrawnLine(string Text, bool Cut, string? Detail);

    /// <summary>VP2 — the line of one row as the screen draws it (the selection
    /// prefix, the label and the "  (K)" key), cut to <paramref name="maxWidth"/>
    /// when it does not fit. The NAME and the STATE always stay whole; the
    /// explanation (everything after the " - " that follows them, <see
    /// cref="Row.Detail"/>) is cut at a word and ends in "..."; the key in
    /// brackets stays at the very end. A line with no explanation, or one whose
    /// name and state alone overflow, is left whole — nothing may be cut that the
    /// brief keeps whole. <paramref name="measure"/> is the real font measure
    /// (the screen passes <c>_hudSmall.MeasureString</c>), never a guess per
    /// letter.</summary>
    public static DrawnLine ClipLine(string prefix, string label, string? detail, char hotkey,
        float maxWidth, System.Func<string, float> measure)
    {
        string hot = hotkey == '\0' ? "" : $"  ({hotkey})";
        string full = prefix + label + hot;
        if (detail is not { Length: > 0 } || measure(full) <= maxWidth)
            return new DrawnLine(full, false, null);
        // The label ends with its explanation, so everything before the " - "
        // that opens it is the name and the state — the part that stays whole.
        int split = label.Length - detail.Length;
        string head = split >= 3 && label.Substring(split - 3, 3) == " - "
            ? label[..(split - 3)]
            : label[..split].TrimEnd();
        string stem = prefix + head + " - ";
        if (measure(stem + "..." + hot) > maxWidth)
            return new DrawnLine(full, false, null);   // the name alone overflows; leave it
        string kept = "";
        foreach (string word in detail.Split(' '))
        {
            string candidate = kept.Length == 0 ? word : kept + " " + word;
            if (measure(stem + candidate + "..." + hot) > maxWidth) break;
            kept = candidate;
        }
        return new DrawnLine(stem + kept + "..." + hot, true, detail);
    }

    /// <summary>VP2 — wrap <paramref name="text"/> at word boundaries so every
    /// line measures at most <paramref name="maxWidth"/> with the real font
    /// measure. A single word wider than the room stays on its own line (it is
    /// never cut mid-word here; the row cut above already ends it in "...").</summary>
    public static IReadOnlyList<string> WrapWords(string text, float maxWidth, System.Func<string, float> measure)
    {
        var lines = new List<string>();
        string current = "";
        foreach (string word in text.Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = current.Length == 0 ? word : current + " " + word;
            if (measure(candidate) <= maxWidth) { current = candidate; continue; }
            if (current.Length > 0) lines.Add(current);
            current = word;
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    /// <summary>SD1 — where the bar of a volume row lies, left to right. Height and top come from the row.</summary>
    public static IntroRect Slider(float width) => new(MathF.Max(380, width * 0.42f), 0, width - 92 - MathF.Max(380, width * 0.42f), 14);

    /// <summary>The volume a pointer over the bar means, in steps; null beside it.</summary>
    public static int? SliderPercent(float x, float width)
    {
        var bar = Slider(width);
        if (x < bar.X - 12 || x > bar.Right + 12) return null;
        float share = Math.Clamp((x - bar.X) / bar.Width, 0, 1);
        return (int)MathF.Round(share * 100 / Audio.SoundVolumes.Step) * Audio.SoundVolumes.Step;
    }

    /// <summary>Left and right, or the wheel, as one step down or up.</summary>
    public static int StepOf(in OptionsMenuInput input) => (input.Right ? 1 : 0) - (input.Left ? 1 : 0) + Math.Sign(input.Wheel);

    public static readonly string[] VolumeLabels = ["All sounds", "Effects", "Own ship", "Voices and warnings", "Music"];

    /// <summary>Which native menu is open.</summary>
    public enum Page { Root, Sound, Game, Chat, Mouse, Visuals, Volumes }

    /// <summary>The action a leaf item performs (the screen executes it; the
    /// model stays static-data free).</summary>
    public enum OptionsCommand
    {
        GraphicsSettings,
        OpenSoundMenu,
        OpenGameMenu,
        OpenChatMenu,
        /// <summary>P948 — native's Game Options → "Mouse Options" submenu
        /// (<c>idmMouseOptions</c> 'Q', <c>WinTrek.cpp:4539</c>, items built at
        /// <c>:4606-4613</c>).</summary>
        OpenMouseMenu,
        MapKeysAndControls,
        ToggleMusic,
        /// <summary>GM3 — the music in online matches (port addition).</summary>
        ToggleOnlineMusic,
        MusicVolumeUp,
        MusicVolumeDown,
        Toggle3DSound,
        CycleAudioQuality,
        /// <summary>MA-016 — show the text of voice lines (port addition).</summary>
        ToggleVoiceCaptions,
        /// <summary>The voice lines of the bots (port addition).</summary>
        ToggleBotChatter,
        /// <summary>BM1 — the bomb runs the game proposes to a commanding player (port addition).</summary>
        ToggleBombProposals,
        ToggleNewEffects,
        ToggleFilterChatsToAll,
        ToggleMuteChatSender,
        ToggleLinearControls,
        CycleDeadzone,
        ToggleFlipY,
        ToggleVirtualJoystick,
        ToggleForceFeedback,
        /// <summary>P948 — native <c>idmMouseSensUp</c> ('U',
        /// <c>WinTrek.cpp:4612</c>): +<c>c_fMouseSensDelta</c>, clamped, saved.</summary>
        MouseSensitivityUp,
        /// <summary>P948 — native <c>idmMouseSensDown</c> ('D', ':4613').</summary>
        MouseSensitivityDown,
        /// <summary>P979 — the port's Visuals page (visual-enhancement flags,
        /// always OFF by default; native has no counterpart).</summary>
        OpenVisualsMenu,
        /// <summary>P979 — flip the toggle whose row was activated
        /// (<see cref="VisualKeyAt"/> names it).</summary>
        ToggleVisualFlag,
        /// <summary>P979 — step the numeric flag whose row was activated by its
        /// table step (+).</summary>
        RaiseVisualRange,
        /// <summary>P979 — step the numeric flag down (−).</summary>
        LowerVisualRange,
        CycleAntialiasing,
        /// <summary>SK1 — the next sky tier.</summary>
        CycleSkyTier,
        /// <summary>WL1 — the look of the whole game.</summary>
        CycleWholeLook,
        /// <summary>SU1 — the next glare strength of the new sun.</summary>
        CycleSunGlare,
        /// <summary>MA-039 — port additions: record my matches, and how much the folder may hold.</summary>
        ToggleRecordMatches,
        CycleRecordingLimit,
        /// <summary>SD1 — port additions: the volumes page, and today's sound mix or the new one.</summary>
        OpenVolumesMenu,
        ToggleSoundMix,
        /// <summary>RP1 — port addition: the screen that gets the remodelled ships.</summary>
        OpenRemodels,
    }

    /// <summary>One menu line: its label (state included, like native's
    /// <c>Get...MenuString()</c> helpers), the command it issues
    /// (<c>null</c> only for a header line) and — VP2 — the explanation part of
    /// the label (everything after the " - " that follows the name and state),
    /// which is the only part a too-long line may cut. Null when the line has
    /// no explanation, so it can never be shortened.</summary>
    public readonly record struct Row(string Label, OptionsCommand? Command, char Hotkey = '\0', string? Detail = null);

    /// <summary>The live switch states the labels render (and the toggles flip).</summary>
    public readonly record struct OptionsState(
        bool MusicOn,
        bool FilterChatsToAll,
        bool LinearControls,
        bool FlipY,
        bool VirtualJoystick,
        float Deadzone,
        bool ForceFeedback = true,
        // P893 — the positional-3D sound switch (port addition; native never had
        // a 3D toggle, so there is no native hotkey to mirror — 'P' is free).
        bool Sound3DOn = true,
        // P871b — the directory-chat mute target (the port extension's use of
        // native's context-menu mute, WinTrek.cpp:3731-3734,4310): the newest
        // relayed sender's display name, or null when the log is empty.
        string? ChatMuteTarget = null,
        bool ChatMuteTargetMuted = false,
        Audio.AudioQuality AudioQuality = Audio.AudioQuality.Medium,
        // P948 — the live, persisted mouse sensitivity (native MouseSensitivity,
        // WinTrek.cpp:2809) so the Mouse Options labels show the value they act on.
        float MouseSensitivity = Flight.MouseFlightController.DefaultMouseSensitivity,
        // P979 — the EFFECTIVE visual flags (profile `visuals` group + the
        // --visuals launch override). Null renders the table defaults (all OFF).
        VisualOptions? Visuals = null,
        // P989 — whether the float HDR scene path really exists on this device
        // (flag on AND the RGBA16F target + output transform proven). Null = not
        // known yet (e.g. the intro menu before a flight session), which shows the
        // row's dependency in its description but claims nothing about activity.
        bool? HdrSceneActive = null,
        // SK1 — the sky tier; null hides the row (the browser has one sky).
        string? SkyTier = null,
        // SU1 — the glare strength of the new sun; null hides the row (the browser keeps no graphics settings).
        Rendering.Sky.SunGlare? SunGlare = null,
        Antialiasing? Antialiasing = null,
        // MA-016 — voice captions; null where the client has none (browser), which
        // leaves the row out.
        bool? VoiceCaptionsOn = null,
        // AS2 — a remodel pack with rocks is installed; without one their row is left out.
        bool HasRockRemodels = false,
        // MA-039 — null where matches cannot be recorded (browser, Quest): no rows.
        bool? RecordMatches = null,
        int RecordingLimitMb = 0,
        // SD1 — null where the client has no sound mixer (browser): no volumes page. NewSoundMix is null where the new
        // mix cannot run (Android, Quest): no row for it.
        Audio.SoundVolumes? Volumes = null,
        bool? NewSoundMix = null,
        // GM3 — null where the client has no music (browser): no row.
        bool? OnlineMusicOn = null,
        // null where the client keeps no sound settings (browser): no row.
        bool? BotChatterOn = null,
        bool? NewEffectsOn = null,
        // WL1 — null where the client has only one look (browser): no row.
        Rendering.WholeLook? Look = null,
        // AP1 — the key of the AI pilot; null where the client has none (browser): no row.
        string? AiPilotKey = null,
        string? AiCommanderKey = null,
        // BM1 — null where the client has no skirmish (browser): no row.
        bool? BombProposalsOn = null,
        // RP1 — the remodel packs in a few words; null where the client has none (browser, Android): no row.
        string? Remodels = null);

    /// <summary>The menu page currently showing (native's open submenu).</summary>
    public Page Current { get; private set; } = Page.Root;

    /// <summary>The highlighted row on the current page (settable so tests and the
    /// screen's pointer input can jump to a row).</summary>
    public int Row0 { get; set; }

    /// <summary>Back to the root menu with the first row highlighted (native
    /// re-opens the root every time the Options button is pressed).</summary>
    public void Reset()
    {
        Current = Page.Root;
        Row0 = 0;
        _first = 0;   // VP1 — a fresh page opens at its top
    }

    private const string AiCommanderDetail = "the AI commands your side, or you again (offline skirmish, each battle starts as its menu says)";
    private const string BombProposalsDetail = "while you command a skirmish, a popup asks who leads the next one";
    private const string RecordingLimitDetail = "then the oldest is deleted";
    private const string AiPilotDetail = "a bot flies your ship until you touch the controls (offline skirmish and servers that allow it, off in every new battle)";

    /// <summary>LA1 — a menu that shows <paramref name="page"/>, for the start window's lists.</summary>
    public static OptionsMenuModel At(Page page) => new() { Current = page };

    /// <summary>LA1 — rows that leave the list they are in.</summary>
    public static bool OpensAnotherScreen(OptionsCommand command) => command is OptionsCommand.GraphicsSettings or OptionsCommand.MapKeysAndControls
        or OptionsCommand.OpenRemodels or OptionsCommand.OpenSoundMenu or OptionsCommand.OpenGameMenu or OptionsCommand.OpenChatMenu
        or OptionsCommand.OpenMouseMenu or OptionsCommand.OpenVisualsMenu or OptionsCommand.OpenVolumesMenu;

    /// <summary>Move the highlight inside the current page, wrapping.</summary>
    public void Move(int delta, OptionsState state)
    {
        int n = Rows(state).Count;
        if (n == 0) return;
        Row0 = ((Row0 + delta) % n + n) % n;
    }

    /// <summary>The current page's rows, labels rendered from
    /// <paramref name="state"/> (native <c>Get...MenuString</c>).</summary>
    public IReadOnlyList<Row> Rows(OptionsState state)
    {
        switch (Current)
        {
            case Page.Sound:
                Row[] sound =
                [
                    new Row("Music: " + OnOff(state.MusicOn), OptionsCommand.ToggleMusic, 'M'),
                    new Row("Music Volume Up", OptionsCommand.MusicVolumeUp, 'U'),
                    new Row("Music Volume Down", OptionsCommand.MusicVolumeDown, 'D'),
                    // P893 — the positional-3D switch. Native had no such option
                    // (its sound menu is quality/hardware only), so this is a port
                    // addition for A/B-ing the 3D mix by ear.
                    new Row("Positional 3D Sound: " + OnOff(state.Sound3DOn), OptionsCommand.Toggle3DSound, 'P'),
                    new Row("Sound Quality: " + Audio.AudioQualityPresets.Normalize(state.AudioQuality)
                        + " (" + Audio.AudioQualityPresets.Budget(state.AudioQuality).DesiredVoices
                        + " voices)", OptionsCommand.CycleAudioQuality, 'Q'),
                ];
                if (state.OnlineMusicOn is { } online)   // right below the switch for all music
                    sound = [sound[0], new Row("Music in Online Matches: " + OnOff(online), OptionsCommand.ToggleOnlineMusic, 'O'), .. sound[1..]];
                if (state.VoiceCaptionsOn is { } captions)
                    sound = [.. sound, new Row("Voice Captions: " + OnOff(captions), OptionsCommand.ToggleVoiceCaptions, 'C')];
                if (state.BotChatterOn is { } chatter)
                    sound = [.. sound, new Row("Bot Chatter: " + OnOff(chatter), OptionsCommand.ToggleBotChatter, 'B')];
                if (state.NewEffectsOn is { } effects)
                    sound = [.. sound, new Row("New Effects and Backgrounds: " + OnOff(effects), OptionsCommand.ToggleNewEffects, 'E')];
                if (state.Volumes is not null)
                    sound = [.. sound, new Row("Volumes >", OptionsCommand.OpenVolumesMenu, 'V')];
                if (state.NewSoundMix is { } newMix)
                    sound = [.. sound, new Row("Sound mix: " + (newMix ? "new, for large battles" : "classic"), OptionsCommand.ToggleSoundMix, 'X')];
                return sound;
            case Page.Volumes:
                var volumes = state.Volumes ?? Audio.SoundVolumes.Default;
                var rows = new Row[VolumeLabels.Length];
                for (int i = 0; i < rows.Length; i++) rows[i] = new Row($"{VolumeLabels[i]}: {volumes[i]} %", null);
                return rows;
            case Page.Game:
                Row[] game =
                [
                    new Row("Chat/Mute/Filter >", OptionsCommand.OpenChatMenu, 'M'),
                    new Row("Linear Controls: " + OnOff(state.LinearControls), OptionsCommand.ToggleLinearControls, 'L'),
                    new Row("Mouse Dead Zone: " + DeadzoneLabel(state.Deadzone), OptionsCommand.CycleDeadzone, 'Z'),
                    new Row("Flip Y: " + OnOff(state.FlipY), OptionsCommand.ToggleFlipY, 'Y'),
                    new Row("Virtual Joystick: " + OnOff(state.VirtualJoystick), OptionsCommand.ToggleVirtualJoystick, 'J'),
                    new Row("Force Feedback: " + OnOff(state.ForceFeedback), OptionsCommand.ToggleForceFeedback, 'E'),
                    // P948 — native's Mouse Options submenu (idmMouseOptions 'Q',
                    // WinTrek.cpp:4539) holding the Raise/Lower sensitivity items
                    // (:4612-4613). This is the persisted MouseSensitivity value.
                    new Row("Mouse Options >", OptionsCommand.OpenMouseMenu, 'Q'),
                    new Row("Map Keys and Controls", OptionsCommand.MapKeysAndControls, 'C'),
                ];
                // AP1 — no switch, only what the key does: the AI pilot is off at the start of every battle.
                if (state.AiPilotKey is { } aiKey)
                    game = [.. game, new Row($"AI pilot: {(aiKey.Length > 0 ? aiKey : "no key")} - {AiPilotDetail}", OptionsCommand.MapKeysAndControls, 'A', AiPilotDetail)];
                if (state.AiCommanderKey is { } seatKey)   // AC1
                    game = [.. game, new Row($"AI commander: {(seatKey.Length > 0 ? seatKey : "no key")} - {AiCommanderDetail}", OptionsCommand.MapKeysAndControls, 'O', AiCommanderDetail)];
                if (state.BombProposalsOn is { } proposals)   // BM1
                    game = [.. game, new Row($"Bomb run proposals: {OnOff(proposals)} - {BombProposalsDetail}", OptionsCommand.ToggleBombProposals, 'B', BombProposalsDetail)];
                return state.RecordMatches is not { } record ? game :
                [
                    .. game,
                    new Row("Record my matches: " + OnOff(record) + " (chat is not included)", OptionsCommand.ToggleRecordMatches, 'R'),
                    new Row($"Recordings may use: {state.RecordingLimitMb} MB - {RecordingLimitDetail}", OptionsCommand.CycleRecordingLimit, 'S', RecordingLimitDetail),
                ];
            case Page.Chat:
                return new[]
                {
                    // Native's label is the ACTION: "Filter Chats Sent To All" while
                    // on, "Don't Filter Chats Sent To All" while off (WinTrek.cpp:5664-5667).
                    new Row(state.FilterChatsToAll
                            ? "Don't Filter Chats Sent To All"
                            : "Filter Chats Sent To All",
                        OptionsCommand.ToggleFilterChatsToAll, 'A'),
                    // P871b — native's per-player mute, whose only native UI is the
                    // player context menu's 'M' item (idmContextMutePlayer,
                    // WinTrek.cpp:3731-3734,4310) toggling PlayerInfo::SetMute
                    // (clintlib.h:326). The port has no context menu on a chat line,
                    // so the same toggle acts on the newest directory sender — the
                    // port extension's chat panel. Without it the lobby mute call had
                    // no UI at all.
                    new Row(state.ChatMuteTarget is { Length: > 0 } target
                            ? (state.ChatMuteTargetMuted ? "Unmute " : "Mute ") + target
                            : "Mute (no directory chat yet)",
                        OptionsCommand.ToggleMuteChatSender, 'M'),
                };
            case Page.Mouse:
                // P948 — native's Mouse Options submenu: step and end stops are
                // GetMouseSensMenuString's exact wording (WinTrek.cpp:5599-5615).
                return new[]
                {
                    new Row(Flight.MouseOptions.StepLabel(state.MouseSensitivity, +1),
                        OptionsCommand.MouseSensitivityUp, 'U'),
                    new Row(Flight.MouseOptions.StepLabel(state.MouseSensitivity, -1),
                        OptionsCommand.MouseSensitivityDown, 'D'),
                };
            case Page.Visuals:
                // P979 — generated from the flag TABLE, not hand-written per flag:
                // a toggle row, or a value row plus raise/lower for a numeric flag.
                return VisualPageRows(state).Select(entry => entry.Row).ToArray();
            default:
                Row[] root =
                [
                    new Row("Graphics Options", OptionsCommand.GraphicsSettings, 'O'),
                    new Row("Sound Options >", OptionsCommand.OpenSoundMenu, 'S'),
                    new Row("Game Options >", OptionsCommand.OpenGameMenu, 'G'),
                    // P979 — the port's Visuals page (visual enhancements, each a
                    // flag defaulting OFF; native has no counterpart).
                    new Row("Visuals >", OptionsCommand.OpenVisualsMenu, 'V'),
                    new Row("Map Keys and Controls", OptionsCommand.MapKeysAndControls, 'C'),
                ];
                if (state.Look is { } look)   // WL1 — the first thing a returning player looks for
                {
                    string about = Rendering.WholeLooks.Describe(look);
                    root = [new Row($"Look: {Rendering.WholeLooks.Name(look)} - {about}", OptionsCommand.CycleWholeLook, 'L', about), .. root];
                }
                int below = state.Look is null ? 1 : 2;
                return state.Remodels is { } remodels   // RP1 — right below the graphics
                    ? [.. root[..below], new Row("Remodelled Ships: " + remodels, OptionsCommand.OpenRemodels, 'R'), .. root[below..]] : root;
        }
    }

    /// <summary>
    /// P979 — the Visuals page, built from <see cref="VisualFlags.Definitions"/>
    /// so a new flag needs only a table row. Each entry keeps the flag key its
    /// row edits (<see cref="VisualKeyAt"/>), because the three visual commands
    /// are generic: the screen applies them to the row's key.
    /// </summary>
    private IReadOnlyList<(Row Row, string? Key)> VisualPageRows(OptionsState state)
    {
        var rows = new List<(Row Row, string? Key)>();
        foreach (var definition in VisualFlags.Definitions)
        {
            if (definition.NeedsRockPack && !state.HasRockRemodels) continue;   // AS2
            if (definition.Kind == VisualFlagKind.Range)
            {
                float value = state.Visuals?.Value(definition.Key) ?? definition.DefaultValue;
                rows.Add((new Row(
                    $"{definition.Label}: {VisualOptions.Format(value)} m - {definition.Description}",
                    null, '\0', definition.Description), definition.Key));
                rows.Add((new Row(RangeStepLabel(definition, value, +1), OptionsCommand.RaiseVisualRange, 'U'), definition.Key));
                rows.Add((new Row(RangeStepLabel(definition, value, -1), OptionsCommand.LowerVisualRange, 'D'), definition.Key));
            }
            else
            {
                // P989 — a flag that DEPENDS on another one (sim palette / ACES need
                // the HDR scene path) says so on its row once the device has decided:
                // "inactive" is the truthful state when the dependency is off or fell
                // back to 8-bit, and the enhancement really does nothing then.
                // MA028 — for a flag the device has no say in, the other flag alone decides.
                string note = definition.RequiresKey is { } requires
                    && (requires == VisualFlags.HdrPipelineKey ? state.HdrSceneActive == false
                        : !(state.Visuals?.IsOn(requires) ?? VisualFlags.Find(requires)?.DefaultOn ?? false))
                        ? " (inactive: needs " + (VisualFlags.Find(requires)?.Label ?? requires) + ")"
                        : "";
                rows.Add((new Row(
                    $"{definition.Label}: {VisualOptions.DescribeValue(definition, state.Visuals)} - {definition.Description}{note}",
                    OptionsCommand.ToggleVisualFlag, definition.Hotkey, definition.Description + note), definition.Key));
            }
        }
        if (state.SkyTier is { } sky)   // SK1 — absent where a head has only one sky
        {
            // VP2 — the name and the explanation stay separable: the label keeps
            // the whole "name - explanation" wording, Detail carries the part a
            // too-long line may cut.
            string skyName = sky switch { "native" => "Original", "hd" => "Photos", "procedural" => "New", _ => "Black" };
            string skyNote = sky switch
            {
                "native" => "the original nebula pictures",
                "hd" => "telescope pictures",
                "procedural" => "a computed sky for each sector",
                _ => "stars and planets",
            };
            rows.Add((new Row($"Sky: {skyName} - {skyNote}", OptionsCommand.CycleSkyTier, 'Y', skyNote), null));
        }
        if (state.SunGlare is { } glare)   // SU1
        {
            string glareNote = state.Visuals?.IsOn(VisualFlags.SunKey) == true ? "" : " (inactive: needs New sun)";
            // Only the "off" state carries an explanation; the others are short.
            string? glareDetail = glare == Rendering.Sky.SunGlare.Off
                ? "the sun's disc only" + glareNote : null;
            rows.Add((new Row("Sun glare: " + glare switch
            {
                Rendering.Sky.SunGlare.Off => "Off - the sun's disc only" + glareNote,
                Rendering.Sky.SunGlare.Low => "Low" + glareNote,
                _ => "Normal" + glareNote,
            }, OptionsCommand.CycleSunGlare, '\0', glareDetail), null));
        }
        if (state.Antialiasing is { } aa)
            // Native GetAAString uses this parenthesized menu form
            // (WinTrek/WinTrek.cpp:5964-5967). P1057 limits choices to 0/2/4/8.
            rows.Add((new Row($"Antialiasing ({AntialiasingOptions.Describe(aa)})", OptionsCommand.CycleAntialiasing), null));
        return rows;
    }

    /// <summary>P979 — the flag key the row at <paramref name="row"/> edits on the
    /// Visuals page (null when the page is not showing or the row is empty).</summary>
    public string? VisualKeyAt(int row, OptionsState state)
    {
        if (Current != Page.Visuals) return null;
        var rows = VisualPageRows(state);
        if (rows.Count == 0) return null;
        return rows[System.Math.Clamp(row, 0, rows.Count - 1)].Key;
    }

    private static string RangeStepLabel(VisualFlag definition, float value, int direction)
    {
        float step = definition.Step > 0f ? definition.Step : 1000f;
        float next = System.Math.Clamp(value + direction * step, definition.MinValue, definition.MaxValue);
        bool atStop = direction > 0 ? next <= value : next >= value;
        if (atStop)
            return (direction > 0 ? "Raise " : "Lower ") + definition.Label
                + (direction > 0 ? " (highest)" : " (lowest)");
        return (direction > 0 ? "Raise " : "Lower ") + definition.Label + " to " + VisualOptions.Format(next) + " m";
    }

    /// <summary>Activate the highlighted row: a submenu opens (and the highlight
    /// resets to its first row), a leaf returns its command.</summary>
    public OptionsCommand? Activate(OptionsState state)
    {
        var rows = Rows(state);
        if (rows.Count == 0) return null;
        var row = rows[System.Math.Clamp(Row0, 0, rows.Count - 1)];
        if (row.Command is not { } cmd) return null;
        switch (cmd)
        {
            case OptionsCommand.OpenSoundMenu: return Open(Page.Sound);
            case OptionsCommand.OpenGameMenu: return Open(Page.Game);
            case OptionsCommand.OpenChatMenu: return Open(Page.Chat);
            case OptionsCommand.OpenMouseMenu: return Open(Page.Mouse);
            case OptionsCommand.OpenVisualsMenu: return Open(Page.Visuals);
            case OptionsCommand.OpenVolumesMenu: _volumesRow = Row0; return Open(Page.Volumes);
            default: return cmd;
        }
    }

    /// <summary>VP1 — descend one level: the new page opens at its first row
    /// and its scroll window resets to the top.</summary>
    private OptionsCommand? Open(Page page)
    {
        Current = page;
        Row0 = 0;
        _first = 0;
        return null;
    }

    /// <summary>Find a row by its native hotkey on the current page.</summary>
    public OptionsCommand? CommandForHotkey(char key, OptionsState state)
    {
        if (key == '\0') return null;
        var rows = Rows(state);
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Hotkey == char.ToUpperInvariant(key) && rows[i].Command is { } cmd)
            {
                // Generic visual commands use the selected row to resolve their
                // table key. A hotkey must select the row it actually names.
                if (cmd is OptionsCommand.ToggleVisualFlag or OptionsCommand.RaiseVisualRange or OptionsCommand.LowerVisualRange
                    or OptionsCommand.OpenVolumesMenu)   // SD1 — a page is opened through its row, too
                    Row0 = i;
                return cmd;
            }
        return null;
    }

    private int _volumesRow;   // SD1 — the row that opened the volumes page

    /// <summary>ESC/Back: leave a submenu for the root; returns false when
    /// already at the root (the screen then closes the menu, native's
    /// OnCancel).</summary>
    public bool Back()
    {
        if (Current == Page.Root) return false;
        if (Current == Page.Volumes) { Current = Page.Sound; Row0 = _volumesRow; return true; }
        Current = Page.Root;
        Row0 = 0;
        _first = 0;   // VP1 — the root opens at its top
        return true;
    }

    /// <summary>The native "on"/"off" wording for a switch.</summary>
    public static string OnOff(bool on) => on ? "on" : "off";

    /// <summary>The deadzone label native shows in
    /// <c>GetDeadzoneMenuString()</c> (WinTrek.cpp:4567 area): the port's
    /// presets are Smallest/Small/Large, described in percent like the in-flight
    /// log line.</summary>
    public static string DeadzoneLabel(float deadzone) =>
        ((int)System.MathF.Round(deadzone * 100f)).ToString(CultureInfo.InvariantCulture) + "%";
}

/// <summary>SD1 — what the pad and the pointer ask of the options menu in one frame.</summary>
public struct OptionsMenuInput
{
    public bool Up, Down, Left, Right, Accept, Back, Click;
    public int Wheel;
    /// <summary>The volume the held pointer points at.</summary>
    public int? Percent;
}
