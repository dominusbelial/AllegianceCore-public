using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Wire;
using ControlData = Allegiance.Core.Sim.ControlData;
using LoadoutChange = Allegiance.Core.Wire.LoadoutChange;
using Orientation = Allegiance.Core.Sim.Orientation;

namespace RsOracle.Schema;

/// <summary>
/// RS-H13 — the independent per-ID oracle sheet for wire ids 70–112. Every
/// literal byte, decode value and refusal comes from the shipped C# codecs
/// (<c>Encode</c>/<c>Decode</c>), never from the Rust side. Rows:
/// <c>typical</c> (a real value), <c>empty</c>/<c>absent</c> (all optional
/// parts omitted), <c>max</c> (maximum array/string), <c>truncated</c>,
/// <c>bad-var</c> (a shifted var offset), <c>bad-stride</c> (a var length that
/// is not a whole record count), <c>wrong-fmid</c> and <c>wrong-cbmsg</c>.
/// ICQ_CHAT_ACK (107) has no C# codec — dead in native — and is a shape-only
/// row, exactly like RS-H10's POSTER (27) and RS-H12's URLROOT (36).
/// </summary>
internal static class Ids70To112
{
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static byte[] Latin1(string s) => Encoding.Latin1.GetBytes(s);
    private static ulong Bits(float value) => (ulong)BitConverter.SingleToUInt32Bits(value);
    private static ulong[] Bits(Vector3 v) => new[] { Bits(v.X), Bits(v.Y), Bits(v.Z) };

    /// <summary>One building block of the sheet: a typed C#-encoded message.</summary>
    private sealed record Sample(ushort Id, string Name, byte[] Bytes, bool HasVar,
        string? Note = null);

    private static string HexChomp(ReadOnlySpan<byte> bytes)
    {
        int n = bytes.Length;
        while (n > 0 && bytes[n - 1] == 0) n--;
        return Hex(bytes[..n]);
    }

    private static Dictionary<string, object?> Values(ushort id, byte[] bytes) => id switch
    {
        70 => FireMissileValues(FireMissile.Decode(bytes)),
        75 => new()
        {
            ["side_id"] = SideTechChange.Decode(bytes).SideId,
            ["mask_hex"] = Hex(SideTechChange.Decode(bytes).TtbmDevelopments),
        },
        76 => new()
        {
            ["side_id"] = SideAttributeChange.Decode(bytes).SideId,
            ["gas_bits"] = SideAttributeChange.Decode(bytes).GasAttributes.Select(Bits).ToArray(),
        },
        77 => EjectValues(Eject.Decode(bytes)),
        78 => SingleShipUpdateValues(SingleShipUpdate.Decode(bytes)),
        80 => new Dictionary<string, object?>(),
        82 => new() { ["et"] = (short)FireExpendableRequest.Decode(bytes).Et },
        83 => new()
        {
            ["position_bits"] = Bits(MissileDestroyed.Decode(bytes).Position),
            ["cluster_id"] = MissileDestroyed.Decode(bytes).ClusterId,
            ["missile_id"] = MissileDestroyed.Decode(bytes).MissileId,
        },
        84 => new()
        {
            ["cluster_id"] = MineDestroyed.Decode(bytes).ClusterId,
            ["mine_id"] = MineDestroyed.Decode(bytes).MineId,
        },
        85 => new()
        {
            ["cluster_id"] = ProbeDestroyed.Decode(bytes).ClusterId,
            ["probe_id"] = ProbeDestroyed.Decode(bytes).ProbeId,
        },
        86 => new()
        {
            ["cluster_id"] = AsteroidDestroyed.Decode(bytes).ClusterId,
            ["asteroid_id"] = AsteroidDestroyed.Decode(bytes).AsteroidId,
            ["explode_f"] = AsteroidDestroyed.Decode(bytes).ExplodeF,
        },
        87 => new()
        {
            ["launcher_id"] = FireExpendable.Decode(bytes).LauncherId,
            ["equipment_type"] = (short)FireExpendable.Decode(bytes).EquipmentType,
        },
        89 => TreasureSetsValues(TreasureSets.Decode(bytes)),
        90 => ShipStatusValues(ShipStatusMessage.Decode(bytes)),
        92 => new()
        {
            ["entries"] = ProbesUpdate.Decode(bytes).Entries
                .Select(e => (object?)new object?[] { e.ProbeId, e.BpFraction }).ToArray(),
        },
        93 => new()
        {
            ["ship_id"] = OrderChange.Decode(bytes).ShipID,
            ["object_id"] = OrderChange.Decode(bytes).ObjectID,
            ["object_type"] = (short)OrderChange.Decode(bytes).ObjectType,
            ["command_id"] = OrderChange.Decode(bytes).CommandId,
            ["command"] = OrderChange.Decode(bytes).Command,
        },
        94 => new() { ["sid_child"] = LeaveShip.Decode(bytes).SidChild },
        95 => new()
        {
            ["ship_id"] = JoinedMission.Decode(bytes).ShipId,
            ["dtime_bits"] = Bits(JoinedMission.Decode(bytes).DTime),
            ["cookie"] = JoinedMission.Decode(bytes).Cookie,
            ["dw_cookie"] = JoinedMission.Decode(bytes).DwCookie,
        },
        96 => LoadoutChangeValues(LoadoutChange.Decode(bytes)),
        99 => ActiveTurretUpdateValues(ActiveTurretUpdate.Decode(bytes)),
        100 => new Dictionary<string, object?>(),
        102 => new()
        {
            ["station_id"] = TeleportAck.Decode(bytes).StationId,
            ["b_new_hull"] = TeleportAck.Decode(bytes).BNewHull,
        },
        103 => new() { ["sid_parent"] = BoardShip.Decode(bytes).SidParent },
        104 => new()
        {
            ["cluster_id"] = ViewClusterRequest.Decode(bytes).ClusterId,
            ["ot_target"] = ViewClusterRequest.Decode(bytes).OtTarget,
            ["oid_target"] = ViewClusterRequest.Decode(bytes).OidTarget,
        },
        105 => new()
        {
            ["ship_id"] = KillShip.Decode(bytes).ShipId,
            ["type_credit"] = KillShip.Decode(bytes).TypeCredit,
            ["id_credit"] = KillShip.Decode(bytes).IdCredit,
            ["side_id_killer"] = KillShip.Decode(bytes).SideIdKiller,
            ["b_kill_credit"] = KillShip.Decode(bytes).BKillCredit,
            ["b_death_credit"] = KillShip.Decode(bytes).BDeathCredit,
        },
        106 => new()
        {
            ["ship_id"] = SetWingId.Decode(bytes).ShipID,
            ["wing_id"] = SetWingId.Decode(bytes).WingId,
            ["b_commanded"] = SetWingId.Decode(bytes).BCommanded,
        },
        108 => ChatBuoyValues(ChatBuoy.Decode(bytes)),
        109 => new()
        {
            ["p0_bits"] = Bits(CreateChaff.Decode(bytes).P0),
            ["v0_bits"] = Bits(CreateChaff.Decode(bytes).V0),
            ["time0"] = CreateChaff.Decode(bytes).Time0,
            ["etid"] = CreateChaff.Decode(bytes).Etid,
        },
        110 => new() { ["missile_id"] = MissileSpoofed.Decode(bytes).MissileId },
        111 => new Dictionary<string, object?>(),
        112 => new()
        {
            ["sid_donate_to"] = AutoDonate.Decode(bytes).SidDonateTo,
            ["amount"] = AutoDonate.Decode(bytes).Amount,
        },
        _ => throw new ArgumentException($"no ids70_112 decoder for {id}"),
    };

