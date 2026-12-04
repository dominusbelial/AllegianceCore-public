using Allegiance.TestInfra;
namespace Allegiance.ClientCore.MonoGame.Tests;
[Collection("P1125")]
public sealed class P1129CrossHeadTests
{
    public static IEnumerable<object[]> Cases() =>
        from scenario in new[] {"flying","pod","dead","ghost","docked","ghost-docked","command","last-base","route","hit","status","artifact","boarded","mouse","pod-route"}
        from style in new[] {"Classic","Modern"}
        from width in new[] {1920,800}
        select new object[] {scenario,style,width};
    [Theory]
    [MemberData(nameof(Cases))]
    public void Both_actual_heads_produce_identical_frames_and_C4_model_values(string scenario,string style,int width)
        => Assert.Equal(P1129HudFrameFixture.Export(scenario,style,width),
            P1125CrossHeadTests.Browser(typeof(P1129HudFrameFixture),"Export",scenario,style,width));
}
