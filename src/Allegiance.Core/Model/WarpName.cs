namespace Allegiance.Core.Model;

/// <summary>WP1 — what a map author can say with the first characters of a warp's name, exactly as native
/// reads it (<c>Igc/warpIGC.cpp:59-107</c>): <c>*</c> keeps the warp where the file has it, <c>+NAME:N</c>
/// limits the mass of the ships that may pass and is shown as <c>NAME(N)</c>, <c>*+</c> does both.</summary>
public readonly record struct WarpName(string Shown, bool Fixed, float MassLimit)
{
    public const float NoLimit = -1f;   // warpIGC.cpp:83,106

    public static WarpName Parse(string name)
    {
        bool isFixed = name.StartsWith('*');                            // warpIGC.cpp:59-61
        int prefix = isFixed ? 1 : 0;
        if (name.Length <= prefix || name[prefix] != '+')
            return new(name[prefix..], isFixed, NoLimit);               // :80-84, :103-107
        // Native starts two characters after the ':' when the name begins with "*+" (:66) and one after it
        // for a plain '+' (:90), so "*+Gate:50" is a limit of 0 there and "*+Gate: 50" one of 50. Kept.
        // Without a ':' Find returns -1 and atoi starts at the prefix itself, which gives 0.
        int digits = name.IndexOf(':') + (isFixed ? 2 : 1);
        return new(name[(prefix + 1)..].Replace(':', '(') + ")", isFixed, Atoi(name.AsSpan(Math.Min(digits, name.Length))));
    }

    /// <summary>The runtime warp of a map record: the shown name and the limit replace the marked name.</summary>
    public static DataWarpIGC Apply(DataWarpIGC warp)
    {
        if (warp.Name is not { Length: > 0 } name || name[0] is not ('*' or '+')) return warp;
        var parsed = Parse(name);
        return warp with { Name = parsed.Shown, MassLimit = parsed.MassLimit };
    }

    private static int Atoi(ReadOnlySpan<char> text)
    {
        text = text.TrimStart(" \t\n\v\f\r");
        int i = text.Length > 0 && text[0] is ('+' or '-') ? 1 : 0;
        bool negative = i == 1 && text[0] == '-';
        long value = 0;
        for (; i < text.Length && char.IsAsciiDigit(text[i]) && value <= int.MaxValue; i++) value = value * 10 + (text[i] - '0');
        return (int)Math.Clamp(negative ? -value : value, int.MinValue, int.MaxValue);
    }
}
