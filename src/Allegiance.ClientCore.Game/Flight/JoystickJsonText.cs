using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Allegiance.ClientCore.MonoGame.Flight;

/// <summary>
/// Edits a hand-written JSON text in place: only the characters that must change do, so
/// comments, unknown fields, their order and the player's layout all stay
/// (<c>joystick.json</c> allows comments and trailing commas). It reads only text
/// <see cref="JoystickBindingFile.Parse"/> has accepted, so it reports no syntax errors.
/// Every edit re-reads the text; the files are a few kilobytes.
/// </summary>
internal sealed class JoystickJsonText(string text)
{
    /// <summary>One value with the characters it covers. Objects have members, arrays items.</summary>
    internal sealed class Node
    {
        public int Start, End;
        public List<(string Name, int Start, Node Value)>? Members;
        public List<Node>? Items;

        /// <summary>A member by name, read as the serializer does: any case, the last one wins.</summary>
        public Node? Member(string name) =>
            Members?.LastOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)).Value;

        /// <summary>Where each member or item starts and ends.</summary>
        public List<(int Start, int End)> Entries =>
            Members?.Select(m => (m.Start, m.Value.End)).ToList() ?? Items!.Select(i => (i.Start, i.End)).ToList();
    }

    public string Text { get; private set; } = text;

    private string NewLine => Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    public Node Root()
    {
        int at = SkipTrivia(0);
        return Read(ref at);
    }

    public string Slice(Node node) => Text[node.Start..node.End];

    public static string Quote(string value) =>
        "\"" + JsonEncodedText.Encode(value, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";

    /// <summary>Set an object's member, adding it at the end when it is missing.</summary>
    public void SetMember(Func<Node, Node> find, string name, string value)
    {
        var node = find(Root());
        if (node.Member(name) is { } old) Replace(old.Start, old.End, value);
        else Append(node, Quote(name) + ": " + value);
    }

    /// <summary>Add an item at the end of an array.</summary>
    public void AppendItem(Func<Node, Node> find, string value) => Append(find(Root()), value);

    /// <summary>Put an item before another one of an array.</summary>
    public void InsertItemBefore(Func<Node, Node> find, int index, string value)
    {
        int start = find(Root()).Items![index].Start;
        string gap = OwnLine(start) ? NewLine + Indent(start) : " ";
        Replace(start, start, value + "," + gap);
    }

    /// <summary>Remove an item and its comma. A comment beside it stays.</summary>
    public void RemoveItem(Func<Node, Node> find, int index)
    {
        var items = find(Root()).Items!;
        var item = items[index];
        int comma = SkipTrivia(item.End);
        if (Text[comma] != ',') comma = index > 0 ? SkipTrivia(items[index - 1].End) : -1;
        // The later cut first, so the earlier position stays right.
        if (comma > item.Start) Replace(comma, comma + 1, "");
        Replace(item.Start, item.End, "");
        if (comma >= 0 && comma < item.Start) Replace(comma, comma + 1, "");
        int at = comma >= 0 && comma < item.Start ? item.Start - 1 : item.Start;
        int lineStart = LineStart(at), lineEnd = Text.IndexOf('\n', at);
        if (lineStart > 0 && lineEnd >= 0 && string.IsNullOrWhiteSpace(Text[lineStart..lineEnd]))
            Replace(lineStart, lineEnd + 1, "");
    }

    /// <summary>Add an entry at the end of an object or array, indented like the one before
    /// it. Line breaks in <paramref name="entry"/> are relative to its own start.</summary>
    private void Append(Node node, string entry)
    {
        var entries = node.Entries;
        int close = node.End - 1;
        if (entries.Count == 0)
        {
            // After any comment inside the empty brackets.
            int end = LastInk(node.Start + 1, close);
            string outer = NewLine + Indent(node.Start);
            Replace(end, close, outer + "  " + entry.Replace("\n", outer + "  ") + outer);
            return;
        }
        var last = entries[^1];
        int comma = SkipTrivia(last.End);
        bool trailingComma = Text[comma] == ',';
        int ink = LastInk(trailingComma ? comma + 1 : last.End, close);
        bool lines = OwnLine(last.Start) || Text.AsSpan(last.End, ink - last.End).Contains("//", StringComparison.Ordinal);
        string gap = NewLine + Indent(last.Start);
        Replace(ink, ink, lines ? gap + entry.Replace("\n", gap) : " " + entry.Replace("\n", gap));
        if (!trailingComma) Replace(last.End, last.End, ",");
    }

    /// <summary>The end of the last comment between two positions, or the first position.</summary>
    private int LastInk(int from, int to)
    {
        int end = to;
        while (end > from && char.IsWhiteSpace(Text[end - 1])) end--;
        return end;
    }

    private void Replace(int start, int end, string value) =>
        Text = string.Concat(Text.AsSpan(0, start), value, Text.AsSpan(end));

    private int LineStart(int at) => at == 0 ? 0 : Text.LastIndexOf('\n', at - 1) + 1;

    private bool OwnLine(int at)
    {
        int start = LineStart(at);
        return start > 0 && string.IsNullOrWhiteSpace(Text[start..at]);
    }

    private string Indent(int at)
    {
        int start = LineStart(at), end = start;
        while (end < at && Text[end] is ' ' or '\t') end++;
        return Text[start..Math.Min(end, at)];
    }

    private int SkipTrivia(int at)
    {
        while (at < Text.Length)
        {
            if (char.IsWhiteSpace(Text[at]) || Text[at] == '\uFEFF') at++;
            else if (Text[at] == '/' && Text[at + 1] == '/')
            {
                at = Text.IndexOfAny(['\r', '\n'], at);
                if (at < 0) at = Text.Length;
            }
            else if (Text[at] == '/') at = Text.IndexOf("*/", at + 2, StringComparison.Ordinal) + 2;
            else break;
        }
        return at;
    }

    private Node Read(ref int at)
    {
        var node = new Node { Start = at };
        char open = Text[at];
        if (open is '{' or '[')
        {
            if (open == '{') node.Members = []; else node.Items = [];
            at = SkipTrivia(at + 1);
            while (Text[at] is not ('}' or ']'))
            {
                if (open == '{')
                {
                    int start = at;
                    SkipString(ref at);
                    using var parsed = JsonDocument.Parse(Text[start..at]);
                    string name = parsed.RootElement.GetString()!;
                    at = SkipTrivia(SkipTrivia(at) + 1);   // the colon
                    node.Members!.Add((name, start, Read(ref at)));
                }
                else node.Items!.Add(Read(ref at));
                at = SkipTrivia(at);
                if (Text[at] == ',') at = SkipTrivia(at + 1);
            }
            at++;
        }
        else if (open == '"') SkipString(ref at);
        else while (at < Text.Length && Text[at] is not (',' or '}' or ']' or '/') && !char.IsWhiteSpace(Text[at])) at++;
        node.End = at;
        return node;
    }

    private void SkipString(ref int at)
    {
        for (at++; Text[at] != '"'; at++)
            if (Text[at] == '\\') at++;
        at++;
    }
}
