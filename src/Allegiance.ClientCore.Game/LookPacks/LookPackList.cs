using Allegiance.ClientCore.MonoGame.Assets;

namespace Allegiance.ClientCore.MonoGame.LookPacks;

/// <summary>MA-047 — the player's packs: which were found, which are on, and in what order. Files are checked on one worker
/// thread, a pack at a time; everything else belongs to the game thread. Turning a pack off never waits.</summary>
public sealed class LookPackList
{
    private sealed class Item(LookPack pack)
    {
        public LookPack Pack = pack;
        public bool On;
        public LookPackReport? Report;
        public Task<LookPackReport>? Checking;
    }

    private readonly List<Item> _items;
    /// <summary>What <c>player.json</c> keeps, the winner last. A pack that is away for now stays in it.</summary>
    private readonly List<string> _on;
    private readonly Lazy<LookArtIndex> _game;
    private readonly Action<string> _log;
    private readonly string _folder;
    private Task _worker = Task.CompletedTask;
    private bool _changed;
    private LookPackReport?[] _inUse = [];

    /// <summary>The folder beside <c>player.json</c>.</summary>
    public static string DefaultFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(IntroPreferences.FilePath))!, "look-packs");

    public LookPackList(string folder, IEnumerable<string>? on, Func<LookArtIndex> game, Action<string>? log = null)
    {
        _log = log ?? Console.WriteLine;
        _game = new(game);
        _folder = folder;
        _items = LookPack.ReadAll(folder, _log).Select(p => new Item(p)).ToList();
        _on = (on ?? []).Where(id => !string.IsNullOrEmpty(id)).Distinct().Take(4 * LookPack.MaxPacks).ToList();
        foreach (var item in _items)
        {
            _log($"[packs] found '{LookPack.Shown(item.Pack.Id)}': " + (item.Pack.Problem is { } problem ? "refused. " + problem : $"{Title(item.Pack)}, {item.Pack.Files.Count} file(s)"));
            if (item.On = _on.Contains(item.Pack.Id)) Check(item);
        }
        foreach (string id in _on.Where(id => _items.All(i => i.Pack.Id != id))) _log($"[packs] '{LookPack.Shown(id)}' is turned on but is not in the folder");
    }

    public int Count => _items.Count;
    public IReadOnlyList<string> On => _on;
    /// <summary>The packs that are on and usable; null when there are none.</summary>
    public LookPackSet? Active { get; private set; }

    private void Check(Item item)
    {
        if (item.Pack.Problem is not null) return;
        var pack = item.Pack;
        var check = _worker.ContinueWith(_ => LookPackCheck.Run(pack, _game.Value), TaskScheduler.Default);
        _worker = check.ContinueWith(static t => { _ = t.Exception; }, TaskScheduler.Default);
        item.Checking = check;
    }

    /// <summary>Check the packs that are off too, so that the list can say what is wrong with them.</summary>
    public void CheckAll()
    {
        foreach (var item in _items) if (item.Report is null && item.Checking is null) Check(item);
    }

    /// <summary>Turn a pack on or off. On means last, so it wins; its files are read afresh, since they may have been repaired.</summary>
    public void Toggle(int index)
    {
        var item = _items[index];
        _on.Remove(item.Pack.Id);
        if (item.On = !item.On)
        {
            _on.Add(item.Pack.Id);
            item.Report = null;
            item.Pack = LookPack.Read(new DirectoryInfo(Path.Combine(_folder, item.Pack.Id)));
            Check(item);
        }
        else item.Report = Quiet(item.Report);
        _changed = true;
    }

    /// <summary>A pack that is off keeps no decoded sounds; turning it on decodes them again.</summary>
    private static LookPackReport? Quiet(LookPackReport? report) => report is null ? null : report with { Sounds = LookPackReport.Refused("").Sounds };

    /// <summary>Take over finished checks. True when <see cref="Active"/> is another set now.</summary>
    public bool Update()
    {
        foreach (var item in _items)
        {
            if (item.Checking is not { IsCompleted: true } done) continue;
            item.Checking = null;
            item.Report = done.IsCompletedSuccessfully ? done.Result : LookPackReport.Refused("The game's own art could not be read to compare it.");
            if (item.Report.Problem is { } problem) _log($"[packs] '{LookPack.Shown(item.Pack.Id)}' refused. {problem}");
            if (item.On) _changed = true; else item.Report = Quiet(item.Report);
        }
        if (!_changed) return false;
        _changed = false;
        var active = _on.Select(id => _items.Find(i => i.On && i.Pack.Id == id)).OfType<Item>().Where(i => i.Report is { Problem: null }).ToArray();
        if (active.Select(i => i.Report).SequenceEqual(_inUse)) return false;
        _inUse = [.. active.Select(i => i.Report)];
        Active = active.Length == 0 ? null : new(active.Select(i => (i.Pack, i.Report)), _game.Value);
        _log("[packs] in use: " + (active.Length == 0 ? "none" : string.Join(", ", active.Select(i => LookPack.Shown(i.Pack.Id)))));
        return true;
    }

    /// <summary>For recorded runs, which need the same picture every time: wait for the checks.</summary>
    public bool Finish()
    {
        _worker.Wait();
        return Update();
    }

    private static string Title(LookPack pack) => $"{pack.Name} {pack.Version} by {pack.Author} ({pack.Licence})";

    /// <summary>The line for the list, and what there is to say about the pack. <c>Bad</c>: it is refused.</summary>
    public (string Label, string Note, bool Bad) Row(int index)
    {
        var item = _items[index];
        var pack = item.Pack;
        string? problem = pack.Problem ?? item.Report?.Problem;
        string label = $"Look pack: {(problem is not null ? "Refused" : item.On ? "On" : "Off")} - {pack.Name}";
        if (problem is not null) return (label, problem, true);
        var notes = new List<string>();
        if (item.Report is null) notes.Add("Checking its files...");
        if (item.On && Active is { } set)
            foreach (var (winner, files) in set.ReplacedFilesOf(pack))
                notes.Add($"'{winner.Name}' was turned on later and wins for {files} file(s).");
        notes.Add($"Version {pack.Version} by {pack.Author}, licence {pack.Licence}.");
        if (item.Report?.Unused is { Count: > 0 } unused)
            notes.Add($"{unused.Count} of {pack.Files.Count} files change nothing in this game: {string.Join(", ", unused.Take(3))}{(unused.Count > 3 ? ", ..." : "")}.");
        return (label, string.Join(" ", notes), false);
    }
}
