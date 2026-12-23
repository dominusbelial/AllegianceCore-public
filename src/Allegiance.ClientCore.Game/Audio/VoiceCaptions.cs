using System.Text.Json;
using Allegiance.Core.Audio;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>MA-016 — hears about every listed voice line (<c>vo_*</c>) that
/// <see cref="SoundManager"/> really plays. A line that is muted, dropped by the
/// <see cref="VoiceBudget"/>, or refused by its native mutex is never started.</summary>
public interface IVoiceLineListener
{
    /// <summary>The line is audible. <paramref name="speaker"/> is the pilot who
    /// sent it, when the game knows.</summary>
    void LineStarted(long id, string stem, string? speaker);
    /// <summary>The recording played to its end.</summary>
    void LineEnded(long id);
    /// <summary>The recording was stopped before its end.</summary>
    void LineCut(long id);
}

/// <summary>MA-016 — the shipped caption text, <c>Content/voice-captions.json</c>,
/// generated from <c>docs/VOICE_LINES.md</c> by
/// <c>scripts/generate-voice-captions.py</c>. A line the list has no certain
/// wording for is absent, and shows nothing.</summary>
public sealed class VoiceCaptionCatalog
{
    public static readonly VoiceCaptionCatalog Empty = new(new Dictionary<string, string>());
    public IReadOnlyDictionary<string, string> Captions { get; }

    public VoiceCaptionCatalog(IReadOnlyDictionary<string, string> captions) => Captions = captions;

    public static string ShippedPath => Path.Combine(AppContext.BaseDirectory, "Content", "voice-captions.json");

    public static VoiceCaptionCatalog Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var captions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.GetProperty("captions").EnumerateObject())
            if (entry.Value.GetString() is { Length: > 0 } text) captions[entry.Name] = text;
        return new(captions);
    }

    /// <summary>The shipped file, or no captions when it is missing or unreadable.</summary>
    public static VoiceCaptionCatalog Load(string path)
    {
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception ex)
        {
            Console.WriteLine($"[monogame] voice captions unavailable ({ex.GetType().Name})");
            return Empty;
        }
    }
}

/// <summary>One caption on the screen.</summary>
/// <param name="Speaker">Who speaks, or null when the game does not know.</param>
public sealed record VoiceCaption(long Id, string Text, string? Speaker, bool Urgent);

/// <summary>
/// MA-016 — which voice captions show, and for how long. Pure: the sound manager
/// reports lines, the game calls <see cref="Update"/> once per drawn frame, and the
/// HUD draws <see cref="Visible"/>. Native shows no captions for its voices; the
/// text it puts in the chat list is the message's own
/// (<c>WinTrek/trekigc.cpp:4507-4536</c>).
/// </summary>
public sealed class VoiceCaptions : IVoiceLineListener
{
    public const int MaxVisible = 2;
    public const double MinSeconds = 2.0, MaxSeconds = 8.0;
    /// <summary>A line that found both places taken is no longer worth showing
    /// after this long.</summary>
    public const double MaxWaitSeconds = 4.0;
    private const int MaxPending = 8;
    public const string StationComputer = "Station computer", Training = "Training";

    private sealed class Entry
    {
        public required VoiceCaption Caption;
        public long Id;
        public bool Playing = true;
        public double Since = double.NaN;   // arrival while waiting, first shown while visible
        public double ReadUntil;
    }

    private VoiceCaptionCatalog _catalog;
    private readonly List<Entry> _pending = new(MaxPending), _active = new(MaxVisible);
    private readonly List<VoiceCaption> _visible = new(MaxVisible);
    private bool _enabled;

    public VoiceCaptions(VoiceCaptionCatalog? catalog = null) => _catalog = catalog ?? VoiceCaptionCatalog.Empty;

    /// <summary>Oldest first, at most <see cref="MaxVisible"/>.</summary>
    public IReadOnlyList<VoiceCaption> Visible => _visible;

    /// <summary>Whether a caption shows or waits, so the HUD must keep room.</summary>
    public bool Busy => _active.Count > 0 || _pending.Count > 0;

    public bool Enabled
    {
        get => _enabled;
        set { if (!value) Clear(); _enabled = value; }
    }

    public void UseCatalog(VoiceCaptionCatalog catalog) => _catalog = catalog;

    public void Clear()
    {
        _pending.Clear();
        _active.Clear();
        _visible.Clear();
    }

    /// <summary>Time to read a caption: 14 characters a second after a short start,
    /// never under <see cref="MinSeconds"/>, however short the recording is.</summary>
    public static double ReadingSeconds(int characters) =>
        Math.Clamp(0.8 + characters / 14.0, MinSeconds, MaxSeconds);

    /// <summary>Lines about danger to you or your base, and calls to act now. Native
    /// ranks its queue the same way: these pilot lines carry <c>PrioritySound(20, …)</c>
    /// (<c>Artwork/sounddef.mdl</c>, <see cref="NativeVoiceCue.Priority"/>). The
    /// computer's own lines and the pilots' reports of an attack all have priority 0
    /// there, so those alarms are named here (the port's choice).</summary>
    public static bool IsUrgent(string stem)
    {
        if (stem.StartsWith("vo_attack_", StringComparison.Ordinal)
            || stem.StartsWith("vo_critical_", StringComparison.Ordinal)) return true;
        if (stem is "vo_sal_hullcritical" or "vo_sal_redalert" or "vo_sal_coremeltdown" or "vo_sal_boundryexceeded"
            or "vo_sal_sectorcrowded" or "vo_sal_shieldsdown" or "vo_sal_shieldsoffline" or "vo_sal_stationrisk"
            or "vo_sal_carrieratrisk" or "vo_sal_carrierattack" or "vo_sal_minercritical" or "vo_miner_underattack"
            or "vo_stolen_flag" or "vo_player_baseunderattack" or "vo_player_inboundenemybomb"
            or "vo_player_inboundenemycap" or "vo_player_inboundenemyfight" or "vo_player_inboundenemytrans") return true;
        foreach (var cue in NativeVoiceCatalog.Definitions.Values)
            if (cue.Priority >= 20 && cue.Stem == stem) return true;
        return false;
    }

