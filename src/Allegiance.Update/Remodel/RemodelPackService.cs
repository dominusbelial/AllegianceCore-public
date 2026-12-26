using System.Diagnostics;
using System.Security.Cryptography;

namespace Allegiance.Update.Remodel;

public enum RemodelPhase { Idle, Preparing, Downloading, Unpacking, Checking, Retrying, Paused, PausedForMatch, Failed }

/// <summary>What is known about the packs at the address.</summary>
public enum RemodelLook { Unknown, Looking, Published, NotPublished, Unreachable, NoKey }

/// <summary>RP1 — everything the menu shows, as one picture that never changes. Made by the worker, read by the game each frame.</summary>
public sealed record RemodelStatus
{
    public RemodelPhase Phase { get; init; }
    /// <summary>The pack that is coming in; null when none is.</summary>
    public RemodelPackKind? Kind { get; init; }
    public string Version { get; init; } = "";
    /// <summary>Bytes of this phase: downloaded, or checked at the end.</summary>
    public long Done { get; init; }
    public long Total { get; init; }
    public double? SecondsLeft { get; init; }
    public int Part { get; init; }
    public int Parts { get; init; }
    /// <summary>Why it stopped or waits, for the player.</summary>
    public string Problem { get; init; } = "";
    public RemodelLook Look { get; init; }
    public RemodelPackManifest? Standard { get; init; }
    public RemodelPackManifest? Full { get; init; }
    public RemodelInstall? Installed { get; init; }
    /// <summary>What the game uses now differs from what is installed.</summary>
    public bool RestartNeeded { get; init; }
    /// <summary>The player named a folder of their own. Then nothing here is offered, written or deleted.</summary>
    public bool OwnFolder { get; init; }
    /// <summary>What was wrong with the installed pack at the start of the game.</summary>
    public string Damage { get; init; } = "";

    public bool Busy => Phase is not (RemodelPhase.Idle or RemodelPhase.Failed);
    public RemodelPackManifest? Offer(RemodelPackKind kind) => kind == RemodelPackKind.Full ? Full : Standard;
    /// <summary>A newer version of the installed kind, or null.</summary>
    public RemodelPackManifest? Newer => Installed is { } have && Offer(have.PackKind) is { } offer && UpdateVersionGate.IsNewer(offer.Version, have.Version) ? offer : null;
}

public sealed record RemodelPackServiceOptions
{
    /// <summary><c>packs/remodel</c> beside <c>player.json</c>.</summary>
    public required string Root { get; init; }
    /// <summary>Null when this copy of the game has no key: then nothing can be checked and nothing is offered.</summary>
    public string? PublicKeyPem { get; init; }
    public required Func<RemodelPackSource> Source { get; init; }
    /// <summary>The installed folder this game reads from; null = classic look or a folder of the player's own.</summary>
    public string? InUse { get; init; }
    public bool OwnFolder { get; init; }
    public string Damage { get; init; } = "";
    public Action<string> Log { get; init; } = _ => { };
    // ── for tests ──
    internal Func<string, long> FreeSpace { get; init; } = DiskSpace;
    internal IReadOnlyList<TimeSpan> RetryAfter { get; init; } = [.. new[] { 2, 5, 15, 30, 60, 120 }.Select(s => TimeSpan.FromSeconds(s))];
    internal TimeSpan Silence { get; init; } = TimeSpan.FromSeconds(30);
    internal Func<string, Stream>? CreateFile { get; init; }

    private static long DiskSpace(string folder)
    {
        try { return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(folder)! : folder).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return long.MaxValue; }   // a network share: the disk itself will say
    }
}

/// <summary>
/// RP1 — downloads and installs a remodel pack while the game runs. All work is on one thread of its own that takes at most half of its time;
/// every public method only sets a wish and returns at once. One part at a time is fetched, checked, unpacked into the work folder and
/// deleted, so the disk never holds the pack twice. Then every file is read again, and one small file is replaced: that is the switch.
/// </summary>
public sealed class RemodelPackService : IDisposable
{
    private const int Piece = 128 * 1024;
    /// <summary>Room that must stay free besides the pack.</summary>
    public const long Reserve = 256L * 1024 * 1024;

