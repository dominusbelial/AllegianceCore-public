using System.Globalization;
using System.Runtime.InteropServices;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>TM2 — how much graphics memory detailed textures may use: what the player chose, or a share of what the card has.</summary>
public static class TextureMemory
{
    /// <summary>The steps of the settings row, in MiB. 0 = automatic.</summary>
    public static readonly int[] Choices = [0, 512, 1024, 1536, 2048, 3072, 4096];
    public const int DefaultMib = (int)(HdMaterialRenderer.DefaultBudgetBytes >> 20), LargestAutomaticMib = 2048;

    /// <summary>A quarter of the card, in steps of 256 MiB: the screen, the sky, rocks and other programs need the rest. Never less than
    /// the 512 MiB the game always used, never more than two factions need at full detail. A card that tells nothing gets the 512.</summary>
    public static int Automatic(long? cardBytes)
        => cardBytes is > 0 and var bytes ? (int)Math.Clamp((bytes + (128L << 20)) / 4 >> 28 << 8, DefaultMib, LargestAutomaticMib) : DefaultMib;

    public static int Normalize(int mib) => Choices.Contains(mib) ? mib : 0;
    public static int Step(int mib, int direction)
        => Choices[(Array.IndexOf(Choices, Normalize(mib)) + direction + Choices.Length) % Choices.Length];

    /// <summary>The environment variable wins, then the player's choice, then the card.</summary>
    public static long BytesFor(string? asked, int chosen, long? cardBytes)
        => !string.IsNullOrWhiteSpace(asked) ? HdMaterialRenderer.BudgetFor(asked)
            : (long)(Normalize(chosen) is > 0 and var mib ? mib : Automatic(cardBytes)) << 20;

    public static string Label(string? asked, int chosen, long budgetBytes, long usedBytes)
    {
        string size = string.Create(CultureInfo.InvariantCulture, $"{budgetBytes >> 20} MB");
        string choice = !string.IsNullOrWhiteSpace(asked) ? $"{size} (set by {HdMaterialRenderer.BudgetEnvVar})"
            : Normalize(chosen) == 0 ? $"Automatic ({size})" : size;
        return string.Create(CultureInfo.InvariantCulture, $"Texture memory: {choice}, {usedBytes >> 20} MB in use");
    }

    /// <summary>LA1 — the same for a row with a narrow field for the value: the choice there, the rest beside it.</summary>
    public static (string Value, string Detail) Row(string? asked, int chosen, long budgetBytes, long usedBytes)
    {
        string size = string.Create(CultureInfo.InvariantCulture, $"{budgetBytes >> 20} MB"), used = string.Create(CultureInfo.InvariantCulture, $"{usedBytes >> 20} MB in use");
        return !string.IsNullOrWhiteSpace(asked) ? (size, $"set by {HdMaterialRenderer.BudgetEnvVar}; {used}") : (Normalize(chosen) == 0 ? $"Automatic ({size})" : size, used);
    }

    /// <summary>The memory of the graphics card, or null when nothing tells it. Call on the drawing thread.</summary>
    public static long? OfCard()
    {
        try { return FromDriver() ?? (OperatingSystem.IsLinux() ? FromLinux("/sys/class/drm") : OperatingSystem.IsWindows() ? FromWindows() : null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return null; }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr Proc(string name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Integers(uint name, [Out] int[] values);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr StringAt(uint name, uint index);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr StringOf(uint name);

    private static string? _renderer;

    /// <summary>NVIDIA tells the whole card, AMD the free part of it; both in KiB.</summary>
    private static long? FromDriver()
    {
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsBrowser()) return null;
        foreach (string lib in new[] { "libSDL2-2.0.so.0", "SDL2.dll", "libSDL2-2.0.0.dylib", "libSDL2.dylib" })
        {
            if (!NativeLibrary.TryLoad(lib, out var handle)) continue;
            try
            {
                if (!NativeLibrary.TryGetExport(handle, "SDL_GL_GetProcAddress", out var address)) continue;
                var proc = Marshal.GetDelegateForFunctionPointer<Proc>(address);
                T? Load<T>(string name) where T : Delegate => proc(name) is var p && p != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<T>(p) : null;
                if (Load<Integers>("glGetIntegerv") is not { } get || Load<StringAt>("glGetStringi") is not { } at || Load<StringOf>("glGetString") is not { } text) return null;
                _renderer = Marshal.PtrToStringAnsi(text(0x1F01));
                var values = new int[4];
                get(0x821D, values);   // GL_NUM_EXTENSIONS
                var extensions = new HashSet<string>();
                for (uint i = 0, count = (uint)Math.Max(0, values[0]); i < count; i++) extensions.Add(Marshal.PtrToStringAnsi(at(0x1F03, i)) ?? "");
                uint query = extensions.Contains("GL_NVX_gpu_memory_info") ? 0x9047u : extensions.Contains("GL_ATI_meminfo") ? 0x87FCu : 0u;
                if (query == 0) return null;
                Array.Clear(values);
                get(query, values);
                return values[0] > 0 ? values[0] * 1024L : null;
            }
            finally { NativeLibrary.Free(handle); }
        }
        return null;
    }

    /// <summary>AMD's driver has a file for it. Otherwise the largest window into the card's memory: the whole card with a resizable one,
    /// 256 MiB without (which then counts as unknown). With several cards the smallest number is the safe one.</summary>
    public static long? FromLinux(string folder)
    {
        long? smallest = null;
        if (!Directory.Exists(folder)) return null;
        foreach (string card in Directory.EnumerateDirectories(folder, "card*").Where(d => Path.GetFileName(d)[4..].All(char.IsAsciiDigit)))
        {
            long found = 0;
            string total = Path.Combine(card, "device", "mem_info_vram_total"), windows = Path.Combine(card, "device", "resource");
            if (File.Exists(total)) long.TryParse(File.ReadAllText(total).Trim(), CultureInfo.InvariantCulture, out found);
            else if (File.Exists(windows))
                foreach (var part in File.ReadLines(windows).Take(6).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length == 3))
                    if (Hex(part[0]) is { } from && Hex(part[1]) is { } to && to > from) found = Math.Max(found, (long)(to - from + 1));
            if (found >= 1L << 30 && (smallest is null || found < smallest)) smallest = found;
        }
        return smallest;

        static ulong? Hex(string text) => ulong.TryParse(text.StartsWith("0x", StringComparison.Ordinal) ? text[2..] : text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value) ? value : null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static long? FromWindows()
    {
        using var cards = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        if (cards is null || _renderer is null) return null;
        foreach (string name in cards.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)))
        {
            using var card = cards.OpenSubKey(name);
            if (card?.GetValue("DriverDesc") is string { Length: > 0 } title && _renderer.Contains(title, StringComparison.OrdinalIgnoreCase)
                && card.GetValue("HardwareInformation.qwMemorySize") is long and > 0 and var bytes) return bytes;
        }
        return null;
    }
}
