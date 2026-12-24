using System.Globalization;
using Allegiance.ClientCore.Replay;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-039 — the words of the recording sign, shared by every HUD style (native has no recorder, so this is a
/// port addition). The renderer only places and colours them.</summary>
public sealed class MatchRecordingSign
{
    public const double NoticeSeconds = 10;
    private MatchRecorderState _state = MatchRecorderState.Closed;
    private int _deleted;
    private string? _notice;
    private double _noticeUntil;

    /// <summary>Null: draw nothing. Otherwise the text, and whether it is recording now (the lit dot).</summary>
    public (string Text, bool Recording)? Current { get; private set; }

    public void Update(MatchRecorderState state, int deletedForRoom, double now)
    {
        if (state != _state)
        {
            _notice = state switch
            {
                MatchRecorderState.DiskFull => "Recording stopped: the disk is full",
                MatchRecorderState.SizeLimit => "Recording stopped: the size limit is reached",
                MatchRecorderState.Failed => "Recording stopped: the file cannot be written",
                _ => null,
            };
            _noticeUntil = now + NoticeSeconds;
            _state = state;
        }
        if (deletedForRoom > _deleted && state is MatchRecorderState.Waiting or MatchRecorderState.Recording)
        {
            _notice = "Size limit: oldest recording deleted";
            _noticeUntil = now + NoticeSeconds;
        }
        _deleted = deletedForRoom;
        if (_notice is not null && now >= _noticeUntil) _notice = null;
        bool recording = state == MatchRecorderState.Recording;
        Current = (recording, _notice) switch
        {
            (true, null) => ("REC", true),
            (true, { } notice) => ("REC - " + notice, true),
            (false, { } notice) => (notice, false),
            _ => null,
        };
    }

    public void Clear() { Current = null; _state = MatchRecorderState.Closed; _deleted = 0; _notice = null; }
}

/// <summary>MA-039 — the "Watch a recording" list: rows, selection and scrolling, without graphics.</summary>
public sealed class RecordingsScreenModel
{
    public const string ChatLine = "Recordings hold what your own client received. Chat is not included.";
    public const string Hint = "UP/DOWN or mouse select   ENTER or click watch   0-9 start second   ESC back";
    public const string BackLabel = "Back";
    public const float FirstRowY = 142f, RowStep = 26f;

    public IReadOnlyList<MatchRecordingEntry> Entries { get; private set; } = [];
    /// <summary>The highlighted row; <see cref="Entries"/>.Count is the Back row.</summary>
    public int Selected { get; private set; }
    public int First { get; private set; }
    /// <summary>Why the last file was refused, or a word about loading.</summary>
    public string Message { get; set; } = "";
    /// <summary>SD1 — the second playback starts at, as typed.</summary>
    public string StartDigits { get; private set; } = "";
    public int StartSecond => StartDigits.Length == 0 ? 0 : int.Parse(StartDigits, CultureInfo.InvariantCulture);
    public void TypeStart(char digit) { if (char.IsAsciiDigit(digit) && StartDigits.Length < 5) StartDigits = (StartDigits + digit).TrimStart('0'); }
    public void EraseStart() { if (StartDigits.Length > 0) StartDigits = StartDigits[..^1]; }
    /// <summary>Empty while nothing is typed.</summary>
    public string StartLine => StartSecond == 0 ? ""
        : $"Starts at second {StartSecond} ({Clock(TimeSpan.FromSeconds(StartSecond))}). BACKSPACE takes a digit back.";

    public bool BackSelected => Selected == Entries.Count;
    public int Count => Entries.Count + 1;

    public void Load(IReadOnlyList<MatchRecordingEntry> entries)
    {
        string? keep = Selected < Entries.Count ? Entries[Selected].Path : null;
        Entries = entries;
        int at = keep is null ? 0 : entries.ToList().FindIndex(e => e.Path == keep);
        Selected = Math.Max(0, at);
        First = 0;
    }

    public void Move(int delta) => Select(((Selected + delta) % Count + Count) % Count);
    /// <summary>Page keys and the wheel stop at the ends.</summary>
    public void Step(int delta) => Select(Math.Clamp(Selected + delta, 0, Count - 1));
    public void Select(int index) { Selected = Math.Clamp(index, 0, Count - 1); }

    /// <summary>How many rows fit between the header and the four footer lines.</summary>
    public static int VisibleRows(float height) => Math.Max(1, (int)((height - FirstRowY - 128f) / RowStep));

    /// <summary>Scroll so the selection is in view; returns the rows to draw.</summary>
    public (int First, int Count) Window(float height)
    {
        int visible = VisibleRows(height);
        First = Math.Clamp(First, Math.Max(0, Selected - visible + 1), Selected);
        First = Math.Clamp(First, 0, Math.Max(0, Count - visible));
        return (First, Math.Min(visible, Count - First));
    }

    public static IntroRect Band(int row, float width) => new(40, FirstRowY + row * RowStep - 3, width - 80, RowStep - 4);

    /// <summary>The entry under a pointer, or -1.</summary>
    public int Hit(float x, float y, float width, float height)
    {
        var (first, count) = Window(height);
        for (int i = 0; i < count; i++)
        {
            var band = Band(i, width);
            if (x >= band.X && x <= band.Right && y >= band.Y && y <= band.Bottom) return first + i;
        }
        return -1;
    }

    /// <summary>The four column texts of a row.</summary>
    public static string[] Cells(MatchRecordingEntry e) =>
    [
        e.StartLocal.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), Ascii(e.Map),
        e.Problem is null ? Clock(e.Length) : "-", e.Problem is null ? ResultText(e.Result) : "Cannot be played",
    ];

    /// <summary>MA-039b — a recording of another game version plays, with this word of warning.</summary>
    public static string VersionNote(MatchRecordingEntry e)
        => e.OtherVersion is { } version && e.Problem is null ? $"Made by version {Ascii(version)}; may look different." : "";

    /// <summary>The last column: the result, and behind it the version note as far as it fits.</summary>
    public static string ResultCell(MatchRecordingEntry e, Func<string, float> width, float room)
    {
        string result = Cells(e)[3];
        if (VersionNote(e).Length == 0) return result;
        string full = $"{result} (made by version {Ascii(e.OtherVersion!)}; may look different)";
        return width(full) <= room ? full : $"{result} (v{Ascii(e.OtherVersion!)})";
    }

    public static string Label(MatchRecordingEntry e) => Row(Cells(e)) + (VersionNote(e) is { Length: > 0 } note ? "  " + note : "");
    private static string Row(params string[] cells) => string.Join("  ", cells);

    /// <summary>Column anchors as a share of the row's width.</summary>
    public static readonly float[] Columns = [0f, 0.30f, 0.58f, 0.70f];
    public static readonly string[] HeaderCells = ["Date", "Map", "Length", "Result"];

    public static string ResultText(MatchResult result) => result switch
    {
        MatchResult.Won => "Won", MatchResult.Lost => "Lost", MatchResult.Draw => "Draw",
        MatchResult.Left => "You left early", MatchResult.Disconnected => "Connection lost",
        MatchResult.DiskFull => "Cut: disk full", MatchResult.SizeLimit => "Cut: size limit", _ => "Unknown",
    };

    public static string Clock(TimeSpan t) => t.TotalHours >= 1
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}")
        : string.Create(CultureInfo.InvariantCulture, $"{t.Minutes}:{t.Seconds:00}");

    /// <summary>The state of the option and the limit, in one line.</summary>
    public static string StateLine(bool recording, int limitMb) => recording
        ? $"Recording is on. At {limitMb} MB the oldest recordings are deleted first."
        : $"Recording is off (Options, Game Options). At {limitMb} MB the oldest are deleted first.";

    /// <summary>The baked fonts have no other glyphs, and a missing one would throw.</summary>
    public static string Ascii(string text) => string.Concat(text.Select(c => c is >= ' ' and <= '~' ? c : '?'));
}

