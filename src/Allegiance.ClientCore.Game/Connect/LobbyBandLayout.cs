namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// BR1 — the pure line-break decisions for the server browser's three long
/// lines: the sort-header bar, the bottom key-hint footer and the
/// password/remember line. Same pattern as <see cref="ConnectScreenLayout"/>
/// and GD1's <c>DetailsPanel</c>: pure geometry over a per-glyph advance
/// width (the small HUD font is monospace — one advance per character), so
/// the wrap is unit-testable without a graphics device and identical in both
/// HUD styles and on the desktop and connect screens.
///
/// <para><b>The rule.</b> When a line fits, nothing changes: the single line
/// is byte-identical to the pre-BR1 string and every position is the pre-BR1
/// one (at 1920x1080 that is always the case). When it does not fit, the line
/// breaks BETWEEN two hints, never inside one, onto a second line; the bottom
/// band grows upwards (the bottom line keeps its anchor, the extra line goes
/// above it) so <see cref="ConnectScreenLayout.DetailsBandTop"/> can still end
/// the GAME DETAILS panel above it. If two lines are not enough, the least
/// important hints are left out first — see the drop orders below — but the
/// key hints the player must keep (ENTER, F, I, ESC on the default footer)
/// never are. Text is never made smaller.</para>
///
/// <para><b>Drop orders (chosen, and written down here).</b>
/// <list type="bullet">
/// <item>Default footer — keep: ENTER join, F find, I details, ESC (the brief's
/// set). Drop least-important-first: R refresh, C reset, ARROWS+SPACE sort,
/// P player, L filters, UP/DOWN. Rationale: refresh/reset/sort are conveniences
/// (the list re-appears on refresh, the sort can be re-applied from the header);
/// find/filter/details are the browser's primary actions; UP/DOWN navigation
/// stays as long as it fits.</item>
/// <item>Filter footer — keep: ENTER join, ESC clear. Drop: UP/DOWN select,
/// then BACKSPACE delete, then TYPE to filter (the filter box itself still
/// shows what was typed).</item>
/// <item>Connect footer — keep: TAP a row or BUTTON, A/CONNECT join, B back.
/// Drop: X EDIT, then Y ADD. (The line fits at every tested size; the order
/// only matters for a pathological window.)</item>
/// <item>Header — the cells are data and are kept; drop least-important-first:
/// the "(LEFT/RIGHT choose, SPACE sort)" suffix, then the right-hand cells
/// (SETTINGS, CORE, SERVER, ...). The second header line is only drawn when
/// the filter/find line (y=122) is free — with it active the header stays on
/// one line and drops instead, so the two can never overprint.</item>
/// </list></para>
/// </summary>
public static class LobbyBandLayout
{
    /// <summary>The header bar's left edge (Game1.Session.cs DrawLobby draws
    /// it at x=56, the rows' text edge).</summary>
    public const float HeaderX = 56f;

    /// <summary>Side margin a wrapped line keeps inside the window.</summary>
    public const float SideMargin = 20f;

    /// <summary>The pre-BR1 anchors of the bottom band (desktop): the key
    /// hints' bottom line at h-40, the password line at h-66, the password
    /// requirement line at h-96 — Game1.Session.cs DrawLobby, pre-BR1.</summary>
    public const float DesktopFooterInset = 40f;
    public const float PasswordInset = 66f;
    public const float RequirementInset = 96f;

    /// <summary>The pixel gap between the password edit segment and the
    /// remember segment on the shared line (pre-BR1: +40 px after the edit
    /// segment's measured width).</summary>
    public const float PasswordSegmentGap = 40f;

    /// <summary>BR2 — the orange "missing pack" sentence's clearances: its
    /// block ends <see cref="TermsBandGap"/> px above the band's top, and
    /// (the pre-BR1 anchors, Game1.Session.cs DrawLobby) at h-76, or h-102
    /// when the requirement line shares the band.</summary>
    public const float TermsBandGap = 6f;
    public const float TermsDesktopInset = 76f;
    /// <summary>The dark box behind the sentence reaches this far above and below its text.</summary>
    public const float TermsPadding = 4f;
    public const float TermsRequirementInset = 102f;

    /// <summary>The indent a wrapped panel line's continuation falls back to
    /// when the value column is too deep for the longest word: the same
    /// 2-space indent the ADDRESS value takes on its own line (BR1).</summary>
    public const int WrappedValueMinIndent = 2;

