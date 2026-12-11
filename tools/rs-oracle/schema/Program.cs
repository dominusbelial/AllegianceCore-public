using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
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

        // ── RS-H09: compact ship primitives, the 39-byte heavy record at its
        //    boundaries and the two composite messages (176, 78) ────────────
        var compact = CompactSection();

        // ── RS-H10: the per-ID sheet for wire ids 1–35 (except 26) ─────────
        var ids1_35 = Ids1To35.Build();

        // ── RS-H11: the EXPORT (26) envelope and its eight object subtypes ─
        var export26 = Export26.Build();
        // ── RS-H12: the per-ID sheet for wire ids 36–69 ────────────────────
        var ids36_69 = Ids36To69.Build();
        // ── RS-H13: the per-ID sheet for wire ids 70–112 ───────────────────
        var ids70_112 = Ids70To112.Build();
        // ── RS-H14: the per-ID sheet for wire ids 113–166 ────────────────────
        var ids113_166 = Ids113To166.Build();
        // ── RS-H15: the per-ID sheet for wire ids 167–200 ────────────────────
        var ids167_200 = Ids167To200.Build();
        // ── RS-H16: the per-ID sheet for the 21 port-only extensions ─────────
        var extensions = Extensions.Build();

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
            "src/Allegiance.Core/Wire/Compact/Quant.cs",
            "src/Allegiance.Core/Wire/HeavyShipsUpdate.cs",
            "src/Allegiance.Core/Wire/ShipWireSnapshot.cs",
            "src/Allegiance.Core/Wire/ServerShipUpdate.cs",
            "src/Allegiance.Core/Wire/SingleShipUpdate.cs",
            "src/Allegiance.Core/Wire/LogonRequest.cs",
            "src/Allegiance.Core/Wire/LogonAck.cs",
            "src/Allegiance.Core/Wire/Logoff.cs",
            "src/Allegiance.Core/Wire/BuyLoadoutRequest.cs",
            "src/Allegiance.Core/Wire/BuyLoadoutAck.cs",
            "src/Allegiance.Core/Wire/ExpandedPartData.cs",
            "src/Allegiance.Core/Wire/ObjectSpotted.cs",
            "src/Allegiance.Core/Wire/SetCluster.cs",
            "src/Allegiance.Core/Wire/DevCompleted.cs",
            "src/Allegiance.Core/Wire/PlayerInfo.cs",
            "src/Allegiance.Core/Wire/StaticMapInfo.cs",
            "src/Allegiance.Core/Wire/ProjectileInstance.cs",
            "src/Allegiance.Core/Wire/RankInfo.cs",
            "src/Allegiance.Core/Wire/SetStartTime.cs",
            "src/Allegiance.Core/Wire/SetTeamInfo.cs",
            "src/Allegiance.Core/Wire/PlayerRescued.cs",
            "src/Allegiance.Core/Wire/Ballot.cs",
            "src/Allegiance.Core/Wire/CancelBallot.cs",
            "src/Allegiance.Core/Wire/Vote.cs",
            "src/Allegiance.Core/Wire/ShipDelete.cs",
            "src/Allegiance.Core/Wire/RandomizeTeams.cs",
            "src/Allegiance.Core/Wire/ChatMessage.cs",
            "src/Allegiance.Core/Wire/ChatData.cs",
            "src/Allegiance.Core/Wire/ShipUpdate.cs",
            "src/Allegiance.Core/Wire/ClientShipUpdate.cs",
            "src/Allegiance.Core/Wire/TreasureSpawn.cs",
            "src/Allegiance.Core/Wire/DestroyTreasure.cs",
            "src/Allegiance.Core/Wire/NewShipInstance.cs",
            "src/Allegiance.Core/Wire/DropPart.cs",
            "src/Allegiance.Core/Wire/SwapPart.cs",
            "src/Allegiance.Core/Data/DataTreasureIGC.cs",
            "src/Allegiance.Core/Data/DataTreasureSetIGC.cs",
            "src/Allegiance.Core/Wire/ExportShip.cs",
            "src/Allegiance.Core/Wire/ExportStation.cs",
            "src/Allegiance.Core/Wire/ExportMine.cs",
            "src/Allegiance.Core/Wire/ExportProbe.cs",
            "src/Allegiance.Core/Wire/ExportAsteroid.cs",
            "src/Allegiance.Core/Wire/ExportWarp.cs",
            "src/Allegiance.Core/Wire/ExportBuildingEffect.cs",
            "src/Allegiance.Core/Wire/ExportCluster.cs",
            "src/Allegiance.Core/Wire/PartData.cs",
            "src/Allegiance.Core/Wire/DataMineExport.cs",
            "src/Allegiance.Core/Wire/DataProbeExport.cs",
            "src/Allegiance.Core/Wire/DataBuildingEffectExport.cs",
            "src/Allegiance.Core/Data/DataStationIGC.cs",
            "src/Allegiance.Core/Data/DataAsteroidIGC.cs",
            "src/Allegiance.Core/Data/DataWarpIGC.cs",
            "src/Allegiance.Core/Data/DataClusterIGC.cs",
            "src/Allegiance.Core/Wire/MissionStage.cs",
            "src/Allegiance.Core/Wire/MissionDef.cs",
            "src/Allegiance.Core/Wire/MissionParamsMsg.cs",
            "src/Allegiance.Core/Model/MissionGoals.cs",
            "src/Allegiance.Core/Wire/PositionReq.cs",
            "src/Allegiance.Core/Wire/PositionReqBroadcast.cs",
            "src/Allegiance.Core/Wire/PositionAck.cs",
            "src/Allegiance.Core/Wire/DelPositionReq.cs",
            "src/Allegiance.Core/Wire/DelPositionReqReason.cs",
            "src/Allegiance.Core/Wire/LockLobby.cs",
            "src/Allegiance.Core/Wire/LockSides.cs",
            "src/Allegiance.Core/Wire/PlayerReady.cs",
            "src/Allegiance.Core/Wire/TeamReady.cs",
            "src/Allegiance.Core/Wire/ForceTeamReady.cs",
            "src/Allegiance.Core/Wire/Docked.cs",
            "src/Allegiance.Core/Wire/ChangeTeamCiv.cs",
            "src/Allegiance.Core/Wire/AutoAccept.cs",
            "src/Allegiance.Core/Wire/StationsUpdate.cs",
            "src/Allegiance.Core/Wire/StationCapture.cs",
            "src/Allegiance.Core/Wire/StationDestroyed.cs",
            "src/Allegiance.Core/Wire/MoneyChange.cs",
            "src/Allegiance.Core/Wire/DockedNotify.cs",
            "src/Allegiance.Core/Wire/GameOver.cs",
            "src/Allegiance.Core/Wire/GameOverPlayers.cs",
            "src/Allegiance.Core/Wire/BucketDonate.cs",
            "src/Allegiance.Core/Wire/BucketStatus.cs",
            "src/Allegiance.Core/Wire/PlayerDonate.cs",
            "src/Allegiance.Core/Wire/SideInactive.cs",
            "src/Allegiance.Core/Wire/FireMissile.cs",
            "src/Allegiance.Core/Wire/MissileLaunchData.cs",
            "src/Allegiance.Core/Wire/SideTechChange.cs",
            "src/Allegiance.Core/Wire/Eject.cs",
            "src/Allegiance.Core/Wire/Suicide.cs",
            "src/Allegiance.Core/Wire/FireExpendableRequest.cs",
            "src/Allegiance.Core/Wire/MissileDestroyed.cs",
            "src/Allegiance.Core/Wire/MineDestroyed.cs",
            "src/Allegiance.Core/Wire/ProbeDestroyed.cs",
            "src/Allegiance.Core/Wire/AsteroidDestroyed.cs",
            "src/Allegiance.Core/Wire/FireExpendable.cs",
            "src/Allegiance.Core/Wire/TreasureSets.cs",
            "src/Allegiance.Core/Wire/ShipStatus.cs",
            "src/Allegiance.Core/Wire/ProbesUpdate.cs",
            "src/Allegiance.Core/Wire/OrderChange.cs",
            "src/Allegiance.Core/Wire/LeaveShip.cs",
            "src/Allegiance.Core/Wire/JoinedMission.cs",
            "src/Allegiance.Core/Wire/LoadoutChange.cs",
            "src/Allegiance.Core/Wire/ActiveTurretUpdate.cs",
            "src/Allegiance.Core/Wire/InactiveTurretUpdate.cs",
            "src/Allegiance.Core/Wire/TeleportAck.cs",
            "src/Allegiance.Core/Wire/BoardShip.cs",
            "src/Allegiance.Core/Wire/ViewClusterRequest.cs",
            "src/Allegiance.Core/Wire/KillShip.cs",
            "src/Allegiance.Core/Wire/SetWingId.cs",
            "src/Allegiance.Core/Wire/ChatBuoy.cs",
            "src/Allegiance.Core/Wire/CreateChaff.cs",
            "src/Allegiance.Core/Wire/MissileSpoofed.cs",
            "src/Allegiance.Core/Wire/EndSpoofing.cs",
            "src/Allegiance.Core/Wire/AutoDonate.cs",
            "src/Allegiance.Core/Wire/PassengerData.cs",
            "src/Allegiance.Core/Wire/ZtsBlob.cs",
            "src/Allegiance.Core/Data/DataBuoyIGC.cs",
            "src/Allegiance.Core/Wire/SingleShipUpdate.cs",
            // RS-H14 — the ids 113–166 codecs.
            "src/Allegiance.Core/Wire/Payday.cs",
            "src/Allegiance.Core/Wire/SetMoney.cs",
            "src/Allegiance.Core/Wire/AutoDonateUpdate.cs",
            "src/Allegiance.Core/Wire/SetTeamLeader.cs",
            "src/Allegiance.Core/Wire/SetMissionOwner.cs",
            "src/Allegiance.Core/Wire/QuitMission.cs",
            "src/Allegiance.Core/Wire/QuitSide.cs",
            "src/Allegiance.Core/Wire/QuitSideReason.cs",
            "src/Allegiance.Core/Wire/JoinSide.cs",
            "src/Allegiance.Core/Wire/EnterGame.cs",
            "src/Allegiance.Core/Wire/Reload.cs",
            "src/Allegiance.Core/Wire/GameState.cs",
            "src/Allegiance.Core/Wire/GainFlag.cs",
            "src/Allegiance.Core/Wire/StartGame.cs",
            "src/Allegiance.Core/Wire/AcquireTreasure.cs",
            "src/Allegiance.Core/Wire/TreasureAck.cs",
            "src/Allegiance.Core/Wire/AddPart.cs",
            "src/Allegiance.Core/Wire/EnterLifepod.cs",
            "src/Allegiance.Core/Wire/NotSupportedFedMsgs.cs",
            // RS-H15 — the ids 167–200 codecs.
            "src/Allegiance.Core/Wire/LightShipsUpdate.cs",
            "src/Allegiance.Core/Wire/AsteroidsUpdate.cs",
            "src/Allegiance.Core/Wire/ViewClusterReply.cs",
            "src/Allegiance.Core/Wire/BoardNack.cs",
            "src/Allegiance.Core/Wire/BuildingEffectDestroyed.cs",
            "src/Allegiance.Core/Wire/RequestMoney.cs",
            "src/Allegiance.Core/Wire/ShipReset.cs",
            "src/Allegiance.Core/Wire/RipcordRequest.cs",
            "src/Allegiance.Core/Wire/RipcordActivate.cs",
            "src/Allegiance.Core/Wire/RipcordDenied.cs",
            "src/Allegiance.Core/Wire/RipcordAborted.cs",
            "src/Allegiance.Core/Wire/WarpBomb.cs",
            "src/Allegiance.Core/Wire/Promote.cs",
            "src/Allegiance.Core/Wire/CreateBuckets.cs",
            "src/Allegiance.Core/Wire/RelaunchShip.cs",
            "src/Allegiance.Core/Wire/PingData.cs",
            "src/Allegiance.Core/Wire/ReqPingData.cs",
            "src/Allegiance.Core/Wire/ChangeAlliance.cs",
            "src/Allegiance.Core/Wire/ChangeAlliances.cs",
            "src/Allegiance.Core/Wire/AsteroidMined.cs",
            "src/Allegiance.Core/Wire/HighlightCluster.cs",
            "src/Allegiance.Core/Wire/ClusterInfo.cs",
            "src/Allegiance.Core/Wire/MissileLockUpdate.cs",
            "src/Allegiance.Core/Wire/MissileUpdate.cs",
            "src/Allegiance.Core/Wire/OwnShipMiningUpdate.cs",
            "src/Allegiance.Core/Wire/ExplosionEvent.cs",
            "src/Allegiance.Core/Wire/MissileTrackWarningUpdate.cs",
            "src/Allegiance.Core/Wire/SideRoster.cs",
            "src/Allegiance.Core/Wire/ProjectileHullHit.cs",
            "src/Allegiance.Core/Wire/ClusterWarningUpdate.cs",
            "src/Allegiance.Core/Wire/QueuedCommandUpdate.cs",
            "src/Allegiance.Core/Wire/CollisionEvent.cs",
            "src/Allegiance.Core/Wire/VictimDamaged.cs",
            "src/Allegiance.Core/Wire/ShipWarningUpdate.cs",
            "src/Allegiance.Core/Wire/OwnShipCloakUpdate.cs",
            "src/Allegiance.Core/Wire/GunfireBatch.cs",
            "src/Allegiance.Core/Wire/MineStrength.cs",
            "src/Allegiance.Core/Wire/TimescaleUpdate.cs",
            "src/Allegiance.Core/Wire/ResearchBriefing.cs",
            "src/Allegiance.Core/Wire/ResearchProduction.cs",
            "src/Allegiance.Core/Wire/ShowcaseFinaleRequest.cs",
            "src/Allegiance.Core/Wire/LastBaseNotice.cs",
            "src/Allegiance.Core/Wire/MissionBriefingInfo.cs",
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
            ["compact"] = compact,
            ["ids1_35"] = ids1_35,
            ["export26"] = export26,
            ["ids36_69"] = ids36_69,
            ["ids70_112"] = ids70_112,
            ["ids113_166"] = ids113_166,
            ["ids167_200"] = ids167_200,
            ["extensions"] = extensions,
        };

        Write(Path.Combine(output, "schema-corpus.json"), document);
        File.WriteAllBytes(Path.Combine(output, "compact-scalars.csv"), CompactScalarsCsv());
        string corpus = Hash(File.ReadAllBytes(Path.Combine(output, "schema-corpus.json")));
        string scalars = Hash(File.ReadAllBytes(Path.Combine(output, "compact-scalars.csv")));
        File.WriteAllText(Path.Combine(output, "SHA256SUMS"), $"{corpus}  schema-corpus.json\n");
        File.WriteAllText(Path.Combine(output, "compact-scalars.sha256"), $"{scalars}  compact-scalars.csv\n");
        var compactRows = (Dictionary<string, object?>)((Dictionary<string, object?>)compact)["record"]!;
        var exportRows = (List<object?>)((Dictionary<string, object?>)export26)["decode"]!;
        Console.WriteLine($"schema corpus: {messageTable.Length} messages, {decodeRows.Length} decode rows, {packetRows.Length} packet rows, {exportRows.Count} EXPORT(26) rows, {((object?[])compactRows["rows"]!).Length} compact record rows, {((object?[])((Dictionary<string, object?>)compact)["messages"]!).Length} compact message rows, {((object?[])((Dictionary<string, object?>)compact)["refusals"]!).Length} compact refusal rows; SHA-256 receipt written");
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
        CompactBench(iterations, rows);
        Ids1To35.Bench(iterations, rows);
        Export26.Bench(iterations, rows);
        Ids36To69.Bench(iterations, rows);
        Ids70To112.Bench(iterations, rows, new ushort[] { 90, 78, 95, 89, 93 });
        Ids113To166.Bench(iterations, rows);
        Ids167To200.Bench(iterations, rows);
        // RS-H16: GUNFIRE_BATCH plus the four most frequent extensions of the
        // combat recording (206/208/218/220 — the owner-only per-tick
        // channels, 4488 distinct frames each in the RS-H16 combat recording;
        // see the RS-H16 report §3/§7).
        Extensions.Bench(iterations, rows, [206, 208, 218, 220]);
        Console.WriteLine(JsonSerializer.Serialize(new { iterations, rows }, Json));
        return 0;
    }

    /// <summary>
    /// RS-H09: the compact primitives through the shipped composite record. The
    /// C# builders allocate their result (a fresh `byte[]` per record and per
    /// message), exactly as the production paths do; decode allocates the
    /// object graph. Rust encodes into a caller buffer and borrows on decode.
    /// </summary>
    private static void CompactBench(int iterations, List<object?> rows)
    {
        uint timeRef = 0x00100000u;
        var posRef = new Vector3(1234.5f, -987.25f, 321.0f);
        var controls = new ControlData(0.25f, -0.5f, 0.0f, 1.0f);
        var position = new Vector3(1300.0f, -700.5f, 150.25f);
        var orientation = OrientationOf(BasisOf("yaw45-pitch30"));
        var velocity = new Vector3(10.0f, -20.0f, 3.5f);
        var turnRates = new[] { 0.5f, -0.25f, 1.0f };

        var entry = HeavyShipUpdateEntry.From(timeRef, posRef, 5, 0x0020, controls, timeRef + 10,
            position, orientation, velocity, turnRates, 0.75f, 0.5f, 0.125f, 1.0f);
        byte[] recordBytes = new byte[HeavyShipUpdateEntry.Width];
        WireWriter recordWriter = new(recordBytes);
        entry.EncodeBody(ref recordWriter);

        var heavy = new HeavyShipsUpdate
        {
            TimeReference = timeRef,
            PositionReference = posRef,
            HeavyShipEntries = new[] { entry, HeavyShipUpdateEntry.From(timeRef, posRef, -7, 0x1000, controls,
                timeRef - 30, new Vector3(-5000.0f, 20000.0f, 2000.0f), OrientationOf(BasisOf("roll45-yaw123")),
                new Vector3(-100.0f, 0.0f, 25.0f), new[] { -1.0f, 0.5f, 0.0f }, 0.0f, 1.0f, 0.5f, 0.0f) },
            ActiveTurretUpdates = new[]
            {
                ServerActiveTurretUpdate.From(9, timeRef, timeRef + 5,
                    new ControlData(0.5f, -0.25f, 0.0f, 0.0f), OrientationOf(BasisOf("yaw90"))),
            },
            BpTargetHull = 200,
            BpTargetShield = 255,
            FractionsHull = 240,
            FractionsShield = 120,
            FractionsAmmo = 240,
            FractionsFuel = 180,
            FractionsEnergy = 60,
            FractionsOre = 0,
        };
        byte[] heavyBytes = heavy.Encode();

        var single = new SingleShipUpdate
        {
            OtTarget = 0,
            OidTarget = 5,
            Ship = ServerShipUpdate.FromValues(5, 0x1020, controls, timeRef, position,
                OrientationOf(BasisOf("yaw270")), velocity, turnRates, 0.75f, 0.5f, 0.25f, 0.5f, 0.8f, 0.125f, 0.9f),
            BIsRipcording = true,
        };
        byte[] singleBytes = single.Encode();

        Measure("HEAVY record (39 B)", iterations, () =>
        {
            var fresh = HeavyShipUpdateEntry.From(timeRef, posRef, 5, 0x0020, controls, timeRef + 10,
                position, orientation, velocity, turnRates, 0.75f, 0.5f, 0.125f, 1.0f);
            byte[] bytes = new byte[HeavyShipUpdateEntry.Width];
            WireWriter writer = new(bytes);
            fresh.EncodeBody(ref writer);
            return bytes;
        }, () =>
        {
            WireReader reader = new(recordBytes);
            return HeavyShipUpdateEntry.DecodeBody(ref reader);
        }, rows);
        Measure("176 (130 B)", iterations, () => heavy.Encode(), () => HeavyShipsUpdate.Decode(heavyBytes), rows);
        Measure("78 (56 B)", iterations, () => single.Encode(), () => SingleShipUpdate.Decode(singleBytes), rows);
    }

    internal static void Measure(string name, int iterations, Func<byte[]> encode, Func<object> decode,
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

    // ══════════════════════════════════════════════════════════════════════
    // RS-H09 — compact ship primitives
    // ══════════════════════════════════════════════════════════════════════

    private static ulong FBits(float value) => (ulong)BitConverter.SingleToUInt32Bits(value);

    private static ulong[] Bits(float[] values) => values.Select(FBits).ToArray();

    private static Vector3 Vec(float[] values) => new(values[0], values[1], values[2]);

    private static float[] Components(Vector3 v) => new[] { v.X, v.Y, v.Z };

    /// The nine basis rows of an `Orientation` (right, up, backward).
    private static float[] BasisBits(Orientation o)
    {
        Vector3 r = o.GetRight(), u = o.GetUp(), b = o.GetBackward();
        return new[]
        {
            r.X, r.Y, r.Z, u.X, u.Y, u.Z, b.X, b.Y, b.Z,
        };
    }

    /// Build an orientation from nine raw basis floats without re-normalising
    /// (`Orientation.SetBasis`), so the oracle's input is exactly the basis the
    /// Rust test feeds back.
    private static Orientation OrientationOf(float[] basis)
    {
        var o = new Orientation();
        o.SetBasis(basis[0], basis[1], basis[2], basis[3], basis[4], basis[5], basis[6], basis[7], basis[8]);
        return o;
    }

    /// A named orientation composed with the native `Yaw`/`Pitch`/`Roll` ops.
    private static float[] BasisOf(string kind)
    {
        var o = new Orientation();
        switch (kind)
        {
            case "identity": break;
            case "yaw90": o.Yaw(MathF.PI / 2); break;
            case "yaw180": o.Yaw(MathF.PI); break;
            case "yaw270": o.Yaw(3 * MathF.PI / 2); break;
            case "yaw45-pitch30": o.Yaw(MathF.PI / 4); o.Pitch(MathF.PI / 6); break;
            case "roll45-yaw123": o.Yaw(123.456f * MathF.PI / 180f); o.Roll(MathF.PI / 4); break;
            case "pitch-90": o.Pitch(-MathF.PI / 2); break;
            case "zero": return new float[9];
            case "nan": return Enumerable.Repeat(float.NaN, 9).ToArray();
            default: throw new ArgumentException($"unknown orientation {kind}");
        }
        return BasisBits(o);
    }

    /// The input set of one 39-byte heavy record.
    private sealed record RecordInputs(
        uint TimeRef, float[] PosRef, short ShipId, int StateM, float[] Controls,
        uint Time, float[] Position, float[] Basis, float[] Velocity, float[] TurnRates,
        float Hull, float Shield, float Ore, float Power);

    private static RecordInputs Baseline()
    {
        return new RecordInputs(
            TimeRef: 0x00100000u,
            PosRef: new[] { 1234.5f, -987.25f, 321.0f },
            ShipId: 5,
            StateM: 0x0020,
            Controls: new[] { 0.25f, -0.5f, 0.0f, 1.0f },
            Time: 0x0010000Au,
            Position: new[] { 1300.0f, -700.5f, 150.25f },
            Basis: BasisOf("yaw45-pitch30"),
            Velocity: new[] { 10.0f, -20.0f, 3.5f },
            TurnRates: new[] { 0.5f, -0.25f, 1.0f },
            Hull: 0.75f,
            Shield: 0.5f,
            Ore: 0.125f,
            Power: 1.0f);
    }

    private static Dictionary<string, object?> InputJson(RecordInputs i) => new()
    {
        ["time_ref"] = i.TimeRef,
        ["pos_ref_bits"] = Bits(i.PosRef),
        ["ship_id"] = i.ShipId,
        ["state_m"] = i.StateM,
        ["controls_bits"] = Bits(i.Controls),
        ["time"] = i.Time,
        ["position_bits"] = Bits(i.Position),
        ["basis_bits"] = Bits(i.Basis),
        ["velocity_bits"] = Bits(i.Velocity),
        ["turn_rates_bits"] = Bits(i.TurnRates),
        ["hull_bits"] = FBits(i.Hull),
        ["shield_bits"] = FBits(i.Shield),
        ["ore_bits"] = FBits(i.Ore),
        ["power_bits"] = FBits(i.Power),
    };

    /// Encode the record with the shipped C# codec, then decode those bytes and
    /// record every accessor's raw float bits.
    private static Dictionary<string, object?> RecordRow(
        string name, string primitive, RecordInputs i, int offset, int width)
    {
        var entry = HeavyShipUpdateEntry.From(
            i.TimeRef, Vec(i.PosRef),
            i.ShipId, i.StateM, new ControlData(i.Controls[0], i.Controls[1], i.Controls[2], i.Controls[3]),
            i.Time, Vec(i.Position), OrientationOf(i.Basis), Vec(i.Velocity), i.TurnRates,
            i.Hull, i.Shield, i.Ore, i.Power);
        byte[] bytes = new byte[HeavyShipUpdateEntry.Width];
        WireWriter writer = new(bytes);
        entry.EncodeBody(ref writer);
        WireReader reader = new(bytes);
        var decoded = HeavyShipUpdateEntry.DecodeBody(ref reader);

        return new Dictionary<string, object?>
        {
            ["case"] = name,
            ["primitive"] = primitive,
            ["offset"] = offset,
            ["width"] = width,
            ["input"] = InputJson(i),
            ["hex"] = Hex(bytes),
            ["slotHex"] = Hex(bytes.AsSpan(offset, width)),
            ["decoded"] = new Dictionary<string, object?>
            {
                ["ship_id"] = decoded.ShipId,
                ["state_m"] = decoded.StateM,
                ["controls_bits"] = Bits(new[]
                    { decoded.Controls.Yaw, decoded.Controls.Pitch, decoded.Controls.Roll, decoded.Controls.Throttle }),
                ["time_offset"] = decoded.TimeOffset,
                ["time"] = decoded.Time(i.TimeRef),
                ["position_bits"] = Bits(Components(decoded.Position(Vec(i.PosRef)))),
                ["basis_bits"] = Bits(BasisBits(decoded.Orientation)),
                ["velocity_bits"] = Bits(Components(decoded.Velocity)),
                ["turn_rates_bits"] = Bits(decoded.TurnRates),
                ["fractions_bits"] = Bits(new[]
                {
                    decoded.HullFraction, decoded.ShieldFraction, decoded.AmmoFraction,
                    decoded.FuelFraction, decoded.EnergyFraction, decoded.OreFraction,
                }),
                ["power_bits"] = FBits(decoded.Power),
            },
        };
    }

    /// One snapshot of a live ship, as `ShipWireSnapshot` captures it.
    private sealed record Snapshot(
        short Id, int State, float[] Controls, uint Time, float[] Position, string Basis,
        float[] Velocity, float[] TurnRates, float Hull, float Shield, float Ore, float Power);

    private static Dictionary<string, object?> SnapshotJson(Snapshot s) => new()
    {
        ["ship_id"] = s.Id,
        ["state_m"] = s.State,
        ["controls_bits"] = Bits(s.Controls),
        ["time"] = s.Time,
        ["position_bits"] = Bits(s.Position),
        ["basis_bits"] = Bits(BasisOf(s.Basis)),
        ["velocity_bits"] = Bits(s.Velocity),
        ["turn_rates_bits"] = Bits(s.TurnRates),
        ["hull_bits"] = FBits(s.Hull),
        ["shield_bits"] = FBits(s.Shield),
        ["ore_bits"] = FBits(s.Ore),
        ["power_bits"] = FBits(s.Power),
    };

    private static Dictionary<string, object?> EntryJson(HeavyShipUpdateEntry e, uint timeRef, float[] posRef) => new()
    {
        ["ship_id"] = e.ShipId,
        ["state_m"] = e.StateM,
        ["controls_bits"] = Bits(new[] { e.Controls.Yaw, e.Controls.Pitch, e.Controls.Roll, e.Controls.Throttle }),
        ["time_offset"] = e.TimeOffset,
        ["time"] = e.Time(timeRef),
        ["position_bits"] = Bits(Components(e.Position(Vec(posRef)))),
        ["basis_bits"] = Bits(BasisBits(e.Orientation)),
        ["velocity_bits"] = Bits(Components(e.Velocity)),
        ["turn_rates_bits"] = Bits(e.TurnRates),
        ["fractions_bits"] = Bits(new[]
        {
            e.HullFraction, e.ShieldFraction, e.AmmoFraction, e.FuelFraction, e.EnergyFraction, e.OreFraction,
        }),
        ["power_bits"] = FBits(e.Power),
    };

    private static Dictionary<string, object?> TurretJson(ServerActiveTurretUpdate t, uint timeRef) => new()
    {
        ["ship_id"] = t.ShipId,
        ["time_offset"] = t.TimeOffset,
        ["time"] = t.Time(timeRef),
        ["controls_bits"] = Bits(new[] { t.Controls.Yaw, t.Controls.Pitch, t.Controls.Roll, t.Controls.Throttle }),
        ["basis_bits"] = Bits(BasisBits(t.Orientation)),
    };

    private static Dictionary<string, object?> CompactSection()
    {
        var baseline = Baseline();
        RecordInputs With(RecordInputs b, Func<RecordInputs, RecordInputs> change) => change(b);

        var rows = new List<object?>
        {
            RecordRow("baseline", "baseline", baseline, 0, HeavyShipUpdateEntry.Width),
        };

        // ── BytePercentage (hull slot @32; power @38 shares the rule) ─────
        void Percent(string name, float fraction, int offset)
        {
            rows.Add(RecordRow(name, "BytePercentage", Close(baseline, hull: fraction), offset, 1));
        }
        Percent("percent-zero", 0.0f, 32);
        Percent("percent-half-tie", 0.5f, 32);          // 0.5*240+0.5 = 120.5 → 120 (truncation, not round-half-up)
        Percent("percent-one", 1.0f, 32);
        Percent("percent-above-one", 1.001f, 32);       // C# Math.Clamp(0,1) → 1.0 → 240
        Percent("percent-negative", -0.5f, 32);
        Percent("percent-negative-zero", -0.0f, 32);    // -0.0*240+0.5 = 0.5 → 0
        Percent("percent-tiny", 1e-9f, 32);
        Percent("percent-nan", float.NaN, 32);
        Percent("percent-pos-inf", float.PositiveInfinity, 32);
        Percent("percent-neg-inf", float.NegativeInfinity, 32);
        Percent("percent-one-minus-ulp", BitConverter.Int32BitsToSingle(0x3F7FFFFF), 32); // 0.99999994*240+0.5 = 240.49998 → 240

        // ── CompactControlData axis (yaw @4; the other axes share the rule) ─
        void Control(string name, float axis)
        {
            rows.Add(RecordRow(name, "CompactControlData", Close(baseline, yaw: axis), 4, 1));
        }
        Control("control-zero", 0.0f);
        Control("control-one", 1.0f);                    // 127
        Control("control-minus-one", -1.0f);             // -127
        Control("control-half", 0.5f);                   // floor(64.0) = 64
        Control("control-overshoot", 2.0f);              // floor(254.5) = 254 → clamp 127
        Control("control-undershoot", -2.0f);            // floor(-253.5) = -254 → clamp -128
        Control("control-negative-zero", -0.0f);
        Control("control-nan", float.NaN);               // (int)NaN → int.MinValue → clamp -128
        Control("control-pos-inf", float.PositiveInfinity);
        Control("control-neg-inf", float.NegativeInfinity);
        Control("control-just-under-one", BitConverter.Int32BitsToSingle(0x3F7FFFFF));

        // ── CompactTurnRates axis (yaw @29) ────────────────────────────────
        void Turn(string name, float rate)
        {
            rows.Add(RecordRow(name, "CompactTurnRates", Close(baseline, yaw_rate: rate), 29, 1));
        }
        Turn("turn-zero", 0.0f);
        Turn("turn-half-pi", 0.5f * MathF.PI);           // floor(63.5+0.5) = 64
        Turn("turn-pi", MathF.PI);                       // floor(63.5+0.5) = 64? see oracle
        Turn("turn-two-pi", 2.0f * MathF.PI);            // floor(127+0.5) = 127
        Turn("turn-minus-two-pi", -2.0f * MathF.PI);     // floor(-127+0.5) = -126
        Turn("turn-out-of-range", 10.0f);
        Turn("turn-negative-out-of-range", -10.0f);
        Turn("turn-nan", float.NaN);
        Turn("turn-pos-inf", float.PositiveInfinity);
        Turn("turn-neg-inf", float.NegativeInfinity);

        // ── CompactVelocity (5 B @24) ──────────────────────────────────────
        void Velocity(string name, float x, float y, float z)
        {
            rows.Add(RecordRow(name, "CompactVelocity", Close(baseline, velocity: new[] { x, y, z }), 24, 5));
        }
        Velocity("velocity-at-rest", 0.0f, 0.0f, 0.0f);
        Velocity("velocity-below-one", 0.99f, 0.0f, 0.0f);          // speed < 1 → all-zero form
        Velocity("velocity-unit-x", 1.0f, 0.0f, 0.0f);
        Velocity("velocity-minus-unit-x", -1.0f, 0.0f, 0.0f);
        Velocity("velocity-all-negative", -1.0f, -1.0f, -1.0f);
        Velocity("velocity-45-degree", 10.0f, -10.0f, 0.0f);
        Velocity("velocity-max-word", 5000.0f, 0.0f, 0.0f);         // 40000 fits the 16-bit word
        Velocity("velocity-word-overflow", 9000.0f, 0.0f, 0.0f);    // 72000 → trunc16 = 6464
        Velocity("velocity-nan", float.NaN, 0.0f, 0.0f);
        Velocity("velocity-pos-inf", float.PositiveInfinity, 0.0f, 0.0f);
        Velocity("velocity-negative-zero", -0.0f, 0.0f, 0.0f);

        // ── CompactOrientation (8 B @16) ───────────────────────────────────
        void Orient(string name, string basis)
        {
            rows.Add(RecordRow(name, "CompactOrientation", Close(baseline, basis: BasisOf(basis)), 16, 8));
        }
        Orient("orientation-identity", "identity");
        Orient("orientation-yaw90", "yaw90");
        Orient("orientation-yaw180", "yaw180");                 // trace = -1 → the second branch
        Orient("orientation-yaw270", "yaw270");                 // quaternion a < 0 → whole-sign flip
        Orient("orientation-pitch-90", "pitch-90");
        Orient("orientation-roll45-yaw123", "roll45-yaw123");
        Orient("orientation-zero-basis", "zero");               // degenerate → all-zero slot
        Orient("orientation-nan-basis", "nan");
        // RS-F04: real travel basis exposing the non-trace f32 radicand order.
        uint[] travelBits = [3183864044u, 3212546338u, 3189892242u,
            3183572999u, 1043018058u, 3212524644u, 1065199313u, 3181618112u, 3185521801u];
        rows.Add(RecordRow("orientation-nontrace-f32-order", "CompactOrientation",
            Close(baseline, basis: travelBits.Select(BitConverter.UInt32BitsToSingle).ToArray()), 16, 8));

        // ── CompactPosition (6 B @10, relative to the viewer) ──────────────
        void Position(string name, float[] position)
        {
            rows.Add(RecordRow(name, "CompactPosition", Close(baseline, position: position), 10, 6));
        }
        Position("position-at-reference", new[] { 1234.5f, -987.25f, 321.0f });
        Position("position-1000-units", new[] { 2234.5f, -1987.25f, 1321.0f });
        Position("position-minus-1000-units", new[] { 234.5f, 12.75f, -679.0f });
        Position("position-quarter-unit", new[] { 1234.75f, -987.25f, 321.0f });
        Position("position-tie-half", new[] { 1234.5f + 1.7361111e-5f, -987.25f, 321.0f }); // sqrt(d)*120 = 0.5 → 1
        Position("position-near-saturation", new[] { 74560.0f, -74560.0f, 321.0f });
        Position("position-beyond-saturation", new[] { 74561.0f, -74561.0f, 1e9f });
        Position("position-negative-zero-delta", new[] { 1234.5f, -987.25f, -1e9f });
        Position("position-nan", new[] { float.NaN, -987.25f, 321.0f });
        Position("position-pos-inf", new[] { float.PositiveInfinity, -987.25f, 321.0f });
        Position("position-neg-inf", new[] { float.NegativeInfinity, -987.25f, 321.0f });

        // ── CompactTime (2 B @8, relative to the viewer) ───────────────────
        void Time(string name, uint time)
        {
            rows.Add(RecordRow(name, "CompactTime", Close(baseline, time: time), 8, 2));
        }
        Time("time-same", 0x00100000u);
        Time("time-plus-100", 0x00100064u);
        Time("time-minus-32767", 0x00100000u - 32767u);
        Time("time-minus-32768", 0x00100000u - 32768u);        // truncates to -32768
        Time("time-max-uint", 0xFFFFFFFFu);                    // (long)base - now wraps the low 16 bits
        Time("time-plus-65536", 0x00110000u);

        // ── CompactShipFractions (6 B @32) ─────────────────────────────────
        void Fractions(string name, float hull, float shield, float ore)
        {
            rows.Add(RecordRow(name, "CompactShipFractions",
                With(baseline, b => b with { Hull = hull, Shield = shield, Ore = ore }), 32, 6));
        }
        Fractions("fractions-full", 1.0f, 1.0f, 1.0f);
        Fractions("fractions-empty", 0.0f, 0.0f, 0.0f);
        Fractions("fractions-tie", 0.5f, 0.25f, 0.75f);
        Fractions("fractions-out-of-range", 3.0f, -3.0f, 2.0f);
        Fractions("fractions-nan", float.NaN, float.NaN, float.NaN);

        var msgRows = CompactMessageRows();

        return new Dictionary<string, object?>
        {
            ["record"] = new Dictionary<string, object?>
            {
                ["name"] = "HeavyShipUpdateEntry",
                ["size"] = HeavyShipUpdateEntry.Width,
                ["fields"] = new[]
                {
                    Field("ship_id", 0, 2, "I16"),
                    Field("state_m", 2, 2, "U16"),
                    Field("yaw", 4, 1, "ControlAxis"),
                    Field("pitch", 5, 1, "ControlAxis"),
                    Field("roll", 6, 1, "ControlAxis"),
                    Field("throttle", 7, 1, "ControlAxis"),
                    Field("time", 8, 2, "CompactTime"),
                    Field("position", 10, 6, "CompactPosition"),
                    Field("orientation", 16, 8, "CompactOrientation"),
                    Field("velocity", 24, 5, "CompactVelocity"),
                    Field("yaw_rate", 29, 1, "TurnRate"),
                    Field("pitch_rate", 30, 1, "TurnRate"),
                    Field("roll_rate", 31, 1, "TurnRate"),
                    Field("fractions", 32, 6, "CompactFractions"),
                    Field("power", 38, 1, "Percent"),
                },
                ["rows"] = rows.ToArray(),
            },
            ["messages"] = msgRows,
            ["refusals"] = CompactRefusalRows(),
        };

        static RecordInputs Close(RecordInputs b, float? hull = null, float? yaw = null, float? yaw_rate = null,
            float[]? velocity = null, float[]? position = null, uint? time = null, float[]? basis = null) =>
            b with
            {
                Hull = hull ?? b.Hull,
                Controls = yaw is null ? b.Controls : new[] { yaw.Value, b.Controls[1], b.Controls[2], b.Controls[3] },
                TurnRates = yaw_rate is null ? b.TurnRates : new[] { yaw_rate.Value, b.TurnRates[1], b.TurnRates[2] },
                Velocity = velocity ?? b.Velocity,
                Position = position ?? b.Position,
                Time = time ?? b.Time,
                Basis = basis ?? b.Basis,
            };
    }

    private static object?[] CompactMessageRows()
    {
        uint timeRef = 0x00100000u;
        float[] posRef = { 1234.5f, -987.25f, 321.0f };

        var viewerSnapshots = new[]
        {
            new Snapshot(5, 0x0020, new[] { 0.25f, -0.5f, 0.0f, 1.0f }, timeRef + 10,
                new[] { 1300.0f, -700.5f, 150.25f }, "yaw45-pitch30",
                new[] { 10.0f, -20.0f, 3.5f }, new[] { 0.5f, -0.25f, 1.0f },
                0.75f, 0.5f, 0.125f, 1.0f),
            new Snapshot(-7, 0x1000, new[] { -1.0f, 0.0f, 0.5f, -1.0f }, timeRef - 30,
                new[] { -5000.0f, 20000.0f, 2000.0f }, "roll45-yaw123",
                new[] { -100.0f, 0.0f, 25.0f }, new[] { -1.0f, 0.5f, 0.0f },
                0.0f, 1.0f, 0.5f, 0.0f),
        };

        HeavyShipUpdateEntry Entry(Snapshot s) => HeavyShipUpdateEntry.From(
            timeRef, Vec(posRef), s.Id, s.State, new ControlData(s.Controls[0], s.Controls[1], s.Controls[2], s.Controls[3]),
            s.Time, Vec(s.Position), OrientationOf(BasisOf(s.Basis)), Vec(s.Velocity), s.TurnRates,
            s.Hull, s.Shield, s.Ore, s.Power);

        var turret = ServerActiveTurretUpdate.From(
            9, timeRef, timeRef + 5, new ControlData(0.5f, -0.25f, 0.0f, 0.0f), OrientationOf(BasisOf("yaw90")));

        var heavy = new HeavyShipsUpdate
        {
            TimeReference = timeRef,
            PositionReference = Vec(posRef),
            HeavyShipEntries = viewerSnapshots.Select(Entry).ToArray(),
            ActiveTurretUpdates = new[] { turret },
            BpTargetHull = 200,
            BpTargetShield = 255,
            FractionsHull = 240,
            FractionsShield = 120,
            FractionsAmmo = 240,
            FractionsFuel = 180,
            FractionsEnergy = 60,
            FractionsOre = 0,
        };
        byte[] heavyBytes = heavy.Encode();
        var heavyBack = HeavyShipsUpdate.Decode(heavyBytes);

        var empty = new HeavyShipsUpdate
        {
            TimeReference = timeRef,
            PositionReference = Vec(posRef),
            HeavyShipEntries = Array.Empty<HeavyShipUpdateEntry>(),
            ActiveTurretUpdates = Array.Empty<ServerActiveTurretUpdate>(),
            BpTargetHull = 255,
            BpTargetShield = 255,
            FractionsHull = 240,
            FractionsShield = 240,
            FractionsAmmo = 240,
            FractionsFuel = 240,
            FractionsEnergy = 240,
            FractionsOre = 240,
        };
        byte[] emptyBytes = empty.Encode();

        // The ship block's *input* values, recorded verbatim so the Rust side
        // feeds the same floats back (the decoded accessors would re-quantize).
        Dictionary<string, object?> ShipInputJson(short id, int state, float fuel) => new()
        {
            ["ship_id"] = id,
            ["state_m"] = state,
            ["controls_bits"] = Bits(new[] { 0.25f, -0.5f, 0.0f, 1.0f }),
            ["time"] = timeRef + 10,
            ["position_bits"] = Bits(new[] { 1300.0f, -700.5f, 150.25f }),
            ["basis_bits"] = Bits(BasisOf("yaw270")),
            ["velocity_bits"] = Bits(new[] { 10.0f, -20.0f, 3.5f }),
            ["turn_rates_bits"] = Bits(new[] { 0.5f, -0.25f, 1.0f }),
            ["fractions_bits"] = Bits(new[] { 0.75f, 0.5f, 0.25f, fuel, 0.8f, 0.125f }),
            ["power_bits"] = FBits(0.9f),
        };

        ServerShipUpdate Ship(short id, int state, float fuel) => ServerShipUpdate.FromValues(
            id, state, new ControlData(0.25f, -0.5f, 0.0f, 1.0f), timeRef + 10,
            new Vector3(1300.0f, -700.5f, 150.25f), OrientationOf(BasisOf("yaw270")),
            new Vector3(10.0f, -20.0f, 3.5f), new[] { 0.5f, -0.25f, 1.0f },
            0.75f, 0.5f, 0.25f, fuel, 0.8f, 0.125f, 0.9f);

        var ripcord = new SingleShipUpdate
        {
            OtTarget = 0,
            OidTarget = 5,
            Ship = Ship(5, 0x1000 | 0x0020, fuel: 0.5f),
            BIsRipcording = true,
        };
        byte[] ripcordBytes = ripcord.Encode();
        var ripcordBack = SingleShipUpdate.Decode(ripcordBytes);

        var plain = new SingleShipUpdate
        {
            OtTarget = 1,
            OidTarget = -3,
            Ship = Ship(-3, 0x0400, fuel: 1.0f),
            BIsRipcording = false,
        };
        byte[] plainBytes = plain.Encode();
        var plainBack = SingleShipUpdate.Decode(plainBytes);

        Dictionary<string, object?> ShipJson(ServerShipUpdate s) => new()
        {
            ["ship_id"] = s.ShipId,
            ["state_m"] = s.StateM,
            ["controls_bits"] = Bits(new[] { s.Controls.Yaw, s.Controls.Pitch, s.Controls.Roll, s.Controls.Throttle }),
            ["time"] = s.Time,
            ["position_bits"] = Bits(Components(s.Position)),
            ["basis_bits"] = Bits(BasisBits(s.Orientation)),
            ["velocity_bits"] = Bits(Components(s.Velocity)),
            ["turn_rates_bits"] = Bits(s.TurnRates),
            ["fractions_bits"] = Bits(new[]
            {
                s.HullFraction, s.ShieldFraction, s.AmmoFraction, s.FuelFraction, s.EnergyFraction, s.OreFraction,
            }),
            ["power_bits"] = FBits(s.Power),
        };

        return new object?[]
        {
            new Dictionary<string, object?>
            {
                ["case"] = "heavy-non-origin-viewer",
                ["name"] = "HEAVY_SHIPS_UPDATE",
                ["fmid"] = HeavyShipsUpdate.Fmid,
                ["fixedSize"] = HeavyShipsUpdate.FixedSize,
                ["fields"] = HeavyFields(),
                ["input"] = new Dictionary<string, object?>
                {
                    ["time_reference"] = timeRef,
                    ["position_reference_bits"] = Bits(posRef),
                    ["bp_target_hull"] = 200,
                    ["bp_target_shield"] = 255,
                    ["fractions_hex"] = "f078f0b43c00",
                    ["entries"] = viewerSnapshots.Select(SnapshotJson).ToArray(),
                    ["turrets"] = new object?[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["ship_id"] = (short)9,
                            ["time"] = timeRef + 5,
                            ["controls_bits"] = Bits(new[] { 0.5f, -0.25f, 0.0f, 0.0f }),
                            ["basis_bits"] = Bits(BasisOf("yaw90")),
                        },
                    },
                },
                ["hex"] = Hex(heavyBytes),
                ["sha256"] = Hash(heavyBytes),
                ["decoded"] = new Dictionary<string, object?>
                {
                    ["time_reference"] = heavyBack.TimeReference,
                    ["position_reference_bits"] = Bits(Components(heavyBack.PositionReference)),
                    ["bp_target_hull"] = heavyBack.BpTargetHull,
                    ["bp_target_shield"] = heavyBack.BpTargetShield,
                    ["fractions_raw"] = new[]
                    {
                        (int)heavyBack.FractionsHull, (int)heavyBack.FractionsShield,
                        (int)heavyBack.FractionsAmmo, (int)heavyBack.FractionsFuel,
                        (int)heavyBack.FractionsEnergy, (int)heavyBack.FractionsOre,
                    },
                    ["entries"] = heavyBack.HeavyShipEntries.Select(e => EntryJson(e, timeRef, posRef)).ToArray(),
                    ["turrets"] = heavyBack.ActiveTurretUpdates.Select(t => TurretJson(t, timeRef)).ToArray(),
                    ["reencodedHex"] = Hex(heavyBack.Encode()),
                },
            },
            new Dictionary<string, object?>
            {
                ["case"] = "heavy-empty",
                ["name"] = "HEAVY_SHIPS_UPDATE",
                ["fmid"] = HeavyShipsUpdate.Fmid,
                ["fixedSize"] = HeavyShipsUpdate.FixedSize,
                ["fields"] = HeavyFields(),
                ["input"] = new Dictionary<string, object?>
                {
                    ["time_reference"] = timeRef,
                    ["position_reference_bits"] = Bits(posRef),
                    ["bp_target_hull"] = 255,
                    ["bp_target_shield"] = 255,
                    ["fractions_hex"] = "f0f0f0f0f0f0",
                    ["entries"] = Array.Empty<object?>(),
                    ["turrets"] = Array.Empty<object?>(),
                },
                ["hex"] = Hex(emptyBytes),
                ["sha256"] = Hash(emptyBytes),
                ["decoded"] = new Dictionary<string, object?>
                {
                    ["time_reference"] = timeRef,
                    ["position_reference_bits"] = Bits(posRef),
                    ["bp_target_hull"] = 255,
                    ["bp_target_shield"] = 255,
                    ["fractions_raw"] = new[] { 240, 240, 240, 240, 240, 240 },
                    ["entries"] = Array.Empty<object?>(),
                    ["turrets"] = Array.Empty<object?>(),
                    ["reencodedHex"] = Hex(HeavyShipsUpdate.Decode(emptyBytes).Encode()),
                },
            },
            new Dictionary<string, object?>
            {
                ["case"] = "single-ship-ripcord",
                ["name"] = "SINGLE_SHIP_UPDATE",
                ["fmid"] = SingleShipUpdate.Fmid,
                ["fixedSize"] = SingleShipUpdate.FixedSize,
                ["fields"] = SingleFields(),
                ["input"] = new Dictionary<string, object?>
                {
                    ["ot_target"] = ripcord.OtTarget,
                    ["oid_target"] = ripcord.OidTarget,
                    ["is_ripcording"] = ripcord.BIsRipcording,
                    ["ship"] = ShipInputJson((short)5, 0x1000 | 0x0020, 0.5f),
                },
                ["hex"] = Hex(ripcordBytes),
                ["sha256"] = Hash(ripcordBytes),
                ["decoded"] = new Dictionary<string, object?>
                {
                    ["ot_target"] = ripcordBack.OtTarget,
                    ["oid_target"] = ripcordBack.OidTarget,
                    ["is_ripcording"] = ripcordBack.BIsRipcording,
                    ["ship"] = ShipJson(ripcordBack.Ship),
                    ["reencodedHex"] = Hex(ripcordBack.Encode()),
                },
            },
            new Dictionary<string, object?>
            {
                ["case"] = "single-ship-plain",
                ["name"] = "SINGLE_SHIP_UPDATE",
                ["fmid"] = SingleShipUpdate.Fmid,
                ["fixedSize"] = SingleShipUpdate.FixedSize,
                ["fields"] = SingleFields(),
                ["input"] = new Dictionary<string, object?>
                {
                    ["ot_target"] = plain.OtTarget,
                    ["oid_target"] = plain.OidTarget,
                    ["is_ripcording"] = plain.BIsRipcording,
                    ["ship"] = ShipInputJson((short)-3, 0x0400, 1.0f),
                },
                ["hex"] = Hex(plainBytes),
                ["sha256"] = Hash(plainBytes),
                ["decoded"] = new Dictionary<string, object?>
                {
                    ["ot_target"] = plainBack.OtTarget,
                    ["oid_target"] = plainBack.OidTarget,
                    ["is_ripcording"] = plainBack.BIsRipcording,
                    ["ship"] = ShipJson(plainBack.Ship),
                    ["reencodedHex"] = Hex(plainBack.Encode()),
                },
            },
        };

        static object?[] HeavyFields() => new object?[]
        {
            Field("cbmsg", 0, 2, "CbMsg"),
            Field("fmid", 2, 2, "Fmid"),
            Field("active_turret_updates", 4, 4, "VarSlot"),
            Field("heavy_ship_updates", 8, 4, "VarSlot"),
            Field("time_reference", 12, 4, "U32"),
            Field("position_reference", 16, 12, "F32Array"),
            Field("bp_target_hull", 28, 1, "U8"),
            Field("bp_target_shield", 29, 1, "U8"),
            Field("fractions", 30, 6, "CompactFractions"),
        };

        static object?[] SingleFields() => new object?[]
        {
            Field("cbmsg", 0, 2, "CbMsg"),
            Field("fmid", 2, 2, "Fmid"),
            Field("ot_target", 4, 2, "I16"),
            Field("oid_target", 6, 2, "I16"),
            Field("ship_id", 8, 2, "I16"),
            Field("state_m", 10, 2, "U16"),
            Field("yaw", 12, 1, "ControlAxis"),
            Field("pitch", 13, 1, "ControlAxis"),
            Field("roll", 14, 1, "ControlAxis"),
            Field("throttle", 15, 1, "ControlAxis"),
            Field("time", 16, 4, "U32"),
            Field("position", 20, 12, "F32Array"),
            Field("orientation", 32, 8, "CompactOrientation"),
            Field("velocity", 40, 5, "CompactVelocity"),
            Field("yaw_rate", 45, 1, "TurnRate"),
            Field("pitch_rate", 46, 1, "TurnRate"),
            Field("roll_rate", 47, 1, "TurnRate"),
            Field("fractions", 48, 6, "CompactFractions"),
            Field("power", 54, 1, "Percent"),
            Field("is_ripcording", 55, 1, "Bool"),
        };
    }

    /// Malformed composite messages: the shipped `Decode` refusals, class and message.
    private static object?[] CompactRefusalRows()
    {
        uint timeRef = 0x00100000u;
        var posRef = new Vector3(1234.5f, -987.25f, 321.0f);
        var heavy = new HeavyShipsUpdate
        {
            TimeReference = timeRef,
            PositionReference = posRef,
            HeavyShipEntries = new[]
            {
                HeavyShipUpdateEntry.From(timeRef, posRef, 5, 0x0020,
                    new ControlData(0.25f, -0.5f, 0.0f, 1.0f), timeRef + 10,
                    new Vector3(1300.0f, -700.5f, 150.25f), OrientationOf(BasisOf("yaw45-pitch30")),
                    new Vector3(10.0f, -20.0f, 3.5f), new[] { 0.5f, -0.25f, 1.0f },
                    0.75f, 0.5f, 0.125f, 1.0f),
            },
            ActiveTurretUpdates = new[]
            {
                ServerActiveTurretUpdate.From(9, timeRef, timeRef + 5,
                    new ControlData(0.5f, -0.25f, 0.0f, 0.0f), OrientationOf(BasisOf("yaw90"))),
            },
            BpTargetHull = 200,
            BpTargetShield = 255,
            FractionsHull = 240,
            FractionsShield = 120,
            FractionsAmmo = 240,
            FractionsFuel = 180,
            FractionsEnergy = 60,
            FractionsOre = 0,
        };
        byte[] heavyBytes = heavy.Encode();

        // A buffer shorter than the fixed region reaches the C# length check.
        byte[] heavyShort = new byte[35];
        BinaryPrimitives.WriteUInt16LittleEndian(heavyShort.AsSpan(0), 35);
        BinaryPrimitives.WriteUInt16LittleEndian(heavyShort.AsSpan(2), 176);

        byte[] heavyWrongId = (byte[])heavyBytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(heavyWrongId.AsSpan(2), 35);
        byte[] heavyWrongCount = (byte[])heavyBytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(heavyWrongCount.AsSpan(0), 92);

        byte[] turretOutOfRange = new byte[36];
        BinaryPrimitives.WriteUInt16LittleEndian(turretOutOfRange.AsSpan(0), 36);
        BinaryPrimitives.WriteUInt16LittleEndian(turretOutOfRange.AsSpan(2), 176);
        BinaryPrimitives.WriteUInt16LittleEndian(turretOutOfRange.AsSpan(4), 36);
        BinaryPrimitives.WriteUInt16LittleEndian(turretOutOfRange.AsSpan(6), 16);

        byte[] turretNotMultiple = new byte[51];
        BinaryPrimitives.WriteUInt16LittleEndian(turretNotMultiple.AsSpan(0), 51);
        BinaryPrimitives.WriteUInt16LittleEndian(turretNotMultiple.AsSpan(2), 176);
        BinaryPrimitives.WriteUInt16LittleEndian(turretNotMultiple.AsSpan(4), 36);
        BinaryPrimitives.WriteUInt16LittleEndian(turretNotMultiple.AsSpan(6), 15);

        byte[] heavyNotMultiple = new byte[92];
        BinaryPrimitives.WriteUInt16LittleEndian(heavyNotMultiple.AsSpan(0), 92);
        BinaryPrimitives.WriteUInt16LittleEndian(heavyNotMultiple.AsSpan(2), 176);
        BinaryPrimitives.WriteUInt16LittleEndian(heavyNotMultiple.AsSpan(8), 36);
        BinaryPrimitives.WriteUInt16LittleEndian(heavyNotMultiple.AsSpan(10), 20);

        byte[] singleBytes = new SingleShipUpdate
        {
            OtTarget = 0,
            OidTarget = 5,
            Ship = ServerShipUpdate.FromValues(5, 0x1020, new ControlData(0.25f, -0.5f, 0.0f, 1.0f), timeRef,
                new Vector3(1300.0f, -700.5f, 150.25f), OrientationOf(BasisOf("yaw270")),
                new Vector3(10.0f, -20.0f, 3.5f), new[] { 0.5f, -0.25f, 1.0f },
                0.75f, 0.5f, 0.25f, 1.0f, 0.8f, 0.125f, 0.9f),
            BIsRipcording = false,
        }.Encode();
        byte[] singleShort = singleBytes[..^1];
        byte[] singleWrongId = (byte[])singleBytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(singleWrongId.AsSpan(2), 176);
        byte[] singleWrongCount = (byte[])singleBytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(singleWrongCount.AsSpan(0), 55);

        return new object?[]
        {
            Refusal("heavy-truncated", "HEAVY_SHIPS_UPDATE", heavyShort),
            Refusal("heavy-wrong-fmid", "HEAVY_SHIPS_UPDATE", heavyWrongId),
            Refusal("heavy-wrong-cbmsg", "HEAVY_SHIPS_UPDATE", heavyWrongCount),
            Refusal("heavy-turret-blob-out-of-range", "HEAVY_SHIPS_UPDATE", turretOutOfRange),
            Refusal("heavy-turret-blob-not-a-multiple", "HEAVY_SHIPS_UPDATE", turretNotMultiple),
            Refusal("heavy-ship-blob-not-a-multiple", "HEAVY_SHIPS_UPDATE", heavyNotMultiple),
            Refusal("single-truncated", "SINGLE_SHIP_UPDATE", singleShort),
            Refusal("single-wrong-fmid", "SINGLE_SHIP_UPDATE", singleWrongId),
            Refusal("single-wrong-cbmsg", "SINGLE_SHIP_UPDATE", singleWrongCount),
        };
    }

    private static Dictionary<string, object?> Refusal(string name, string message, byte[] bytes)
    {
        var row = new Dictionary<string, object?>
        {
            ["case"] = name,
            ["message"] = message,
            ["hex"] = Hex(bytes),
        };
        try
        {
            if (message == "HEAVY_SHIPS_UPDATE") _ = HeavyShipsUpdate.Decode(bytes);
            else _ = SingleShipUpdate.Decode(bytes);
            row["outcome"] = "ok";
        }
        catch (Exception e)
        {
            row["outcome"] = e.GetType().FullName;
            row["exceptionMessage"] = e.Message;
        }
        return row;
    }

    /// The scalar bit/byte table: one row per compact primitive.
    private static byte[] CompactScalarsCsv()
    {
        string[][] rows =
        {
            new[]
            {
                "BytePercentage", "1", "8", "fraction 0..1 (store clamps the scaled value to 0..240)",
                "trunc((double)f*240+0.5): 0.5 -> 120, i.e. truncation of an exact half (not round-half-up)",
                "240 = 1.0 on the wire; 255 = no-target only for bpTargetHull/bpTargetShield",
                "src/Allegiance.Core/Wire/Compact/Quant.cs:20-29", "_Utility/Utility.h:1307-1358",
            },
            new[]
            {
                "CompactControlData", "1", "8", "axis -1..1; quantized int clamped to -128..127",
                "floor(v*127+0.5), then Clamp(-128,127); NaN -> (int)NaN = int.MinValue -> -128",
                "-128 (0x80) = full negative deflection",
                "src/Allegiance.Core/Wire/Compact/Quant.cs:34-41", "Igc/igc.h:2333-2346",
            },
            new[]
            {
                "CompactTurnRates", "1", "8", "rate -2pi..2pi rad/s; quantized int clamped to -128..127",
                "floor(v*127/(2*pi)+0.5), then Clamp(-128,127)",
                "-128 (0x80) = full negative rate",
                "src/Allegiance.Core/Wire/Compact/Quant.cs:46-53", "Igc/igc.h:2314-2331",
            },
            new[]
            {
                "CompactVelocity", "5", "40",
                "speed 0..8191.875 world units/s in 1/8 units (13 bits) + 3 sign bits + 3 div-240 component cosines",
                "speed*8 truncated to 16 bits; components trunc((|v|/speed)*240+0.5)",
                "speed word 0 = at rest (speed < 1.0 collapses the whole slot)",
                "src/Allegiance.Core/Wire/Compact/Quant.cs:59-96", "Igc/igc.h:2275-2312",
            },
            new[]
            {
                "CompactOrientation", "8", "64",
                "unit quaternion a in [0,1] (16 bits) + x/y/z in [-1,1] (16 bits each)",
                "qa = trunc(a*65535+0.5); qx/y/z = trunc(q*32767); sign of the whole quaternion flipped to a >= 0",
                "all-zero slot = identity orientation",
                "src/Allegiance.Core/Wire/Compact/Quant.cs:98-205", "Igc/igc.h:2137-2175",
            },
            new[]
            {
                "CompactTime", "2", "16", "signed -32768..32767 clock units around the message timeReference (~+-5.5 min at 100 Hz)",
                "(short)(timeBase - timeNow), truncated to the low 16 bits",
                "none; 0 = update time equals the reference",
                "src/Allegiance.Core/Wire/Compact/Quant.cs:108-122", "Igc/igc.h:2178-2196",
            },
            new[]
            {
                "CompactPosition", "6", "48",
                "three signed-sqrt deltas, +-0x7fff = +-74560.9 units from the positionReference (~0.5 unit accuracy to 1000)",
                "Delta = +-sqrt(|d|)*120 -/+ 0.5, truncated; saturates at +-0x7fff",
                "delta 0 = at the reference (Displacement(0) = -0.0)",
                "src/Allegiance.Core/Wire/Compact/Quant.cs:124-166", "Igc/igc.h:2198-2255",
            },
            new[]
            {
                "CompactShipFractions", "6", "48",
                "six BytePercentage slots: hull, shield, ammo, fuel, energy, ore",
                "div-240 per slot (same rule as BytePercentage)",
                "240 = full in every slot",
                "src/Allegiance.Core/Wire/HeavyShipsUpdate.cs:105-119", "Igc/igc.h:2352-2410",
            },
            new[]
            {
                "CompactState", "2", "16", "stateM button mask; only the low word crosses the wire (buttonsMask = 0x3FFC)",
                "unsigned 16-bit mask, no quantization",
                "droneRip = 0x1000 is the ripcord state bit",
                "src/Allegiance.Core/Wire/ServerShipUpdate.cs:68-69", "Igc/igc.h:803-835,2266,2431",
            },
            new[]
            {
                "RipcordBool", "1", "8", "bool bIsRipcording",
                "0 or 1 byte",
                "none",
                "src/Allegiance.Core/Wire/SingleShipUpdate.cs:24,37",
                "src/Inc/Messages.h:583-588",
            },
        };
        var builder = new StringBuilder();
        builder.Append("primitive,wire_bytes,bits,input_range,rounding_rule,sentinel,csharp_cite,native_cite\n");
        foreach (string[] row in rows)
            builder.Append(string.Join(',', row.Select(Quote))).Append('\n');
        return Encoding.UTF8.GetBytes(builder.ToString());

        static string Quote(string value) =>
            value.Contains(',') || value.Contains('"') || value.Contains('\n')
                ? "\"" + value.Replace("\"", "\"\"") + "\""
                : value;
    }
}
