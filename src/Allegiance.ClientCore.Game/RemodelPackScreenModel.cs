using System.Globalization;
using Allegiance.Update.Remodel;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// RP1 — the screen "Remodelled ships" without graphics: what it says, which buttons it has and where they lie, plus the short texts for the
/// main menu, the options and the graphics panel. It only reads a <see cref="RemodelStatus"/>. Native has no such packs: a port addition.
/// </summary>
public sealed class RemodelPackScreenModel
{
    public enum Command { None, GetStandard, GetFull, Pause, GoOn, Cancel, Remove, Look, Yes, No, Leave }
    public enum Tone { Body, Strong, Dim, Warning }
    public readonly record struct Line(string Text, Tone Tone);
    public readonly record struct Button(string Label, Command Command);

    public const string Title = "Remodelled Ships";
    public const float RowStep = 34f, TextStep = 23f, Gap = 8f, BarHeight = 14f;

    public RemodelStatus Status { get; private set; } = new();
    public IReadOnlyList<Button> Buttons { get; private set; } = [];
    public int Selected { get; private set; }
    /// <summary>The key that switches between the two looks, as the player bound it.</summary>
    /// <summary>The ships are in the game itself (complete edition).</summary>
    public bool CameWithGame { get; init; }
    public string LookKey { get; set; } = "";
    /// <summary>Cancel or Remove while the player is asked whether they mean it.</summary>
    public Command Asking { get; private set; }

    public void Open(RemodelStatus status)
    {
        Asking = Command.None;
        Buttons = [];
        Selected = 0;
        Show(status);
        Selected = 0;
    }

    /// <summary>Takes over a new state. The pointer and ENTER act on what was shown last, so this is called when the screen is drawn. When the
    /// highlighted button is gone the highlight goes to "Back": a key pressed at that moment must not start something else.</summary>
    public void Show(RemodelStatus status)
    {
        Status = status;
        if (Asking == Command.Cancel && status is { Busy: false, Phase: not RemodelPhase.Failed } || Asking == Command.Remove && status.Installed is null)
            Asking = Command.None;
        var before = Buttons.Count > 0 ? Buttons[Selected].Command : Command.None;
        Buttons = [.. MakeButtons()];
        int at = Find(before);
        if (at < 0 && before is Command.Pause or Command.GoOn) at = Find(before == Command.Pause ? Command.GoOn : Command.Pause);
        Selected = at >= 0 ? at : Buttons.Count - 1;
    }

    private int Find(Command command)
    {
        for (int i = 0; i < Buttons.Count; i++) if (Buttons[i].Command == command) return i;
        return -1;
    }

    public void Move(int delta) => Selected = IntroScreenModel.MoveSelection(Selected, Buttons.Count, delta);
    public void Select(int row) => Selected = Math.Clamp(row, 0, Buttons.Count - 1);

    /// <summary>ENTER or a click. Questions are answered here; the caller carries out what comes back. "Yes" comes back as what was asked.</summary>
    public Command Activate()
    {
        var command = Buttons[Selected].Command;
        switch (command)
        {
            case Command.Cancel or Command.Remove:
                Ask(command);
                return Command.None;
            case Command.No:
                Ask(Command.None);
                return Command.None;
            case Command.Yes:
                var asked = Asking;
                Ask(Command.None);
                return asked;
            default: return command;
        }
    }

    /// <summary>ESC. True when the player leaves the screen.</summary>
    public bool Back()
    {
        if (Asking == Command.None) return true;
        Ask(Command.None);
        return false;
    }

    private void Ask(Command about)
    {
        Asking = about;
        Buttons = [.. MakeButtons()];
        Selected = Buttons.Count - 1;   // "No", or "Back"
    }

