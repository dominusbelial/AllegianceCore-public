using System.IO;
using System.Linq;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.TestInfra;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>The cargo line said "ER Nanite 3 x32767": a single part's amount on the wire can be "as many as fit".</summary>
public class CargoPiecesTests
{
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_single_part_is_one_piece_and_missiles_and_packs_are_counted()
    {
        Require.Artwork();
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), "PCore001.igc")));
        var parts = core.PartTypes.Values.ToArray();
        Assert.Equal(1, Game1.Pieces(parts.First(p => p.Name == "ER Nanite 3"), short.MaxValue));
        foreach (var gun in parts.Where(p => p.EquipmentType is EquipmentType.Weapon or EquipmentType.Shield)) Assert.Equal(1, Game1.Pieces(gun, short.MaxValue));
        foreach (var counted in parts.Where(p => p.EquipmentType is EquipmentType.Magazine or EquipmentType.Dispenser || p.Type is Allegiance.Core.DataPartTypeIGC.Pack))
            Assert.Equal(12, Game1.Pieces(counted, 12));
        Assert.Equal(7, Game1.Pieces(null, 7));
    }
}
