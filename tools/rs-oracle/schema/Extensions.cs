using System.Buffers.Binary;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace RsOracle.Schema;

/// <summary>
/// RS-H16 — the independent per-ID oracle sheet for the 21 port-only wire
/// extensions (204–208, 211, 213–218, 220, 221, 853, 991–996). Every literal
/// byte, decode value and refusal comes from the shipped C# codecs
/// (<c>Encode</c>/<c>Decode</c>), never from the Rust side. Rows per id:
/// <c>typical</c>, <c>truncated</c>, <c>wrong-fmid</c>, <c>wrong-cbmsg</c>,
/// plus the family extras: the var-item shapes (205 empty/bad-stride/bad-var
/// — the C# decoder ignores <c>ib</c> — and max; 211 the pre-P864b old-format
/// sniff, bad/negative counts and max; 221 the header/version/count/tag/
/// trailing/shield refusals and max; 995 the payload/coordinate refusals and
/// the six-side ceiling), the strict-length 218 too-long row, the 204 no-target
/// legacy form and the <b>legacy 12 ↔ 213 equivalence</b>: a GUNFIRE_BATCH
/// expands to exactly the individual PROJECTILE_INSTANCE (12) /
/// PROJECTILE_HULL_HIT (213) messages the C# expansion defines
/// (<c>GunfireBatch.cs:141-186</c>, the P994 live comparison
/// <c>P994GunfireBatchLiveTests</c>), with the C# error constants
/// (<c>PositionError</c>/<c>VelocityError</c>) deciding equivalence.
/// RESEARCH_BRIEFING (992) and MISSION_BRIEFING_INFO (996) are Brotli+JSON:
/// the rows record the C# decode values and the re-encoded SHA (the Rust yoke
/// proves the envelope refusals and byte-identical payload re-emission).
/// </summary>
internal static class Extensions
{
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static byte[] PatchFmid(byte[] bytes, ushort fmid)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(2), fmid);
        return copy;
    }

    private static byte[] PatchCbmsg(byte[] bytes, ushort cbmsg)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(0), cbmsg);
        return copy;
    }

    private static byte[] Patch(byte[] bytes, int offset, ushort value)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    private static byte[] PatchByte(byte[] bytes, int offset, byte value)
    {
        var copy = (byte[])bytes.Clone();
        copy[offset] = value;
        return copy;
    }

    private static long[] VecBits(Vector3 v) =>
        [BitConverter.SingleToUInt32Bits(v.X), BitConverter.SingleToUInt32Bits(v.Y), BitConverter.SingleToUInt32Bits(v.Z)];

    private static long FBits(float f) => BitConverter.SingleToUInt32Bits(f);

    // ── the typical samples (one per extension id) ─────────────────────────

    private static ProjectileInstance TypicalProjectile(uint tick = 9001) => new()
    {
        TimeCreate = tick,
        ProjectileTypeId = 7,
        LauncherId = 42,
        LauncherType = IgcObjectType.Ship,
        Forward = new Vector3(0.6f, 0.8f, 0f),
        Velocity = new Vector3(120f, -30f, 45f),
        Lifespan = 8.5f,
        Position = new Vector3(100.5f, -20.25f, 300f),
    };

    private static ProjectileHullHit TypicalHit() => new()
    {
        TargetId = 77,
        ClusterId = 3,
        SourceId = 42,
        AbsorbedByShield = true,
        Radius = 12.5f,
        Position = new Vector3(1000.25f, -50f, 64.75f),
        Normal = new Vector3(0f, 0f, 1f),
    };

    private static ResearchBriefing TypicalBriefing() => new()
    {
        Epoch = "epoch-h16",
        SideId = 1,
        Plan = new ResearchPlan { SchemaVersion = 1, Core = "PCore001.igc", CoreVersion = 3, CivId = 1, Name = "RS-H16 sheet" },
        IncomeMultiplier = 1.25,
        TechMode = "research",
        ResearchTimeScale = 0.5,
        Loop = true,
        CompletedDevelopments = [11, 12, 13],
    };

    private static MissionBriefingInfo TypicalMissionBriefing() => new()
    {
        SideName = "Alpha",
        CivName = "Humans",
        CivIconName = "hud_",
        BriefingText = "Capture the base.",
        CivList = ["Humans", "Roams"],
        Conquest = true,
        ConquestPercent = 60,
        Flags = true,
        FlagsGoal = 3,
        Deathmatch = false,
        CountdownSeconds = 1800,
        Prosperity = true,
        ProsperityMoney = 5000,
    };

    private static LastBaseNotice TypicalLastBase() => new()
    {
        FinaleSecondsRemaining = 42.5f,
        Targets =
        [
            new LastBaseTarget(0, 11, 2, 100f, -20f, 300f, "Alpha Base"),
            new LastBaseTarget(1, 12, 2, -100f, 20f, -300f, "Bravo Base"),
        ],
    };

    /// <summary>The 21 typical encoded samples, in id order.</summary>
    private static (ushort Id, string Name, byte[] Bytes)[] Samples() =>
    [
        (MissileLockUpdate.Fmid, "MISSILE_LOCK_UPDATE",
            MissileLockUpdate.From(7, 77, 0.75f, new Vector3(100.5f, -20.25f, 300f), "Arrow", IgcObjectType.Ship).Encode()),
        (MissileUpdate.Fmid, "MISSILE_UPDATE",
            new MissileUpdate
            {
                Records =
                [
                    new MissileStateRecord(71, 5, 2, new Vector3(10f, 20f, 30f), new Vector3(0f, 0f, 1f)),
                    new MissileStateRecord(72, 5, 2, new Vector3(-10f, -20f, -30f), new Vector3(1f, 0f, 0f)),
                ],
            }.Encode()),
        (OwnShipMiningUpdate.Fmid, "OWN_SHIP_MINING_UPDATE",
            new OwnShipMiningUpdate { ClusterId = 3, AsteroidId = 88 }.Encode()),
        (ExplosionEvent.Fmid, "EXPLOSION_EVENT",
            new ExplosionEvent
            {
                Type = 2,
                ClusterId = 3,
                Scale = 24f,
                Position = new Vector3(1000.25f, -50f, 64.75f),
                Velocity = new Vector3(5f, -2f, 0.5f),
            }.Encode()),
        (MissileTrackWarningUpdate.Fmid, "MISSILE_TRACK_WARNING_UPDATE",
            MissileTrackWarningUpdate.From(true, 0.75f).Encode()),
        (SideRoster.Fmid, "SIDE_ROSTER",
            new SideRoster
            {
                LobbyPlayerCount = 2,
                Sides =
                [
                    new SideRoster.SideRecord(0, 1, 3, "Alpha", 0.25f, 0.5f, 0.75f, 1f),
                    new SideRoster.SideRecord(1, 3, 1, "Bravo", 1f, 0.5f, 0f, 1f),
                    new SideRoster.SideRecord(2, 1, 0, "Gamma", 0.5f, 0.5f, 0.5f, 1f),
                ],
            }.Encode()),
        (ProjectileHullHit.Fmid, "PROJECTILE_HULL_HIT", TypicalHit().Encode()),
        (ClusterWarningUpdate.Fmid, "CLUSTER_WARNING_UPDATE",
            ClusterWarningUpdate.From(3, 9, secured: false, lost: true).Encode()),
        (QueuedCommandUpdate.Fmid, "QUEUED_COMMAND_UPDATE",
            new QueuedCommandUpdate { CommandId = 14, TargetType = IgcObjectType.Ship, TargetId = 77, SenderId = 42 }.Encode()),
        (Allegiance.Core.Wire.CollisionEvent.Fmid, "COLLISION_EVENT",
            new Allegiance.Core.Wire.CollisionEvent
            {
                Party1Id = 7,
                Party2Id = 8,
                ClusterId = 3,
                Jiggle1 = 0.35f,
                Jiggle2 = 0.15f,
                Position = new Vector3(1000.25f, -50f, 64.75f),
            }.Encode()),
        (VictimDamaged.Fmid, "VICTIM_DAMAGED",
            new VictimDamaged { AttackerId = 42, Damage = 17.25f }.Encode()),
        (ShipWarningUpdate.Fmid, "SHIP_WARNING_UPDATE",
            new ShipWarningUpdate { ShipId = 7, Mask = ShipWarningMask.OutOfBounds | ShipWarningMask.CrowdedSector }.Encode()),
        (OwnShipCloakUpdate.Fmid, "OWN_SHIP_CLOAK_UPDATE",
            new OwnShipCloakUpdate { Cloaking = 0.4f }.Encode()),
        (GunfireBatch.Fmid, "GUNFIRE_BATCH",
            new GunfireBatch
            {
                Tick = 9001,
                Records = [TypicalProjectile(), TypicalHit()],
            }.Encode()),
        (MineStrength.Fmid, "MINE_STRENGTH",
            new MineStrength { ClusterId = 3, MineId = 55, Strength = 0.6f }.Encode()),
        (TimescaleUpdate.Fmid, "TIMESCALE_UPDATE",
            new TimescaleUpdate { Scale = 0.25f }.Encode()),
        (ResearchBriefing.Fmid, "RESEARCH_BRIEFING", TypicalBriefing().Encode()),
        (ResearchProduction.Fmid, "RESEARCH_PRODUCTION",
            new ResearchProduction { SideId = 1, ShipId = 71, DroneTypeId = 5, StationTypeId = -1 }.Encode()),
        (ShowcaseFinaleRequest.Fmid, "SHOWCASE_FINALE_REQUEST",
            new ShowcaseFinaleRequest { Epoch = new Guid("11223344-5566-7788-99aa-bbccddee0101"), Winner = 1 }.Encode()),
        (LastBaseNotice.Fmid, "LAST_BASE_NOTICE", TypicalLastBase().Encode()),
        (MissionBriefingInfo.Fmid, "MISSION_BRIEFING_INFO", TypicalMissionBriefing().Encode()),
    ];

    // ── decode values (what the shipped C# decoder hands back) ─────────────

    private static Dictionary<string, object?> Values(ushort id, byte[] bytes) => id switch
    {
        204 => new()
        {
            ["ship_id"] = MissileLockUpdate.Decode(bytes).ShipId,
            ["target_ship_id"] = MissileLockUpdate.Decode(bytes).TargetShipId,
            ["has_target"] = MissileLockUpdate.Decode(bytes).HasTarget,
            ["lock_percent"] = MissileLockUpdate.Decode(bytes).LockPercent,
            ["target_type"] = (int)MissileLockUpdate.Decode(bytes).TargetType,
            ["is_ready"] = MissileLockUpdate.Decode(bytes).IsReady,
            ["target_position_bits"] = VecBits(MissileLockUpdate.Decode(bytes).TargetPosition),
            ["missile_type_name"] = MissileLockUpdate.Decode(bytes).MissileTypeName,
        },
        205 => new()
        {
            ["record_count"] = MissileUpdate.Decode(bytes).Records.Count,
            ["records"] = MissileUpdate.Decode(bytes).Records
                .Select(r => new Dictionary<string, object?>
                {
                    ["missile_id"] = r.MissileId,
                    ["type_id"] = r.TypeId,
                    ["cluster_id"] = r.ClusterId,
                    ["position_bits"] = VecBits(r.Position),
                    ["forward_bits"] = VecBits(r.Forward),
                }).ToArray<object?>(),
        },
        206 => new()
        {
            ["cluster_id"] = OwnShipMiningUpdate.Decode(bytes).ClusterId,
            ["asteroid_id"] = OwnShipMiningUpdate.Decode(bytes).AsteroidId,
            ["is_mining"] = OwnShipMiningUpdate.Decode(bytes).IsMining,
        },
        207 => new()
        {
            ["type"] = ExplosionEvent.Decode(bytes).Type,
            ["cluster_id"] = ExplosionEvent.Decode(bytes).ClusterId,
            ["scale_bits"] = FBits(ExplosionEvent.Decode(bytes).Scale),
            ["position_bits"] = VecBits(ExplosionEvent.Decode(bytes).Position),
            ["velocity_bits"] = VecBits(ExplosionEvent.Decode(bytes).Velocity),
        },
        208 => new()
        {
            ["tracked"] = MissileTrackWarningUpdate.Decode(bytes).Tracked,
            ["best_lock_percent"] = MissileTrackWarningUpdate.Decode(bytes).BestLockPercent,
        },
        211 => SideValues(SideRoster.Decode(bytes)),
        213 => HitValues(ProjectileHullHit.Decode(bytes)),
        214 => new()
        {
            ["sector_id"] = ClusterWarningUpdate.Decode(bytes).SectorId,
            ["warning"] = ClusterWarningUpdate.Decode(bytes).Warning,
            ["secured"] = ClusterWarningUpdate.Decode(bytes).Secured,
            ["lost"] = ClusterWarningUpdate.Decode(bytes).Lost,
        },
        215 => new()
        {
            ["command_id"] = QueuedCommandUpdate.Decode(bytes).CommandId,
            ["target_type"] = (int)QueuedCommandUpdate.Decode(bytes).TargetType,
            ["target_id"] = QueuedCommandUpdate.Decode(bytes).TargetId,
            ["sender_id"] = QueuedCommandUpdate.Decode(bytes).SenderId,
            ["has_pending"] = QueuedCommandUpdate.Decode(bytes).HasPending,
        },
        216 => new()
        {
            ["party1_id"] = Allegiance.Core.Wire.CollisionEvent.Decode(bytes).Party1Id,
            ["party2_id"] = Allegiance.Core.Wire.CollisionEvent.Decode(bytes).Party2Id,
            ["cluster_id"] = Allegiance.Core.Wire.CollisionEvent.Decode(bytes).ClusterId,
            ["jiggle1_bits"] = FBits(Allegiance.Core.Wire.CollisionEvent.Decode(bytes).Jiggle1),
            ["jiggle2_bits"] = FBits(Allegiance.Core.Wire.CollisionEvent.Decode(bytes).Jiggle2),
            ["position_bits"] = VecBits(Allegiance.Core.Wire.CollisionEvent.Decode(bytes).Position),
        },
        217 => new()
        {
            ["attacker_id"] = VictimDamaged.Decode(bytes).AttackerId,
            ["damage_bits"] = FBits(VictimDamaged.Decode(bytes).Damage),
        },
        218 => new()
        {
            ["ship_id"] = ShipWarningUpdate.Decode(bytes).ShipId,
            ["mask"] = (int)ShipWarningUpdate.Decode(bytes).Mask,
        },
        220 => new() { ["cloaking_bits"] = FBits(OwnShipCloakUpdate.Decode(bytes).Cloaking) },
        221 => GunfireValues(GunfireBatch.Decode(bytes)),
        853 => new()
        {
            ["cluster_id"] = MineStrength.Decode(bytes).ClusterId,
            ["mine_id"] = MineStrength.Decode(bytes).MineId,
            ["strength_bits"] = FBits(MineStrength.Decode(bytes).Strength),
        },
        991 => new()
        {
            // The raw scale_x1000 u32 lives in the row's hex (offset 4); the
            // decoded view is the float the C# decoder hands back.
            ["scale_bits"] = FBits(TimescaleUpdate.Decode(bytes).Scale),
        },
        992 => new()
        {
            ["epoch"] = ResearchBriefing.Decode(bytes).Epoch,
            ["side_id"] = ResearchBriefing.Decode(bytes).SideId,
            ["income_multiplier"] = ResearchBriefing.Decode(bytes).IncomeMultiplier,
            ["tech_mode"] = ResearchBriefing.Decode(bytes).TechMode,
            ["research_time_scale"] = ResearchBriefing.Decode(bytes).ResearchTimeScale,
            ["loop"] = ResearchBriefing.Decode(bytes).Loop,
            ["completed_developments"] = ResearchBriefing.Decode(bytes).CompletedDevelopments.ToArray(),
        },
        993 => new()
        {
            ["side_id"] = ResearchProduction.Decode(bytes).SideId,
            ["ship_id"] = ResearchProduction.Decode(bytes).ShipId,
            ["drone_type_id"] = ResearchProduction.Decode(bytes).DroneTypeId,
            ["station_type_id"] = ResearchProduction.Decode(bytes).StationTypeId,
        },
        994 => new()
        {
            ["epoch_n"] = ShowcaseFinaleRequest.Decode(bytes).Epoch.ToString("N"),
            ["winner"] = ShowcaseFinaleRequest.Decode(bytes).Winner,
        },
        995 => LastBaseValues(LastBaseNotice.Decode(bytes)),
        996 => new()
        {
            ["side_name"] = MissionBriefingInfo.Decode(bytes).SideName,
            ["civ_name"] = MissionBriefingInfo.Decode(bytes).CivName,
            ["civ_icon_name"] = MissionBriefingInfo.Decode(bytes).CivIconName,
            ["briefing_text"] = MissionBriefingInfo.Decode(bytes).BriefingText,
            ["civ_list"] = MissionBriefingInfo.Decode(bytes).CivList.ToArray(),
            ["no_win"] = MissionBriefingInfo.Decode(bytes).NoWin,
            ["conquest"] = MissionBriefingInfo.Decode(bytes).Conquest,
            ["conquest_percent"] = MissionBriefingInfo.Decode(bytes).ConquestPercent,
            ["flags"] = MissionBriefingInfo.Decode(bytes).Flags,
            ["flags_goal"] = MissionBriefingInfo.Decode(bytes).FlagsGoal,
            ["deathmatch"] = MissionBriefingInfo.Decode(bytes).Deathmatch,
            ["kill_limit"] = MissionBriefingInfo.Decode(bytes).KillLimit,
            ["countdown_seconds"] = MissionBriefingInfo.Decode(bytes).CountdownSeconds,
            ["prosperity"] = MissionBriefingInfo.Decode(bytes).Prosperity,
            ["prosperity_money"] = MissionBriefingInfo.Decode(bytes).ProsperityMoney,
        },
        _ => throw new ArgumentException($"no extensions decoder for {id}"),
    };

    private static Dictionary<string, object?> SideValues(SideRoster roster) => new()
    {
        ["lobby_player_count"] = roster.LobbyPlayerCount,
        ["sides"] = roster.Sides.Select(s => new Dictionary<string, object?>
        {
            ["side_id"] = s.SideId,
            ["civ_id"] = s.CivId,
            ["player_count"] = s.PlayerCount,
            ["name"] = s.Name,
            ["color_bits"] = new long[] { FBits(s.R), FBits(s.G), FBits(s.B), FBits(s.A) },
        }).ToArray<object?>(),
    };

    private static Dictionary<string, object?> HitValues(ProjectileHullHit hit) => new()
    {
        ["target_id"] = hit.TargetId,
        ["cluster_id"] = hit.ClusterId,
        ["source_id"] = hit.SourceId,
        ["absorbed_by_shield"] = hit.AbsorbedByShield,
        ["radius_bits"] = FBits(hit.Radius),
        ["position_bits"] = VecBits(hit.Position),
        ["normal_bits"] = VecBits(hit.Normal),
    };

    private static Dictionary<string, object?> LastBaseValues(LastBaseNotice notice) => new()
    {
        ["finale_seconds_remaining_bits"] = FBits(notice.FinaleSecondsRemaining),
        ["targets"] = notice.Targets.Select(t => new Dictionary<string, object?>
        {
            ["side_id"] = t.SideId,
            ["station_id"] = t.StationId,
            ["cluster_id"] = t.ClusterId,
            ["xyz_bits"] = new long[] { FBits(t.X), FBits(t.Y), FBits(t.Z) },
            ["name"] = t.Name,
        }).ToArray<object?>(),
    };

    /// <summary>The ordered batch expansion: the C# expansion's own view
    /// (<c>GunfireBatch.Decode</c> hands the individual messages back).</summary>
    private static Dictionary<string, object?> GunfireValues(GunfireBatch batch) => new()
    {
        ["tick"] = batch.Tick,
        ["count"] = batch.Records.Length,
        ["records"] = batch.Records.Select((r, i) => r switch
        {
            ProjectileInstance p => new Dictionary<string, object?>
            {
                ["kind"] = "projectile",
                ["ordinal"] = i,
                ["time_create"] = p.TimeCreate,
                ["projectile_type_id"] = p.ProjectileTypeId,
                ["launcher_id"] = p.LauncherId,
                ["launcher_type"] = (int)p.LauncherType,
                ["position_bits"] = VecBits(p.Position),
                ["forward_bits"] = VecBits(p.Forward),
                ["velocity_bits"] = VecBits(p.Velocity),
                ["lifespan_bits"] = FBits(p.Lifespan),
            },
            ProjectileHullHit h => new Dictionary<string, object?>
            {
                ["kind"] = "hull_hit",
                ["ordinal"] = i,
                ["target_id"] = h.TargetId,
                ["cluster_id"] = h.ClusterId,
                ["source_id"] = h.SourceId,
                ["absorbed_by_shield"] = h.AbsorbedByShield,
                ["radius_bits"] = FBits(h.Radius),
                ["position_bits"] = VecBits(h.Position),
                ["normal_bits"] = VecBits(h.Normal),
            },
            _ => throw new ArgumentException("unexpected gunfire record"),
        }).ToArray<object?>(),
    };

    // ── re-encode (null = omitted: the Brotli pair and the batch encoder) ──

    private static byte[]? Reencode(ushort id, byte[] bytes) => id switch
    {
        204 => MissileLockUpdate.Decode(bytes).Encode(),
        205 => MissileUpdate.Decode(bytes).Encode(),
        206 => OwnShipMiningUpdate.Decode(bytes).Encode(),
        207 => ExplosionEvent.Decode(bytes).Encode(),
        208 => MissileTrackWarningUpdate.Decode(bytes).Encode(),
        211 => SideRoster.Decode(bytes).Encode(),
        213 => ProjectileHullHit.Decode(bytes).Encode(),
        214 => ClusterWarningUpdate.Decode(bytes).Encode(),
        215 => QueuedCommandUpdate.Decode(bytes).Encode(),
        216 => Allegiance.Core.Wire.CollisionEvent.Decode(bytes).Encode(),
        217 => VictimDamaged.Decode(bytes).Encode(),
        218 => ShipWarningUpdate.Decode(bytes).Encode(),
        220 => OwnShipCloakUpdate.Decode(bytes).Encode(),
        853 => MineStrength.Decode(bytes).Encode(),
        991 => TimescaleUpdate.Decode(bytes).Encode(),
        993 => ResearchProduction.Decode(bytes).Encode(),
        994 => ShowcaseFinaleRequest.Decode(bytes).Encode(),
        995 => LastBaseNotice.Decode(bytes).Encode(),
        _ => null,
    };

    /// <summary>Ids whose C# re-encode is NOT compared byte-for-byte: the two
    /// Brotli+JSON codecs (the Rust yoke re-emits the payload verbatim; the
    /// C# side re-serialises) and GUNFIRE_BATCH (the C# batch encoder
    /// re-quantizes; the Rust side proves the outcome and the ordered
    /// expansion). The rows still record the C# re-encoded SHA and the
    /// round-trip flag for the record.</summary>
    private static bool ReencodeOmitted(ushort id) => id is 221 or 992 or 996;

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
            row["outcome"] = "accept";
            row["values"] = slim ? new Dictionary<string, object?>() : values;
            if (slim)
            {
                row["values_omitted"] = "max row: large payload compared by SHA-256, not echoed";
                row["payload_sha256"] = Hash(bytes);
            }
            if (ReencodeOmitted(id))
            {
                byte[] reencoded = id switch
                {
                    221 => GunfireBatch.Decode(bytes).Encode(),
                    992 => ResearchBriefing.Decode(bytes).Encode(),
                    _ => MissionBriefingInfo.Decode(bytes).Encode(),
                };
                row["reencode"] = "omitted: the C# " + (id == 221 ? "batch encoder re-quantizes" : "re-serialises the JSON")
                    + "; the Rust side proves the outcome, the ordered expansion / payload identity";
                row["reencoded_length"] = reencoded.Length;
                row["reencoded_sha256"] = Hash(reencoded);
                row["round_trip_equal"] = reencoded.AsSpan().SequenceEqual(bytes);
            }
            else
            {
                byte[] reencoded = Reencode(id, bytes)!;
                row["reencoded_length"] = reencoded.Length;
                row["reencoded_sha256"] = Hash(reencoded);
                row["round_trip_equal"] = reencoded.AsSpan().SequenceEqual(bytes);
            }
        }
        catch (Exception e)
        {
            row["outcome"] = e.GetType().FullName;
            row["exception_message"] = e.Message;
        }
        return row;
    }

    /// <summary>Build the sheet section.</summary>
    public static Dictionary<string, object?> Build()
    {
        var samples = Samples();
        var byId = samples.ToDictionary(s => s.Id);

        var catalog = samples.Select(s => new Dictionary<string, object?>
        {
            ["id"] = s.Id,
            ["message"] = s.Name,
            ["direction"] = s.Id == ShowcaseFinaleRequest.Fmid ? "C" : "S",
            ["inactive"] = false,
        }).ToArray<object?>();

        var messages = samples.Select(s => new Dictionary<string, object?>
        {
            ["name"] = s.Name,
            ["message"] = s.Name,
            ["fmid"] = s.Id,
            ["hex"] = Hex(s.Bytes),
            ["sha256"] = Hash(s.Bytes),
        }).ToArray<object?>();

        var rows = new List<object?>();
        void Add(ushort id, string caseName, byte[] bytes, bool slim = false)
            => rows.Add(Row(caseName, id, byId[id].Name, bytes, slim));

        foreach (var (id, name, bytes) in samples)
        {
            Add(id, $"{id.ToString().ToLowerInvariant()}-{name.ToLowerInvariant().Replace('_', '-')}-typical", bytes,
                slim: bytes.Length > 4096);

            // truncated: one byte short of the smallest accepted width (the
            // family-specific cut for the var/strict shapes below re-covers it).
            int min = id switch
            {
                204 => 35, 205 => 8, 206 => 8, 207 => 40, 208 => 6, 211 => 6,
                213 => 44, 214 => 10, 215 => 12, 216 => 32, 217 => 12, 218 => 8,
                220 => 8, 221 => 16, 853 => 12, 991 => 8, 992 => 4, 993 => 12,
                994 => 22, 995 => 10, 996 => 4,
                _ => throw new ArgumentException($"no min width for {id}"),
            };
            byte[] truncated = id switch
            {
                205 => bytes[..(8 + 32 + 10)],        // mid-record: the WireReader refusal
                211 => bytes[..5],                     // below the 6-byte sniff header
                218 => bytes[..7],                     // the strict-length refusal
                221 => bytes[..15],                    // below the 16-byte gunfire header
                992 or 996 => bytes[..2],              // the FedMessageHeader refusal
                995 => bytes[..8],                     // below the 10-byte header
                _ => bytes[..(min - 1)],
            };
            Add(id, $"{id.ToString().ToLowerInvariant()}-{name.ToLowerInvariant().Replace('_', '-')}-truncated", truncated);

            Add(id, $"{id.ToString().ToLowerInvariant()}-{name.ToLowerInvariant().Replace('_', '-')}-wrong-fmid",
                PatchFmid(bytes, (ushort)(id == 12 ? 13 : id + 1)));
            Add(id, $"{id.ToString().ToLowerInvariant()}-{name.ToLowerInvariant().Replace('_', '-')}-wrong-cbmsg",
                PatchCbmsg(bytes, (ushort)(bytes.Length + 1)));
        }

        // ── family extras ─────────────────────────────────────────────────

        // 204: the no-target legacy form (NA target, zero position, empty name).
        Add(204, "204-missile-lock-update-no-target-legacy",
            MissileLockUpdate.From(7, -1, 0f, Vector3.Zero, "").Encode());

        // 205: empty (cb = 0), bad stride, the ib-ignored bad-var and max.
        Add(205, "205-missile-update-empty",
            new MissileUpdate { Records = [] }.Encode());
        Add(205, "205-missile-update-bad-stride",
            Patch(byId[205].Bytes, 6, 33));
        Add(205, "205-missile-update-bad-var-ib-ignored",
            Patch(byId[205].Bytes, 4, 0xFF00));
        // cb consistent with the buffer but over-running it: the record reads
        // run past the end and the WireReader refuses with its own message.
        var overrun = byId[205].Bytes[..48];
        BinaryPrimitives.WriteUInt16LittleEndian(overrun, 48);
        Add(205, "205-missile-update-bad-var-cb-overrun", overrun);
        Add(205, "205-missile-update-max",
            new MissileUpdate
            {
                Records = Enumerable.Range(0, 2047)
                    .Select(i => new MissileStateRecord((short)i, 5, 2, new Vector3(i, 0, 0), new Vector3(0, 0, 1)))
                    .ToArray(),
            }.Encode(),
            slim: true);

        // 211: the pre-P864b 6-byte-header capture, a bad count and the max.
        byte[] oldFormat(int n)
        {
            var buf = new byte[6 + SideRoster.RecordSize * n];
            BinaryPrimitives.WriteUInt16LittleEndian(buf, (ushort)buf.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2), SideRoster.Fmid);
            BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(4), (short)n);
            return buf;   // all-zero records: side 0, civ 0, 0 players, "" name
        }
        Add(211, "211-side-roster-old-format", oldFormat(1));
        Add(211, "211-side-roster-bad-count", Patch(byId[211].Bytes, 4, 9));
        Add(211, "211-side-roster-negative-count", Patch(byId[211].Bytes, 4, unchecked((ushort)-1)));
        Add(211, "211-side-roster-max",
            new SideRoster
            {
                LobbyPlayerCount = 0,
                Sides = Enumerable.Range(0, (ushort.MaxValue - SideRoster.HeaderSize) / SideRoster.RecordSize)
                    .Select(i => new SideRoster.SideRecord((short)i, 1, 0, "side" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), 0.5f, 0.5f, 0.5f, 1f))
                    .ToArray(),
            }.Encode(),
            slim: true);

        // 218: the too-long buffer (the strict length check fires both ways).
        var tooLong = new byte[byId[218].Bytes.Length + 1];
        Array.Copy(byId[218].Bytes, tooLong, byId[218].Bytes.Length);
        Add(218, "218-ship-warning-update-too-long", tooLong);

        // 221: header/version/count/tag/trailing/shield refusals and max.
        byte[] gunfire = byId[221].Bytes;
        Add(221, "221-gunfire-batch-bad-version", PatchByte(gunfire, 14, 2));
        Add(221, "221-gunfire-batch-bad-reserved", PatchByte(gunfire, 15, 1));
        Add(221, "221-gunfire-batch-zero-count", Patch(gunfire, 12, 0));
        Add(221, "221-gunfire-batch-unknown-tag", PatchByte(gunfire, 16, 5));
        // Trailing bytes: the declared count (1) now covers fewer records than
        // the buffer carries, so the walk ends before the end (cbmsg stays exact).
        Add(221, "221-gunfire-batch-trailing", Patch(gunfire, 12, 1));
        // Cut the tail but keep the header self-consistent (cbmsg AND the
        // FM_VAR_ITEM byte count), so the record-span refusal — not the header
        // refusal — is what fires.
        var gunfireShort = gunfire[..(gunfire.Length - 5)];
        BinaryPrimitives.WriteUInt16LittleEndian(gunfireShort, (ushort)gunfireShort.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(gunfireShort.AsSpan(6), (ushort)(gunfireShort.Length - GunfireBatch.HeaderSize));
        Add(221, "221-gunfire-batch-truncated-record", gunfireShort);
        Add(221, "221-gunfire-batch-bad-shield",
            // the second record is the hull hit: its shield byte is at 16 + 33 + 7.
            PatchByte(gunfire, 16 + 33 + 7, 2));
        Add(221, "221-gunfire-batch-max",
            new GunfireBatch
            {
                Tick = 9001,
                Records = Enumerable.Range(0, (ushort.MaxValue - GunfireBatch.HeaderSize) / GunfireBatch.MaxRecordSize)
                    .Select(_ => (IFedMessage)new ProjectileHullHit
                    {
                        TargetId = 77, ClusterId = 3, SourceId = 42,
                        AbsorbedByShield = false, Radius = 1f,
                        Position = new Vector3(1f, 1f, 1f), Normal = new Vector3(0, 0, 1),
                    })
                    .ToArray(),
            }.Encode(),
            slim: true);

        // 995: the payload refusals and the six-side ceiling.
        Add(995, "995-last-base-notice-bad-count",
            Patch(byId[995].Bytes, 8, 7));
        Add(995, "995-last-base-notice-bad-remaining",
            PatchFloat(byId[995].Bytes, 4, -2f));
        Add(995, "995-last-base-notice-bad-coordinates",
            PatchFloat(byId[995].Bytes, 16, float.NaN));
        Add(995, "995-last-base-notice-max",
            new LastBaseNotice
            {
                FinaleSecondsRemaining = -1f,
                Targets = Enumerable.Range(0, 6)
                    .Select(i => new LastBaseTarget((short)i, (short)(10 + i), 2, i, 0, 0, $"base{i}"))
                    .ToArray(),
            }.Encode());

        // ── the legacy 12 ↔ 213 equivalence ────────────────────────────────
        var equivalence = EquivalenceRows();

        return new Dictionary<string, object?>
        {
            ["schema"] = "rs-extensions-sheet/1",
            ["catalog"] = catalog,
            ["messages"] = messages,
            ["decode"] = rows,
            ["equivalence"] = equivalence,
        };
    }

    private static byte[] PatchFloat(byte[] bytes, int offset, float value)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteSingleLittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    /// <summary>The legacy 12 ↔ 213 equivalence, as C# defines it: a
    /// GUNFIRE_BATCH record expands to exactly the individual
    /// PROJECTILE_INSTANCE (12) / PROJECTILE_HULL_HIT (213) message fields —
    /// exact for the identity fields, within the C# error constants
    /// (<c>GunfireBatch.PositionError</c>/<c>VelocityError</c>) for the
    /// quantized vectors — in both the compact (tag 0/1/3) and the full-vector
    /// (tag 2/4) record forms. Each row carries the individual message's own
    /// bytes and decode values beside the batch's expansion, so the Rust side
    /// can prove the same equivalence against its own decoders.</summary>
    private static List<object?> EquivalenceRows()
    {
        var rows = new List<object?>();

        void Compare(string caseName, IFedMessage source, GunfireBatch batch, int ordinal)
        {
            var record = batch.Records[ordinal];
            var checks = new List<Dictionary<string, object?>>();
            if (source is ProjectileInstance p && record is ProjectileInstance q)
            {
                checks.Add(Exact("time_create", p.TimeCreate, q.TimeCreate));
                checks.Add(Exact("launcher_id", p.LauncherId, q.LauncherId));
                checks.Add(Exact("projectile_type_id", p.ProjectileTypeId, q.ProjectileTypeId));
                checks.Add(Exact("launcher_type", (int)p.LauncherType, (int)q.LauncherType));
                checks.Add(Exact("position_bits", VecBits(p.Position), VecBits(q.Position)));
                checks.Add(Exact("lifespan_bits", FBits(p.Lifespan), FBits(q.Lifespan)));
                checks.Add(Near("velocity", VecBits(p.Velocity), VecBits(q.Velocity), GunfireBatch.VelocityError));
            }
            else if (source is ProjectileHullHit h && record is ProjectileHullHit k)
            {
                checks.Add(Exact("source_id", h.SourceId, k.SourceId));
                checks.Add(Exact("target_id", h.TargetId, k.TargetId));
                checks.Add(Exact("cluster_id", h.ClusterId, k.ClusterId));
                checks.Add(Exact("absorbed_by_shield", h.AbsorbedByShield, k.AbsorbedByShield));
                checks.Add(Exact("radius_bits", FBits(h.Radius), FBits(k.Radius)));
                checks.Add(Near("position", VecBits(h.Position), VecBits(k.Position), GunfireBatch.PositionError));
            }
            else
            {
                throw new ArgumentException("the batch record must expand to the same message kind");
            }
            rows.Add(new Dictionary<string, object?>
            {
                ["case"] = caseName,
                ["source_message"] = source is ProjectileInstance ? "PROJECTILE_INSTANCE (12)" : "PROJECTILE_HULL_HIT (213)",
                ["source_hex"] = Hex(source.Encode()),
                ["source_values"] = source is ProjectileInstance pv ? ProjectileValues(pv) : HitValues((ProjectileHullHit)source),
                ["batch_hex"] = Hex(batch.Encode()),
                ["expansion_ordinal"] = ordinal,
                ["expansion_values"] = record is ProjectileInstance qv ? ProjectileValues(qv) : HitValues((ProjectileHullHit)record),
                ["checks"] = checks,
                ["equivalent"] = checks.All(c => (bool)c["equivalent"]!),
            });
        }

        // The compact forms (the ones the server actually batches): tag 0/1
        // projectile (quantized velocity/heading) and tag 3 hit.
        var compactProjectile = TypicalProjectile();
        var compactHit = TypicalHit();
        var batch = new GunfireBatch { Tick = 9001, Records = [compactProjectile, compactHit] };
        var decoded = GunfireBatch.Decode(batch.Encode());
        Compare("12-213-projectile-compact-batch-expansion", compactProjectile, decoded, 0);
        Compare("12-213-hull-hit-compact-batch-expansion", compactHit, decoded, 1);

        // The full-vector forms (tag 2 / tag 4): bit-exact vectors.
        var fullProjectile = new ProjectileInstance
        {
            TimeCreate = 9002,
            ProjectileTypeId = 9,
            LauncherId = 43,
            LauncherType = IgcObjectType.Probe,
            Forward = new Vector3(2f, 0f, 0f),      // not unit → tag 2
            Velocity = new Vector3(1e6f, 0f, 0f),   // out of the fixed range → tag 2
            Lifespan = 20f,                          // outside 0..16 → tag 2
            Position = new Vector3(1f, 2f, 3f),
        };
        var fullHit = new ProjectileHullHit
        {
            TargetId = 78, ClusterId = 4, SourceId = 43, AbsorbedByShield = false,
            Radius = 3f,
            Position = new Vector3(1e7f, 0f, 0f),   // out of the fixed range → tag 4
            Normal = new Vector3(0.4f, 0.4f, 0.4f), // not unit → tag 4
        };
        var fullBatch = new GunfireBatch { Tick = 9002, Records = [fullProjectile, fullHit] };
        var fullDecoded = GunfireBatch.Decode(fullBatch.Encode());
        Compare("12-213-projectile-full-vector-batch-expansion", fullProjectile, fullDecoded, 0);
        Compare("12-213-hull-hit-full-vector-batch-expansion", fullHit, fullDecoded, 1);

        return rows;
    }

    private static Dictionary<string, object?> ProjectileValues(ProjectileInstance p) => new()
    {
        ["time_create"] = p.TimeCreate,
        ["projectile_type_id"] = p.ProjectileTypeId,
        ["launcher_id"] = p.LauncherId,
        ["launcher_type"] = (int)p.LauncherType,
        ["forward_bits"] = VecBits(p.Forward),
        ["velocity_bits"] = VecBits(p.Velocity),
        ["lifespan_bits"] = FBits(p.Lifespan),
        ["position_bits"] = VecBits(p.Position),
    };

    private static Dictionary<string, object?> Exact(string field, object expected, object actual) => new()
    {
        ["field"] = field,
        ["expected"] = expected,
        ["actual"] = actual,
        ["equivalent"] = expected is long[] ea && actual is long[] aa
            ? ea.AsSpan().SequenceEqual(aa)
            : Equals(expected, actual),
    };

    /// <summary>A quantized-vector comparison in the C# expansion's own terms:
    /// each component within <paramref name="error"/> (the P994 live
    /// test's <c>Near</c>).</summary>
    private static Dictionary<string, object?> Near(string field, long[] expected, long[] actual, float error)
    {
        var deltas = new double[3];
        for (int i = 0; i < 3; i++)
            deltas[i] = Math.Abs(BitConverter.UInt32BitsToSingle((uint)expected[i])
                                 - BitConverter.UInt32BitsToSingle((uint)actual[i]));
        return new Dictionary<string, object?>
        {
            ["field"] = field,
            ["expected"] = expected,
            ["actual"] = actual,
            ["error"] = error,
            ["deltas"] = deltas,
            ["equivalent"] = deltas.All(d => d <= error),
        };
    }

    /// <summary>The four most frequent extensions of the RS-H16 combat
    /// recording (filled from the record run; see the RS-H16 report §3/§7)
    /// plus GUNFIRE_BATCH, measured the same way as the earlier sheets.</summary>
    public static void Bench(int iterations, List<object?> rows, ushort[] frequent)
    {
        var samples = Samples().ToDictionary(s => s.Id);
        foreach (ushort id in frequent.Prepend(GunfireBatch.Fmid))
        {
            byte[] bytes = samples[id].Bytes;
            Program.Measure(samples[id].Name, iterations,
                (Func<byte[]>)(id switch
                {
                    204 => () => MissileLockUpdate.From(7, 77, 0.75f, new Vector3(100.5f, -20.25f, 300f), "Arrow", IgcObjectType.Ship).Encode(),
                    205 => () => new MissileUpdate { Records = [new MissileStateRecord(71, 5, 2, new Vector3(10f, 20f, 30f), new Vector3(0f, 0f, 1f)), new MissileStateRecord(72, 5, 2, new Vector3(-10f, -20f, -30f), new Vector3(1f, 0f, 0f))] }.Encode(),
                    206 => () => new OwnShipMiningUpdate { ClusterId = 3, AsteroidId = 88 }.Encode(),
                    208 => () => MissileTrackWarningUpdate.From(true, 0.75f).Encode(),
                    211 => () => new SideRoster { LobbyPlayerCount = 2, Sides = [new SideRoster.SideRecord(0, 1, 3, "Alpha", 0.25f, 0.5f, 0.75f, 1f), new SideRoster.SideRecord(1, 3, 1, "Bravo", 1f, 0.5f, 0f, 1f), new SideRoster.SideRecord(2, 1, 0, "Gamma", 0.5f, 0.5f, 0.5f, 1f)] }.Encode(),
                    218 => () => new ShipWarningUpdate { ShipId = 7, Mask = ShipWarningMask.OutOfBounds | ShipWarningMask.CrowdedSector }.Encode(),
                    220 => () => new OwnShipCloakUpdate { Cloaking = 0.4f }.Encode(),
                    221 => () => new GunfireBatch { Tick = 9001, Records = [TypicalProjectile(), TypicalHit()] }.Encode(),
                    853 => () => new MineStrength { ClusterId = 3, MineId = 55, Strength = 0.6f }.Encode(),
                    991 => () => new TimescaleUpdate { Scale = 0.25f }.Encode(),
                    _ => throw new ArgumentException($"no bench encoder for {id}"),
                }),
                (Func<object>)(id switch
                {
                    204 => () => MissileLockUpdate.Decode(bytes),
                    205 => () => MissileUpdate.Decode(bytes),
                    206 => () => OwnShipMiningUpdate.Decode(bytes),
                    208 => () => MissileTrackWarningUpdate.Decode(bytes),
                    211 => () => SideRoster.Decode(bytes),
                    218 => () => ShipWarningUpdate.Decode(bytes),
                    220 => () => OwnShipCloakUpdate.Decode(bytes),
                    221 => () => GunfireBatch.Decode(bytes),
                    853 => () => MineStrength.Decode(bytes),
                    991 => () => TimescaleUpdate.Decode(bytes),
                    _ => throw new ArgumentException($"no bench decoder for {id}"),
                }),
                rows);
        }
    }
}

/// <summary>The two record-count ceilings the sheet's max rows use, derived
/// from the ushort <c>cbmsg</c> exactly as the codecs bound them.</summary>
internal static class ExtensionsCeilings
{
    // (kept as extension helpers so the ceilings live next to the codecs'
    // own constants; the values are the ones the sheet rows prove.)
}

file static class SideRosterExtensions
{
    public static int MaxSideRecordsForUshortCbmsg() => (ushort.MaxValue - SideRoster.HeaderSize) / SideRoster.RecordSize;
}

file static class GunfireBatchExtensions
{
    public static int MaxRecordsForUshortCbmsg() => (ushort.MaxValue - GunfireBatch.HeaderSize) / GunfireBatch.MaxRecordSize;
}