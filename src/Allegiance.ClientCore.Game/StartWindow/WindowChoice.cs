using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace Allegiance.ClientCore.MonoGame.StartWindow;

public enum WindowMode { Window, Borderless, FullScreen }

/// <summary>LA1 — the window the player chose, in <c>player.json</c> under <c>Window</c>. Absent: <see cref="WindowRules.Default"/>.
/// The mode is text there, so that an unknown one cannot make the whole file unreadable.</summary>
public sealed record WindowChoice
{
    public const int DefaultWidth = 1280, DefaultHeight = 720;
    /// <summary>1280x720 in a window: works everywhere. The safe settings, and every start that is not a player's plain one.</summary>
    public static readonly WindowChoice Safe = new();

    [JsonPropertyName("Mode")]
    public string ModeName { get; init; } = nameof(WindowMode.Window);
    public int Width { get; init; } = DefaultWidth;
    public int Height { get; init; } = DefaultHeight;
    /// <summary>Counted from 0, as the system lists them.</summary>
    public int Monitor { get; init; }

    [JsonIgnore]
    public WindowMode Mode
    {
        get => Enum.TryParse<WindowMode>(ModeName, true, out var mode) && Enum.IsDefined(mode) ? mode : WindowMode.Window;
        init => ModeName = value.ToString();
    }
}

public readonly record struct ScreenSize(int Width, int Height)
{
    public override string ToString() => $"{Width} x {Height}";
}

/// <summary>One monitor: where it lies on the desktop, how large the desktop is there, and the sizes it can switch to.</summary>
public sealed record MonitorInfo(string Name, int X, int Y, ScreenSize Desktop, IReadOnlyList<ScreenSize> Modes)
{
    /// <summary>The system told nothing: one monitor of unknown size.</summary>
    public static readonly MonitorInfo Unknown = new("", 0, 0, new(0, 0), []);
    /// <summary>How many the system reported: each size once per refresh rate and colour depth.</summary>
    public int Reported { get; init; }
    public bool Known => Desktop.Width > 0 && Desktop.Height > 0;
}

/// <summary>LA1 — which sizes are offered, and what a choice means on the monitors that are there now.</summary>
public static class WindowRules
{
    public static readonly ScreenSize Smallest = new(800, 600);

    /// <summary>What Play uses for somebody who never chose a window (owner, 2026-12-28).</summary>
    public const WindowMode DefaultMode = WindowMode.Borderless;

    /// <summary><see cref="DefaultMode"/> at the size of the monitor the launcher is on; the safe window when no monitor is known.</summary>
    public static WindowChoice Default(IReadOnlyList<MonitorInfo> monitors, int monitor)
        => MonitorOf(new() { Monitor = monitor }, monitors).Known ? Fit(new() { Mode = DefaultMode, Monitor = monitor }, monitors) : WindowChoice.Safe;

    private static readonly ScreenSize[] Common =
    [
        new(1280, 720), new(1366, 768), new(1600, 900), new(1920, 1080), new(1920, 1200), new(2560, 1080), new(2560, 1440), new(2560, 1600),
        new(3440, 1440), new(3840, 1600), new(3840, 2160), new(5120, 1440), new(5120, 2160),
    ];

    public static MonitorInfo MonitorOf(WindowChoice choice, IReadOnlyList<MonitorInfo> monitors)
        => choice.Monitor >= 0 && choice.Monitor < monitors.Count ? monitors[choice.Monitor] : monitors.Count > 0 ? monitors[0] : MonitorInfo.Unknown;

    public static IReadOnlyList<ScreenSize> Sizes(WindowMode mode, MonitorInfo monitor)
    {
        if (!monitor.Known) return Common;
        IEnumerable<ScreenSize> sizes = mode switch
        {
            WindowMode.Borderless => [monitor.Desktop],
            WindowMode.FullScreen => monitor.Modes.Where(m => m.Width >= Smallest.Width && m.Height >= Smallest.Height).Append(monitor.Desktop),
            _ => Common.Where(s => s.Width <= monitor.Desktop.Width && s.Height <= monitor.Desktop.Height),
        };
        var list = sizes.Distinct().OrderBy(s => s.Width).ThenBy(s => s.Height).ToArray();
        return list.Length > 0 ? list : [monitor.Desktop];
    }