public enum RewatchButton { None, Pause, Speed, View, Again, Mix, Close }

/// <summary>MA-039 — what the player does while a recording plays: pause, speed and view. SD1 adds the last
/// seconds once more, and the other sound mix.</summary>
public sealed class RewatchControls
{
    public static readonly int[] Speeds = [1, 2, 4, 8];
    private int _speed;
    public bool Paused { get; private set; }
    public bool Director { get; private set; }
    public int Speed => Speeds[_speed];
    /// <summary>Recorded seconds per real second.</summary>
    public int Rate => Paused ? 0 : Speed;

    public void Press(RewatchButton button)
    {
        switch (button)
        {
            case RewatchButton.Pause: Paused = !Paused; break;
            case RewatchButton.Speed: _speed = (_speed + 1) % Speeds.Length; break;
            case RewatchButton.View: Director = !Director; break;
        }
    }

    /// <summary>SD1 — how far <see cref="RewatchButton.Again"/> goes back.</summary>
    public const int AgainSeconds = 15;

    public const float BarHeight = 58f;
    /// <summary>The bar covers the upper left corner only, where nothing else is drawn in a recording.</summary>
    public static float BarWidth(float window) => Math.Min(776f, window);
    /// <param name="newMix">Which sound mix plays; null where there is only one.</param>
    public string Label(RewatchButton button, bool ended, bool? newMix = null) => button switch
    {
        RewatchButton.Pause => ended ? "The end" : Paused ? "SPACE play" : "SPACE pause",
        RewatchButton.Speed => $"F speed {Speed}x",
        RewatchButton.View => Director ? "V view: director" : "V view: own",
        RewatchButton.Again => $"R last {AgainSeconds} s",
        RewatchButton.Mix => newMix is { } on ? "M mix: " + (on ? "NEW" : "TODAY'S") : "one sound mix",
        RewatchButton.Close => "ESC close",
        _ => "",
    };

    public static readonly RewatchButton[] Buttons = [RewatchButton.Pause, RewatchButton.Speed, RewatchButton.View, RewatchButton.Again, RewatchButton.Mix, RewatchButton.Close];

    /// <summary>Equal buttons in the bar's second line, for drawing and for the pointer.</summary>
    public static IntroRect Rect(RewatchButton button, float width)
    {
        float each = (BarWidth(width) - 16f) / Buttons.Length;
        return new(12 + Array.IndexOf(Buttons, button) * each, 28, each - 8, 26);
    }

    public static RewatchButton Hit(float x, float y, float width)
        => Buttons.FirstOrDefault(b => Rect(b, width) is var r && x >= r.X && x <= r.Right && y >= r.Y && y <= r.Bottom);
}
