using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Wire;

namespace RsOracle.Schema;

/// <summary>
/// RS-H11 — the independent oracle sheet for <c>FM_S_EXPORT</c> (wire id 26),
/// its eight object subtypes and the C# clients' dispatch on the 4-byte
/// <c>objecttype</c> at message offset 8. Every literal byte, decode value,
/// re-encoded byte and refusal class+message comes from the shipped C# codecs
/// (<c>Export{Ship,Station,Mine,Probe,Asteroid,Warp,BuildingEffect,Cluster}</c>
/// and their payloads), never from the Rust side.
/// </summary>
internal static class Export26
{
    private const int OtShip = 0;
    private const int OtStation = 1;
    private const int OtMine = 3;
    private const int OtProbe = 4;
    private const int OtAsteroid = 5;
    private const int OtWarp = 7;
    private const int OtBuildingEffect = 11;
    private const int OtCluster = 13;

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string? Text(string? s) => s is null ? null : Hex(Encoding.Latin1.GetBytes(s));

    private static ulong Bits(float f) => BitConverter.SingleToUInt32Bits(f);
    private static ulong[] Bits3(float[]? v) =>
        v is { Length: 3 } ? v.Select(Bits).ToArray() : new ulong[] { 0, 0, 0 };
    private static ulong[] Bits4(float[]? v) =>
        v is { Length: 4 } ? v.Select(Bits).ToArray() : new ulong[] { 0, 0, 0, 0 };

    private static string SubtypeOf(int objectType) => objectType switch
    {
        OtShip => "OT_ship",
        OtStation => "OT_station",
        OtMine => "OT_mine",
        OtProbe => "OT_probe",
        OtAsteroid => "OT_asteroid",
        OtWarp => "OT_warp",
        OtBuildingEffect => "OT_buildingEffect",
        OtCluster => "OT_cluster",
        _ => "unhandled",
    };

    // ── the C# consumers' dispatch (ConnectionSession.cs:1716-1744,
    //    Bot.cs:2311-2336): fewer than 12 bytes or an unknown objecttype is
    //    skipped; otherwise the subtype codec runs and its refusals propagate ──

    private static Dictionary<string, object?> Dispatch(byte[] bytes) => new()
    {
        ["dispatch_consumed"] = bytes.Length >= 12
            && BitConverter.ToInt32(bytes.AsSpan(8, 4)) is OtShip or OtStation or OtMine or OtProbe
                or OtAsteroid or OtWarp or OtBuildingEffect or OtCluster,
    };

    // ── decode values (the shipped C# decoder's own object graph) ────────────

    private static object?[] Parts(IReadOnlyList<PartData> parts) => parts
        .Select(p => (object?)new object?[] { p.PartId, p.Amount, p.MountId })
        .ToArray();

    private static Dictionary<string, object?> ShipValues(ExportShip m) => new()
    {
        ["object_type"] = m.ObjectType,
        ["name_hex"] = Text(m.CharacterName),
        ["hull_id"] = m.HullId,
        ["ship_id"] = m.ShipId,
        ["side_id"] = m.SideId,
        ["pilot_type"] = m.PilotType,
        ["parts"] = Parts(m.Parts),
    };

    private static Dictionary<string, object?> StationValues(DataStationIGC m) => new()
    {
        ["position_bits"] = Bits3(m.Position),
        ["up_bits"] = Bits3(m.Up),
        ["forward_bits"] = Bits3(m.Forward),
        ["rotation_bits"] = Bits4(m.Rotation),
        ["cluster_id"] = m.ClusterId,
        ["side_id"] = m.SideId,
        ["station_id"] = m.StationId,
        ["station_type_id"] = m.StationTypeId,
        ["bp_hull"] = m.BpHull,
        ["bp_shield"] = m.BpShield,
        ["name_hex"] = Text(m.Name),
    };

    private static Dictionary<string, object?> MineValues(DataMineExport m) => new()
    {
        ["p0_bits"] = Bits3(new[] { m.P0.X, m.P0.Y, m.P0.Z }),
        ["time0"] = m.Time0,
        ["mine_id"] = m.MineId,
        ["export_f"] = m.ExportF,
        ["cluster_id"] = m.ClusterId,
        ["mine_type_id"] = m.MinetypeId,
        ["launcher_id"] = m.LauncherId,
        ["side_id"] = m.SideId,
        ["fraction"] = m.Fraction,
        ["create_now"] = m.CreateNow,
    };

