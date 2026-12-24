namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// P500 — a pure integer-free rectangle used for the connect screen's touch
/// hit-testing and button/row layout. Kept in the shared library and free of
/// MonoGame dependencies so the geometry is unit-testable without a graphics
/// device (the Draw path and the touch path both derive from these same
/// rects, so what you tap is what you draw).
/// </summary>
public readonly record struct FRect(float X, float Y, float W, float H)
{
    public bool Contains(float px, float py)
        => px >= X && py >= Y && px <= X + W && py <= Y + H;

    public float CenterX => X + W / 2f;
    public float CenterY => Y + H / 2f;
}

/// <summary>
/// P500 — the connect-screen layout: row rectangles for the server list and a
/// bottom action-button row (CONNECT / ADD / EDIT / DEL / NAME / LOBBY). Pure
/// geometry — the same constants feed both the SpriteBatch Draw path and the
/// TouchPanel hit-test, so a tap lands exactly where the button is drawn.
/// </summary>
public static class ConnectScreenLayout
{
    public const float RowH = 30f;
    // Leave a full text line below the browser's banner at y=146, including
    // when an error or unavailable-team message accompanies visible rows.
    public const float ListTop = 174f;
    public const float RowX = 50f;
    public const float RowWidthFactor = 0.7f;

    public enum Button { Connect, Add, Edit, Delete, Name, Lobby }

    /// <summary>
    /// P500 — bottom safe-area inset. Empirically measured on the Android head:
    /// content drawn below ~94% of the viewport height is clipped off the
    /// visible screen (the bottom ~6% — the system gesture/nav inset MonoGame
    /// Android does not present into). The connect-screen buttons and footer
    /// anchor above this inset so they are actually visible and tappable.
    /// </summary>
    public static float SafeBottom(float viewportHeight)
        => Math.Max(64f, viewportHeight * 0.084f);

    public static readonly (Button Kind, string Label)[] ButtonDefs =
    {
        (Button.Connect, "CONNECT"),
        (Button.Add, "ADD"),
        (Button.Edit, "EDIT"),
        (Button.Delete, "DEL"),
        (Button.Name, "NAME"),
        (Button.Lobby, "LOBBY"),
    };

    /// <summary>BR3 — the part of the server list on the screen: rows
    /// <see cref="First"/> up to First + <see cref="Rows"/>, ending at x <see cref="Right"/>.
    /// The drawing and the tap both read it, so a tap hits the row drawn there.</summary>
    public readonly record struct ListWindow(int First, int Rows, int Total, float Right)
    {
        /// <summary>"4-6 of 9", or null when every row is shown.</summary>
        public string? Note => Rows >= Total ? null
            : Rows == 1 ? $"{First + 1} of {Total}" : $"{First + 1}-{First + Rows} of {Total}";

        public FRect RowRect(int index) => new(RowX, ListTop + (index - First) * RowH, Right - RowX, RowH);

        /// <summary>The row at a point, or -1.</summary>
        public int RowAt(float x, float y)
        {
            for (int i = First; i < First + Rows; i++)
                if (RowRect(i).Contains(x, y)) return i;
            return -1;
        }
    }

    /// <summary>BR3 — the rows that fit above <paramref name="bottom"/> (at least one). The list
    /// moves from <paramref name="previousFirst"/> only as far as the selected row needs.</summary>
    public static ListWindow Window(int total, int selected, int previousFirst, float bottom, float right)
    {
        if (total == 0) return new ListWindow(0, 0, 0, right);
        int rows = Math.Min(total, Math.Max(1, (int)((bottom - ListTop) / RowH)));
        int first = Math.Clamp(previousFirst, Math.Max(0, selected - rows + 1), Math.Max(0, selected));
        return new ListWindow(Math.Clamp(first, 0, total - rows), rows, total, right);
    }

    /// <summary>
    /// GD1 — the top of the connect screen's bottom band: the highest y any
    /// footer element is painted at — the action-button row and the key-hints
    /// footer on the connect screen, the password edit line, and the password
    /// requirement line when the selected game asks for one. The GAME DETAILS
    /// popup must end above this line so it never covers the footer (the
    /// 800x480 bug: the panel's lower lines ran over the password line and the
    /// key hints and fell off the window). The MA-042 terms sentence is NOT
    /// part of the band: it is routed to the LEFT of the details panel
    /// (Game1.Session.cs DrawLobby, "right = ... detailsPanel.X - 10"), so it
    /// can never overlap the panel horizontally.
    /// <para>BR1 — when the bottom band wrapped (the key hints or the password
    /// line took a second line), the band grew upwards and
    /// <see cref="LobbyBandLayout.Layout"/> measured its new top; pass it as
    /// <paramref name="grownBandTop"/> and the panel ends above the grown top
    /// too. Null (the default) keeps the pre-BR1 geometry exactly.</para>
    /// </summary>
    public static float DetailsBandTop(float viewportHeight, bool connect, bool passwordRequired,
        float? grownBandTop = null)
    {
        float top = viewportHeight - 66f;                                     // the password/edit line
        if (passwordRequired) top = Math.Min(top, viewportHeight - 96f);      // the requirement line
        if (connect)
        {
            top = Math.Min(top, viewportHeight - SafeBottom(viewportHeight) - 40f);  // the button row
            top = Math.Min(top, viewportHeight - SafeBottom(viewportHeight) + 6f);   // the footer text
        }
        else
        {
            top = Math.Min(top, viewportHeight - 40f);                        // the key-hints footer
        }
        if (grownBandTop is { } grown) top = Math.Min(top, grown);            // BR1 — the wrapped band
        return top;
    }

