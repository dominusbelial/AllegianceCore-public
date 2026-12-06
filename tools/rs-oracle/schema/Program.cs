using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Wire;

namespace RsOracle.Schema;

/// <summary>
/// RS-H08 independent schema/framing oracle. Calls the shipped C# codecs
/// (<see cref="Ping"/>, <see cref="SideAttributeChange"/>,
/// <see cref="SetBriefingText"/>) and the shipped framing
/// (<see cref="FedPacket"/>, <see cref="FedMsgCrc"/>) and writes literal bytes
/// plus exact decode/unpack outcomes for the Rust side to match. No production
/// behaviour is changed; the bundle is regenerated, never hand-edited.
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static byte[] Unhex(string hex) => Convert.FromHexString(hex);

    private static void Write(string path, object value) =>
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json) + "\n"));

    private static Dictionary<string, object?> Field(string name, int offset, int width, string kind) => new()
    {
        ["name"] = name,
        ["offset"] = offset,
        ["width"] = width,
        ["kind"] = kind,
    };

    /// <summary>Declared layout and the shipped encoder's literal bytes.</summary>
    private static Dictionary<string, object?> Message(string name, ushort fmid, int fixedSize,
        Dictionary<string, object?>[] fields, Dictionary<string, object?> values, byte[] bytes) => new()
    {
        ["name"] = name,
        ["fmid"] = fmid,
        ["fixedSize"] = fixedSize,
        ["fields"] = fields,
        ["values"] = values,
        ["hex"] = Hex(bytes),
        ["sha256"] = Hash(bytes),
    };

    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        if (args.Length >= 2 && args[0] == "--bench") return Bench(int.Parse(args[1], CultureInfo.InvariantCulture));
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: schema-oracle REPO OUTPUT | --bench ITERATIONS");
            return 2;
        }
        string root = Path.GetFullPath(args[0]);
        string output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        if (Directory.EnumerateFileSystemEntries(output).Any())
            throw new ArgumentException("output directory must be empty");

        // ── the three proofs, encoded by the shipped C# codecs ─────────────
        var ping = new Ping { TimeClient = 0x12345678u, TimeServer = 0xFFFFFFFFu, Fmg = -1 };
        byte[] pingBytes = ping.Encode();
        var pingValues = new Dictionary<string, object?>
        {
            ["time_client"] = ping.TimeClient,
            ["time_server"] = ping.TimeServer,
            ["fmg"] = ping.Fmg,
        };

        var side = new SideAttributeChange { SideId = -1 };
        for (int i = 0; i < SideAttributeChange.GaCount; i++)
            side.GasAttributes[i] = BitConverter.Int32BitsToSingle(unchecked((int)(0x3F000000u + (uint)i * 0x00010000u)));
        side.GasAttributes[24] = float.PositiveInfinity;
        byte[] sideBytes = side.Encode();
        var sideValues = new Dictionary<string, object?>
        {
            ["side_id"] = side.SideId,
            ["gas_bits"] = side.GasAttributes.Select(f => (ulong)BitConverter.SingleToUInt32Bits(f)).ToArray(),
        };

        var briefing = new SetBriefingText { Text = "café   ", FGenerateCivBriefing = true };
        byte[] briefingBytes = briefing.Encode();
        var briefingValues = new Dictionary<string, object?>
        {
            ["f_generate_civ_briefing"] = briefing.FGenerateCivBriefing,
            ["text_hex"] = Hex(Encoding.Latin1.GetBytes(briefing.Text)),
        };

        var maxText = new string('a', 65_525);
        var briefingMax = new SetBriefingText { Text = maxText, FGenerateCivBriefing = false };
        byte[] briefingMaxBytes = briefingMax.Encode();

        var messageTable = new object?[]
        {
            Message("PING", Ping.Fmid, Ping.FixedSize, new[]
            {
                Field("cbmsg", 0, 2, "CbMsg"),
                Field("fmid", 2, 2, "Fmid"),
                Field("time_client", 4, 4, "U32"),
                Field("time_server", 8, 4, "U32"),
                Field("fmg", 12, 4, "I32"),
            }, pingValues, pingBytes),
            Message("SIDE_ATTRIBUTE_CHANGE", SideAttributeChange.Fmid, SideAttributeChange.FixedSize, new[]
            {
                Field("cbmsg", 0, 2, "CbMsg"),
                Field("fmid", 2, 2, "Fmid"),
                Field("side_id", 4, 2, "I16"),
                Field("pad", 6, 2, "Pad"),
                Field("gas_attributes", 8, 100, "F32Array"),
            }, sideValues, sideBytes),
            Message("SET_BRIEFING_TEXT", SetBriefingText.Fmid, SetBriefingText.FixedSize, new[]
            {
                Field("cbmsg", 0, 2, "CbMsg"),
                Field("fmid", 2, 2, "Fmid"),
                Field("text", 4, 4, "VarSlot"),
                Field("f_generate_civ_briefing", 8, 1, "Bool"),
            }, briefingValues, briefingBytes),
        };

        // ── decode rows: valid, truncated, wrong id/count, bad var offset/length,
        //    zero id and the maximum message ────────────────────────────────
        byte[] absentBriefing = { 9, 0, 9, 0, 0, 0, 0, 0, 1 };
        byte[] badOffset = (byte[])briefingBytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(badOffset.AsSpan(4), 200);
        byte[] badLength = (byte[])briefingBytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(badLength.AsSpan(6), 60_000);
        byte[] zeroId = { 4, 0, 0, 0 };
        byte[] shortPing = pingBytes[..^1];
        byte[] shortSide = sideBytes[..^1];
        byte[] wrongIdPing = (byte[])pingBytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(wrongIdPing.AsSpan(2), SideAttributeChange.Fmid);
        byte[] wrongCountPing = (byte[])pingBytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(wrongCountPing.AsSpan(0), 17);

        var decodeRows = new object?[]
        {
            Decode("ping-valid", "PING", pingBytes),
            Decode("side-attribute-valid", "SIDE_ATTRIBUTE_CHANGE", sideBytes),
            Decode("briefing-valid", "SET_BRIEFING_TEXT", briefingBytes),
            Decode("briefing-absent-var", "SET_BRIEFING_TEXT", absentBriefing),
            Decode("ping-truncated", "PING", shortPing),
            Decode("side-attribute-truncated", "SIDE_ATTRIBUTE_CHANGE", shortSide),
            Decode("briefing-bad-offset", "SET_BRIEFING_TEXT", badOffset),
            Decode("briefing-bad-length", "SET_BRIEFING_TEXT", badLength),
            Decode("ping-wrong-fmid", "PING", wrongIdPing),
            Decode("ping-wrong-cbmsg", "PING", wrongCountPing),
            Decode("zero-id-as-ping", "PING", zeroId),
            Decode("zero-id-as-side-attribute", "SIDE_ATTRIBUTE_CHANGE", zeroId),
            Decode("zero-id-as-briefing", "SET_BRIEFING_TEXT", zeroId),
            Decode("briefing-max-size", "SET_BRIEFING_TEXT", briefingMaxBytes),
        };

        // ── packet rows: literal multi-message CRC, empty, truncation, count,
        //    header/cbmsg shapes, zero id and the maximum frame ─────────────
        byte[][] pingOnly = { pingBytes };
        byte[][] multi = { pingBytes, sideBytes, briefingBytes };
        byte[][] zeroIdMessages = { zeroId };
        byte[][] maxMessages = { briefingMaxBytes };
        var badCount = new byte[257][];
        for (int i = 0; i < badCount.Length; i++) badCount[i] = new byte[] { 4, 0, 80, 0 };

        byte[] neither = { 3, 0, 35 };
        byte[] wrongCrc = FedPacket.Pack(pingBytes);
        wrongCrc[^1] ^= 0xFF;
        byte[] partialHeader = Frame(new byte[] { 4, 0, 80, 0, 0xFF });
        byte[] zeroCbmsg = Frame(new byte[] { 0, 0, 80, 0 });
        byte[] overrunCbmsg = Frame(new byte[] { 8, 0, 80, 0 });

        var packetRows = new object?[]
        {
            Packet("empty", Array.Empty<byte[]>(), null),
            Packet("single-ping", pingOnly, null),
            Packet("multi-three", multi, null),
            Packet("zero-id", zeroIdMessages, null),
            Packet("max-size-briefing", maxMessages, null),
            Packet("short-packet", Array.Empty<byte[]>(), neither),
            Packet("crc-mismatch", pingOnly, wrongCrc),
            Packet("bad-count-257", badCount, null),
            Packet("partial-header", Array.Empty<byte[]>(), partialHeader),
            Packet("zero-cbmsg", Array.Empty<byte[]>(), zeroCbmsg),
            Packet("cbmsg-overrun", Array.Empty<byte[]>(), overrunCbmsg),
        };

        var catalog = new object?[]
        {
            CatalogEntry(0), CatalogEntry(Ping.Fmid), CatalogEntry(SideAttributeChange.Fmid),
            CatalogEntry(SetBriefingText.Fmid), CatalogEntry(ChatMessage.Fmid),
        };

        var oracle = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tools/rs-oracle/manifest/manifest.json")));
        var sources = new[]
        {
            "src/Allegiance.Core/Wire/FedPacket.cs",
            "src/Allegiance.Core/Wire/FedMsgCrc.cs",
            "src/Allegiance.Core/Wire/WireWire.cs",
            "src/Allegiance.Core/Wire/FedMessageHeader.cs",
            "src/Allegiance.Core/Wire/Ping.cs",
            "src/Allegiance.Core/Wire/SideAttributeChange.cs",
            "src/Allegiance.Core/Wire/SetBriefingText.cs",
            "src/Allegiance.Core/Wire/ZtsBlob.cs",
        };

        var document = new Dictionary<string, object?>
        {
            ["schema"] = "rs-schema-corpus/1",
            ["oracleSha"] = oracle.RootElement.GetProperty("oracle_sha").GetString(),
            ["endian"] = "little",
            ["target"] = "linux-x64 net10.0 Debug, checked=false, invariant-culture",
            ["provenance"] = "Independent C# production calls. Encode rows are the shipped Encode() bytes; decode/packet rows are the shipped Decode()/FedPacket.Unpack() outcomes.",
            ["inputs"] = sources.Select(path => new Dictionary<string, object?>
            {
                ["path"] = path,
                ["sha256"] = Hash(File.ReadAllBytes(Path.Combine(root, path))),
            }).ToArray(),
            ["messages"] = messageTable,
            ["decode"] = decodeRows,
            ["packets"] = packetRows,
            ["catalog"] = catalog,
        };

        Write(Path.Combine(output, "schema-corpus.json"), document);
        string corpus = Hash(File.ReadAllBytes(Path.Combine(output, "schema-corpus.json")));
        File.WriteAllText(Path.Combine(output, "SHA256SUMS"), $"{corpus}  schema-corpus.json\n");
        Console.WriteLine($"schema corpus: {messageTable.Length} messages, {decodeRows.Length} decode rows, {packetRows.Length} packet rows; SHA-256 receipt written");
        return 0;
    }

    private static byte[] Frame(byte[] messageRegion)
    {
        byte[] packet = new byte[messageRegion.Length + FedPacket.CrcWidth];
        messageRegion.CopyTo(packet, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(
            packet.AsSpan(messageRegion.Length), FedMsgCrc.Compute(messageRegion));
        return packet;
    }

    private static Dictionary<string, object?> CatalogEntry(ushort fmid) => new()
    {
        ["fmid"] = fmid,
        ["name"] = FedMessageCatalog.Name(fmid),
    };

    private static Dictionary<string, object?> Packet(string name, byte[][] messages, byte[]? packet)
    {
        byte[] bytes = packet ?? FedPacket.Pack(messages);
        int messageBytes = Math.Max(0, bytes.Length - FedPacket.CrcWidth);
        var row = new Dictionary<string, object?>
        {
            ["case"] = name,
            ["messageBytesHex"] = Hex(bytes.AsSpan(0, messageBytes)),
            ["packetHex"] = Hex(bytes),
        };
        try
        {
            byte[][] decoded = FedPacket.Unpack(bytes);
            row["outcome"] = "ok";
            row["messagesHex"] = decoded.Select(m => Hex(m)).ToArray();
        }
        catch (Exception e)
        {
            row["outcome"] = e.GetType().FullName;
            row["exceptionMessage"] = e.Message;
        }
        return row;
    }

    private static Dictionary<string, object?> Decode(string name, string message, byte[] bytes)
    {
        var row = new Dictionary<string, object?>
        {
            ["case"] = name,
            ["message"] = message,
            ["hex"] = Hex(bytes),
        };
        try
        {
            Dictionary<string, object?> values;
            byte[] reencoded;
            switch (message)
            {
                case "PING":
                {
                    var m = Ping.Decode(bytes);
                    values = new()
                    {
                        ["time_client"] = m.TimeClient,
                        ["time_server"] = m.TimeServer,
                        ["fmg"] = m.Fmg,
                    };
                    reencoded = m.Encode();
                    break;
                }
                case "SIDE_ATTRIBUTE_CHANGE":
                {
                    var m = SideAttributeChange.Decode(bytes);
                    values = new()
                    {
                        ["side_id"] = m.SideId,
                        ["gas_bits"] = m.GasAttributes.Select(f => (ulong)BitConverter.SingleToUInt32Bits(f)).ToArray(),
                    };
                    reencoded = m.Encode();
                    break;
                }
                case "SET_BRIEFING_TEXT":
                {
                    var m = SetBriefingText.Decode(bytes);
                    values = new()
                    {
                        ["f_generate_civ_briefing"] = m.FGenerateCivBriefing,
                        ["text_hex"] = Hex(Encoding.Latin1.GetBytes(m.Text)),
                    };
                    reencoded = m.Encode();
                    break;
                }
                default:
                    throw new ArgumentException($"unknown message {message}");
            }
            row["outcome"] = "ok";
            row["values"] = values;
            row["reencodedHex"] = Hex(reencoded);
        }
        catch (Exception e)
        {
            row["outcome"] = e.GetType().FullName;
            row["exceptionMessage"] = e.Message;
        }
        return row;
    }

    /// <summary>
    /// Allocation and time per operation for the three proofs. Encode/decode are
    /// the shipped C# methods (they allocate their result, as the production
    /// paths do); the Rust side encodes into a caller buffer instead.
    /// </summary>
    private static int Bench(int iterations)
    {
        var ping = new Ping { TimeClient = 0x12345678u, TimeServer = 0xFFFFFFFFu, Fmg = -1 };
        var side = new SideAttributeChange { SideId = -1 };
        for (int i = 0; i < SideAttributeChange.GaCount; i++) side.GasAttributes[i] = i * 0.25f;
        var briefing = new SetBriefingText { Text = "café", FGenerateCivBriefing = true };

        byte[] pingBytes = ping.Encode();
        byte[] sideBytes = side.Encode();
        byte[] briefingBytes = briefing.Encode();

        var rows = new List<object?>();
        Measure("PING", iterations, () => ping.Encode(), () => Ping.Decode(pingBytes), rows);
        Measure("SIDE_ATTRIBUTE_CHANGE", iterations, () => side.Encode(), () => SideAttributeChange.Decode(sideBytes), rows);
        Measure("SET_BRIEFING_TEXT", iterations, () => briefing.Encode(), () => SetBriefingText.Decode(briefingBytes), rows);
        Console.WriteLine(JsonSerializer.Serialize(new { iterations, rows }, Json));
        return 0;
    }

    private static void Measure(string name, int iterations, Func<byte[]> encode, Func<object> decode,
        List<object?> rows)
    {
        for (int i = 0; i < 10_000; i++)
        {
            _ = encode();
            _ = decode();
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++) _ = encode();
        watch.Stop();
        double encodeNs = watch.Elapsed.TotalNanoseconds / iterations;
        double encodeBytes = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)iterations;

        before = GC.GetAllocatedBytesForCurrentThread();
        watch.Restart();
        for (int i = 0; i < iterations; i++) _ = decode();
        watch.Stop();
        double decodeNs = watch.Elapsed.TotalNanoseconds / iterations;
        double decodeBytes = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)iterations;

        rows.Add(new Dictionary<string, object?>
        {
            ["message"] = name,
            ["encodeNs"] = Math.Round(encodeNs, 1),
            ["encodeBytes"] = encodeBytes,
            ["decodeNs"] = Math.Round(decodeNs, 1),
            ["decodeBytes"] = decodeBytes,
        });
    }
}
