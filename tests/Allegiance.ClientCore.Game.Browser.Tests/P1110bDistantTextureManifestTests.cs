using Allegiance.ClientCore.Browser.Assets;
using Allegiance.Core.Rendering;

namespace Allegiance.ClientCore.Game.Browser.Tests;

public sealed class P1110bDistantTextureManifestTests
{
    [Fact]
    public void Only_source_hashed_paintings_can_be_deferred_as_single_raw_textures()
    {
        var resident = new StagedManifest(2, [new("moonbmp.mdl", "packs/"+new string('b',64), 100, new string('b',64), "application/octet-stream", "fixture", [])]);
        Validate(PremultipliedTexture.AssetName("p589obj/helix-nebula.png", new byte[32]), resident);
        foreach (string name in new[] {"p589obj/helix-nebula.rgba", "p589obj/x-" + new string('g',64) + ".rgba", "other/x-" + new string('a',64) + ".rgba"})
            Assert.Throws<InvalidDataException>(() => Validate(name, resident));
    }
    private static void Validate(string name, StagedManifest resident) => new BattleManifest(1,
        [new(name, "packs/"+new string('a',64), 100, new string('a',64), "application/octet-stream", "fixture", [])],
        [new("scene-paintings", [name])]).Validate(resident);
}
