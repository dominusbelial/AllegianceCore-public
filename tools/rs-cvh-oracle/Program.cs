using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Allegiance.Core.Model;

using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;

// An offline oracle only: unchanged Core readers and production caches.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
if (args.Length < 2) throw new ArgumentException("export DIR | dump FILE [OPTIONS.json] | cache FILE REQUESTS.json | bench DIR ITERATIONS");
switch (args[0])
{
    case "export": Fixtures.Export(args[1]); break;
    case "dump":
        using (var options = args.Length > 2 ? JsonDocument.Parse(File.ReadAllText(args[2])) : null)
            Console.Write(Oracle.Bytes(Oracle.Decode(File.Exists(args[1]) ? File.ReadAllText(args[1]) : null, options?.RootElement)));
        break;
    case "digests":
        Console.Write(Oracle.Bytes(Directory.GetFiles(args[1], "*.cvh").Order(StringComparer.Ordinal).Select(path => {
            var raw = File.ReadAllBytes(path);
            var dump = Oracle.Decode(File.ReadAllText(path));
            return Oracle.O(("file",Path.GetFileName(path)),("inputSha256",Convert.ToHexStringLower(SHA256.HashData(raw))),
                ("dumpSha256",Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Oracle.Bytes(dump))))));
        }).ToArray()));
        break;
    case "resolve":
        var core = StaticCore.Load(IgcReader.Parse(File.ReadAllBytes(Path.Combine(args[1], "PCore001.igc"))));
        CvhFile? LoadModel(string name)
        {
            var path = Path.Combine(args[1], name + ".cvh");
            return File.Exists(path) ? CvhReader.Parse(File.ReadAllText(path)) : null;
        }
        var hullBays = new HullLandingBayCache(LoadModel);
        var muzzles = new WeaponMuzzleCache(LoadModel);
        var stationBays = new StationLandingBayCache(LoadModel);
        var collisionHulls = new CollisionHullCache(LoadModel);
        var hullResults = core.HullTypes.Values.Select(h => Oracle.O(("id",h.HullId),
            ("collision",collisionHulls.Resolve(h.ModelName) is null ? "sphere" : "hull"),
            ("bay",Oracle.Bay(hullBays.Bay(h))),
            ("muzzles",Enumerable.Range(-1,h.Hardpoints.Length+2).Select(m => Oracle.V(muzzles.Position(h,m))).ToArray()))).ToArray();
        var stationResults = core.StationTypes.Values.Select(t => Oracle.O(("id",t.StationTypeId),
            ("collision",collisionHulls.Resolve(t.ModelName) is null ? "sphere" : "hull"),
            ("bay",Oracle.Bay(stationBays.Bay(t))),("launch",Oracle.Bay(stationBays.LaunchGeometry(t))))).ToArray();
        var resolved = Oracle.O(("hulls",hullResults),("stations",stationResults));
        Console.Write(Oracle.Bytes(Oracle.O(
            ("catalog",Oracle.O(
                ("hulls",core.HullTypes.Values.Select(h => Oracle.O(("id",h.HullId),("model",h.ModelName),
                    ("length",BitConverter.SingleToUInt32Bits(h.Length).ToString("x8")),("hardpoints",h.Hardpoints.Select(p=>p.FrameName).ToArray()))).ToArray()),
                ("stations",core.StationTypes.Values.Select(t=>Oracle.O(("id",t.StationTypeId),("model",t.ModelName),
                    ("radius",BitConverter.SingleToUInt32Bits(t.Radius).ToString("x8")))).ToArray()))),
            ("resolved",resolved),
            ("resolvedSha256",Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Oracle.Bytes(resolved))))))));
        break;
    case "cache":
        using (var requests = JsonDocument.Parse(File.ReadAllText(args[2])))
            Console.Write(Oracle.Bytes(Oracle.Cache(File.Exists(args[1]) ? File.ReadAllText(args[1]) : null, requests.RootElement)));
        break;
    case "bench":
        var inputs = Directory.GetFiles(args[1], "*.cvh").Order(StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
        int count = int.Parse(args[2], CultureInfo.InvariantCulture);
        long checksum = 0;
        var benchHull = Oracle.Hull("model", 13.25f, Oracle.Hardpoints);
        void Load()
        {
            foreach (var text in inputs)
            {
                try
                {
                    var model = CvhReader.Parse(text);
                    var hull = benchHull;
                    checksum += model.Hulls.Count + HullLandingBay.Reconstruct(model, hull.Length).LandSlots.Count
                        + HullLandingBay.ReconstructStation(model, 7.75f).LaunchSlots.Count + HullWeaponPositions.Compute(hull, model).Length;
                }
                catch (InvalidDataException) { checksum++; }
            }
        }
        for (int i = 0; i < 100; i++) Load();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) Load();
        var elapsed = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine(JsonSerializer.Serialize(new { files = inputs.Length, iterations = count, nsPerSet = elapsed / Math.Max(count, 1), allocatedBytesPerSet = allocated / (double)Math.Max(count, 1), checksum }));
        break;
    default: throw new ArgumentException("unknown command");
}

