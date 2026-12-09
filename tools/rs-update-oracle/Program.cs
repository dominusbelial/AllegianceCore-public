// RS-H67 — the C# driver of the signed-update differential.
//
// Uses the unchanged production components: `UpdateManifestBuilder` (and
// `UpdateSignature`) build and sign the synthetic releases, `UpdateClient`
// (via a local `HttpListener` feed, exactly like the repo's loopback tests)
// stages them. Nothing is instrumented, so the run IS its own pristine control.
//
// One workspace directory holds, per case: the signed feed (`feed/`), the
// initial application tree (`app-initial/`), the verification key
// (`public.pem`, a per-run throwaway key) and the case script
// (`case.json`, consumed by the Rust driver: installed version + fault plan).
// Keys are generated per run; no key material is committed.
//
//   dotnet <dll> <workspace-dir>
//
// Output is line-oriented (`field|value`), one block per case and run, so the
// Rust driver's stdout can be compared byte for byte.
using Allegiance.Update;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace RsUpdateOracle;

/// <summary>One feed file: application-tree path, body, Unix mode, optional flat asset name.</summary>
internal sealed record FeedFile(string Path, string Body, string Mode = "644", string? Asset = null);

/// <summary>The scripted transport faults of one run.</summary>
internal sealed record Faults(
    bool Offline = false,
    string? Timeout = null,
    string[]? Missing = null,
    Dictionary<string, string>? Corrupt = null,
    (string Name, int Bytes)? ShortRead = null);

internal sealed record CaseDef(
    string Name,
    string Installed,
    string ManifestVersion,
    string? IndexVersion,
    FeedFile[] Files,
    Faults[] Runs,
    string? AssetPrefix = null,
    Dictionary<string, string>? TreeFiles = null,
    Dictionary<string, string>? Initial = null);

internal static class Program
{
    private const string Stamp = "2026-01-02T03:04:05+00:00";

    public static async Task<int> Main(string[] args)
    {
        string workspace = args.Length > 0 ? args[0] : ".scratch/rs-h67-workspace";
        Directory.CreateDirectory(workspace);

        var (privateA, publicA) = UpdateSignature.GenerateKeyPair();
        var (_, publicB) = UpdateSignature.GenerateKeyPair();
        File.WriteAllText(Path.Combine(workspace, "key-a-private.pem"), privateA);
        File.WriteAllText(Path.Combine(workspace, "key-a-public.pem"), publicA);
        File.WriteAllText(Path.Combine(workspace, "key-b-public.pem"), publicB);

        var output = new StringBuilder();
        var built = new List<string>();
        foreach (var definition in Cases())
        {
            string directory = Path.Combine(workspace, definition.Name);
            string verifier = definition.Name == "wrong-key" ? publicB : publicA;
            Prepare(definition, directory, privateA, verifier);
            built.Add(definition.Name);
        }
        File.WriteAllText(Path.Combine(workspace, "cases.json"),
            System.Text.Json.JsonSerializer.Serialize(built));
        foreach (var definition in Cases())
        {
            string directory = Path.Combine(workspace, definition.Name);
            string verifier = definition.Name == "wrong-key" ? publicB : publicA;
            for (int run = 0; run < definition.Runs.Length; run++)
                await RunAsync(definition, directory, run, verifier, output);
        }
        Console.Out.Write(output.ToString());
        return 0;
    }

    // ------------------------------------------------------------------ cases

    private static Dictionary<string, string> V1()
        => new()
        {
            ["bin/game.dll"] = "version-1-binary",
            ["keep.txt"] = "same bytes",
        };

    private static Faults Clean() => new();

    private static CaseDef[] Cases() =>
    [
        // A valid release: one file changed, one added (755), one unchanged.
        new CaseDef("valid", "1.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
            new FeedFile("keep.txt", "same bytes"),
            new FeedFile("launch.sh", "#!/bin/sh\nexit 0\n", "755"),
        ], [Clean()], Initial: V1()),

        // The index names a manifest for another release (the "wrong target").
        new CaseDef("wrong-target", "1.0.0", "3.0.0", "2.0.0",
        [
            new FeedFile("bin/game.dll", "version-3-binary"),
        ], [Clean()], Initial: V1()),

