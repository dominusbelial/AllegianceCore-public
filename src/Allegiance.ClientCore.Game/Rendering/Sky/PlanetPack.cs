using System.Buffers.Binary;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>SK3B — one map of a planet pack: a cube map of six faces (px nx py ny pz nz), or one flat picture (Shatter's ring). Each face
/// has all its mip levels.</summary>
/// <param name="Bc">4, 5 or 7 for BC4, BC5, BC7 with sRGB colour; 0 for 16 bits per texel.</param>
public sealed record PlanetMap(string Name, int Width, int Height, int Faces, int Bc, byte[] Data)
{
    public const int Header = 148;
    public int Levels => int.Log2(Math.Max(Width, Height)) + 1;
    /// <summary>Bytes in one row of blocks (or of texels) of a level, and how many rows it has.</summary>
    public (int Row, int Rows) Shape(int level) => Shape(Math.Max(1, Width >> level), Math.Max(1, Height >> level), Bc);
    internal static (int Row, int Rows) Shape(int width, int height, int bc)
        => bc == 0 ? (width * 2, height) : ((width + 3) / 4 * (bc == 4 ? 8 : 16), (height + 3) / 4);
}

/// <summary>
/// SK3B — finds and reads the private planet art: <c>planets/&lt;world&gt;/*.dds</c> in the remodel pack, made by
/// <c>tools/planet-pack/make_pack.py</c>. Every file is checked before a byte of it reaches the graphics card.
/// </summary>
public static class PlanetPack
{
    internal static readonly string[] Maps = ["color", "height", "mask", "cloud", "thin", "flow", "rough", "ring"];

    /// <summary>Which of <see cref="Maps"/> a world has.</summary>
    internal static bool Has(PlanetWorld world, int map) => map switch
    {
        0 or 1 => true,
        2 or 3 => world != PlanetWorld.Shatter,   // it does not glow and has no air
        4 => world is not (PlanetWorld.Ember or PlanetWorld.Shatter),
        5 => world == PlanetWorld.Tempest,
        6 => world is PlanetWorld.Rust or PlanetWorld.Shatter,
        _ => world == PlanetWorld.Shatter,
    };

    /// <summary>The remodel pack's planets (full size) before the ones that come with the game (half size, in <c>planets</c> beside it).</summary>
    public static string? Find(string? remodelRoot, string? game = null)
        => new[] { remodelRoot, game }.Where(root => root is not null).Select(root => Path.Combine(root!, "planets")).FirstOrDefault(Directory.Exists);

    /// <summary>All maps of a world. A map that the world does not have is null.</summary>
    /// <exception cref="InvalidDataException">A file is missing, cut off or of another kind.</exception>
    public static PlanetMap?[] Read(string pack, PlanetWorld world, CancellationToken stop = default)
    {
        string folder = Path.Combine(pack, PlanetNumbers.Of(world).Folder);
        var maps = new PlanetMap?[Maps.Length];
        for (int i = 0; i < maps.Length; i++)
        {
            stop.ThrowIfCancellationRequested();
            if (!Has(world, i)) continue;
            string path = Path.Combine(folder, Maps[i] + ".dds");
            if (!File.Exists(path)) throw new InvalidDataException($"{Maps[i]}.dds is missing");
            maps[i] = Check(Maps[i], File.ReadAllBytes(path));
        }
        return maps;
    }

    /// <summary>BR1 — where a map lies below a page's Content/. </summary>
    internal static string PagePath(PlanetWorld world, int map) => $"planets/{PlanetNumbers.Of(world).Folder}/{Maps[map]}.dds";

    /// <summary>BR1 — a page has one thread: the next map of a world that is not in <paramref name="maps"/> yet, one for each call. False
    /// while files are missing or maps are left. The page lets go of each file.</summary>
    internal static bool ReadNext(PlanetWorld world, PlanetMap?[] maps)
    {
        bool here = true;
        for (int i = 0; i < maps.Length; i++) if (Has(world, i) && maps[i] is null) here &= ContentFiles.Here(PagePath(world, i));
        if (!here) return false;
        for (int i = 0; i < maps.Length; i++)
        {
            if (!Has(world, i) || maps[i] is not null) continue;
            using (var file = ContentFiles.Open("Content/" + PagePath(world, i)))
            {
                var bytes = new byte[file.Length];
                file.ReadExactly(bytes);
                maps[i] = Check(Maps[i], bytes);
            }
            ContentFiles.LetGo(PagePath(world, i));
            return false;
        }
        return true;
    }

    internal static PlanetMap Check(string name, byte[] file)
    {
        int At(int offset) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset));
        if (file.Length < PlanetMap.Header || At(0) != 0x20534444 || At(84) != 0x30315844) throw new InvalidDataException($"{name}.dds is not a DX10 DDS file");
        int width = At(16), height = At(12), bc = At(128) switch { 99 => 7, 83 => 5, 80 => 4, 56 => 0, _ => -1 };
        int wanted = name switch { "color" => 7, "mask" or "cloud" or "flow" or "ring" => 5, _ => 4 };
        if (bc != wanted && !(name == "height" && bc == 0)) throw new InvalidDataException($"{name}.dds has format {At(128)}");
        bool ring = name == "ring", cube = (At(136) & 4) != 0;
        if (width is < 4 or > 8192 || height is < 4 or > 4096 || !int.IsPow2(width) || !int.IsPow2(height) || ring == cube || !ring && width != height
            || At(28) != int.Log2(Math.Max(width, height)) + 1)
            throw new InvalidDataException($"{name}.dds is not a {(ring ? "picture" : "cube map")} with all mip levels");
        var map = new PlanetMap(name, width, height, ring ? 1 : 6, bc, file);
        long face = 0;
        for (int level = 0; level < map.Levels; level++) { var (row, rows) = map.Shape(level); face += row * rows; }
        if (file.Length != PlanetMap.Header + map.Faces * face) throw new InvalidDataException($"{name}.dds has {file.Length} bytes instead of {PlanetMap.Header + map.Faces * face}");
        return map;
    }
}
