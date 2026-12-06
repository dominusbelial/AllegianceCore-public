// RS-H22: call the unchanged production topology phase through reflection.
// Reflection stops immediately before PopulateClusters (RS-H23); no private
// art, substitute layout algorithms, production seams, host boot or tick.
using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.MapGen;
using Allegiance.Core.Model;

internal static class H22
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly Type ContextType = typeof(MissionMapGenerator).Assembly.GetType("Allegiance.Core.MapGen.MapGenContext", true)!;
    private static readonly ConstructorInfo ContextConstructor = ContextType.GetConstructors().Single();
    private static readonly ConstructorInfo GeneratorConstructor = typeof(MissionMapGenerator).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
    private static readonly MethodInfo Layout = typeof(MissionMapGenerator).GetMethod("GenerateLayout", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo Placement = typeof(MissionMapGenerator).GetMethod("PlaceWarps", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo Clusters = typeof(MissionMapGenerator).GetField("_clusters", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo Warps = typeof(MissionMapGenerator).GetField("_warps", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo GetSide = ContextType.GetMethod("GetClusterSide")!;
    private static readonly string[] CountProperties = ["TeamClustersPerTeam", "NeutralClustersPerTeam", "OtherClusters"];
    internal sealed record Options(int Type, int Teams, int MapSize, int Seed, int CivCount, uint RadiusBits = 0x453b8000);
    private sealed record Draw(string Operation, int Arg0, int Arg1, ulong Value);
    private sealed class Recorder(int seed) : IMapRandom
    {
        private readonly SeededMapRandom _inner = new(seed);
        public List<Draw> Draws { get; } = [];
        public int Next() { int v = _inner.Next(); Draws.Add(new("Next", 0, 0, (uint)v)); return v; }
        public int Next(int min, int max) { int v = _inner.Next(min, max); Draws.Add(new("NextRange", min, max, (uint)v)); return v; }
        public double NextDouble() { double v = _inner.NextDouble(); Draws.Add(new("NextDouble", 0, 0, BitConverter.DoubleToUInt64Bits(v))); return v; }
    }
    private static StaticCore Core(uint radiusBits)
    {
        byte[] constants = new byte[1760];
        BinaryPrimitives.WriteUInt32LittleEndian(constants.AsSpan(4), radiusBits);
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(123); writer.Write(1766); writer.Write((short)34); writer.Write(1760); writer.Write(constants);
        return StaticCore.Load(IgcReader.Parse(stream.ToArray()));
    }
    private static MapGenParams Parameters(Options o) => new() { Type = (MapGenType)o.Type, Teams = o.Teams, MapSize = o.MapSize, Seed = o.Seed, CivIds = new int[Math.Max(0, o.CivCount)] };
    private static object Generate(MapGenParams p, StaticCore core, IMapRandom rng)
    {
        // Call real Generate for invalid inputs, before reflection can bypass
        // the public ordered validation. Valid inputs use precisely its next
        // two production methods and deliberately do not enter population.
        if (p.Teams < 2 || p.Teams > 6 || p.CivIds.Length < p.Teams ||
            p.Type == MapGenType.DiamondRing && p.Teams < 3 ||
            p.Type == MapGenType.EastWest && p.Teams != 2 || !Enum.IsDefined(p.Type))
            return MissionMapGenerator.Generate(p, core, 0);
        object ctx = ContextConstructor.Invoke([p, 0d, rng]);
        object gen = GeneratorConstructor.Invoke([ctx, core, rng]);
        Layout.Invoke(gen, null); Placement.Invoke(gen, null);
        return (ctx, gen);
    }
    private static object Outcome(Options o)
    {
        var rng = new Recorder(o.Seed);
        try
        {
            var (ctx, gen) = ((object, object))Generate(Parameters(o), Core(o.RadiusBits), rng);
            var clusters = (List<DataClusterIGC>)Clusters.GetValue(gen)!;
            var warps = (List<DataWarpIGC>)Warps.GetValue(gen)!;
            var graph = new System.Collections.SortedList(StringComparer.Ordinal);
            foreach (string name in CountProperties) graph[name] = ContextType.GetProperty(name)!.GetValue(ctx)!;
            graph["Clusters"] = clusters.Select(c => new { Data = c, SideId = (short)GetSide.Invoke(ctx, [c.ClusterId])! }).ToArray();
            graph["Warps"] = warps.Select(w => new { Data = w, DestinationSectorId = warps[w.DestinationId].ClusterId }).ToArray();
            return new { Schema = "rs-decoded-tables/1", TopologyVersion = "rs-generated-topology/1", Outcome = (object)graph, Error = (object?)null, rng.Draws };
        }
        catch (Exception e)
        {
            while (e is TargetInvocationException && e.InnerException is not null) e = e.InnerException;
            return new { Schema = "rs-decoded-tables/1", TopologyVersion = "rs-generated-topology/1", Outcome = (object?)null, Error = (object)new { Class = e.GetType().FullName, e.Message }, rng.Draws };
        }
    }
    private static byte[] Bytes(object? o, Func<object?, JsonNode?> canon) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canon(o), Json) + "\n");
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static void Run(string[] args, Func<object?, JsonNode?> canon)
    {
        switch (args[0])
        {
            case "export-h22": Export(args[1], canon); break;
            case "topology":
                Console.Write(Encoding.UTF8.GetString(Bytes(Outcome(Parse(args)), canon))); break;
            case "topology-stream":
                using (var stream = Console.OpenStandardOutput())
                using (var writer = new BinaryWriter(stream))
                    foreach (var entry in JsonNode.Parse(File.ReadAllText(args[1]))!.AsArray())
                    {
                        var o = entry!["options"]!.Deserialize<Options>()!;
                        byte[] bytes = Bytes(Outcome(o), canon); writer.Write(bytes.Length); writer.Write(bytes);
                    }
                break;
            case "topology-bench": Benchmark(args); break;
            default: throw new ArgumentException("unknown H22 command");
        }
    }
    private static Options Parse(string[] args) => new(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]), Convert.ToUInt32(args[6], 16));
    private static void Export(string output, Func<object?, JsonNode?> canon)
    {
        Directory.CreateDirectory(output);
        if (Directory.EnumerateFileSystemEntries(output).Any()) throw new ArgumentException("output must be empty");
        var cases = new List<object>();
        void Capture(string name, Options o)
        {
            byte[] bytes = Bytes(Outcome(o), canon);
            JsonNode value = JsonNode.Parse(bytes)!;
            cases.Add(new { name, options = o, sha256 = Hash(bytes), graphSha256 = Hash(Encoding.UTF8.GetBytes((value["Outcome"]?.ToJsonString(Json) ?? "null") + "\n")), drawSha256 = Hash(Encoding.UTF8.GetBytes(value["Draws"]!.ToJsonString(Json) + "\n")) });
        }
        // Every family and both size paths, including refused side counts.
        // Extra 5/6-team cases cover CrossLink's full-loop branch.
        int[] seeds = [int.MinValue, int.MinValue + 1, -42, -1, 0, 1, 42, int.MaxValue];
        foreach (int seed in seeds) foreach (MapGenType type in Enum.GetValues<MapGenType>())
            foreach (int teams in new[] { 2, 3, 4 }) foreach (int size in new[] { 0, 1 })
                Capture($"{type}-{teams}-{size}-{seed}", new((int)type, teams, size, seed, teams));
        foreach (MapGenType type in Enum.GetValues<MapGenType>()) foreach (int teams in new[] { 5, 6 }) foreach (int size in new[] { 0, 1 })
            Capture($"six-side-branch-{type}-{teams}-{size}", new((int)type, teams, size, 42, teams));
        foreach (var (name, o) in new (string, Options)[] {
            ("default", new(0,0,0,42,0)), ("one-side", new(0,1,0,42,1)), ("negative-teams", new(3,-1,0,42,0)),
            ("seven-sides", new(13,7,0,42,0)), ("short-civs-first", new(3,2,0,42,1)),
            ("unknown-type", new(999,2,0,42,2)), ("negative-type", new(-1,2,0,42,2)),
            ("nonzero-negative-size", new(0,4,-1,42,5)), ("large-map-size", new(9,6,int.MaxValue,42,6)),
            ("zero-radius", new(0,2,0,42,2,0)), ("negative-zero-radius", new(12,3,0,42,3,0x80000000)),
            ("negative-radius", new(0,2,0,42,2,0xbf800000)), ("tiny-radius", new(0,2,0,42,2,1)),
            ("custom-radius", new(0,2,0,42,2,0x46000001)) }) Capture(name,o);
        File.WriteAllBytes(Path.Combine(output, "cases.json"), Encoding.UTF8.GetBytes(JsonSerializer.Serialize(cases, Json) + "\n"));
        File.WriteAllBytes(Path.Combine(output, "single-ring.json"), Bytes(Outcome(new(0,2,0,42,2)), canon));
        File.WriteAllBytes(Path.Combine(output, "random.json"), Bytes(RandomTranscript(), canon));
    }
    private static object RandomTranscript()
    {
        var cases = new List<object>();
        int[] seeds = [int.MinValue, int.MinValue + 1, -42, -1, 0, 1, 42, int.MaxValue];
        int[] maxima = [0, 1, 2, 100, int.MaxValue, 65536, 17];
        (int Min,int Max)[] ranges = [(0,0),(-1,0),(0,int.MaxValue),(int.MinValue,int.MaxValue),(int.MinValue,0),(-1,int.MaxValue),(int.MinValue,-1),(int.MaxValue,int.MaxValue),(-12345,67890),(-99,-2)];
        foreach (int seed in seeds) foreach (string method in new[] { "Next", "NextMax", "NextRange", "NextDouble", "Mixed" })
        {
            var rng = new Random(seed); var prefix = new List<ulong>();
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            for (int i = 0; i < 100000; i++)
            {
                string op = method == "Mixed" ? new[] { "Next", "NextMax", "NextRange", "NextDouble" }[i % 4] : method;
                var (min,max) = ranges[i % ranges.Length];
                ulong value = op switch { "Next" => (uint)rng.Next(), "NextMax" => (uint)rng.Next(maxima[i % maxima.Length]), "NextRange" => (uint)rng.Next(min,max), _ => BitConverter.DoubleToUInt64Bits(rng.NextDouble()) };
                if (i < 8) prefix.Add(value);
                // Fixed 8-byte LE values, including zero-extended signed int bits.
                writer.Write(value);
            }
            cases.Add(new { Seed = seed, Method = method, Count = 100000, Prefix = prefix, Sha256 = Hash(stream.ToArray()), NextAfter = rng.Next() });
        }
        var errors = new List<object>();
        foreach (int max in new[] { -1, int.MinValue })
        {
            var rng = new Random(42);
            try { rng.Next(max); } catch (Exception e) { errors.Add(new { Method = "NextMax", Arg0 = max, Arg1 = 0, Class = e.GetType().FullName, e.Message, NextAfter = rng.Next() }); }
        }
        {
            var rng = new Random(42);
            try { rng.Next(1,0); } catch (Exception e) { errors.Add(new { Method = "NextRange", Arg0 = 1, Arg1 = 0, Class = e.GetType().FullName, e.Message, NextAfter = rng.Next() }); }
        }
        return new { Schema = "rs-net-random/1", Cases = cases, Errors = errors };
    }
    private static void Benchmark(string[] args)
    {
        var o = Parse(args); int count = int.Parse(args[7]);
        var core = Core(o.RadiusBits); var p = Parameters(o);
        // SeededMapRandom construction, reflection and all graph allocations
        // are deliberately included; core/params/metadata/serialization are out.
        for (int i = 0; i < 100; i++) GC.KeepAlive(Generate(p,core,new SeededMapRandom(o.Seed)));
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) GC.KeepAlive(Generate(p,core,new SeededMapRandom(o.Seed)));
        double ns = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalNanoseconds / Math.Max(count,1);
        allocated = (GC.GetAllocatedBytesForCurrentThread()-allocated) / Math.Max(count,1);
        Console.WriteLine(JsonSerializer.Serialize(new { nsPerGeneration = ns, managedBytesPerGeneration = allocated, iterations = count }));
    }
}
