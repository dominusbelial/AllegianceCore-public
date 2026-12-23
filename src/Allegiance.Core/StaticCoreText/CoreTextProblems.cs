namespace Allegiance.Core.StaticCoreText;

/// <summary>One place in a text core that the game's own reader refuses.</summary>
/// <param name="File">Table name without <c>.csv</c>.</param>
/// <param name="Line">1-based line, 0 for the whole file.</param>
/// <param name="Column">0-based column, -1 for the whole line.</param>
/// <param name="Id">First cell of the line.</param>
/// <param name="What">What is wrong.</param>
/// <param name="Good">What a good value looks like.</param>
public sealed record CoreTextProblem(string File, int Line, int Column, string Id, string What, string Good);

/// <summary>
/// MA-049: where <c>corecheck</c> collects every problem of a text core. The game passes none, and then the reader stops at the
/// first problem with an exception exactly as before. With a collector the reader notes the problem, uses native
/// <c>atoi</c>/<c>atof</c> for the cell and goes on.
/// </summary>
public sealed class CoreTextProblems
{
    private readonly List<CoreTextProblem> _items = [];
    // A codec may read one cell many times (every ship scans every sound row).
    private readonly HashSet<(string, int, int)> _seen = [];

    public IReadOnlyList<CoreTextProblem> Items => _items;

    public void Add(CoreTextProblem p)
    {
        if (_seen.Add((p.File, p.Line, p.Column))) _items.Add(p);
    }
}
