using System.Diagnostics;
using System.Security.Cryptography;
using Allegiance.Update.Remodel;

const string Usage = """
    remodel-pack cook --folder <working pack> --out <new folder> [--map <pixels>] [--surface <pixels>] [--picture <pixels>] [--round-meshes] [--no-planets] [--text <file>]...
        Makes the folder that "build" takes: links become files, and the textures get no larger than the sizes given (--surface: metallic and
        roughness only; --picture: the plain pictures without HD maps). Without sizes every texture stays as it is.
        --round-meshes: the points of the meshes lose digits nobody can see; the pack gets about a fifth smaller.
    remodel-pack build --folder <pack> --out <dir> --kind standard|full --version <1.0.0> --key <private.pem> [--name <text>] [--quality 0-11]
        Writes remodel-pack-<kind>-<version>.partNN, .files.txt and remodel-pack-<kind>.json: upload all of them, the .json last.
        The key may also come from the variable REMODEL_PACK_KEY_PEM (its text, not a path).
    remodel-pack check --folder <dir> --kind standard|full --public-key <public.pem> [--no-unpack] [--scratch <dir>]
        Checks finished files as the game does: signature, checksums, and every part is unpacked into a temporary folder beside the pack, or
        in --scratch (needs the room; --no-unpack leaves that out). The temporary folder is deleted afterwards.
    remodel-pack test-key --out <dir>
        Makes a throw-away key pair for trying things out. It is worth nothing: no release of the game accepts it. Never add a key to the tree.
    """;

string? Arg(string name) => Array.IndexOf(args, name) is >= 1 and var i && i + 1 < args.Length ? args[i + 1] : null;
string Need(string name) => Arg(name) ?? throw new ArgumentException($"{name} is missing.\n\n{Usage}");

try
{
    var clock = Stopwatch.StartNew();
    switch (args.FirstOrDefault())
    {
        case "cook":
        {
            int Pixels(string name) => Arg(name) is { } text ? int.Parse(text) : 0;
            var cooked = RemodelPackCooker.Cook(new()
            {
                Folder = Need("--folder"), Output = Need("--out"), MaxMap = Pixels("--map"), MaxSurfaceMap = Pixels("--surface"),
                MaxPicture = Pixels("--picture"), SkipPlanets = args.Contains("--no-planets"), RoundMeshes = args.Contains("--round-meshes"),
                Texts = [.. args.Select((a, i) => a == "--text" && i + 1 < args.Length ? args[i + 1] : null).OfType<string>()],
            });
            Console.WriteLine($"{cooked.Files} files, {RemodelPackService.Size(cooked.BytesBefore)} -> {RemodelPackService.Size(cooked.BytesAfter)}, "
                + $"{cooked.MapsCut} maps and {cooked.PicturesCut} pictures made smaller, {clock.Elapsed.TotalSeconds:0.0} s");
            return 0;
        }
        case "build":
        {
            string key = Arg("--key") is { } file ? File.ReadAllText(file)
                : Environment.GetEnvironmentVariable("REMODEL_PACK_KEY_PEM") is { Length: > 0 } text ? text
                : throw new ArgumentException("There is no key: an unsigned pack is useless, the game refuses it. Give --key or REMODEL_PACK_KEY_PEM.");
            var pack = RemodelPackBuilder.Build(new()
            {
                Folder = Need("--folder"), Output = Need("--out"), Kind = Kind(), Version = Need("--version"), PrivateKeyPem = key,
                Name = Arg("--name") ?? "Remodelled ships", Quality = Arg("--quality") is { } q ? int.Parse(q) : 9,
            }, Console.WriteLine);
            Console.WriteLine($"{pack.Kind} {pack.Version}: {pack.FileCount} files, {RemodelPackService.Size(pack.UnpackedBytes)} -> "
                + $"{RemodelPackService.Size(pack.PackedBytes)} in {pack.Parts.Count} part(s), {clock.Elapsed.TotalSeconds:0.0} s");
            return 0;
        }
        case "check":
        {
            // The unpacked pack is many gigabytes: it goes next to the pack, because the system's temporary folder is often a RAM disk.
            string folder = Path.GetFullPath(Need("--folder"));
            string scratch = Path.Combine(Arg("--scratch") is { } place ? Path.GetFullPath(place) : Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) ?? folder,
                "remodel-pack-check-" + Guid.NewGuid().ToString("N"));
            try
            {
                var pack = RemodelPackBuilder.Verify(folder, Kind(), File.ReadAllText(Need("--public-key")), args.Contains("--no-unpack") ? null : scratch);
                Console.WriteLine($"good: {pack.Kind} {pack.Version}, {pack.FileCount} files, {pack.Parts.Count} part(s), {clock.Elapsed.TotalSeconds:0.0} s");
                return 0;
            }
            finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); }
        }
        case "test-key":
        {
            string folder = Need("--out");
            Directory.CreateDirectory(folder);
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            File.WriteAllText(Path.Combine(folder, "test-private.pem"), key.ExportPkcs8PrivateKeyPem());
            File.WriteAllText(Path.Combine(folder, "test-public.pem"), key.ExportSubjectPublicKeyInfoPem());
            Console.WriteLine("test key pair written; for tests only");
            return 0;
        }
        default:
            Console.Error.WriteLine(Usage);
            return 2;
    }
}
catch (Exception e) when (e is RemodelPackException or ArgumentException or IOException or UnauthorizedAccessException or CryptographicException or FormatException)
{
    Console.Error.WriteLine("remodel-pack: " + e.Message);
    return 1;
}

RemodelPackKind Kind() => Need("--kind") switch
{
    "standard" => RemodelPackKind.Standard,
    "full" => RemodelPackKind.Full,
    var other => throw new ArgumentException($"--kind is standard or full, not '{other}'."),
};
