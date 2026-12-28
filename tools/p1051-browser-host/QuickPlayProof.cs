using Allegiance.Server;

/// <summary>P1132 uses the actual VPS preset. Only local addresses, artwork,
/// disposable identity and log location change. Two ordinary seed peers start
/// the match through PLAYER_READY; no world mutation or admission bypass.</summary>
internal static class QuickPlayProof
{
    internal static ServerConfig Configure(BattleOptions options, ServerConfig local)
    {
        if (options.QuickPlayConfig is not { } path) return local;
        var preset = ServerConfigLoader.Load(path, []);
        preset.ArtPath = local.ArtPath;
        preset.Port = local.Port;
        preset.BindAddress = local.BindAddress;
        preset.WebSocket = local.WebSocket;
        preset.MinimumClientVersion = local.MinimumClientVersion;
        preset.Discovery = local.Discovery;
        preset.Identity = local.Identity;
        preset.Lobby = local.Lobby;
        preset.PlayLog.Path = Path.Combine(Path.GetFullPath(options.Scratch), "plays.jsonl");
        if (options.QuickPlayBalance is { } balance) preset.QuickPlayBalance = balance;
        return preset;
    }
}
