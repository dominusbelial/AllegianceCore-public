using System.Text;

namespace Allegiance.SinglePlayer.Challenges;

/// <summary>Which shipped challenge belongs to a week. Weeks start on Monday 00:00 UTC and are counted without a break
/// from one fixed Monday, so New Year changes nothing (a year has 52 or 53 calendar weeks, and 53 would repeat or skip).</summary>
public static class ChallengeCalendar
{
    private static readonly DateTime FirstMonday = new(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);

    public static int WeekNumber(DateTime utc)
    {
        if (utc.Kind != DateTimeKind.Utc) throw new ArgumentException("The week is counted in UTC.", nameof(utc));
        return (int)Math.Floor((utc - FirstMonday).TotalDays / 7);
    }

    /// <summary>The Monday the week of <paramref name="utc"/> began.</summary>
    public static DateTime WeekStart(DateTime utc) => FirstMonday.AddDays(7L * WeekNumber(utc));

    public static int Index(DateTime utc, int challenges) => ((WeekNumber(utc) % challenges) + challenges) % challenges;
}

/// <summary>A challenge on offer, or a file that was refused and why.</summary>
public sealed record ChallengeEntry(string Source, Challenge? Challenge, IReadOnlyList<ChallengeProblem> Problems, bool Shipped)
{
    public bool ThisWeek { get; init; }
}

/// <summary>MA-037 — the three shipped challenges and the player's own folder.</summary>
public static class ChallengeLibrary
{
    public const int MaxFiles = 32;
    private const string Prefix = "challenge.";

    /// <summary>The names inside the program, in the order the weeks go through them.</summary>
    public static readonly string[] ShippedNames = ["hold-the-line.json", "short-fuse.json", "outnumbered.json"];

    public static string ShippedText(string name)
    {
        using var stream = typeof(ChallengeLibrary).Assembly.GetManifestResourceStream(Prefix + name)
            ?? throw new FileNotFoundException($"The challenge {name} is not part of this program.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>This week's challenge first, then the other two.</summary>
    public static IReadOnlyList<ChallengeEntry> Shipped(DateTime utc)
    {
        int week = ChallengeCalendar.Index(utc, ShippedNames.Length);
        return Enumerable.Range(0, ShippedNames.Length).Select(i =>
        {
            string name = ShippedNames[(week + i) % ShippedNames.Length];
            var (challenge, problems) = ChallengeFile.Read(ShippedText(name));
            return new ChallengeEntry(name, challenge, problems, true) { ThisWeek = i == 0 };
        }).ToArray();
    }

    /// <summary>The <c>*.json</c> files directly inside <paramref name="folder"/>. The folder is optional and never made
    /// here; sub-folders and links are not opened. A bad file is listed with its problems and stops nothing else.</summary>
    public static IReadOnlyList<ChallengeEntry> FromFolder(string folder)
    {
        string[] files;
        try
        {
            if (!Directory.Exists(folder)) return [];
            files = Directory.GetFiles(folder, "*.json", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = false });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [Refused("challenges", "the folder cannot be read.", "a folder you may open.")];
        }
        return files.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Take(MaxFiles).Select(ReadFile).ToArray();
    }

    public static ChallengeEntry ReadFile(string path)
    {
        string name = Path.GetFileName(path);
        try
        {
            var info = new FileInfo(path);
            if (info.LinkTarget is not null) return Refused(name, "this is a link to another file.", "the file itself.");
            if (info.Length > ChallengeFile.MaxBytes) return Refused(name, $"this file has {info.Length} bytes.", $"at most {ChallengeFile.MaxBytes} bytes.");
            var (challenge, problems) = ChallengeFile.Read(File.ReadAllText(path));
            return new(name, challenge, problems, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Refused(name, "this file cannot be read.", "a file you may open.");
        }
    }

    private static ChallengeEntry Refused(string name, string wrong, string good) => new(name, null, [new(name, wrong, good)], false);
}
