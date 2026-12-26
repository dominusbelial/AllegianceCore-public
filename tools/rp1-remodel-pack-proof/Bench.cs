using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Allegiance.Update.Remodel;

/// <summary>A made-up pack, a small file server on this machine, and the measured download.</summary>
static class Bench
{
    /// <summary>Files that are half noise and half pattern, so that they pack about as well as real textures.</summary>
    public static void MakePack(string folder, long bytes, int files)
    {
        Directory.CreateDirectory(Path.Combine(folder, "hd"));
        var random = new Random(1);
        for (int f = 0; f < files; f++)
        {
            using var file = File.Create(Path.Combine(folder, f % 3 == 0 ? $"fig{f:0000}.mdl" : $"hd/fig{f:0000}.dds"));
            byte[] noise = new byte[8192];
            for (long left = bytes / files; left > 0; left -= 16384)
            {
                random.NextBytes(noise);
                file.Write(noise, 0, (int)Math.Min(left, 8192));
                if (left > 8192) { Array.Fill(noise, (byte)random.Next(256)); file.Write(noise, 0, (int)Math.Min(left - 8192, 8192)); }
            }
        }
    }

    public static (string Private, string Public) Keys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportPkcs8PrivateKeyPem(), key.ExportSubjectPublicKeyInfoPem());
    }

    /// <summary>Serves a folder, with ranges, at most <paramref name="bytesPerSecond"/> (0 = as fast as it goes).</summary>
    public static HttpListener Serve(string folder, int port, Func<long> bytesPerSecond)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext call;
                try { call = await listener.GetContextAsync(); } catch { return; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        string path = Path.Combine(folder, Path.GetFileName(call.Request.Url!.AbsolutePath));
                        if (!File.Exists(path)) { call.Response.StatusCode = 404; call.Response.Close(); return; }
                        using var file = File.OpenRead(path);
                        if (call.Request.Headers["Range"] is { } range)
                        {
                            long from = long.Parse(range["bytes=".Length..].TrimEnd('-'));
                            call.Response.StatusCode = 206;
                            call.Response.Headers["Content-Range"] = $"bytes {from}-{file.Length - 1}/{file.Length}";
                            file.Position = from;
                        }
                        call.Response.ContentLength64 = file.Length - file.Position;
                        byte[] buffer = new byte[64 * 1024];
                        for (int n; (n = await file.ReadAsync(buffer)) > 0;)
                        {
                            await call.Response.OutputStream.WriteAsync(buffer.AsMemory(0, n));
                            if (bytesPerSecond() is > 0 and var limit) await Task.Delay((int)Math.Max(1, 1000L * n / limit));
                        }
                        call.Response.Close();
                    }
                    catch { }   // the client went away
                });
            }
        });
        return listener;
    }

    public static int Run(string scratch, int megabytes)
    {
        string pack = Path.Combine(scratch, "pack"), web = Path.Combine(scratch, "web"), root = Path.Combine(scratch, "player", "packs", "remodel");
        var (secret, open) = Keys();
        var clock = Stopwatch.StartNew();
        MakePack(pack, megabytes * 1_000_000L, 600);
        var made = RemodelPackBuilder.Build(new() { Folder = pack, Output = web, Kind = RemodelPackKind.Standard, Version = "1.0.0", PrivateKeyPem = secret, PartLimit = 150_000_000, Quality = 4 });
        Console.WriteLine($"pack: {made.FileCount} files, {made.UnpackedBytes / 1e6:0} MB, packed {made.PackedBytes / 1e6:0} MB in {made.Parts.Count} parts (made in {clock.Elapsed.TotalSeconds:0.0} s)");

        // The server is a process of its own, so that this one's memory is the client's alone.
        const int port = 38917;
        using var server = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--serve", web, port.ToString()]) { RedirectStandardInput = true })!;
        try
        {
            Thread.Sleep(1500);
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            using var me = Process.GetCurrentProcess();
            long before = me.WorkingSet64, highest = before, heap = 0;
            long partMost = 0, folderMost = 0;
            var cpu = me.TotalProcessorTime;
            using var service = new RemodelPackService(new() { Root = root, PublicKeyPem = open, Source = () => RemodelPackSource.ForLocalProof($"http://127.0.0.1:{port}/") });
            service.Look();
            while (service.Status.Look is RemodelLook.Unknown or RemodelLook.Looking) Thread.Sleep(20);
            clock.Restart();
            service.Start(RemodelPackKind.Standard);
            double lastDisk = 0;
            for (; service.Status.Busy; Thread.Sleep(20))
            {
                me.Refresh();
                highest = Math.Max(highest, me.WorkingSet64);
                heap = Math.Max(heap, GC.GetTotalMemory(false));
                if (clock.Elapsed.TotalSeconds - lastDisk < 0.25) continue;
                lastDisk = clock.Elapsed.TotalSeconds;
                try
                {
                    var files = new DirectoryInfo(root).GetFiles("*", SearchOption.AllDirectories);
                    partMost = Math.Max(partMost, files.Where(f => f.Name.StartsWith("part-")).Sum(f => f.Length));
                    folderMost = Math.Max(folderMost, files.Sum(f => f.Length));
                }
                catch (IOException) { }   // a file went away while counting
            }
            double seconds = clock.Elapsed.TotalSeconds;
            me.Refresh();
            var status = service.Status;
            Console.WriteLine($"installed: {status.Installed?.Version ?? "NO"} {status.Problem} in {seconds:0.0} s, processor {(me.TotalProcessorTime - cpu).TotalSeconds:0.0} s");
            Console.WriteLine($"memory: {before / 1e6:0} MB before, {highest / 1e6:0} MB at most (+{(highest - before) / 1e6:0} MB); managed heap at most {heap / 1e6:0} MB");
            Console.WriteLine($"disk: packed parts at most {partMost / 1e6:0} MB, everything at most {folderMost / 1e6:0} MB (announced need {RemodelPackService.RoomFor(made) / 1e6:0} MB)");
            return status.Installed is null ? 1 : 0;
        }
        finally { server.Kill(); server.WaitForExit(); }
    }
}
