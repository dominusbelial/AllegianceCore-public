using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Allegiance.Update.Remodel;

namespace Allegiance.Update.Tests;

/// <summary>RP1 — the format: same bytes twice, limits, signature, and what an archive may contain.</summary>
public sealed class RemodelPackFormatTests : IDisposable
{
    private readonly RemodelPackBench _bench = new();
    public void Dispose() => _bench.Dispose();

    private RemodelPackBuildOptions Options(string pack, string output, int part = 200_000) => new()
    {
        Folder = pack, Output = Path.Combine(_bench.Folder, output), Kind = RemodelPackKind.Standard, Version = "1.0.0", PrivateKeyPem = RemodelPackBench.Key.PrivatePem, PartLimit = part,
    };

    [Fact]
    public void The_same_folder_gives_the_same_bytes_in_parts_below_the_limit_and_comes_back_whole()
    {
        string pack = _bench.Pack("pack");
        var first = RemodelPackBuilder.Build(Options(pack, "a"));
        foreach (string file in Directory.EnumerateFiles(pack, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-9));
        var second = RemodelPackBuilder.Build(Options(pack, "b"));
        Assert.Equal(RemodelPackFormat.Serialize(first), RemodelPackFormat.Serialize(second));
        Assert.True(first.Parts.Count > 1);
        foreach (string file in first.Parts.Select(p => p.Name).Append(first.Index.Name))
            Assert.Equal(File.ReadAllBytes(Path.Combine(_bench.Folder, "a", file)), File.ReadAllBytes(Path.Combine(_bench.Folder, "b", file)));
        Assert.All(first.Parts, p => Assert.True(p.Size < 200_000));
        string scratch = Path.Combine(_bench.Folder, "scratch");
        RemodelPackBuilder.Verify(Path.Combine(_bench.Folder, "a"), RemodelPackKind.Standard, RemodelPackBench.Key.PublicPem, scratch);
        RemodelPackBench.Same(pack, scratch);
    }

    [Fact]
    public void A_part_of_two_gigabytes_a_file_too_large_a_link_and_a_stranger_are_refused()
    {
        string pack = _bench.Pack("pack");
        Assert.Throws<RemodelPackException>(() => RemodelPackBuilder.Build(Options(pack, "x") with { PartLimit = RemodelPackFormat.PartLimit + 1 }));
        Assert.Contains("too large for one part", Assert.Throws<RemodelPackException>(() => RemodelPackBuilder.Build(Options(pack, "x", 70_000))).Message);
        Assert.Throws<RemodelPackException>(() => RemodelPackBuilder.Build(Options(pack, "pack/out")));
        foreach (string stranger in new[] { "notes.txt", "fig05.cvh", "PCore001.igc", ".DS_Store", "hd/other.json", "run.dll", "a b.mdl", "con.mdl" })
        {
            string path = Path.Combine(pack, stranger);
            File.WriteAllText(path, "x");
            Assert.Contains("does not belong", Assert.Throws<RemodelPackException>(() => RemodelPackBuilder.Build(Options(pack, "x"))).Message);
            File.Delete(path);
        }
        if (OperatingSystem.IsWindows()) return;   // links need special rights there
        string link = Path.Combine(pack, "fig99.mdl");
        File.CreateSymbolicLink(link, Path.Combine(pack, "fig00.mdl"));
        Assert.Contains("is a link", Assert.Throws<RemodelPackException>(() => RemodelPackBuilder.Build(Options(pack, "x"))).Message);
        File.Delete(link);
        Directory.CreateSymbolicLink(Path.Combine(pack, "planets", "rust"), Path.Combine(pack, "planets", "ember"));
        Assert.Contains("is a link", Assert.Throws<RemodelPackException>(() => RemodelPackBuilder.Build(Options(pack, "x"))).Message);
    }

    [Theory]
    [InlineData("fig05.mdl", true)]
    [InlineData("LICENSE.txt", true)]
    [InlineData("README.txt", true)]
    [InlineData("hd/README.txt", false)]
    [InlineData("hd/manifest.json", true)]
    [InlineData("hd/textures/fig05bmp/basecolor.dds", true)]
    [InlineData("planets/ember/color.dds", true)]
    [InlineData("../fig05.mdl", false)]
    [InlineData("/etc/fig05.mdl", false)]
    [InlineData("hd/../../fig05.dds", false)]
    [InlineData("hd\\textures\\a.dds", false)]
    [InlineData("C:fig05.mdl", false)]
    [InlineData("hd//a.dds", false)]
    [InlineData("fig05.mdl\n", false)]
    [InlineData("nul.mdl", false)]
    [InlineData("hd/AUX/a.dds", false)]
    [InlineData("fig05.exe", false)]
    public void Only_plain_names_of_known_kinds_may_be_in_a_pack(string path, bool good) => Assert.Equal(good, RemodelPackFormat.MayContain(path));

