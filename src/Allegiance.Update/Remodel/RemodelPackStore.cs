using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Allegiance.Update.Remodel;

/// <summary>RP1 — <c>current.json</c>: which installed pack the game uses. Replacing this one file is the switch.</summary>
/// <param name="Folder">The pack's folder, beside this file.</param>
/// <param name="Previous">The pack before it. It stays until the new one has been opened once.</param>
/// <param name="Attempts">Starts that began to open the new pack and did not finish.</param>
public sealed record RemodelInstall(string Folder, string Kind, string Name, string Version, string? Previous = null, bool Opened = false, int Attempts = 0)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public RemodelPackKind PackKind => Kind == "full" ? RemodelPackKind.Full : RemodelPackKind.Standard;
}

/// <summary>RP1 — a download that is under way, so that it goes on after a restart.</summary>
/// <param name="PartsDone">Parts that are unpacked and checked.</param>
/// <param name="Paused">The player paused it; it stays paused after a restart.</param>
public sealed record RemodelJob(string Kind, int PartsDone = 0, bool Paused = false);

/// <summary>
/// RP1 — the packs on the disk, in <c>packs/remodel</c> beside <c>player.json</c>:
/// <c>current.json</c>, one folder and one <c>.index</c> file per installed pack, and <c>work</c> for a pack that is still coming in.
/// Nothing outside this folder is ever written or deleted. A folder the player named with <c>ALLEGIANCE_REMODEL_PACK_PATH</c> is not in here.
/// </summary>
public sealed partial class RemodelPackStore(string root)
{
    public const int MaxAttempts = 2;
    public string Root { get; } = Path.GetFullPath(root);
    public string Work => Path.Combine(Root, "work");
    private string CurrentFile => Path.Combine(Root, "current.json");
    private string IndexFile(string folder) => Path.Combine(Root, folder + ".index");
    public string FolderOf(string name) => Path.Combine(Root, name);

    // Allegiance.Core.ExternalPaths reads the same file with the same rule.
    [GeneratedRegex(@"\A(?:standard|full)-[0-9.]{1,30}-[0-9a-f]{8}\z")] private static partial Regex FolderName();