    /// <summary>The choice as it can be shown now: a monitor that is gone, a size that does not fit or cannot be switched to, and
    /// nonsense from the file all end at something that works.</summary>
    public static WindowChoice Fit(WindowChoice choice, IReadOnlyList<MonitorInfo> monitors)
    {
        var monitor = MonitorOf(choice, monitors);
        int index = Math.Max(0, monitors.ToList().IndexOf(monitor));
        var size = new ScreenSize(choice.Width, choice.Height);
        if (size.Width < Smallest.Width || size.Height < Smallest.Height || size.Width > 16384 || size.Height > 16384)
            size = new(WindowChoice.DefaultWidth, WindowChoice.DefaultHeight);
        if (monitor.Known)
            size = choice.Mode switch
            {
                WindowMode.Window => new(Math.Min(size.Width, monitor.Desktop.Width), Math.Min(size.Height, monitor.Desktop.Height)),
                WindowMode.FullScreen when Sizes(WindowMode.FullScreen, monitor).Contains(size) => size,
                _ => monitor.Desktop,
            };
        return new() { Mode = choice.Mode, Width = size.Width, Height = size.Height, Monitor = index };
    }

    /// <summary>A frameless window at the desktop's top left that is exactly as large as the monitor there, as a choice; null when it is not.</summary>
    public static WindowChoice? Covers(WindowChoice window, IReadOnlyList<MonitorInfo> monitors)
    {
        for (int i = 0; i < monitors.Count; i++)
            if (monitors[i] is { Known: true, X: 0, Y: 0 } at && at.Desktop == new ScreenSize(window.Width, window.Height)) return window with { Mode = WindowMode.Borderless, Monitor = i };
        return null;
    }

    public static WindowChoice StepMode(WindowChoice now, int direction, IReadOnlyList<MonitorInfo> monitors)
    {
        var mode = (WindowMode)((((int)now.Mode + Math.Sign(direction)) % 3 + 3) % 3);
        var desktop = MonitorOf(now, monitors).Desktop;
        // A window as large as the whole screen has its title bar outside it.
        bool shrink = mode == WindowMode.Window && now.Width >= desktop.Width && desktop.Width > WindowChoice.DefaultWidth;
        return Fit(shrink ? now with { Mode = mode, Width = WindowChoice.DefaultWidth, Height = WindowChoice.DefaultHeight }
            : mode == WindowMode.FullScreen && desktop.Width > 0 ? now with { Mode = mode, Width = desktop.Width, Height = desktop.Height }
            : now with { Mode = mode }, monitors);
    }

    public static WindowChoice StepSize(WindowChoice now, int direction, IReadOnlyList<MonitorInfo> monitors)
    {
        var sizes = Sizes(now.Mode, MonitorOf(now, monitors));
        var size = new ScreenSize(now.Width, now.Height);
        int at = sizes.ToList().IndexOf(size);
        // A size of the player's own (dragged with the mouse) lies between two of the list.
        if (at < 0) at = sizes.Count(s => (s.Width, s.Height).CompareTo((size.Width, size.Height)) < 0) - (direction > 0 ? 1 : 0);
        var next = sizes[((at + Math.Sign(direction)) % sizes.Count + sizes.Count) % sizes.Count];
        return now with { Width = next.Width, Height = next.Height };
    }

    /// <summary>The row for the size. Where only one exists it has no arrows, and the line below says how to get another.</summary>
    public static StartRow SizeRow(WindowChoice now, IReadOnlyList<MonitorInfo> monitors, Action<WindowChoice> choose)
    {
        const string name = "Resolution";
        var monitor = MonitorOf(now, monitors);
        var size = new ScreenSize(now.Width, now.Height);
        if (Sizes(now.Mode, monitor) is not [var only] || only != size)
            return new(name, size.ToString(), now.Mode == WindowMode.Borderless ? "Borderless always fills the monitor" : "used when you press Play",
                d => choose(StepSize(now, d == 0 ? 1 : d, monitors)));
        return new(name, size == monitor.Desktop ? $"{size} (your monitor)" : size.ToString(), now.Mode switch
        {
            WindowMode.Borderless => "Borderless always fills the monitor. For another size choose Full screen or In a window.",
            WindowMode.FullScreen => "The monitor offers no other size for Full screen. For another size choose In a window.",
            _ => "No other size fits on this monitor.",
        }, _ => { }, Fixed: true);
    }

    /// <summary>For the log: a short list for Full screen comes from the system, not from here.</summary>
    public static IEnumerable<string> Report(IReadOnlyList<MonitorInfo> monitors)
        => monitors.Select((m, i) => $"[window] monitor {i + 1}: {m.Desktop.Width}x{m.Desktop.Height}, SDL reports {m.Reported} modes; {Sizes(WindowMode.FullScreen, m).Count} sizes for Full screen");

    public static WindowChoice StepMonitor(WindowChoice now, int direction, IReadOnlyList<MonitorInfo> monitors)
    {
        if (monitors.Count < 2) return now;
        int next = ((now.Monitor + Math.Sign(direction)) % monitors.Count + monitors.Count) % monitors.Count;
        var desktop = monitors[next].Desktop;
        return Fit(now.Mode == WindowMode.Window ? now with { Monitor = next }
            : now with { Monitor = next, Width = desktop.Width, Height = desktop.Height }, monitors);
    }

