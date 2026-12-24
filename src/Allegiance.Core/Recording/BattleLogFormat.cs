using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.Core.Recording;

/// <summary>SB1 — what one entry in a battle log says. The numbers are the file format; never reuse one.
/// Field use is in <c>docs/BATTLE_LOG.md</c>.</summary>
public enum BattleLogEventKind : byte
{
    None = 0,
    ShipNew = 1, ShipLaunch = 2, ShipDock = 3, ShipHull = 4, ShipSide = 5, ShipSector = 6, ShipGone = 7, ShipLost = 8,
    ShipBoard = 9,
    ShotStart = 10, ShotEnd = 11, MissileStart = 12, MissileEnd = 13,
    MineSet = 14, MineGone = 15, ProbeSet = 16, ProbeGone = 17, Blast = 18,
    ShipMining = 19,
    StationNew = 20, StationHealth = 21, StationSide = 22, StationType = 23, StationGone = 24,
    RockNew = 25, RockOre = 26, RockGone = 27, AlephNew = 28, AlephGone = 29,
    TicksMissed = 40, MatchEnd = 41,
}

/// <summary>SB1 — the kind of thing an id belongs to.</summary>
public enum BattleLogThing : byte { None, Ship, Station, Rock, Aleph, Probe, Mine, Missile }

/// <summary>SB1 — how something ended.</summary>
public enum BattleLogEnding : byte
{
    None, Hit, RanOut, ShotDown, Removed, Destroyed, Ejected, UsedUp, BecameStation, Captured,
}

/// <summary>SB1 — one moment. Unused fields stay zero and cost nothing in the file.</summary>
public struct BattleLogEvent
{
    public BattleLogEventKind Kind;
    /// <summary>Match time in milliseconds, exact to 0.01 ms.</summary>
    public double TimeMs;
    /// <summary>Running number of a round, missile, mine or probe within the file.</summary>
    public int Serial;
    public int Id;
    public short Sector, Side, Type;
    public BattleLogThing Other;
    public int OtherId;
    public short OtherSide;
    public BattleLogEnding Ending;
    public Vector3 Position, Velocity, Forward, Up;
    public float Value, Value2;
}

/// <summary>SB1 — one ship or missile at one tick, as copied by the simulation.</summary>
public struct BattleLogPose
{
    public const short InSpace = -1, Nowhere = -2, Aboard = -3;
    public const byte Booster = 1, Kicked = 2;

    public BattleLogThing Thing;
    /// <summary>Ship id, or a missile's running number.</summary>
    public int Id;
    public short Side, Type, Sector;
    /// <summary>Station id when docked, otherwise <see cref="InSpace"/>, <see cref="Nowhere"/> or <see cref="Aboard"/>.</summary>
    public short Station;
    /// <summary>The ship carrying this one when <see cref="Aboard"/>.</summary>
    public short Carrier;
    public byte Flags;
    public Vector3 Position, Velocity, Forward, Up;
    public float Throttle, Hull, Shield;
}

public enum BattleLogStatus : byte { Open = 0, Closed = 1, DiskError = 2, SizeLimit = 3 }

public enum BattleLogBlockKind : byte { Map = 1, Events = 2, Poses = 3 }

/// <summary>SB1 — the head of one block, enough to skip it.</summary>
public readonly record struct BattleLogBlock(BattleLogBlockKind Kind, long Offset, int PackedBytes, int RawBytes,
    uint FirstTick, uint LastTick, double FromMs, double ToMs, uint Checksum);

/// <summary>SB1 — one tick's clocks.</summary>
public readonly record struct BattleLogTick(uint Tick, double TimeMs, long WallMs, float TimeScale);

/// <summary>SB1 — a ship or missile through consecutive ticks of one block, with the same side, hull and sector.</summary>
public sealed class BattleLogRun
{
    public BattleLogThing Thing;
    public int Id;
    public short Side, Type, Sector;
    /// <summary>Index of the first tick in the block's tick list.</summary>
    public int Start;
    public BattleLogSample[] Samples = [];
}

public readonly record struct BattleLogSample(Vector3 Position, Vector3 Velocity, Quaternion Attitude,
    float Throttle, float Hull, float Shield, byte Flags);

