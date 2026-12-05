using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace RsOracle.Bundles;

public static class Examples
{
    public static ServerShipUpdate Pose() => ServerShipUpdate.FromValues(-1, 0xffff,
        new ControlData(-1, .5f, 1, -.5f), 0xffffffff, new Vector3(123.5f, -2, 0), Orientation.Identity,
        new Vector3(-3, 4, 0), [0, 1, -1], 1, .5f, 0, .25f, .75f, 1, .5f);
    public static void Export()
    {
        var encoded = new List<object>();
        var failures = new List<object>();
        var codecIds = new Dictionary<int, List<string>>();
        foreach (var type in typeof(IFedMessage).Assembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IFedMessage).IsAssignableFrom(t)).OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            try
            {
                var message = type == typeof(ClusterWarningUpdate) ? ClusterWarningUpdate.From(1, 2, secured: true) :
                    type == typeof(MissileLockUpdate) ? (IFedMessage)MissileLockUpdate.From(1, -1, .5f, new Vector3(10, 20, 30), "Synthetic") :
                    (IFedMessage)Activator.CreateInstance(type)!;
                if (message is ActiveTurretUpdate turret) turret.Atu = ClientActiveTurretUpdate.From(1, new ControlData(-1, 0, 1, .5f), Orientation.Identity);
                if (message is ShipUpdate ship) ship.Payload = ClientShipUpdate.FromControls(1, 0xffff, new ControlData(-1, 0, 1, .5f));
                if (message is TreasureSpawn treasure) treasure.Data = DataTreasureIGC.Decode(new byte[DataTreasureIGC.Size]);
                if (message is GameOver gameOver) gameOver.Sides = gameOver.Sides.Select(s => s with { SideName = "" }).ToArray();
                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                    if (field.GetValue(message) is null)
                    {
                        if (field.FieldType == typeof(ServerShipUpdate)) field.SetValue(message, Pose());
                        else if (field.FieldType == typeof(string)) field.SetValue(message, "");
                        else if (field.FieldType.IsArray) field.SetValue(message, Array.CreateInstance(field.FieldType.GetElementType()!, 0));
                    }
                if (message is GunfireBatch batch) { batch.Tick = 123; batch.Records = [new ProjectileInstance { TimeCreate = 123 }]; }
                var data = message.Encode();
                int fmid = message.GetFmid();
                if (!codecIds.TryGetValue(fmid, out var codecNames)) codecIds[fmid] = codecNames = [];
                codecNames.Add(type.Name);
                encoded.Add(new { codec = type.Name, id = message.GetFmid(), provenance = "csharp-production", source = WireSources.CodecSources[type.Name], hex = Convert.ToHexStringLower(data), sha256 = Program.Hash(data) });
            }
            catch (Exception e)
            {
                failures.Add(new { codec = type.Name, outcome = (e.InnerException ?? e).GetType().FullName, message = (e.InnerException ?? e).Message });
            }
        }
        if (failures.Count != 0) throw new InvalidOperationException("Production example construction failed: " + System.Text.Json.JsonSerializer.Serialize(failures));
        Program.Write("production.json", new { examples = encoded, defaultConstructionRefused = failures });

        var coverage = new List<object>();
        const string ledger = "docs/plans/rust-server/ledger/wire.csv";
        using (var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(Path.Combine(Program.Root, ledger)))
        {
            parser.SetDelimiters(","); parser.HasFieldsEnclosedInQuotes = true;
            _ = parser.ReadFields();
            while (!parser.EndOfData)
            {
                var row = parser.ReadFields()!; int id = int.Parse(row[0], System.Globalization.CultureInfo.InvariantCulture);
                var codecs = codecIds.GetValueOrDefault(id, []);
                if (row[4] != "inactive" && codecs.Count == 0) throw new InvalidOperationException("Missing live codec fixture " + row[0]);
                coverage.Add(new { id, message = row[1], declaredDirection = row[2], directionsAtOracle = row[3], statusAtOracle = row[4], origin = row[5],
                    codecs, serverSitesAtOracle = row[8], nativeCitationAtOracle = row[9], consumer = row[10],
                    fixture = codecs.Count == 0 ? null : "production.json", note = row[4] == "inactive" ? "No production server producer at the frozen oracle. Any encoding here is an offline codec example only." : "Production encoder bytes; independent literals are separately labeled in source-vectors.json." });
            }
        }
        Program.Write("wire-coverage.json", coverage);
        WireSources.Inputs.Add(new(ledger, Program.Hash(File.ReadAllBytes(Path.Combine(Program.Root, ledger)))));

        var ack = new LogonAck { CharNameOrFailureReason = "OK", ShipID = -1, FValidated = true }.Encode();
        var ping = new Ping { TimeClient = 0xffffffff, Fmg = 1 }.Encode();
        var multi = FedPacket.Pack(new[] { ack, ping });
        // The zero-residue suffix is hand-worked from the CRC state for empty input:
        // folding FF FF FF FF under reflected IEEE with seed FFFFFFFF gives zero.
        byte[] zero = [255, 255, 255, 255];
        if (FedMsgCrc.Compute(zero) != 1) throw new InvalidOperationException("zero CRC guard drift");
        var crc = new List<object>();
        void Crc(string name, byte[] input, uint? known, string provenance, string? source = null)
        {
            uint actual = FedMsgCrc.Compute(input);
            if (known is { } expected && actual != expected) throw new InvalidOperationException(name);
            crc.Add(new { name, provenance, source, nativeCitations = new[] { "_Utility/CRC.cpp:162-176", "_Utility/Messages.cpp:529-537" }, hex = Convert.ToHexStringLower(input), expected = actual.ToString("x8"), sha256 = Program.Hash(input) });
        }
        var check = WireSources.CrcControls["MatchesKnownVector_NoFinalXor"].Single();
        var zeroControl = WireSources.CrcControls["ZerosMappedToOne_And_EmptyIsAllOnes"][0];
        var emptyControl = WireSources.CrcControls["ZerosMappedToOne_And_EmptyIsAllOnes"][1];
        byte[] checkInput = Convert.FromHexString(Capture.Vectors.Values.Single(v => v.Id.StartsWith("FedMsgCrcTests.MatchesKnownVector_NoFinalXor[0]|", StringComparison.Ordinal) && v.Role == "local:data").Hex);
        byte[] zeroInput = Convert.FromHexString(Capture.Vectors.Values.Single(v => v.Id.StartsWith("FedMsgCrcTests.ZerosMappedToOne_And_EmptyIsAllOnes[0]|", StringComparison.Ordinal) && v.Role == "literal-array").Hex);
        Crc("ieee-check-no-final-xor", checkInput, check.Expected, "literal-native-cited", check.Source);
        Crc("empty-seed", [], emptyControl.Expected, "hand-worked", emptyControl.Source);
        Crc("single-zero", zeroInput, zeroControl.Expected, "literal-native-cited", zeroControl.Source);
        Crc("zero-mapped-to-one", zero, 1, "hand-worked");
        Crc("multi-message", multi[..^4], null, "csharp-production");
        Program.Write("crc.json", new { polynomial = "edb88320", seed = "ffffffff", finalXor = "00000000", zeroMapping = 1, vectors = crc });

        var boundary = new LogonAck { CharNameOrFailureReason = new string('X', 65514) }.Encode();
        if (boundary.Length != 65535 || VarItem.Read(boundary.AsSpan(4)) != new VarItem(20, 65515)) throw new InvalidOperationException("var boundary");
        File.WriteAllBytes(Path.Combine(Program.Output, "var-item-max.bin"), boundary);
        Program.Write("boundaries.json", new {
            varItem = new { path = "var-item-max.bin", provenance = "csharp-production", source = "src/Allegiance.Core/Wire/LogonAck.cs:47", length = boundary.Length, ib = 20, cb = 65515, decodedStringLength = LogonAck.Decode(boundary).CharNameOrFailureReason!.Length },
            compactPose = new { provenance = "csharp-production", nativeCitations = new[] { "Igc/igc.h:2444", "Igc/igc.h:2137", "Igc/igc.h:2275" }, hex = Convert.ToHexStringLower(new SingleShipUpdate { Ship = Pose(), OtTarget = -1, OidTarget = -1 }.Encode()) },
            multiMessage = new { provenance = "csharp-production", hex = Convert.ToHexStringLower(multi), messageIds = new[] { 2, 35 } }
        });
        var outcomes = new List<object>();
        void Probe(string name, string layer, byte[] input, Func<object?> action)
        {
            try { outcomes.Add(new { name, layer, hex = Convert.ToHexStringLower(input), status = "accepted", result = action(), exceptionType = (string?)null, message = (string?)null }); }
            catch (Exception e) { outcomes.Add(new { name, layer, hex = Convert.ToHexStringLower(input), status = "exception", result = (object?)null, exceptionType = e.GetType().FullName, message = e.Message }); }
        }
        byte[] shortHeader = [1, 2, 3];
        Probe("short-header", "FedMessageHeader.Read", shortHeader, () => FedMessageHeader.Read(shortHeader));
        Probe("short-crc-slot", "FedPacket.Unpack", shortHeader, () => FedPacket.Unpack(shortHeader).Length);
        var partial = FedPacket.Pack(new byte[] { 4, 0, 1 });
        Probe("partial-message-header", "FedPacket.Unpack", partial, () => FedPacket.Unpack(partial).Length);
        var length = FedPacket.Pack(new byte[] { 255, 255, 1, 0 });
        Probe("bad-length", "FedPacket.Unpack", length, () => FedPacket.Unpack(length).Length);
        var badCrc = (byte[])multi.Clone(); badCrc[^1] ^= 1;
        Probe("bad-crc", "FedPacket.Unpack", badCrc, () => FedPacket.Unpack(badCrc).Length);
        var overlong = (byte[])ack.Clone(); BinaryPrimitives.WriteUInt16LittleEndian(overlong.AsSpan(6), ushort.MaxValue);
        Probe("over-long-var-item", "LogonAck.Decode", overlong, () => LogonAck.Decode(overlong));
        var unknown = FedPacket.Pack(new byte[] { 4, 0, 255, 255 });
        Probe("unknown-id", "FedPacket.Unpack (framing accepts unknown; dispatcher outcomes are separate)", unknown, () => FedPacket.Unpack(unknown).Select(m => FedMessageHeader.Read(m).Fmid).ToArray());
        var truncated = ack[..^1];
        Probe("truncated-message", "LogonAck.Decode", truncated, () => LogonAck.Decode(truncated));
        var overflow = new LogonAck { CharNameOrFailureReason = new string('X', 65515) }.Encode();
        // Preserve the oracle's unchecked ushort wrap; do not 'fix' encoder behavior.
        Probe("ushort-length-overflow", "LogonAck.Decode (encoder cbmsg wraps to zero)", overflow, () => LogonAck.Decode(overflow));
        var cap = FedPacket.Pack(Enumerable.Repeat(new byte[] { 4, 0, 255, 255 }, FedPacket.MaxMessagesPerPacket + 1));
        Probe("message-count-overflow", "FedPacket.Unpack", cap, () => FedPacket.Unpack(cap).Length);
        Program.Write("errors.json", outcomes);
        // Hash all production wire sources, so even uncovered/inactive declarations
        // participate in provenance and future coverage expansion.
        foreach (var path in Directory.GetFiles(Path.Combine(Program.Root, "src/Allegiance.Core/Wire"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            WireSources.Inputs.Add(new(Path.GetRelativePath(Program.Root, path).Replace('\\', '/'), Program.Hash(File.ReadAllBytes(path))));
    }
}
