using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Update.Remodel;

namespace Allegiance.Update.Tests;

/// <summary>RP2 — the working pack becomes the folder that is published: smaller textures, no links, the same meshes, and still a pack the game accepts.</summary>
public sealed class RemodelPackCookerTests : IDisposable
{
    private static readonly (string Map, int Format, int Block)[] Maps = [("basecolor", 99, 16), ("normal", 83, 16), ("metallic", 80, 8), ("roughness", 80, 8), ("emission", 99, 16)];
    private readonly string _folder = Directory.CreateTempSubdirectory("remodel-cook-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>A DDS file whose blocks are filled with the number of their mip level.</summary>
    private static byte[] Dds(int size, int format, int block)
    {
        var bytes = new List<byte>(new byte[148]);
        int mips = 0;
        for (int side = size; side > 0; side /= 2, mips++) bytes.AddRange(Enumerable.Repeat((byte)mips, (side + 3) / 4 * ((side + 3) / 4) * block));
        byte[] dds = [.. bytes];
        "DDS "u8.CopyTo(dds); "DX10"u8.CopyTo(dds.AsSpan(84));
        foreach (var (at, value) in new[] { (12, size), (16, size), (28, mips), (128, format) }) BinaryPrimitives.WriteInt32LittleEndian(dds.AsSpan(at), value);
        return dds;
    }

    private static byte[] Picture(int size, ushort colour)
    {
        const int header = 116, at = 72;
        byte[] mdl = new byte[header + size * size * 2];
        int[] head = [size, size, size * 2, 16, 0xF800, 0x7E0, 0x1F];
        for (int i = 0; i < head.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(mdl.AsSpan(at + 4 * i), head[i]);
        for (int i = header; i < mdl.Length; i += 2) BinaryPrimitives.WriteUInt16LittleEndian(mdl.AsSpan(i), colour);
        return mdl;
    }

    private string Pack(int size = 64)
    {
        string pack = Path.Combine(_folder, "pack"), maps = Path.Combine(pack, "hd", "textures", "hullbmp");
        Directory.CreateDirectory(maps); Directory.CreateDirectory(Path.Combine(pack, "planets", "ember"));
        File.WriteAllBytes(Path.Combine(pack, "hull.mdl"), [.. Enumerable.Range(0, 5000).Select(i => (byte)(i * 7))]);
        byte[] picture = Picture(size, 0x8410);
        File.WriteAllBytes(Path.Combine(pack, "hullbmp.mdl"), picture);
        File.WriteAllBytes(Path.Combine(pack, "planets", "ember", "color.dds"), Dds(size, 99, 16));
        foreach (var (map, format, block) in Maps) File.WriteAllBytes(Path.Combine(maps, map + ".dds"), Dds(size, format, block));
        File.WriteAllText(Path.Combine(pack, "hd", "manifest.json"), new JsonObject
        {
            ["schema"] = 3,
            ["textures"] = new JsonObject
            {
                ["hullbmp"] = new JsonObject
                {
                    ["native"] = new JsonObject { ["TextureSha256"] = RemodelPackFormat.Hash(picture) }, ["damageAlpha"] = true,
                    ["maps"] = new JsonObject(Maps.Select(m => KeyValuePair.Create<string, JsonNode?>(m.Map, new JsonObject { ["width"] = size, ["residentBytes"] = 1 }))),
                },
            },
        }.ToJsonString());
        return pack;
    }

    private RemodelPackCookOptions Options(string pack, string output = "out") => new()
    { Folder = pack, Output = Path.Combine(_folder, output), MaxMap = 32, MaxSurfaceMap = 16, MaxPicture = 8 };

    [Fact]
    public void Maps_lose_only_their_largest_sizes_and_the_game_still_accepts_the_set()
    {
        string pack = Pack();
        var cooked = RemodelPackCooker.Cook(Options(pack));
        Assert.Equal((5, 1), (cooked.MapsCut, cooked.PicturesCut));
        string output = Path.Combine(_folder, "out"), maps = Path.Combine(output, "hd", "textures", "hullbmp");
        foreach (var (map, _, block) in Maps)
        {
            int side = block == 8 ? 16 : 32, first = block == 8 ? 2 : 1;
            byte[] before = File.ReadAllBytes(Path.Combine(pack, "hd", "textures", "hullbmp", map + ".dds")), after = File.ReadAllBytes(Path.Combine(maps, map + ".dds"));
            Assert.Equal((side, side, 7 - first), (BitConverter.ToInt32(after, 16), BitConverter.ToInt32(after, 12), BitConverter.ToInt32(after, 28)));
            Assert.Equal(before[^(after.Length - 148)..], after[148..]);
            Assert.Equal((byte)first, after[148]);
        }
        Assert.Equal(File.ReadAllBytes(Path.Combine(pack, "hull.mdl")), File.ReadAllBytes(Path.Combine(output, "hull.mdl")));
        // A planet map is not a ship texture: it stays.
        Assert.Equal(File.ReadAllBytes(Path.Combine(pack, "planets", "ember", "color.dds")), File.ReadAllBytes(Path.Combine(output, "planets", "ember", "color.dds")));

        var material = new HdPack(Path.Combine(output, "hd"), _ => { }).Resolve("hull", "hullbmp", name => File.OpenRead(Path.Combine(output, name)));
        Assert.True(material is { Compressed: true, DamageAlpha: true });
        var about = JsonNode.Parse(File.ReadAllText(Path.Combine(output, "hd", "manifest.json")))!["textures"]!["hullbmp"]!;
        Assert.Equal(16, (int)about["maps"]!["metallic"]!["width"]!);
        Assert.Equal(Maps.Sum(m => new FileInfo(Path.Combine(maps, m.Map + ".dds")).Length - 148), (long)about["residentBytes"]!);
    }

    [Fact]
    public void A_plain_picture_is_halved_with_its_colour_and_header_kept()
    {
        byte[] small = RemodelPackCooker.CutPicture(Picture(64, 0x8410), 16);
        Assert.Equal(Picture(16, 0x8410), small);
        byte[] checker = Picture(8, 0);
        for (int i = 116; i < checker.Length; i += 4) BinaryPrimitives.WriteUInt16LittleEndian(checker.AsSpan(i), 0xFFFF);
        Assert.All(Enumerable.Range(0, 16).Select(i => BitConverter.ToUInt16(RemodelPackCooker.CutPicture(checker, 4), 116 + 2 * i)), p => Assert.Equal(0x8410, p));
        byte[] mesh = new byte[5000];
        Assert.Same(mesh, RemodelPackCooker.CutPicture(mesh, 16));
    }

    [Fact]
    public void Without_sizes_only_links_become_files_and_the_result_can_be_built()
    {
        string pack = Pack();
        if (!OperatingSystem.IsWindows())   // links need special rights there
        {
            File.Move(Path.Combine(pack, "hull.mdl"), Path.Combine(_folder, "elsewhere.mdl"));
            File.CreateSymbolicLink(Path.Combine(pack, "hull.mdl"), Path.Combine(_folder, "elsewhere.mdl"));
            Directory.Move(Path.Combine(pack, "hd", "textures", "hullbmp"), Path.Combine(_folder, "maps"));
            Directory.CreateSymbolicLink(Path.Combine(pack, "hd", "textures", "hullbmp"), Path.Combine(_folder, "maps"));
        }
        string text = Path.Combine(_folder, "LICENSE.txt"), output = Path.Combine(_folder, "full");
        File.WriteAllText(text, "free to use");
        var cooked = RemodelPackCooker.Cook(new() { Folder = pack, Output = output, SkipPlanets = true, Texts = [text] });
        Assert.Equal((cooked.BytesBefore, 0, 0), (cooked.BytesAfter, cooked.MapsCut, cooked.PicturesCut));
        Assert.False(Directory.Exists(Path.Combine(output, "planets")));
        var built = RemodelPackBuilder.Build(new()
        { Folder = output, Output = Path.Combine(_folder, "release"), Kind = RemodelPackKind.Full, Version = "1.0.0", PrivateKeyPem = RemodelPackBench.Key.PrivatePem });
        Assert.Equal(cooked.Files, built.FileCount);
    }

    [Fact]
    public void A_wrong_picture_a_map_nobody_lists_a_broken_map_and_a_full_folder_are_refused()
    {
        string pack = Pack(), maps = Path.Combine(pack, "hd", "textures");
        void Refused(string words, string output) => Assert.Contains(words, Reason(() => RemodelPackCooker.Cook(Options(pack, output))));
        File.WriteAllBytes(Path.Combine(pack, "hullbmp.mdl"), Picture(64, 1));
        Refused("is not the picture", "a");
        Directory.Delete(pack, true); Pack();
        Directory.CreateDirectory(Path.Combine(maps, "otherbmp"));
        File.WriteAllBytes(Path.Combine(maps, "otherbmp", "normal.dds"), Dds(8, 83, 16));
        Refused("is not in hd/manifest.json", "b");
        Directory.Delete(pack, true); Pack();
        File.WriteAllBytes(Path.Combine(maps, "hullbmp", "normal.dds"), Dds(64, 83, 16)[..^9]);
        Refused("length", "c");
        Directory.CreateDirectory(Path.Combine(_folder, "d", "x"));
        Refused("not empty", "d");
        Refused("inside", "pack/out");
    }

    private static string Reason(Action action)
    {
        var error = Record.Exception(action);
        return (error as RemodelPackException ?? (error as AggregateException)?.InnerExceptions.OfType<RemodelPackException>().FirstOrDefault())?.Message ?? "no refusal";
    }

    /// <summary>Two parts that touch, some bytes in front, and a picture that must stay.</summary>
    [Fact]
    public void Rounded_meshes_keep_their_shape_and_parts_that_touch_still_do()
    {
        var random = new Random(5);
        var file = new List<byte>(new byte[52]);
        float[] shared = [12.3456789f, -7.654321f, 3.1415927f];
        for (int part = 0; part < 2; part++)
        {
            file.AddRange(BitConverter.GetBytes(30)); file.AddRange(BitConverter.GetBytes(90));
            for (int i = 0; i < 30; i++)
            {
                float a = random.NextSingle() * 6f, scale = part == 0 ? 100f : 3f;
                float[] v = [random.NextSingle() * scale, random.NextSingle() * scale, random.NextSingle() * scale, random.NextSingle(), random.NextSingle(), MathF.Cos(a), MathF.Sin(a), 0f];
                if (i == 0) shared.CopyTo(v, 0);
                foreach (float one in v) file.AddRange(BitConverter.GetBytes(one));
            }
            for (int i = 0; i < 90; i++) file.AddRange(BitConverter.GetBytes((ushort)random.Next(30)));
        }
        byte[] old = [.. file], now = RemodelPackCooker.RoundMeshes(old);
        Assert.Equal(old.Length, now.Length);
        const int first = 60, second = 60 + 30 * 32 + 180 + 8;
        Assert.Equal(now[first..(first + 12)], now[second..(second + 12)]);
        int changed = 0;
        foreach (int start in new[] { first, second })
        {
            for (int i = 0; i < 240; i++)
            {
                float a = BitConverter.ToSingle(old, start + i * 4), b = BitConverter.ToSingle(now, start + i * 4);
                Assert.True(MathF.Abs(a - b) <= (i % 8 < 3 ? 100f / 65536 : i % 8 < 5 ? 1f / 16384 : 1f / 512) * 1.01f);
                if (a != b) changed++;
            }
            Assert.Equal(old[(start + 960)..(start + 1140)], now[(start + 960)..(start + 1140)]);
        }
        Assert.True(changed > 300);
        byte[] picture = Picture(64, 0x8410);
        Assert.Same(picture, RemodelPackCooker.RoundMeshes(picture));
    }

    /// <summary>One lifepod of the pack has these numbers in front of its mesh. They were taken for a mesh of three points and set to zero, and
    /// the game could not read the model any more.</summary>
    [Fact]
    public void Small_whole_numbers_in_front_of_a_mesh_are_not_taken_for_one()
    {
        const int Points = 30, Front = 11 * 4;
        var file = new List<byte>(new[] { 5, 3, 5, 1, 9, 7, 9, 5, 7, Points, 3 }.SelectMany(BitConverter.GetBytes));
        for (int i = 0; i < Points; i++)
            foreach (float one in new[] { i, 1.2345678f, i * 0.1f, 0.3f, 0f, MathF.Cos(i), MathF.Sin(i), 0f }) file.AddRange(BitConverter.GetBytes(one));
        file.AddRange(new byte[6]);
        byte[] old = [.. file], now = RemodelPackCooker.RoundMeshes(old);
        Assert.Equal(old[..Front], now[..Front]);
        Assert.NotEqual(old[Front..], now[Front..]);
    }
}