/// <summary>SB1 — bytes of a battle log: file head, block head, numbers and rows. Shared by the writer and the reader,
/// so the two cannot drift apart.</summary>
public static class BattleLogFormat
{
    public const string Extension = ".albl";
    public const ushort Version = 1;
    public static ReadOnlySpan<byte> Magic => "ALBATTLE"u8;
    internal const int FileHead = 64, BlockHead = 52;
    internal const uint BlockMagic = 0x314B4C42;            // "BLK1"
    internal const int MaxBlockBytes = 256 * 1024 * 1024;
    private const float AttitudeScale = 46340f;             // 32767 / (1/sqrt 2)
    private const float UnitScale = 30000f;

    // ── file head: magic 8, version 2, status 1, pad 1, missed ticks 4, last tick 4, pad 4, last time 8, good length 8,
    //    crc 4 over the bytes before it ──
    internal static void WriteFileHead(Span<byte> to, BattleLogStatus status, uint missed, uint lastTick, double lastMs, long length)
    {
        to[..FileHead].Clear();
        Magic.CopyTo(to);
        BinaryPrimitives.WriteUInt16LittleEndian(to[8..], Version);
        to[10] = (byte)status;
        BinaryPrimitives.WriteUInt32LittleEndian(to[12..], missed);
        BinaryPrimitives.WriteUInt32LittleEndian(to[16..], lastTick);
        BinaryPrimitives.WriteDoubleLittleEndian(to[24..], lastMs);
        BinaryPrimitives.WriteInt64LittleEndian(to[32..], length);
        BinaryPrimitives.WriteUInt32LittleEndian(to[60..], Checksum(to[..60]));
    }

    internal static void WriteBlockHead(Span<byte> to, in BattleLogBlock block)
    {
        to[..BlockHead].Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(to, BlockMagic);
        to[4] = (byte)block.Kind;
        BinaryPrimitives.WriteInt32LittleEndian(to[8..], block.PackedBytes);
        BinaryPrimitives.WriteInt32LittleEndian(to[12..], block.RawBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(to[16..], block.FirstTick);
        BinaryPrimitives.WriteUInt32LittleEndian(to[20..], block.LastTick);
        BinaryPrimitives.WriteDoubleLittleEndian(to[24..], block.FromMs);
        BinaryPrimitives.WriteDoubleLittleEndian(to[32..], block.ToMs);
        BinaryPrimitives.WriteUInt32LittleEndian(to[40..], block.Checksum);
        BinaryPrimitives.WriteUInt32LittleEndian(to[48..], Checksum(to[..48]));
    }

    internal static bool TryReadBlockHead(ReadOnlySpan<byte> from, long offset, out BattleLogBlock block)
    {
        block = default;
        if (from.Length < BlockHead || BinaryPrimitives.ReadUInt32LittleEndian(from) != BlockMagic
            || BinaryPrimitives.ReadUInt32LittleEndian(from[48..]) != Checksum(from[..48])) return false;
        block = new((BattleLogBlockKind)from[4], offset, BinaryPrimitives.ReadInt32LittleEndian(from[8..]),
            BinaryPrimitives.ReadInt32LittleEndian(from[12..]), BinaryPrimitives.ReadUInt32LittleEndian(from[16..]),
            BinaryPrimitives.ReadUInt32LittleEndian(from[20..]), BinaryPrimitives.ReadDoubleLittleEndian(from[24..]),
            BinaryPrimitives.ReadDoubleLittleEndian(from[32..]), BinaryPrimitives.ReadUInt32LittleEndian(from[40..]));
        return block.PackedBytes is >= 0 and <= MaxBlockBytes && block.RawBytes is >= 0 and <= MaxBlockBytes;
    }

    /// <summary>CRC-32C.</summary>
    internal static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        for (; bytes.Length >= 8; bytes = bytes[8..]) crc = BitOperations.Crc32C(crc, BinaryPrimitives.ReadUInt64LittleEndian(bytes));
        foreach (byte b in bytes) crc = BitOperations.Crc32C(crc, b);
        return ~crc;
    }

    internal static int Whole(float value, float scale)
    {
        double scaled = Math.Round((double)value * scale);
        return scaled is >= int.MinValue and <= int.MaxValue ? (int)scaled : 0;   // also a NaN
    }

    // ── events ──
    [Flags]
    private enum Has
    {
        Serial = 1, Id = 2, Sector = 4, Side = 8, Type = 16, Other = 32, OtherSide = 64, Ending = 128,
        Position = 256, Velocity = 512, Facing = 1024, Value = 2048, Value2 = 4096,
    }

