using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace RsOracle.Schema;

/// <summary>
/// RS-H15 — the independent per-ID oracle sheet for wire ids 167–200. Every
/// literal byte, decode value and refusal comes from the shipped C# codecs
/// (<c>Encode</c>/<c>Decode</c>), never from the Rust side. Rows:
/// <c>typical</c> (a real value), <c>empty</c>/<c>absent</c> (all optional /
/// variable parts omitted), <c>max</c> (maximum array under the ushort
/// <c>cbmsg</c>), <c>truncated</c>, <c>bad-var</c> (a shifted or over-long var
/// offset/length), <c>bad-stride</c> (a var length that is not a whole record
/// count), <c>wrong-fmid</c> and <c>wrong-cbmsg</c>. HEAVY_SHIPS_UPDATE (176)
/// rows prove the RS-H09 composite against the same shipped codec with an
/// <b>arbitrary (non-origin) viewer</b> reference. The ripcord family carries
/// the legacy <c>NA</c> cancel/request forms. ASTEROID_DRAINED (180) and
/// BANDWIDTH (193) have no C# codec — dead in native — and are shape-only
/// rows, exactly like RS-H14's MUTE/SET_TEAM_INVESTOR/THREAT.
/// </summary>
internal static class Ids167To200
{
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>One building block of the sheet: a typed C#-encoded message.</summary>
    private sealed record Sample(ushort Id, string Name, byte[] Bytes, bool HasVar,
        string? Absent = null, string? Max = null);

    private static Dictionary<string, object?> Values(ushort id, byte[] bytes) => id switch
    {
        175 => LightValues(bytes),
        176 => HeavyValues(bytes),
        177 => new()
        {
            ["position_bits"] = VecBits(ViewClusterReply.Decode(bytes).Position),
            ["cluster_id"] = ViewClusterReply.Decode(bytes).ClusterId,
            ["b_use_position"] = ViewClusterReply.Decode(bytes).BUsePosition,
        },
        178 => new() { ["sid_requested_parent"] = BoardNack.Decode(bytes).SidRequestedParent },
        179 => AsteroidValues(AsteroidsUpdate.Decode(bytes)),
        181 => new() { ["asteroid_id"] = BuildingEffectDestroyed.Decode(bytes).AsteroidId },
        182 => new()
        {
            ["amount"] = RequestMoney.Decode(bytes).Amount,
            ["ship_id_request"] = RequestMoney.Decode(bytes).ShipIdRequest,
            ["hid_for"] = RequestMoney.Decode(bytes).HidFor,
        },
        183 => ShipValues(bytes),
        184 => new() { ["sid_ripcord"] = RipcordRequest.Decode(bytes).SidRipcord },
        185 => new()
        {
            ["ship_id_ripcord"] = RipcordActivate.Decode(bytes).ShipidRipcord,
            ["ot_ripcord"] = RipcordActivate.Decode(bytes).OtRipcord,
            ["oid_ripcord"] = RipcordActivate.Decode(bytes).OidRipcord,
            ["sid_ripcord"] = RipcordActivate.Decode(bytes).SidRipcord,
        },
        186 => new(),
        187 => new() { ["ship_id_ripcord"] = RipcordAborted.Decode(bytes).ShipidRipcord },
        188 => new()
        {
            ["time_explosion"] = WarpBomb.Decode(bytes).TimeExplosion,
            ["warp_id_bombed"] = WarpBomb.Decode(bytes).WarpIdBombed,
            ["expendable_id_missile"] = WarpBomb.Decode(bytes).ExpendableIdMissile,
        },
        189 => new() { ["ship_id_promoted"] = Promote.Decode(bytes).ShipidPromoted },
        190 => new() { ["mount_id_promoted"] = PromoteRequest.Decode(bytes).MountidPromoted },
        191 => new()
        {
            ["ttbm_developments_hex"] = Hex(CreateBuckets.Decode(bytes).TtbmDevelopments),
            ["ttbm_initial_hex"] = Hex(CreateBuckets.Decode(bytes).TtbmInitial),
        },
        192 => RelaunchValues(RelaunchShip.Decode(bytes)),
        194 => new()
        {
            ["ship_id"] = PingData.Decode(bytes).ShipId,
            ["ping"] = PingData.Decode(bytes).Ping,
            ["loss"] = PingData.Decode(bytes).Loss,
        },
        195 => new(),
        196 => new()
        {
            ["side_id"] = ChangeAlliance.Decode(bytes).SideId,
            ["side_ally"] = ChangeAlliance.Decode(bytes).SideAlly,
        },
        197 => new()
        {
            ["allies"] = ChangeAlliances.Decode(bytes).Allies.Select(a => (int)a).ToArray(),
        },
        198 => new()
        {
            ["cluster_id"] = AsteroidMined.Decode(bytes).ClusterId,
            ["asteroid_id"] = AsteroidMined.Decode(bytes).AsteroidId,
            ["bp_ore_fraction"] = AsteroidMined.Decode(bytes).BpOreFraction,
        },
        199 => new()
        {
            ["cluster_id"] = HighlightCluster.Decode(bytes).ClusterId,
            ["highlight"] = HighlightCluster.Decode(bytes).Highlight,
        },
        200 => ClusterValues(ClusterInfo.Decode(bytes)),
        _ => throw new ArgumentException($"no ids167_200 decoder for {id}"),
    };

