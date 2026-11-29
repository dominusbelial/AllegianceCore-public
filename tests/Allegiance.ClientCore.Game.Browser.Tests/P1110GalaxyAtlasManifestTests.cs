using Allegiance.ClientCore.Browser.Assets;
using Allegiance.Core.Rendering;

namespace Allegiance.ClientCore.Game.Browser.Tests;

public sealed class P1110GalaxyAtlasManifestTests
{
    [Fact]
    public void Only_the_source_hashed_galaxy_atlas_can_be_deferred_as_raw_rgba()
    {
        var resident = new StagedManifest(2, [Asset("moonbmp.mdl")]);
        string name = GalaxyAtlas.AssetName(new byte[32]);
        Manifest(name).Validate(resident);
        foreach (string invalid in new[] { "other.rgba", "p589obj/atlas.rgba", "p589gal/atlas.rgba",
            "p589gal/atlas-" + new string('g', 64) + ".rgba" })
            Assert.Throws<InvalidDataException>(() => Manifest(invalid).Validate(resident));
    }

    private static StagedAsset Asset(string name) => new(name, "packs/" + new string('a',64), 100,
        new string('a',64), "application/octet-stream", "P1110 fixture", []);
    private static BattleManifest Manifest(string name) => new(1, [Asset(name)], [new("scene-paintings", [name])]);
}
