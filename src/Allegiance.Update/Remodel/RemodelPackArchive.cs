using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Allegiance.Update.Remodel;

/// <summary>RP1 — one part of a pack: a plain ustar archive inside a Brotli stream. Both come with .NET, so there is no new package and
/// no new licence, and both are read front to back: nothing is ever held whole, in memory or on the disk.</summary>
public static class RemodelPackArchive
{
    private const int Buffer = 128 * 1024;

    /// <summary>Unpacks one part into <paramref name="folder"/>. Only files of the signed list are written, each once, each with exactly
    /// the size and the SHA-256 the list says. Links, folders and every other kind of entry are refused.</summary>
    /// <param name="step">Called for every piece written; it may wait (pause) or throw (cancel).</param>
    public static void Extract(Stream packed, RemodelPackPart part, IReadOnlyDictionary<string, RemodelPackFile> index, string folder,
        Action<int> step, Func<string, Stream>? create = null)
    {
        create ??= path => new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1);
        string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        byte[] buffer = new byte[Buffer];
        try
        {
            using var brotli = new BrotliStream(packed, CompressionMode.Decompress, leaveOpen: true);
            using var tar = new TarReader(new Bounded(brotli, part.TarBytes), leaveOpen: true);
            while (tar.GetNextEntry() is { } entry)
            {
                string name = entry.Name;
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                    throw new RemodelPackException($"The pack contains a link or something else that is not a file: {RemodelPackFormat.Shown(name)}");
                if (!RemodelPackFormat.MayContain(name) || !index.TryGetValue(name, out var expected) || expected.Name != name)
                    throw new RemodelPackException($"The pack contains a file that is not on its list: {RemodelPackFormat.Shown(name)}");
                if (!seen.Add(name)) throw new RemodelPackException($"The pack contains a file twice: {name}");
                if (entry.Length != expected.Size || entry.DataStream is not { } data) throw new RemodelPackException($"A file in the pack has the wrong size: {name}");
                string path = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
                if (!path.StartsWith(root, StringComparison.Ordinal)) throw new RemodelPackException($"The pack contains a file outside its folder: {name}");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var file = create(path))
                {
                    for (int n; (n = data.Read(buffer)) > 0;)
                    {
                        file.Write(buffer, 0, n);
                        hash.AppendData(buffer, 0, n);
                        step(n);
                    }
                    // On the disk before the switch: a power cut must not leave a pack of empty files.
                    if (file is FileStream real) real.Flush(flushToDisk: true);
                }
                if (Convert.ToHexStringLower(hash.GetHashAndReset()) != expected.Sha256) throw new RemodelPackException($"A file in the pack is damaged: {name}");
            }
        }
        catch (Exception e) when (e is InvalidDataException or FormatException or EndOfStreamException or InvalidOperationException and not ObjectDisposedException)
        { throw new RemodelPackException("A part of the pack cannot be unpacked."); }
    }

    /// <summary>Whether a folder holds exactly the files of the list. With <paramref name="contents"/> every byte is read again.</summary>
    /// <returns>Null when all is well, else what is wrong in a few words.</returns>
    public static string? Verify(string folder, IReadOnlyDictionary<string, RemodelPackFile> index, bool contents, Action<int>? step = null)
    {
        int missing = 0;
        string? first = null;
        byte[] buffer = contents ? new byte[Buffer] : [];
        foreach (var file in index.Values)
        {
            var info = new FileInfo(Path.Combine(folder, file.Name.Replace('/', Path.DirectorySeparatorChar)));
            bool good = info.Exists && info.LinkTarget is null && info.Length == file.Size;
            if (good && contents)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
                for (int n; (n = stream.Read(buffer)) > 0;) { hash.AppendData(buffer, 0, n); step?.Invoke(n); }
                good = Convert.ToHexStringLower(hash.GetHashAndReset()) == file.Sha256;
            }
            if (good) continue;
            missing++;
            first ??= file.Name;
        }
        if (missing > 0) return missing == 1 ? $"{first} is missing or damaged" : $"{missing} files are missing or damaged, for example {first}";
        if (!contents) return null;
        foreach (string path in Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(folder, path).Replace(Path.DirectorySeparatorChar, '/');
            var kind = File.GetAttributes(path);
            if ((kind & FileAttributes.ReparsePoint) != 0 || (kind & FileAttributes.Directory) == 0 && !index.ContainsKey(name))
                return $"{RemodelPackFormat.Shown(name)} does not belong to the pack";
        }
        return null;
    }

    /// <summary>Reads at most the signed number of bytes, so a small part cannot unpack into something endless.</summary>
    private sealed class Bounded(Stream inner, long left) : Stream
    {
        public override int Read(Span<byte> buffer)
        {
            int n = inner.Read(buffer);
            if ((left -= n) < 0) throw new RemodelPackException("A part of the pack is larger than it says.");
            return n;
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