    private static byte[] Reencode(ushort id, byte[] bytes) => id switch
    {
        175 => LightShipsUpdate.Decode(bytes).Encode(),
        176 => HeavyShipsUpdate.Decode(bytes).Encode(),
        177 => ViewClusterReply.Decode(bytes).Encode(),
        178 => BoardNack.Decode(bytes).Encode(),
        179 => AsteroidsUpdate.Decode(bytes).Encode(),
        181 => BuildingEffectDestroyed.Decode(bytes).Encode(),
        182 => RequestMoney.Decode(bytes).Encode(),
        183 => ShipReset.Decode(bytes).Encode(),
        184 => RipcordRequest.Decode(bytes).Encode(),
        185 => RipcordActivate.Decode(bytes).Encode(),
        186 => RipcordDenied.Decode(bytes).Encode(),
        187 => RipcordAborted.Decode(bytes).Encode(),
        188 => WarpBomb.Decode(bytes).Encode(),
        189 => Promote.Decode(bytes).Encode(),
        190 => PromoteRequest.Decode(bytes).Encode(),
        191 => CreateBuckets.Decode(bytes).Encode(),
        192 => RelaunchShip.Decode(bytes).Encode(),
        194 => PingData.Decode(bytes).Encode(),
        195 => ReqPingData.Decode(bytes).Encode(),
        196 => ChangeAlliance.Decode(bytes).Encode(),
        197 => ChangeAlliances.Decode(bytes).Encode(),
        198 => AsteroidMined.Decode(bytes).Encode(),
        199 => HighlightCluster.Decode(bytes).Encode(),
        200 => ClusterInfo.Decode(bytes).Encode(),
        _ => throw new ArgumentException($"no ids167_200 re-encoder for {id}"),
    };

    // ── decode-value builders (what the shipped C# decoder hands back) ─────

    private static long[] VecBits(Vector3 v) =>
        [BitConverter.SingleToUInt32Bits(v.X), BitConverter.SingleToUInt32Bits(v.Y),
            BitConverter.SingleToUInt32Bits(v.Z)];

    /// <summary>183: the embedded 47-byte record is compared as the literal
    /// bytes the message carries (the C# object keeps the canonical bytes
    /// private; the shipped decoder hands them back verbatim). The decode runs
    /// first so a bad row refuses with the codec's exception, not an index one.</summary>
    private static Dictionary<string, object?> ShipValues(byte[] bytes)
    {
        var message = ShipReset.Decode(bytes);
        return new()
        {
            ["ship_hex"] = Hex(bytes[4..51]),
            ["cookie"] = message.Cookie,
        };
    }