        // The feed is signed by key A, the client verifies with key B.
        new CaseDef("wrong-key", "1.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
        ], [Clean()], Initial: V1()),

        // One manifest byte changed after signing.
        new CaseDef("signature-tampered", "1.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
        ],
        [new Faults(Corrupt: new Dictionary<string, string>
        {
            ["manifest-2.0.0.json"] = "{tampered}" + new string(' ', 200),
        })], Initial: V1()),

        // The feed version is not newer than the installed one.
        new CaseDef("up-to-date", "2.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
        ], [Clean()], Initial: V1()),

        new CaseDef("older", "3.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
        ], [Clean()], Initial: V1()),

        // Same length, different bytes: only the SHA-256 catches it.
        new CaseDef("hash-mismatch", "1.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
        ],
        [new Faults(Corrupt: new Dictionary<string, string>
        {
            ["bin/game.dll"] = "version-X-binary",
        })], Initial: V1()),

        // A body shorter than the manifest says.
        new CaseDef("size-mismatch", "1.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
        ],
        [new Faults(Corrupt: new Dictionary<string, string>
        {
            ["bin/game.dll"] = "version-2",
        })], Initial: V1()),

        // The feed root is unreachable.
        new CaseDef("offline", "1.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
        ], [new Faults(Offline: true)], Initial: V1()),

        // The index transfer exceeds the client's deadline (1 s here).
        new CaseDef("timeout", "1.0.0", "2.0.0", null,
        [
            new FeedFile("bin/game.dll", "version-2-binary"),
        ], [new Faults(Timeout: UpdateFeed.IndexFile)], Initial: V1()),

        // A transfer cut short, then a clean retry in the same app tree.
        new CaseDef("interrupted-retry", "1.0.0", "2.0.0", null,
        [
            new FeedFile("a.dll", "alpha-bytes"),
            new FeedFile("b.dll", "beta-bytes"),
        ],
        [
            new Faults(ShortRead: ("b.dll", 3)),
            Clean(),
        ], Initial: V1()),

        // A manifest built by UpdateManifestBuilder.Build over a real tree, with
        // the GitHub-Release flat asset names: C# builds it, both clients read it.
        new CaseDef("cross-read", "1.0.0", "2.1.0", null,
        [], [Clean()], AssetPrefix: "pre-", TreeFiles: new Dictionary<string, string>
        {
            ["bin/game.dll"] = "cross-read-binary",
            ["nested/deep/config.json"] = "{\"delta\":true}",
            ["launch.sh"] = "#!/bin/sh\nexit 1\n",
            ["packs/hd.bmp"] = "never-in-the-manifest",
        }),
    ];

    // -------------------------------------------------------------- workspace

    private static void Prepare(CaseDef definition, string directory, string privateKey, string verifier)
    {
        string feedDirectory = Path.Combine(directory, "feed");
        string initialDirectory = Path.Combine(directory, "app-initial");
        foreach (var path in new[] { directory, feedDirectory, initialDirectory })
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            Directory.CreateDirectory(path);
        }

        UpdateManifest manifest;
        var feedFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (definition.TreeFiles is not null)
        {
            string tree = Path.Combine(directory, "tree");
            foreach (var (rel, body) in definition.TreeFiles)
            {
                string path = Path.Combine(tree, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, body);
                if (rel.EndsWith(".sh", StringComparison.Ordinal) && !OperatingSystem.IsWindows())
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                                               | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                                               | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            manifest = UpdateManifestBuilder.Build(tree, definition.ManifestVersion,
                DateTimeOffset.Parse(Stamp, System.Globalization.CultureInfo.InvariantCulture),
                definition.AssetPrefix);
            foreach (var entry in manifest.Files)
            {
                string source = Path.Combine(tree, entry.Path.Replace('/', Path.DirectorySeparatorChar));
                feedFiles[entry.AssetName ?? entry.Path] = File.ReadAllBytes(source);
            }
        }
        else
        {
            var files = new List<UpdateFileEntry>();
            foreach (var file in definition.Files)
            {
                byte[] body = Encoding.UTF8.GetBytes(file.Body);
                files.Add(new UpdateFileEntry(file.Path, body.LongLength, Sha(body), file.Mode,
                    definition.AssetPrefix is null ? null : definition.AssetPrefix + file.Path.Replace('/', '_')));
                feedFiles[definition.AssetPrefix is null ? file.Path : definition.AssetPrefix + file.Path.Replace('/', '_')] = body;
            }
            files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            manifest = new UpdateManifest
            {
                Version = definition.ManifestVersion,
                GeneratedAtUtc = DateTimeOffset.Parse(Stamp, System.Globalization.CultureInfo.InvariantCulture),
                Files = files,
            };
        }

        byte[] manifestBytes = UpdateManifestBuilder.Serialize(manifest);
        string manifestName = (definition.AssetPrefix ?? "") + "manifest-" + definition.ManifestVersion + ".json";
        string signature = UpdateSignature.Sign(manifestBytes, privateKey);
        var index = new UpdateFeedIndex(definition.IndexVersion ?? definition.ManifestVersion, manifestName, signature);

        File.WriteAllBytes(Path.Combine(feedDirectory, manifestName), manifestBytes);
        File.WriteAllBytes(Path.Combine(feedDirectory, UpdateFeed.IndexFile), UpdateManifestBuilder.SerializeIndex(index));
        foreach (var (name, body) in feedFiles)
        {
            string path = Path.Combine(feedDirectory, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, body);
        }
        File.WriteAllBytes(Path.Combine(directory, "manifest-bytes.bin"), manifestBytes);

        foreach (var (rel, body) in definition.Initial ?? new Dictionary<string, string>())
        {
            string path = Path.Combine(initialDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, body);
        }
        File.WriteAllText(Path.Combine(directory, "public.pem"), verifier);
        File.WriteAllText(Path.Combine(directory, "case.json"), CaseScript(definition));
    }

    /// <summary>The Rust driver's script: installed version and the per-run faults.</summary>
    private static string CaseScript(CaseDef definition)
    {
        var script = new
        {
            installed = definition.Installed,
            assetPrefix = definition.AssetPrefix,
            runs = definition.Runs.Select(faults => new
            {
                offline = faults.Offline,
                timeout = faults.Timeout,
                missing = faults.Missing ?? [],
                corrupt = (faults.Corrupt ?? new Dictionary<string, string>())
                    .ToDictionary(kv => kv.Key, kv => Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value))),
                shortRead = faults.ShortRead is { } shortRead ? new object[] { shortRead.Name, shortRead.Bytes } : null,
            }).ToArray(),
        };
        return System.Text.Json.JsonSerializer.Serialize(script);
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // ------------------------------------------------------------------- runs

    private static async Task RunAsync(CaseDef definition, string directory, int run, string verifier, StringBuilder output)
    {
        string appRoot = Path.Combine(directory, "app-cs");
        if (Directory.Exists(appRoot)) Directory.Delete(appRoot, recursive: true);
        CopyTree(Path.Combine(directory, "app-initial"), appRoot);

        Faults faults = definition.Runs[run];
        using var server = new FeedServer(Path.Combine(directory, "feed"), faults);
        if (!faults.Offline) server.Start();

        var log = new StringWriter();
        UpdateCheckResult result;
        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) })
        {
            result = await UpdateClient.CheckAndStageAsync(new UpdateClientOptions
            {
                FeedBaseUrl = server.BaseUrl,
                PublicKeyPem = verifier,
                AppRoot = appRoot,
                InstalledVersion = definition.Installed,
            }, http, log);
        }

        output.Append("== case ").Append(definition.Name).Append(" run ").Append(run + 1).Append('\n');
        output.Append("status|").Append(result.Status).Append('\n');
        output.Append("version|").Append(result.Status == UpdateCheckStatus.Failed ? "" : result.VersionOrSource).Append('\n');
        output.Append("changed|").Append(result.ChangedFiles).Append('\n');
        output.Append("bytes|").Append(result.BytesDownloaded).Append('\n');
        output.Append("error|").Append(Canonical(result.Error)).Append('\n');
        foreach (var line in log.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
            output.Append("log|").Append(line.Replace(result.Error ?? "\u0000", Canonical(result.Error))).Append('\n');

        string pendingPath = UpdateState.PendingPath(appRoot);
        output.Append("pending|").Append(File.Exists(pendingPath) ? File.ReadAllText(pendingPath) : "-").Append('\n');
        string stagedManifest = Path.Combine(UpdateState.StateDirectory(appRoot), "staged-manifest.json");
        output.Append("staged-manifest|").Append(File.Exists(stagedManifest) ? Sha(File.ReadAllBytes(stagedManifest)) : "-").Append('\n');
        byte[] servedManifest = File.ReadAllBytes(Path.Combine(directory, "manifest-bytes.bin"));
        byte[]? reserialized = UpdateManifestBuilder.Deserialize(servedManifest) is { } parsed
            ? UpdateManifestBuilder.Serialize(parsed) : null;
        output.Append("reserialize|").Append(reserialized is null ? "-" : Sha(reserialized)).Append('\n');

        foreach (var entry in Tree(appRoot))
            output.Append("file|").Append(entry).Append('\n');
    }

    /// <summary>Transport error text is normalized to the reason vocabulary the
    /// Rust driver uses (a socket message has no parity meaning; the reason does).</summary>
    private static string Canonical(string? error)
    {
        if (error is null) return "";
        if (error.Contains("HttpClient.Timeout", StringComparison.Ordinal)) return "feed check timed out";
        if (error.Contains("Connection refused", StringComparison.Ordinal)) return "feed offline";
        return error;
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        if (!Directory.Exists(source)) return;
        foreach (var path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(source, path);
            string target = Path.Combine(destination, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, overwrite: true);
        }
    }

    /// <summary>Every file under the app root, `<rel>|<sha256>|<mode>|<size>`, sorted by path.</summary>
    private static IEnumerable<string> Tree(string appRoot)
    {
        if (!Directory.Exists(appRoot)) yield break;
        var rows = new List<(string Rel, string Row)>();
        foreach (var path in Directory.EnumerateFiles(appRoot, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(appRoot, path).Replace('\\', '/');
            byte[] bytes = File.ReadAllBytes(path);
            string mode = OperatingSystem.IsWindows()
                ? "0644"
                : Convert.ToString((int)(File.GetUnixFileMode(path) & (UnixFileMode)0x1FF), 8).PadLeft(4, '0');
            rows.Add((rel, $"{rel}|{Sha(bytes)}|{mode}|{bytes.Length}"));
        }
        rows.Sort((a, b) => string.CompareOrdinal(a.Rel, b.Rel));
        foreach (var row in rows) yield return row.Row;
    }

    // ----------------------------------------------------------------- server

    private sealed class FeedServer : IDisposable
    {
        private readonly string _root;
        private readonly Faults _faults;
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();

        public FeedServer(string root, Faults faults)
        {
            _root = root;
            _faults = faults;
            BaseUrl = $"http://127.0.0.1:{FreePort()}/feed";
        }

        public string BaseUrl { get; }

        public void Start()
        {
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _ = Task.Run(() => ServeAsync(_cts.Token));
        }

        private async Task ServeAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception) { return; }
                try
                {
                    string name = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath)["/feed/".Length..];
                    if (name.Length == 0) name = UpdateFeed.IndexFile;
                    if (_faults.Timeout == name) await Task.Delay(TimeSpan.FromSeconds(3), ct);
                    if (_faults.Missing?.Contains(name) == true)
                    {
                        context.Response.StatusCode = 404;
                        context.Response.Close();
                        continue;
                    }
                    byte[] payload;
                    if (_faults.Corrupt?.TryGetValue(name, out var evil) == true)
                        payload = Encoding.UTF8.GetBytes(evil);
                    else
                    {
                        string path = Path.Combine(_root, name.Replace('/', Path.DirectorySeparatorChar));
                        if (!File.Exists(path))
                        {
                            context.Response.StatusCode = 404;
                            context.Response.Close();
                            continue;
                        }
                        payload = File.ReadAllBytes(path);
                    }
                    if (_faults.ShortRead is { } shortRead && shortRead.Name == name)
                        payload = payload[..Math.Min(shortRead.Bytes, payload.Length)];
                    context.Response.StatusCode = 200;
                    context.Response.ContentType = "application/octet-stream";
                    context.Response.ContentLength64 = payload.Length;
                    await context.Response.OutputStream.WriteAsync(payload, ct);
                    context.Response.Close();
                }
                catch (Exception) { try { context.Response.Close(); } catch { } }
            }
        }

        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
            finally { probe.Stop(); }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch (ObjectDisposedException) { }
            _cts.Dispose();
        }
    }
}
