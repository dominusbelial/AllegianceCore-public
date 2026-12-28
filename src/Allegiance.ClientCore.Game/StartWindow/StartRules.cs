namespace Allegiance.ClientCore.MonoGame.StartWindow;

/// <summary>LA1 — whether this start of the program shows the start window: only the plain start of a player, the shortcut or a double click.
/// A join link, any argument and any environment switch of a test or a proof go where they always went.</summary>
public sealed record StartRules(bool Plain, bool Asked, bool SafeSettings, bool HarmlessEnvironment)
{
    public const string AskFor = "--start-window", Safe = "--safe-settings";

    /// <summary>Environment variables that only say where something lies or how the player likes it; every other <c>ALLEGIANCE_</c> one
    /// belongs to a test, a measurement or a proof.</summary>
    private static readonly string[] Harmless =
    [
        "ALLEGIANCE_KEYMAP", "ALLEGIANCE_GAME_PASSWORDS", "ALLEGIANCE_MENU_PICTURE", "ALLEGIANCE_HUD_DISPLAY_SCALE", "ALLEGIANCE_HD_TEXTURE_MIB",
        "ALLEGIANCE_UPDATE_FEED", "ALLEGIANCE_UPDATE_PUBLIC_KEY", "ALLEGIANCE_UPDATE_PUBLIC_KEY_FILE", "ALLEGIANCE_CLIENT_GC_LOWLATENCY",
        "ALLEGIANCE_TRANSPORT_PROTOCOL", "ALLEGIANCE_TRANSPORT_UDP_PORT",
    ];

    public static bool IsHarmless(string variable) => !variable.StartsWith("ALLEGIANCE_", StringComparison.OrdinalIgnoreCase)
        || variable.EndsWith("_PATH", StringComparison.OrdinalIgnoreCase) || variable.EndsWith("_SETTINGS", StringComparison.OrdinalIgnoreCase)
        || Harmless.Contains(variable, StringComparer.OrdinalIgnoreCase);

    /// <summary>Takes its own two arguments out, so that the rest of the program sees the start without them.</summary>
    public static StartRules Take(ref string[] args, IEnumerable<string> environment)
    {
        bool asked = args.Contains(AskFor), safe = args.Contains(Safe);
        if (asked || safe) args = args.Where(a => a is not (AskFor or Safe)).ToArray();
        bool harmless = environment.All(IsHarmless);
        return new(args.Length == 0 && harmless, asked, safe, harmless);
    }

    /// <summary>"Do not show again" does not count against somebody who asks for the window or for safe settings.</summary>
    public bool Shows(bool switchedOff) => Asked || SafeSettings || Plain && !switchedOff;
}
