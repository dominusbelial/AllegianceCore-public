namespace Allegiance.Server;

/// <summary>The server entry point grammar, shared with the RS-H17 oracle. No boot side effects.</summary>
public static class ServerConfigArguments
{
    public static bool TryParse(string[] args, out string configPath,
        out List<(string Key, string Value)> overrides, out string? error)
    {
        configPath = "server.json";
        error = null;
        overrides = [];

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a == "--config" || a == "--config=")
            {
                if (a == "--config") { if (i + 1 >= args.Length) { error = "--config needs a path"; return false; } i++; configPath = args[i]; }
            }
            else if (a.StartsWith("--config=", StringComparison.Ordinal))
            {
                configPath = a["--config=".Length..];
            }
            else if (a.StartsWith("--", StringComparison.Ordinal))
            {
                string key, val;
                int eq = a.IndexOf('=');
                if (eq > 0) { key = a[2..eq]; val = a[(eq + 1)..]; }
                else { key = a[2..]; if (i + 1 >= args.Length) { error = $"--{key} needs a value"; return false; } i++; val = args[i]; }
                overrides.Add((key, val));
            }
            else
            {
                error = $"unexpected positional argument '{a}'";
                return false;
            }
        }

        return true;
    }
}
