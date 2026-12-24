namespace Allegiance.Tools.McpSpawner;

/// <summary>P1156 — what the bots send in <c>LOGONREQ.CDKey</c>. That one field carries two different server
/// secrets: <c>botAuthenticationSecret</c> ("this is a bot", which opens the AI side of a Humans vs AI game) and the
/// test-rig secret of <c>liveSettings.testHarness</c>/<c>adminCheats</c>. Each has its own variable, so a rig's
/// privileges are never needed, or sent, just to log in as a bot.</summary>
internal static class BotLogonSecret
{
    internal const string BotVariable = "ALLEGIANCE_BOT_SECRET";
    internal const string PrivilegeVariable = "ALLEGIANCE_PRIVILEGE_SECRET";
    private const string None = "ABCDEFGHIJKL";   // the placeholder every ordinary client sends

    /// <summary>P1156b — without a secret the AI side can only stay empty: say so before connecting.</summary>
    internal static void RequireBotLogin(Func<string, string?> environment)
    {
        if (Resolve(environment) == None)
            throw new BotSetupException($"--humans-vs-ai needs {BotVariable}: the value of the server's botAuthenticationSecret");
    }

    internal static string Resolve(Func<string, string?> environment)
    {
        string? bot = environment(BotVariable), privilege = environment(PrivilegeVariable);
        if (string.IsNullOrEmpty(bot)) return privilege ?? None;
        if (!string.IsNullOrEmpty(privilege) && privilege != bot)
            throw new InvalidOperationException($"{BotVariable} and {PrivilegeVariable} differ, but a logon carries only one. "
                + "Unset one, or give the server's botAuthenticationSecret and test secrets the same value.");
        return bot;
    }
}
