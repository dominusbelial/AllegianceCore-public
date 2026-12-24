using System.Buffers.Binary;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>SK3B — one cube map of a planet pack: six faces (px nx py ny pz nz), each with all its mip levels.</summary>
/// <param name="Bc">4, 5 or 7 for BC4, BC5, BC7 with sRGB colour; 0 for 16 bits per texel.</param>
public sealed record PlanetMap(string Name, int Size, int Bc, byte[] Data)
{
    public const int Header = 148;
    public int Levels => int.Log2(Size) + 1;
    /// <summary>Bytes in one row of blocks (or of texels) of a level, and how many rows it has.</summary>
    public (int Row, int Rows) Shape(int level) => Shape(Size >> level, Bc);
    internal static (int Row, int Rows) Shape(int side, int bc)
        => bc == 0 ? (side * 2, side) : (Math.Max(1, (side + 3) / 4) * (bc == 4 ? 8 : 16), Math.Max(1, (side + 3) / 4));
}

/// <summary>
/// SK3B — finds and reads the private planet art: <c>planets/&lt;world&gt;/*.dds</c> in the remodel pack, made by
/// <c>tools/planet-pack/make_pack.py</c>. Every file is checked before a byte of it reaches the graphics card.
/// </summary>
public static class PlanetPack
{
    /// <summary>In the order of the shader's textures.</summary>
    internal static readonly string[] Maps = ["color", "height", "mask", "cloud", "thin", "flow"];

    public static string? Find(string? remodelRoot)
        => remodelRoot is not null && Path.Combine(remodelRoot, "planets") is var folder && Directory.Exists(folder) ? folder : null;

    /// <summary>All maps of a world. A map that the world does not have is null.</summary>
    /// <exception cref="InvalidDataException">A file is missing, cut off or of another kind.</exception>
    public static PlanetMap?[] Read(string pack, PlanetWorld world, CancellationToken stop = default)
    {
        string folder = Path.Combine(pack, PlanetNumbers.Of(world).Folder);
        var maps = new PlanetMap?[Maps.Length];
        for (int i = 0; i < maps.Length; i++)
        {
            stop.ThrowIfCancellationRequested();
            bool has = i < 4 || (i == 4 && world != PlanetWorld.Ember) || (i == 5 && world == PlanetWorld.Tempest);
            if (!has) continue;
            string path = Path.Combine(folder, Maps[i] + ".dds");
            if (!File.Exists(path)) throw new InvalidDataException($"{Maps[i]}.dds is missing");
            maps[i] = Check(Maps[i], File.ReadAllBytes(path));
        }
        return maps;
    }

    internal static PlanetMap Check(string name, byte[] file)
    {
        int At(int offset) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset));
        if (file.Length < PlanetMap.Header || At(0) != 0x20534444 || At(84) != 0x30315844) throw new InvalidDataException($"{name}.dds is not a DX10 DDS file");
        int size = At(16), bc = At(128) switch { 99 => 7, 83 => 5, 80 => 4, 56 => 0, _ => -1 };
        int wanted = name switch { "color" => 7, "mask" or "cloud" or "flow" => 5, _ => 4 };
        if (bc != wanted && !(name == "height" && bc == 0)) throw new InvalidDataException($"{name}.dds has format {At(128)}");
        if (size is < 4 or > 4096 || !int.IsPow2(size) || At(12) != size || At(28) != int.Log2(size) + 1 || (At(136) & 4) == 0)
            throw new InvalidDataException($"{name}.dds is not a cube map with all mip levels");
        long face = 0;
        for (int side = size; side > 0; side /= 2) { var (row, rows) = PlanetMap.Shape(side, bc); face += row * rows; }
        if (file.Length != PlanetMap.Header + 6 * face) throw new InvalidDataException($"{name}.dds has {file.Length} bytes instead of {PlanetMap.Header + 6 * face}");
        return new(name, size, bc, file);
    }
}
