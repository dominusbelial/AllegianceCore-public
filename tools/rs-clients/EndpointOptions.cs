using System.Globalization;
using Allegiance.Core.Transport;

namespace RsClients;

// Proof-harness configuration only; never an environment or production setting.
internal sealed record EndpointOptions(Uri Endpoint, string Name, short Side, bool LogonOnly,
    TimeSpan Timeout, string Password, string? TicketFile, string? Origin, string? Output, string? ClientVersion)
{
    internal static bool Requested(string[] args) => args.Contains("--server-endpoint") || args.Contains("--endpoint-help");

    internal const string Help = "--server-endpoint tcp://HOST:PORT|ws://localhost:PORT/game|wss://HOST/game|udp://HOST:PORT " +
        "[--name NAME] [--side N] [--logon-only] [--timeout-seconds N] [--password VALUE] " +
        "[--ticket-file FILE] [--client-version VERSION] [--origin URL] [--out FILE]. Omit --server-endpoint for the original C# path. " +
        "UDP uses UdpTransport directly; TCP fallback is forbidden. --endpoint-help never connects.";

    internal static EndpointOptions Parse(string[] args, params string[] extraValues)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var known = new HashSet<string>(["--server-endpoint", "--name", "--side", "--timeout-seconds", "--password",
            "--ticket-file", "--client-version", "--origin", "--out", .. extraValues], StringComparer.Ordinal);
        bool logonOnly = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--logon-only")
            {
                if (logonOnly) throw new ArgumentException("Duplicate --logon-only");
                logonOnly = true;
                continue;
            }
            if (!known.Contains(args[i]) || i + 1 == args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Unknown or incomplete endpoint option: " + args[i]);
            string flag = args[i++];
            if (!values.TryAdd(flag, args[i])) throw new ArgumentException("Duplicate endpoint option: " + flag);
        }
        if (!values.TryGetValue("--server-endpoint", out string? text)) throw new ArgumentException("Missing --server-endpoint");
        var uri = ParseEndpoint(text);
        string name = values.GetValueOrDefault("--name", "JoinPilot");
        if (name.Length is < 1 or > 24 || name.Any(char.IsControl)) throw new ArgumentException("--name needs 1..24 printable characters");
        short side = short.Parse(values.GetValueOrDefault("--side", "0"), CultureInfo.InvariantCulture);
        if (side is < -1 or > 5) throw new ArgumentException("--side must be -1..5");
        double seconds = double.Parse(values.GetValueOrDefault("--timeout-seconds", "15"), CultureInfo.InvariantCulture);
        if (!double.IsFinite(seconds) || seconds is < .1 or > 120) throw new ArgumentException("--timeout-seconds must be 0.1..120");
        return new(uri, name, side, logonOnly, TimeSpan.FromSeconds(seconds), values.GetValueOrDefault("--password", ""),
            values.GetValueOrDefault("--ticket-file"), values.GetValueOrDefault("--origin"), values.GetValueOrDefault("--out"),
            values.GetValueOrDefault("--client-version"));
    }

    internal static Uri ParseEndpoint(string text)
    {
        if (text.Length > 2048 || text != text.Trim() || text.Any(char.IsControl) || text.Contains('\\') || text.Contains('@') || text.Contains('#')
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Host.Length == 0 || uri.UserInfo.Length != 0
            || uri.Port is < 1 or > 65535 || uri.Scheme is not ("tcp" or "udp" or "ws" or "wss"))
            throw new ArgumentException("Expected a TCP/UDP/WS endpoint URI with a valid host and port");
        if (uri.Scheme is "ws" or "wss") _ = WebSocketEndpoint.FromConfiguration(text);
        else if (uri.AbsolutePath is not ("" or "/") || uri.Query.Length != 0)
            throw new ArgumentException("TCP/UDP endpoints cannot contain paths or queries");
        return uri;
    }

    internal static string? Value(string[] args, string flag)
    {
        int i = Array.IndexOf(args, flag);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