    private IEnumerable<Button> MakeButtons()
    {
        var s = Status;
        if (Asking != Command.None)
        {
            yield return new(Asking == Command.Cancel ? "Yes, stop and delete what has come" : "Yes, remove the pack", Command.Yes);
            yield return new("No", Command.No);
            yield break;
        }
        if (!s.OwnFolder)
        {
            if (s.Busy)
            {
                yield return s.Phase is RemodelPhase.Paused or RemodelPhase.PausedForMatch ? new("Go on", Command.GoOn) : new("Pause", Command.Pause);
                yield return new("Cancel", Command.Cancel);
            }
            else if (s.Phase == RemodelPhase.Failed)
            {
                yield return new("Try again", Command.GoOn);
                yield return new("Cancel", Command.Cancel);
            }
            else
            {
                foreach (var kind in new[] { RemodelPackKind.Standard, RemodelPackKind.Full })
                    if (s.Offer(kind) is { } pack && GetLabel(kind) is { } label)
                        yield return new($"{label} ({RemodelPackService.Size(pack.PackedBytes)})", kind == RemodelPackKind.Full ? Command.GetFull : Command.GetStandard);
                if (s.Look is RemodelLook.Unreachable or RemodelLook.NotPublished) yield return new("Look again", Command.Look);
                if (s.Installed is not null) yield return new("Remove the pack", Command.Remove);
            }
        }
        yield return new("Back", Command.Leave);
    }

    /// <summary>What getting this pack would be now; null when it is there already.</summary>
    private string? GetLabel(RemodelPackKind kind)
    {
        string name = kind == RemodelPackKind.Full ? "full pack" : "standard pack";
        if (Status.Installed is not { } have) return "Get the " + name;
        if (have.PackKind != kind) return "Change to the " + name;
        if (Status.Newer is not null) return "Get the new version";
        return Status.Damage.Length > 0 && !Status.RestartNeeded ? $"Get the {name} again" : null;
    }

    // ── words ───────────────────────────────────────────────────────────────

    public string Subtitle => Asking switch
    {
        Command.Cancel => "Stop this download?",
        Command.Remove => "Remove the pack?",
        _ => "New models for the ships. Free, and only for the eye: the game plays the same.",
    };

    public static string KindName(RemodelPackKind kind) => kind == RemodelPackKind.Full ? "Full pack" : "Standard pack";

    public IReadOnlyList<Line> Lines()
    {
        var s = Status;
        var lines = new List<Line>();
        void Say(string text, Tone tone = Tone.Body) { if (text.Length > 0) lines.Add(new(text, tone)); }

        if (Asking == Command.Cancel)
        {
            Say("What has come so far is deleted. " + (s.Installed is null ? "Nothing else changes." : "The pack you have now stays."));
            Say("Pause keeps it, also when you close the game.", Tone.Dim);
            return lines;
        }
        if (Asking == Command.Remove)
        {
            Say("Your ships have the classic look again. You can get the pack again at any time.");
            return lines;
        }
        if (s.OwnFolder)
        {
            Say("The game uses a folder with remodelled ships that was set by hand (ALLEGIANCE_REMODEL_PACK_PATH).", Tone.Strong);
            Say("It wins over every download, and the game never changes it. Take the setting away to get a pack here.");
            return lines;
        }

        Say(s.Damage, Tone.Warning);
        if (s.Busy || s.Phase == RemodelPhase.Failed)
        {
            Say(s.Kind is { } kind ? KindName(kind) + (s.Version.Length > 0 ? ", version " + s.Version : "") : "", Tone.Strong);
            foreach (string text in Progress(s)) Say(text);
            Say(s.Problem, Tone.Warning);
            Say(s.Phase switch
            {
                RemodelPhase.Paused => "Paused. What has come so far is kept, also when you close the game.",
                RemodelPhase.PausedForMatch => "Paused while you are in a match.",
                RemodelPhase.Retrying => "The game tries again by itself.",
                RemodelPhase.Failed => "What has come so far is kept. \"Try again\" goes on from there.",
                _ => "You can leave this screen and play. During a match the download waits.",
            }, Tone.Dim);
            return lines;
        }

        if (s.Installed is { } have)
        {
            Say($"Installed: {KindName(have.PackKind)}, version {have.Version}", Tone.Strong);
            if (s.RestartNeeded) Say("Close the game and start it again: then your ships have the new look.", Tone.Warning);
            else if (s.Damage.Length == 0 && LookKey.Length > 0) Say($"{LookKey} changes between the new and the original look of the whole game, also in a match.");
        }
        else if (CameWithGame && !s.RestartNeeded) Say("The new ships came with the game. Only the full pack adds something: larger textures.", Tone.Strong);
        else if (s.RestartNeeded) Say("The pack is removed. After the next start of the game all ships have the classic look.", Tone.Strong);
        Say(s.Problem, Tone.Warning);
        if (s.Newer is { } newer) Say($"A newer version is there: {newer.Version}", Tone.Strong);

        switch (s.Look)
        {
            case RemodelLook.Published:
                if (s.Standard is { } standard && GetLabel(RemodelPackKind.Standard) is not null)
                    Say("Standard pack: all models in full quality, with smaller textures. " + Needs(standard));
                if (s.Full is { } full && GetLabel(RemodelPackKind.Full) is not null)
                    Say("Full pack: the same models with the largest textures. " + Needs(full));
                if (s.Installed is null) Say("You need only one of them, and you can change later.", Tone.Dim);
                break;
            case RemodelLook.NotPublished: Say("The packs are not published yet.", Tone.Strong); break;
            case RemodelLook.Unreachable: Say("The game could not find out which packs there are. Is the internet connection up?", Tone.Warning); break;
            case RemodelLook.NoKey: Say("This version of the game cannot check packs, so it does not download any.", Tone.Strong); break;
            default: Say("Looking which packs there are..."); break;
        }
        return lines;
    }