    private readonly RemodelPackServiceOptions _o;
    private readonly RemodelPackStore _store;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _quit = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<RemodelPackKind, byte[]> _envelopes = [];
    private volatile RemodelStatus _status;
    private CancellationTokenSource? _stop;
    private Thread? _worker;
    private Task _looking = Task.CompletedTask, _tidy = Task.CompletedTask;
    private readonly string? _startedWith;
    private RemodelInstall? _installed;
    private bool _paused, _inMatch, _goOn, _cancel, _disposed;
    private double _bytesPerSecond, _workMilliseconds;
    private long _publishedAt;

    public RemodelPackService(RemodelPackServiceOptions options)
    {
        _o = options;
        _store = new(options.Root);
        _status = new() { OwnFolder = options.OwnFolder, Damage = options.Damage, Look = options.PublicKeyPem is null ? RemodelLook.NoKey : RemodelLook.Unknown };
        if (options.OwnFolder) return;
        _installed = _store.Read();
        _startedWith = _installed?.Folder;
        Show(s => s);
        _tidy = Task.Run(Tidy);
        // A download the player started goes on by itself; one that was paused stays paused.
        if (_store.HasJob && options.PublicKeyPem is not null) Run(null);
    }

    public RemodelStatus Status => _status;
    public string Root => _store.Root;

    /// <summary>The room a pack needs while it is installed.</summary>
    public static long RoomFor(RemodelPackManifest pack) => pack.UnpackedBytes + pack.FileCount * 4096L + pack.Parts.Max(p => p.Size) + Reserve;

    // ── what the game may ask for ───────────────────────────────────────────

