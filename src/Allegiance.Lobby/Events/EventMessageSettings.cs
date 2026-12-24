namespace Allegiance.Lobby.Events;

/// <summary>
/// MA-054 — the optional chat message about events, bound from
/// <c>Lobby:EventMessage</c>. A port addition: native only had the club's event
/// feed (<c>WinTrek/zoneeventsscreen.cpp:42-73</c>).
/// </summary>
public sealed class EventMessageSettings
{
    /// <summary>
    /// Where the message is posted. Empty (the default) = off. <b>A secret</b>: a
    /// chat webhook address contains its key, so this value must never reach a
    /// log, an error text, a metric or an endpoint.
    /// </summary>
    public string Url { get; set; } = "";

    /// <summary>Permit a receiver on a loopback, private or link-local address.
    /// Also the condition for plain <c>http</c>, which is only ever accepted for
    /// loopback.</summary>
    public bool AllowPrivateAddresses { get; set; }

    /// <summary>The checked address, or <c>null</c> with the reason it is unusable.
    /// The reason is written to the log and therefore never quotes the value.</summary>
    internal Uri? Target(out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(Url)) return null;
        if (!Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            problem = "it is not a complete web address";
        else if (uri.UserInfo.Length != 0)
            problem = "it must not contain a user name or password";
        else if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback && AllowPrivateAddresses))
            problem = "it must start with https";
        return problem is null ? uri : null;
    }
}

/// <summary>MA-054 — time limit per try and the pauses between tries (one more try
/// than there are pauses). Not configuration: a service only so tests need not wait.</summary>
public sealed record EventMessageTiming(TimeSpan PerTry, IReadOnlyList<TimeSpan> Pauses)
{
    public static EventMessageTiming Default { get; } =
        new(TimeSpan.FromSeconds(5), [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)]);
}