    private static byte[] Reencode(ushort id, byte[] bytes) => id switch
    {
        70 => FireMissile.Decode(bytes).Encode(),
        75 => SideTechChange.Decode(bytes).Encode(),
        76 => SideAttributeChange.Decode(bytes).Encode(),
        77 => Eject.Decode(bytes).Encode(),
        78 => SingleShipUpdate.Decode(bytes).Encode(),
        80 => Suicide.Decode(bytes).Encode(),
        82 => FireExpendableRequest.Decode(bytes).Encode(),
        83 => MissileDestroyed.Decode(bytes).Encode(),
        84 => MineDestroyed.Decode(bytes).Encode(),
        85 => ProbeDestroyed.Decode(bytes).Encode(),
        86 => AsteroidDestroyed.Decode(bytes).Encode(),
        87 => FireExpendable.Decode(bytes).Encode(),
        89 => TreasureSets.Decode(bytes).Encode(),
        90 => ShipStatusMessage.Decode(bytes).Encode(),
        92 => ProbesUpdate.Decode(bytes).Encode(),
        93 => OrderChange.Decode(bytes).Encode(),
        94 => LeaveShip.Decode(bytes).Encode(),
        95 => JoinedMission.Decode(bytes).Encode(),
        96 => LoadoutChange.Decode(bytes).Encode(),
        99 => ActiveTurretUpdate.Decode(bytes).Encode(),
        100 => InactiveTurretUpdate.Decode(bytes).Encode(),
        102 => TeleportAck.Decode(bytes).Encode(),
        103 => BoardShip.Decode(bytes).Encode(),
        104 => ViewClusterRequest.Decode(bytes).Encode(),
        105 => KillShip.Decode(bytes).Encode(),
        106 => SetWingId.Decode(bytes).Encode(),
        108 => ChatBuoy.Decode(bytes).Encode(),
        109 => CreateChaff.Decode(bytes).Encode(),
        110 => MissileSpoofed.Decode(bytes).Encode(),
        111 => EndSpoofing.Decode(bytes).Encode(),
        112 => AutoDonate.Decode(bytes).Encode(),
        _ => throw new ArgumentException($"no ids70_112 re-encoder for {id}"),
    };

    // ── decode-value builders (what the shipped C# decoder hands back) ─────

    private static Dictionary<string, object?> FireMissileValues(FireMissile m) => new()
    {
        ["lock_bits"] = Bits(m.Lock),
        ["time_fired"] = m.TimeFired,
        ["missile_type_id"] = m.MissileTypeId,
        ["launcher_id"] = m.LauncherId,
        ["cluster_id"] = m.ClusterId,
        ["target_type"] = m.TargetType,
        ["target_id"] = m.TargetId,
        ["b_dud"] = m.BDud,
        ["entries"] = m.Entries.Select(e => (object?)new object?[]
        {
            Bits(e.VecPosition.X), Bits(e.VecPosition.Y), Bits(e.VecPosition.Z),
            Bits(e.VecForward.X), Bits(e.VecForward.Y), Bits(e.VecForward.Z),
            Bits(e.VecVelocity.X), Bits(e.VecVelocity.Y), Bits(e.VecVelocity.Z),
            e.MissileId,
        }).ToArray(),
    };