    internal static void PutEvent(Packer to, in BattleLogEvent e, ref long time)
    {
        long at = (long)Math.Round(e.TimeMs * 100);
        var has = (e.Serial != 0 ? Has.Serial : 0) | (e.Id != 0 ? Has.Id : 0) | (e.Sector != 0 ? Has.Sector : 0)
            | (e.Side != 0 ? Has.Side : 0) | (e.Type != 0 ? Has.Type : 0)
            | (e.Other != 0 || e.OtherId != 0 ? Has.Other : 0) | (e.OtherSide != 0 ? Has.OtherSide : 0)
            | (e.Ending != 0 ? Has.Ending : 0) | (e.Position != Vector3.Zero ? Has.Position : 0)
            | (e.Velocity != Vector3.Zero ? Has.Velocity : 0)
            | (e.Forward != Vector3.Zero || e.Up != Vector3.Zero ? Has.Facing : 0)
            | (e.Value != 0 ? Has.Value : 0) | (e.Value2 != 0 ? Has.Value2 : 0);
        to.Byte((byte)e.Kind);
        to.Unsigned((uint)has);
        to.Signed(at - time);
        time = at;
        if ((has & Has.Serial) != 0) to.Signed(e.Serial);
        if ((has & Has.Id) != 0) to.Signed(e.Id);
        if ((has & Has.Sector) != 0) to.Signed(e.Sector);
        if ((has & Has.Side) != 0) to.Signed(e.Side);
        if ((has & Has.Type) != 0) to.Signed(e.Type);
        if ((has & Has.Other) != 0) { to.Byte((byte)e.Other); to.Signed(e.OtherId); }
        if ((has & Has.OtherSide) != 0) to.Signed(e.OtherSide);
        if ((has & Has.Ending) != 0) to.Byte((byte)e.Ending);
        if ((has & Has.Position) != 0) to.Vector(e.Position, 100);
        if ((has & Has.Velocity) != 0) to.Vector(e.Velocity, 100);
        if ((has & Has.Facing) != 0) { to.Vector(e.Forward, UnitScale); to.Vector(e.Up, UnitScale); }
        if ((has & Has.Value) != 0) to.Signed(Whole(e.Value, 1000));
        if ((has & Has.Value2) != 0) to.Signed(Whole(e.Value2, 1000));
    }

    internal static BattleLogEvent TakeEvent(ref Unpacker from, ref long time)
    {
        var e = new BattleLogEvent { Kind = (BattleLogEventKind)from.Byte() };
        var has = (Has)from.Unsigned();
        time += from.Signed();
        e.TimeMs = time / 100.0;
        if ((has & Has.Serial) != 0) e.Serial = (int)from.Signed();
        if ((has & Has.Id) != 0) e.Id = (int)from.Signed();
        if ((has & Has.Sector) != 0) e.Sector = (short)from.Signed();
        if ((has & Has.Side) != 0) e.Side = (short)from.Signed();
        if ((has & Has.Type) != 0) e.Type = (short)from.Signed();
        if ((has & Has.Other) != 0) { e.Other = (BattleLogThing)from.Byte(); e.OtherId = (int)from.Signed(); }
        if ((has & Has.OtherSide) != 0) e.OtherSide = (short)from.Signed();
        if ((has & Has.Ending) != 0) e.Ending = (BattleLogEnding)from.Byte();
        if ((has & Has.Position) != 0) e.Position = from.Vector(100);
        if ((has & Has.Velocity) != 0) e.Velocity = from.Vector(100);
        if ((has & Has.Facing) != 0) { e.Forward = from.Vector(UnitScale); e.Up = from.Vector(UnitScale); }
        if ((has & Has.Value) != 0) e.Value = from.Signed() / 1000f;
        if ((has & Has.Value2) != 0) e.Value2 = from.Signed() / 1000f;
        return e;
    }

    // ── attitude ──

