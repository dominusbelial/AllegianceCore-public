using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.StartWindow;

public enum ThemeChoice { System, Light, Dark }

/// <summary>LA1 — the launcher's colours. Text on every ground it is used on has a contrast of 4.5 to 1 or more (tested).</summary>
public sealed record LauncherPalette(Color Ground, Color Glow, Color Panel, Color Edge, Color Control, Color Hover, Color Text, Color Dim, Color Accent, Color OnAccent, Color Warning)
{
    public static readonly LauncherPalette Light = new(Ground: Rgb(0xEEF1F5), Glow: Rgb(0xFFFFFF), Panel: Rgb(0xFFFFFF), Edge: Rgb(0xD3DAE2), Control: Rgb(0xE6EBF0), Hover: Rgb(0xD6DEE6),
        Text: Rgb(0x17202A), Dim: Rgb(0x4B5866), Accent: Rgb(0x0A6E69), OnAccent: Rgb(0xFFFFFF), Warning: Rgb(0x9A4A00));
    public static readonly LauncherPalette Dark = new(Ground: Rgb(0x11161C), Glow: Rgb(0x27343F), Panel: Rgb(0x1A212A), Edge: Rgb(0x303B47), Control: Rgb(0x28323D), Hover: Rgb(0x364351),
        Text: Rgb(0xEDF1F5), Dim: Rgb(0xA9B5C1), Accent: Rgb(0x3BD0C0), OnAccent: Rgb(0x04211E), Warning: Rgb(0xFFB454));

    private static Color Rgb(int value) => new(value >> 16 & 255, value >> 8 & 255, value & 255);

    /// <summary>The contrast between two colours as WCAG counts it, 1 to 21.</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Part(byte value) => value / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        static double Light(Color c) => 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}

/// <summary>What the desktop wants: a light or dark theme, and pictures that stand still. Null when it does not say.</summary>
public readonly record struct SystemLook(bool? Dark, bool Still);

/// <summary>LA1 — asks the operating system for its theme. Always in the background: a question that hangs is given up, and the launcher
/// is there meanwhile.</summary>
public static class SystemLooks
{
    private const int PatienceMilliseconds = 1500;

    public static bool IsDark(ThemeChoice choice, SystemLook system) => choice switch { ThemeChoice.Light => false, ThemeChoice.Dark => true, _ => system.Dark ?? true };

    /// <summary>May take a few seconds and never throws. Not on the game's thread.</summary>
    public static SystemLook Read()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return new(WindowsDark(), WindowsStill());
            if (OperatingSystem.IsMacOS())
                // The key is missing in the light theme, and the command fails then.
                return new(Ask("defaults", "read", "-g", "AppleInterfaceStyle") is { } style ? style.Contains("Dark", StringComparison.OrdinalIgnoreCase) : false,
                    Ask("defaults", "read", "com.apple.universalaccess", "reduceMotion")?.Trim() == "1");
            if (OperatingSystem.IsLinux())
                return new(FromPortal(Ask("gdbus", "call", "--session", "--timeout", "1", "--dest", "org.freedesktop.portal.Desktop", "--object-path", "/org/freedesktop/portal/desktop",
                        "--method", "org.freedesktop.portal.Settings.Read", "org.freedesktop.appearance", "color-scheme"))
                    ?? FromGsettings(Ask("gsettings", "get", "org.gnome.desktop.interface", "color-scheme")),
                    Ask("gsettings", "get", "org.gnome.desktop.interface", "enable-animations")?.Trim() == "false");
        }
        catch (Exception e) { Console.WriteLine($"[start] the desktop's theme is unknown: {e.Message}"); }
        return default;
    }

    /// <summary>The portal answers <c>(&lt;&lt;uint32 1&gt;&gt;,)</c>: 1 dark, 2 light, 0 no preference.</summary>
    public static bool? FromPortal(string? answer)
    {
        if (answer is null || answer.IndexOf("uint32", StringComparison.Ordinal) is var at && at < 0) return null;
        string number = new([.. answer[(at + 6)..].SkipWhile(char.IsWhiteSpace).TakeWhile(char.IsAsciiDigit)]);
        return number switch { "1" => true, "2" => false, "0" => false, _ => null };
    }

    public static bool? FromGsettings(string? answer) => answer?.Trim().Trim('\'') switch { "prefer-dark" => true, "prefer-light" or "default" => false, _ => null };

    /// <summary>The program's answer, or null when it is missing, fails or takes too long.</summary>
    internal static string? Ask(string program, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null) return null;
            var answer = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(PatienceMilliseconds)) { try { process.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } return null; }
            return process.ExitCode == 0 && answer.Wait(PatienceMilliseconds) ? answer.Result : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or AggregateException or IOException) { return null; }
    }

    [SupportedOSPlatform("windows")]
    private static bool? WindowsDark()
        => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", null) is int light ? light == 0 : null;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParameters(uint action, uint size, out int value, uint change);
    /// <summary>SPI_GETCLIENTAREAANIMATION: "show animations in Windows".</summary>
    [SupportedOSPlatform("windows")]
    private static bool WindowsStill() => SystemParameters(0x1042, 0, out int animations, 0) && animations == 0;
}

/// <summary>LA1 — the launcher's own window: moderate, and the same whatever the game's window is.</summary>
public static class LauncherWindow
{
    /// <summary>In units of a desktop at 100 %.</summary>
    public const int Width = 1180, Height = 640, LeastWidth = 960, LeastHeight = 600;

    /// <summary>The scales there are fonts for, so that text is never stretched.</summary>
    public static readonly float[] Scales = [1f, 1.25f, 1.5f, 2f, 2.5f, 3f];

    /// <summary>The largest scale the desktop asks for whose window still fits the screen, and that window.</summary>
    public static (float Scale, ScreenSize Size) For(float desktopScale, MonitorInfo monitor)
    {
        // A title bar and the desktop's own bars need room.
        float roomWide = monitor.Known ? monitor.Desktop.Width - 32 : float.MaxValue, roomHigh = monitor.Known ? monitor.Desktop.Height - 80 : float.MaxValue;
        foreach (float scale in Scales.Reverse())
            if (scale <= desktopScale + 0.13f && (scale == 1f || LeastWidth * scale <= roomWide && LeastHeight * scale <= roomHigh))
                return (scale, new((int)MathF.Min(Width * scale, roomWide), (int)MathF.Min(Height * scale, roomHigh)));
        return (1f, new((int)MathF.Min(Width, roomWide), (int)MathF.Min(Height, roomHigh)));
    }

    public static string Step(float scale) => ((int)MathF.Round(scale * 100)).ToString(CultureInfo.InvariantCulture);
}
