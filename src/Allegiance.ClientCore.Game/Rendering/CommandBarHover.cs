namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// CB2 — the name of the order under the mouse, as the bar's blue pill shows it. A port of native
/// <c>HoverPaneColumns</c> and its <c>HoverSite</c> (effect/efpane.cpp:692-711,821-880), which wrap
/// the verb bar and nothing else (dialog.mdl:84): the recipients and the wing button have no name
/// there. It never asks whether a verb is enabled, so a grey one shows its name too.
/// </summary>
public sealed class CommandBarHover
{
    // dialog.mdl:55-66 (the SwitchString over hoverSite). 0 is no text.
    private static readonly string[] Names =
        ["", "Attack", "Capture", "Defend", "Pickup", "Goto", "Repair", "Join", "Mine", "Build"];

    /// <summary>The pill's text box in the panel: 126 px wide and one 13 px line, centred, at
    /// (72,73) (dialog.mdl:68-77,85).</summary>
    public const int TextLeft = 72, TextTop = 73, TextWidth = 126, TextHeight = 13;

    private int _id = 1;      // m_id starts as the pane's first id
    private bool _inside;

    /// <summary>The id the pill shows: 0 or a CommandID.</summary>
    public int Shown { get; private set; }

    public string Text => Names[Shown];

    /// <summary>One frame of the mouse over the verb bar. <paramref name="x"/> is local to it.
    /// While a verb is held down the text follows the mouse's column wherever its height, and a
    /// button let go beside the bar leaves the text standing until the mouse next enters and
    /// leaves: the pane has forgotten the mouse by then and is told of no leaving
    /// (engine/pane.cpp:685-727).</summary>
    public void Step(int x, bool inside, bool held)
    {
        if (held) { _inside = inside; Move(x); return; }
        if (inside)
        {
            if (!_inside) Shown = _id;
            Move(x);
        }
        else if (_inside) Shown = 0;
        _inside = inside;
    }

    /// <summary>The bar went away.</summary>
    public void Reset() { _inside = false; Shown = 0; }

    private void Move(int x)
    {
        int before = 0;
        for (int i = 0; i < CommandBarLayout.VerbColumns.Length; i++)
        {
            int edge = CommandBarLayout.VerbColumns[i];
            if (x >= edge) _id = 0;
            else if (x > before) Shown = _id = i + 1;
            before = edge;
        }
    }
}