    private static Dictionary<string, object?> ProbeValues(DataProbeExport m) => new()
    {
        ["p0_bits"] = Bits3(new[] { m.P0.X, m.P0.Y, m.P0.Z }),
        ["time0"] = m.Time0,
        ["probe_id"] = m.ProbeId,
        ["export_f"] = m.ExportF,
        ["probe_type_id"] = m.ProbetypeId,
        ["side_id"] = m.SideId,
        ["cluster_id"] = m.ClusterId,
        ["ship_id"] = m.ShipId,
        ["ot_target"] = m.OtTarget,
        ["oid_target"] = m.OidTarget,
        ["create_now"] = m.CreateNow,
    };

    private static Dictionary<string, object?> AsteroidValues(DataAsteroidIGC m) => new()
    {
        ["signature_bits"] = Bits(m.Signature),
        ["position_bits"] = Bits3(m.Position),
        ["up_bits"] = Bits3(m.Up),
        ["forward_bits"] = Bits3(m.Forward),
        ["rotation_bits"] = Bits4(m.Rotation),
        ["ore_bits"] = Bits(m.Ore),
        ["ore_max_bits"] = Bits(m.OreMax),
        ["aabm_capabilities"] = m.AabmCapabilities,
        ["asteroid_id"] = m.AsteroidId,
        ["hit_points_bits"] = Bits(m.HitPoints),
        ["radius"] = m.Radius,
        ["model_name_hex"] = Text(m.ModelName),
        ["texture_name_hex"] = Text(m.TextureName),
        ["icon_name_hex"] = Text(m.IconName),
        ["cluster_id"] = m.ClusterId,
        ["name_hex"] = Text(m.Name),
        ["fraction"] = m.Fraction,
    };

    private static Dictionary<string, object?> WarpValues(DataWarpIGC m) => new()
    {
        ["warp_id"] = m.WarpId,
        ["destination_id"] = m.DestinationId,
        ["radius"] = m.Radius,
        ["texture_name_hex"] = Text(m.TextureName),
        ["icon_name_hex"] = Text(m.IconName),
        ["name_hex"] = Text(m.Name),
        ["position_bits"] = Bits3(m.Position),
        ["forward_bits"] = Bits3(m.Forward),
        ["rotation_bits"] = Bits4(m.Rotation),
        ["signature_bits"] = Bits(m.Signature),
        ["cluster_id"] = m.ClusterId,
    };

    private static Dictionary<string, object?> BuildingEffectValues(DataBuildingEffectExport m) => new()
    {
        ["time_start"] = m.TimeStart,
        ["radius_asteroid_bits"] = Bits(m.RadiusAsteroid),
        ["radius_station_bits"] = Bits(m.RadiusStation),
        ["position_start_bits"] = Bits3(new[] { m.PositionStart.X, m.PositionStart.Y, m.PositionStart.Z }),
        ["position_stop_bits"] = Bits3(new[] { m.PositionStop.X, m.PositionStop.Y, m.PositionStop.Z }),
        ["cluster_id"] = m.ClusterId,
        ["asteroid_id"] = m.AsteroidId,
        ["color_bits"] = new[] { Bits(m.ColorR), Bits(m.ColorG), Bits(m.ColorB), Bits(m.ColorA) },
    };

    private static Dictionary<string, object?> ClusterValues(DataClusterIGC m) => new()
    {
        ["star_seed"] = m.StarSeed,
        ["light_direction_bits"] = Bits3(m.LightDirection),
        ["light_color"] = m.LightColor,
        ["screen_x_bits"] = Bits(m.ScreenX),
        ["screen_y_bits"] = Bits(m.ScreenY),
        ["cluster_id"] = m.ClusterId,
        ["debris"] = m.Debris,
        ["stars"] = m.Stars,
        ["name_hex"] = Text(m.Name),
        ["poster_name_hex"] = Text(m.PosterName),
        ["planet_name_hex"] = Text(m.PlanetName),
        ["planet_sin_latitude"] = m.PlanetSinLatitude,
        ["planet_longitude"] = m.PlanetLongitude,
        ["planet_radius"] = m.PlanetRadius,
        ["active"] = m.Active,
        ["home_sector"] = m.HomeSector,
    };

