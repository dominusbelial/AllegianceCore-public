using System.Buffers.Binary;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.StaticCoreText;

namespace Allegiance.Tools.CoreCheck;

/// <summary>A core on disk, read with the game's own loader: an .igc file or a folder of text tables.</summary>
public sealed class CoreSource
{
    public required IgcFile File { get; init; }
    /// <summary>The text folder, or null for an .igc file.</summary>
    public string? Folder { get; init; }
    public string? IgnoredBecause { get; init; }

    /// <exception cref="InvalidDataException">Nothing in it can be read.</exception>
    public static CoreSource Open(string path, CoreTextProblems? problems = null)
    {
        if (Directory.Exists(path))
        {
            string folder = Path.TrimEndingDirectorySeparator(path);
            // The game takes the binary when both exist (missionigc.cpp:2399-2406, 2637; StaticCoreCache.Load).
            string binary = folder + ".igc";
            return new()
            {
                File = StaticCoreCache.ImportText(folder, problems), Folder = folder,
                IgnoredBecause = System.IO.File.Exists(binary) ? Path.GetFileName(binary) : null,
            };
        }
        string file = System.IO.File.Exists(path) ? path : path + ".igc";
        if (!System.IO.File.Exists(file)) throw new InvalidDataException($"there is no core file or core folder called '{path}'");
        var igc = IgcReader.ParseFile(file);
        if (igc.Wrapper != IgcWrapper.VersionAndDataSize)
            throw new InvalidDataException("this is a map, not a core");
        return new() { File = igc };
    }

    public static IgcFile With(IgcFile file, IEnumerable<IgcRecord> records) => new()
    {
        Wrapper = file.Wrapper, Version = file.Version, BodyLength = file.BodyLength, BytesConsumed = file.BytesConsumed,
        Body = file.Body, Records = records.ToList(),
    };

    /// <summary>Size native demands for this record, or 0 for a type or part kind that has no size.</summary>
    public static int WantedSize(IgcObjectType type, ReadOnlySpan<byte> b) => type switch
    {
        IgcObjectType.Constants => DataConstantsIGC.Size,
        IgcObjectType.ProjectileType => DataProjectileTypeIGC.Size,
        IgcObjectType.MissileType => DataMissileTypeIGC.Size,
        IgcObjectType.MineType => DataMineTypeIGC.Size,
        IgcObjectType.ProbeType => DataProbeTypeIGC.Size,
        IgcObjectType.ChaffType => DataChaffTypeIGC.Size,
        IgcObjectType.Civilization => DataCivilizationIGC.Size,
        IgcObjectType.StationType => DataStationTypeIGC.Size,
        IgcObjectType.Development => DataDevelopmentIGC.Size,
        IgcObjectType.DroneType => DataDroneTypeIGC.Size,
        IgcObjectType.HullType => DataHullTypeIGC.Size + (b.Length > 450 ? b[450] * DataHullTypeIGC.HardpointStride : 0),
        IgcObjectType.TreasureSet => DataTreasureSetIGC.HeadSize + (b.Length >= 30
            ? 4 * Math.Max(0, (int)BinaryPrimitives.ReadInt16LittleEndian(b[28..])) : 0),
        IgcObjectType.PartType when b.Length == DataLauncherTypeIGC.Size => b.Length,
        IgcObjectType.PartType when b.Length < DataPartTypeIGC.Size => 0,
        IgcObjectType.PartType => (EquipmentType)Bin.I16(b, 376) switch
        {
            EquipmentType.Weapon => DataPartTypeIGC.Weapon.PayloadSize,
            EquipmentType.Shield => DataPartTypeIGC.Shield.PayloadSize,
            EquipmentType.Cloak => DataPartTypeIGC.Cloak.PayloadSize,
            EquipmentType.Afterburner => DataPartTypeIGC.Afterburner.PayloadSize,
            EquipmentType.Pack => DataPartTypeIGC.Pack.PayloadSize,
            _ => 0,
        },
        _ => 0,
    };
}
