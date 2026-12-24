using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Allegiance.Core.Wire;

/// <summary>A set of rules a game is played by. The name is data: nothing in the handshake knows any of them.
/// Written <c>name-version</c>, for example <c>zombie-1</c>.</summary>
public readonly record struct Ruleset(string Name, ushort Version)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Name}-{Version}");

    public static bool TryParse(string? text, out Ruleset ruleset)
    {
        ruleset = default;
        int dash = text?.LastIndexOf('-') ?? -1;
        if (dash < 1 || !GameTerms.ValidName(text![..dash])
            || !ushort.TryParse(text.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out ushort version)) return false;
        ruleset = new(text[..dash], version);
        return ruleset.ToString() == text;   // one spelling only: no leading zeros
    }
}

/// <summary>What a piece of content is. Values this build does not know are kept and count as not installed.</summary>
public enum ContentKind : byte
{
    /// <summary>A static core file, named with its extension.</summary>
    Core = 1,
    /// <summary>The models an expansion core brings along, named like the core without extension.</summary>
    Models = 2,
}

/// <summary>Content a game needs, recognised by the SHA-256 of its bytes (upper-case hex).</summary>
public sealed record ContentPack(ContentKind Kind, string Name, string Sha256)
{
    /// <summary>What the player reads.</summary>
    public string Label => Kind == ContentKind.Models ? $"the {Name} models" : Name;
}

/// <summary>The same in a server listing (JSON).</summary>
public sealed record ListedContent(int Kind, string Name, string Sha256);

/// <summary>
/// MA-042 — the rulesets and content of a game. Port-only: native has neither. One tagged, length-prefixed block
/// behind LOGONACK says what the server needs, and the same block behind LOGONREQ says what the client has. A server
/// that needs nothing sends none, and a client sends one only when it was asked, so an ordinary game's bytes never
/// change.
/// <para>Layout after the tag and the u32 length: format(1) = 1, rulesets(1), contents(1); per ruleset
/// nameLength(1), name, version(2); per content kind(1), nameLength(1), name, SHA-256(32). Bytes after the last
/// entry are ignored, so a later build can add some.</para>
/// <para>Everything here may come from a stranger. <see cref="TryDecode"/> refuses the whole block when any part of it
/// is off, and allocates nothing before the counts and the length are known to be small.</para>
/// </summary>
public sealed class GameTerms
{
    /// <summary>"MA42" as a little-endian u32.</summary>
    public const uint Tag = 0x3234414D;
    public const int MaxEntries = 16;
    public const int MaxName = 32;
    public const int MaxBlock = 2048;
    private const byte Format = 1;
    private const int HashBytes = 32;

    public IReadOnlyList<Ruleset> Rulesets { get; init; } = [];
    public IReadOnlyList<ContentPack> Content { get; init; } = [];
    public bool IsEmpty => Rulesets.Count == 0 && Content.Count == 0;