    /// <summary>Decode with the current subtype's shipped codec (the row's own
    /// subtype), producing the value map the Rust side must match.</summary>
    private static Dictionary<string, object?> Values(int objectType, byte[] bytes) => objectType switch
    {
        OtShip => ShipValues(ExportShip.Decode(bytes)),
        OtStation => StationValues(ExportStation.Decode(bytes).Station),
        OtMine => MineValues(ExportMine.Decode(bytes).Mine),
        OtProbe => ProbeValues(ExportProbe.Decode(bytes).Probe),
        OtAsteroid => AsteroidValues(ExportAsteroid.Decode(bytes).Asteroid),
        OtWarp => WarpValues(ExportWarp.Decode(bytes).Warp),
        OtBuildingEffect => BuildingEffectValues(ExportBuildingEffect.Decode(bytes).Effect),
        OtCluster => ClusterValues(ExportCluster.Decode(bytes).Cluster),
        _ => throw new ArgumentException($"no EXPORT decoder for objecttype {objectType}"),
    };

    /// <summary>Decode then re-encode with the same shipped codec.</summary>
    private static byte[] Reencode(int objectType, byte[] bytes) => objectType switch
    {
        OtShip => ExportShip.Decode(bytes).Encode(),
        OtStation => ExportStation.Decode(bytes).Encode(),
        OtMine => ExportMine.Decode(bytes).Encode(),
        OtProbe => ExportProbe.Decode(bytes).Encode(),
        OtAsteroid => ExportAsteroid.Decode(bytes).Encode(),
        OtWarp => ExportWarp.Decode(bytes).Encode(),
        OtBuildingEffect => ExportBuildingEffect.Decode(bytes).Encode(),
        OtCluster => ExportCluster.Decode(bytes).Encode(),
        _ => throw new ArgumentException($"no EXPORT re-encoder for objecttype {objectType}"),
    };

    // ── samples: a typical object, a minimal one and a maximal one ───────────

    private sealed record Sample(int ObjectType, string Role, byte[] Bytes);

    private static readonly Vector3 Origin = default;
    private static readonly Vector3 P0 = new(1200.5f, -340.25f, 55.75f);
    private static readonly Vector3 PosA = new(10.5f, -20.25f, 30.75f);
    private static readonly Vector3 PosB = new(-7.5f, 12.25f, -0.5f);
    private static readonly float[] Position = { 100.5f, -200.25f, 300f };
    private static readonly float[] Up = { 0f, 1f, 0f };
    private static readonly float[] Forward = { 1f, 0f, 0f };
    private static readonly float[] Rotation = { 0f, 0f, 0f, 1f };
    private static readonly float[] Tilt = { 0.5f, -0.25f, 0.125f, 0.75f };

    private static byte[] StationTypical() => new ExportStation
    {
        Station = new DataStationIGC(
            Position: Position, Up: Up, Forward: Forward, Rotation: Rotation,
            ClusterId: 2, SideId: 1, StationId: 12, StationTypeId: 3,
            BpHull: 240, BpShield: 120, Name: "Garrison"),
    }.Encode();

    private static byte[] StationMinimal() => new ExportStation
    {
        Station = new DataStationIGC(
            Position: [], Up: [], Forward: [], Rotation: [],
            ClusterId: -1, SideId: -1, StationId: -1, StationTypeId: -1,
            BpHull: 0, BpShield: 0, Name: ""),
    }.Encode();

    private static byte[] StationMaximal() => new ExportStation
    {
        Station = new DataStationIGC(
            Position: Position, Up: Up, Forward: Forward, Rotation: Tilt,
            ClusterId: 32767, SideId: 2, StationId: 300, StationTypeId: 400,
            BpHull: 240, BpShield: 240, Name: "STATIONNAME25CHARSXXXXXXXXX"),
    }.Encode();

    private static byte[] MineTypical() => new ExportMine
    {
        Mine = new DataMineExport(
            P0: P0, Time0: 0x0010_0000, MineId: 5, ExportF: true, ClusterId: 2,
            MinetypeId: 7, LauncherId: 42, SideId: 1, Fraction: 240, CreateNow: true),
    }.Encode();

    private static byte[] MineMinimal() => new ExportMine
    {
        Mine = new DataMineExport(
            P0: Origin, Time0: 0, MineId: 1, ExportF: false, ClusterId: 0,
            MinetypeId: 0, LauncherId: -1, SideId: -1, Fraction: 0, CreateNow: false),
    }.Encode();

