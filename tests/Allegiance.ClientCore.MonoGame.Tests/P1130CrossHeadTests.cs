using Allegiance.TestInfra;
namespace Allegiance.ClientCore.MonoGame.Tests;
[Collection("P1125")]
public sealed class P1130CrossHeadTests
{
    public static IEnumerable<object[]> Cases() =>
        from scenario in new[]{"accept","reject","suppressed","clear","execute","join","issue","group","leader","launch","ripcord","turret","pickup"}
        from style in new[]{"Classic","Modern"}
        from width in new[]{1920,800}
        select new object[]{scenario,style,width};
    [Theory][MemberData(nameof(Cases))]
    public void Actual_command_key_sequences_HudModel_fields_and_serialized_wire_match(string scenario,string style,int width)
        => Assert.Equal(P1130CommandsFixture.Export(scenario,style,width),
            P1125CrossHeadTests.Browser(typeof(P1130CommandsFixture),"Export",scenario,style,width));
}
