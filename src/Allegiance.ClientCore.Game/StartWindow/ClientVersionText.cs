using Allegiance.Update;

namespace Allegiance.ClientCore.MonoGame.StartWindow;

/// <summary>LA1 — what the launcher says about the version of this client.</summary>
public static class ClientVersionText
{
    /// <param name="installed">The version a server is told at logon; "0.0.0" when this is no installed release.</param>
    /// <param name="commit">Of the build; anything but a hash is left out.</param>
    /// <param name="staged">What the updater has already fetched and will install at the next start, or null.</param>
    public static string Of(string? installed, string? commit, string? staged)
    {
        // An update is no news to a build that was never a release: every release is newer than "0.0.0".
        if (!UpdateVersionGate.IsNewer(installed, "0.0.0"))
            return commit is { Length: >= 7 } && commit.All(char.IsAsciiHexDigit) ? "Development build " + commit[..7].ToLowerInvariant() : "Development build";
        return "Version " + Plain(installed!) + (UpdateVersionGate.IsNewer(staged, installed) ? $" ({Plain(staged!)} available)" : "");
    }

    private static string Plain(string version) => version.Trim().TrimStart('v', 'V');
}
