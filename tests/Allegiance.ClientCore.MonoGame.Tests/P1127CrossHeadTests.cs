using Allegiance.TestInfra;
namespace Allegiance.ClientCore.MonoGame.Tests;
[Collection("P1125")]
public sealed class P1127CrossHeadTests
{
    [Theory]
    [InlineData("Classic","all")]
    [InlineData("Modern","all")]
    [InlineData("Classic","filtered")]
    [InlineData("Modern","filtered")]
    public void Actual_heads_match_chat_history_compose_sequences_wire_bytes_and_signature(string style,string scenario)
        => Assert.Equal(P1127ChatFixture.Export(style,scenario),
            P1125CrossHeadTests.Browser(typeof(P1127ChatFixture),"Export",style,scenario));
}
