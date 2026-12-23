using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Allegiance.ClientCore.MonoGame.Flight;

/// <summary>What was found at <c>joystick.json</c>. <paramref name="Error"/> is set when the
/// file is there but cannot be used; <paramref name="Unreadable"/> when it could not even be
/// opened, so there is nothing to back up either.</summary>
public sealed record JoystickFileState(
    string? Text, IReadOnlyList<JoystickDeviceProfile> Profiles, string? Error, bool Unreadable = false);

public enum JoystickSaveOutcome { Saved, Broken, Failed }

/// <summary>The result of a save: the profiles now in the file, or why nothing was written.</summary>
public sealed record JoystickSaveResult(
    JoystickSaveOutcome Outcome, IReadOnlyList<JoystickDeviceProfile> Profiles, string? Reason = null,
    bool BackedUp = false);

/// <summary>What the binding page wants the file to say. <paramref name="Edited"/> are the
/// bindings of each changed device by its full name, <paramref name="Reset"/> the devices that
/// go back to their built-in profile, <paramref name="Connected"/> the devices plugged in now.</summary>
public sealed record JoystickSaveRequest(
    IReadOnlyDictionary<string, JoystickDeviceProfile> Edited,
    IReadOnlyCollection<string> Reset,
    IReadOnlyList<JoystickDeviceSample> Connected,
    JoystickBindingResolver Live);

