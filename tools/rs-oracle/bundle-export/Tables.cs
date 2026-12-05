using System.Buffers.Binary;
using System.Collections;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.Replay;

namespace RsOracle.Bundles;

public static class Tables
{
    // Canonical, sorted field names; integral enums; raw IEEE bit strings; list
    // order stays observable. This is decoded data, never a hash of raw payloads.
    public static JsonNode? Canon(object? value)
    {
        if (value is null) return null;
        if (value is float f) return new JsonObject { ["f32"] = BitConverter.SingleToUInt32Bits(f).ToString("x8") };
        if (value is double d) return new JsonObject { ["f64"] = BitConverter.DoubleToUInt64Bits(d).ToString("x16") };
        if (value is string s) return JsonValue.Create(s);
        if (value is bool b) return JsonValue.Create(b);
        if (value.GetType().IsEnum) return JsonValue.Create(Convert.ToInt64(value));
        if (value is byte or sbyte or short or ushort or int or uint or long or ulong) return JsonValue.Create(Convert.ToDecimal(value));
        if (value is IEnumerable sequence)
        {
            var array = new JsonArray(); foreach (var item in sequence) array.Add(Canon(item)); return array;
        }
        var obj = new JsonObject();
        foreach (var prop in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0).OrderBy(p => p.Name, StringComparer.Ordinal)) obj[prop.Name] = Canon(prop.GetValue(value));
        foreach (var field in value.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name, StringComparer.Ordinal)) obj[field.Name] = Canon(field.GetValue(value));
        return obj;
    }
    private static object Dump(string locator, byte[] raw, bool core, bool publish, bool encrypted = false)
    {
        var file = IgcReader.Parse(raw, encrypted);
        object decoded = core ? StaticCore.Load(file) : MissionMap.Load(file);
        var tables = new List<object>();
        foreach (var prop in decoded.GetType().GetProperties().Where(p => p.Name != "Version").OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            var table = prop.GetValue(decoded)!;
            var rows = new List<JsonNode?>(); var ids = new List<JsonNode?>();
            if (table is IEnumerable sequence)
            {
                foreach (var row in sequence)
                {
                    var key = row.GetType().GetProperty("Key");
                    var item = key is null ? row : row.GetType().GetProperty("Value")!.GetValue(row)!;
                    rows.Add(Canon(item));
                    var id = key?.GetValue(row) ?? item.GetType().GetProperty(prop.Name switch { "Clusters" => "ClusterId", "Warps" => "WarpId", "Stations" => "StationId", "Asteroids" => "AsteroidId", _ => "Id" })?.GetValue(item);
                    ids.Add(Canon(id));
                }
            }
            else { rows.Add(Canon(table)); ids.Add(null); }
            var canonical = new JsonArray(rows.ToArray());
            var dump = Program.Bytes(canonical);
            tables.Add(new { name = prop.Name, rowCount = rows.Count, ids, sha256 = Program.Hash(dump), canonical = publish ? canonical : null });
        }
        return new { locator, encrypted, inputSha256 = Program.Hash(raw), wrapper = file.Wrapper.ToString(), version = file.Version, recordCount = file.Records.Count, tables };
    }
    private static byte[] Container(bool core, (IgcObjectType Type, byte[] Bytes)[] records)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        if (core) w.Write(1);
        w.Write(records.Sum(r => 6 + r.Bytes.Length));
        foreach (var (type, data) in records) { w.Write((short)type); w.Write(data.Length); w.Write(data); }
        return stream.ToArray();
    }
    public static void Export(bool includePrivate)
    {
        var staticRecords = new (IgcObjectType, byte[])[] {
            (IgcObjectType.Constants, new byte[DataConstantsIGC.Size]),
            (IgcObjectType.ProjectileType, new byte[DataProjectileTypeIGC.Size]),
            (IgcObjectType.MissileType, new byte[DataMissileTypeIGC.Size]),
            (IgcObjectType.MineType, new byte[DataMineTypeIGC.Size]),
            (IgcObjectType.ProbeType, new byte[DataProbeTypeIGC.Size]),
            (IgcObjectType.ChaffType, new byte[DataChaffTypeIGC.Size]),
            (IgcObjectType.Civilization, new byte[DataCivilizationIGC.Size]),
            (IgcObjectType.HullType, new byte[DataHullTypeIGC.Size]),
            (IgcObjectType.PartType, new byte[DataLauncherTypeIGC.Size]),
            (IgcObjectType.PartType, new byte[DataPartTypeIGC.Weapon.PayloadSize]),
            (IgcObjectType.StationType, new byte[DataStationTypeIGC.Size]),
            (IgcObjectType.Development, new byte[DataDevelopmentIGC.Size]),
            (IgcObjectType.DroneType, new byte[DataDroneTypeIGC.Size]),
            (IgcObjectType.TreasureSet, new byte[DataTreasureSetIGC.HeadSize])
        };
        BinaryPrimitives.WriteInt16LittleEndian(staticRecords.Single(r => r.Item1 == IgcObjectType.PartType && r.Item2.Length == DataPartTypeIGC.Weapon.PayloadSize).Item2.AsSpan(376), (short)EquipmentType.Weapon);
        // Distinct raw-bit controls make the canonical serializer sensitive to
        // float normalization, signed zero and element order even on public data.
        BinaryPrimitives.WriteUInt32LittleEndian(staticRecords[0].Item2, 0x80000000);
        BinaryPrimitives.WriteUInt32LittleEndian(staticRecords[0].Item2.AsSpan(4), 0x3f800000);
        BinaryPrimitives.WriteUInt32LittleEndian(staticRecords[0].Item2.AsSpan(8), 0x7fc01234);
        var core = Container(true, staticRecords);
        var map = Container(false, [(IgcObjectType.Cluster, new byte[DataClusterIGC.Size]), (IgcObjectType.Warp, new byte[DataWarpIGC.Size]), (IgcObjectType.Station, new byte[DataStationIGC.Size]), (IgcObjectType.Asteroid, new byte[DataAsteroidIGC.Size])]);
        File.WriteAllBytes(Path.Combine(Program.Output, "synthetic-core.igc"), core);
        File.WriteAllBytes(Path.Combine(Program.Output, "synthetic-map.igc"), map);
        byte[] encryptedCore = Encrypt(core, 8);
        File.WriteAllBytes(Path.Combine(Program.Output, "synthetic-core-encrypted.igc"), encryptedCore);
        Program.Write("tables.json", new { schema = "rs-decoded-tables/1", canonical = "JSON indented two spaces, sorted property names, LF, f32/f64 lowercase raw-bit hex objects; original row order; final LF", provenance = "hand-worked", nativeCitations = new[] { "Igc/igc.h:114-160", "Igc/missionigc.cpp:94-109" }, inputs = new[] { Dump("synthetic-core.igc", core, true, true), Dump("synthetic-map.igc", map, false, true), Dump("synthetic-core-encrypted.igc", encryptedCore, true, true, encrypted: true) } });
        ServerOutcomes.Export(StaticCore.Load(IgcReader.Parse(core)), MissionMap.Load(IgcReader.Parse(map)));
        Alr();
        if (includePrivate) Private();
        foreach (var p in new[] { "tools/rs-oracle/manifest/private-inputs.json", "src/Allegiance.Core/IgcReader.cs", "src/Allegiance.Core/Model/StaticCore.cs", "src/Allegiance.Core/Model/MissionMap.cs", "src/Allegiance.ClientCore/Replay/WireRecording.cs", "data/benchmarks/battle.alr" }.Concat(Directory.GetFiles(Path.Combine(Program.Root, "src/Allegiance.Core/Data"), "Data*IGC.cs").Select(p => Path.GetRelativePath(Program.Root, p))).Distinct())
            WireSources.Inputs.Add(new(p.Replace('\\', '/'), Program.Hash(File.ReadAllBytes(Path.Combine(Program.Root, p)))));
    }
    private static byte[] Encrypt(byte[] raw, int bodyStart)
    {
        var encrypted = (byte[])raw.Clone(); uint previous = 0;
        for (int offset = bodyStart; offset < raw.Length; offset += 4)
        {
            uint current = 0;
            for (int i = 0; i < Math.Min(4, raw.Length - offset); i++)
            {
                byte value = raw[offset + i]; current |= (uint)value << (8 * i);
                encrypted[offset + i] = (byte)(value ^ (byte)(previous >> (8 * i)));
            }
            previous = current;
        }
        return encrypted;
    }
    private static void Alr()
    {
        var replay = new BattleReplay(Path.Combine(Program.Root, "data/benchmarks/battle.alr"));
        // Decode the committed capture but export only aggregate packet/ID hashes.
        // No player names, chat, authentication or private table payload escapes.
        var counts = new SortedDictionary<ushort, int>();
        using var bytes = new MemoryStream();
        var captured = new List<object>(); var selected = new HashSet<ushort>();
        var safe = new Dictionary<ushort, (string Codec, int Size)> {
            [14] = (nameof(SetStartTime), SetStartTime.FixedSize), [35] = (nameof(Ping), Ping.FixedSize),
            [37] = (nameof(MissionStageMessage), MissionStageMessage.FixedSize), [60] = (nameof(MoneyChange), MoneyChange.FixedSize),
            [78] = (nameof(SingleShipUpdate), SingleShipUpdate.FixedSize), [115] = (nameof(SetMoney), SetMoney.FixedSize)
        };
        byte[]? capturedPacket = null; int packetIndex = 0;
        foreach (var packet in replay.Packets.Where(p => p.ViewSector is null))
        {
            bytes.Write(packet.Payload);
            var messages = Allegiance.Core.Wire.FedPacket.Unpack(packet.Payload);
            if (capturedPacket is null && messages.All(m => safe.ContainsKey(FedMessageHeader.Read(m).Fmid))) capturedPacket = packet.Payload;
            for (int messageIndex = 0; messageIndex < messages.Length; messageIndex++)
            {
                var msg = messages[messageIndex];
                var id = Allegiance.Core.Wire.FedMessageHeader.Read(msg).Fmid;
                counts[id] = counts.GetValueOrDefault(id) + 1;
                if (safe.TryGetValue(id, out var descriptor) && selected.Add(id))
                {
                    if (msg.Length != descriptor.Size) throw new InvalidDataException("captured fixed-size allowlist drift");
                    captured.Add(new { id, codec = descriptor.Codec, provenance = "captured-sanitized", source = "data/benchmarks/battle.alr", packetIndex, messageIndex,
                        nativeCitations = WireSources.NativeCites(File.ReadAllText(Path.Combine(Program.Root, WireSources.CodecSources[descriptor.Codec].Split(':')[0]))),
                        redaction = "Fixed-size numeric-only allowlist. Exact message bytes retained; other messages/identities/chat/core/map data omitted. No repacking.",
                        hex = Convert.ToHexStringLower(msg), sha256 = Program.Hash(msg) });
                }
            }
            packetIndex++;
        }
        Program.Write("captured.json", captured);
        if (selected.Count != safe.Count || capturedPacket is null) throw new InvalidDataException("capture allowlist coverage drift");
        File.WriteAllBytes(Path.Combine(Program.Output, "captured-numeric-packet.bin"), capturedPacket);
        var crc = JsonNode.Parse(File.ReadAllText(Path.Combine(Program.Output, "crc.json")))!;
        crc["vectors"]!.AsArray().Add(new JsonObject {
            ["name"] = "captured-numeric-packet", ["provenance"] = "captured-sanitized", ["source"] = "data/benchmarks/battle.alr",
            ["hex"] = Convert.ToHexStringLower(capturedPacket[..^4]), ["expected"] = BinaryPrimitives.ReadUInt32LittleEndian(capturedPacket.AsSpan(capturedPacket.Length - 4)).ToString("x8"),
            ["sha256"] = Program.Hash(capturedPacket[..^4])
        });
        Program.Write("crc.json", crc);
        // Public, synthetic P729RPL1 explicitly exercises the legacy branch.
        var synthetic = Path.Combine(Program.Output, "legacy.alr");
        using (var writer = new BinaryWriter(new GZipStream(File.Create(synthetic), CompressionLevel.SmallestSize)))
        {
            writer.Write("P729RPL1"); writer.Write(1234L);
            byte[] packet = Allegiance.Core.Wire.FedPacket.Pack(new Allegiance.Core.Wire.Ping { TimeClient = 12 }.Encode());
            writer.Write(packet.Length); writer.Write(packet);
        }
        var legacy = new BattleReplay(synthetic);
        using var session = new Allegiance.ClientCore.Session.ConnectionSession();
        while (!legacy.Finished) legacy.Advance(session);
        var legacyStateHash = legacy.FrameStateHash(session);
        Program.Write("alr.json", new { reader = "Allegiance.ClientCore.Replay.BattleReplay", legacy = new { path = "legacy.alr", version = "P729RPL1", provenance = "hand-worked", stateSha256 = legacyStateHash, decodedThrough = "ConnectionSession.ReplayPacket", packets = legacy.Packets.Count, durationMicroseconds = legacy.DurationMicroseconds, decodedMessageId = Allegiance.Core.Wire.FedMessageHeader.Read(Allegiance.Core.Wire.FedPacket.Unpack(legacy.Packets[0].Payload)[0]).Fmid }, committedCapture = new { source = "data/benchmarks/battle.alr", provenance = "captured-sanitized", redaction = "Only counts and hashes retained; no packet contents or identities exported.", packets = replay.Packets.Count, durationMicroseconds = replay.DurationMicroseconds, payloadSha256 = Program.Hash(bytes.ToArray()), messageCounts = counts.Select(kv => new { id = kv.Key, count = kv.Value }) } });
    }
    private static void PrivateWrite(object value) => File.WriteAllBytes(Program.Output + "-private-tables.json", Program.Bytes(value));
    private static void Private()
    {
        var destination = Path.GetFullPath(Program.Output);
        if (destination == Program.Root || destination.StartsWith(Program.Root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("private manifests must be generated outside the repository");
        var locator = JsonNode.Parse(File.ReadAllText(Path.Combine(Program.Root, "tools/rs-oracle/manifest/private-inputs.json")))!;
        string? directory = Environment.GetEnvironmentVariable(locator["corpus_locator"]!["env"]!.GetValue<string>());
        if (string.IsNullOrEmpty(directory) || !File.Exists(Path.Combine(directory, "PCore001.igc")))
        {
            PrivateWrite(new { status = "skipped", reason = "private corpus missing" });
            Console.WriteLine("SKIP: private corpus missing"); return;
        }
        foreach (var item in locator["files"]!.AsArray())
        {
            string relative = item!["locator"]!.GetValue<string>().Split('/')[1];
            string path = Path.Combine(directory, relative);
            if (!File.Exists(path)) { Console.WriteLine("SKIP: private corpus missing (input locator)"); PrivateWrite(new { status = "skipped", reason = "private corpus missing", missing = relative }); return; }
            if (Program.Hash(File.ReadAllBytes(path)) != item["sha256"]!.GetValue<string>()) throw new InvalidDataException($"private locator hash mismatch: {relative}");
        }
        var dumps = new List<object>();
        foreach (var item in locator["files"]!.AsArray().Where(i => i!["locator"]!.GetValue<string>().EndsWith(".igc", StringComparison.OrdinalIgnoreCase)))
        {
            string relative = item!["locator"]!.GetValue<string>().Split('/')[1];
            var raw = File.ReadAllBytes(Path.Combine(directory, relative));
            if (Program.Hash(raw) != item["sha256"]!.GetValue<string>()) throw new InvalidDataException($"private locator hash mismatch: {relative}");
            dumps.Add(Dump(item["locator"]!.GetValue<string>(), raw, true, false));
        }
        foreach (var item in locator["maps"]!["files"]!.AsArray().Where(i => i!["exists"]!.GetValue<bool>()))
        {
            string name = item!["name"]!.GetValue<string>(); string path = Path.Combine(directory, name + ".igc");
            if (!File.Exists(path)) { Console.WriteLine("SKIP: private corpus missing (map locator)"); PrivateWrite(new { status = "skipped", reason = "private corpus missing", missing = name }); return; }
            var raw = File.ReadAllBytes(path);
            if (Program.Hash(raw) != item["sha256"]!.GetValue<string>()) throw new InvalidDataException($"private locator hash mismatch: {name}");
            dumps.Add(Dump("ALLEGIANCE_ARTWORK_PATH/" + name + ".igc", raw, false, false));
        }
        PrivateWrite(new { status = "generated", inputs = dumps });
    }
}