    public static string Name(WindowMode mode) => mode switch
    {
        WindowMode.Borderless => "Borderless", WindowMode.FullScreen => "Full screen", _ => "In a window",
    };
}

/// <summary>LA1 — the monitors as SDL sees them, the library MonoGame's desktop version runs on. It has no public way to ask.</summary>
public static class Monitors
{
    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int X, Y, W, H; }
    [StructLayout(LayoutKind.Sequential)] private struct DisplayMode { public uint Format; public int W, H, Refresh; public IntPtr Driver; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Count();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CountOf(int display);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BoundsOf(int display, out Bounds bounds);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ModeOf(int display, int mode, out DisplayMode found);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr NameOf(int display);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DisplayOf(IntPtr window);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int HintOf([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    private static readonly string[] Libraries = ["libSDL2-2.0.so.0", "SDL2.dll", "libSDL2-2.0.0.dylib", "libSDL2.dylib"];

    /// <summary>Whether a full screen disappears when another program gets the keys. Only where the monitor's mode was switched for it: a
    /// borderless game stays in sight on its monitor while the player works on another one.</summary>
    public static void MinimiseWhenLeft(bool on)
    {
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsBrowser()) return;
        foreach (string name in Libraries)
            if (NativeLibrary.TryLoad(name, typeof(Microsoft.Xna.Framework.Game).Assembly, null, out var sdl))
            {
                if (NativeLibrary.TryGetExport(sdl, "SDL_SetHint", out var at)) Marshal.GetDelegateForFunctionPointer<HintOf>(at)("SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS", on ? "1" : "0");
                return;
            }
    }

    /// <summary>The monitor most of the window lies on, counted as in <see cref="Read"/>; 0 when nothing tells.</summary>
    public static int Under(IntPtr window)
    {
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsBrowser() || window == IntPtr.Zero) return 0;
        foreach (string name in Libraries)
            if (NativeLibrary.TryLoad(name, typeof(Microsoft.Xna.Framework.Game).Assembly, null, out var sdl))
                return NativeLibrary.TryGetExport(sdl, "SDL_GetWindowDisplayIndex", out var at) ? Math.Max(0, Marshal.GetDelegateForFunctionPointer<DisplayOf>(at)(window)) : 0;
        return 0;
    }

    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();

    /// <summary>Windows tells a program that never said it knows about scaling smaller sizes than the monitor has, and stretches its
    /// picture. Before the first window. Without effect elsewhere and on Windows before 10.</summary>
    public static void UseRealPixels()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { SetProcessDpiAwarenessContext(-4); }   // per monitor, version 2
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { }
    }

    /// <summary>The scaling set in Windows, 1 elsewhere.</summary>
    public static float WindowsScale()
    {
        if (!OperatingSystem.IsWindows()) return 1f;
        try { return GetDpiForSystem() / 96f; }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return 1f; }
    }

    /// <summary>After the game window exists. Empty when nothing tells them (Android, no SDL).</summary>
    public static IReadOnlyList<MonitorInfo> Read()
    {
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsBrowser()) return [];
        foreach (string name in Libraries)
        {
            if (!NativeLibrary.TryLoad(name, typeof(Microsoft.Xna.Framework.Game).Assembly, null, out var sdl)) continue;
            T? Get<T>(string function) where T : Delegate
                => NativeLibrary.TryGetExport(sdl, function, out var at) ? Marshal.GetDelegateForFunctionPointer<T>(at) : null;
            if (Get<Count>("SDL_GetNumVideoDisplays") is not { } count || Get<BoundsOf>("SDL_GetDisplayBounds") is not { } bounds
                || Get<CountOf>("SDL_GetNumDisplayModes") is not { } modes || Get<ModeOf>("SDL_GetDisplayMode") is not { } mode
                || Get<NameOf>("SDL_GetDisplayName") is not { } title) return [];
            var found = new List<MonitorInfo>();
            for (int i = 0; i < count(); i++)
            {
                if (bounds(i, out var at) != 0) return found;
                var sizes = new List<ScreenSize>();
                int reported = modes(i);
                for (int m = 0; m < reported; m++)
                    if (mode(i, m, out var one) == 0) sizes.Add(new(one.W, one.H));
                found.Add(new(Marshal.PtrToStringUTF8(title(i)) ?? "", at.X, at.Y, new(at.W, at.H), sizes.Distinct().ToArray()) { Reported = reported });
            }
            return found;
        }
        return [];
    }
}