    private static string Needs(RemodelPackManifest pack)
        => $"{RemodelPackService.Size(pack.PackedBytes)} to download; needs {RemodelPackService.Size(RemodelPackService.RoomFor(pack))} of free disk space.";

    /// <summary>How much of the bar is full, or null without a bar.</summary>
    public float? Bar => Asking == Command.None && !Status.OwnFolder && (Status.Busy || Status.Phase == RemodelPhase.Failed) && Status.Total > 0
        ? Math.Clamp((float)((double)Status.Done / Status.Total), 0f, 1f) : null;

    private static IEnumerable<string> Progress(RemodelStatus s)
    {
        string part = s.Parts > 1 ? $"Part {s.Part} of {s.Parts}. " : "";
        if (s.Phase == RemodelPhase.Preparing) { yield return "Getting ready..."; yield break; }
        if (s.Total <= 0) yield break;
        string amount = $"{Megabytes(s.Done)} of {Megabytes(s.Total)} MB ({Percent(s)} %)";
        yield return s.Phase switch
        {
            RemodelPhase.Unpacking => amount + ". " + part + "Unpacking...",
            RemodelPhase.Checking => "Checking the files: " + amount,
            _ => amount + (s.Phase == RemodelPhase.Downloading && s.SecondsLeft is { } left ? ", " + TimeLeft(left) : "") + (part.Length > 0 ? ". " + part.TrimEnd(' ', '.') : ""),
        };
    }

    private static string Megabytes(long bytes) => (bytes / 1e6).ToString("N0", CultureInfo.InvariantCulture);
    private static int Percent(RemodelStatus s) => s.Total <= 0 ? 0 : (int)Math.Clamp(100d * s.Done / s.Total, 0, 100);

    public static string TimeLeft(double seconds)
    {
        if (seconds < 50) return "less than a minute left";
        int minutes = (int)Math.Ceiling(seconds / 60 - 0.2);
        if (minutes < 60) return $"about {minutes} minute{(minutes == 1 ? "" : "s")} left";
        return minutes < 48 * 60 ? $"about {minutes / 60} h {minutes % 60} min left" : "more than two days left";
    }

    // ── the short forms ─────────────────────────────────────────────────────