static class Oracle
{
    public static readonly string[] Hardpoints = ["gun", "Gun", "missing", "launch1", "garage1A", "gun"];
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static SortedDictionary<string, object?> O(params (string Key, object? Value)[] fields) => new(fields.ToDictionary(f => f.Key, f => f.Value), StringComparer.Ordinal);
    public static object F(float v) => O(("f32", BitConverter.SingleToUInt32Bits(v).ToString("x8", CultureInfo.InvariantCulture)));
    public static object V(Vector3 v) => new[] { F(v.X), F(v.Y), F(v.Z) };
    public static string Bytes(object value) => JsonSerializer.Serialize(value, Json) + "\n";
    public static DataHullTypeIGC Hull(string name, float length, string[] points) => default(DataHullTypeIGC) with
    {
        ModelName = name, Length = length,
        Hardpoints = points.Select(p => new DataHullTypeIGC.Hardpoint(0, 0, p, "", 0, false)).ToArray(),
    };
    public static DataStationTypeIGC Station(short id, string name, float radius) => default(DataStationTypeIGC) with { StationTypeId = id, ModelName = name, Radius = radius };
    public static float Bits(JsonElement options, string key) => BitConverter.UInt32BitsToSingle(uint.Parse(options.GetProperty(key).GetString()!, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    public static string[] Points(JsonElement options) => options.GetProperty("hardpoints").EnumerateArray().Select(v => v.GetString()!).ToArray();
    public static object? Bay(HullLandingBayGeometry? g) => g is null ? null : O(
        ("capitalLandSlots", g.CapLandSlots), ("scale", F(g.Scale)),
        ("launches", g.LaunchSlots.Select(p => O(("direction", V(p.Direction)), ("position", V(p.Position)))).ToArray()),
        ("lands", g.LandSlots.Select(s => s.Planes.Select(p => O(("direction", V(p.Direction)), ("position", V(p.Position)))).ToArray()).ToArray()));
    public static object Model(CvhFile model) => O(
        ("ellipseEquation", V(model.EllipseEquation)), ("ellipseRadiusMultiplier", F(model.EllipseRadiusMultiplier)), ("radius", F(model.Radius)),
        ("frames", model.Frames.Select(f => O(("name", f.Name), ("position", V(f.Position)), ("forward", V(f.Forward)))).ToArray()),
        ("hulls", model.Hulls.Select(h => O(("center", V(h.Center)), ("adjacencyCount", h.AdjacencyCount), ("vertexCount", h.VertexCount),
            ("vertices", h.Vertices.Select(v => O(("position", V(v.Position)), ("adjacencies", v.AdjacentIndices))).ToArray()))).ToArray()));
    public static object Decode(string? text, JsonElement? options = null)
    {
        try
        {
            var model = text is null ? null : CvhReader.Parse(text);
            float length = options is { } o ? Bits(o, "length") : 13.25f;
            float radius = options is { } r ? Bits(r, "radius") : 7.75f;
            var points = options is { } p ? Points(p) : Hardpoints;
            var hull = Hull("model", length, points);
            var hullCache = new HullLandingBayCache(_ => model);
            var stationCache = new StationLandingBayCache(_ => model);
            var muzzleCache = new WeaponMuzzleCache(_ => model);
            var station = Station(7, "model", radius);
            return O(("schema", "rs-cvh/1"), ("status", "ok"), ("file", model is null ? null : Model(model)),
                ("collision", new CollisionHullCache(_ => model).Resolve("model") is null ? "sphere" : "hull"),
                ("hull", model is null ? null : Bay(HullLandingBay.Reconstruct(model, length))),
                ("hullBay", Bay(hullCache.Bay(hull))), ("station", Bay(stationCache.LaunchGeometry(station))), ("stationBay", Bay(stationCache.Bay(station))),
                ("muzzles", HullWeaponPositions.Compute(hull, model).Select(V).ToArray()),
                ("mountLookups", Enumerable.Range(-1, points.Length + 2).Select(i => V(muzzleCache.Position(hull, i))).ToArray()));
        }
        catch (InvalidDataException e) { return O(("schema", "rs-cvh/1"), ("status", "error"), ("error", O(("class", e.GetType().Name), ("message", e.Message)))); }
    }
    public static object Cache(string? text, JsonElement requests)
    {
        var model = text is null ? null : CvhReader.Parse(text);
        var loads = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        CvhFile? Loader(string name)
        {
            loads[name] = loads.TryGetValue(name, out var n) ? (int)n! + 1 : 1;
            return name == "model" ? model : null;
        }
        var collision = new CollisionHullCache(Loader);
        var hullCache = new HullLandingBayCache(name => name == "model" ? model : null);
        var muzzleCache = new WeaponMuzzleCache(name => name == "model" ? model : null);
        var stationCache = new StationLandingBayCache(name => name == "model" ? model : null);
        var results = new List<object>();
        foreach (var r in requests.EnumerateArray())
        {
            var name = r.GetProperty("model").GetString()!;
            var hull = Hull(name, Bits(r, "length"), Points(r));
            var station = Station(r.GetProperty("id").GetInt16(), name, Bits(r, "radius"));
            // Missing and differently cased models must be null for every cache.
            // These cache instances use the same resolver as Server.Lifecycle.
            results.Add(O(("collision", collision.Resolve(name) is null ? "sphere" : "hull"),
                ("hullBay", Bay(hullCache.Bay(hull))), ("station", Bay(stationCache.LaunchGeometry(station))),
                ("stationBay", Bay(stationCache.Bay(station))),
                ("muzzles", Enumerable.Range(-1, r.GetProperty("mountCount").GetInt32() + 2).Select(i => V(muzzleCache.Position(hull, i))).ToArray())));
        }
        return O(("results", results), ("collisionLoads", loads));
    }
}

static class Fixtures
{
    public static void Export(string dir)
    {
        Directory.CreateDirectory(dir);
        var cases = new List<object>();
        void Add(string name, string? text, float length = 13.25f, float radius = 7.75f, byte[]? encoded = null)
        {
            string? file = text is null ? null : name + ".cvh";
            var options = Oracle.O(("name", name), ("file", file), ("length", BitConverter.SingleToUInt32Bits(length).ToString("x8")),
                ("radius", BitConverter.SingleToUInt32Bits(radius).ToString("x8")), ("hardpoints", Oracle.Hardpoints));
            cases.Add(options);
            if (file is not null)
            {
                if (encoded is not null) File.WriteAllBytes(Path.Combine(dir, file), encoded);
                else File.WriteAllText(Path.Combine(dir, file), text, new UTF8Encoding(false));
            }
            var decoded = file is null ? null : File.ReadAllText(Path.Combine(dir, file));
            using var doc = JsonDocument.Parse(Oracle.Bytes(options));
            File.WriteAllText(Path.Combine(dir, name + ".json"), Oracle.Bytes(Oracle.Decode(decoded, doc.RootElement)), new UTF8Encoding(false));
        }
        const string header = "2.5 1 -0 3.125 4\n";
        const string hull = "1\n2 4 -1.25 2 -0\n1 0 -3.5 2\n0\n1\n-0 1.401298464324817e-45 1.00000011920928955078125 2\n1 0\n";
        var single = header + hull;
        var frames = "launch1\n-0 2 3\n0 -1 0\nlaunch2\n-1 2 3\n1 2 -3\nlaunch3\n9 9 9\n0 0 1\n"
            + "garage1A\n1 2 3\n-0 1 -0\ngarage1B\n-3 4 5\n1 -2 3\ncapgarage1A\n7 8 9\n-1 0 1\ngarage2A\n2 3 4\n0 1 0\n"
            + "gun\n-1.25 -0 0\n0.125 -2.5 3.75\nGun\n11 12 13\n1 0 0\ngun\n99 99 99\n1 1 1\n";
        Add("single", single + frames);
        foreach (var (name, encoding) in new (string, Encoding)[] {
            ("utf8-bom", new UTF8Encoding(true)), ("utf16-le", new UnicodeEncoding(false,true)),
            ("utf16-be", new UnicodeEncoding(true,true)), ("utf32-le", new UTF32Encoding(false,true)),
            ("utf32-be", new UTF32Encoding(true,true)) })
            Add(name, single + frames, encoded: encoding.GetPreamble().Concat(encoding.GetBytes(single + frames)).ToArray());
        Add("double-bom", single, encoded: new byte[]{0xef,0xbb,0xbf,0xef,0xbb,0xbf}.Concat(Encoding.UTF8.GetBytes(single)).ToArray());
        Add("invalid-utf8-frame", single, encoded: Encoding.UTF8.GetBytes(single).Concat(new byte[]{0xff,0xfe,0x0a}).Concat(Encoding.UTF8.GetBytes("1 2 3\n0 0 1\n")).ToArray());
        Add("multi", header + "2\n" + hull[2..] + hull[2..] + frames);
        Add("zero-hulls", header + "0\n");
        Add("zero-hulls-frames", header + "0\n" + frames);
        Add("missing", null);
        Add("empty", "\n \t\r\n");
        Add("no-frames", single);
        Add("launch-only", single + "launch1\n1 2 3\n0 0 1\n");
        Add("case-and-gaps", single + "Launch1\n1 2 3\n0 0 1\nlaunch2\n1 2 3\n0 0 1\ngarage2A\n1 2 3\n0 0 1\n");
        Add("plane-gap", single + "garage1A\n1 2 3\n0 1 0\ngarage1C\n1 2 3\n0 0 1\ngarage2A\n1 2 3\n0 0 1\n");
        var max = new StringBuilder(single);
        for (int i = 1; i <= 7; i++) max.Append(CultureInfo.InvariantCulture, $"launch{i}\n{i} -0 -{i}\n0 1 0\n");
        foreach (var prefix in new[] { "garage", "capgarage" })
            for (int i = 1; i <= 5; i++) for (int j = 0; j <= 6; j++) max.Append(CultureInfo.InvariantCulture, $"{prefix}{i}{(char)('A' + j)}\n{i} {j} -0\n-0 -1 1\n");
        Add("max-slots", max.ToString(), -17.375f, -0.125f);
        var dense = new StringBuilder(header + "1\n255 765 1 2 3\n");
        for (int i = 0; i < 255; i++) { dense.Append(CultureInfo.InvariantCulture, $"{i} -{i} 0 3\n"); dense.AppendJoin(' ', new[]{i, (i+1)%255, (i+254)%255}); dense.Append('\n'); }
        Add("dense-255", dense.ToString());
        var many = new StringBuilder(header + "127\n"); for (int i = 0; i < 127; i++) many.Append(hull[2..]);
        Add("many-hulls", many.ToString());
        Add("max-length", single + frames, float.MaxValue, float.MaxValue);
        Add("nan-input", single + frames, BitConverter.UInt32BitsToSingle(0x7fc12345), BitConverter.UInt32BitsToSingle(0xffc54321));
        Add("infinite-input", single + frames, float.PositiveInfinity, float.NegativeInfinity);
        Add("underflow", "-1e-100 1e-100 -1e-100 -0 0\n0\n");
        Add("nul-numbers", "2.5\0 1 2 3 4\n0\0\n");
        Add("unicode-whitespace", "2.5\u00a01\u00852\u20033\t4\n0\n");
        Add("odd-scale", single + frames, BitConverter.UInt32BitsToSingle(0x3f800001), BitConverter.UInt32BitsToSingle(0x00000001));
        Add("negative-zero-scale", single + frames, -0.0f, -0.0f);
        Add("zero-radius", "0 1 2 3 4\n" + hull + frames);
        Add("negative-radius", "-2.5 1 2 3 4\n" + hull + frames);
        Add("rounding", "3.4028234663852886e38 1.1754943508222875e-38 1.401298464324817e-45 -0 16777217\n0\n");
        Add("groups", "1,234.5 1,,2 1, 2e-2 +3\n+0\n");
        Add("unicode", single + "  gún<&\"😀  \n1 2 3\n0 1 0\n");
        Add("crlf", (single + frames).Replace("\n", "\r\n") + " \t\r\n");
        var lines = (single + frames).Split('\n');
        // Every physical boundary exercises EOF in header, hull, vertex, adjacency and frame records.
        for (int i = 0; i < lines.Length - 1; i++) Add($"prefix-{i:D2}", string.Join('\n', lines.Take(i)));
        Add("bad-header", "1 2 3 4\n0\n");
        Add("bad-hull-count-tokens", header + "1 2\n");
        Add("negative-count", header + "-1\n");
        Add("overflow-count", header + "2147483648\n");
        Add("zero-vertices", header + "1\n0 1 1 2 3\n");
        Add("zero-adjacencies", header + "1\n1 0 1 2 3\n");
        Add("max-declared-adjacencies", header + "1\n1 2147483647 1 2 3\n1 2 3 1\n0\n");
        Add("bad-hull-tokens", header + "1\n1 2 3\n");
        Add("bad-vertex-tokens", header + "1\n1 1 1 2 3\n1 2 3\n");
        Add("zero-vertex-adjacencies", header + "1\n1 1 1 2 3\n1 2 3 0\n");
        Add("bad-adjacency", header + "1\n1 1 1 2 3\n1 2 3 1\n1\n");
        Add("negative-adjacency", header + "1\n1 1 1 2 3\n1 2 3 1\n-1\n");
        Add("extra-adjacency", header + "1\n1 1 1 2 3\n1 2 3 1\n0 0\n");
        Add("sum-mismatch", header + "1\n1 2 1 2 3\n1 2 3 1\n0\n");
        Add("blank-name", single + "\ngun\n1 2 3\n0 0 1\n");
        Add("position-tokens", single + "gun\n1 2\n0 0 1\n");
        Add("direction-tokens", single + "gun\n1 2 3\n0 1\n");
        foreach (var token in new[] { "NaN", "Infinity", "-Infinity", "1e100", "oops", ",1", "1.2,3", "1e2,3" })
            Add("float-" + Array.IndexOf(new[] { "NaN", "Infinity", "-Infinity", "1e100", "oops", ",1", "1.2,3", "1e2,3" }, token), token + " 1 2 3 4\n0\n");
        File.WriteAllText(Path.Combine(dir, "cases.json"), Oracle.Bytes(cases), new UTF8Encoding(false));
        var requests = new List<object>();
        foreach (var (name, length, radius, id, points) in new[] {
            ("model", 13.25f, 7.75f, (short)1, Oracle.Hardpoints),
            ("model", 99f, 15.5f, (short)1, new[]{"Gun"}),
            ("model", 99f, 7.75f, (short)2, new[]{"missing","Gun"}),
            ("model", 13.25f, 0f, (short)3, Oracle.Hardpoints),
            ("model", 99f, -0f, (short)3, Oracle.Hardpoints),
            ("model", 99f, BitConverter.UInt32BitsToSingle(0x7fc12345), (short)4, Oracle.Hardpoints),
            ("model", 99f, BitConverter.UInt32BitsToSingle(0xffc54321), (short)4, Oracle.Hardpoints),
            ("Model", 13.25f, 7.75f, (short)1, Oracle.Hardpoints),
            ("absent", 13.25f, 7.75f, (short)1, Oracle.Hardpoints),
            ("absent", 99f, 15.5f, (short)1, new[]{"gun"}),
        }) requests.Add(Oracle.O(("model",name),("length",BitConverter.SingleToUInt32Bits(length).ToString("x8")),
            ("radius",BitConverter.SingleToUInt32Bits(radius).ToString("x8")),("id",id),("hardpoints",points),("mountCount",8)));
        var req = Oracle.Bytes(requests);
        File.WriteAllText(Path.Combine(dir,"cache-requests.json"),req,new UTF8Encoding(false));
        using var requestDoc = JsonDocument.Parse(req);
        File.WriteAllText(Path.Combine(dir,"cache.json"),Oracle.Bytes(Oracle.Cache(single + frames,requestDoc.RootElement)),new UTF8Encoding(false));
    }
}