    private static byte[] MineMaximal() => new ExportMine
    {
        Mine = new DataMineExport(
            P0: new Vector3(-74560.5f, 74560.5f, -1.25f), Time0: uint.MaxValue,
            MineId: 32767, ExportF: true, ClusterId: 32767, MinetypeId: 32767,
            LauncherId: 32767, SideId: 32767, Fraction: 240, CreateNow: true),
    }.Encode();

    private static byte[] ProbeTypical() => new ExportProbe
    {
        Probe = new DataProbeExport(
            P0: P0, Time0: 0x0010_0000, ProbeId: 6, ExportF: true, ProbetypeId: 8,
            SideId: 1, ClusterId: 2, ShipId: 42, OtTarget: -1, OidTarget: -1,
            CreateNow: true),
    }.Encode();

    private static byte[] ProbeMinimal() => new ExportProbe
    {
        Probe = new DataProbeExport(
            P0: Origin, Time0: 0, ProbeId: 1, ExportF: false, ProbetypeId: 0,
            SideId: -1, ClusterId: -1, ShipId: -1, OtTarget: -1, OidTarget: -1,
            CreateNow: false),
    }.Encode();

    private static byte[] ProbeMaximal() => new ExportProbe
    {
        Probe = new DataProbeExport(
            P0: new Vector3(74560.5f, -74560.5f, 0.5f), Time0: uint.MaxValue,
            ProbeId: 32767, ExportF: true, ProbetypeId: 32767, SideId: 32767,
            ClusterId: 32767, ShipId: 32767, OtTarget: 13, OidTarget: 32767,
            CreateNow: true),
    }.Encode();

    private static byte[] AsteroidTypical() => new ExportAsteroid
    {
        Asteroid = new DataAsteroidIGC(
            Signature: 1.5f, Position: Position, Up: Up, Forward: Forward, Rotation: Rotation,
            Ore: 150.5f, OreMax: 200f, AabmCapabilities: 0x0B, AsteroidId: 77,
            HitPoints: 1200f, Radius: 60, ModelName: "roid.mdl", TextureName: "roidtex",
            IconName: "roidicon", ClusterId: 2, Name: "He3 Rock", Fraction: 240),
    }.Encode();

    private static byte[] AsteroidMinimal() => new ExportAsteroid
    {
        Asteroid = new DataAsteroidIGC(
            Signature: 0f, Position: [], Up: [], Forward: [], Rotation: [],
            Ore: 0f, OreMax: 0f, AabmCapabilities: 0, AsteroidId: -1, HitPoints: 0f,
            Radius: 0, ModelName: "", TextureName: "", IconName: "", ClusterId: -1,
            Name: "", Fraction: 0),
    }.Encode();

    private static byte[] AsteroidMaximal() => new ExportAsteroid
    {
        Asteroid = new DataAsteroidIGC(
            Signature: 3.25f, Position: Position, Up: Up, Forward: Forward, Rotation: Tilt,
            Ore: 32767f, OreMax: 32767f, AabmCapabilities: 32767, AsteroidId: 32767,
            HitPoints: 32767f, Radius: 32767, ModelName: "MODELNAME13CH",
            TextureName: "TEXTURENAME13", IconName: "ICONNAME13CHA",
            ClusterId: 32767, Name: "ASTEROIDNAME25CHARACTERSX", Fraction: 255),
    }.Encode();

    private static byte[] WarpTypical() => new ExportWarp
    {
        Warp = new DataWarpIGC(
            WarpId: 5, DestinationId: 9, Radius: 100, TextureName: "warptex",
            IconName: "warpicon", Name: "Aleph", Position: Position, Forward: Forward,
            Rotation: Rotation, Signature: 1.25f, ClusterId: 2),
    }.Encode();

    private static byte[] WarpMinimal() => new ExportWarp
    {
        Warp = new DataWarpIGC(
            WarpId: -1, DestinationId: -1, Radius: 0, TextureName: "", IconName: "",
            Name: "", Position: [], Forward: [], Rotation: [], Signature: 0f,
            ClusterId: -1),
    }.Encode();

