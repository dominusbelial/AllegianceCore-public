namespace Allegiance.Core.Wire;

/// <summary>What a server with autoNextMatch.singleMatch says to everybody after its match, as an ordinary system chat
/// line. A client that knows the line offers a new match (FM_C_START_GAME); any other client just shows it.</summary>
public static class SingleMatchNotice
{
    public const string Text = "This was the only match. The next one starts when a player asks for it.";

    public static bool Is(ChatMessage line) => line.SidSender == -1 && line.Message == Text;
}