    /// <summary>Asks the address which packs there are: two small files. Nothing else is fetched.</summary>
    public void Look()
    {
        lock (_gate)
        {
            if (_disposed || _o.OwnFolder || _o.PublicKeyPem is null || _status.Look == RemodelLook.Looking) return;
            Show(s => s with { Look = RemodelLook.Looking });
            _looking = _looking.ContinueWith(_ => LookAsync(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    /// <summary>Starts a download. Only the player's own choice may call this.</summary>
    public void Start(RemodelPackKind kind)
    {
        lock (_gate)
        {
            if (_disposed || _o.OwnFolder || _status.Busy || _status.Offer(kind) is null) return;
            Run(kind);
        }
    }

    public void Pause() { lock (_gate) if (_status.Busy) { _paused = true; Monitor.PulseAll(_gate); } }

    /// <summary>Goes on after a pause, during a match (for this match), or after a failure.</summary>
    public void Resume()
    {
        lock (_gate)
        {
            _paused = false;
            if (_inMatch) _goOn = true;
            if (_status.Phase == RemodelPhase.Failed && !_disposed && !_o.OwnFolder) Run(_status.Kind);
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Stops and deletes what has come so far. The installed pack is not touched.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            if (_status.Phase == RemodelPhase.Failed && !_disposed) Run(_status.Kind);   // its thread has ended; the new one only cleans up
            else if (!_status.Busy) return;
            _cancel = true;
            _stop?.Cancel();
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Back to the classic look at the next start. What the game is using now is deleted then, everything else at once.</summary>
    public void Remove()
    {
        lock (_gate)
        {
            if (_disposed || _o.OwnFolder || _status.Installed is null) return;
            try { _store.Forget(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Show(s => s with { Problem = "The pack cannot be removed: " + e.Message }); return; }
            _installed = null;
            Show(s => s with { Damage = "", Problem = "" });
            _o.Log("[remodel] pack removed");
            if (!_status.Busy) _tidy = _tidy.ContinueWith(_ => Tidy(), TaskScheduler.Default);
        }
    }

    /// <summary>Told every frame. The download waits while the player is in a match, unless they said "go on".</summary>
    public void InMatch(bool value)
    {
        if (_inMatch == value) return;
        lock (_gate)
        {
            _inMatch = value;
            _goOn = false;
            Monitor.PulseAll(_gate);
        }
    }

    public void Dispose()
    {
        Thread? worker;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _quit.Cancel();
            _stop?.Cancel();
            Monitor.PulseAll(_gate);
            worker = _worker;
        }
        worker?.Join(TimeSpan.FromSeconds(3));
    }

    // ── looking ─────────────────────────────────────────────────────────────

    private async Task LookAsync()
    {
        var found = new Dictionary<RemodelPackKind, RemodelPackManifest>();
        var look = RemodelLook.NotPublished;
        try
        {
            using var source = _o.Source();
            foreach (var kind in Enum.GetValues<RemodelPackKind>())
                try
                {
                    byte[] envelope = await source.ReadAsync(RemodelPackFormat.EnvelopeName(kind), RemodelPackFormat.MaxEnvelopeBytes, _quit.Token).ConfigureAwait(false);
                    found[kind] = RemodelPackFormat.Open(envelope, _o.PublicKeyPem!, kind);
                    lock (_envelopes) _envelopes[kind] = envelope;
                }
                catch (RemodelPackException e) when (e.Missing) { }
        }
        catch (RemodelPackException e)
        {
            _o.Log("[remodel] " + e.Message);
            if (found.Count == 0) look = RemodelLook.Unreachable;
        }
        catch (OperationCanceledException) { return; }
        if (found.Count > 0) look = RemodelLook.Published;
        Show(s => s with { Look = look, Standard = found.GetValueOrDefault(RemodelPackKind.Standard), Full = found.GetValueOrDefault(RemodelPackKind.Full) });
    }

    /// <summary>Deletes packs that are not used any more, unless another copy of the game is at work here.</summary>
    private void Tidy()
    {
        try
        {
            if (!Directory.Exists(_store.Root)) return;
            using var ours = TakeLock();
            if (ours is not null) _store.CleanUp(_o.InUse);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _o.Log("[remodel] " + e.Message); }
    }

    private FileStream? TakeLock()
    {
        Directory.CreateDirectory(_store.Root);
        try { return new FileStream(Path.Combine(_store.Root, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    // ── the worker ──────────────────────────────────────────────────────────

    /// <param name="kind">A new download, or null: the one on the disk.</param>
    private void Run(RemodelPackKind? kind)
    {
        lock (_gate)
        {
            _cancel = _paused = false;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(_quit.Token);
            var stop = _stop.Token;
            Show(s => s with { Phase = RemodelPhase.Preparing, Kind = kind ?? s.Kind, Problem = "", Done = 0, Total = 0, SecondsLeft = null, Part = 0, Parts = 0 });
            _worker = new Thread(() => Work(kind, stop)) { IsBackground = true, Name = "remodel pack", Priority = ThreadPriority.BelowNormal };
            _worker.Start();
        }
    }

    private void Work(RemodelPackKind? kind, CancellationToken stop)
    {
        string? problem = null;
        FileStream? ours = null;
        try
        {
            _tidy.Wait(stop);
            ours = TakeLock() ?? throw new RemodelPackException("Another copy of the game is installing a remodel pack.");
            stop.ThrowIfCancellationRequested();
            using var source = _o.Source();
            byte[]? envelope = null;
            for (int renewed = 0; ; renewed++)
                try { Install(Begin(kind, source, stop, envelope), source, stop); break; }
                catch (Outdated e) when (renewed < 2)
                {
                    _o.Log("[remodel] the pack at the address is a new one; starting again with that");
                    (kind, envelope) = (e.Kind, e.Envelope);
                }
            lock (_gate)
            {
                _installed = _store.Read();
                Show(s => s with { Damage = "" });
            }
            _store.ClearJob();
            _store.CleanUp(_o.InUse);
            _o.Log("[remodel] pack installed; the game uses it after a restart");
        }
        catch (OperationCanceledException) { }
        catch (RemodelPackException e) { problem = e.Message; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { problem = IsDiskFull(e) ? "The disk is full. Make room, then try again." : "The pack cannot be written: " + e.Message; }
        // Whatever it was: the game goes on, and says so.
        catch (Exception e) { problem = "The pack cannot be installed: " + e.Message; }

        bool cancelled;
        lock (_gate) cancelled = _cancel;
        if (cancelled && ours is not null)
            try { _store.ClearJob(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _o.Log("[remodel] " + e.Message); }
        ours?.Dispose();
        if (problem is not null && !cancelled) _o.Log("[remodel] " + problem);
        lock (_gate)
        {
            _paused = _cancel = false;
            Show(s => problem is null || cancelled
                ? s with { Phase = RemodelPhase.Idle, Kind = null, Problem = "", SecondsLeft = null }
                : s with { Phase = RemodelPhase.Failed, Problem = problem, SecondsLeft = null });
        }
    }

    private sealed record Job(RemodelJob State, RemodelPackManifest Pack, IReadOnlyDictionary<string, RemodelPackFile> Index, byte[] IndexBytes);
    private sealed class Outdated(RemodelPackKind kind, byte[] envelope) : Exception("The pack was replaced by a new one just now. Please try again.")
    {
        public RemodelPackKind Kind => kind;
        public byte[] Envelope => envelope;
    }

    private Job Begin(RemodelPackKind? kind, RemodelPackSource source, CancellationToken stop, byte[]? envelope = null)
    {
        string key = _o.PublicKeyPem ?? throw new RemodelPackException("This copy of the game cannot check packs.");
        // What is on the disk goes on, if it is still the pack that is wanted; its signature is checked again.
        if (envelope is null && _store.ReadJob() is { } saved && (kind is null || saved.Job.Kind == RemodelPackFormat.KindName(kind.Value)))
            try
            {
                var pack = RemodelPackFormat.Open(saved.Envelope, key);
                if (saved.Job.PartsDone == pack.Parts.Count && !Directory.Exists(_store.WorkFiles))
                {
                    // Stopped just after the switch: there is nothing left to do.
                    _store.ClearJob();
                    throw new OperationCanceledException();
                }
                if (pack.Kind == saved.Job.Kind && saved.Job.PartsDone <= pack.Parts.Count)
                {
                    if (saved.Job.Paused && kind is null) lock (_gate) _paused = true;
                    var goOn = new Job(saved.Job, pack, RemodelPackFormat.ReadIndex(saved.Index, pack), saved.Index);
                    Show(s => s with { Kind = pack.PackKind, Version = pack.Version, Total = pack.PackedBytes, Parts = pack.Parts.Count, Done = Fetched(goOn, goOn.State.PartsDone) });
                    return goOn;
                }
            }
            catch (RemodelPackException e) { _o.Log("[remodel] the download on the disk cannot be used: " + e.Message); }
        if (kind is null)
        {
            _store.ClearJob();
            throw new RemodelPackException("The earlier download cannot be used. Please start again.");
        }
        if (envelope is null) lock (_envelopes) _envelopes.TryGetValue(kind.Value, out envelope);
        envelope ??= Try(() => source.ReadAsync(RemodelPackFormat.EnvelopeName(kind.Value), RemodelPackFormat.MaxEnvelopeBytes, stop));
        var fresh = RemodelPackFormat.Open(envelope, key, kind);
        Show(s => s with { Kind = kind, Version = fresh.Version, Total = fresh.PackedBytes, Parts = fresh.Parts.Count, Done = 0 });
        NeedRoom(RoomFor(fresh));
        byte[] index;
        try { index = Try(() => source.ReadAsync(fresh.Index.Name, fresh.Index.Size, stop)); }
        catch (RemodelPackException e) when (e.Missing && Replaced(fresh, source, stop) is { } other) { throw new Outdated(fresh.PackKind, other); }
        var files = RemodelPackFormat.ReadIndex(index, fresh);
        var state = new RemodelJob(fresh.Kind);
        _store.BeginJob(state, envelope, index);
        return new(state, fresh, files, index);
    }

    private void Install(Job job, RemodelPackSource source, CancellationToken stop)
    {
        var (state, pack) = (job.State, job.Pack);
        long unpacked = 0;
        foreach (var file in job.Index.Values)
            if (new FileInfo(Path.Combine(_store.WorkFiles, file.Name)) is { Exists: true } there) unpacked += Math.Min(there.Length, file.Size);
        for (int i = state.PartsDone; i < pack.Parts.Count; i++)
        {
            var part = pack.Parts[i];
            string file = _store.WorkPart(i);
            long have = LengthOf(file);
            NeedRoom(pack.UnpackedBytes - unpacked + Math.Max(0, part.Size - have) + Reserve);
            Show(s => s with { Part = i + 1 });
            Fetch(job, i, source, ref state, stop);
            Step(RemodelPhase.Unpacking);
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, Piece))
                try { RemodelPackArchive.Extract(stream, part, job.Index, _store.WorkFiles, n => { unpacked += n; Yield(ref state, stop); }, _o.CreateFile); }
                catch (RemodelPackException)
                {
                    // Signed, but wrong inside: another try would bring the same bytes.
                    stream.Dispose();
                    _store.ClearJob();
                    throw;
                }
            _store.WriteJob(state = state with { PartsDone = i + 1 });
            File.Delete(file);
        }

        Show(s => s with { Phase = RemodelPhase.Checking, Done = 0, Total = pack.UnpackedBytes, SecondsLeft = null });
        long read = 0;
        string? wrong = RemodelPackArchive.Verify(_store.WorkFiles, job.Index, contents: true, n =>
        {
            read += n;
            Yield(ref state, stop);
            ShowSometimes(s => s with { Done = read });
        });
        if (wrong is not null)
        {
            _store.ClearJob();
            throw new RemodelPackException($"The unpacked files are not right ({wrong}). Please start again.");
        }
        stop.ThrowIfCancellationRequested();
        _store.Install(_store.WorkFiles, job.IndexBytes, pack);
    }

    private static long LengthOf(string path) => new FileInfo(path) is { Exists: true } file ? file.Length : 0;
    private static long Fetched(Job job, int parts) => job.Pack.Parts.Take(parts).Sum(p => p.Size);

    /// <summary>One part on the disk, whole and with the right checksum.</summary>
    private void Fetch(Job job, int number, RemodelPackSource source, ref RemodelJob state, CancellationToken stop)
    {
        var part = job.Pack.Parts[number];
        string path = _store.WorkPart(number);
        long before = Fetched(job, number);
        int failures = 0, damaged = 0;
        while (true)
        {
            Wait(ref state, stop);
            long have = LengthOf(path);
            if (have > part.Size) { File.Delete(path); have = 0; }
            Show(s => s with { Phase = RemodelPhase.Downloading, Done = before + have, Total = job.Pack.PackedBytes, Problem = "" });
            try
            {
                long start = have;
                if (have < part.Size) have = Receive(job, part, path, have, before, source, stop);
                if (have < part.Size)
                {
                    if (Blocked) continue;   // paused, not broken
                    if (have - start > 1024 * 1024) failures = 0;
                    throw new RemodelPackException("The connection broke off.", retry: true);
                }
                if (Sum(path, ref state, stop) == part.Sha256) return;
                File.Delete(path);
                if (++damaged < 2) { _o.Log($"[remodel] {part.Name} has the wrong checksum; once more from the start"); continue; }
                throw new RemodelPackException("The download is damaged: its checksum is wrong. Please try again later.", missing: true);
            }
            catch (RemodelPackException e) when (e.Missing)
            {
                // Perhaps a new version took its place just now.
                if (Replaced(job.Pack, source, stop) is { } other) throw new Outdated(job.Pack.PackKind, other);
                throw;
            }
            catch (RemodelPackException e) when (e.Retry && failures < _o.RetryAfter.Count)
            {
                Show(s => s with { Phase = RemodelPhase.Retrying, Problem = e.Message, SecondsLeft = null });
                Sleep(_o.RetryAfter[failures++], stop);
            }
        }
    }

    /// <summary>The envelope at the address, when it is another one than the pack that is coming in.</summary>
    private byte[]? Replaced(RemodelPackManifest pack, RemodelPackSource source, CancellationToken stop)
    {
        try
        {
            byte[] envelope = source.ReadAsync(RemodelPackFormat.EnvelopeName(pack.PackKind), RemodelPackFormat.MaxEnvelopeBytes, stop).GetAwaiter().GetResult();
            var now = RemodelPackFormat.Open(envelope, _o.PublicKeyPem!, pack.PackKind);
            if (RemodelPackFormat.Serialize(now).AsSpan().SequenceEqual(RemodelPackFormat.Serialize(pack))) return null;
            lock (_envelopes) _envelopes[pack.PackKind] = envelope;
            Show(s => pack.PackKind == RemodelPackKind.Full ? s with { Full = now } : s with { Standard = now });
            return envelope;
        }
        catch (RemodelPackException) { return null; }
    }

    /// <summary>Receives until the part is whole, the line breaks or a pause begins. Returns the file's length.</summary>
    private long Receive(Job job, RemodelPackPart part, string path, long have, long before, RemodelPackSource source, CancellationToken stop)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(_o.Silence);
        try
        {
            using var response = source.OpenAsync(part.Name, have, patience.Token).GetAwaiter().GetResult();
            have = RemodelPackSource.StartOf(response, have, part.Size);
            using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, 1);
            file.SetLength(have);
            file.Position = have;
            using var body = response.Content.ReadAsStreamAsync(patience.Token).GetAwaiter().GetResult();
            byte[] buffer = new byte[Piece];
            long mark = have;
            double markAt = _clock.Elapsed.TotalSeconds;
            while (have < part.Size && !Blocked)
            {
                patience.CancelAfter(_o.Silence);
                int n = body.ReadAsync(buffer, patience.Token).AsTask().GetAwaiter().GetResult();
                if (n == 0) break;
                n = (int)Math.Min(n, part.Size - have);
                file.Write(buffer, 0, n);
                have += n;
                double now = _clock.Elapsed.TotalSeconds;
                if (now - markAt >= 1)
                {
                    double speed = (have - mark) / (now - markAt);
                    _bytesPerSecond = _bytesPerSecond == 0 ? speed : _bytesPerSecond * .8 + speed * .2;
                    (mark, markAt) = (have, now);
                }
                ShowSometimes(s => s with { Done = before + have, SecondsLeft = Left(job.Pack, before + have) });
            }
            return have;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or IOException && !IsDiskFull(e) || e is OperationCanceledException && !stop.IsCancellationRequested)
        {
            // What has arrived is on the disk and stays.
            return LengthOf(path);
        }
    }

    /// <summary>The rest of the download at the present speed, and unpacking and checking at a careful 75 MB a second.</summary>
    private double? Left(RemodelPackManifest pack, long done) => _bytesPerSecond <= 0 ? null
        : (pack.PackedBytes - done) / _bytesPerSecond + (1 - (double)done / pack.PackedBytes) * pack.UnpackedBytes / 75e6;

    private string Sum(string path, ref RemodelJob state, CancellationToken stop)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
        byte[] buffer = new byte[Piece];
        for (int n; (n = stream.Read(buffer)) > 0;) { hash.AppendData(buffer, 0, n); Yield(ref state, stop); }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private T Try<T>(Func<Task<T>> ask)
    {
        for (int i = 0; ; i++)
            try { return ask().GetAwaiter().GetResult(); }
            catch (RemodelPackException e) when (e.Retry && i < 2) { Sleep(_o.RetryAfter[Math.Min(i, _o.RetryAfter.Count - 1)], _stop!.Token); }
    }

    private void NeedRoom(long need)
    {
        long free = _o.FreeSpace(_store.Root);
        if (free < need) throw new RemodelPackException($"Not enough room on the disk: {Size(need)} needed, {Size(free)} free.");
    }

    public static string Size(long bytes) => bytes >= 1_000_000_000
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / 1e9:0.0} GB")
        : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Max(1, Math.Round(bytes / 1e6)):0} MB");

    private static bool IsDiskFull(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 0x70 or 0x27 && OperatingSystem.IsWindows()
        || e is IOException && !OperatingSystem.IsWindows() && e.HResult is 28 or 69 or 122;   // ENOSPC, EDQUOT on macOS and Linux

    // ── pausing and pacing ──────────────────────────────────────────────────

    private bool Blocked { get { lock (_gate) return _paused || _inMatch && !_goOn; } }

    /// <summary>Waits while the player wants it to. Keeps the wish on the disk, for the next start.</summary>
    private void Wait(ref RemodelJob state, CancellationToken stop)
    {
        lock (_gate)
        {
            var was = _status.Phase;
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (_paused != state.Paused) _store.WriteJob(state = state with { Paused = _paused });
                if (!_paused && !(_inMatch && !_goOn)) break;
                Show(s => s with { Phase = _paused ? RemodelPhase.Paused : RemodelPhase.PausedForMatch, SecondsLeft = null });
                Monitor.Wait(_gate);
            }
            if (_status.Phase is RemodelPhase.Paused or RemodelPhase.PausedForMatch) Show(s => s with { Phase = was is RemodelPhase.Paused or RemodelPhase.PausedForMatch ? RemodelPhase.Preparing : was });
        }
    }

    /// <summary>After each piece of work: wait if asked to, and rest as long as was worked, so the game keeps its processor and its disk.</summary>
    private void Yield(ref RemodelJob state, CancellationToken stop)
    {
        double now = _clock.Elapsed.TotalMilliseconds;
        if (now - _workMilliseconds >= 10)
        {
            int rest = (int)Math.Min(50, now - _workMilliseconds);
            Thread.Sleep(rest);
            _workMilliseconds = _clock.Elapsed.TotalMilliseconds;
        }
        stop.ThrowIfCancellationRequested();
        if (Blocked) { Wait(ref state, stop); _workMilliseconds = _clock.Elapsed.TotalMilliseconds; }
    }

    private void Step(RemodelPhase phase)
    {
        _workMilliseconds = _clock.Elapsed.TotalMilliseconds;
        Show(s => s with { Phase = phase, SecondsLeft = null });
    }

    private void Sleep(TimeSpan time, CancellationToken stop)
    {
        double until = _clock.Elapsed.TotalMilliseconds + time.TotalMilliseconds;
        lock (_gate)
            while (!stop.IsCancellationRequested && !(_paused || _inMatch && !_goOn) && until - _clock.Elapsed.TotalMilliseconds is > 0 and var left)
                Monitor.Wait(_gate, (int)Math.Ceiling(left));
        stop.ThrowIfCancellationRequested();
    }

    private void Show(Func<RemodelStatus, RemodelStatus> change)
    {
        lock (_gate)
        {
            // Something else is installed than at the start. A removed pack that was not in use needs no restart.
            _status = change(_status) with
            {
                Installed = _installed,
                RestartNeeded = _installed?.Folder != _startedWith && (_installed is not null || _o.InUse is not null),
            };
        }
    }

    private void ShowSometimes(Func<RemodelStatus, RemodelStatus> change)
    {
        long now = _clock.ElapsedMilliseconds;
        if (now - _publishedAt < 100) return;
        _publishedAt = now;
        lock (_gate) _status = change(_status);
    }
}
