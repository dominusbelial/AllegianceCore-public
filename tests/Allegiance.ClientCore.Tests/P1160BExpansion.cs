using System.Buffers.Binary;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1160b — an artwork folder with an expansion core, made at run time in the temp folder: links to the installed
/// artwork, plus <c>TestExp.igc</c>, which is the stock core with four rows of our own behind it (a race, a fighter,
/// a gun and its shot). The gun is weak on purpose: the damage score alone would never pick it.
/// </summary>
public sealed class P1160BExpansion : IDisposable
{
    internal const string File = "TestExp.igc", RaceName = "Test Hive", Model = "expfig01";
    internal const short Race = 150, Fighter = 1500, Gun = 1010;
    /// <summary>The shot's power. No stock weapon has it, so a hit with it is a hit by this gun.</summary>
    internal const float GunPower = 6.4f;
    private string? _dir;
    internal string Dir => _dir ??= Make();

    internal static byte[] Core(byte[] stock)
    {
        var file = IgcReader.Parse(stock);
        var body = new List<byte>(file.Body.ToArray());
        void Add(IgcObjectType type, Func<byte[], bool> from, Action<byte[]> edit)
        {
            byte[] row = file.Records.Where(r => r.Type == type)
                .Select(r => file.Body.Slice(r.PayloadOffset, r.Size).ToArray()).First(from);
            edit(row);
            byte[] header = new byte[IgcRecord.HeaderSize];
            BinaryPrimitives.WriteInt16LittleEndian(header, (short)type);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(2), row.Length);
            body.AddRange(header);
            body.AddRange(row);
        }
        static short Get(byte[] b, int at) => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(at));
        static void Put(byte[] b, int at, short v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(at), v);
        static void Real(byte[] b, int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at), v);
        static void Text(byte[] b, int at, int size, string v)
        {
            b.AsSpan(at, size).Clear();
            Encoding.ASCII.GetBytes(v).CopyTo(b, at);
        }
        // Field offsets: DataProjectileTypeIGC, DataPartTypeIGC, DataHullTypeIGC and DataCivilizationIGC.Decode.
        // The last tech bit is used by no stock row.
        short shot = 0;
        static void Tech(byte[] b, int at, bool clear) { if (clear) b.AsSpan(at, 50).Clear(); b[at + 49] |= LastBit; }
        Add(IgcObjectType.PartType, b => b.Length > 414 && Get(b, 372) == 120, b =>
        {
            shot = Get(b, 414);
            // Part mask 1 fits every fixed gun mount; the copied gun fits one side only.
            Text(b, 35, 25, "Test Gun"); Tech(b, 262, true); b.AsSpan(312, 50).Clear();
            Put(b, 372, Gun); Put(b, 374, -1); Put(b, 378, 1); Put(b, 412, 0); Put(b, 414, Gun);
        });
        Add(IgcObjectType.ProjectileType, b => Get(b, 72) == shot, b => { Put(b, 72, Gun); Real(b, 52, GunPower); });
        Add(IgcObjectType.HullType, b => Get(b, 446) == 515, b =>
        {
            Text(b, 8, 14, Model); Text(b, 35, 25, "Test Fighter"); Tech(b, 262, true); b.AsSpan(312, 50).Clear();
            Put(b, 446, Fighter); Put(b, 448, -1);
        });
        Add(IgcObjectType.Civilization, b => Get(b, 262) == 1, b =>
        { Text(b, 8, 25, RaceName); Tech(b, 59, false); Tech(b, 109, false); Put(b, 262, Race); });

        byte[] result = new byte[8 + body.Count];
        stock.AsSpan(0, 4).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), body.Count);
        body.CopyTo(result, 8);
        return result;
    }
    private const byte LastBit = 0x01;

    private static string Make()
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        string dir = Directory.CreateTempSubdirectory("p1160b-").FullName;
        foreach (string entry in Directory.EnumerateFileSystemEntries(art))
        {
            string link = Path.Combine(dir, Path.GetFileName(entry));
            if (Directory.Exists(entry)) Directory.CreateSymbolicLink(link, entry);
            else System.IO.File.CreateSymbolicLink(link, entry);
        }
        System.IO.File.WriteAllBytes(Path.Combine(dir, File), Core(System.IO.File.ReadAllBytes(Path.Combine(art, ExpansionCore.StockFile))));
        foreach (string extension in new[] { ".mdl", ".cvh" })
            System.IO.File.CreateSymbolicLink(Path.Combine(dir, Model + extension), Path.Combine(art, "fig30" + extension));
        return dir;
    }

    internal SkirmishCore Choice => SkirmishCore.Installed(Dir).Single(c => c.FileName == File);

    /// <summary>What the skirmish host sets for its bot driver.</summary>
    internal static IDisposable Drive(string artwork, string? core) => DriverEnvironment.Activate(new Dictionary<string, string?>
    { [ExternalPaths.ArtworkEnvVar] = artwork, [SkirmishBotSettings.StaticCoreEnvVar] = core });

    public void Dispose() { if (_dir is not null) Directory.Delete(_dir, true); }
}