/// <summary>
/// Reads and writes <c>joystick.json</c> for the binding page (MA-013). A save changes only
/// the entries of the devices it is about and keeps everything else, comments included
/// (<see cref="JoystickJsonText"/>). It is written to a temporary file that then replaces the
/// old one, and the old one is kept as <c>joystick.json.bak</c>. A file that cannot be parsed
/// is only replaced when the caller says so.
/// </summary>
public sealed class JoystickBindingStore(string path)
{
    /// <summary><c>joystick.json</c> beside <c>player.json</c>, wherever that is.</summary>
    public static string DefaultPath => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(IntroPreferences.FilePath)) ?? IntroPreferences.DirectoryPath,
        JoystickBindingFile.FileName);

    public string FilePath { get; } = path;
    public string BackupPath => FilePath + ".bak";

    public JoystickFileState Read()
    {
        try
        {
            if (!File.Exists(FilePath)) return new(null, [], null);
            string text = File.ReadAllText(FilePath);
            var (profiles, error) = JoystickBindingFile.Parse(text);
            if (error is null && new JoystickJsonText(text).Root().Members is null)
                error = "the file holds no { } object";
            return new(text, profiles, error);
        }
        catch (Exception e) when (IsFileError(e))
        {
            return new(null, [], e.Message, Unreadable: true);
        }
    }

    /// <summary>Write the request. <paramref name="replaceBroken"/> is the player's yes to
    /// replacing a file that cannot be parsed; it is kept as the backup.</summary>
    public JoystickSaveResult Save(JoystickSaveRequest request, bool replaceBroken = false)
    {
        var now = Read();
        if (now.Unreadable) return new(JoystickSaveOutcome.Failed, [], now.Error);
        if (now.Error is not null && !replaceBroken) return new(JoystickSaveOutcome.Broken, [], now.Error);
        string text = Merge(now.Error is null ? now.Text : null, request);
        var (profiles, error) = JoystickBindingFile.Parse(text);
        if (error is not null) return new(JoystickSaveOutcome.Failed, [], error);
        try
        {
            bool changes = text != now.Text;
            if (changes) Write(text);
            return new(JoystickSaveOutcome.Saved, profiles, BackedUp: changes && now.Text is not null);
        }
        catch (Exception e) when (IsFileError(e))
        {
            return new(JoystickSaveOutcome.Failed, [], e.Message);
        }
    }

    private static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException
        or ArgumentException or NotSupportedException or System.Security.SecurityException;

    private void Write(string text)
    {
        // A linked settings file stays a link: the file it points at is replaced.
        string target = File.Exists(FilePath) && File.ResolveLinkTarget(FilePath, returnFinalTarget: true) is { } link
            ? link.FullName : Path.GetFullPath(FilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temporary = target + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
            {
                stream.Write(new UTF8Encoding(false).GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(target))
            {
#if !BROWSER
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(target));
#endif
                // Copied byte for byte, so a broken file is kept exactly as it was.
                File.Copy(target, BackupPath + ".tmp", overwrite: true);
                File.Move(BackupPath + ".tmp", BackupPath, overwrite: true);
            }
            File.Move(temporary, target, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); } catch (Exception e) when (IsFileError(e)) { }
            throw;
        }
    }

    // ── the new text ─────────────────────────────────────────────────────────

    /// <summary>
    /// The file's text with the request in it. A profile is matched by a part of the device's
    /// name and the first match wins, so writing one device could change another: a new entry
    /// may match a second device, or stop the earlier layout feeding a first one. So the
    /// result is checked for every connected device, and one that would change gets an entry
    /// with what it has now.
    /// </summary>
    internal static string Merge(string? text, JoystickSaveRequest request)
    {
        var json = new JoystickJsonText(string.IsNullOrWhiteSpace(text) ? "{\n  \"devices\": []\n}\n" : text);
        if (json.Root().Member("devices") is not { Items: not null })
            json.SetMember(root => root, "devices", "[]");

        var names = request.Connected.Select(d => d.Name).Concat(request.Edited.Keys).Concat(request.Reset)
            .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal).ToList();

        // What each device must have afterwards: its edit, or what this file gives it today.
        var want = new Dictionary<string, JoystickDeviceProfile>(StringComparer.Ordinal);
        var before = request.Live.WithProfiles(Profiles(json));
        foreach (var name in names) want[name] = before.ProfileFor(name) ?? Nothing;
        foreach (var (sample, profile) in before.Bind(request.Connected)) want[sample.Name] = profile;
        foreach (var name in request.Reset)
        {
            want.Remove(name);
            if (JoystickBindingResolver.BuiltInFor(name) is { } builtIn) want[name] = builtIn;
        }
        foreach (var (name, profile) in request.Edited) want[name] = profile;

        foreach (var name in request.Reset)
            while (IndexFor(json, name) is >= 0 and var index)
            {
                foreach (var other in names)
                    if (!request.Reset.Contains(other) && IndexFor(json, other) == index)
                    {
                        CopyEntryFor(json, index, other);
                        index = IndexFor(json, name);
                    }
                json.RemoveItem(Devices, index);
            }

        foreach (var (name, profile) in request.Edited) SetEntry(json, name, names, profile);
        for (int pass = 0; pass <= names.Count; pass++)
        {
            var after = request.Live.WithProfiles(Profiles(json));
            var given = names.ToDictionary(n => n, n => after.ProfileFor(n) ?? Nothing, StringComparer.Ordinal);
            foreach (var (sample, profile) in after.Bind(request.Connected)) given[sample.Name] = profile;
            var wrong = names.Where(n => want.TryGetValue(n, out var w) && !SameBindings(w, given[n])).ToList();
            if (wrong.Count == 0) break;
            foreach (var name in wrong) SetEntry(json, name, names, want[name]);
        }
        return json.Text;
    }

    private static readonly JoystickDeviceProfile Nothing = new("", [], []);

    /// <summary>Two profiles do the same, whatever they match and in whatever order.</summary>
    public static bool SameBindings(JoystickDeviceProfile a, JoystickDeviceProfile b)
    {
        static bool Same<T>(IReadOnlyList<T>? x, IReadOnlyList<T>? y) =>
            (x?.Count ?? 0) == (y?.Count ?? 0) && (x ?? []).All((y ?? []).Contains) && (y ?? []).All((x ?? []).Contains);
        return Same(a.Axes, b.Axes) && Same(a.Buttons, b.Buttons) && Same(a.AxisCommands, b.AxisCommands) && Same(a.Hats, b.Hats);
    }

    private static IReadOnlyList<JoystickDeviceProfile> Profiles(JoystickJsonText json) =>
        JoystickBindingFile.Parse(json.Text).Profiles;

    private static JoystickJsonText.Node Devices(JoystickJsonText.Node root) => root.Member("devices")!;

    private static int IndexFor(JoystickJsonText json, string name)
    {
        var profiles = Profiles(json);
        for (int i = 0; i < profiles.Count; i++)
            if (profiles[i].Matches(name)) return i;
        return -1;
    }

    /// <summary>Put a copy of an entry, unknown fields included, before it for one device.</summary>
    private static void CopyEntryFor(JoystickJsonText json, int index, string name)
    {
        var copy = new JoystickJsonText(json.Slice(Devices(json.Root()).Items![index]));
        copy.SetMember(entry => entry, "match", JoystickJsonText.Quote(name));
        json.InsertItemBefore(Devices, index, copy.Text);
    }

    private static void SetEntry(JoystickJsonText json, string name, List<string> names, JoystickDeviceProfile want)
    {
        int index = IndexFor(json, name);
        if (index < 0)
        {
            json.AppendItem(Devices, "{\n  \"match\": " + JoystickJsonText.Quote(name) + "\n}");
            index = IndexFor(json, name);
        }
        else if (names.Any(n => n != name && IndexFor(json, n) == index))
            CopyEntryFor(json, index, name);   // the copy takes this index

        var now = Profiles(json)[index];
        Sync(json, index, "axes", now.Axes, want.Axes, (a, b) => a.Role == b.Role, a =>
        [
            ("role", Text(a.Role)), ("axis", Text(a.Axis)), ("invert", a.Invert ? "true" : "false"),
            ("deadZone", a.DeadZone.ToString(CultureInfo.InvariantCulture)),
        ]);
        Sync(json, index, "buttons", now.Buttons, want.Buttons, (a, b) => a.Command == b.Command,
            b => [("command", Text(b.Command)), ("button", Text(b.Button))]);
        Sync(json, index, "hats", now.Hats ?? [], want.Hats ?? [], (a, b) => a.Command == b.Command,
            h => [("hat", Text(h.Hat)), ("direction", Text(h.Direction)), ("command", Text(h.Command))]);
        Sync(json, index, "axisCommands", now.AxisCommands ?? [], want.AxisCommands ?? [], (a, b) => a.Axis == b.Axis, c =>
        [
            ("axis", Text(c.Axis)), ("negative", Text(c.Negative)), ("positive", Text(c.Positive)),
            ("threshold", c.Threshold.ToString(CultureInfo.InvariantCulture)),
        ]);
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Text<T>(T value) where T : struct, Enum => "\"" + value + "\"";

    /// <summary>Make one list of an entry say what is wanted: an equal item is left alone, one
    /// for the same role or command is changed in place, the rest are removed or added.</summary>
    private static void Sync<T>(JoystickJsonText json, int device, string list, IReadOnlyList<T> now,
        IReadOnlyList<T> want, Func<T, T, bool> same, Func<T, (string Name, string Value)[]> fields) where T : class
    {
        if (now.SequenceEqual(want)) return;
        JoystickJsonText.Node Entry(JoystickJsonText.Node root) => Devices(root).Items![device];
        JoystickJsonText.Node List(JoystickJsonText.Node root) => Entry(root).Member(list)!;

        var spare = Enumerable.Range(0, now.Count).ToList();
        var missing = new List<T>();
        foreach (var item in want)
            if (spare.FindIndex(i => now[i].Equals(item)) is >= 0 and var at) spare.RemoveAt(at);
            else missing.Add(item);
        var added = new List<T>();
        foreach (var item in missing)
        {
            int at = spare.FindIndex(i => same(now[i], item));
            if (at < 0) { added.Add(item); continue; }
            int index = spare[at];
            spare.RemoveAt(at);
            var old = fields(now[index]);
            foreach (var (field, o) in fields(item).Zip(old))
                if (field.Value != o.Value) json.SetMember(root => List(root).Items![index], field.Name, field.Value);
        }
        foreach (int index in spare.OrderDescending()) json.RemoveItem(List, index);
        if (added.Count > 0 && Entry(json.Root()).Member(list) is not { Items: not null })
            json.SetMember(Entry, list, "[]");
        foreach (var item in added)
            json.AppendItem(List, "{ " + string.Join(", ", fields(item)
                .Where(f => f.Name != "deadZone" || f.Value != JoystickFlightController.DeadZone.ToString(CultureInfo.InvariantCulture))
                .Select(f => JoystickJsonText.Quote(f.Name) + ": " + f.Value)) + " }");
    }
}
