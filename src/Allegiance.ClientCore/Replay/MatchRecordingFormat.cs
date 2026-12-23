using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Replay;

/// <summary>What <see cref="Session.ConnectionSession.Recording"/> feeds: every raw server delivery, on the receive
/// thread. An implementation must be quick; <see cref="MatchRecorder"/> also never throws.</summary>
public interface IWireRecorder
{
    void Write(ReadOnlySpan<byte> packet);
}

/// <summary>MA-039 — how a recorded match ended, for the player whose client wrote the file.</summary>
public enum MatchResult
{
    Unknown = 0, Won, Lost, Draw,
    /// <summary>The player left before the match ended.</summary>
    Left,
    /// <summary>The connection was lost before the match ended.</summary>
    Disconnected,
    /// <summary>The disk was full; the match went on without the recording.</summary>
    DiskFull,
    /// <summary>The recording alone reached the size limit; the match went on without it.</summary>
    SizeLimit,
}

/// <summary>MA-039 — a file the game will not play. <see cref="Exception.Message"/> is the one sentence the
/// player reads.</summary>
public sealed class MatchRecordingRefusedException(string sentence, Exception? inner = null) : Exception(sentence, inner);

/// <summary>
/// MA-039 — the fixed 512-byte head of a match recording. It is not compressed, so the list of recordings reads one
/// block per file. Written once unfinished when the file is created and once more, finished, when it is closed.
/// <code>
///   0 magic[8]  8 format  12 wire version  16 id[16]  32 start (UTC ticks)  40 length (us)
///  48 body bytes  56 blocks  60 result  64 finished  65 chat included
///  66 map (u8 length + 63)  130 game version (u8 length + 63)
/// 194 core content (MatchRecordingCore)  202 message ids in the file, one bit each for 0..1023
/// 330 how many of them have a layout number above 1 (u8), then for each its id (u16) and number (u8)
/// 504 checksum of 0..503
/// </code>
/// MA-039b added 194 to 503 with format 2; in format 1 they are zero. Both formats have the same body and are played.
/// The body is a run of blocks: raw size, packed size, 8-byte checksum of the packed bytes, Brotli bytes. Unpacked, a
/// block holds whole records: varint microseconds since the previous record, varint size, then that delivery's
/// messages (without the packet CRC, which the reader puts back).
/// </summary>
public sealed record MatchRecordingHeader
{
    public const int Size = 512;
    public const int FormatVersion = 2, OldestFormat = 1;
    public const int BlockHeadSize = 16;
    /// <summary>Largest unpacked block a reader accepts: one 16 MiB transport frame plus a full block.</summary>
    public const int MaxBlockBytes = 17 * 1024 * 1024;
    private const int TextBytes = 63, MapOffset = 66, VersionOffset = 130, CoreOffset = 194, MessagesOffset = 202,
        LayoutsOffset = 330, ChecksumOffset = 504;
    private static ReadOnlySpan<byte> Magic => "ALLGMTCH"u8;

    public Guid Id { get; init; }
    public DateTime StartUtc { get; init; }
    public long DurationMicroseconds { get; init; }
    public long BodyBytes { get; init; }
    public int Blocks { get; init; }
    public MatchResult Result { get; init; }
    public bool Finished { get; init; }
    public bool ChatIncluded { get; init; }
    public string Map { get; init; } = "";
    /// <summary>The version of the game that made the file, for the player to read. It decides nothing.</summary>
    public string GameVersion { get; init; } = "";
    public int Format { get; private init; } = FormatVersion;
    /// <summary>What the match's static core contained (<see cref="MatchRecordingCore"/>); 0 when not known.</summary>
    public ulong CoreContent { get; init; }
    /// <summary>The ids of the messages in the file. Empty in format 1, which does not say.</summary>
    public IReadOnlyCollection<ushort> Messages { get; init; } = [];
    /// <summary>Layout numbers of those messages, where above 1 (<see cref="MatchRecordingLayout"/>).</summary>
    public IReadOnlyDictionary<ushort, byte> Layouts { get; init; } = new Dictionary<ushort, byte>();