    /// <summary>The password line starts at x=40 and keeps 40 px on the
    /// right, so the two segments share w-80 px.</summary>
    public const float PasswordLeft = 40f;

    /// <summary>Two lines is the whole budget: a line that needs a third
    /// drops hints instead (the brief: "if two lines are not enough, leave
    /// out the least important hints first").</summary>
    public const int MaxLines = 2;

    /// <summary>The header bar's trailing instruction (part of
    /// <see cref="LobbyGameSort.HeaderText"/>).</summary>
    public const string HeaderSuffix = "(LEFT/RIGHT choose, SPACE sort)";

    /// <summary>The footer's hint list, in draw order, for the three variants
    /// Game1.Session.cs DrawLobby composes. Joining a variant's hints with
    /// three spaces reproduces the pre-BR1 footer string byte-for-byte.</summary>
    public static IReadOnlyList<string> FooterHints(bool connect, bool filterActive)
        => connect
            ? ["TAP a row or BUTTON", "A/CONNECT join", "Y ADD", "X EDIT", "B back"]
            : filterActive
                ? ["TYPE to filter", "BACKSPACE delete", "UP/DOWN select", "ENTER join", "ESC clear"]
                : ["UP/DOWN", "ENTER join", "F find", "L filters", "P player", "I details",
                   "C reset", "ARROWS+SPACE sort", "R refresh", "ESC back"];

    /// <summary>The hints that may be dropped, least important first (see the
    /// class summary for the rationale). Never contains a kept hint.</summary>
    internal static IReadOnlyList<string> FooterDroppable(bool connect, bool filterActive)
        => connect
            ? ["X EDIT", "Y ADD"]
            : filterActive
                ? ["UP/DOWN select", "BACKSPACE delete", "TYPE to filter"]
                : ["R refresh", "C reset", "ARROWS+SPACE sort", "P player", "L filters", "UP/DOWN"];

    /// <summary>
    /// BR1 — the key-hint footer wrapped to at most <see cref="MaxLines"/>
    /// lines, each hint whole. One line while the hints fit (byte-identical to
    /// the pre-BR1 footer); otherwise greedy-break between hints; otherwise
    /// drop in <see cref="FooterDroppable"/> order. Every line is at most
    /// <c>viewportWidth - 2*SideMargin</c> wide.
    /// </summary>
    public static IReadOnlyList<string> WrapFooter(bool connect, bool filterActive,
        float charWidth, float viewportWidth)
    {
        var hints = FooterHints(connect, filterActive).ToList();
        var seps = Enumerable.Repeat(3, hints.Count).ToList();   // three spaces between hints
        seps[0] = 0;
        float maxWidth = viewportWidth - 2f * SideMargin;

        var groups = Group(hints, seps, charWidth, maxWidth);
        foreach (string victim in FooterDroppable(connect, filterActive))
        {
            if (groups.Count <= MaxLines) break;
            int at = hints.IndexOf(victim);
            if (at < 0) continue;
            hints.RemoveAt(at);
            seps.RemoveAt(at);
            if (seps.Count > 0) seps[0] = 0;
            groups = Group(hints, seps, charWidth, maxWidth);
        }
        return Join(groups, hints, seps);
    }

    /// <summary>
    /// BR1 — the sort-header bar wrapped to at most two lines (one while
    /// <paramref name="allowSecondLine"/> is false — the filter/find line owns
    /// y=122 then), each cell and the suffix whole. Joining all hints on one
    /// line reproduces <see cref="LobbyGameSort.HeaderText"/> byte-for-byte
    /// (cells joined with one space, the suffix after three). When even one
    /// line is too many, the suffix drops first, then the right-hand cells.
    /// </summary>
    public static IReadOnlyList<string> WrapHeader(IReadOnlyList<string> cells, float charWidth,
        float viewportWidth, bool allowSecondLine)
    {
        var hints = cells.ToList();
        hints.Add(HeaderSuffix);
        // Separators travel with their hint: one space between cells, three
        // before the suffix; the first hint's is unused (it starts a line).
        var seps = Enumerable.Repeat(1, hints.Count).ToList();
        seps[^1] = 3;
        seps[0] = 0;
        float maxWidth = viewportWidth - HeaderX - SideMargin;
        int maxLines = allowSecondLine ? MaxLines : 1;

        var groups = Group(hints, seps, charWidth, maxWidth);
        // Drop order: the suffix, then the cells from the right.
        var dropOrder = new List<int> { hints.Count - 1 };
        for (int c = cells.Count - 1; c >= 0; c--) dropOrder.Add(c);
        foreach (int victim in dropOrder)
        {
            if (groups.Count <= maxLines || victim < 0 || victim >= hints.Count) break;
            hints.RemoveAt(victim);
            seps.RemoveAt(victim);
            if (seps.Count > 0) seps[0] = 0;
            groups = Group(hints, seps, charWidth, maxWidth);
        }
        return Join(groups, hints, seps);
    }