    [Fact]
    public void A_manifest_that_is_unsigned_changed_or_signed_by_another_is_refused_and_cannot_pass_as_an_update()
    {
        var manifest = RemodelPackBuilder.Build(Options(_bench.Pack("pack"), "a"));
        string text = Encoding.UTF8.GetString(RemodelPackFormat.Serialize(manifest));
        byte[] Envelope(string body, string signature) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { manifest = body, signature });
        var (other, _) = UpdateSignature.GenerateKeyPair();
        string plain = UpdateSignature.Sign(Encoding.UTF8.GetBytes(text), RemodelPackBench.Key.PrivatePem);
        byte[] signed = RemodelPackFormat.Sign(manifest, RemodelPackBench.Key.PrivatePem);
        void Refused(byte[] envelope) => Assert.Throws<RemodelPackException>(() => RemodelPackFormat.Open(envelope, RemodelPackBench.Key.PublicPem));
        Assert.Equal(manifest.Version, RemodelPackFormat.Open(signed, RemodelPackBench.Key.PublicPem).Version);
        Refused(Encoding.UTF8.GetBytes(text));
        Refused(Envelope(text, ""));
        Refused(Envelope(text, plain));   // the updater's kind of signature, with the same key
        Refused(RemodelPackFormat.Sign(manifest, other));
        Refused(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(signed).Replace("1.0.0", "9.0.0")));
        Refused("nonsense"u8.ToArray());
        // The other way round: the updater must not take a pack's manifest for a release without files.
        string signature = System.Text.Json.JsonDocument.Parse(signed).RootElement.GetProperty("signature").GetString()!;
        Assert.False(UpdateSignature.Verify(Encoding.UTF8.GetBytes(text), signature, RemodelPackBench.Key.PublicPem));
        Assert.Throws<RemodelPackException>(() => RemodelPackFormat.Open(signed, RemodelPackBench.Key.PublicPem, RemodelPackKind.Full));
    }

    [Fact]
    public void Limits_come_from_the_signed_manifest()
    {
        var manifest = RemodelPackBuilder.Build(Options(_bench.Pack("pack"), "a"));
        void Unsignable(RemodelPackManifest bad) => Assert.Throws<RemodelPackException>(() => RemodelPackFormat.Sign(bad, RemodelPackBench.Key.PrivatePem));
        Unsignable(manifest with { FileCount = RemodelPackFormat.MaxFiles + 1 });
        Unsignable(manifest with { UnpackedBytes = RemodelPackFormat.MaxUnpackedBytes + 1 });
        Unsignable(manifest with { Parts = [manifest.Parts[0] with { Size = RemodelPackFormat.PartLimit }] });
        Unsignable(manifest with { Parts = [manifest.Parts[0] with { Name = "../part" }] });
        Unsignable(manifest with { Parts = [manifest.Parts[0], manifest.Parts[0]] });
        byte[] list = File.ReadAllBytes(Path.Combine(_bench.Folder, "a", manifest.Index.Name));
        Assert.Throws<RemodelPackException>(() => RemodelPackFormat.ReadIndex(list, manifest with { FileCount = manifest.FileCount - 1 }));
        Assert.Throws<RemodelPackException>(() => RemodelPackFormat.ReadIndex(list, manifest with { UnpackedBytes = manifest.UnpackedBytes - 1 }));
        list[0] ^= 1;
        Assert.Throws<RemodelPackException>(() => RemodelPackFormat.ReadIndex(list, manifest));
        string sha = new('a', 64);
        foreach (string bad in new[] { $"{sha} 5 ../a.mdl\n", $"{sha} -5 a.mdl\n", $"{sha} 5 a.mdl\n{sha} 5 A.mdl\n", "x 5 a.mdl\n", $"{sha} 5\n" })
            Assert.Throws<RemodelPackException>(() => RemodelPackFormat.ParseIndex(Encoding.ASCII.GetBytes(bad)));
    }

    /// <summary>An archive made by hand, as a broken or hostile tool would.</summary>
    private static (MemoryStream Packed, RemodelPackPart Part) Archive(Action<TarWriter> fill, long? tarBytes = null)
    {
        var raw = new MemoryStream();
        using (var tar = new TarWriter(raw, leaveOpen: true)) fill(tar);
        var packed = new MemoryStream();
        using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, true)) brotli.Write(raw.ToArray());
        packed.Position = 0;
        return (packed, new("part", packed.Length, new string('a', 64), tarBytes ?? raw.Length));
    }

    private static TarEntry Entry(string name, byte[] bytes) => new UstarTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(bytes) };

    [Fact]
    public void An_archive_with_a_way_out_a_link_a_stranger_or_too_much_writes_nothing_outside()
    {
        byte[] body = [1, 2, 3, 4];
        var file = new RemodelPackFile("a.mdl", 4, RemodelPackFormat.Hash(body));
        // The list itself is hostile here, too: the archive's own check must hold without it.
        var index = new Dictionary<string, RemodelPackFile> { ["a.mdl"] = file, ["../out.mdl"] = file with { Name = "../out.mdl" }, ["/tmp/rp1-out.mdl"] = file with { Name = "/tmp/rp1-out.mdl" } };
        string root = Path.Combine(_bench.Folder, "unpack", "files");
        string Refused(Action<TarWriter> fill, long? bytes = null)
        {
            var (packed, part) = Archive(fill, bytes);
            return Assert.Throws<RemodelPackException>(() => RemodelPackArchive.Extract(packed, part, index, root, _ => { })).Message;
        }
        Assert.Contains("not on its list", Refused(t => t.WriteEntry(Entry("../out.mdl", body))));
        Assert.Contains("not on its list", Refused(t => t.WriteEntry(Entry("/tmp/rp1-out.mdl", body))));
        Assert.Contains("not on its list", Refused(t => t.WriteEntry(Entry("b.mdl", body))));
        foreach (var kind in new[] { TarEntryType.SymbolicLink, TarEntryType.HardLink })
            Assert.Contains("a link", Refused(t => t.WriteEntry(new UstarTarEntry(kind, "a.mdl") { LinkName = "/etc/passwd" })));
        Assert.Contains("not a file", Refused(t => t.WriteEntry(new UstarTarEntry(TarEntryType.Directory, "hd"))));
        Assert.Contains("twice", Refused(t => { t.WriteEntry(Entry("a.mdl", body)); t.WriteEntry(Entry("a.mdl", body)); }));
        Assert.Contains("wrong size", Refused(t => t.WriteEntry(Entry("a.mdl", [1, 2, 3, 4, 5]))));
        Assert.Contains("damaged", Refused(t => t.WriteEntry(Entry("a.mdl", [1, 2, 3, 5]))));
        Assert.Contains("larger than it says", Refused(t => t.WriteEntry(Entry("a.mdl", body)), 100));
        Assert.False(File.Exists("/tmp/rp1-out.mdl"));
        Assert.All(Directory.EnumerateFiles(Path.Combine(_bench.Folder, "unpack"), "*", SearchOption.AllDirectories), f => Assert.Equal(Path.Combine(root, "a.mdl"), f));
        var (good, whole) = Archive(t => t.WriteEntry(Entry("a.mdl", body)));
        RemodelPackArchive.Extract(good, whole, index, root, _ => { });
        Assert.Equal(body, File.ReadAllBytes(Path.Combine(root, "a.mdl")));
        // Cut off in the middle.
        var (cut, half) = Archive(t => t.WriteEntry(Entry("a.mdl", body)));
        cut.SetLength(cut.Length / 2);
        Assert.Throws<RemodelPackException>(() => RemodelPackArchive.Extract(cut, half, index, root, _ => { }));
    }

    [Fact]
    public void The_address_is_https_and_follows_only_to_known_hosts()
    {
        foreach (string bad in new[] { "http://example.org/x", "ftp://example.org/x", "file:///tmp", "https://user:pw@example.org/", "nonsense", "http://127.0.0.1/" })
            Assert.Throws<RemodelPackException>(() => new RemodelPackSource(bad));
        Assert.StartsWith("https://github.com/", RemodelPackSource.AddressFrom(null));
        Assert.Equal("https://example.org/feed", RemodelPackSource.AddressFrom(" https://example.org/feed "));
        using var github = new RemodelPackSource(RemodelPackSource.Official);
        Assert.True(github.MayFollow(new("https://release-assets.githubusercontent.com/a?b=c")));
        Assert.True(github.MayFollow(new("https://github.com/other")));
        foreach (string bad in new[] { "http://release-assets.githubusercontent.com/a", "https://githubusercontent.com.example.org/a", "https://example.org/", "https://release-assets.githubusercontent.com:8443/a", "https://raw.githubusercontent.com/a" })
            Assert.False(github.MayFollow(new(bad)), bad);
        using var own = new RemodelPackSource("https://example.org/feed");
        Assert.True(own.MayFollow(new("https://example.org/elsewhere")));
        Assert.False(own.MayFollow(new("https://release-assets.githubusercontent.com/a")));
    }
}
