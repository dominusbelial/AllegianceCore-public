using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Allegiance.Update.Remodel;

public sealed record RemodelPackBuildOptions
{
    public required string Folder { get; init; }
    public required string Output { get; init; }
    public required RemodelPackKind Kind { get; init; }
    public required string Version { get; init; }
    public required string PrivateKeyPem { get; init; }
    public string Name { get; init; } = "Remodelled ships";
    /// <summary>Every part stays below this. Never above GitHub's limit.</summary>
    public long PartLimit { get; init; } = RemodelPackFormat.PartLimit;
    /// <summary>Brotli, 0 to 11.</summary>
    public int Quality { get; init; } = 9;
}

/// <summary>RP1 — the release side: a pack folder into parts, file list and signed manifest. The same folder gives the same bytes; only the
/// signature differs each time, because ECDSA uses a fresh random number.</summary>
public static class RemodelPackBuilder
{
    public static RemodelPackManifest Build(RemodelPackBuildOptions o, Action<string>? log = null)
    {
        if (o.PartLimit is < 64 * 1024 or > RemodelPackFormat.PartLimit) throw new RemodelPackException("The part size must be between 64 KiB and 2 GiB.");
        string root = Path.GetFullPath(o.Folder), output = Path.GetFullPath(o.Output);
        if ((output + Path.DirectorySeparatorChar).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new RemodelPackException("The output folder must not be inside the pack folder.");
        var files = List(root);
        Directory.CreateDirectory(output);
        string stem = $"remodel-pack-{RemodelPackFormat.KindName(o.Kind)}-{o.Version}";
        foreach (string old in Directory.EnumerateFiles(output, stem + ".part*")) File.Delete(old);

        var index = new List<RemodelPackFile>();
        var parts = new List<RemodelPackPart>();
        int next = 0;
        while (next < files.Count)
        {
            string name = $"{stem}.part{parts.Count + 1:00}", path = Path.Combine(output, name);
            long tarBytes;
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            {
                using var brotli = new BrotliStream(file, new BrotliCompressionOptions { Quality = o.Quality }, leaveOpen: true);
                var counted = new Counting(brotli);
                using (var tar = new TarWriter(counted, TarEntryFormat.Ustar, leaveOpen: true))
                    for (int first = next; next < files.Count; next++)
                    {
                        var (entryName, source, size) = files[next];
                        // What did not compress at all must still fit.
                        if (file.Position + size + size / 1000 + 32 * 1024 >= o.PartLimit)
                        {
                            if (next == first) throw new RemodelPackException($"{entryName} alone is too large for one part.");
                            break;
                        }
                        index.Add(Add(tar, entryName, source, size));
                        brotli.Flush();   // so that the size above is the true one
                    }
                tarBytes = counted.Written;
            }
            long length = new FileInfo(path).Length;
            if (length >= o.PartLimit) throw new RemodelPackException($"{name} is {length} bytes: too large.");
            parts.Add(new(name, length, HashFile(path), tarBytes));
            log?.Invoke($"{name}: {length} bytes");
        }

        byte[] list = RemodelPackFormat.WriteIndex(index);
        string listName = stem + ".files.txt";
        File.WriteAllBytes(Path.Combine(output, listName), list);
        var manifest = new RemodelPackManifest
        {
            Format = RemodelPackFormat.Format, Name = o.Name, Version = o.Version, Kind = RemodelPackFormat.KindName(o.Kind),
            FileCount = index.Count, UnpackedBytes = index.Sum(f => f.Size), Index = new(listName, list.Length, RemodelPackFormat.Hash(list)), Parts = parts,
        };
        File.WriteAllBytes(Path.Combine(output, RemodelPackFormat.EnvelopeName(o.Kind)), RemodelPackFormat.Sign(manifest, o.PrivateKeyPem));
        RemodelPackFormat.ReadIndex(list, manifest);   // the client's own check of what was just made
        return manifest;
    }

    /// <summary>Checks finished files as the game does: signature, sizes, checksums, and every part is unpacked into a scratch folder.</summary>
    /// <param name="scratch">An empty folder with room for the unpacked pack; null leaves the unpacking out.</param>
    public static RemodelPackManifest Verify(string folder, RemodelPackKind kind, string publicKeyPem, string? scratch)
    {
        var manifest = RemodelPackFormat.Open(File.ReadAllBytes(Path.Combine(folder, RemodelPackFormat.EnvelopeName(kind))), publicKeyPem, kind);
        var index = RemodelPackFormat.ReadIndex(File.ReadAllBytes(Path.Combine(folder, manifest.Index.Name)), manifest);
        if (scratch is not null) Directory.CreateDirectory(scratch);
        foreach (var part in manifest.Parts)
        {
            string path = Path.Combine(folder, part.Name);
            if (new FileInfo(path).Length != part.Size || HashFile(path) != part.Sha256) throw new RemodelPackException($"{part.Name} is damaged.");
            if (scratch is null) continue;
            using var stream = File.OpenRead(path);
            RemodelPackArchive.Extract(stream, part, index, scratch, _ => { });
        }
        return scratch is null ? manifest : RemodelPackArchive.Verify(scratch, index, contents: true) is { } problem ? throw new RemodelPackException(problem) : manifest;
    }

    private static List<(string Name, string Path, long Size)> List(string root)
    {
        if (!Directory.Exists(root)) throw new RemodelPackException("There is no such pack folder.");
        var files = new List<(string, string, long)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(DirectoryInfo folder, string prefix)
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                string name = prefix + entry.Name;
                if (entry.LinkTarget is not null || (entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new RemodelPackException($"{name} is a link.");
                if (entry is DirectoryInfo inner) { Walk(inner, name + "/"); continue; }
                if (!RemodelPackFormat.MayContain(name)) throw new RemodelPackException($"{name} does not belong in a remodel pack.");
                if (!names.Add(name)) throw new RemodelPackException($"{name} is there twice, in capital and small letters.");
                long size = ((FileInfo)entry).Length;
                if (size == 0) throw new RemodelPackException($"{name} is empty.");
                files.Add((name, entry.FullName, size));
            }
        }
        Walk(new DirectoryInfo(root), "");
        if (files.Count is 0 or > RemodelPackFormat.MaxFiles) throw new RemodelPackException($"The pack folder has {files.Count} files.");
        files.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return files;
    }

    private static RemodelPackFile Add(TarWriter tar, string name, string path, long size)
    {
        using var source = new Hashing(File.OpenRead(path));
        tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name)
        {
            DataStream = source, ModificationTime = DateTimeOffset.UnixEpoch, Uid = 0, Gid = 0,
            Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
        });
        if (source.Taken != size) throw new RemodelPackException($"{name} changed while it was packed.");
        return new(name, size, source.Finish());
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private abstract class Passing(Stream inner) : Stream
    {
        protected readonly Stream Inner = inner;
        public override bool CanRead => Inner.CanRead;
        public override bool CanSeek => Inner.CanSeek;
        public override bool CanWrite => Inner.CanWrite;
        public override long Length => Inner.Length;
        public override long Position { get => Inner.Position; set => Inner.Position = value; }
        public override void Flush() => Inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => Inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => Inner.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) => Inner.Write(buffer, offset, count);
        protected override void Dispose(bool disposing) { if (disposing) Inner.Dispose(); base.Dispose(disposing); }
    }

    private sealed class Counting(Stream inner) : Passing(inner)
    {
        public long Written { get; private set; }
        public override void Write(byte[] buffer, int offset, int count) { base.Write(buffer, offset, count); Written += count; }
        public override void Write(ReadOnlySpan<byte> buffer) { Inner.Write(buffer); Written += buffer.Length; }
        protected override void Dispose(bool disposing) { }
    }

    private sealed class Hashing(Stream inner) : Passing(inner)
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public long Taken { get; private set; }
        public override int Read(byte[] buffer, int offset, int count) => Take(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer) => Take(buffer);
        private int Take(Span<byte> buffer)
        {
            int n = Inner.Read(buffer);
            _hash.AppendData(buffer[..n]);
            Taken += n;
            return n;
        }
        public string Finish() => Convert.ToHexStringLower(_hash.GetHashAndReset());
        protected override void Dispose(bool disposing) { if (disposing) _hash.Dispose(); base.Dispose(disposing); }
    }
}
