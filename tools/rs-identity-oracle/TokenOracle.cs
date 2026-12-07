using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Allegiance.Core.Identity;

namespace RsIdentityOracle;

/// <summary>Disposable key generation and token issuance (run-time only —
/// nothing is committed; keys land in the ignored scratch tree).</summary>
internal static class Keygen
{
    public static int Run(string[] args)
    {
        // keygen <private-path> <public-path>
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(args[1], key.ExportPkcs8PrivateKeyPem());
        File.WriteAllText(args[2], key.ExportSubjectPublicKeyInfoPem());
        return 0;
    }
}

internal static class Issue
{
    /// <summary>issue &lt;private-pem&gt; &lt;issuer&gt; &lt;audience&gt; &lt;accountId&gt; &lt;callsign&gt;
    /// &lt;nowMs&gt; [squadsJson]</summary>
    public static int Run(string[] args)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(args[1]));
        IReadOnlyList<SquadClaim>? squads = null;
        if (args.Length > 7 && args[7] != "null")
        {
            squads = [.. JsonNode.Parse(args[7])!.AsArray().Select(node => new SquadClaim(
                node!["id"]!.GetValue<string>(), node!["name"]!.GetValue<string>(),
                node?["canLead"]?.GetValue<bool>() ?? false))];
        }
        var token = JoinTokens.Issue(key, args[2], args[3], args[4], args[5],
            Program.FromUnixMs(long.Parse(args[6])), squads);
        Console.WriteLine(token);
        return 0;
    }
}

/// <summary>The scripted token-verification differential (item 2 core): the
/// unchanged <see cref="JoinTokens.Verify"/> against the same token scripts the
/// Rust driver replays.</summary>
internal static class TokenOracle
{
    internal sealed record ClaimRow(string? Iss, string? Aud, string? Sub, string? Callsign,
        long Iat, long Exp, string? Jti, SquadRow[]? Squads);

    internal sealed record SquadRow(string? Id, string? Name, bool CanLead);

    internal sealed record Row(int Step, string Op, string Verdict, string? KeyError, ClaimRow? Claims);

    public static int Run(string scriptPath)
    {
        JsonNode root = Program.Parse(scriptPath);
        var rows = new List<Row>();
        int step = 0;
        foreach (JsonNode? node in root["steps"]!.AsArray())
        {
            JsonNode action = node!;
            string op = action["op"]!.GetValue<string>();
            switch (op)
            {
                case "verify":
                    rows.Add(Verify(row_step: step++, action, scriptPath));
                    break;
                default:
                    throw new InvalidDataException($"unknown op {op}");
            }
        }
        Console.WriteLine(Program.Print(rows));
        return 0;
    }

    private static Row Verify(int row_step, JsonNode action, string scriptPath)
    {
        string token = action["token"]!.GetValue<string>();
        string issuer = action["issuer"]!.GetValue<string>();
        string audience = action["audience"]!.GetValue<string>();
        long nowMs = action["nowMs"]!.GetValue<long>();
        string keyFile = Program.Resolve(scriptPath, action["publicKeyFile"]!.GetValue<string>());
        ECDsa key;
        try
        {
            key = ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(keyFile));
        }
        catch (Exception e) when (e is CryptographicException or FormatException or IOException or ArgumentException)
        {
            // The same refusal class BindIdentity catches (Server.Identity.cs:116).
            return new Row(row_step, "verify", "key-error", e.GetType().Name, null);
        }
        using (key)
        {
            var claims = JoinTokens.Verify(token, key, issuer, audience, Program.FromUnixMs(nowMs));
            return claims is null
                ? new Row(row_step, "verify", "rejected", null, null)
                : new Row(row_step, "verify", "accepted", null, new ClaimRow(
                    claims.Iss, claims.Aud, claims.Sub, claims.Callsign, claims.Iat, claims.Exp,
                    claims.Jti,
                    claims.Squads is null ? null
                        : [.. claims.Squads.Select(s => new SquadRow(s.Id, s.Name, s.CanLead))]));
        }
    }
}