    /// <summary>
    /// BR1 — the whole bottom band: the footer lines (top-to-bottom, the last
    /// one at its pre-BR1 anchor), the password edit + remember segments (one
    /// line while they fit; the remember line wrapped ABOVE the edit line when
    /// they do not, so the edit line keeps its exact pre-BR1 position), the
    /// requirement line's y (NaN when the game needs no password) and the
    /// band's top — the highest y any band line is painted at, which is what
    /// <see cref="ConnectScreenLayout.DetailsBandTop"/> must end the GAME
    /// DETAILS panel above once the band has grown.
    /// </summary>
    public static LobbyBand Layout(float viewportWidth, float viewportHeight,
        float charWidth, float lineSpacing, bool connect, bool passwordRequired, bool filterActive,
        string passwordEdit, string passwordRemember)
    {
        var footerLines = WrapFooter(connect, filterActive, charWidth, viewportWidth);

        // The footer's bottom line keeps its pre-BR1 anchor: desktop h-40,
        // connect above the bottom safe-area inset (P500). Extra lines grow
        // upwards from it.
        float footerBottom = connect
            ? viewportHeight - ConnectScreenLayout.SafeBottom(viewportHeight) + 6f
            : viewportHeight - DesktopFooterInset;
        float footerTop = footerBottom - (footerLines.Count - 1) * lineSpacing;

        // The password band: the edit line keeps h-66; the remember segment
        // shares its line while edit + 40 px gap + remember fit in w-80, and
        // otherwise takes the line ABOVE. When the wrapped footer reaches the
        // edit line's slot, the whole password line lifts to clear it.
        bool rememberWrapped =
            passwordEdit.Length * charWidth + PasswordSegmentGap
            + passwordRemember.Length * charWidth > viewportWidth - 2f * PasswordLeft;
        float passwordBottom = viewportHeight - PasswordInset;
        if (footerLines.Count > 1)
            passwordBottom = Math.Min(passwordBottom, footerTop - lineSpacing);
        // BR2/BR3 — on the connect screen the block ends directly above the
        // action-button row, which never moves; the requirement line, the
        // orange sentence, the details panel and the server list stack above
        // it in turn through Top.
        if (connect)
            passwordBottom = Math.Min(passwordBottom, ConnectScreenLayout.ButtonsTop(viewportHeight) - lineSpacing);
        float passwordTop = passwordBottom - (rememberWrapped ? lineSpacing : 0f);

        float requirementY = float.NaN;
        if (passwordRequired)
            requirementY = Math.Min(viewportHeight - RequirementInset, passwordTop - lineSpacing);

        float top = Math.Min(footerTop, passwordTop);
        if (!float.IsNaN(requirementY)) top = Math.Min(top, requirementY);

        return new LobbyBand(footerLines, footerBottom, passwordEdit, passwordRemember,
            rememberWrapped, passwordBottom, requirementY, lineSpacing, top);
    }

