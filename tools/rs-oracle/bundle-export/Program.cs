using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RsOracle.Bundles;

public static class Program
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static string Root = "";
    public static string Output = "";
    public static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    public static byte[] Bytes(object value) => System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json) + "\n");
    public static void Write(string name, object value) => File.WriteAllBytes(Path.Combine(Output, name), Bytes(value));
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        if (args.Length < 2) throw new ArgumentException("usage: bundle-export REPO OUTPUT [--private]");
        Root = Path.GetFullPath(args[0]); Output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(Output);
        if (Directory.EnumerateFileSystemEntries(Output).Any()) throw new ArgumentException("output directory must be empty");
        if (!OperatingSystem.IsLinux() || System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
            throw new PlatformNotSupportedException("Bundle v1 export requires the matched linux-x64 oracle host");
        WireSources.Export();
        Examples.Export();
        Tables.Export(args.Contains("--private"));
        foreach (var file in Directory.GetFiles(Path.Combine(Root, "tools/rs-oracle/bundle-export"), "*", SearchOption.TopDirectoryOnly).Where(p => Path.GetExtension(p) is ".cs" or ".csproj" or ".props").Append(Path.Combine(Root, "Directory.Build.props")))
            WireSources.Inputs.Add(new(Path.GetRelativePath(Root, file).Replace('\\', '/'), Hash(File.ReadAllBytes(file))));
        File.Copy(Path.Combine(Root, "tools/rs-oracle/bundles/schema.v1.json"), Path.Combine(Output, "schema.v1.json"), true);
        var files = Directory.GetFiles(Output, "*", SearchOption.AllDirectories)
            .Where(p => Path.GetFileName(p) is not ("manifest.json" or "SHA256SUMS"))
            .Order(StringComparer.Ordinal).Select(p => new { path = Path.GetRelativePath(Output, p).Replace('\\', '/'), bytes = new FileInfo(p).Length, sha256 = Hash(File.ReadAllBytes(p)) }).ToArray();
        var oracle = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "tools/rs-oracle/manifest/manifest.json")))!;
        Write("manifest.json", new {
            schema = "rs-oracle-fixture-bundle/1", oracleSha = oracle["oracle_sha"]!.GetValue<string>(),
            endian = "little", endianVersion = 1, mathVersion = "ieee754-raw-bits/1",
            architecture = "linux-x64", runtime = "net10.0", buildFlags = new[] { "Debug", "checked=false", "invariant-culture" },
            seeds = Array.Empty<int>(), scenario = "stateless-wire-and-table-export/1",
            initialState = new { registries = Array.Empty<int>(), missionCookies = Array.Empty<int>(), nextIdCounters = Array.Empty<int>(), reason = "No live server boot. Independent stateless calls plus offline dispatcher fixtures with explicit seeded peer/ship/sector initial state in dispatcher-outcomes.json." },
            inputs = WireSources.Inputs.OrderBy(x => x.Path, StringComparer.Ordinal).ToArray(),
            redaction = "Public synthetic test identities only. No private rows/bytes, secrets, paths or captured player identities exported. Private tables are hashes and IDs only, opt-in outside the repository.",
            files
        });
        var all = files.Select(f => (f.path, f.sha256)).Append(("manifest.json", Hash(File.ReadAllBytes(Path.Combine(Output, "manifest.json"))))).OrderBy(f => f.Item1, StringComparer.Ordinal);
        File.WriteAllText(Path.Combine(Output, "SHA256SUMS"), string.Concat(all.Select(f => $"{f.Item2}  {f.Item1}\n")));
        Console.WriteLine($"bundle: {Capture.Vectors.Count} source vectors, {files.Length} payload files; SHA-256 receipts written");
        return 0;
    }
}
