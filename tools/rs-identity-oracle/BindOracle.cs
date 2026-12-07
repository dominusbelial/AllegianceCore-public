using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Identity;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;

namespace RsIdentityOracle;

/// <summary>
/// Scripted replay of the unchanged <c>Server.BindIdentity</c>,
/// <c>ValidateIdentityConfiguration</c> and <c>IdentityWelcome</c>
/// (Server.Identity.cs) on an uninitialized Server instance whose config and
/// per-peer stores are set by reflection — the private method is the
/// production one; nothing is reimplemented. The key file is re-read per bind
/// exactly like production, so the scripts can rotate it between steps.
/// </summary>
internal static class BindOracle
{
    internal sealed record SquadRow(string? Id, string? Name, bool CanLead);

    internal sealed record ClaimRow(string? Iss, string? Aud, string? Sub, string? Callsign,
        long Iat, long Exp, string? Jti, SquadRow[]? Squads);

    public static int Run(string scriptPath)
    {
        JsonNode root = Program.Parse(scriptPath);
        JsonNode configNode = root["config"]!;
        var server = NewServer(configNode, scriptPath);
        var rows = new List<object>();
        int step = 0;
        foreach (JsonNode? node in root["steps"]!.AsArray())
        {
            JsonNode action = node!;
            string op = action["op"]!.GetValue<string>();
            object row = op switch
            {
                "writeFile" => WriteFile(step, action, scriptPath),
                "removeFile" => RemoveFile(step, action, scriptPath),
                "bind" => Bind(step, action, scriptPath, server),
                "validate" => Validate(step, server),
                "welcome" => Welcome(step, action),
                "snapshot" => Snapshot(step, server),
                "sleepMs" => Sleep(step, action),
                _ => throw new InvalidDataException($"unknown op {op}"),
            };
            rows.Add(row);
            step++;
        }
        Console.WriteLine(Program.Print(rows));
        return 0;
    }