    /// <summary>The announcer's lines are the computer's whoever triggered them; any
    /// other line belongs to its sender, and an unknown sender is not guessed.</summary>
    public static string? SpeakerOf(string stem, string? sender)
    {
        foreach (string computer in ComputerLines)
            if (stem.StartsWith(computer, StringComparison.Ordinal)) return StationComputer;
        return string.IsNullOrWhiteSpace(sender) ? null : sender;
    }

    private static readonly string[] ComputerLines =
        ["vo_sal_", "vo_attack_", "vo_destroy_", "vo_capture_", "vo_critical_", "vo_secured_", "vo_stolen_", "vo_time_"];

    public void LineStarted(long id, string stem, string? speaker)
    {
        if (!_enabled || !_catalog.Captions.TryGetValue(stem, out var text)) return;
        bool urgent = IsUrgent(stem);
        if (_pending.Count >= MaxPending)
        {
            int routine = _pending.FindIndex(p => !p.Caption.Urgent);
            if (routine < 0) { if (!urgent) return; routine = 0; }
            _pending.RemoveAt(routine);
        }
        _pending.Add(new Entry { Id = id, Caption = new(id, text, SpeakerOf(stem, speaker), urgent) });
    }

    public void LineEnded(long id)
    {
        foreach (var e in _pending) if (e.Id == id) e.Playing = false;
        foreach (var e in _active) if (e.Id == id) e.Playing = false;
    }

    public void LineCut(long id)
    {
        Remove(_pending, id);
        Remove(_active, id);
    }

    private static void Remove(List<Entry> entries, long id)
    {
        for (int i = entries.Count - 1; i >= 0; i--) if (entries[i].Id == id) entries.RemoveAt(i);
    }

    /// <summary>Advance one frame. Nothing is allocated while no line plays.</summary>
    /// <param name="onScreen">The text the player can already read this frame (the
    /// visible chat lines and tips).</param>
    /// <param name="shownWhole">Whether such a line fits its pane; one that is cut
    /// short does not count as readable. Null: all fit.</param>
    public void Update(double now, IReadOnlyList<string>? onScreen = null, Func<string, bool>? shownWhole = null)
    {
        if (!Busy)
        {
            if (_visible.Count > 0) _visible.Clear();
            return;
        }
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var e = _active[i];
            if (!e.Playing && now >= e.ReadUntil || OnScreen(e.Caption, onScreen, shownWhole)) _active.RemoveAt(i);
        }
        // Urgent lines take a place first, then the order they were spoken in.
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < _pending.Count;)
            {
                var e = _pending[i];
                if (e.Caption.Urgent != (pass == 0)) { i++; continue; }
                if (double.IsNaN(e.Since)) e.Since = now;
                if (OnScreen(e.Caption, onScreen, shownWhole) || Repeat(e, now) || Show(e, now)
                    || now - e.Since > MaxWaitSeconds) _pending.RemoveAt(i);
                else i++;
            }
        _visible.Clear();
        foreach (var e in _active) _visible.Add(e.Caption);
    }

    // The same words from the same speaker keep their caption instead of adding one.
    private bool Repeat(Entry e, double now)
    {
        foreach (var a in _active)
        {
            if (a.Caption.Text != e.Caption.Text || a.Caption.Speaker != e.Caption.Speaker) continue;
            a.Id = e.Id;
            a.Playing = e.Playing;
            a.ReadUntil = now + ReadTime(a.Caption);
            return true;
        }
        return false;
    }

    private bool Show(Entry e, double now)
    {
        if (_active.Count >= MaxVisible)
        {
            // A routine caption yields to an urgent one at once. Otherwise a caption
            // yields to its own rank or higher, and only once it could be read.
            int leaves = -1;
            for (int i = 0; i < _active.Count && leaves < 0; i++)
                if (!_active[i].Caption.Urgent && (e.Caption.Urgent || now >= _active[i].ReadUntil)) leaves = i;
            for (int i = 0; i < _active.Count && leaves < 0; i++)
                if (e.Caption.Urgent && now >= _active[i].ReadUntil) leaves = i;
            if (leaves < 0) return false;
            _active.RemoveAt(leaves);
        }
        e.Since = now;
        e.ReadUntil = now + ReadTime(e.Caption);
        _active.Add(e);
        return true;
    }

    private static double ReadTime(VoiceCaption caption) =>
        ReadingSeconds(caption.Text.Length + (caption.Speaker?.Length ?? 0));

    private static bool OnScreen(VoiceCaption caption, IReadOnlyList<string>? lines, Func<string, bool>? shownWhole)
    {
        if (lines is null) return false;
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].Contains(caption.Text, StringComparison.OrdinalIgnoreCase)
                && (caption.Speaker is null or StationComputer or Training
                    || lines[i].Contains(caption.Speaker, StringComparison.OrdinalIgnoreCase))
                && (shownWhole is null || shownWhole(lines[i]))) return true;
        return false;
    }
}