    /// <summary>Right-handed quaternion whose columns are right, up and backward: the axes of the battle export.</summary>
    public static Quaternion Attitude(Vector3 forward, Vector3 up)
    {
        Vector3 back = -1f * forward, right = Vector3.CrossProduct(up, back);
        double m00 = right.X, m10 = right.Y, m20 = right.Z, m01 = up.X, m11 = up.Y, m21 = up.Z,
            m02 = back.X, m12 = back.Y, m22 = back.Z;
        double w, x, y, z, trace = m00 + m11 + m22;
        if (trace > 0)
        {
            double s = Math.Sqrt(trace + 1) * 2;
            (w, x, y, z) = (s / 4, (m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s);
        }
        else if (m00 > m11 && m00 > m22)
        {
            double s = Math.Sqrt(1 + m00 - m11 - m22) * 2;
            (w, x, y, z) = ((m21 - m12) / s, s / 4, (m01 + m10) / s, (m02 + m20) / s);
        }
        else if (m11 > m22)
        {
            double s = Math.Sqrt(1 + m11 - m00 - m22) * 2;
            (w, x, y, z) = ((m02 - m20) / s, (m01 + m10) / s, s / 4, (m12 + m21) / s);
        }
        else
        {
            double s = Math.Sqrt(1 + m22 - m00 - m11) * 2;
            (w, x, y, z) = ((m10 - m01) / s, (m02 + m20) / s, (m12 + m21) / s, s / 4);
        }
        double length = Math.Sqrt(w * w + x * x + y * y + z * z);
        return length > 1e-6 && double.IsFinite(length)
            ? new((float)(x / length), (float)(y / length), (float)(z / length), (float)(w / length))
            : Quaternion.Identity;
    }

    /// <summary>The three smaller parts of a quaternion as 16-bit numbers, and which part was left out.</summary>
    internal static (int Left, int A, int B, int C) PackAttitude(Quaternion q)
    {
        Span<float> parts = [q.W, q.X, q.Y, q.Z];
        int left = 0;
        for (int i = 1; i < 4; i++) if (MathF.Abs(parts[i]) > MathF.Abs(parts[left])) left = i;
        float sign = parts[left] < 0 ? -AttitudeScale : AttitudeScale;
        Span<int> small = stackalloc int[3];
        for (int i = 0, n = 0; i < 4; i++) if (i != left) small[n++] = Whole(parts[i], sign);
        return (left, small[0], small[1], small[2]);
    }

    internal static Quaternion UnpackAttitude(int left, int a, int b, int c)
    {
        float x = a / AttitudeScale, y = b / AttitudeScale, z = c / AttitudeScale;
        float most = MathF.Sqrt(MathF.Max(0f, 1f - x * x - y * y - z * z));
        return left switch
        {
            0 => new(x, y, z, most),
            1 => new(most, y, z, x),
            2 => new(y, most, z, x),
            _ => new(y, z, most, x),
        };
    }

    // ── packing ──
    internal static int Pack(ReadOnlySpan<byte> raw, ref byte[] into)
    {
        int most = BrotliEncoder.GetMaxCompressedLength(raw.Length);
        if (into.Length < most) into = new byte[most + most / 4];
        if (!BrotliEncoder.TryCompress(raw, into, out int written, quality: 4, window: 22))
            throw new InvalidDataException("the battle log block could not be packed");
        return written;
    }
}

/// <summary>Growing byte buffer with the log's number forms; reused, so it stops allocating once warm.</summary>
internal sealed class Packer
{
    private byte[] _bytes = new byte[64 * 1024];
    public int Length { get; private set; }
    public ReadOnlySpan<byte> Written => _bytes.AsSpan(0, Length);
    public void Clear() => Length = 0;

    public void Byte(byte value)
    {
        if (Length == _bytes.Length) Array.Resize(ref _bytes, _bytes.Length * 2);
        _bytes[Length++] = value;
    }

    public void Unsigned(ulong value)
    {
        while (value >= 0x80) { Byte((byte)(value | 0x80)); value >>= 7; }
        Byte((byte)value);
    }

    public void Signed(long value) => Unsigned((ulong)((value << 1) ^ (value >> 63)));

    public void Vector(Vector3 value, float scale)
    {
        Signed(BattleLogFormat.Whole(value.X, scale));
        Signed(BattleLogFormat.Whole(value.Y, scale));
        Signed(BattleLogFormat.Whole(value.Z, scale));
    }
}

internal ref struct Unpacker(ReadOnlySpan<byte> from)
{
    private readonly ReadOnlySpan<byte> _from = from;
    private int _at;
    public readonly bool AtEnd => _at >= _from.Length;

    public byte Byte() => _at < _from.Length ? _from[_at++] : throw new InvalidDataException("a battle log block ends early");

    public ulong Unsigned()
    {
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            byte b = Byte();
            value |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return value;
        }
        throw new InvalidDataException("a battle log number is too long");
    }

    public long Signed()
    {
        ulong value = Unsigned();
        return (long)(value >> 1) ^ -(long)(value & 1);
    }

    public int Count(int most)
    {
        ulong value = Unsigned();
        return value <= (ulong)most ? (int)value : throw new InvalidDataException("a battle log count is out of range");
    }

    public Vector3 Vector(float scale) => new(Signed() / scale, Signed() / scale, Signed() / scale);
}