    private static byte[] WarpMaximal() => new ExportWarp
    {
        Warp = new DataWarpIGC(
            WarpId: 32767, DestinationId: -32768, Radius: 32767,
            TextureName: "TEXTURENAME13", IconName: "ICONNAME13CHA", Name: "WARPNAME25CHARACTERSXXXXX",
            Position: Position, Forward: Forward, Rotation: Tilt, Signature: 9.5f,
            ClusterId: 32767),
    }.Encode();

    private static byte[] BuildingEffectTypical() => new ExportBuildingEffect
    {
        Effect = new DataBuildingEffectExport(
            TimeStart: 0x0020_0000, RadiusAsteroid: 60f, RadiusStation: 90f,
            PositionStart: PosA, PositionStop: PosB, ClusterId: 2, AsteroidId: 77,
            ColorR: 50f / 255f, ColorG: 28f / 255f, ColorB: 146f / 255f, ColorA: 1f),
    }.Encode();

    private static byte[] BuildingEffectMinimal() => new ExportBuildingEffect
    {
        Effect = new DataBuildingEffectExport(
            TimeStart: 0, RadiusAsteroid: 0f, RadiusStation: 0f, PositionStart: Origin,
            PositionStop: Origin, ClusterId: -1, AsteroidId: -1,
            ColorR: 0f, ColorG: 0f, ColorB: 0f, ColorA: 0f),
    }.Encode();

    private static byte[] BuildingEffectMaximal() => new ExportBuildingEffect
    {
        Effect = new DataBuildingEffectExport(
            TimeStart: uint.MaxValue, RadiusAsteroid: 32767f, RadiusStation: 32767f,
            PositionStart: new Vector3(-74560.5f, 74560.5f, 0f),
            PositionStop: new Vector3(74560.5f, -74560.5f, 1f), ClusterId: 32767,
            AsteroidId: 32767, ColorR: 1f, ColorG: 1f, ColorB: 1f, ColorA: 1f),
    }.Encode();

    private static byte[] ClusterTypical() => new ExportCluster
    {
        Cluster = new DataClusterIGC(
            StarSeed: 123456, LightDirection: Forward, LightColor: 0xFFAABBCC,
            ScreenX: 0.5f, ScreenY: -0.25f, ClusterId: 2, Debris: 3, Stars: 4,
            Name: "Sector Two", PosterName: "poster01", PlanetName: "planet01",
            PlanetSinLatitude: 128, PlanetLongitude: 64, PlanetRadius: 200,
            Active: true, HomeSector: true),
    }.Encode();

    private static byte[] ClusterMinimal() => new ExportCluster
    {
        Cluster = new DataClusterIGC(
            StarSeed: 0, LightDirection: [], LightColor: 0, ScreenX: 0f, ScreenY: 0f,
            ClusterId: -1, Debris: 0, Stars: 0, Name: "", PosterName: "", PlanetName: "",
            PlanetSinLatitude: 0, PlanetLongitude: 0, PlanetRadius: 0,
            Active: false, HomeSector: false),
    }.Encode();

    private static byte[] ClusterMaximal() => new ExportCluster
    {
        Cluster = new DataClusterIGC(
            StarSeed: uint.MaxValue, LightDirection: Tilt, LightColor: uint.MaxValue,
            ScreenX: 32767f, ScreenY: -32768f, ClusterId: 32767, Debris: 32767, Stars: 32767,
            Name: "CLUSTERNAME25CHARACTERSXXX", PosterName: "POSTERNAME13",
            PlanetName: "PLANETNAME13C", PlanetSinLatitude: 255, PlanetLongitude: 255,
            PlanetRadius: 255, Active: true, HomeSector: true),
    }.Encode();

    private static byte[] ShipTypical() => new ExportShip
    {
        CharacterName = "Scout",
        HullId = 3,
        ShipId = 42,
        SideId = 1,
        Parts = [new PartData(100, 1, 0), new PartData(101, 1, 1)],
    }.Encode();

    private static byte[] ShipMinimal() => new ExportShip
    {
        CharacterName = "",
        HullId = 0,
        ShipId = 1,
        SideId = -1,
    }.Encode();

    private static byte[] ShipMaximal() => new ExportShip
    {
        CharacterName = "PILOTNAME24CHARACTERSXXX",
        HullId = 32767,
        ShipId = -32768,
        SideId = 32767,
        Parts = Enumerable.Range(0, byte.MaxValue)
            .Select(i => new PartData((short)i, 1, (byte)(i % 4)))
            .ToArray(),
    }.Encode();

