using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection("P1125")]
public sealed class P1126CrossHeadTests
{
    public static IEnumerable<object[]> Cases() =>
        from mode in new[] { "All", "Default", "Target", "Minimal" }
        from style in new[] { "Classic", "Modern" }
        from width in new[] { 1920, 800 }
        from round in new[] { true, false }
        from crowded in new[] { true, false }
        select new object[] { mode,style,width,width==1920?1080:480,round,crowded };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_contact_field_order_label_and_side_tag_matches_between_real_heads(
        string mode,string style,int width,int height,bool round,bool crowded)
        => Assert.Equal(P1126RadarFixture.Export(mode,style,width,height,round,crowded),
            P1125CrossHeadTests.Browser(typeof(P1126RadarFixture),"Export",mode,style,width,height,round,crowded));
}