    /// <summary>
    /// BR1 — the details panel's ADDRESS line: when "ADDRESS: value" is wider
    /// than the panel's inner width, the address takes a line of its own
    /// (label above, indented value below); if the value alone is still too
    /// wide it is shortened with a trailing "..." — the same ellipsis the
    /// server list's rows use (<see cref="Rendering.TeamPaneRenderer"/> Fit).
    /// Every other line is returned untouched, and a line that fits is
    /// returned byte-identical (1920x1080 unchanged).
    /// </summary>
    public static IReadOnlyList<string> FitAddressLines(IReadOnlyList<string> lines,
        float charWidth, float innerWidth)
    {
        const string Prefix = "ADDRESS: ";
        int avail = (int)(innerWidth / charWidth);   // whole characters (conservative)
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].StartsWith(Prefix, StringComparison.Ordinal)) continue;
            if (lines[i].Length <= avail) return lines;          // fits: nothing changes
            string value = lines[i][Prefix.Length..];
            string own = "  " + value;                            // its own line, indented
            if (own.Length > avail)
                own = own.Length <= 3 ? "..." : own[..(avail - 3)].TrimEnd() + "...";
            var result = new List<string>(lines.Count + 1);
            for (int k = 0; k < i; k++) result.Add(lines[k]);
            result.Add("ADDRESS:");
            result.Add(own);
            for (int k = i + 1; k < lines.Count; k++) result.Add(lines[k]);
            return result;
        }
        return lines;
    }

    /// <summary>
    /// BR2 — the bottom y of the orange "missing pack" sentence block: the
    /// higher of its pre-BR1 anchor (h-76, or h-102 with the requirement
    /// line) and <see cref="TermsBandGap"/> px above the band's top. The band's
    /// top already ends above the button row on the connect screen (BR2 lifts
    /// the password block there), so the sentence clears the buttons wherever
    /// the band does; the anchors keep the desktop path as before.
    /// </summary>
    public static float TermsBlockBottom(float viewportHeight, bool passwordRequired, float bandTop)
        => MathF.Min(viewportHeight - (passwordRequired ? TermsRequirementInset : TermsDesktopInset),
            bandTop - TermsBandGap);

    /// <summary>BR3 — the sentence's lines, cut with "..." when they would leave no room for one
    /// row of the server list above them.</summary>
    public static IReadOnlyList<string> FitTermsLines(IReadOnlyList<string> lines, float blockBottom, float lineSpacing)
    {
        float room = blockBottom - TermsPadding - (ConnectScreenLayout.ListTop + ConnectScreenLayout.RowH);
        int fits = Math.Max(1, (int)(room / lineSpacing));
        if (lines.Count <= fits) return lines;
        var cut = lines.Take(fits).ToList();
        cut[^1] = cut[^1][..Math.Max(0, cut[^1].Length - 3)].TrimEnd() + "...";
        return cut;
    }

    /// <summary>
    /// BR2 — every details-panel line that is wider than the panel wraps
    /// BETWEEN WORDS, continuation lines indented like their value (the
    /// column the value starts in — the panel's own continuation convention,
    /// "         (missing)"). The ADDRESS line keeps BR1's rule (its own
    /// line, then "..."). When the value column cannot hold the longest word,
    /// the continuation indent falls back to <see cref="WrappedValueMinIndent"/>
    /// spaces; a word wider than the panel even at that indent is shortened
    /// with a trailing "..." — the panel never shows text outside its box.
    /// Lines that fit are returned byte-identical, and a list whose lines all
    /// fit is the same instance (1920x1080 unchanged). The page count fed to
    /// <see cref="ConnectScreenLayout.DetailsPanel"/> is this list's count, so
    /// the "1-6 of 17 PageDown" indicator counts the wrapped lines.
    /// </summary>
    public static IReadOnlyList<string> WrapDetailsLines(IReadOnlyList<string> lines,
        float charWidth, float innerWidth)
    {
        var fitted = FitAddressLines(lines, charWidth, innerWidth);   // BR1 keeps its rule
        int avail = (int)(innerWidth / charWidth);
        if (avail <= 0) return fitted;
        bool wrapped = false;
        var result = new List<string>(fitted.Count);
        foreach (string line in fitted)
        {
            if (line.Length <= avail) { result.Add(line); continue; }
            wrapped = true;
            result.AddRange(WrapPanelLine(line, avail));
        }
        return wrapped ? result : fitted;
    }

    /// <summary>BR2 — one too-wide panel line, wrapped between whole words.
    /// The first line keeps the label prefix verbatim; the continuations take
    /// the value's column as their indent (or the 2-space fallback when the
    /// longest word cannot fit there).</summary>
    private static List<string> WrapPanelLine(string line, int avail)
    {
        // The value column: after the first ":" and its spaces ("GAME:    ",
        // "PASSWORD: "). A line without a colon (the "(state)" continuations)
        // keeps its leading spaces as its indent.
        int colon = line.IndexOf(':');
        int valueStart = colon < 0 ? 0 : colon + 1;
        while (valueStart < line.Length && line[valueStart] == ' ') valueStart++;
        string prefix = line[..valueStart];
        string[] words = line[valueStart..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [line];

        int indent = valueStart;
        int longest = 0;
        foreach (string word in words) longest = Math.Max(longest, word.Length);
        if (indent + longest > avail) indent = WrappedValueMinIndent;

        // First line: the prefix plus as many whole words as fit.
        var first = new System.Text.StringBuilder(prefix);
        int wi = 0;
        for (; wi < words.Length; wi++)
        {
            int add = first.Length == prefix.Length ? words[wi].Length : 1 + words[wi].Length;
            if (first.Length + add > avail) break;
            if (first.Length > prefix.Length) first.Append(' ');
            first.Append(words[wi]);
        }
        var result = new List<string> { first.ToString().TrimEnd() };

        // Continuations: whole words at the indent, each fitting avail.
        while (wi < words.Length)
        {
            var cont = new System.Text.StringBuilder();
            cont.Append(' ', indent);
            bool firstOnLine = true;
            while (wi < words.Length)
            {
                string word = words[wi];
                int room = avail - indent;
                if (word.Length > room)
                    word = room <= 3 ? "..." : word[..(room - 3)].TrimEnd() + "...";
                int add = firstOnLine ? word.Length : 1 + word.Length;
                if (!firstOnLine && cont.Length + add > avail) break;
                if (!firstOnLine) cont.Append(' ');
                cont.Append(word);
                firstOnLine = false;
                wi++;
            }
            result.Add(cont.ToString());
        }
        return result;
    }

    /// <summary>Greedy pack: hints keep their order, a hint never splits; a
    /// line holds as many whole hints as fit in <c>maxWidth / charWidth</c>
    /// characters (separators included). Returns groups of hint indexes.</summary>
    private static List<List<int>> Group(IReadOnlyList<string> hints, IReadOnlyList<int> seps,
        float charWidth, float maxWidth)
    {
        int avail = (int)(maxWidth / charWidth);
        var groups = new List<List<int>>();
        var current = new List<int>();
        int used = 0;
        for (int i = 0; i < hints.Count; i++)
        {
            int cost = current.Count == 0 ? hints[i].Length : seps[i] + hints[i].Length;
            if (current.Count > 0 && used + cost > avail)
            {
                groups.Add(current);
                current = new List<int>();
                used = 0;
                cost = hints[i].Length;
            }
            current.Add(i);
            used += cost;
        }
        if (current.Count > 0) groups.Add(current);
        return groups;
    }

    /// <summary>Rebuild the wrapped lines from the groups: the first hint of a
    /// line loses its leading separator, every later hint keeps it, so the
    /// single-group result is the original string byte-for-byte.</summary>
    private static List<string> Join(List<List<int>> groups, IReadOnlyList<string> hints,
        IReadOnlyList<int> seps)
    {
        var lines = new List<string>(groups.Count);
        foreach (var group in groups)
        {
            var text = new System.Text.StringBuilder();
            for (int j = 0; j < group.Count; j++)
            {
                if (j > 0) text.Append(' ', seps[group[j]]);
                text.Append(hints[group[j]]);
            }
            lines.Add(text.ToString());
        }
        return lines;
    }
}