    private static IEnumerable<Sample> Samples()
    {
        yield return new(OtShip, "typical", ShipTypical());
        yield return new(OtShip, "minimal", ShipMinimal());
        yield return new(OtShip, "maximal", ShipMaximal());
        yield return new(OtStation, "typical", StationTypical());
        yield return new(OtStation, "minimal", StationMinimal());
        yield return new(OtStation, "maximal", StationMaximal());
        yield return new(OtMine, "typical", MineTypical());
        yield return new(OtMine, "minimal", MineMinimal());
        yield return new(OtMine, "maximal", MineMaximal());
        yield return new(OtProbe, "typical", ProbeTypical());
        yield return new(OtProbe, "minimal", ProbeMinimal());
        yield return new(OtProbe, "maximal", ProbeMaximal());
        yield return new(OtAsteroid, "typical", AsteroidTypical());
        yield return new(OtAsteroid, "minimal", AsteroidMinimal());
        yield return new(OtAsteroid, "maximal", AsteroidMaximal());
        yield return new(OtWarp, "typical", WarpTypical());
        yield return new(OtWarp, "minimal", WarpMinimal());
        yield return new(OtWarp, "maximal", WarpMaximal());
        yield return new(OtBuildingEffect, "typical", BuildingEffectTypical());
        yield return new(OtBuildingEffect, "minimal", BuildingEffectMinimal());
        yield return new(OtBuildingEffect, "maximal", BuildingEffectMaximal());
        yield return new(OtCluster, "typical", ClusterTypical());
        yield return new(OtCluster, "minimal", ClusterMinimal());
        yield return new(OtCluster, "maximal", ClusterMaximal());
    }

    // ── rows ─────────────────────────────────────────────────────────────────

    private static byte[] Patch(byte[] bytes, int offset, uint value)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    private static byte[] Patch16(byte[] bytes, int offset, ushort value)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    private static byte[] Patch8(byte[] bytes, int offset, byte value)
    {
        var copy = (byte[])bytes.Clone();
        copy[offset] = value;
        return copy;
    }

