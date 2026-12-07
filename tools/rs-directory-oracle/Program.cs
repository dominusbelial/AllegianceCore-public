using System.Text.Json;
using System.Text.Json.Nodes;

namespace RsDirectoryOracle;

/// <summary>
/// Independent C# oracle for RS-H32. Every mode drives the unchanged production
/// source (DiscoveryResponder, LobbyHeartbeat, DiscoveryLatch, the client
/// DiscoveryEngine) from an authored action script and prints one canonical
/// JSON dump; the Rust driver produces the same dump from `service::directory`
/// and the checker compares the two byte for byte.
/// </summary>
internal static class Program
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal const System.Reflection.BindingFlags Private =
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;

    internal static T Get<T>(object target, string name) =>
        (T)target.GetType().GetField(name, Private)!.GetValue(target)!;

    internal static void Set(object target, string name, object? value) =>
        target.GetType().GetField(name, Private)!.SetValue(target, value);

    internal static JsonNode Parse(string path) => JsonNode.Parse(File.ReadAllText(path))!;

    internal static string Print<T>(T value) =>
        JsonSerializer.Serialize(Canonical(JsonSerializer.SerializeToElement(value, JsonOptions)), JsonOptions);

    /// <summary>Sorted-key projection so object member order never depends on the
    /// declaration order of a dump record.</summary>
    internal static object? Canonical(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => new SortedDictionary<string, object?>(
            e.EnumerateObject().ToDictionary(p => p.Name, p => Canonical(p.Value)), StringComparer.Ordinal),
        JsonValueKind.Array => e.EnumerateArray().Select(Canonical).ToArray(),
        _ => JsonSerializer.Deserialize<object>(e.GetRawText()),
    };

    public static int Main(string[] args)
    {
        if (args.Length == 0) { Console.Error.WriteLine("usage: discovery|client|latch|probe ..."); return 2; }
        switch (args[0])
        {
            case "discovery": return DiscoveryOracle.Run(args[1]);
            case "client": return ClientOracle.Run(args[1]);
            case "latch": return LatchOracle.Run(args[1]);
            case "probe": return Probe.Run(args);
            case "live": return Probe.Run(args);
            case "bench": return Benchmark.Run(args);
            default: Console.Error.WriteLine($"unknown mode {args[0]}"); return 2;
        }
    }
}
