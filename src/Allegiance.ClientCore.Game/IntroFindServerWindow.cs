using Allegiance.ClientCore.MonoGame.Discovery;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// VP3 — the Find Server list's drawn window and the server its cursor is on.
///
/// <para><b>Why a window.</b> The screen drew every found server from y 120 in
/// steps of 26 (`Game1.IntroScreen.cs` <c>DrawIntroFindServer</c>), so a long
/// list ran off the bottom and over the password line and the hint. Native never
/// did: its list is a <c>ListPane</c> (<c>WinTrek/introscreen.cpp:715</c>, set at
/// <c>:798-801</c>) that scrolls inside its frame, and the pane keeps the
/// selected item inside the visible part
/// (<c>effect/listpane.cpp:412-450</c> <c>VerifyScrollPos</c>: the selection is
/// moved to the window's bottom when it is below it, to its top when it is
/// above). This is the same clamp the challenge list and VP1's options pages use
/// (<c>ChallengeScreenModel.Window</c>, <c>OptionsMenuModel.Scroll</c>).</para>
///
/// <para><b>Why a key, not a number.</b> The list is rebuilt and sorted on every
/// display pass (<see cref="IntroFindServerList.FilterAndSort"/>), and the scan
/// adds servers while the screen is open, so a plain index points at whatever
/// row happens to sit there now. Native keeps the selection because it updates
/// its items in place instead of copying the list
/// (<c>WinTrek/introscreen.cpp:935-967</c>: "we have to maintain some degree of
/// consistancy to make sure scrolling an selection work"), matching an old item
/// to a new one by session GUID (<c>:950-951</c>). The port has no GUID; its
/// de-duplication identity is <see cref="DiscoveredServer.HostPort"/>
/// (<see cref="IntroFindServerList.FilterAndSort"/>), so the same key is what the
/// cursor follows. When that server is gone the cursor stays at the same place in
/// the new list (the neighbour that took its row), clamped into range — the row
/// native's pane lands on when the removed item's slot is reused.</para>
///
/// <para><b>Bottom of the screen.</b> Rows must stop above the fixed bottom block:
/// the password edit line with its character count at <c>h - 74</c>, the
/// <c>F8 remember</c> checkbox line at <c>h - 52</c> and the hint at
/// <c>h - 26</c> (<c>Game1.IntroScreen.cs</c> <c>DrawIntroFindServer</c>). When the
/// selected server advertises a password, the requirement line draws above the
/// edit line at <c>h - 104</c> and the rows must clear that instead. A list that
/// fits keeps the old pixels exactly: first row y 120, step 26, no sign.</para>
///
/// Pure (no graphics types), so a headless test can call it.
/// </summary>
public sealed class IntroFindServerWindow
{
    /// <summary>The first row and the step the screen has always drawn with.</summary>
    public const float FirstRowY = 120f, RowStep = 26f;

    /// <summary>A row's selection band: y - 3, 20 tall, x 40 .. width - 40
    /// (the rectangle <c>DrawIntroFindServer</c> paints behind the selected row).</summary>
    public const float BandTop = -3f, BandHeight = 20f, Margin = 40f;

    /// <summary>The bottom block's lines, measured down from the window's height:
    /// the password edit line, the requirement line above it.</summary>
    public const float PasswordLineTop = 74f, RequirementLineTop = 104f;

    /// <summary>The gap kept between the last row and the first bottom line.</summary>
    public const float BottomGap = 4f;

    /// <summary>The sign sits this far under the last drawn row (VP1 puts its
    /// "more" line 2 px below the rows, <c>Game1.OptionsMenu.cs</c>).</summary>
    public const float SignLead = 2f;

    /// <summary>One list's drawn window. <see cref="Scrolls"/> false means every
    /// row is drawn at the old geometry; true means only
    /// [<see cref="First"/>, <see cref="First"/> + <see cref="Count"/>) is drawn and
    /// the sign goes at <see cref="SignY"/>. <see cref="Selected"/> is the index of
    /// the cursor's server in the list this window was taken from.</summary>
    public readonly record struct Window(
        float FirstY, float RowStep, int First, int Count, int Selected,
        float SignY, bool MoreAbove, bool MoreBelow, bool Scrolls);

    /// <summary>The server the cursor is on: its <see cref="DiscoveredServer.HostPort"/>,
    /// the key the list de-duplicates by. Null before any server has been shown.</summary>
    public string? SelectedKey { get; private set; }

    /// <summary>The cursor's row in the list last passed to <see cref="Follow"/>
    /// or <see cref="Scroll"/>.</summary>
    public int Selected { get; private set; }

    private int _first;

    /// <summary>A row's band, for drawing and for the sign's own line.</summary>
    public static IntroRect Band(float rowY, float width) => new(Margin, rowY + BandTop, width - 2f * Margin, BandHeight);