    /// <summary>GD1 — the details popup's rectangle plus the window of lines
    /// it shows. The panel keeps its pre-GD1 size and position while every
    /// line fits above <see cref="DetailsBandTop"/> (at 1920x1080 that is
    /// always the case, so the picture is unchanged); when the lines do not
    /// fit, the last body line becomes the "there is more" indicator and the
    /// body pages with <paramref name="scroll"/> (PageUp/PageDown) instead of
    /// running over the footer or off the window. No line is dropped silently.
    /// </summary>
    public static DetailsPanelLayout DetailsPanel(float viewportWidth, float viewportHeight,
        int lineCount, float lineSpacing, bool connect, bool passwordRequired, int scroll,
        float? grownBandTop = null)
    {
        float bw = MathF.Min(400f, viewportWidth * 0.34f);
        float bx = viewportWidth - bw - 40f;
        float bandTop = DetailsBandTop(viewportHeight, connect, passwordRequired, grownBandTop);
        // The body geometry the draw path uses: a 30px title band above the
        // first line (drawn at +8) and a 12px pad below the last line.
        int capacity = Math.Max(0, (int)((bandTop - ListTop - 42f) / lineSpacing));
        int first = 0;
        int visible = lineCount;
        bool moreAbove = false, moreBelow = false;
        if (lineCount > capacity)
        {
            // Page inside the panel: reserve the last body line for the
            // indicator, but always show at least one content line.
            visible = Math.Max(1, capacity - 1);
            int maxScroll = Math.Max(0, lineCount - visible);
            first = Math.Clamp(scroll, 0, maxScroll);
            moreAbove = first > 0;
            moreBelow = first < maxScroll;
        }
        int painted = visible + (moreAbove || moreBelow ? 1 : 0);
        float bh = 30f + painted * lineSpacing + 12f;
        return new DetailsPanelLayout(new FRect(bx, ListTop, bw, bh), first, visible, lineCount, moreAbove, moreBelow);
    }

    /// <summary>GD1 — the details popup layout: the panel rectangle (from
    /// <see cref="ListTop"/>), the first line shown, how many content lines
    /// fit, the total, and whether more lines exist above/below the window.</summary>
    public readonly record struct DetailsPanelLayout(
        FRect Rect, int FirstLine, int VisibleLines, int TotalLines, bool MoreAbove, bool MoreBelow)
    {
        /// <summary>The empty layout (no popup open).</summary>
        public static readonly DetailsPanelLayout None = default;

        /// <summary>The number of body lines painted: the content window plus
        /// the "there is more" indicator when the panel pages.</summary>
        public int PaintedLines => VisibleLines + (MoreAbove || MoreBelow ? 1 : 0);
    }

    /// <summary>
    /// Compute the bottom action-button row, centred horizontally, each button
    /// sized from its label length (a font-independent approximation so the
    /// geometry is stable and testable). Anchored above the bottom safe-area
    /// inset (see <see cref="SafeBottom"/>) so the row is visible/tappable on
    /// Android, where the bottom ~6% of the viewport is clipped.
    /// </summary>
    /// <summary>
    /// P759 — the abort destination for a failed join, the pure half of native
    /// <c>OnLogonGameServerFailed(false, reason)</c> (<c>introscreen.cpp:1667-1699</c>):
    /// back to the intro find-server flow, back to the lobby browser, or exit
    /// (the unchanged direct-connect path).
    /// </summary>
    public enum ConnectAbortDestination { Intro, Lobby, Exit }

    /// <summary>Resolve the abort destination from the two origin flags
    /// (<c>_returnToIntroOnFailure</c> wins, then <c>_returnToLobbyOnFailure</c>).</summary>
    public static ConnectAbortDestination AbortDestination(bool returnToIntro, bool returnToLobby)
        => returnToIntro ? ConnectAbortDestination.Intro
            : returnToLobby ? ConnectAbortDestination.Lobby
            : ConnectAbortDestination.Exit;

    /// <summary>BR2 — the action-button row's height and top y, as pure
    /// functions so the bottom band can end above the row without moving the
    /// row (the connect screen's 800x480 bug: the password line at h-66 lay
    /// on the button row). <see cref="ComputeButtons"/> derives the row from
    /// these, so what the band clears is what gets drawn.</summary>
    public const float ButtonRowHeight = 40f;

    public static float ButtonsTop(float viewportHeight)
        => viewportHeight - SafeBottom(viewportHeight) - ButtonRowHeight;

    public static IReadOnlyList<(Button Kind, FRect Rect)> ComputeButtons(float viewportWidth, float viewportHeight)
    {
        const float gap = 10f;
        const float btnH = ButtonRowHeight;
        const float minW = 74f;
        float y = ButtonsTop(viewportHeight);

        var widths = new float[ButtonDefs.Length];
        float total = 0f;
        for (int i = 0; i < ButtonDefs.Length; i++)
        {
            // ~13px/char bitmap-font estimate + padding; floor at minW.
            widths[i] = Math.Max(minW, ButtonDefs[i].Label.Length * 13f + 22f);
            total += widths[i];
        }
        total += gap * (ButtonDefs.Length - 1);
        float x = (viewportWidth - total) / 2f;

        var result = new List<(Button, FRect)>(ButtonDefs.Length);
        for (int i = 0; i < ButtonDefs.Length; i++)
        {
            result.Add((ButtonDefs[i].Kind, new FRect(x, y, widths[i], btnH)));
            x += widths[i] + gap;
        }
        return result;
    }
}
