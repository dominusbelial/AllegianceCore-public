using Allegiance.Server;

namespace Allegiance.SinglePlayer;

/// <summary>
/// P1116 (item 5) — the pure offline contract for a local (non-LAN) skirmish.
/// <para>
/// A local skirmish is one process: the embedded server listens on loopback, the
/// in-process bots connect to it over loopback, and nothing else is contacted.
/// The contract is read straight off the <see cref="ServerConfig"/> the host
/// builds (<see cref="SkirmishOptions.CreateConfig"/>) plus the client's own
/// connect target, so a regression that opens a public listener, discovery, a
/// lobby publisher, an update check or the WebSocket listener is visible in a
/// unit test instead of only on a device.
/// </para>
/// <para>
/// The rule is a single-player one, not a native rule: native's single-player
/// mode runs the simulation in the client process and never opens a socket at
/// all (<c>clintlib.cpp:3672-3715</c> is the disconnected else-branch this port
/// embeds), so there is no native listener to cite.
/// </para>
/// </summary>
public static class SkirmishOfflinePolicy
{
    /// <summary>Every binding that makes the host reachable beyond the loopback interface.</summary>
    public static string[] Audit(ServerConfig config)
    {
        var violations = new List<string>();
        if (config.BindAddress is not ("127.0.0.1" or "::1")) violations.Add($"bindAddress '{config.BindAddress}' is not loopback");
        if (config.Port != 0 && config.Port is < 1024) violations.Add($"port {config.Port} is a fixed privileged port");
        if (config.Discovery?.Enabled == true) violations.Add("LAN discovery responder is enabled");
        if (config.WebSocket?.Enabled == true) violations.Add("WebSocket listener is enabled");
        if (config.Lobby is not null) violations.Add("lobby heartbeat/enrollment is configured");
        if (config.Updates is not null) violations.Add("update check is configured");
        if (config.Transport?.Protocol is not (null or "tcp")) violations.Add($"transport protocol '{config.Transport?.Protocol}' is not loopback TCP");
        if (config.Transport?.UdpPort is not null) violations.Add("an extra UDP listener is configured");
        return [.. violations];
    }

    /// <summary>True when the config satisfies the offline contract.</summary>
    public static bool IsOffline(ServerConfig config) => Audit(config).Length == 0;
}