/// <summary>
/// BR1 — the server browser's bottom band as laid out by
/// <see cref="LobbyBandLayout.Layout"/>: see that method for the rules.
/// </summary>
/// <param name="FooterLines">The key hints, top-to-bottom (one while they
/// fit).</param>
/// <param name="FooterBottomY">The y of the LAST footer line — its pre-BR1
/// anchor.</param>
/// <param name="PasswordEdit">The edit segment ("TAB game password: ...").</param>
/// <param name="PasswordRemember">The remember segment ("F8 remember ...").</param>
/// <param name="RememberWrapped">True when the remember segment took the line
/// above the edit one.</param>
/// <param name="PasswordBottomY">The y of the edit line (h-66 unless the
/// wrapped footer lifted it).</param>
/// <param name="RequirementY">The requirement line's y, or NaN when the
/// selected game needs no password.</param>
/// <param name="LineSpacing">The font's line spacing the layout used.</param>
/// <param name="Top">The band's top: the highest y any band line is painted
/// at.</param>
public readonly record struct LobbyBand(
    IReadOnlyList<string> FooterLines,
    float FooterBottomY,
    string PasswordEdit,
    string PasswordRemember,
    bool RememberWrapped,
    float PasswordBottomY,
    float RequirementY,
    float LineSpacing,
    float Top)
{
    /// <summary>The y of footer line <paramref name="i"/> (0 = topmost).</summary>
    public float FooterLineY(int i) => FooterBottomY - (FooterLines.Count - 1 - i) * LineSpacing;

    /// <summary>The y of the remember segment's line.</summary>
    public float RememberLineY => PasswordBottomY - (RememberWrapped ? LineSpacing : 0f);

    /// <summary>The topmost footer line's y.</summary>
    public float FooterTopY => FooterBottomY - (FooterLines.Count - 1) * LineSpacing;
}