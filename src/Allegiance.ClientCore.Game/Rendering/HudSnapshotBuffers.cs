using System.Collections;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HUD-11 — a caller-owned, frame-to-frame reused list view. The HUD
/// snapshot needs a stable <see cref="IReadOnlyList{T}"/> for the renderer, but
/// at 107v107 (~214 contacts) copying <c>context.Contacts.ToArray()</c> every
/// frame allocates a fresh array per frame. A <see cref="SnapshotList{T}"/>
/// keeps its backing array and only grows when the source gets bigger; its
/// contents are overwritten in place. Ownership is the caller's, exactly like
/// HUD-4's <c>_drawRadarContactsBuffer</c> attempt: a model is valid for the
/// frame that produced it and must not be retained across a later snapshot.
/// </summary>
public sealed class SnapshotList<T> : IReadOnlyList<T>
{
    private T[] _items = Array.Empty<T>();

    public int Count { get; private set; }
    public T this[int index] => _items[index];

    /// <summary>The live backing array (reused; length is capacity, not count).</summary>
    public T[] Buffer => _items;

    /// <summary>Copy <paramref name="source"/> into the reused buffer and return
    /// this view. No allocation once the buffer is large enough.</summary>
    public SnapshotList<T> Set(IReadOnlyList<T> source)
    {
        int count = source.Count;
        if (_items.Length < count)
        {
            int capacity = Math.Max(8, _items.Length * 2);
            while (capacity < count) capacity *= 2;
            _items = new T[capacity];
        }
        for (int i = 0; i < count; i++) _items[i] = source[i];
        Count = count;
        return this;
    }

    public IEnumerator<T> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return _items[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// HUD-11 — long-lived per-client snapshot scratch: the radar-contact list, the
/// inventory-pane row list and the HUD-5b radar label cache. Passing one of
/// these to <see cref="HudModel.Create(HudFrame?, HudContext?, HudSnapshotBuffers?)"/>
/// makes <c>HudModel.Create</c> copy into reused buffers instead of allocating
/// arrays every frame, and gives <see cref="HudElements"/> the same per-contact
/// label cache the renderer already uses.
/// </summary>
public sealed class HudSnapshotBuffers
{
    public SnapshotList<string> CommandLines { get; } = new();
    public SnapshotList<HudContact> Contacts { get; } = new();
    public SnapshotList<HudInventoryRow> InventoryRows { get; } = new();
    public SnapshotList<Flight.WeaponStatusRow> WeaponSystems { get; } = new();
    public SnapshotList<HudNotice> Notices { get; } = new();
    private HudConsoleText? _sourceConsole, _console;
    private HudInventoryPane? _inventory;

    private HudChat? _sourceChat, _chat;
    private readonly SnapshotList<string> _chatLines = new();
    private readonly SnapshotList<HudColor?> _chatColors = new();
    private readonly SnapshotList<bool> _chatLeaders = new();
    public HudChat CaptureChat(HudChat source)
    {
        _chatLines.Set(source.Lines);
        if (source.LineColors is { } colors) _chatColors.Set(colors);
        if (source.LeaderLines is { } leaders) _chatLeaders.Set(leaders);
        if (!ReferenceEquals(_sourceChat, source) || _chat is null)
        {
            _sourceChat = source;
            _chat = source with { Lines = _chatLines,
                LineColors = source.LineColors is null ? null : _chatColors,
                LeaderLines = source.LeaderLines is null ? null : _chatLeaders };
        }
        _chat.AdvanceAnimation(source.NowSeconds, source.ComposeProgress);
        return _chat;
    }

    public HudInventoryPane CaptureInventory(HudInventoryPane source)
    {
        InventoryRows.Set(source.Rows);
        // Rows already have frame-owned lifetime. Keep their wrapper too when
        // its only other field (the ship name) has not changed.
        if (_inventory is null || _inventory.ShipName != source.ShipName)
            _inventory = source with { Rows = InventoryRows };
        return _inventory;
    }

    public HudConsoleText CaptureConsole(HudConsoleText source)
    {
        if (ReferenceEquals(_sourceConsole, source) && _console is { } previous
            && Same(source.OrdinaryTips, previous.OrdinaryTips) && Same(source.CriticalTips, previous.CriticalTips)) return previous;
        _sourceConsole = source;
        return _console = source with
        {
            OrdinaryTips = Array.AsReadOnly(source.OrdinaryTips.ToArray()),
            CriticalTips = Array.AsReadOnly(source.CriticalTips.ToArray())
        };
    }

    private static bool Same<T>(IReadOnlyList<T> a, IReadOnlyList<T> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (!EqualityComparer<T>.Default.Equals(a[i], b[i])) return false;
        return true;
    }

    public RadarLabelCache RadarLabels { get; } = new();
}
