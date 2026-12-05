using Allegiance.TestInfra;
namespace Allegiance.ClientCore.MonoGame.Tests;
[Collection("P1125")]
public sealed class P1131CrossHeadTests
{
    public static IEnumerable<object[]> ModelCases() => from ghost in new[] { false, true }
        from style in new[] { "Classic", "Modern" } from width in new[] { 1920, 800 }
        from sector in new short[] { 1, 2 } select new object[] { ghost, style, width, sector };
    [Theory][MemberData(nameof(ModelCases))]
    public void Docked_and_ghost_sector_models_match_desktop(bool ghost, string style, int width, short sector)
        => Assert.Equal(P1131BSceneFixture.Export(ghost, style, width, sector),
            P1125CrossHeadTests.Browser(typeof(P1131BSceneFixture), "Export", ghost, style, width, sector));
    public static IEnumerable<object[]> Cases()=>from scenario in new[]{"camera","drone","drone-history","group","bar","position","build","docked","ghost"}
        from style in new[]{"Classic","Modern"} from width in new[]{1920,800} select new object[]{scenario,style,width};
    [Theory][MemberData(nameof(Cases))]
    public void Production_camera_selection_model_and_wire_match_in_both_real_heads(string scenario,string style,int width)
        =>Assert.Equal(P1131CommandViewFixture.Export(scenario,style,width),P1125CrossHeadTests.Browser(typeof(P1131CommandViewFixture),"Export",scenario,style,width));
}
