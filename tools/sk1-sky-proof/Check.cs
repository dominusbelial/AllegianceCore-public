using System.Collections.Concurrent;
using System.Reflection;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Tools.MdlToGlb;

/// <summary>The tier switch in the real client: with the procedural tier none of the old layers is created or loaded, and coming
/// back to an old tier gives the picture a client has that never left it.</summary>
internal static class Check
{
    private static readonly string[] OldLayers = ["_blackSky", "_nativeSky", "_hdSky", "_starNear", "_starMid", "_starFar"];
    private static object? Field(Game1 game, string name) => (typeof(Game1).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(name)).GetValue(game);

    private static readonly string[] Tiers = ["black", "native", "hd"];
    private static Shot At(string name, string tier, DataClusterIGC c) => new(name, c.ClusterId, SectorLook.From(c).CloudDirection) { Tier = tier, Model = null, SmallSkyIsEnough = true };

    /// <summary>One client that only ever uses the old tiers.</summary>
    public static int OldTiers(string art, IReadOnlyList<DataClusterIGC> sectors, string output, string prefix)
        => Views.Run(art, Agreed.Map, output, 640, 360, [.. Tiers.Select(t => At($"{prefix}-{t}", t, sectors.First(c => c.ClusterId == 1053)))]);

    public static int Run(string art, IReadOnlyList<DataClusterIGC> sectors, string output)
    {
        var problems = new List<string>();
        // SK3F — planets are on by default, and without planet files they show the map's own picture: one of the old layers looked for here.
        Environment.SetEnvironmentVariable("SK1_VISUALS", "space.planets=off");
        void Must(bool good, string what) { Console.WriteLine($"[check] {(good ? "ok  " : "FAIL")} {what}"); if (!good) problems.Add(what); }

        // The pictures of the old layers: every planet, environment and moon of the map, the deep field, distant and giant things.
        var names = sectors.SelectMany(c => new[] { c.PosterName, c.PlanetName }).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Regex.Escape(n!.Trim())).Distinct();
        var old = new Regex($"environment|galax|deepfield|deep-field|distant|giant|moon|flare|(^|/)({string.Join('|', names)})", RegexOptions.IgnoreCase);
        var far = sectors.First(c => c.ClusterId == 1053);   // no aleph, rock or station near the camera

        // A client that starts with the procedural tier and visits five sectors. The first waits for its full sky, which takes
        // many seconds in a Debug build; the later ones also leave a sector or the tier while a sky is still being made.
        var source = new Recorder(new DirectoryAssetSource(art));
        var visits = sectors.Take(5).Select(c => At($"start-{c.ClusterId}", "procedural", c)).ToList();
        visits[0] = visits[0] with { SmallSkyIsEnough = false };
        foreach (string tier in Tiers) { visits.Add(At("between-" + tier, "procedural", far)); visits.Add(At("back-" + tier, tier, far)); }
        string[] opened = [];
        int first = Views.Run(art, Agreed.Map, output, 640, 360, visits, assets: source, after: (game, shot) =>
        {
            if (shot.Tier == "procedural")
            {
                if (shot.Name.StartsWith("start-")) opened = [.. source.Opened.Keys];
                foreach (string layer in OldLayers)
                    if (Field(game, layer) is not null) Must(false, $"{shot.Name}: {layer} exists");
            }
            else Must(OldLayers.All(l => Field(game, l) is not null),  $"{shot.Tier}: the old layers are there again");
            Must((Field(game, "_proceduralSky") is not null) == (shot.Tier == "procedural"), $"{shot.Name}: procedural sky {(shot.Tier == "procedural" ? "there" : "gone")}");
        });
        Must(first == 0, "a client starts with the procedural tier, visits five sectors and changes tier six times");
        var wrong = opened.Where(f => old.IsMatch(f)).ToArray();
        Must(wrong.Length == 0, $"procedural: {opened.Length} files opened, none of an old layer {string.Join(' ', wrong.Take(5))}");
        var after = source.Opened.Keys.Except(opened).Where(f => old.IsMatch(f)).ToArray();
        Must(after.Length > 0, $"black afterwards does load its own: {string.Join(' ', after.Take(4))}");

        // The other client has never seen the procedural tier. A process of its own: two clients in one share the window library.
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = true };
        foreach (string a in new[] { typeof(Check).Assembly.Location, "old-tiers", output, "fresh" }) start.ArgumentList.Add(a);
        using (var other = System.Diagnostics.Process.Start(start)!)
        {
            string log = other.StandardOutput.ReadToEnd();
            other.WaitForExit();
            Must(log.Contains("SK1_VIEWS_DONE"), "a client with the old tiers only");
        }
        foreach (string tier in Tiers)
        {
            var (different, most) = Compare(Path.Combine(output, $"fresh-{tier}.png"), Path.Combine(output, $"back-{tier}.png"));
            // The space dust near the ship is random in every run: a mote or two.
            Must(different <= 12, $"{tier}: same picture after coming back ({different} pixels differ, by {most} at most)");
        }

        Console.WriteLine(problems.Count == 0 ? "SK1_CHECK_PASS" : "SK1_CHECK_FAIL");
        return problems.Count == 0 ? 0 : 1;
    }

    public static (int Different, int Most) Compare(string one, string other)
    {
        byte[] a = PngCodec.Decode(File.ReadAllBytes(one)).Rgba, b = PngCodec.Decode(File.ReadAllBytes(other)).Rgba;
        int different = 0, most = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            int d = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
            if (d > 0) different++;
            most = Math.Max(most, d);
        }
        return (different, most);
    }

    private sealed class Recorder(IAssetSource inner) : IAssetSource
    {
        public readonly ConcurrentDictionary<string, byte> Opened = new();
        public bool Exists(string path) => inner.Exists(path);
        public Stream OpenRead(string path) { Opened.TryAdd(path, 0); return inner.OpenRead(path); }
        public IEnumerable<string> Enumerate(string directory) => inner.Enumerate(directory);
    }
}
