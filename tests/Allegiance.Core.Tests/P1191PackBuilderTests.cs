using Allegiance.Core.Content;
using Allegiance.Core.StaticCoreText;
using Allegiance.TestInfra;
using Allegiance.Tools.Core2Txt;

namespace Allegiance.Core.Tests;

/// <summary>P1191 — <c>tools/build-crystal-pack.sh</c>: the real crystal core and stand-in models become a pack that the
/// game's loader accepts.</summary>
[Trait("Requires", "Artwork")]
public sealed class P1191PackBuilderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("p1191b-").FullName;
    public P1191PackBuilderTests() => StaticCoreRoundtrip.RegisterCodecs();
    public void Dispose() => Directory.Delete(_root, true);

    [SkippableFact]
    public void Builds_a_pack_twice_alike_and_never_replaces_another_folder()
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork), models = Directory.CreateDirectory(Path.Combine(_root, "models")).FullName;
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(repo!.FullName, "AllegianceCore.slnx"))) repo = repo.Parent;
        string core = ExpansionBuilder.BuildTo(Path.Combine(art, ExpansionCore.StockFile), Path.Combine(repo.FullName, "expansions", "crystal"), Path.Combine(_root, "core")).Path;
        foreach (var (from, to) in new[] { ("fig30.mdl", "cryfig01.mdl"), ("fig30.cvh", "cryfig01.cvh"), ("f20bmp.mdl", "laserstreakbmp.mdl") })
            File.WriteAllBytes(Path.Combine(models, to), File.ReadAllBytes(Path.Combine(art, from)));
        File.WriteAllText(Path.Combine(models, "notes.txt"), "x");

        string first = Path.Combine(_root, "one"), second = Path.Combine(_root, "two");
        var (pack, skipped) = PackBuilder.Build(core, models, art, first);
        Assert.Equal((4, "PCrys001.igc"), (pack.Names.Count, pack.Expansion.FileName));
        Assert.Equal(["notes.txt"], skipped);
        PackBuilder.Build(core, models, art, second);
        PackBuilder.Build(core, models, art, second);                             // over its own earlier result
        Assert.Equal(File.ReadAllBytes(Path.Combine(first, "pack.json")), File.ReadAllBytes(Path.Combine(second, "pack.json")));

        Assert.Throws<ExpansionException>(() => PackBuilder.Build(core, models, art, models));
        Assert.True(File.Exists(Path.Combine(models, "notes.txt")));
        File.Move(Path.Combine(models, "laserstreakbmp.mdl"), Path.Combine(_root, "shot"));
        Assert.Contains("laserstreakbmp.mdl, the picture of a shot, is missing", Assert.Throws<ExpansionException>(() => PackBuilder.Build(core, models, art, second)).Message);
        File.Move(Path.Combine(_root, "shot"), Path.Combine(models, "laserstreakbmp.mdl"));
        File.Delete(Path.Combine(models, "cryfig01.cvh"));
        Assert.Contains("cryfig01.cvh missing", Assert.Throws<ExpansionException>(() => PackBuilder.Build(core, models, art, second)).Message);
        Assert.Null(ExpansionPack.Load(second, art).Problem);                     // the earlier pack is still there
        Assert.DoesNotContain(Directory.EnumerateDirectories(_root), d => d.Contains(".building-"));
    }
}