    /// <summary>The state in a few words, for the options row and the graphics panel.</summary>
    public static string Short(RemodelStatus s, bool cameWithGame = false) => s switch
    {
        { OwnFolder: true } => "your own folder",
        { Phase: RemodelPhase.Paused } => $"paused at {Percent(s)} %",
        { Phase: RemodelPhase.PausedForMatch } => $"waits during the match, {Percent(s)} %",
        { Phase: RemodelPhase.Failed } => "download stopped",
        { Phase: RemodelPhase.Checking } => "checking the files",
        { Busy: true } => $"downloading, {Percent(s)} %",
        { RestartNeeded: true, Installed: not null } => "ready, start the game again",
        { Damage.Length: > 0 } => "damaged",
        { Newer: not null } => "newer version available",
        { Installed: { } have } => $"{KindName(have.PackKind).ToLowerInvariant()} installed",
        _ when cameWithGame => "came with the game",
        { Look: RemodelLook.NotPublished } => "not published yet",
        { Look: RemodelLook.NoKey } => "not in this version",
        { Look: RemodelLook.Unreachable } => "cannot be reached",
        { Look: RemodelLook.Published } => "not installed (free download)",
        _ => "not installed",
    };

    /// <summary>The buttons beside the main menu, or none. The offer itself can be dismissed; a download under way, a pack that waits for a
    /// restart and a damaged one are news of something the player chose, so they show for as long as they last.</summary>
    public static (string? Label, bool Dismissable) MainMenu(RemodelStatus s, bool dismissed) => s switch
    {
        { OwnFolder: true } => (null, false),
        { Busy: true } or { Phase: RemodelPhase.Failed } or { RestartNeeded: true, Installed: not null } or { Damage.Length: > 0 } => ("Remodels: " + Brief(s), false),
        { Installed: null, RestartNeeded: false, Look: RemodelLook.Published } when !dismissed => ("Remodelled ships", true),
        _ => (null, false),
    };

    private static string Brief(RemodelStatus s) => s.Busy && s.Phase is not (RemodelPhase.Paused or RemodelPhase.Checking) ? $"{Percent(s)} %"
        : s.Phase == RemodelPhase.Paused ? "paused" : s.Phase == RemodelPhase.Checking ? "checking" : s.Phase == RemodelPhase.Failed ? "stopped"
        : s.RestartNeeded ? "restart game" : "damaged";

    public const string DismissLabel = "Don't show again";

    // ── places, shared by drawing and pointer ───────────────────────────────

    /// <summary>The offer lies right of the native column, level with the last rows before "Exit" that leave it room below Quick play; null where
    /// the window has none.</summary>
    public static IntroRect[] MainMenuPlaces(float w, float h, IntroEntry[] entries, int count)
    {
        int row = Array.FindIndex(entries, e => e.Command == IntroCommand.Options);
        if (row < 0 || row + count > entries.Length || QuickPlayScreenModel.Entry(w, h, entries) is not { } quick) return [];
        var rows = IntroScreenModel.MainLayout(w, h, entries).Rows;
        const float wide = 250f, edge = 12f;
        float width = Math.Min(wide, w - edge - quick.X);
        if (width < 170f) return [];
        return [.. Enumerable.Range(row, count).Select(i => new IntroRect(quick.X, rows[i].Y, width, rows[i].Height))];
    }

    public static float TextTop(float height) => Math.Max(124f, height * .22f);

    /// <summary>The buttons stand at one place whatever the text above says, so that nothing moves under the pointer while a download runs.</summary>
    public float ButtonsTop(float height) => Math.Min(height - 66f - Math.Max(4, Buttons.Count) * RowStep, TextTop(height) + 12 * TextStep);

    public IntroRect Row(int row, float width, float height)
    {
        float wide = Math.Min(width - 80f, 460f);
        return new((width - wide) / 2f, ButtonsTop(height) + row * RowStep, wide, RowStep - 6f);
    }

    public int Hit(float x, float y, float width, float height)
        => IntroScreenModel.HitRow(Enumerable.Range(0, Buttons.Count).Select(i => Row(i, width, height)).ToArray(), x, y);

    /// <summary>The bar, right above the buttons.</summary>
    public IntroRect BarPlace(float width, float height)
    {
        float wide = Math.Min(width - 80f, 700f);
        return new((width - wide) / 2f, ButtonsTop(height) - BarHeight - 22f, wide, BarHeight);
    }
}