    /// <summary>175: the typed inactive-turret ShipIDs plus the light records
    /// as per-record raw-byte rows (the C# entry's byte-typed control axes are
    /// the wire bytes themselves).</summary>
    private static Dictionary<string, object?> LightValues(byte[] bytes)
    {
        var message = LightShipsUpdate.Decode(bytes);
        int inIb = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4));
        int inCb = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6));
        int liIb = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
        int liCb = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10));
        var entries = new List<object?>();
        for (int i = 0; i < liCb / LightShipUpdateEntry.Size; i++)
        {
            var e = LightShipUpdateEntry.Read(bytes.AsSpan(liIb + i * LightShipUpdateEntry.Size));
            entries.Add(new Dictionary<string, object?>
            {
                ["ship_id"] = e.ShipId,
                ["state_m"] = e.StateM,
                ["ctrl_yaw"] = e.CtrlYaw,
                ["ctrl_pitch"] = e.CtrlPitch,
                ["ctrl_roll"] = e.CtrlRoll,
                ["ctrl_throttle"] = e.CtrlThrottle,
            });
        }
        return new()
        {
            ["inactive_turret_ship_ids"] = message.InactiveTurretShipIds.Select(s => (int)s).ToArray(),
            ["inactive_blob_hex"] = Hex(bytes.AsSpan(inIb, inCb)),
            ["light_blob_hex"] = Hex(bytes.AsSpan(liIb, liCb)),
            ["light_ship_entries"] = entries,
        };
    }

    /// <summary>176: the viewer scalars, the record counts and the two blobs
    /// as literal hex (the arbitrary non-origin viewer reference is part of the
    /// compared values).</summary>
    private static Dictionary<string, object?> HeavyValues(byte[] bytes)
    {
        var message = HeavyShipsUpdate.Decode(bytes);
        int acIb = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4));
        int acCb = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6));
        int hIb = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
        int hCb = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10));
        return new()
        {
            ["time_reference"] = message.TimeReference,
            ["position_reference_bits"] = VecBits(message.PositionReference),
            ["bp_target_hull"] = message.BpTargetHull,
            ["bp_target_shield"] = message.BpTargetShield,
            ["fractions"] = new int[]
            {
                message.FractionsHull, message.FractionsShield, message.FractionsAmmo,
                message.FractionsFuel, message.FractionsEnergy, message.FractionsOre,
            },
            ["turret_count"] = message.ActiveTurretUpdates.Length,
            ["heavy_count"] = message.HeavyShipEntries.Length,
            ["turret_blob_hex"] = Hex(bytes.AsSpan(acIb, acCb)),
            ["heavy_blob_hex"] = Hex(bytes.AsSpan(hIb, hCb)),
        };
    }

    private static Dictionary<string, object?> AsteroidValues(AsteroidsUpdate u) => new()
    {
        ["entries"] = u.Entries.Select(e => (object?)new Dictionary<string, object?>
        {
            ["asteroid_id"] = e.AsteroidId,
            ["orientation_qa"] = e.Co.Qa,
            ["orientation_qx"] = e.Co.Qx,
            ["orientation_qy"] = e.Co.Qy,
            ["orientation_qz"] = e.Co.Qz,
            ["ore"] = e.Ore,
            ["bp_fraction"] = e.BpFraction,
        }).ToArray(),
    };

    private static Dictionary<string, object?> RelaunchValues(RelaunchShip r)
    {
        Span<byte> oct = new byte[CompactOrientationCodec.Width];
        CompactOrientationCodec.Encode(r.Orientation, oct);
        return new()
        {
            ["hull_id"] = r.HullId,
            ["ship_id"] = r.ShipId,
            ["carrier_id"] = r.CarrierId,
            ["position_bits"] = VecBits(r.Position),
            ["velocity_bits"] = VecBits(r.Velocity),
            ["orientation_hex"] = Hex(oct),
            ["cookie"] = r.Cookie,
            ["parts"] = r.Parts.Select(p => (object?)new Dictionary<string, object?>
            {
                ["part_id"] = p.PartId,
                ["amount"] = p.Amount,
                ["mount_id"] = p.MountId,
                ["fraction_mounted"] = p.FractionMounted,
            }).ToArray(),
        };
    }

    private static Dictionary<string, object?> ClusterValues(ClusterInfo c) => new()
    {
        ["clusters"] = c.Clusters.Select(e => (object?)new Dictionary<string, object?>
        {
            ["id"] = e.Id,
            ["home_sector"] = e.HomeSector,
        }).ToArray(),
        ["warps"] = c.Warps.Select(e => (object?)new Dictionary<string, object?>
        {
            ["source_cluster_id"] = e.SourceClusterId,
            ["dest_cluster_id"] = e.DestClusterId,
        }).ToArray(),
    };

    // ── typed samples ──────────────────────────────────────────────────────

    private static LightShipsUpdate TypicalLight() => new()
    {
        // Mixed arrays: the inactive-turret relay list carries a negative
        // (ghost) id between two live ones; the light list two entries.
        InactiveTurretShipIds = [101, -1, 103],
        LightShipEntries =
        [
            LightShipUpdateEntry.Read(new byte[] { 0x2A, 0x00, 0x34, 0x12, 0x7F, 0x81, 0x00, 0x40 }),
            LightShipUpdateEntry.Read(new byte[] { 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }),
        ],
    };

    private static HeavyShipsUpdate TypicalHeavy()
    {
        // An ARBITRARY (non-origin) viewer: the reference position is the
        // recipient's own source-ship position (never the mission origin), so
        // every record's CompactPosition delta is measured from it.
        var posRef = new Vector3(1234.5f, -678.25f, 90.125f);
        uint timeRef = 0x0010_0000;
        var controls = new ControlData(0.5f, -0.25f, 0.125f, 0.75f);
        return new HeavyShipsUpdate
        {
            TimeReference = timeRef,
            PositionReference = posRef,
            BpTargetHull = 120,
            BpTargetShield = 255,
            FractionsHull = 200,
            FractionsShield = 240,
            FractionsAmmo = 240,
            FractionsFuel = 240,
            FractionsEnergy = 240,
            FractionsOre = 30,
            ActiveTurretUpdates =
            [
                ServerActiveTurretUpdate.From(42, timeRef, timeRef, controls, Orientation.Identity),
            ],
            HeavyShipEntries =
            [
                HeavyShipUpdateEntry.From(timeRef, posRef, 42, 0x1234, controls, timeRef,
                    new Vector3(1234.5f, -678.25f, 90.125f), Orientation.Identity,
                    new Vector3(10f, -20f, 30f), [0.1f, -0.2f, 0.3f],
                    hullFrac: 0.8f, shieldFrac: 1.0f, oreFrac: 0.25f, power: 1.0f),
                HeavyShipUpdateEntry.From(timeRef, posRef, -1, 0, new ControlData(0, 0, 0, 0),
                    timeRef, posRef, Orientation.Identity, Vector3.Zero, [0f, 0f, 0f],
                    hullFrac: 0f, shieldFrac: 0f, oreFrac: 0f, power: 0f),
            ],
        };
    }

    private static AsteroidsUpdate TypicalAsteroids() => new()
    {
        Entries =
        [
            new AsteroidStateEntry(77, new CompactOrientation(0, 0, 0, 0), 500, 120),
            new AsteroidStateEntry(-1, new CompactOrientation(65_535, 0, 0, 0), -50, 0),
        ],
    };

    private static RelaunchShip TypicalRelaunch() => new()
    {
        HullId = 12,
        ShipId = 42,
        CarrierId = 99,
        Position = new Vector3(100.5f, -200.25f, 300.125f),
        Velocity = new Vector3(-1.5f, 2.25f, -3f),
        Orientation = Orientation.Identity,
        Cookie = 0,
        Parts =
        [
            new ExpandedPartData(5, 10, 0, 240),
            new ExpandedPartData(7, 1, 1, 120),
        ],
    };

    private static ClusterInfo TypicalClusterInfo() => new()
    {
        Clusters =
        [
            new ClusterInfo.ClusterEntry(1, false),
            new ClusterInfo.ClusterEntry(2, true),
            new ClusterInfo.ClusterEntry(3, false),
        ],
        Warps =
        [
            new ClusterInfo.WarpEdge(1, 2),
            new ClusterInfo.WarpEdge(2, 3),
            new ClusterInfo.WarpEdge(1, 3),
        ],
    };

    private static CreateBuckets TypicalBuckets()
    {
        var developments = new byte[CreateBuckets.MaskBytes];
        var initial = new byte[CreateBuckets.MaskBytes];
        // A few set bits in both masks (bit 0 of byte 0, bit 7 of byte 3, ...).
        developments[0] = 0x81;
        developments[3] = 0x80;
        initial[0] = 0x01;
        initial[10] = 0xFF;
        return new CreateBuckets { TtbmDevelopments = developments, TtbmInitial = initial };
    }

    private static List<Sample> Samples()
    {
        var samples = new List<Sample>();

        samples.Add(new(175, "LIGHT_SHIPS_UPDATE", TypicalLight().Encode(), true,
            Absent: "both var items empty (cb = 0 each)",
            Max: "8190 light records (cbmsg 65532)"));
        samples.Add(new(176, "HEAVY_SHIPS_UPDATE", TypicalHeavy().Encode(), true,
            Absent: "both var items empty (cb = 0 each)"));
        samples.Add(new(177, "VIEW_CLUSTER",
            new ViewClusterReply
            {
                Position = new Vector3(100.5f, -200.25f, 300.125f),
                ClusterId = 7,
                BUsePosition = true,
            }.Encode(), false));
        samples.Add(new(178, "BOARD_NACK",
            new BoardNack { SidRequestedParent = 42 }.Encode(), false));
        samples.Add(new(179, "ASTEROIDS_UPDATE", TypicalAsteroids().Encode(), true,
            Absent: "empty list (cb = 0)",
            Max: "5040 asteroid records (cbmsg 65528)"));
        samples.Add(new(181, "BUILDINGEFFECT_DESTROYED",
            new BuildingEffectDestroyed { AsteroidId = 12 }.Encode(), false));
        samples.Add(new(182, "REQUEST_MONEY",
            new RequestMoney { Amount = 250, ShipIdRequest = 42, HidFor = 7 }.Encode(), false));
        samples.Add(new(183, "SHIP_RESET",
            new ShipReset
            {
                Ship = ServerShipUpdate.FromValues(42, 0x1234,
                    new ControlData(0.5f, -0.25f, 0.125f, 0.75f), 0x0010_0000,
                    new Vector3(100.5f, -200.25f, 300.125f), Orientation.Identity,
                    new Vector3(10f, -20f, 30f), [0.1f, -0.2f, 0.3f],
                    0.8f, 1.0f, 1.0f, 1.0f, 1.0f, 0.25f, 1.0f),
                Cookie = 9,
            }.Encode(), false));
        samples.Add(new(184, "RIPCORD_REQUEST",
            new RipcordRequest { SidRipcord = 5 }.Encode(), false));
        samples.Add(new(185, "RIPCORD_ACTIVATE",
            new RipcordActivate { ShipidRipcord = 42, OtRipcord = 0, OidRipcord = 99, SidRipcord = 5 }.Encode(), false));
        samples.Add(new(186, "RIPCORD_DENIED", new RipcordDenied().Encode(), false));
        samples.Add(new(187, "RIPCORD_ABORTED",
            new RipcordAborted { ShipidRipcord = 42 }.Encode(), false));
        samples.Add(new(188, "WARP_BOMB",
            new WarpBomb { TimeExplosion = 5000, WarpIdBombed = 3, ExpendableIdMissile = 7 }.Encode(), false));
        samples.Add(new(189, "PROMOTE",
            new Promote { ShipidPromoted = 42 }.Encode(), false));
        samples.Add(new(190, "PROMOTE",
            new PromoteRequest { MountidPromoted = 3 }.Encode(), false));
        samples.Add(new(191, "CREATE_BUCKETS", TypicalBuckets().Encode(), false));
        samples.Add(new(192, "RELAUNCH_SHIP", TypicalRelaunch().Encode(), true,
            Absent: "hull-only (cb = 2, no parts)",
            Max: "10914 parts (cbmsg 65534)"));
        samples.Add(new(194, "PINGDATA",
            new PingData { ShipId = 42, Ping = 120, Loss = 0 }.Encode(), false));
        samples.Add(new(195, "REQPINGDATA", new ReqPingData().Encode(), false));
        samples.Add(new(196, "CHANGE_ALLIANCE",
            new ChangeAlliance { SideId = 1, SideAlly = 2 }.Encode(), false));
        samples.Add(new(197, "CHANGE_ALLIANCES",
            new ChangeAlliances { Allies = [0, 0, 1, 1, -1, -1] }.Encode(), false));
        samples.Add(new(198, "ASTEROID_MINED",
            new AsteroidMined { ClusterId = 3, AsteroidId = 77, BpOreFraction = 120 }.Encode(), false));
        samples.Add(new(199, "HIGHLIGHT_CLUSTER",
            new HighlightCluster { ClusterId = 4, Highlight = true }.Encode(), false));
        samples.Add(new(200, "CLUSTERINFO", TypicalClusterInfo().Encode(), false,
            Absent: "empty (no clusters, no warps — terminators only)",
            Max: "31 clusters + 1025 warps (the array ceilings)"));
        return samples;
    }

    // ── row assembly ──────────────────────────────────────────────────────

    private static object? Row(string name, ushort id, string message, byte[] bytes, bool slim = false)
    {
        var row = new Dictionary<string, object?>
        {
            ["case"] = name,
            ["id"] = id,
            ["message"] = message,
            ["length"] = bytes.Length,
            ["hex"] = Hex(bytes),
        };
        try
        {
            Dictionary<string, object?> values = Values(id, bytes);
            byte[] reencoded = Reencode(id, bytes);
            row["outcome"] = "accept";
            row["values"] = slim ? new Dictionary<string, object?>() : values;
            if (slim)
            {
                row["values_omitted"] = "max row: large payload compared by SHA-256, not echoed";
                row["payload_sha256"] = Hash(bytes);
            }
            row["reencoded_length"] = reencoded.Length;
            row["reencoded_sha256"] = Hash(reencoded);
            row["round_trip_equal"] = reencoded.AsSpan().SequenceEqual(bytes);
        }
        catch (Exception e)
        {
            row["outcome"] = e.GetType().FullName;
            row["exception_message"] = e.Message;
        }
        return row;
    }

    private static byte[] Patch(byte[] bytes, int offset, ushort value)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    /// <summary>The five most frequent ids 167–200 in the RS-H15 rotation
    /// recording (HEAVY_SHIPS_UPDATE 3593 distinct frames, ASTEROIDS_UPDATE
    /// 17, ASTEROID_MINED 4, CREATE_BUCKETS 2, CHANGE_ALLIANCES 1 — CLUSTERINFO
    /// ties CHANGE_ALLIANCES at 1 and is below the cut on id order; see the
    /// RS-H15 report §3 for the counts), measured the same way as the
    /// RS-H10/RS-H12/RS-H14 rows.</summary>
    public static void Bench(int iterations, List<object?> rows)
    {
        byte[] lightBytes = TypicalLight().Encode();
        byte[] heavyBytes = TypicalHeavy().Encode();
        byte[] asteroidBytes = TypicalAsteroids().Encode();
        byte[] minedBytes = new AsteroidMined { ClusterId = 3, AsteroidId = 77, BpOreFraction = 120 }.Encode();
        byte[] bucketsBytes = TypicalBuckets().Encode();
        byte[] alliancesBytes = new ChangeAlliances { Allies = [0, 0, 1, 1, -1, -1] }.Encode();

        Program.Measure("LIGHT_SHIPS_UPDATE", iterations, () => TypicalLight().Encode(),
            () => LightShipsUpdate.Decode(lightBytes), rows);
        Program.Measure("HEAVY_SHIPS_UPDATE", iterations, () => TypicalHeavy().Encode(),
            () => HeavyShipsUpdate.Decode(heavyBytes), rows);
        Program.Measure("ASTEROIDS_UPDATE", iterations, () => TypicalAsteroids().Encode(),
            () => AsteroidsUpdate.Decode(asteroidBytes), rows);
        Program.Measure("ASTEROID_MINED", iterations, () => new AsteroidMined { ClusterId = 3, AsteroidId = 77, BpOreFraction = 120 }.Encode(),
            () => AsteroidMined.Decode(minedBytes), rows);
        Program.Measure("CREATE_BUCKETS", iterations, () => TypicalBuckets().Encode(),
            () => CreateBuckets.Decode(bucketsBytes), rows);
        Program.Measure("CHANGE_ALLIANCES", iterations, () => new ChangeAlliances { Allies = [0, 0, 1, 1, -1, -1] }.Encode(),
            () => ChangeAlliances.Decode(alliancesBytes), rows);
    }

    private static int FixedSizeOf(ushort id) => id switch
    {
        175 => LightShipsUpdate.FixedSize,
        176 => HeavyShipsUpdate.FixedSize,
        177 => ViewClusterReply.FixedSize,
        178 => BoardNack.FixedSize,
        179 => AsteroidsUpdate.FixedSize,
        181 => BuildingEffectDestroyed.FixedSize,
        182 => RequestMoney.FixedSize,
        183 => ShipReset.FixedSize,
        184 => RipcordRequest.FixedSize,
        185 => RipcordActivate.FixedSize,
        186 => RipcordDenied.FixedSize,
        187 => RipcordAborted.FixedSize,
        188 => WarpBomb.FixedSize,
        189 => Promote.FixedSize,
        190 => PromoteRequest.FixedSize,
        191 => CreateBuckets.FixedSize,
        192 => RelaunchShip.FixedSize,
        194 => PingData.FixedSize,
        195 => ReqPingData.FixedSize,
        196 => ChangeAlliance.FixedSize,
        197 => ChangeAlliances.FixedSize,
        198 => AsteroidMined.FixedSize,
        199 => HighlightCluster.FixedSize,
        200 => ClusterInfo.FixedSize,
        _ => throw new ArgumentException($"no fixed size for {id}"),
    };

    public static Dictionary<string, object?> Build()
    {
        var rows = new List<object?>();
        var messages = new List<object?>();
        var seen = new HashSet<ushort>();

        foreach (var sample in Samples())
        {
            string tag = $"{sample.Id:D3}-{sample.Name.ToLowerInvariant().Replace('_', '-')}";
            if (seen.Add(sample.Id))
            {
                messages.Add(new Dictionary<string, object?>
                {
                    ["id"] = sample.Id,
                    ["message"] = sample.Name,
                    ["fixedSize"] = FixedSizeOf(sample.Id),
                    ["hex"] = Hex(sample.Bytes),
                    ["sha256"] = Hash(sample.Bytes),
                });
            }
            rows.Add(Row($"{tag}-typical", sample.Id, sample.Name, sample.Bytes));
            rows.Add(Row($"{tag}-truncated", sample.Id, sample.Name, sample.Bytes[..^1]));
            rows.Add(Row($"{tag}-wrong-fmid", sample.Id, sample.Name, Patch(sample.Bytes, 2, 35)));
            rows.Add(Row($"{tag}-wrong-cbmsg", sample.Id, sample.Name, Patch(sample.Bytes, 0, 0)));
            if (sample.HasVar)
            {
                // The first var slot's ib shifted to 0xFF00 — past the buffer,
                // the C# range refusal (or the stride refusal where the range
                // happens to still hold).
                rows.Add(Row($"{tag}-bad-var", sample.Id, sample.Name, Patch(sample.Bytes, 4, 0xFF00)));
            }
        }

        // ── per-family empty / max / legacy / boundary rows ────────────────

        // 175: both var items empty (the absent-item re-encode keeps cb = 0
        // and ib at the blob boundary), the maximum light array under the
        // ushort cbmsg (8190 × 8 = 65520, + 12 = 65532), and the two stride
        // refusals (an odd inactive-turret cb, a light cb that is not a whole
        // 8-byte record count).
        var light = Samples().Single(s => s.Id == 175).Bytes;
        rows.Add(Row("175-light-ships-update-empty", 175, "LIGHT_SHIPS_UPDATE",
            new LightShipsUpdate().Encode()));
        rows.Add(Row("175-light-ships-update-max", 175, "LIGHT_SHIPS_UPDATE",
            new LightShipsUpdate
            {
                LightShipEntries = Enumerable.Range(0, 8190)
                    .Select(i => LightShipUpdateEntry.Read(new byte[]
                    {
                        (byte)i, (byte)(i >> 8), 0, 0, 0, 0, 0, 0,
                    }))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("175-light-ships-update-bad-stride-inactive", 175, "LIGHT_SHIPS_UPDATE",
            Patch(light, 6, 3)));
        rows.Add(Row("175-light-ships-update-bad-stride-light", 175, "LIGHT_SHIPS_UPDATE",
            Patch(light, 10, 9)));
        rows.Add(Row("175-light-ships-update-bad-var-light", 175, "LIGHT_SHIPS_UPDATE",
            Patch(light, 8, 0xFF00)));

        // 176: the empty message and the two stride refusals (the RS-H09
        // composite; the non-origin viewer typical row is above).
        var heavy = Samples().Single(s => s.Id == 176).Bytes;
        rows.Add(Row("176-heavy-ships-update-empty", 176, "HEAVY_SHIPS_UPDATE",
            new HeavyShipsUpdate().Encode()));
        rows.Add(Row("176-heavy-ships-update-bad-stride-turret", 176, "HEAVY_SHIPS_UPDATE",
            Patch(heavy, 6, 17)));
        rows.Add(Row("176-heavy-ships-update-bad-stride-heavy", 176, "HEAVY_SHIPS_UPDATE",
            Patch(heavy, 10, 40)));
        rows.Add(Row("176-heavy-ships-update-bad-var-heavy", 176, "HEAVY_SHIPS_UPDATE",
            Patch(heavy, 8, 0xFF00)));

        // 179: the empty list, the maximum record array under the ushort
        // cbmsg (5040 × 13 = 65520, + 8 = 65528) and the stride refusal.
        rows.Add(Row("179-asteroids-update-empty", 179, "ASTEROIDS_UPDATE",
            new AsteroidsUpdate().Encode()));
        rows.Add(Row("179-asteroids-update-max", 179, "ASTEROIDS_UPDATE",
            new AsteroidsUpdate
            {
                Entries = Enumerable.Range(0, 5040)
                    .Select(i => new AsteroidStateEntry((short)(i % 200),
                        new CompactOrientation(0, 0, 0, 0), (short)(i % 1000), (byte)(i % 241)))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("179-asteroids-update-bad-stride", 179, "ASTEROIDS_UPDATE",
            Patch(Samples().Single(s => s.Id == 179).Bytes, 6, 14)));

        // 184/190/196: the legacy NA forms (ripcord cancel, NA mount,
        // alliance clear).
        rows.Add(Row("184-ripcord-request-cancel-legacy", 184, "RIPCORD_REQUEST",
            new RipcordRequest { SidRipcord = RipcordRequest.NA }.Encode()));
        rows.Add(Row("190-promote-request-na-legacy", 190, "PROMOTE",
            new PromoteRequest { MountidPromoted = -1 }.Encode()));
        rows.Add(Row("196-change-alliance-clear-legacy", 196, "CHANGE_ALLIANCE",
            new ChangeAlliance { SideId = 1, SideAlly = -1 }.Encode()));

        // 192: the hull-only (no parts) form, the maximum part array under the
        // ushort cbmsg (48 + 2 + 10914 × 6 = 65534) and the loadout-tail
        // stride refusal (cb = 5). The bad-var row above is the Span.Slice
        // range refusal.
        rows.Add(Row("192-relaunch-ship-no-parts", 192, "RELAUNCH_SHIP",
            new RelaunchShip
            {
                HullId = 12,
                ShipId = 42,
                CarrierId = 99,
                Position = new Vector3(100.5f, -200.25f, 300.125f),
                Velocity = new Vector3(-1.5f, 2.25f, -3f),
                Orientation = Orientation.Identity,
                Cookie = 0,
            }.Encode()));
        rows.Add(Row("192-relaunch-ship-max", 192, "RELAUNCH_SHIP",
            new RelaunchShip
            {
                HullId = 12,
                ShipId = 42,
                CarrierId = 99,
                Position = new Vector3(0, 0, 0),
                Velocity = new Vector3(0, 0, 0),
                Orientation = Orientation.Identity,
                Cookie = 0,
                Parts = Enumerable.Range(0, 10_914)
                    .Select(i => new ExpandedPartData((short)(i % 100), (short)(i % 10),
                        (byte)(i % 8), 240))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("192-relaunch-ship-bad-stride", 192, "RELAUNCH_SHIP",
            Patch(Samples().Single(s => s.Id == 192).Bytes, 6, 5)));

        // 194: the terminator/"open window" marker (sentinel shipID = -1,
        // ping = 1).
        rows.Add(Row("194-pingdata-terminator", 194, "PINGDATA",
            new PingData { ShipId = -1, Ping = 1, Loss = 0 }.Encode()));

        // 200: the empty graph (terminators only) and the maximum arrays
        // (31 clusters / 1025 warps — one slot each is the terminator).
        rows.Add(Row("200-clusterinfo-empty", 200, "CLUSTERINFO", new ClusterInfo().Encode()));
        var clusterEntries = Enumerable.Range(0, 31)
            .Select(i => new ClusterInfo.ClusterEntry((short)(i + 1), i % 7 == 0))
            .ToArray();
        var warpEdges = Enumerable.Range(0, 1025)
            .Select(i => new ClusterInfo.WarpEdge((short)(1 + i % 31), (short)(1 + (i + 1) % 31)))
            .ToArray();
        rows.Add(Row("200-clusterinfo-max", 200, "CLUSTERINFO",
            new ClusterInfo { Clusters = clusterEntries, Warps = warpEdges }.Encode(), slim: true));

        var shapeOnly = new object?[]
        {
            new Dictionary<string, object?>
            {
                ["id"] = 180,
                ["message"] = "ASTEROID_DRAINED",
                ["direction"] = "neither",
                ["inactive"] = true,
                ["codec"] = null,
                ["fixedSize"] = 8,
                ["native"] = "src/Inc/Messages.h:930-933",
                ["note"] = "historical declaration only: no production producer/consumer at the baseline, no C# codec; the shape is the live native declaration (SectorID clusterID + AsteroidID asteroidID), held by the Rust declaration",
            },
            new Dictionary<string, object?>
            {
                ["id"] = 193,
                ["message"] = "BANDWIDTH",
                ["direction"] = "neither",
                ["inactive"] = true,
                ["codec"] = null,
                ["fixedSize"] = 4,
                ["native"] = "src/Inc/Messages.h:999-1003 (commented out)",
                ["note"] = "historical declaration only: commented out in native (never compiled, no wire layout), no C# codec — the minimal header framing shape only",
            },
        };

        var catalog = new object?[]
        {
            Entry(175, "LIGHT_SHIPS_UPDATE", "S"), Entry(176, "HEAVY_SHIPS_UPDATE", "S"),
            Entry(177, "VIEW_CLUSTER", "S"), Entry(178, "BOARD_NACK", "S"),
            Entry(179, "ASTEROIDS_UPDATE", "S"), Entry(180, "ASTEROID_DRAINED", "neither"),
            Entry(181, "BUILDINGEFFECT_DESTROYED", "S"), Entry(182, "REQUEST_MONEY", "CS"),
            Entry(183, "SHIP_RESET", "S"), Entry(184, "RIPCORD_REQUEST", "C"),
            Entry(185, "RIPCORD_ACTIVATE", "S"), Entry(186, "RIPCORD_DENIED", "S"),
            Entry(187, "RIPCORD_ABORTED", "S"), Entry(188, "WARP_BOMB", "S"),
            Entry(189, "PROMOTE", "S"), Entry(190, "PROMOTE", "C"),
            Entry(191, "CREATE_BUCKETS", "S"), Entry(192, "RELAUNCH_SHIP", "S"),
            Entry(193, "BANDWIDTH", "neither"), Entry(194, "PINGDATA", "S"),
            Entry(195, "REQPINGDATA", "C"), Entry(196, "CHANGE_ALLIANCE", "C"),
            Entry(197, "CHANGE_ALLIANCES", "S"), Entry(198, "ASTEROID_MINED", "S"),
            Entry(199, "HIGHLIGHT_CLUSTER", "CS"), Entry(200, "CLUSTERINFO", "S"),
        };

        return new Dictionary<string, object?>
        {
            ["schema"] = "rs-ids167-200-sheet/1",
            ["messages"] = messages,
            ["shape"] = shapeOnly,
            ["catalog"] = catalog,
            ["decode"] = rows,
        };
    }

    private static Dictionary<string, object?> Entry(ushort id, string name, string direction) => new()
    {
        ["id"] = id,
        ["message"] = name,
        ["direction"] = direction,
        ["inactive"] = id is 180 or 193,
    };
}