    /// <summary>Letters, digits, dot, dash, underscore and inner spaces. No name can hold a path, a control character
    /// or anything the game's fonts cannot draw.</summary>
    public static bool ValidName(string? name) =>
        name is { Length: > 0 and <= MaxName } && name[0] is not (' ' or '.') && name[^1] is not (' ' or '.')
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ' ');

    private static bool ValidHash(string? hash) => hash is { Length: 2 * HashBytes } && hash.All(char.IsAsciiHexDigit);

    /// <summary>Terms from a server listing. Entries that could not come from an honest server are dropped; null when
    /// nothing is left.</summary>
    public static GameTerms? FromListing(IEnumerable<string?>? rulesets, IEnumerable<ListedContent?>? content)
    {
        var rules = new List<Ruleset>();
        foreach (string? text in (rulesets ?? []).Take(MaxEntries))
            if (Ruleset.TryParse(text, out var rule) && !rules.Contains(rule)) rules.Add(rule);
        var packs = new List<ContentPack>();
        foreach (var item in (content ?? []).Take(MaxEntries))
            if (item is { Kind: > 0 and <= byte.MaxValue } && ValidName(item.Name) && ValidHash(item.Sha256))
                packs.Add(new((ContentKind)item.Kind, item.Name, item.Sha256.ToUpperInvariant()));
        return rules.Count + packs.Count == 0 ? null : new() { Rulesets = rules, Content = packs };
    }

    /// <summary>For the listing; null when there are none, so the field is left out.</summary>
    public string[]? ListRulesets() => Rulesets.Count == 0 ? null : [.. Rulesets.Select(r => r.ToString())];
    public ListedContent[]? ListContent() => Content.Count == 0 ? null : [.. Content.Select(c => new ListedContent((int)c.Kind, c.Name, c.Sha256))];

    /// <summary>"zombie-1, PCrys001.igc": one short text for a list row.</summary>
    public string Summary => string.Join(", ", Rulesets.Select(r => r.ToString())
        .Concat(Content.Where(c => c.Kind != ContentKind.Models).Select(c => c.Label)));

    /// <summary>The whole block, tag and length included.</summary>
    public byte[] Encode()
    {
        if (Rulesets.Count > MaxEntries || Content.Count > MaxEntries)
            throw new InvalidDataException($"at most {MaxEntries} rulesets and {MaxEntries} pieces of content");
        using var block = new MemoryStream();
        using var w = new BinaryWriter(block);   // little-endian, like the rest of the wire
        w.Write(Tag);
        w.Write(0u);
        w.Write(Format);
        w.Write((byte)Rulesets.Count);
        w.Write((byte)Content.Count);
        foreach (var rule in Rulesets) { Name(rule.Name); w.Write(rule.Version); }
        foreach (var pack in Content)
        {
            w.Write((byte)pack.Kind);
            Name(pack.Name);
            byte[] hash = Convert.FromHexString(pack.Sha256);
            if (hash.Length != HashBytes) throw new InvalidDataException($"'{pack.Name}' has no SHA-256");
            w.Write(hash);
        }
        byte[] bytes = block.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(bytes.Length - 8));
        return bytes;

        void Name(string name)
        {
            if (!ValidName(name)) throw new InvalidDataException($"'{Printable(name)}' cannot be the name of a ruleset or of content: "
                + $"use at most {MaxName} letters, digits, dots, dashes and underscores");
            w.Write((byte)name.Length);
            w.Write(Encoding.ASCII.GetBytes(name));
        }
    }

    /// <summary>Finds the block among the tagged extensions from <paramref name="start"/> on. Null when there is none or
    /// it is malformed. The only extension without a length is LOGONREQ's P883 token.</summary>
    internal static GameTerms? Find(ReadOnlySpan<byte> message, int start, uint fixedSizeTag = 0) =>
        TryDecode(FindBlock(message, start, Tag, fixedSizeTag));

    /// <summary>The payload of the tagged, length-prefixed extension <paramref name="wanted"/>; empty when there is
    /// none or a length before it runs past the message.</summary>
    internal static ReadOnlySpan<byte> FindBlock(ReadOnlySpan<byte> message, int start, uint wanted, uint fixedSizeTag = 0)
    {
        long at = start;
        while (at >= 0 && at + 8 <= message.Length)
        {
            uint tag = BinaryPrimitives.ReadUInt32LittleEndian(message[(int)at..]);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(message[((int)at + 4)..]);
            if (fixedSizeTag != 0 && tag == fixedSizeTag) { at += 8; continue; }
            if (at + 8 + length > message.Length) return default;
            if (tag == wanted) return message.Slice((int)at + 8, (int)length);
            at += 8 + length;
        }
        return default;
    }

    /// <summary>The block's payload, without tag and length.</summary>
    public static GameTerms? TryDecode(ReadOnlySpan<byte> block)
    {
        if (block.Length is < 3 or > MaxBlock || block[0] != Format || block[1] > MaxEntries || block[2] > MaxEntries) return null;
        var rulesets = new Ruleset[block[1]];
        var content = new ContentPack[block[2]];
        var rest = block[3..];
        for (int i = 0; i < rulesets.Length; i++)
        {
            if (!ReadName(ref rest, out string name) || rest.Length < 2) return null;
            rulesets[i] = new(name, BinaryPrimitives.ReadUInt16LittleEndian(rest));
            rest = rest[2..];
        }
        for (int i = 0; i < content.Length; i++)
        {
            if (rest.IsEmpty) return null;
            var kind = (ContentKind)rest[0];
            rest = rest[1..];
            if (!ReadName(ref rest, out string name) || rest.Length < HashBytes) return null;
            content[i] = new(kind, name, Convert.ToHexString(rest[..HashBytes]));
            rest = rest[HashBytes..];
        }
        return new() { Rulesets = rulesets, Content = content };
    }

    private static bool ReadName(ref ReadOnlySpan<byte> rest, out string name)
    {
        name = "";
        if (rest.IsEmpty || rest[0] is 0 or > MaxName || rest.Length < 1 + rest[0]) return false;
        name = Encoding.Latin1.GetString(rest.Slice(1, rest[0]));
        rest = rest[(1 + rest[0])..];
        return ValidName(name);
    }

    /// <summary>A stranger's sentence as the screens may show it: printable ASCII, the only characters the fonts have,
    /// and not endless.</summary>
    public static string Printable(string? text, int max = 300)
    {
        text ??= "";
        if (text.Length > max) text = text[..max];
        return string.Create(text.Length, text, static (to, from) =>
        {
            for (int i = 0; i < to.Length; i++) to[i] = from[i] is >= ' ' and <= '~' ? from[i] : from[i] < ' ' ? ' ' : '?';
        });
    }
}
