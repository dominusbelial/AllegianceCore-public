using System.Runtime.InteropServices;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Vr;
using Microsoft.Win32;

namespace Allegiance.ClientCore.Vr;

/// <summary>LA1 — looks whether VR could start, from what the OpenXR loader itself reads first: its own library, and the small file in which
/// the headset's software registers itself. It creates no OpenXR instance, so no VR program is started.</summary>
public static class OpenXrProbe
{
    /// <summary>The Khronos loader's own override of the active runtime.</summary>
    public const string RuntimeVariable = "XR_RUNTIME_JSON";

    public static VrSoftware Look(VrOptions options)
    {
        var names = options.LoaderCandidates();
        return new(names.Any(CanLoad), Path.GetFileName(names[^1]), Runtime(Manifests(Environment.GetEnvironmentVariable)));
    }

    private static bool CanLoad(string library)
    {
        if (!NativeLibrary.TryLoad(library, out var handle)) return false;
        bool good = NativeLibrary.TryGetExport(handle, "xrGetInstanceProcAddr", out _);
        NativeLibrary.Free(handle);
        return good;
    }

    /// <summary>Where the active runtime's file may be, in the loader's order.</summary>
    public static IReadOnlyList<string> Manifests(Func<string, string?> environment)
    {
        if (environment(RuntimeVariable) is { Length: > 0 } asked) return [asked];
        if (OperatingSystem.IsWindows())
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(@"SOFTWARE\Khronos\OpenXR\1");
            return key?.GetValue("ActiveRuntime") is string { Length: > 0 } file ? [file] : [];
        }
        var folders = new List<string>();
        if (environment("XDG_CONFIG_HOME") is { Length: > 0 } own) folders.Add(own);
        else if (environment("HOME") is { Length: > 0 } home) folders.Add(Path.Combine(home, ".config"));
        folders.AddRange((environment("XDG_CONFIG_DIRS") is { Length: > 0 } all ? all : "/etc/xdg").Split(':', StringSplitOptions.RemoveEmptyEntries));
        folders.AddRange(["/usr/local/etc", "/etc"]);
        string kind = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "aarch64" : "x86_64";
        return [.. folders.SelectMany(f => new[] { $"active_runtime.{kind}.json", "active_runtime.json" }.Select(n => Path.Combine(f, "openxr", "1", n)))];
    }

    /// <summary>The name of the first runtime whose file can be read and whose library is there; null when there is none.</summary>
    public static string? Runtime(IEnumerable<string> manifests)
    {
        foreach (string file in manifests)
        {
            try
            {
                if (!File.Exists(file)) continue;
                using var read = JsonDocument.Parse(File.ReadAllText(file));
                var runtime = read.RootElement.GetProperty("runtime");
                string library = runtime.GetProperty("library_path").GetString() ?? "";
                // A path is relative to the file; a bare name is looked for by the system, which only loading it would tell.
                if (library.AsSpan().ContainsAny('/', '\\') && !File.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, library))) continue;
                return runtime.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } said ? said : NameOf(file + " " + library);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException) { }
        }
        return null;
    }

    private static string NameOf(string paths)
    {
        foreach (var (part, name) in new[] { ("steam", "SteamVR"), ("oculus", "Oculus"), ("wivrn", "WiVRn"), ("monado", "Monado"), ("varjo", "Varjo"), ("mixedreality", "Windows Mixed Reality"), ("virtualdesktop", "Virtual Desktop") })
            if (paths.Contains(part, StringComparison.OrdinalIgnoreCase)) return name;
        return "an OpenXR runtime";
    }
}
