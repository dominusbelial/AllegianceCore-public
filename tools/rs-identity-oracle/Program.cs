using System.Text.Json;
using System.Text.Json.Nodes;

namespace RsIdentityOracle;

/// <summary>
/// Independent C# oracle for RS-H33. Every mode drives the unchanged production
/// source (JoinTokens, Server.BindIdentity / ValidateIdentityConfiguration,
/// the internal LobbyHeartbeat enrollment half, RegisteredCallsignCache and —
/// for item 4 — the client's LobbyIdentityClient) from an authored action
/// script and prints one canonical JSON dump; the Rust driver produces the
/// same dump from `service::identity` and the checker compares the two byte
/// for byte. No production source is modified; internal seams are reached by
/// reflection exactly like the RS-H32 directory oracle.
/// </summary>
internal static class Program
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal const System.Reflection.BindingFlags NonPublicInstance =
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
        System.Reflection.BindingFlags.Instance;

    internal static T Get<T>(object target, string name) =>
        (T)target.GetType().GetField(name, NonPublicInstance)!.GetValue(target)!;

    internal static void Set(object target, string name, object? value) =>
        target.GetType().GetField(name, NonPublicInstance)!.SetValue(target, value);

    internal static JsonNode Parse(string path) => JsonNode.Parse(File.ReadAllText(path))!;

    internal static string Print<T>(T value) =>
        JsonSerializer.Serialize(Canonical(JsonSerializer.SerializeToElement(value, JsonOptions)), JsonOptions);

    /// <summary>Sorted-key projection so object member order never depends on
    /// the declaration order of a dump record.</summary>
    internal static object? Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => new SortedDictionary<string, object?>(
            e.EnumerateObject().ToDictionary(p => p.Name, p => Canonical(p.Value)), StringComparer.Ordinal),
        JsonValueKind.Array => e.EnumerateArray().Select(Canonical).ToArray(),
        _ => JsonSerializer.Deserialize<object>(e.GetRawText()),
    };

    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: keygen|issue|verify|bind|enroll|callsign|client|bench ...");
            return 2;
        }
        try
        {
            return args[0] switch
            {
                "keygen" => Keygen.Run(args),
                "issue" => Issue.Run(args),
                "verify" => TokenOracle.Run(args[1]),
                "bind" => BindOracle.Run(args[1]),
                "enroll" => EnrollOracle.Run(args[1]),
                "callsign" => CallsignOracle.Run(args[1]),
                "client" => ClientProbe.Run(args),
                "live-enroll" => LiveEnroll.Run(args),
                "bench" => Bench.Run(args),
                _ => Fail($"unknown mode {args[0]}"),
            };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"oracle error: {e}");
            return 1;
        }
    }

    internal static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    /// <summary>The directory of the script being replayed — scripts reference
    /// key/enrollment files relative to it so both drivers see one tree.</summary>
    internal static string DirOf(string scriptPath) =>
        Path.GetFullPath(Path.GetDirectoryName(Path.GetFullPath(scriptPath))!);

    internal static string Resolve(string scriptPath, string relative) =>
        Path.GetFullPath(Path.Combine(DirOf(scriptPath), relative));

    /// <summary>One HTTP request the scripted handler recorded.</summary>
    internal sealed record Sent(string Method, string Path, string ContentType, string BodyHex);

    internal static DateTimeOffset FromUnixMs(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms);

    internal static long ToUnixMs(DateTimeOffset value) => value.ToUnixTimeMilliseconds();
}