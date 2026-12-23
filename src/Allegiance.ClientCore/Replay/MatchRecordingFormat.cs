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
///  66 map (u8 length + 63)  130 game version (u8 length + 63)  504 checksum of 0..503
/// </code>
/// The body is a run of blocks: raw size, packed size, 8-byte checksum of the packed bytes, Brotli bytes. Unpacked, a
/// block holds whole records: varint microseconds since the previous record, varint size, then that delivery's
/// messages (without the packet CRC, which the reader puts back).
/// </summary>
public sealed record MatchRecordingHeader
{
    public const int Size = 512;
    public const int FormatVersion = 1;
    public const int BlockHeadSize = 16;
    /// <summary>Largest unpacked block a reader accepts: one 16 MiB transport frame plus a full block.</summary>
    public const int MaxBlockBytes = 17 * 1024 * 1024;
    private const int TextBytes = 63, MapOffset = 66, VersionOffset = 130, ChecksumOffset = 504;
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
    public string GameVersion { get; init; } = "";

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
        Checksum(b.AsSpan(0, ChecksumOffset), b.AsSpan(ChecksumOffset));
        return b;
    }

    /// <summary>Read and check one file's head. Throws <see cref="MatchRecordingRefusedException"/> with the
    /// player's sentence for anything that cannot be played.</summary>
    /// <param name="gameVersion">This build; null skips the comparison (used to identify a file, not to play it).</param>
    public static MatchRecordingHeader Read(Stream file, string? gameVersion)
    {
        var b = new byte[Size];
        int got = file.ReadAtLeast(b, Size, throwOnEndOfStream: false);
        if (got < Magic.Length || !b.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new MatchRecordingRefusedException("This file is not an Allegiance match recording.");
        if (got < Size) throw Truncated();
        // Before the checksum: a later format may keep it somewhere else.
        if (BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(8)) != FormatVersion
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
        };
        if (gameVersion is null) return header;
        if (header.GameVersion != gameVersion)
            throw new MatchRecordingRefusedException(
                $"This recording was made by version {header.GameVersion} of the game and cannot be played by version {gameVersion}.");
        if (!header.Finished)
            throw new MatchRecordingRefusedException("This recording is incomplete because the game closed while it was being written.");
        if (header.DurationMicroseconds < 0 || header.BodyBytes < 0 || header.Blocks < 1) throw Damaged();
        if (file.Length < Size + header.BodyBytes) throw Truncated();
        if (file.Length > Size + header.BodyBytes) throw Damaged();
        return header;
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
