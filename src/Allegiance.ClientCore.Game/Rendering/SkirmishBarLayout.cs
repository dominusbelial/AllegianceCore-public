namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the place of the skirmish line at the top of the window, a line of the port. While the player sees the view, the chat's
/// first line stands at the top in the middle (<see cref="ChatPaneLayout"/>), so the skirmish line keeps to the column left of it and breaks
/// into rows there. A page that fills the window has no chat; there it is one line across. In both cases the pages begin below
/// <see cref="Height"/>.</summary>
public static class SkirmishBarLayout
{
    public const int Left = 12;
    public const int OneRow = 30;
    /// <summary>Smaller than this the text is not made; it breaks into rows instead.</summary>
    public const float LeastScale = 0.8f;

    /// <summary>The badge for the lives reaches up to here (<see cref="HudConsoleFormat.LivesBadgeAnchor"/> is its foot); in a narrow window the rows are made smaller to end above it.</summary>
    public const int MostHeight = 60;
    public const float SmallestScale = 0.55f;

    /// <summary>The width of the text.</summary>
    public static float Room(int width, bool across) => across ? width - 2 * Left : ChatPaneLayout.Left(width) - 2 * Left;

    /// <summary>The scale at which the text stands in one row; null when it needs more.</summary>
    public static float? OneRowScale(float textWidth, int width, bool across)
    {
        float scale = textWidth <= 0f ? 1f : MathF.Min(1f, Room(width, across) / textWidth);
        return across || scale >= LeastScale ? scale : null;
    }

    public static int Height(int rows, float line) => rows <= 1 ? OneRow : (int)MathF.Ceiling(rows * line) + 8;
}
