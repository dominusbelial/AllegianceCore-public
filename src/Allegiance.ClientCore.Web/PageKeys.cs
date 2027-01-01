using System.Runtime.InteropServices.JavaScript;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.Web;

/// <summary>What the page's own buttons (wwwroot/keys.js) ask the game.</summary>
internal static partial class PageKeys
{
    /// <summary>The player is in a battle: closing the page by accident (Ctrl+W beside the thrust key) deserves a question.</summary>
    public static Func<bool> InBattle { get; set; } = () => false;

    /// <summary>The key an action has now, as "Control+Shift+F3" with the framework's key names; empty when it has none.</summary>
    [JSExport]
    internal static string KeyOf(string action)
    {
        var binding = KeyBindingStore.Instance.Map.BindingOf(action);
        if (binding.Key == Microsoft.Xna.Framework.Input.Keys.None) return "";
        string modifiers = "";
        foreach (var m in new[] { InputModifiers.Control, InputModifiers.Shift, InputModifiers.Alt })
            if ((binding.Modifiers & m) != 0) modifiers += m + "+";
        return modifiers + binding.Key;
    }

    public static Action WatchBattle { get; set; } = () => { };

    [JSExport]
    internal static void Watch() => WatchBattle();

    public static Func<bool> Watching { get; set; } = () => false;

    [JSExport]
    internal static bool IsWatching() => Watching();

    public static Func<string> LoadingLine { get; set; } = () => "";

    [JSExport]
    internal static string Loading() => LoadingLine();

    [JSExport]
    internal static bool MayNotClose() => InBattle();
}
