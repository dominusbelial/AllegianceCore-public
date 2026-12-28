using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame.Tests;

public class SkyInStepsTests
{
    [Fact]
    public void A_sky_made_row_by_row_is_the_same_sky()
    {
        var look = SectorLook.From(new DataClusterIGC { ClusterId = 7, Name = "Ixion" });
        var whole = ProceduralSky.Create(look, 64, workers: 3)!;
        var steps = ProceduralSky.CreateInSteps(look, 64).ToList();
        Assert.All(steps.SkipLast(1), Assert.Null);
        var stepped = steps[^1]!;
        for (int i = 0; i < 6; i++) Assert.Equal(whole.Faces[i], stepped.Faces[i]);
        Assert.Equal(whole.Stars, stepped.Stars);
        Assert.Equal(whole.Light.Coefficients, stepped.Light.Coefficients);
    }
}