    private static object NewServer(JsonNode configNode, string scriptPath)
    {
        var server = System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(Allegiance.Server.Server));
        var config = new Allegiance.Server.ServerConfig();
        if (configNode["identity"] is { } identity)
        {
            config.Identity = new Allegiance.Server.ServerIdentityConfig
            {
                Issuer = identity["issuer"]?.GetValue<string>() ?? "",
                // Script paths are relative to the script directory; the
                // production method reads the file as configured.
                PublicKeyFile = Program.Resolve(scriptPath, identity["publicKeyFile"]?.GetValue<string>() ?? ""),
                Audience = identity["audience"]?.GetValue<string>() ?? "",
                AllowAnonymous = identity["allowAnonymous"]?.GetValue<bool>() ?? true,
            };
        }
        string enrollmentFile = configNode["enrollmentFile"]?.GetValue<string>() ?? "";
        if (enrollmentFile.Length > 0)
        {
            config.Lobby = new Allegiance.Server.LobbyConfig
            {
                EnrollmentFile = Program.Resolve(scriptPath, enrollmentFile),
            };
        }
        Program.Set(server, "_config", config);
        // GetUninitializedObject skips field initialisers, so the two stores
        // BindIdentity reads are constructed here exactly as the field
        // initialisers do (Server.Identity.cs:43-44).
        Program.Set(server, "_peerIdentities",
            new Dictionary<ConnectionId, JoinIdentity>());
        Program.Set(server, "_consumedIdentityTokens",
            new Dictionary<string, long>(StringComparer.Ordinal));
        return server;
    }

    private static object WriteFile(int step, JsonNode action, string scriptPath)
    {
        string path = Program.Resolve(scriptPath, action["path"]!.GetValue<string>());
        File.WriteAllText(path, action["content"]!.GetValue<string>());
        return new { step, op = "writeFile", path = Path.GetFileName(path), outcome = "written" };
    }

    private static object RemoveFile(int step, JsonNode action, string scriptPath)
    {
        string path = Program.Resolve(scriptPath, action["path"]!.GetValue<string>());
        bool existed = File.Exists(path);
        if (existed) File.Delete(path);
        return new { step, op = "removeFile", path = Path.GetFileName(path), outcome = existed ? "removed" : "missing" };
    }

    private static object Bind(int step, JsonNode action, string scriptPath, object server)
    {
        byte[]? ticket = action["ticket"] is { } value && value.GetValue<string>() != "null"
            ? Convert.FromHexString(value.GetValue<string>())
            : null;
        // NOTE: production BindIdentity reads DateTimeOffset.UtcNow directly —
        // the clock is not injectable there. The script generator places every
        // bind far from any expiry boundary (>= 30 s) so the real clock and
        // the script's nowMs agree; the Rust port takes nowMs as input.
        uint peer = action["peer"]!.GetValue<uint>();
        var request = new LogonRequest { ZoneTicket = ticket };
        var method = typeof(Allegiance.Server.Server)
            .GetMethod("BindIdentity", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var arguments = new object?[] { new ConnectionId(peer), request, null };
        bool accepted = (bool)method.Invoke(server, arguments)!;
        string failure = arguments[2] as string ?? "";
        var config = Program.Get<Allegiance.Server.ServerConfig>(server, "_config");

        string verdict;
        string? reason = null;
        if (!accepted)
        {
            (verdict, reason) = RefusalClass(failure, ticket, config, scriptPath);
        }
        else if (failure == "this server requires lobby sign-in")
        {
            // BindIdentity accepted the guest (AllowAnonymous / P1068).
            verdict = "anonymous-accepted";
        }
        else
        {
            verdict = config.Identity is null ? "standalone" : "verified";
        }

        ClaimRow? claims = null;
        if (accepted && config.Identity is not null)
        {
            var identities = Program.Get<Dictionary<ConnectionId, JoinIdentity>>(server, "_peerIdentities");
            if (identities.TryGetValue(new ConnectionId(peer), out var identity))
            {
                claims = ToRow(identity);
            }
        }
        return new
        {
            step,
            op = "bind",
            peer,
            verdict,
            failure,
            reason,
            characterName = request.CharacterName,
            claims,
            replay = ReplayState(server),
        };
    }

    /// <summary>Name the refusal class from the same observables the Rust port
    /// reports natively; the accept/refuse verdict itself always came from the
    /// production method.</summary>
    private static (string Verdict, string? Reason) RefusalClass(
        string failure, byte[]? ticket, Allegiance.Server.ServerConfig config, string scriptPath)
    {
        if (failure == "lobby join token already used")
        {
            return ("denied", "replay");
        }
        if (failure == "this server requires lobby sign-in")
        {
            return ("anonymous-denied", null);
        }
        if (ticket is { Length: > JoinTokens.MaxTokenLength })
        {
            return ("denied", "too-long");
        }
        // Audience resolution fallback (Server.Identity.cs:100-103).
        string audience = config.Identity?.Audience ?? "";
        if (audience.Length == 0 && config.Lobby?.EnrollmentFile is { Length: > 0 } path && File.Exists(path))
        {
            try
            {
                audience = JsonSerializer.Deserialize(File.ReadAllText(path),
                    IdentityJsonContext.Default.ServerEnrollment)?.ServerId ?? "";
            }
            catch (Exception e) when (e is IOException or JsonException or ArgumentException)
            {
                return ("denied", "key-or-file");
            }
        }
        if (audience.Length == 0)
        {
            return ("denied", "audience");
        }
        // The per-bind key load (Server.Identity.cs:104,116).
        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(config.Identity?.PublicKeyFile ?? ""));
        }
        catch (Exception e) when (e is IOException or CryptographicException or ArgumentException)
        {
            return ("denied", "key-or-file");
        }
        return ("denied", "token-invalid");
    }

    private static object[] ReplayState(object server)
    {
        var consumed = Program.Get<Dictionary<string, long>>(server, "_consumedIdentityTokens");
        return [.. consumed.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new object[] { p.Key, p.Value })];
    }

    private static ClaimRow ToRow(JoinIdentity identity) => new(
        identity.Iss, identity.Aud, identity.Sub, identity.Callsign, identity.Iat, identity.Exp,
        identity.Jti,
        identity.Squads is null ? null : [.. identity.Squads.Select(s => new SquadRow(s.Id, s.Name, s.CanLead))]);

    private static object Validate(int step, object server)
    {
        var method = typeof(Allegiance.Server.Server)
            .GetMethod("ValidateIdentityConfiguration", BindingFlags.NonPublic | BindingFlags.Instance)!;
        try
        {
            method.Invoke(server, []);
            return new { step, op = "validate", outcome = "ok", errorClass = (string?)null, errorMessage = (string?)null };
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            var inner = e.InnerException;
            // InvalidDataException messages are fixed C# text (identical on
            // both sides); library messages are .NET-specific ($detail).
            string message = inner is InvalidDataException ? inner.Message : "$detail";
            return new { step, op = "validate", outcome = "error", errorClass = inner.GetType().Name, errorMessage = message };
        }
    }

    private static object Welcome(int step, JsonNode action)
    {
        string? name = action["name"] is { } value && value.GetValue<string>() != "null"
            ? value.GetValue<string>()
            : null;
        var method = typeof(Allegiance.Server.Server)
            .GetMethod("IdentityWelcome", BindingFlags.NonPublic | BindingFlags.Static)!;
        string result = (string)method.Invoke(null, [new ConnectionId(0), name])!;
        return new { step, op = "welcome", name, result };
    }

    /// <summary>Advance the real clock on both sides (the production
    /// BindIdentity clock is not injectable).</summary>
    private static object Sleep(int step, JsonNode action)
    {
        Thread.Sleep(action["ms"]!.GetValue<int>());
        return new { step, op = "sleepMs", ms = action["ms"]!.GetValue<int>() };
    }

    private static object Snapshot(int step, object server)
    {
        var identities = Program.Get<Dictionary<ConnectionId, JoinIdentity>>(server, "_peerIdentities");
        var peers = identities
            .OrderBy(p => p.Key.Value)
            .ToDictionary(p => p.Key.Value.ToString(), p => ToRow(p.Value), StringComparer.Ordinal);
        return new { step, op = "snapshot", replay = ReplayState(server), peers };
    }
}