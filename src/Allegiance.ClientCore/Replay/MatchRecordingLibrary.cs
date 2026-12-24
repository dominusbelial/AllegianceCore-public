using System.Globalization;
using System.Text;

namespace Allegiance.ClientCore.Replay;

/// <summary>MA-039 — one row of the recordings list. <see cref="Problem"/> is the refusal sentence, null when the
/// file can be played as far as its head tells. <see cref="OtherVersion"/> is the game version that made it, when that
/// is not this one.</summary>
public sealed record MatchRecordingEntry(string Path, DateTime StartLocal, string Map, TimeSpan Length, MatchResult Result,
    long Bytes, string? Problem, string? OtherVersion = null);

/// <summary>
/// MA-039 — the folder of match recordings beside the player settings. It keeps <c>recordings.index</c>, the ids of
/// the files this feature wrote on this profile. Only a file whose head carries an id from that index is ever
/// deleted: a renamed recording still counts, a foreign file or a recording copied in from elsewhere does not.
/// </summary>
public sealed class MatchRecordingLibrary(string folder)
{
    public const string Extension = ".alrec";
    public const string IndexName = "recordings.index";
    public string Folder { get; } = folder;
    private string IndexPath => Path.Combine(Folder, IndexName);

    /// <summary>All recordings, newest first. Never throws: an unreadable file is a row with its problem.</summary>
    public IReadOnlyList<MatchRecordingEntry> List(string gameVersion)
    {
        var rows = new List<MatchRecordingEntry>();
        foreach (var file in Files())
        {
            DateTime start = default;
            string map = Path.GetFileNameWithoutExtension(file.Name);
            long bytes = 0;
            try
            {
                start = file.LastWriteTime;
                bytes = file.Length;
                using var stream = Open(file.FullName);
                var known = TryIdentify(stream);
                if (known is not null) { start = known.StartUtc.ToLocalTime(); map = known.Map; }
                stream.Position = 0;
                var head = MatchRecordingHeader.Read(stream);
                rows.Add(new(file.FullName, start, map, TimeSpan.FromMicroseconds(head.DurationMicroseconds), head.Result, bytes, null,
                    head.GameVersion == gameVersion ? null : head.GameVersion));
            }
            catch (Exception ex) when (ex is MatchRecordingRefusedException or IOException or UnauthorizedAccessException)
            {
                rows.Add(new(file.FullName, start, map, default, MatchResult.Unknown, bytes,
                    ex is MatchRecordingRefusedException ? ex.Message : "This recording cannot be opened."));
            }
        }
        return rows.OrderByDescending(r => r.StartLocal).ThenByDescending(r => r.Path, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Bytes of the recordings this feature wrote, without <paramref name="except"/>.</summary>
    public long OwnBytes(string? except = null) => Own(except).Sum(o => o.File.Length);

    /// <summary>Delete the oldest own recordings until the rest plus <paramref name="wanted"/> bytes fit in
    /// <paramref name="limit"/>. Returns how many went. A file that is open or cannot be deleted is skipped.</summary>
    public int MakeRoom(long limit, long wanted, string? except = null)
    {
        var own = Own(except);
        long total = own.Sum(o => o.File.Length);
        int deleted = 0;
        foreach (var (file, _) in own.OrderBy(o => o.Start).ThenBy(o => o.File.Name, StringComparer.Ordinal))
        {
            if (total + wanted <= limit) break;
            try
            {
                long bytes = file.Length;
                // A second running client may still be writing it.
                using (new FileStream(file.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                file.Delete();
                total -= bytes;
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return deleted;
    }

    /// <summary>A free path named by local date and map; the id is written to the index before the file exists.</summary>
    internal string Claim(Guid id, DateTime startUtc, string map)
    {
        Directory.CreateDirectory(Folder);
        File.AppendAllText(IndexPath, id.ToString("N") + "\n");
        string stem = Stem(startUtc, map);
        string path = Path.Combine(Folder, stem + Extension);
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(Folder, $"{stem}_{n}{Extension}");
        return path;
    }

    /// <summary>
    /// RM1 — give a finished file the name it would have had for <paramref name="map"/> (the map was named
    /// after the file began). The recorder writes the head before it calls this, so the handle is closed and the
    /// move works on every system; a name already taken gets the same running number <see cref="Claim"/> uses.
    /// Returns the path the file has now, which is <paramref name="path"/> when nothing had to change.
    /// </summary>
    internal string Rename(string path, DateTime startUtc, string map)
    {
        string stem = Stem(startUtc, map);
        string target = Path.Combine(Folder, stem + Extension);
        if (Path.GetFileName(target) == Path.GetFileName(path)) return path;
        for (int n = 2; File.Exists(target); n++) target = Path.Combine(Folder, $"{stem}_{n}{Extension}");
        File.Move(path, target);
        return target;
    }

    private static string Stem(DateTime startUtc, string map)
        => startUtc.ToLocalTime().ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "_" + SafeName(map);

    /// <summary>
    /// RM1 — the map's own name as it went over the wire: the last element of what the server sent, without its
    /// extension. Native's <c>MissionParams.szCustomMapFile</c> is a bare file name
    /// (<c>Allegiance/src/Igc/igc.h:1119</c>, filled from the catalog at <c>WinTrek/newgamescreen.cpp:1001</c>),
    /// but another server may send a whole path, and no recording may carry a folder from another computer.
    /// Empty when the server named nothing.
    /// </summary>
    internal static string MapName(string? sent)
    {
        if (sent is not { Length: > 0 }) return "";
        int cut = sent.LastIndexOfAny(['/', '\\']);
        string file = cut >= 0 ? sent[(cut + 1)..] : sent;
        int dot = file.LastIndexOf('.');
        return (dot > 0 ? file[..dot] : file).Trim();
    }

    /// <summary>Letters, digits, dash and underscore only, so no map or game name can leave the folder.</summary>
    internal static string SafeName(string map)
    {
        var name = new StringBuilder();
        foreach (char c in map)
            if (name.Length < 40) name.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-');
        string trimmed = name.ToString().Trim('-');
        return trimmed.Length > 0 ? trimmed : "match";
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static MatchRecordingHeader? TryIdentify(Stream stream)
    {
        try { return MatchRecordingHeader.Read(stream, play: false); }
        catch (MatchRecordingRefusedException) { return null; }
    }

    private FileInfo[] Files()
    {
        try { return Directory.Exists(Folder) ? new DirectoryInfo(Folder).GetFiles("*" + Extension) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private List<(FileInfo File, DateTime Start)> Own(string? except)
    {
        var own = new List<(FileInfo, DateTime)>();
        HashSet<string> ids;
        try { ids = File.Exists(IndexPath) ? [.. File.ReadAllLines(IndexPath)] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return own; }
        if (ids.Count == 0) return own;
        foreach (var file in Files())
        {
            // A link's target belongs to somebody else.
            if (file.FullName == except || file.LinkTarget is not null) continue;
            try
            {
                using var stream = Open(file.FullName);
                if (TryIdentify(stream) is { } head && ids.Contains(head.Id.ToString("N"))) own.Add((file, head.StartUtc));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return own;
    }
}