    /// <summary>The installed pack, or null when there is none (or the file cannot be used).</summary>
    public RemodelInstall? Read()
    {
        try
        {
            var install = JsonSerializer.Deserialize(File.ReadAllBytes(CurrentFile), RemodelPackJson.Default.RemodelInstall);
            if (install?.Folder is null || !FolderName().IsMatch(install.Folder) || install.Version is null || install.Name is null) return null;
            return install.Previous is { } previous && !FolderName().IsMatch(previous) ? install with { Previous = null } : install;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private void Write(RemodelInstall install)
        => UpdateState.AtomicWrite(CurrentFile, JsonSerializer.SerializeToUtf8Bytes(install, RemodelPackJson.Default.RemodelInstall));

    /// <summary>All files there, with their right sizes? Quick enough for every start.</summary>
    public string? QuickCheck(string folder)
    {
        try
        {
            if (!Directory.Exists(FolderOf(folder))) return "its folder is gone";
            return RemodelPackArchive.Verify(FolderOf(folder), RemodelPackFormat.ParseIndex(File.ReadAllBytes(IndexFile(folder))), contents: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or RemodelPackException) { return "its file list cannot be read"; }
    }

    /// <summary>At the start of the game: the folder to use, or null for the classic look, and one line when something is wrong. A new pack that
    /// is damaged, or that two starts could not open, gives way to the one before it.</summary>
    public (string? Folder, string? Problem) Open()
    {
        if (Read() is not { } current) return (null, null);
        string? wrong = !current.Opened && current.Attempts >= MaxAttempts ? "it could not be opened" : QuickCheck(current.Folder);
        try
        {
            if (wrong is null)
            {
                if (!current.Opened) Write(current with { Attempts = current.Attempts + 1 });
                return (FolderOf(current.Folder), null);
            }
            if (current.Previous is { } previous && QuickCheck(previous) is null)
            {
                // Its kind is in its name; its version, too.
                string[] parts = previous.Split('-');
                Write(new(previous, parts[0], current.Name, parts[1], Opened: true));
                return (FolderOf(previous), $"The new remodel pack is damaged ({wrong}). The one before it is used again.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (wrong is null) return (FolderOf(current.Folder), null);   // a folder nobody can write to: use what is there
        }
        return (null, $"The remodel pack is damaged ({wrong}). The classic look is shown.");
    }

    /// <summary>The game has loaded the pack: the one before it may go.</summary>
    /// <returns>True when a new pack was opened for the first time and none was there before it.</returns>
    public bool Opened(string folder)
    {
        if (Read() is not { Opened: false } current || FolderOf(current.Folder) != folder) return false;
        try { Write(current with { Opened = true, Previous = null, Attempts = 0 }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        return current.Previous is null;
    }

    /// <summary>Moves the finished folder in and switches over. Until the last line the old state stands.</summary>
    public void Install(string finished, byte[] index, RemodelPackManifest manifest)
    {
        string folder = $"{manifest.Kind}-{manifest.Version}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}";
        File.WriteAllBytes(IndexFile(folder), index);
        for (int attempt = 1; ; attempt++)
            try { Directory.Move(finished, FolderOf(folder)); break; }
            catch (IOException) when (attempt < 5) { Thread.Sleep(200 * attempt); }   // a virus scanner may still hold a file
        var old = Read();
        // A pack that was never opened is not worth keeping: the last one that worked is.
        string? previous = old is null ? null : old.Opened ? old.Folder : old.Previous;
        Write(new(folder, manifest.Kind, manifest.Name, manifest.Version, previous));
    }

    /// <summary>Forgets the installed pack. Its files go with <see cref="CleanUp"/>.</summary>
    public void Forget() => File.Delete(CurrentFile);

    /// <summary>Deletes packs nobody refers to any more. Only folders with the names this class gives.</summary>
    /// <param name="inUse">The folder this game reads from now, or null.</param>
    public void CleanUp(string? inUse)
    {
        if (!Directory.Exists(Root)) return;
        // Not "none installed" because it could not be read: then nothing may be deleted.
        var current = Read();
        if (current is null && File.Exists(CurrentFile)) return;
        try
        {
            foreach (string path in Directory.EnumerateDirectories(Root))
            {
                string name = Path.GetFileName(path);
                if (!FolderName().IsMatch(name) || name == current?.Folder || name == current?.Previous || path == inUse) continue;
                try { Directory.Delete(path, true); File.Delete(IndexFile(name)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // again at the next start
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ── the work folder ─────────────────────────────────────────────────────
    public string WorkFiles => Path.Combine(Work, "files");
    /// <summary>The part that is being fetched. Its number is in the name, so that a left-over is never taken for the next one.</summary>
    public string WorkPart(int number) => Path.Combine(Work, $"part-{number + 1:00}");
    public bool HasJob => File.Exists(JobFile);
    private string JobFile => Path.Combine(Work, "job.json");
    private string EnvelopeFile => Path.Combine(Work, "pack.json");
    private string ListFile => Path.Combine(Work, "files.txt");

    public void BeginJob(RemodelJob job, byte[] envelope, byte[] index)
    {
        ClearJob();
        Directory.CreateDirectory(WorkFiles);
        UpdateState.AtomicWrite(EnvelopeFile, envelope);
        UpdateState.AtomicWrite(ListFile, index);
        WriteJob(job);
    }

    public void WriteJob(RemodelJob job) => UpdateState.AtomicWrite(JobFile, JsonSerializer.SerializeToUtf8Bytes(job, RemodelPackJson.Default.RemodelJob));

    public (RemodelJob Job, byte[] Envelope, byte[] Index)? ReadJob()
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(JobFile), RemodelPackJson.Default.RemodelJob) is { Kind: "standard" or "full", PartsDone: >= 0 } job
                ? (job, File.ReadAllBytes(EnvelopeFile), File.ReadAllBytes(ListFile)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public void ClearJob()
    {
        if (Directory.Exists(Work)) Directory.Delete(Work, true);
    }
}