    public byte[] Encode()
    {
        var b = new byte[Size];
        Magic.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), FormatVersion);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), LogonRequest.MsgVer);
        Id.TryWriteBytes(b.AsSpan(16));
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(32), StartUtc.Ticks);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(40), DurationMicroseconds);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(48), BodyBytes);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(56), Blocks);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(60), (int)Result);
        b[64] = Finished ? (byte)1 : (byte)0;
        b[65] = ChatIncluded ? (byte)1 : (byte)0;
        WriteText(b.AsSpan(MapOffset, TextBytes + 1), Map);
        WriteText(b.AsSpan(VersionOffset, TextBytes + 1), GameVersion);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(CoreOffset), CoreContent);
        foreach (ushort id in Messages) b[MessagesOffset + id / 8] |= (byte)(1 << id % 8);
        int at = LayoutsOffset + 1;
        foreach (var (id, layout) in Layouts)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), id);
            b[at + 2] = layout;
            at += 3;
        }
        b[LayoutsOffset] = (byte)Layouts.Count;
        Checksum(b.AsSpan(0, ChecksumOffset), b.AsSpan(ChecksumOffset));
        return b;
    }

    /// <summary>Read and check one file's head. Throws <see cref="MatchRecordingRefusedException"/> with the
    /// player's sentence for anything that cannot be played.</summary>
    /// <param name="play">False only identifies a file: whether it can be played is not checked.</param>
    /// <param name="changed">The layouts this game reads; null for <see cref="MatchRecordingLayout.Changed"/>.</param>
    public static MatchRecordingHeader Read(Stream file, bool play = true, IReadOnlyDictionary<ushort, byte>? changed = null)
    {
        var b = new byte[Size];
        int got = file.ReadAtLeast(b, Size, throwOnEndOfStream: false);
        if (got < Magic.Length || !b.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new MatchRecordingRefusedException("This file is not an Allegiance match recording.");
        if (got < Size) throw Truncated();
        // Before the checksum: a later format may keep it somewhere else.
        int format = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(8));
        if (format is < OldestFormat or > FormatVersion
            || BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(12)) != LogonRequest.MsgVer)
            throw new MatchRecordingRefusedException("This recording was made by another version of the game and cannot be played.");
        Span<byte> sum = stackalloc byte[8];
        Checksum(b.AsSpan(0, ChecksumOffset), sum);
        if (!sum.SequenceEqual(b.AsSpan(ChecksumOffset, 8))) throw Damaged();
        long ticks = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(32));
        var header = new MatchRecordingHeader
        {
            Id = new Guid(b.AsSpan(16, 16)),
            StartUtc = ticks >= 0 && ticks <= DateTime.MaxValue.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : throw Damaged(),
            DurationMicroseconds = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(40)),
            BodyBytes = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(48)),
            Blocks = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(56)),
            Result = (MatchResult)BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(60)),
            Finished = b[64] == 1,
            ChatIncluded = b[65] == 1,
            Map = ReadText(b.AsSpan(MapOffset, TextBytes + 1)),
            GameVersion = ReadText(b.AsSpan(VersionOffset, TextBytes + 1)),
            Format = format,
            CoreContent = BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(CoreOffset)),
            Messages = ReadMessages(b.AsSpan(MessagesOffset, LayoutsOffset - MessagesOffset)),
            Layouts = ReadLayouts(b.AsSpan(LayoutsOffset, ChecksumOffset - LayoutsOffset)),
        };
        if (!play) return header;
        if (MatchRecordingLayout.Problem(header, header.Messages, changed) is { } problem)
            throw new MatchRecordingRefusedException(problem);
        if (!header.Finished)
            throw new MatchRecordingRefusedException("This recording is incomplete because the game closed while it was being written.");
        if (header.DurationMicroseconds < 0 || header.BodyBytes < 0 || header.Blocks < 1) throw Damaged();
        if (file.Length < Size + header.BodyBytes) throw Truncated();
        if (file.Length > Size + header.BodyBytes) throw Damaged();
        return header;
    }

    private static ushort[] ReadMessages(ReadOnlySpan<byte> bits)
    {
        var ids = new List<ushort>();
        for (int id = 0; id < bits.Length * 8; id++)
            if ((bits[id / 8] & 1 << id % 8) != 0) ids.Add((ushort)id);
        return [.. ids];
    }

    private static Dictionary<ushort, byte> ReadLayouts(ReadOnlySpan<byte> field)
    {
        var layouts = new Dictionary<ushort, byte>();
        if (field[0] > MatchRecordingLayout.MaxChanged) throw Damaged();
        for (int i = 0; i < field[0]; i++)
            layouts[BinaryPrimitives.ReadUInt16LittleEndian(field[(1 + i * 3)..])] = field[3 + i * 3];
        return layouts;
    }

    internal static MatchRecordingRefusedException Truncated() => new("This recording is cut short and cannot be played.");
    internal static MatchRecordingRefusedException Damaged() => new("This recording is damaged and cannot be played.");

    internal static void Checksum(ReadOnlySpan<byte> data, Span<byte> eight)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        hash[..8].CopyTo(eight);
    }

    private static void WriteText(Span<byte> field, string text)
    {
        // Cut on a character, never inside a UTF-8 sequence.
        Encoding.UTF8.GetEncoder().Convert(text, field[1..], flush: false, out _, out int bytes, out _);
        field[0] = (byte)bytes;
    }

    private static string ReadText(ReadOnlySpan<byte> field)
        => Encoding.UTF8.GetString(field.Slice(1, Math.Min((int)field[0], TextBytes)));
}