    /// <summary>One decode/encode row through the row's own subtype codec
    /// (<paramref name="dispatch"/> false) or through the C# consumers'
    /// <c>objecttype</c> dispatch (<paramref name="dispatch"/> true).</summary>
    private static object? Row(string name, int objectType, byte[] bytes, bool dispatch = false)
    {
        var row = new Dictionary<string, object?>
        {
            ["case"] = name,
            ["subtype"] = SubtypeOf(objectType),
            ["objectType"] = objectType,
            ["dispatch"] = dispatch,
            ["length"] = bytes.Length,
            ["hex"] = Hex(bytes),
        };
        if (dispatch)
        {
            int dispatched = bytes.Length < 12 ? int.MinValue : BitConverter.ToInt32(bytes.AsSpan(8, 4));
            row["dispatched_object_type"] = dispatched;
            if (dispatched is not (OtShip or OtStation or OtMine or OtProbe or OtAsteroid or OtWarp
                or OtBuildingEffect or OtCluster))
            {
                row["outcome"] = "ignored";
                row["note"] = bytes.Length < 12
                    ? "fewer than 12 bytes: no objecttype to read, C# consumers skip it"
                    : $"objecttype={dispatched} is not one of the eight C# subtypes; consumers skip it";
                return row;
            }
            objectType = dispatched;
            row["subtype"] = SubtypeOf(objectType);
        }
        try
        {
            row["values"] = Values(objectType, bytes);
            byte[] reencoded = Reencode(objectType, bytes);
            row["outcome"] = "accept";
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

    private static Dictionary<string, object?> Entry(int objectType, string subtype, int payloadSize,
        int fixedSize, string csharp, string native) => new()
    {
        ["objectType"] = objectType,
        ["subtype"] = subtype,
        ["payloadSize"] = payloadSize,
        ["fixedSize"] = fixedSize,
        ["csharp"] = csharp,
        ["native"] = native,
    };

    public static Dictionary<string, object?> Build()
    {
        var rows = new List<object?>();
        var messages = new List<object?>();
        var samples = Samples().ToArray();

        foreach (var sample in samples)
        {
            string tag = $"{sample.ObjectType:D2}-{SubtypeOf(sample.ObjectType).ToLowerInvariant().Replace("ot_", "")}";
            if (sample.Role == "typical")
            {
                messages.Add(new Dictionary<string, object?>
                {
                    ["subtype"] = SubtypeOf(sample.ObjectType),
                    ["objectType"] = sample.ObjectType,
                    ["payloadSize"] = sample.Bytes.Length - 12,
                    ["length"] = sample.Bytes.Length,
                    ["hex"] = Hex(sample.Bytes),
                    ["sha256"] = Hash(sample.Bytes),
                });
            }
            string role = sample.Role;
            rows.Add(Row($"{tag}-{role}", sample.ObjectType, sample.Bytes));
            if (role != "typical") continue;

            // Envelope controls: one byte short, wrong fmid, wrong cbmsg, a var
            // offset past the buffer, a var length past the buffer and a
            // shape-valid-but-out-of-range ship tail length.
            rows.Add(Row($"{tag}-truncated", sample.ObjectType,
                sample.Bytes[..(FixedSizeOf(sample.ObjectType) - 1)]));
            rows.Add(Row($"{tag}-wrong-fmid", sample.ObjectType, Patch16(sample.Bytes, 2, 35)));
            rows.Add(Row($"{tag}-wrong-cbmsg", sample.ObjectType, Patch16(sample.Bytes, 0, 0)));
            rows.Add(Row($"{tag}-bad-var-ib", sample.ObjectType, Patch16(sample.Bytes, 4, 0xFF00)));
            rows.Add(Row($"{tag}-bad-var-cb", sample.ObjectType, Patch16(sample.Bytes, 6, 0xFFFF)));
            rows.Add(Row($"{tag}-bad-payload-length", sample.ObjectType,
                Patch16(sample.Bytes, 6, (ushort)(sample.Bytes.Length - 12 - 4))));
            if (sample.ObjectType == OtShip)
                rows.Add(Row($"{tag}-bad-var-length", sample.ObjectType,
                    Patch16(sample.Bytes, 6, (ushort)(sample.Bytes.Length - 12 + 5))));

            // The shipped codec called directly with a foreign objecttype: this
            // is where the codec's own `objecttype=` refusal message lives.
            int foreign = sample.ObjectType == OtStation ? OtCluster : OtStation;
            rows.Add(Row($"{tag}-codec-objecttype", sample.ObjectType,
                Patch(sample.Bytes, 8, (uint)foreign)));

            // The consumers' dispatch on a foreign objecttype: the message is
            // accepted by the dispatcher only if the OTHER codec accepts it.
            int dispatched = sample.ObjectType == OtStation ? OtCluster : OtStation;
            rows.Add(Row($"{tag}-dispatch-objecttype", dispatched,
                Patch(sample.Bytes, 8, (uint)dispatched), dispatch: true));
        }

        // One flipped field bit per subtype: the decode still accepts, the
        // re-encode differs at exactly that field (round_trip_equal = false),
        // and the Rust side names it with `describe_difference`.
        foreach (var (objectType, field, offset) in FlippedFields())
        {
            byte[] bytes = samples.Single(s => s.ObjectType == objectType && s.Role == "typical").Bytes;
            rows.Add(Row($"{(objectType):D2}-{SubtypeOf(objectType).ToLowerInvariant().Replace("ot_", "")}-flipped-{field}",
                objectType, Patch8(bytes, offset, (byte)(bytes[offset] ^ 0x01))));
        }

        // A payload length that matches no subtype at all, and the two shapes
        // the C# consumers skip without refusing.
        byte[] ship = ShipTypical();
        rows.Add(Row("00-ship-payload-shape", OtShip, Patch16(ship, 6, 88)));
        rows.Add(Row("00-ship-parts-offset", OtShip,
            Patch8(Patch8(ship, 12 + 4, 50), 12 + 5, 0)));
        rows.Add(Row("00-ship-nparts-disagree", OtShip, Patch8(ship, 12 + 35, 3)));
        rows.Add(Row("00-ship-pilot-type", OtShip, Patch8(ship, 12 + 38, 11)));
        rows.Add(Row("26-unknown-object-type", OtStation, Patch(StationTypical(), 8, 99), dispatch: true));
        rows.Add(Row("26-short-message", OtStation, StationTypical()[..8], dispatch: true));

        var catalog = new object?[]
        {
            Entry(OtShip, "OT_ship", 52, 64, "src/Allegiance.Core/Wire/ExportShip.cs",
                "src/Igc/igc.h:1965 (DataShipIGC), src/Igc/igc.h:1674-1679 (PartData)"),
            Entry(OtStation, "OT_station", 88, 100, "src/Allegiance.Core/Wire/ExportStation.cs",
                "src/Igc/igc.h:2634 (DataStationIGC)"),
            Entry(OtMine, "OT_mine", 32, 44, "src/Allegiance.Core/Wire/ExportMine.cs",
                "src/Igc/igc.h:2549-2572 (DataMineExport)"),
            Entry(OtProbe, "OT_probe", 36, 48, "src/Allegiance.Core/Wire/ExportProbe.cs",
                "src/Igc/igc.h:2598-2623 (DataProbeExport)"),
            Entry(OtAsteroid, "OT_asteroid", 144, 156, "src/Allegiance.Core/Wire/ExportAsteroid.cs",
                "src/Igc/igc.h:1891 (DataAsteroidIGC)"),
            Entry(OtWarp, "OT_warp", 108, 120, "src/Allegiance.Core/Wire/ExportWarp.cs",
                "src/Igc/igc.h:2506 (DataWarpIGC)"),
            Entry(OtBuildingEffect, "OT_buildingEffect", 56, 68,
                "src/Allegiance.Core/Wire/ExportBuildingEffect.cs",
                "src/Igc/igc.h:2574-2596 (DataBuildingEffectExport)"),
            Entry(OtCluster, "OT_cluster", 92, 104, "src/Allegiance.Core/Wire/ExportCluster.cs",
                "src/Igc/igc.h:1733 (DataClusterIGC)"),
        };

        return new Dictionary<string, object?>
        {
            ["schema"] = "rs-export-26-sheet/1",
            ["fmid"] = 26,
            ["dispatch"] = "objecttype = int32 at message offset 8 (ConnectionSession.cs:1716-1744, Bot.cs:2311-2336); <12 bytes or an unknown objecttype is skipped",
            ["catalog"] = catalog,
            ["messages"] = messages,
            ["decode"] = rows,
        };
    }

    /// <summary>The C# `Export*::FixedSize` (minimum message length).</summary>
    private static int FixedSizeOf(int objectType) => objectType switch
    {
        OtShip => ExportShip.FixedSize,
        OtStation => ExportStation.FixedSize,
        OtMine => ExportMine.FixedSize,
        OtProbe => ExportProbe.FixedSize,
        OtAsteroid => ExportAsteroid.FixedSize,
        OtWarp => ExportWarp.FixedSize,
        OtBuildingEffect => ExportBuildingEffect.FixedSize,
        OtCluster => ExportCluster.FixedSize,
        _ => throw new ArgumentException($"no EXPORT fixed size for {objectType}"),
    };

    /// <summary>One flipped-bit control per subtype: (objecttype, field name,
    /// message offset of the field's first byte).</summary>
    private static IEnumerable<(int ObjectType, string Field, int Offset)> FlippedFields() =>
    [
        (OtShip, "hull_id", 12 + 6),
        (OtStation, "cluster_id", 12 + 52),
        (OtMine, "time0", 12 + 12),
        (OtProbe, "probe_id", 12 + 16),
        (OtAsteroid, "asteroid_id", 12 + 66),
        (OtWarp, "warp_id", 12 + 0),
        (OtBuildingEffect, "time_start", 12 + 0),
        (OtCluster, "star_seed", 12 + 0),
    ];

    /// <summary>RS-H11 performance rows: ExportShip and ExportStation, measured
    /// exactly like the RS-H08/RS-H09/RS-H10 rows.</summary>
    public static void Bench(int iterations, List<object?> rows)
    {
        byte[] shipBytes = ShipTypical();
        var ship = ExportShip.Decode(shipBytes);
        byte[] stationBytes = StationTypical();
        var station = ExportStation.Decode(stationBytes);
        Program.Measure("EXPORT/OT_ship", iterations, () => ship.Encode(),
            () => ExportShip.Decode(shipBytes), rows);
        Program.Measure("EXPORT/OT_station", iterations, () => station.Encode(),
            () => ExportStation.Decode(stationBytes), rows);
    }
}
