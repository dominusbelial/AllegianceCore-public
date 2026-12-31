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
        "ALLEGIANCE_TRANSPORT_PROTOCOL", "ALLEGIANCE_TRANSPORT_UDP_PORT", "ALLEGIANCE_VR", "ALLEGIANCE_OPENXR_LOADER",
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

    /// <summary>Asked for VR by an argument or a variable, the game starts in the headset at once as it always did; only somebody who also asks
    /// for the start window gets it first.</summary>
    public bool ShowsBefore(bool vrAsked, bool switchedOff) => vrAsked ? Asked || SafeSettings : Shows(switchedOff);

    /// <summary>Whether the headset is attached when the game opens. Behind the start window it waits for Play; without it the saved switch counts
    /// as much as the argument, but not on a computer whose system has no VR here, and not in a start with safe settings.</summary>
    public bool VrAtOnce(bool asked, bool saved, bool startWindow, bool possible) => !startWindow && !SafeSettings && (asked || saved && possible);

    /// <summary>"Do not show again" does not count against somebody who asks for the window or for safe settings.</summary>
    public bool Shows(bool switchedOff) => Asked || SafeSettings || Plain && !switchedOff;
}