    private static Dictionary<string, object?> EjectValues(Eject m) => new()
    {
        ["ship_id"] = m.ShipId,
        ["position_bits"] = Bits(m.Position),
        ["velocity_bits"] = Bits(m.Velocity),
        ["forward_bits"] = Bits(m.Forward),
        ["cookie"] = m.Cookie,
    };

    private static Dictionary<string, object?> SingleShipUpdateValues(SingleShipUpdate m)
    {
        byte[] reencoded = m.Encode();
        return new()
        {
            ["ot_target"] = m.OtTarget,
            ["oid_target"] = m.OidTarget,
            ["ship_hex"] = Hex(reencoded.AsSpan(8, 47)),
            ["is_ripcording"] = m.BIsRipcording,
        };
    }

    private static Dictionary<string, object?> TreasureSetsValues(TreasureSets m) => new()
    {
        ["c_treasure_sets"] = (short)m.Sets.Length,
        ["sets"] = m.Sets.Select(s => (object?)new object?[]
        {
            Hex(Latin1(s.Name)),
            s.TreasureSetId,
            s.Count,
            s.BZoneOnly,
        }).ToArray(),
    };

    private static Dictionary<string, object?> ShipStatusValues(ShipStatusMessage m) => new()
    {
        ["ship_id"] = m.ShipId,
        ["hull_id"] = m.HullId,
        ["sector_id"] = m.SectorId,
        ["station_id"] = m.StationId,
        ["parent_id"] = m.ParentId,
        ["state"] = m.State,
        ["unknown"] = m.Unknown,
        ["detected"] = m.Detected,
        ["state_time"] = m.StateTime,
    };

    private static Dictionary<string, object?> LoadoutChangeValues(LoadoutChange m) => new()
    {
        ["sid_ship"] = m.SidShip,
        ["hull_id"] = m.HullId,
        ["parts"] = m.Parts.Select(p => (object?)new object?[]
        {
            p.PartId, p.Amount, p.MountId, p.FractionMounted,
        }).ToArray(),
        ["passengers"] = m.Passengers.Select(p => (object?)new object?[]
        {
            p.ShipId, p.TurretId,
        }).ToArray(),
    };

    private static Dictionary<string, object?> ActiveTurretUpdateValues(ActiveTurretUpdate m)
    {
        byte[] reencoded = m.Encode();
        return new()
        {
            ["time_update"] = m.TimeUpdate,
            ["atu_hex"] = Hex(reencoded.AsSpan(8, 16)),
        };
    }

    private static Dictionary<string, object?> ChatBuoyValues(ChatBuoy m) => new()
    {
        ["message_hex"] = Hex(Latin1(m.Message)),
        ["message_absent"] = m.MessageIsAbsent,
        ["cd"] = new object?[]
        {
            m.Cd.SidSender, m.Cd.ChatTarget, m.Cd.OidRecipient, m.Cd.VoiceOver,
            (short)m.Cd.CommandID, m.Cd.BObjectModel,
        },
        ["db"] = new object?[]
        {
            Bits(m.Db.Position[0]), Bits(m.Db.Position[1]), Bits(m.Db.Position[2]),
            m.Db.ClusterId, m.Db.Type, m.Db.BuoyId, m.Db.Visible,
        },
    };

    // ── samples ───────────────────────────────────────────────────────────

    private static Orientation Attitude()
    {
        var o = new Orientation();
        o.Yaw(0.7f);
        o.Pitch(0.3f);
        return o;
    }

    private static readonly Vector3 P0 = new(1234.5f, -987.25f, 321.0f);
    private static readonly Vector3 V0 = new(10.0f, -20.0f, 3.5f);
    private static readonly Vector3 F0 = new(0.0f, 0.0f, 1.0f);

    private static FireMissile TypicalFireMissile() => new()
    {
        Lock = 0.75f,
        TimeFired = 0x0010_0000,
        MissileTypeId = 12,
        LauncherId = 42,
        ClusterId = 3,
        TargetType = (int)IgcObjectType.Ship,
        TargetId = 7,
        BDud = false,
        Entries = new[]
        {
            new MissileLaunchData(new Vector3(1300.0f, -700.5f, 150.25f),
                new Vector3(0.0f, 0.0f, 1.0f), new Vector3(12.5f, -3.0f, 0.5f), 100),
            new MissileLaunchData(new Vector3(1302.0f, -699.5f, 150.75f),
                new Vector3(0.0f, 0.1f, 0.99f), new Vector3(12.5f, -3.0f, 0.5f), 101),
        },
    };

    private static byte[] SideTechMask()
    {
        var mask = new byte[SideTechChange.MaskBytes];
        for (int i = 0; i < mask.Length; i++) mask[i] = (byte)(i * 7 + 0x11);
        mask[0] = 0xFF;
        mask[49] = 0x01;
        return mask;
    }

