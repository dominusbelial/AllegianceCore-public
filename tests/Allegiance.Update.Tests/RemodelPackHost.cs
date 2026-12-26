using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Allegiance.Update.Remodel;

namespace Allegiance.Update.Tests;

/// <summary>RP1 — a small web server on this machine that can misbehave on purpose. No test reaches the internet.</summary>
internal sealed class RemodelPackHost : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    public ConcurrentDictionary<string, byte[]> Files { get; } = new();
    /// <summary>Every request: the first line and all headers.</summary>
    public ConcurrentQueue<string> Requests { get; } = new();
    public bool Ranges = true;
    /// <summary>Breaks the line after so many bytes of a body, that many times.</summary>
    public int BreakAfter = int.MaxValue, Breaks;
    /// <summary>Waits this long after each 16 KB.</summary>
    public int SlowMilliseconds;
    public Func<string, string?> Redirect = _ => null;
    public Func<string, int> Fail = _ => 0;
    public string Address { get; }

    public RemodelPackHost()
    {
        _listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
        _ = Task.Run(async () =>
        {
            try { while (true) { var client = await _listener.AcceptTcpClientAsync(_stop.Token); _ = Task.Run(() => Answer(client)); } }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
        });
    }

    public int Count(string name) => Requests.Count(r => r.StartsWith($"GET /{name} "));

    public void Publish(string folder)
    {
        foreach (string file in Directory.EnumerateFiles(folder)) Files[Path.GetFileName(file)] = File.ReadAllBytes(file);
    }

    private async Task Answer(TcpClient client)
    {
        using (client)
            try
            {
                var stream = client.GetStream();
                var text = new StringBuilder();
                byte[] one = new byte[1];
                while (!text.ToString().EndsWith("\r\n\r\n")) { if (await stream.ReadAsync(one, _stop.Token) == 0) return; text.Append((char)one[0]); }
                string request = text.ToString(), name = request.Split(' ')[1].TrimStart('/');
                Requests.Enqueue(request);
                async Task Head(string status, long length, string extra = "") => await stream.WriteAsync(
                    Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: {length}\r\n{extra}Connection: close\r\n\r\n"), _stop.Token);
                if (Redirect(name) is { } to) { await Head("302 Found", 0, $"Location: {to}\r\n"); return; }
                if (Fail(name) is > 0 and var error) { await Head($"{error} No", 0); return; }
                if (!Files.TryGetValue(name, out byte[]? body)) { await Head("404 Not Found", 0); return; }
                int from = 0;
                string? range = request.Split("\r\n").FirstOrDefault(l => l.StartsWith("Range: bytes="));
                if (range is not null && Ranges)
                {
                    from = int.Parse(range["Range: bytes=".Length..].TrimEnd('-'));
                    if (from >= body.Length) { await Head("416 Range Not Satisfiable", 0); return; }
                    await Head("206 Partial Content", body.Length - from, $"Content-Range: bytes {from}-{body.Length - 1}/{body.Length}\r\n");
                }
                else await Head("200 OK", body.Length);
                int sent = 0;
                while (from < body.Length)
                {
                    if (sent >= BreakAfter && Breaks > 0) { Breaks--; return; }
                    int n = Math.Min(16 * 1024, body.Length - from);
                    await stream.WriteAsync(body.AsMemory(from, n), _stop.Token);
                    from += n; sent += n;
                    if (SlowMilliseconds > 0) await Task.Delay(SlowMilliseconds, _stop.Token);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException) { }
    }

    public void Dispose() { _stop.Cancel(); _listener.Stop(); }
}

/// <summary>A scratch place with a made-up pack, a server and a service that is quick to try again.</summary>
internal sealed class RemodelPackBench : IDisposable
{
    public static readonly (string PrivatePem, string PublicPem) Key = UpdateSignature.GenerateKeyPair();
    public string Folder { get; } = Directory.CreateTempSubdirectory("rp1-").FullName;
    public RemodelPackHost Host { get; } = new();
    public string Root => Path.Combine(Folder, "packs", "remodel");
    public RemodelPackStore Store => new(Root);
    public List<RemodelPackService> Services { get; } = [];
    public long Free = long.MaxValue;
    public Func<string, Stream>? CreateFile;

    /// <summary>Files that hardly compress (as textures) and one that does (as a manifest).</summary>
    public string Pack(string name, int seed = 1, int files = 6, int size = 60_000)
    {
        string folder = Path.Combine(Folder, name);
        var random = new Random(seed);
        void Write(string path, int length)
        {
            path = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] bytes = new byte[length];
            random.NextBytes(bytes);
            File.WriteAllBytes(path, bytes);
        }
        for (int i = 0; i < files; i++) Write($"fig{i:00}.mdl", size + i);
        Write("hd/textures/fig00bmp/basecolor.dds", size);
        Write("planets/ember/color.dds", size);
        File.WriteAllText(Path.Combine(folder, "hd", "manifest.json"), "{ \"schema\": 3, \"textures\": {} }" + new string(' ', 5000));
        return folder;
    }

    public RemodelPackManifest Publish(string pack, RemodelPackKind kind = RemodelPackKind.Standard, string version = "1.0.0", int part = 200_000)
    {
        string output = Path.Combine(Folder, "out-" + Guid.NewGuid().ToString("N"));
        var manifest = RemodelPackBuilder.Build(new() { Folder = pack, Output = output, Kind = kind, Version = version, PrivateKeyPem = Key.PrivatePem, PartLimit = part });
        Host.Publish(output);
        return manifest;
    }

    public RemodelPackService Service(string? inUse = null, string? key = "", bool own = false, string damage = "", TimeSpan? silence = null)
    {
        var service = new RemodelPackService(new()
        {
            Root = Root, PublicKeyPem = key == "" ? Key.PublicPem : key, Source = () => new RemodelPackSource(Host.Address, true), InUse = inUse, OwnFolder = own, Damage = damage,
            FreeSpace = _ => Free, RetryAfter = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(20), 4)], Silence = silence ?? TimeSpan.FromSeconds(20), CreateFile = CreateFile,
        });
        Services.Add(service);
        return service;
    }

    public static async Task<RemodelStatus> Until(RemodelPackService service, Func<RemodelStatus, bool> good, int seconds = 30)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!good(service.Status)) { Assert.True(DateTime.UtcNow < end, "still " + service.Status); await Task.Delay(5); }
        return service.Status;
    }

    public async Task<RemodelPackService> Looked(string? inUse = null)
    {
        var service = Service(inUse);
        service.Look();
        await Until(service, s => s.Look is not (RemodelLook.Unknown or RemodelLook.Looking));
        return service;
    }

    public async Task<RemodelStatus> Install(RemodelPackService service, RemodelPackKind kind = RemodelPackKind.Standard)
    {
        service.Start(kind);
        return await Until(service, s => !s.Busy);
    }

    /// <summary>What the game does at its start, and that it worked.</summary>
    public string Restart(out string? problem)
    {
        foreach (var service in Services) service.Dispose();
        (string? folder, problem) = Store.Open();
        if (folder is not null) Store.Opened(folder);
        return folder ?? "";
    }

    public static void Same(string expected, string actual)
    {
        string[] Names(string root) => [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).Order(StringComparer.Ordinal)];
        Assert.Equal(Names(expected), Names(actual));
        foreach (string name in Names(expected)) Assert.Equal(File.ReadAllBytes(Path.Combine(expected, name)), File.ReadAllBytes(Path.Combine(actual, name)));
    }

    public void Dispose()
    {
        foreach (var service in Services) service.Dispose();
        Host.Dispose();
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}
