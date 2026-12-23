using System.Buffers;
using System.Text.Json;
using System.Threading.Channels;
using Allegiance.Core;
using Allegiance.Core.Sim;

namespace Allegiance.Server;

/// <summary>
/// MA043 — the developer hit log: one JSON line per hit on a ship. Off unless <c>hitLocationLog</c>
/// names a file in server.json. A line is built on the simulation thread and written by one
/// background task, so a slow disk never holds a tick; when the queue is full or the file reaches
/// its cap, lines are dropped and counted. Read it with <c>tools/hit-location-table.py</c>.
/// </summary>
internal sealed class HitLocationLog : IDisposable
{
    internal const int QueueCapacity = 65536;
    internal const long MaxFileBytes = 256L * 1024 * 1024;

    private readonly Channel<byte[]> _queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(QueueCapacity)
        { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly ArrayBufferWriter<byte> _line = new(512);
    private readonly Utf8JsonWriter _json;
    private readonly FileStream _file;
    private readonly Task _worker;
    private readonly Func<long> _tick;
    private long _written, _dropped;
    private bool _disposed;

    private HitLocationLog(FileStream file, Func<long> tick)
    {
        _file = file;
        _tick = tick;
        _json = new Utf8JsonWriter(_line);
        _worker = Task.Run(WriteAsync);
    }

    /// <summary>Null when the option is unset, or when the file cannot be opened: a developer log
    /// never stops a server from booting.</summary>
    internal static HitLocationLog? Open(string? path, Func<long> tick)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            string full = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var log = new HitLocationLog(new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.Read, 1 << 16), tick);
            Console.WriteLine($"[boot] hit location log = on -> '{path}' (MA043; one line per hit on a ship)");
            return log;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.WriteLine($"[boot] hit location log disabled: cannot open '{path}' ({e.GetType().Name}: {e.Message})");
            return null;
        }
    }

    /// <summary>One recorder per mission: it holds the contact of the damage call in progress.</summary>
    internal HitLocationRecorder Recorder() => new(Write);

    private void Write(HitLocation hit)
    {
        if (_disposed) return;
        _line.ResetWrittenCount();
        _json.Reset(_line);
        Format(_json, hit, _tick());
        _json.Flush();
        _line.Write("\n"u8);
        if (!_queue.Writer.TryWrite(_line.WrittenSpan.ToArray())) Interlocked.Increment(ref _dropped);
    }

    internal static void Format(Utf8JsonWriter json, in HitLocation hit, long tick)
    {
        var hull = hit.Victim.HullType;
        json.WriteStartObject();
        json.WriteNumber("tick", tick);
        json.WriteNumber("time", Math.Round(hit.Time, 3));
        json.WriteNumber("ship", hit.Victim.Id);
        json.WriteString("hull", hull.Name);
        json.WriteNumber("hullId", hull.HullId);
        json.WriteString("model", hull.ModelName);
        json.WriteNumber("parts", hit.Victim.Hull?.Hulls.Count ?? 0);
        if (hit.Attacker is Ship attacker) json.WriteNumber("attacker", attacker.Id);
        json.WriteString("source", SourceName(hit.Source.Kind));
        if (hit.Source.Kind == HitKind.Collision) { if (hit.Against is { } against) json.WriteString("weapon", against); }
        else if (WeaponName(hit) is { Length: > 0 } weapon) json.WriteString("weapon", weapon);
        if (hit.Source.SourceId >= 0) json.WriteNumber("weaponId", hit.Source.SourceId);
        json.WriteString("place", PlaceName(hit.Place));
        if (hit.Part >= 0) json.WriteNumber("part", hit.Part);
        if (hit.Point is { } p)
        {
            json.WriteStartArray("at");
            json.WriteNumberValue(Round(p.X)); json.WriteNumberValue(Round(p.Y)); json.WriteNumberValue(Round(p.Z));
            json.WriteEndArray();
        }
        json.WriteNumber("damage", Round(hit.Damage));
        json.WriteString("took", (hit.ShieldDamage > 0f, hit.HullDamage > 0f) switch
        {
            (true, true) => "shield+hull", (true, false) => "shield", (false, true) => "hull", _ => "none",
        });
        json.WriteNumber("shieldDamage", Round(hit.ShieldDamage));
        json.WriteNumber("hullDamage", Round(hit.HullDamage));
        if (hit.Killed) json.WriteBoolean("killed", true);
        json.WriteEndObject();
    }

    // JSON has no NaN or infinity; a broken value must not throw inside a tick.
    private static double Round(float value) => float.IsFinite(value) ? Math.Round(value, 3) : 0;

    private static string SourceName(HitKind kind) => kind switch
    {
        HitKind.Gun => "gun", HitKind.Missile => "missile", HitKind.Mine => "mine", HitKind.Blast => "blast",
        HitKind.Collision => "collision", HitKind.OutOfBounds => "outOfBounds", HitKind.Crowding => "crowding", _ => "other",
    };

    private static string PlaceName(HitPlace place) => place switch
    {
        HitPlace.Part => "part", HitPlace.Shield => "shield", HitPlace.Blast => "blast", HitPlace.Whole => "whole", _ => "none",
    };

    /// <summary>Guns carry their part id, missiles and mines their expendable type; a blast keeps
    /// the kind of the weapon that caused it.</summary>
    private static string? WeaponName(in HitLocation hit)
    {
        if (hit.Source.Name is { Length: > 0 } name) return name;
        if (hit.Victim.Mission?.Core is not { } core) return null;
        var kind = hit.Source.Kind == HitKind.Blast ? hit.Source.WeaponKind : hit.Source.Kind;
        return kind switch
        {
            HitKind.Gun => core.PartTypes.TryGetValue(hit.Source.SourceId, out var part) ? part.Name : null,
            HitKind.Missile => core.MissileTypes.TryGetValue(hit.Source.SourceId, out var missile) ? missile.LauncherName : null,
            HitKind.Mine => core.MineTypes.TryGetValue(hit.Source.SourceId, out var mine) ? mine.LauncherName : null,
            _ => null,
        };
    }

    private async Task WriteAsync()
    {
        long size = _file.Length;
        bool failed = false;
        await foreach (byte[] line in _queue.Reader.ReadAllAsync())
        {
            if (failed || size + line.Length > MaxFileBytes) { Interlocked.Increment(ref _dropped); continue; }
            try
            {
                _file.Write(line);
                size += line.Length;
                _written++;
                if (_queue.Reader.Count == 0) _file.Flush();
            }
            catch (IOException e)
            {
                failed = true;
                Interlocked.Increment(ref _dropped);
                Console.Error.WriteLine($"[hitlog] write failed, log stopped ({e.GetType().Name})");
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.Writer.TryComplete();
        _worker.GetAwaiter().GetResult();
        try { _file.Dispose(); }
        catch (IOException) { _dropped++; }
        _json.Dispose();
        Console.WriteLine($"[hitlog] written={_written} dropped={_dropped}");
    }
}