    private static SideAttributeChange TypicalSideAttributes()
    {
        var side = new SideAttributeChange { SideId = -1 };
        for (int i = 0; i < SideAttributeChange.GaCount; i++)
            side.GasAttributes[i] = 0.5f + i * 0.125f;
        side.GasAttributes[24] = 2.0f;
        return side;
    }

    private static SingleShipUpdate TypicalSingleShipUpdate() => new()
    {
        OtTarget = 0,
        OidTarget = 5,
        Ship = ServerShipUpdate.FromValues(5, 0x1020, new ControlData(0.25f, -0.5f, 0.0f, 1.0f),
            0x0010_0000, P0, Attitude(), V0, new[] { 0.5f, -0.25f, 1.0f },
            0.75f, 0.5f, 0.25f, 1.0f, 0.8f, 0.125f, 0.9f),
        BIsRipcording = false,
    };

    private static TreasureSets TypicalTreasureSets() => new()
    {
        Sets = new[]
        {
            new TreasureSetRecord("Ore", 12, 3, false),
            new TreasureSetRecord("Flags", 4, 1, true),
        },
    };

    private static ChatBuoy TypicalChatBuoy() => new()
    {
        Message = "go to buoy",
        MessageIsAbsent = false,
        Cd = new ChatData
        {
            SidSender = 42,
            ChatTarget = 0,
            OidRecipient = 7,
            VoiceOver = 3,
            CommandID = -1,
            BObjectModel = true,
        },
        Db = new DataBuoyIGC(new[] { 300.0f, -12.5f, 44.25f }, 3,
            DataBuoyIGC.CBuoyCluster, 77, true),
    };