    /// <summary>The lowest y a row's band may reach: just above the requirement
    /// line when the selected server advertises a password, else just above the
    /// password edit line. <paramref name="extraRoom"/> is the height of anything
    /// else drawn above those lines and growing upward — the ruleset warning and
    /// the join refusal line — which the rows must clear too.</summary>
    public static float RowsBottom(float height, bool requirementLine, float extraRoom = 0f)
        => height - (requirementLine ? RequirementLineTop : PasswordLineTop) - BottomGap - MathF.Max(0f, extraRoom);

    /// <summary>How many rows fit above the bottom block at this height. 0 means
    /// even one row would touch the lines.</summary>
    public static int Capacity(float height, bool requirementLine, float extraRoom = 0f)
    {
        float room = RowsBottom(height, requirementLine, extraRoom) - (FirstRowY + BandTop + BandHeight);
        return room < 0f ? 0 : (int)MathF.Floor(room / RowStep) + 1;
    }

    /// <summary>The sign under the rows: the options pages' own wording.</summary>
    public static string Sign(bool moreAbove, bool moreBelow)
        => (moreAbove ? "^ more above" : "")
           + (moreAbove && moreBelow ? "   " : "")
           + (moreBelow ? "v more below" : "");

    /// <summary>The screen opens on a fresh scan: no server chosen yet.</summary>
    public void Reset()
    {
        SelectedKey = null;
        Selected = 0;
        _first = 0;
    }

    /// <summary>Follow the chosen server through a changed list: the same key is
    /// kept wherever it moved to; a vanished server leaves the cursor on the row
    /// that took its place (clamped into the list); with nothing chosen yet the
    /// first row is taken.</summary>
    public void Follow(IReadOnlyList<DiscoveredServer> list)
    {
        int count = list.Count;
        if (count == 0)
        {
            SelectedKey = null;
            Selected = 0;
            return;
        }
        if (SelectedKey is { } key)
        {
            for (int i = 0; i < count; i++)
                if (string.Equals(list[i].HostPort, key, StringComparison.OrdinalIgnoreCase))
                {
                    Selected = i;
                    return;
                }
        }
        Selected = Math.Clamp(Selected, 0, count - 1);
        SelectedKey = list[Selected].HostPort;
    }

    /// <summary>Up/down: wraps at both ends as the screen always did, then follows
    /// the new server by key.</summary>
    public void Move(IReadOnlyList<DiscoveredServer> list, int delta)
    {
        Follow(list);
        if (list.Count == 0) return;
        Selected = ((Selected + delta) % list.Count + list.Count) % list.Count;
        SelectedKey = list[Selected].HostPort;
    }

    /// <summary>Put the cursor on one row. The screen has no pointer path (VP3
    /// found no click on this list, so none was added); this is what a pointer
    /// would call, and what the tests use to place the cursor.</summary>
    public void Select(IReadOnlyList<DiscoveredServer> list, int index)
    {
        if (list.Count == 0) return;
        Selected = Math.Clamp(index, 0, list.Count - 1);
        SelectedKey = list[Selected].HostPort;
    }

    /// <summary>The server the cursor is on, following a changed list first.</summary>
    public DiscoveredServer? Server(IReadOnlyList<DiscoveredServer> list)
    {
        Follow(list);
        return list.Count == 0 ? null : list[Selected];
    }

    /// <summary>The rows to draw at this height, with the cursor's server inside
    /// them. The window only moves when it has to (the clamp above), so the list
    /// does not jump under the player between frames.
    /// <paramref name="extraRoom"/> is the room something else takes above the
    /// fixed bottom lines (see <see cref="RowsBottom"/>).</summary>
    public Window Scroll(IReadOnlyList<DiscoveredServer> list, float height, bool requirementLine, float extraRoom = 0f)
    {
        Follow(list);
        int count = list.Count;
        int capacity = Capacity(height, requirementLine, extraRoom);
        // One row slot goes to the "there is more" sign when the list scrolls, so
        // the sign never lands on the password line.
        bool fits = count <= capacity && capacity > 0;
        int visible = fits ? capacity : Math.Max(1, capacity - 1);
        if (fits)
        {
            _first = 0;
            return new Window(FirstRowY, RowStep, 0, count, Selected,
                FirstRowY + count * RowStep + SignLead, false, false, false);
        }
        _first = Math.Clamp(_first, Math.Max(0, Selected - visible + 1), Selected);
        _first = Math.Clamp(_first, 0, Math.Max(0, count - visible));
        int shown = Math.Min(visible, count - _first);
        float signY = FirstRowY + shown * RowStep + SignLead;
        return new Window(FirstRowY, RowStep, _first, shown, Selected, signY,
            _first > 0, _first + shown < count, true);
    }
}
