using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Allegiance.Lobby.Events;

/// <summary>
/// MA-054 — the JSON body posted for an event. <c>Text</c> and <c>Content</c> are the
/// same readable line under the two names common chat services read
/// (Slack/Mattermost: <c>text</c>; Discord: <c>content</c>). The description, the
/// sign-up address and the file list are left out: free text that may hold names or keys.
/// </summary>
/// <param name="Status"><c>published</c> or <c>cancelled</c>.</param>
/// <param name="Start">Start in UTC (<c>yyyy-MM-ddTHH:mm:ssZ</c>), or <c>null</c> when
/// the operator's date and time are not machine-readable.</param>
public sealed partial record EventMessage(string Status, string Name, string? Start, string Url, string Text, string Content)
{
    private const int MaxDisplay = 64;

    public static EventMessage Published(EventContracts.ZoneEvent e, string lobby)
    {
        // The row's anchor; events.js scrolls to it.
        string url = $"{lobby}/events.html#event-{e.Id}";
        return Build("published", $"New event: {Plain(e.Name)} — {When(e)} — {url}", e, url);
    }

    public static EventMessage Cancelled(EventContracts.ZoneEvent e, string lobby) =>
        Build("cancelled", $"Event cancelled: {Plain(e.Name)} — {When(e)}", e, $"{lobby}/events.html");

    private static EventMessage Build(string status, string text, EventContracts.ZoneEvent e, string url) =>
        new(status, e.Name, StartUtc(e)?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), url, text, text);

    /// <summary>
    /// The start in UTC. Events hold display strings, not instants
    /// (<see cref="EventContracts.ZoneEvent"/>): <c>yyyy-MM-dd</c> plus <c>HH:mm</c> is
    /// read as UTC, with an optional <c>UTC</c>/<c>GMT</c>/<c>Z</c> or numeric offset.
    /// Anything else gives <c>null</c> instead of a guess.
    /// </summary>
    internal static DateTime? StartUtc(EventContracts.ZoneEvent e)
    {
        var m = TimePattern().Match(e.Time.Trim());
        if (!m.Success || Day(e) is not { } day
            || !TimeOnly.TryParseExact(m.Groups[1].Value, "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        var offset = TimeSpan.Zero;
        if (m.Groups[2].Success)
        {
            if (!TimeSpan.TryParseExact(m.Groups[3].Value + ":" + m.Groups[4].Value, @"hh\:mm", CultureInfo.InvariantCulture, out offset)
                || offset > TimeSpan.FromHours(14)) return null;
            if (m.Groups[2].Value == "-") offset = -offset;
        }
        long ticks = day.ToDateTime(time).Ticks - offset.Ticks;
        return ticks < 0 || ticks > DateTime.MaxValue.Ticks ? null : new DateTime(ticks, DateTimeKind.Utc);
    }

    /// <summary>Is the event certainly over or running? Removing such a row is tidying
    /// up, not a cancellation. An unreadable date is never "past".</summary>
    internal static bool HasStarted(EventContracts.ZoneEvent e, DateTime utcNow) =>
        StartUtc(e) is { } start ? start <= utcNow
        // No readable time: the day must be over in every time zone (UTC-12).
        : Day(e) is { } day && (utcNow - day.ToDateTime(TimeOnly.MinValue)).TotalHours >= 36;

    private static DateOnly? Day(EventContracts.ZoneEvent e) =>
        DateOnly.TryParseExact(e.Date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static string When(EventContracts.ZoneEvent e) =>
        StartUtc(e)?.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) ?? Plain($"{e.Date} {e.Time}".Trim());

    /// <summary>Free text for the readable line: one line, bounded, and unable to call a
    /// whole channel (<c>@everyone</c>, Slack's <c>&lt;!channel&gt;</c>).</summary>
    private static string Plain(string s)
    {
        var b = new StringBuilder();
        foreach (var rune in s.EnumerateRunes().Take(MaxDisplay))
            b.Append(rune.Value switch
            {
                '<' => "‹",
                '>' => "›",
                '@' => "@\u200b",
                _ when Rune.IsControl(rune) || rune.Value is 0x2028 or 0x2029 => " ",
                _ => rune.ToString(),
            });
        return b.ToString();
    }

    [GeneratedRegex(@"^([0-9]{1,2}:[0-9]{2})\s*(?:UTC|GMT|Z|([+-])([0-9]{2}):?([0-9]{2}))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();
}