    private static List<Sample> Samples()
    {
        var samples = new List<Sample>();
        samples.Add(new(70, "FIRE_MISSILE", TypicalFireMissile().Encode(), true,
            "empty entries (cb = 0) / 1637 entries (cbmsg 65512)"));
        samples.Add(new(75, "SIDE_TECH_CHANGE",
            new SideTechChange { SideId = 1, TtbmDevelopments = SideTechMask() }.Encode(), false));
        samples.Add(new(76, "SIDE_ATTRIBUTE_CHANGE", TypicalSideAttributes().Encode(), false));
        samples.Add(new(77, "EJECT",
            new Eject
            {
                ShipId = 42,
                Position = P0,
                Velocity = V0,
                Forward = F0,
                Cookie = 7,
            }.Encode(), false));
        samples.Add(new(78, "SINGLE_SHIP_UPDATE", TypicalSingleShipUpdate().Encode(), false));
        samples.Add(new(80, "SUICIDE", new Suicide().Encode(), false));
        samples.Add(new(82, "FIRE_EXPENDABLE",
            new FireExpendableRequest { Et = EquipmentType.Dispenser }.Encode(), false));
        samples.Add(new(83, "MISSILE_DESTROYED",
            new MissileDestroyed { Position = P0, ClusterId = 3, MissileId = 100 }.Encode(), false));
        samples.Add(new(84, "MINE_DESTROYED",
            new MineDestroyed { ClusterId = 3, MineId = 12 }.Encode(), false));
        samples.Add(new(85, "PROBE_DESTROYED",
            new ProbeDestroyed { ClusterId = 3, ProbeId = 14 }.Encode(), false));
        samples.Add(new(86, "ASTEROID_DESTROYED",
            new AsteroidDestroyed { ClusterId = 3, AsteroidId = 21, ExplodeF = true }.Encode(),
            false));
        samples.Add(new(87, "FIRE_EXPENDABLE",
            new FireExpendable { LauncherId = 42, EquipmentType = EquipmentType.ChaffLauncher }
                .Encode(), false));
        samples.Add(new(89, "TREASURE_SETS", TypicalTreasureSets().Encode(), true,
            "empty (count 0, cb 0) / 2047 sets (cbmsg 65514)"));
        samples.Add(new(90, "SHIP_STATUS",
            new ShipStatusMessage
            {
                ShipId = 5,
                HullId = 4,
                SectorId = 3,
                StationId = -1,
                ParentId = -1,
                State = ShipStatusMessage.StateFlying,
                Unknown = false,
                Detected = true,
                StateTime = 0x0010_0000,
            }.Encode(), false));
        samples.Add(new(92, "PROBES_UPDATE",
            new ProbesUpdate
            {
                Entries = new[] { new ProbesUpdateEntry(14, 240), new ProbesUpdateEntry(15, 120) },
            }.Encode(), true, "empty (cb = 0) / 21842 packed records (cbmsg 65534)"));
        samples.Add(new(93, "ORDER_CHANGE",
            new OrderChange
            {
                ShipID = 42,
                ObjectID = 21,
                ObjectType = IgcObjectType.Asteroid,
                CommandId = OrderChange.CidDoNothing,
                Command = OrderChange.CmdQueued,
            }.Encode(), false));
        samples.Add(new(94, "LEAVE_SHIP", new LeaveShip { SidChild = 42 }.Encode(), false));
        samples.Add(new(95, "JOINED_MISSION",
            new JoinedMission
            {
                ShipId = 42,
                DTime = 0.25f,
                Cookie = 7,
                DwCookie = 0x0000ABCD,
            }.Encode(), false));
        samples.Add(new(96, "LOADOUT_CHANGE",
            new LoadoutChange
            {
                HullId = 7,
                SidShip = 42,
                Parts = new[]
                {
                    new ExpandedPartData(1, 1, 0, ExpandedPartData.FullyMounted),
                    new ExpandedPartData(2, 1, 2, 120),
                },
                Passengers = new[] { new PassengerData(43, 0) },
            }.Encode(), true, "empty parts/passengers / 10000 parts + 1379 passengers (cbmsg 65532)"));
        samples.Add(new(99, "ACTIVE_TURRET_UPDATE",
            new ActiveTurretUpdate
            {
                TimeUpdate = 0x0010_0000,
                Atu = ClientActiveTurretUpdate.From(0x0010_0000,
                    new ControlData(0.25f, -0.5f, 0.0f, 1.0f), Attitude()),
            }.Encode(), false));
        samples.Add(new(100, "INACTIVE_TURRET_UPDATE", new InactiveTurretUpdate().Encode(), false));
        samples.Add(new(102, "TELEPORT_ACK",
            new TeleportAck { StationId = 12, BNewHull = true }.Encode(), false));
        samples.Add(new(103, "BOARD_SHIP", new BoardShip { SidParent = -1 }.Encode(), false));
        samples.Add(new(104, "VIEW_CLUSTER",
            new ViewClusterRequest { ClusterId = 3, OtTarget = 5, OidTarget = 21 }.Encode(), false));
        samples.Add(new(105, "KILL_SHIP",
            new KillShip
            {
                ShipId = 42,
                TypeCredit = (short)IgcObjectType.Ship,
                IdCredit = 5,
                SideIdKiller = 1,
                BKillCredit = true,
                BDeathCredit = true,
            }.Encode(), false));
        samples.Add(new(106, "SET_WINGID",
            new SetWingId { ShipID = 42, WingId = 3, BCommanded = true }.Encode(), false));
        samples.Add(new(108, "CHATBUOY", TypicalChatBuoy().Encode(), true,
            "absent message (cb = 0) / 65490-char message (cbmsg 65535)"));
        samples.Add(new(109, "CREATE_CHAFF",
            new CreateChaff { P0 = P0, V0 = V0, Time0 = 0x0010_0000, Etid = 4 }.Encode(), false));
        samples.Add(new(110, "MISSILE_SPOOFED", new MissileSpoofed { MissileId = 100 }.Encode(),
            false));
        samples.Add(new(111, "END_SPOOFING", new EndSpoofing().Encode(), false));
        samples.Add(new(112, "AUTODONATE",
            new AutoDonate { SidDonateTo = 43, Amount = 250 }.Encode(), false));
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

    /// <summary>The five most frequent ids 70–112 in the RS-H13 recording
    /// (filled from the replay capture), measured the same way as RS-H10/H12.</summary>
    public static void Bench(int iterations, List<object?> rows, ushort[] ids)
    {
        foreach (ushort id in ids)
        {
            byte[] bytes = BenchBytes(id);
            MeasureById(id, iterations, bytes, rows);
        }
    }

    private static byte[] BenchBytes(ushort id) => id switch
    {
        70 => TypicalFireMissile().Encode(),
        75 => new SideTechChange { SideId = 1, TtbmDevelopments = SideTechMask() }.Encode(),
        76 => TypicalSideAttributes().Encode(),
        77 => new Eject { ShipId = 42, Position = P0, Velocity = V0, Forward = F0, Cookie = 7 }.Encode(),
        78 => TypicalSingleShipUpdate().Encode(),
        89 => TypicalTreasureSets().Encode(),
        90 => new ShipStatusMessage
        {
            ShipId = 5, HullId = 4, SectorId = 3, StationId = -1, ParentId = -1,
            State = ShipStatusMessage.StateFlying, Detected = true, StateTime = 0x0010_0000,
        }.Encode(),
        92 => new ProbesUpdate
        {
            Entries = new[] { new ProbesUpdateEntry(14, 240), new ProbesUpdateEntry(15, 120) },
        }.Encode(),
        93 => new OrderChange
        {
            ShipID = 42, ObjectID = 21, ObjectType = IgcObjectType.Asteroid,
            CommandId = OrderChange.CidDoNothing, Command = OrderChange.CmdQueued,
        }.Encode(),
        95 => new JoinedMission { ShipId = 42, DTime = 0.25f, Cookie = 7, DwCookie = 0xABCD }.Encode(),
        96 => new LoadoutChange
        {
            HullId = 7, SidShip = 42,
            Parts = new[] { new ExpandedPartData(1, 1, 0, ExpandedPartData.FullyMounted) },
        }.Encode(),
        99 => new ActiveTurretUpdate
        {
            TimeUpdate = 0x0010_0000,
            Atu = ClientActiveTurretUpdate.From(0x0010_0000,
                new ControlData(0.25f, -0.5f, 0.0f, 1.0f), Attitude()),
        }.Encode(),
        102 => new TeleportAck { StationId = 12, BNewHull = true }.Encode(),
        106 => new SetWingId { ShipID = 42, WingId = 3, BCommanded = true }.Encode(),
        108 => TypicalChatBuoy().Encode(),
        109 => new CreateChaff { P0 = P0, V0 = V0, Time0 = 0x0010_0000, Etid = 4 }.Encode(),
        _ => throw new ArgumentException($"no ids70_112 bench vector for {id}"),
    };

    private static void MeasureById(ushort id, int iterations, byte[] bytes, List<object?> rows) =>
        Program.Measure(NameOf(id), iterations, () => EncodeById(id, bytes), () => DecodeById(id, bytes), rows);

    private static string NameOf(ushort id) => id switch
    {
        70 => "FIRE_MISSILE",
        75 => "SIDE_TECH_CHANGE",
        76 => "SIDE_ATTRIBUTE_CHANGE",
        77 => "EJECT",
        78 => "SINGLE_SHIP_UPDATE",
        89 => "TREASURE_SETS",
        90 => "SHIP_STATUS",
        92 => "PROBES_UPDATE",
        93 => "ORDER_CHANGE",
        95 => "JOINED_MISSION",
        96 => "LOADOUT_CHANGE",
        99 => "ACTIVE_TURRET_UPDATE",
        102 => "TELEPORT_ACK",
        106 => "SET_WINGID",
        108 => "CHATBUOY",
        109 => "CREATE_CHAFF",
        _ => $"id {id}",
    };

    private static object DecodeById(ushort id, byte[] bytes) => id switch
    {
        70 => FireMissile.Decode(bytes),
        75 => SideTechChange.Decode(bytes),
        76 => SideAttributeChange.Decode(bytes),
        77 => Eject.Decode(bytes),
        78 => SingleShipUpdate.Decode(bytes),
        89 => TreasureSets.Decode(bytes),
        90 => ShipStatusMessage.Decode(bytes),
        92 => ProbesUpdate.Decode(bytes),
        93 => OrderChange.Decode(bytes),
        95 => JoinedMission.Decode(bytes),
        96 => LoadoutChange.Decode(bytes),
        99 => ActiveTurretUpdate.Decode(bytes),
        102 => TeleportAck.Decode(bytes),
        106 => SetWingId.Decode(bytes),
        108 => ChatBuoy.Decode(bytes),
        109 => CreateChaff.Decode(bytes),
        _ => throw new ArgumentException($"no ids70_112 bench decoder for {id}"),
    };

    private static byte[] EncodeById(ushort id, byte[] _) => id switch
    {
        70 => TypicalFireMissile().Encode(),
        75 => new SideTechChange { SideId = 1, TtbmDevelopments = SideTechMask() }.Encode(),
        76 => TypicalSideAttributes().Encode(),
        77 => new Eject { ShipId = 42, Position = P0, Velocity = V0, Forward = F0, Cookie = 7 }.Encode(),
        78 => TypicalSingleShipUpdate().Encode(),
        89 => TypicalTreasureSets().Encode(),
        90 => new ShipStatusMessage
        {
            ShipId = 5, HullId = 4, SectorId = 3, StationId = -1, ParentId = -1,
            State = ShipStatusMessage.StateFlying, Detected = true, StateTime = 0x0010_0000,
        }.Encode(),
        92 => new ProbesUpdate
        {
            Entries = new[] { new ProbesUpdateEntry(14, 240), new ProbesUpdateEntry(15, 120) },
        }.Encode(),
        93 => new OrderChange
        {
            ShipID = 42, ObjectID = 21, ObjectType = IgcObjectType.Asteroid,
            CommandId = OrderChange.CidDoNothing, Command = OrderChange.CmdQueued,
        }.Encode(),
        95 => new JoinedMission { ShipId = 42, DTime = 0.25f, Cookie = 7, DwCookie = 0xABCD }.Encode(),
        96 => new LoadoutChange
        {
            HullId = 7, SidShip = 42,
            Parts = new[] { new ExpandedPartData(1, 1, 0, ExpandedPartData.FullyMounted) },
        }.Encode(),
        99 => new ActiveTurretUpdate
        {
            TimeUpdate = 0x0010_0000,
            Atu = ClientActiveTurretUpdate.From(0x0010_0000,
                new ControlData(0.25f, -0.5f, 0.0f, 1.0f), Attitude()),
        }.Encode(),
        102 => new TeleportAck { StationId = 12, BNewHull = true }.Encode(),
        106 => new SetWingId { ShipID = 42, WingId = 3, BCommanded = true }.Encode(),
        108 => TypicalChatBuoy().Encode(),
        109 => new CreateChaff { P0 = P0, V0 = V0, Time0 = 0x0010_0000, Etid = 4 }.Encode(),
        _ => throw new ArgumentException($"no ids70_112 bench encoder for {id}"),
    };

    private static int FixedSizeOf(ushort id) => id switch
    {
        70 => FireMissile.FixedSize,
        75 => SideTechChange.FixedSize,
        76 => SideAttributeChange.FixedSize,
        77 => Eject.FixedSize,
        78 => SingleShipUpdate.FixedSize,
        80 => Suicide.FixedSize,
        82 => FireExpendableRequest.FixedSize,
        83 => MissileDestroyed.FixedSize,
        84 => MineDestroyed.FixedSize,
        85 => ProbeDestroyed.FixedSize,
        86 => AsteroidDestroyed.FixedSize,
        87 => FireExpendable.FixedSize,
        89 => TreasureSets.FixedSize,
        90 => ShipStatusMessage.FixedSize,
        92 => ProbesUpdate.FixedSize,
        93 => OrderChange.FixedSize,
        94 => LeaveShip.FixedSize,
        95 => JoinedMission.FixedSize,
        96 => LoadoutChange.FixedSize,
        99 => ActiveTurretUpdate.FixedSize,
        100 => InactiveTurretUpdate.FixedSize,
        102 => TeleportAck.FixedSize,
        103 => BoardShip.FixedSize,
        104 => ViewClusterRequest.FixedSize,
        105 => KillShip.FixedSize,
        106 => SetWingId.FixedSize,
        108 => ChatBuoy.FixedSize,
        109 => CreateChaff.FixedSize,
        110 => MissileSpoofed.FixedSize,
        111 => EndSpoofing.FixedSize,
        112 => AutoDonate.FixedSize,
        _ => throw new ArgumentException($"no fixed size for {id}"),
    };

    public static Dictionary<string, object?> Build()
    {
        var rows = new List<object?>();
        var messages = new List<object?>();
        var seen = new HashSet<ushort>();
        var ordinals = new Dictionary<ushort, int>();

        foreach (var sample in Samples())
        {
            string tag = $"{sample.Id:D2}-{sample.Name.ToLowerInvariant().Replace('_', '-')}";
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
            int ordinal = ordinals.TryGetValue(sample.Id, out int existing) ? existing : 0;
            ordinals[sample.Id] = ordinal + 1;
            string variant = ordinal == 0 ? string.Empty : $"-alt{ordinal}";
            tag += variant;
            rows.Add(Row($"{tag}-typical", sample.Id, sample.Name, sample.Bytes));
            rows.Add(Row($"{tag}-truncated", sample.Id, sample.Name, sample.Bytes[..^1]));
            rows.Add(Row($"{tag}-wrong-fmid", sample.Id, sample.Name, Patch(sample.Bytes, 2, 35)));
            rows.Add(Row($"{tag}-wrong-cbmsg", sample.Id, sample.Name, Patch(sample.Bytes, 0, 0)));
            if (sample.HasVar)
                rows.Add(Row($"{tag}-bad-var", sample.Id, sample.Name, Patch(sample.Bytes, 4, 0xFF00)));
        }

        // Per-family all-optional-absent and maximum-payload rows.
        rows.Add(Row("70-fire-missile-empty", 70, "FIRE_MISSILE",
            new FireMissile
            {
                Lock = 0f, TimeFired = 0, MissileTypeId = 0, LauncherId = -1, ClusterId = -1,
                TargetType = 0, TargetId = -1, BDud = false, Entries = Array.Empty<MissileLaunchData>(),
            }.Encode()));
        rows.Add(Row("70-fire-missile-max", 70, "FIRE_MISSILE",
            new FireMissile
            {
                Lock = 0.25f, TimeFired = 1, MissileTypeId = 12, LauncherId = 42, ClusterId = 3,
                TargetType = 0, TargetId = 7, BDud = true,
                // 32 + 40×1637 = 65512, the largest salvo that still fits cbmsg.
                Entries = Enumerable.Range(0, 1_637)
                    .Select(i => new MissileLaunchData(
                        new Vector3(i, -i, i * 0.5f), new Vector3(0f, 0f, 1f),
                        new Vector3(1f, 0f, 0f), (short)(i % 300)))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("70-fire-missile-bad-stride", 70, "FIRE_MISSILE",
            Patch(TypicalFireMissile().Encode(), 6, 41)));
        rows.Add(Row("89-treasure-sets-empty", 89, "TREASURE_SETS",
            new TreasureSets().Encode()));
        rows.Add(Row("89-treasure-sets-max", 89, "TREASURE_SETS",
            new TreasureSets
            {
                // 10 + 32×2047 = 65514, the largest catalog that still fits cbmsg.
                Sets = Enumerable.Range(0, 2_047)
                    .Select(i => new TreasureSetRecord($"TS{i}", (short)(i % 300), (short)(i % 5), i % 2 == 0))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("89-treasure-sets-bad-count", 89, "TREASURE_SETS",
            Patch(TypicalTreasureSets().Encode(), 8, 3)));
        rows.Add(Row("92-probes-update-empty", 92, "PROBES_UPDATE",
            new ProbesUpdate().Encode()));
        rows.Add(Row("92-probes-update-max", 92, "PROBES_UPDATE",
            new ProbesUpdate
            {
                // 8 + 3×21842 = 65534, the largest packed batch that fits cbmsg.
                Entries = Enumerable.Range(0, 21_842)
                    .Select(i => new ProbesUpdateEntry((short)(i % 400), (byte)(i % 241)))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("92-probes-update-bad-stride", 92, "PROBES_UPDATE",
            Patch(new ProbesUpdate
            {
                Entries = new[] { new ProbesUpdateEntry(14, 240), new ProbesUpdateEntry(15, 120) },
            }.Encode(), 6, 4)));
        var emptyLoadout = new LoadoutChange { HullId = 7, SidShip = 42 };
        rows.Add(Row("96-loadout-change-empty", 96, "LOADOUT_CHANGE", emptyLoadout.Encode()));
        rows.Add(Row("96-loadout-change-max", 96, "LOADOUT_CHANGE",
            new LoadoutChange
            {
                HullId = 7,
                SidShip = 42,
                // 14 + (2 + 6×10000) + 4×1379 = 65532, the largest pair of tails.
                Parts = Enumerable.Range(0, 10_000)
                    .Select(i => new ExpandedPartData((short)(i % 200), 1, (byte)(i % 4), 240))
                    .ToArray(),
                Passengers = Enumerable.Range(0, 1_379)
                    .Select(i => new PassengerData((short)(i % 60), (byte)(i % 3)))
                    .ToArray(),
            }.Encode(), slim: true));
        rows.Add(Row("96-loadout-change-bad-stride", 96, "LOADOUT_CHANGE",
            Patch(TypicalChangeSample(), 6, 3)));
        rows.Add(Row("108-chatbuoy-absent", 108, "CHATBUOY",
            new ChatBuoy
            {
                Message = "",
                MessageIsAbsent = true,
                Cd = TypicalChatBuoy().Cd,
                Db = TypicalChatBuoy().Db,
            }.Encode()));
        rows.Add(Row("108-chatbuoy-max", 108, "CHATBUOY",
            new ChatBuoy
            {
                Message = new string('m', 65_490),
                MessageIsAbsent = false,
                Cd = TypicalChatBuoy().Cd,
                Db = TypicalChatBuoy().Db,
            }.Encode(), slim: true));

        // Family-wide negative controls: one flipped field byte each.
        byte[] missile = Samples().Single(s => s.Id == 83).Bytes;
        byte[] flippedMissile = (byte[])missile.Clone();
        flippedMissile[8] ^= 0x01;   // position.x lowest bit
        rows.Add(Row("83-missile-destroyed-flipped-position", 83, "MISSILE_DESTROYED", flippedMissile));
        byte[] kill = Samples().Single(s => s.Id == 105).Bytes;
        byte[] flippedKill = (byte[])kill.Clone();
        flippedKill[12] ^= 0x01;     // bKillCredit
        rows.Add(Row("105-kill-ship-flipped-flag", 105, "KILL_SHIP", flippedKill));

        var shapeOnly = new object?[]
        {
            new Dictionary<string, object?>
            {
                ["id"] = 107,
                ["message"] = "ICQ_CHAT_ACK",
                ["direction"] = "neither",
                ["inactive"] = true,
                ["codec"] = null,
                ["fixedSize"] = 12,
                ["native"] = "src/Inc/Messages.h:711-714",
                ["note"] = "historical declaration only: dead in native (external ICQ link only, zero producers), no C# codec; the framing shape is held by the Rust declaration",
            },
        };

        var catalog = new object?[]
        {
            Entry(70, "FIRE_MISSILE", "CS"), Entry(75, "SIDE_TECH_CHANGE", "S"),
            Entry(76, "SIDE_ATTRIBUTE_CHANGE", "S"), Entry(77, "EJECT", "S"),
            Entry(78, "SINGLE_SHIP_UPDATE", "S"), Entry(80, "SUICIDE", "C"),
            Entry(82, "FIRE_EXPENDABLE", "C"), Entry(83, "MISSILE_DESTROYED", "S"),
            Entry(84, "MINE_DESTROYED", "S"), Entry(85, "PROBE_DESTROYED", "S"),
            Entry(86, "ASTEROID_DESTROYED", "S"), Entry(87, "FIRE_EXPENDABLE", "S"),
            Entry(89, "TREASURE_SETS", "S"), Entry(90, "SHIP_STATUS", "S"),
            Entry(92, "PROBES_UPDATE", "S"), Entry(93, "ORDER_CHANGE", "CS"),
            Entry(94, "LEAVE_SHIP", "S"), Entry(95, "JOINED_MISSION", "S"),
            Entry(96, "LOADOUT_CHANGE", "S"), Entry(99, "ACTIVE_TURRET_UPDATE", "C"),
            Entry(100, "INACTIVE_TURRET_UPDATE", "C"), Entry(102, "TELEPORT_ACK", "S"),
            Entry(103, "BOARD_SHIP", "C"), Entry(104, "VIEW_CLUSTER", "C"),
            Entry(105, "KILL_SHIP", "S"), Entry(106, "SET_WINGID", "CS"),
            Entry(107, "ICQ_CHAT_ACK", "neither"), Entry(108, "CHATBUOY", "CS"),
            Entry(109, "CREATE_CHAFF", "S"), Entry(110, "MISSILE_SPOOFED", "S"),
            Entry(111, "END_SPOOFING", "S"), Entry(112, "AUTODONATE", "C"),
        };

        return new Dictionary<string, object?>
        {
            ["schema"] = "rs-ids70-112-sheet/1",
            ["messages"] = messages,
            ["shape"] = shapeOnly,
            ["catalog"] = catalog,
            ["decode"] = rows,
        };
    }

    private static byte[] TypicalChangeSample() => new LoadoutChange
    {
        HullId = 7,
        SidShip = 42,
        Parts = new[]
        {
            new ExpandedPartData(1, 1, 0, ExpandedPartData.FullyMounted),
            new ExpandedPartData(2, 1, 2, 120),
        },
        Passengers = new[] { new PassengerData(43, 0) },
    }.Encode();

    private static Dictionary<string, object?> Entry(ushort id, string name, string direction) => new()
    {
        ["id"] = id,
        ["message"] = name,
        ["direction"] = direction,
        ["inactive"] = id is 107,
    };
}
