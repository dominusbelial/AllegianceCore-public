namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HX1 — tells a measuring tool that one part of a drawing pass has just been submitted. Null in the game.</summary>
public static class PassMarks
{
    public static Action<string>? Reached { get; set; }
    internal static void Done(string part) => Reached?.Invoke(part);
}
