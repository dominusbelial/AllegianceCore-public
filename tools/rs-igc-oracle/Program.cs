// RS-H18 offline oracle. Original C# decoders/StaticCore stay unchanged.
using System.Buffers.Binary;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
if (args.Length > 0 && args[0] is "owner" or "owner-bench" or "export-h24") { H24.Run(args); return; }

if (args.Length > 0 && args[0] is "population" or "population-stream" or "population-bench" or "population-phase-bench" or "export-h23") { H23.Run(args, Canon); return; }

if (args.Length > 0 && args[0] is "topology" or "topology-stream" or "topology-bench" or "export-h22") { H22.Run(args, Canon); return; }
if (args.Length > 0 && args[0] is "boot" or "boot-bench" or "boot-catalog" or "boot-civs" or "export-h21") { H21.Run(args, Canon); return; }
if (args is ["catalogs",var art,var plans,var coreName,var corePath])
{
    var value = H19.CatalogDump(art,plans,coreName,corePath);
    Console.WriteLine(JsonSerializer.Serialize(Canon(value),new JsonSerializerOptions {WriteIndented=true}));
    return;
}
if (args.Length>=3 && args[0]=="bench-full") { H19.Benchmark(args); return; }
if (args is ["bench", var path, var count])
{
    byte[] raw = File.ReadAllBytes(path);
    var file = IgcReader.Parse(raw);
    int n = int.Parse(count, CultureInfo.InvariantCulture);
    for (int i = 0; i < 100; i++) GC.KeepAlive(StaticCore.Load(file));
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    long start = System.Diagnostics.Stopwatch.GetTimestamp();
    for (int i = 0; i < n; i++) GC.KeepAlive(StaticCore.Load(file));
    double ns = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
    allocated = (GC.GetAllocatedBytesForCurrentThread() - allocated) / n;
    Console.WriteLine(JsonSerializer.Serialize(new { operation = "StaticCore.Load (preparsed)", iterations = n, nsPerLoad = ns, allocatedBytesPerLoad = allocated }));
    return;
}
if (args.Length != 2 || args[0] is not ("export" or "export-h19")) throw new ArgumentException("usage: rs-igc-oracle export|export-h19 OUTPUT | bench FILE ITERATIONS");
string output = args[1];
Directory.CreateDirectory(output);
if (Directory.EnumerateFileSystemEntries(output).Any()) throw new ArgumentException("output must be empty");
var cases = new List<object>();
void Capture(string name, string api, byte[] raw, Func<object?> decode, bool encrypted = false)
{
    File.WriteAllBytes(Path.Combine(output, name + ".bin"), raw);
    try { cases.Add(new { name, api, encrypted, outcome = Canon(decode()), error = (object?)null }); }
    catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException) { cases.Add(new { name, api, encrypted, outcome = (object?)null, error = new { @class = e.GetType().FullName, message = e.Message } }); }
}
byte[] Pattern(int length, int salt = 0) => Enumerable.Range(0, length).Select(i =>
{
    // Mix the full offset: a repeating 256-byte ramp would hide offset+256 bugs.
    unchecked
    {
        uint value = (uint)i + (uint)salt * 0x9e3779b9u + 0x85ebca6bu;
        value = (value ^ (value >> 16)) * 0x7feb352du;
        value = (value ^ (value >> 15)) * 0x846ca68bu;
        return (byte)(value ^ (value >> 16));
    }
}).ToArray();
byte[] Container(params (short Kind, byte[] Data)[] records)
{
    using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
    writer.Write(123); writer.Write(records.Sum(r => 6 + r.Data.Length));
    foreach (var (kind, data) in records) { writer.Write(kind); writer.Write(data.Length); writer.Write(data); }
    return stream.ToArray();
}
object Frame(byte[] raw, bool encrypted = false)
{
    var f = IgcReader.Parse(raw, encrypted);
    return new { wrapper = f.Wrapper.ToString(), version = f.Version, bodyLength = f.BodyLength, bytesConsumed = f.BytesConsumed, isExact = f.IsExact,
        records = f.Records.Select(r => new { kind = (short)r.Type, payloadOffset = r.PayloadOffset, hex = Convert.ToHexStringLower(f.Body.Span.Slice(r.PayloadOffset, r.Size)) }).ToArray() };
}
if (args[0] == "export-h19") { H19.Export(output, Pattern, Container, Canon); return; }
// Random-looking authored bytes test every offset, signed width, float and mask.
// The ASCII control set covers the default System.Text.Json escaping contract.
var constants = Pattern(1760);
uint[] floatBits = [0x80000000, 0x00000001, 0x7fc01234, 0x7f801234, 0x7f800000, 0xff800000];
for (int i=0; i<floatBits.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(constants.AsSpan(i*4),floatBits[i]);
Capture("constants-pattern", "constants", constants, () => DataConstantsIGC.Decode(constants));
var hull = Pattern(600); hull[450] = 2; hull[451] = 1;
for (int i = 0; i < 128; i++) hull[60 + i] = (byte)(i == 0 ? 127 : i);
hull[600-2] = 2; // Native bool accepts any nonzero byte.
Capture("hull-pattern", "hull", hull, () => DataHullTypeIGC.Decode(hull));
var launcher = Pattern(24);
Capture("launcher-pattern", "launcher", launcher, () => DataLauncherTypeIGC.Decode(launcher));
var partRows = new List<byte[]>();
foreach (var (equipment, size) in new[] { (1, 424), (4, 412), (5, 416), (7, 416), (6, 400) })
{
    var b = Pattern(size, equipment);
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(376), (short)equipment);
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(372), (short)(-equipment));
    partRows.Add(b);
    Capture("part-" + equipment, "part", b, () => DataPartTypeIGC.Decode(b));
}
// More than one row, deliberately unsorted signed IDs; launcher/part IDs have
// separate namespaces just as StaticCore.Load does.
var core = Container(new[] { ((short)34, constants), ((short)29, hull), ((short)30, launcher) }.Concat(partRows.Select(b => ((short)30, b))).ToArray());
Capture("core-pattern", "core", core, () => Project(StaticCore.Load(IgcReader.Parse(core))));
foreach (int n in new[] { 0, 1, 3, 4, 7, 8, 9, 13 })
{
    var b = core[..n]; Capture("truncated-" + n, "frame", b, () => Frame(b));
}
foreach (int n in new[] { -1, 0, int.MaxValue })
{
    var b = (byte[])core.Clone(); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), n);
    Capture("wrapper-length-" + n, "frame", b, () => Frame(b));
    b = (byte[])core.Clone(); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(10), n);
    Capture("record-length-" + n, "frame", b, () => Frame(b));
}
foreach (int tail in new[] { 1, 2, 3, 4, 5 })
{
    var b = new byte[core.Length + tail]; core.CopyTo(b, 0);
    BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), b.Length - 8);
    Capture("loose-tail-" + tail, "frame", b, () => Frame(b));
}
var trailing = core.Concat(new byte[] { 1, 2, 3, 4, 5, 6 }).ToArray();
Capture("outside-body-tail", "frame", trailing, () => Frame(trailing));
var map = core[4..]; Capture("map-wrapper", "frame", map, () => Frame(map));
Capture("core-wrong-wrapper", "core", map, () => Project(StaticCore.Load(IgcReader.Parse(map))));
foreach (var (api, sizes) in new[] { ("constants", new[] { 0, 1759, 1761 }), ("hull", new[] { 0, 539, 540, 599, 601 }), ("part", new[] { 0, 24, 395, 396, 423, 425 }), ("launcher", new[] { 0, 23, 25 }) })
foreach (int size in sizes)
{
    var b = new byte[size]; if (size > 376) b[376] = 1; if (api == "hull" && size > 450) b[450] = 2;
    Capture(api + "-length-" + size, api, b, () => api switch { "constants" => DataConstantsIGC.Decode(b), "hull" => DataHullTypeIGC.Decode(b), "part" => DataPartTypeIGC.Decode(b), _ => DataLauncherTypeIGC.Decode(b) });
}
foreach (short equipment in new short[] { -32768, -1, 0, 2, 3, 8, 32767 })
{
    var b = new byte[424]; BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(376), equipment);
    Capture("unsupported-equipment-" + equipment, "part", b, () => DataPartTypeIGC.Decode(b));
}
foreach (var (name, records) in new[] {
    ("missing-constants", new[] { ((short)29, hull) }),
    ("duplicate-constants", new[] { ((short)34,constants), ((short)34,constants) }),
    ("duplicate-hull", new[] { ((short)34,constants), ((short)29,hull), ((short)29,hull) }),
    ("duplicate-part", new[] { ((short)34,constants), ((short)30,partRows[0]), ((short)30,partRows[0]) }),
    ("duplicate-launcher", new[] { ((short)34,constants), ((short)30,launcher), ((short)30,launcher) }),
    ("unexpected-cluster", new[] { ((short)34,constants), ((short)13,Array.Empty<byte>()) }),
    ("unexpected-negative", new[] { ((short)34,constants), ((short)-32768,Array.Empty<byte>()) }),
})
{
    var b = Container(records); Capture(name, "core", b, () => Project(StaticCore.Load(IgcReader.Parse(b))));
}
// Unknown record types and zero-length records are valid at the framing layer.
foreach (short kind in new short[] { -32768, -1, 0, 13, 32767 })
{
    var b = Container((kind, Array.Empty<byte>())); Capture("unknown-kind-" + kind, "frame", b, () => Frame(b));
}
// Partial final encrypted DWORD: source wrapper is never encrypted.
for (int tail = 0; tail < 4; tail++)
{
    var plain = Container((29, new byte[tail + 1])); var b = (byte[])plain.Clone(); uint prev = 0;
    for (int o = 8; o < b.Length; o += 4) { uint current = 0; for (int j = 0; j < Math.Min(4,b.Length-o); j++) { current |= (uint)plain[o+j] << (8*j); b[o+j] ^= (byte)(prev >> (8*j)); } prev = current; }
    Capture("encrypted-partial-" + tail,"frame",b,()=>Frame(b,true),true);
}
// Both wrappers walk: an exact second candidate beats a loose first one.
// With two loose candidates the first is retained; if both exact, first wins.
foreach (var (name, firstLength, secondLength, total) in new[] {
    ("prefer-exact-second",6,1,10), ("retain-first-loose",7,1,11), ("prefer-exact-first",10,6,14),
}) {
    var b=new byte[total]; BinaryPrimitives.WriteInt32LittleEndian(b,firstLength); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4),secondLength);
    Capture(name,"frame",b,()=>Frame(b));
}
var hugeHull = Pattern(540+255*30); hugeHull[450]=255;
Capture("hull-maximum-hardpoints","hull",hugeHull,()=>DataHullTypeIGC.Decode(hugeHull));
File.WriteAllText(Path.Combine(output,"cases.json"),JsonSerializer.Serialize(new { schema = "rs-h18-oracle/1", oracleSha = "85ec8623", cases },new JsonSerializerOptions { WriteIndented = true }) + "\n");
Console.WriteLine($"oracle: {cases.Count} independent C# outcomes");

static object Project(StaticCore c) => new SortedDictionary<string,object> {
    ["Constants"] = new[] { c.Constants }, ["HullTypes"] = c.HullTypes.Values.ToArray(),
    ["Launchers"] = c.Launchers.Values.ToArray(), ["PartTypes"] = c.PartTypes.Values.ToArray(),
};
// Same canonical contract as frozen RS-H06 Tables.Canon. This tool references
// only Core, avoiding any server/client behavior or test harness modification.
static JsonNode? Canon(object? value)
{
    if (value is JsonNode node) return node.DeepClone();
    if (value is null) return null;
    if (value is double d) return new JsonObject { ["f64"] = BitConverter.DoubleToUInt64Bits(d).ToString("x16") };
    if (value is float f) return new JsonObject { ["f32"] = BitConverter.SingleToUInt32Bits(f).ToString("x8") };
    if (value is string s) return JsonValue.Create(s);
    if (value is bool b) return JsonValue.Create(b);
    if (value.GetType().IsEnum) return JsonValue.Create(Convert.ToInt64(value));
    if (value is byte or sbyte or short or ushort or int or uint or long or ulong) return JsonValue.Create(Convert.ToDecimal(value));
    if (value is IDictionary dict) { var result = new JsonObject(); foreach (DictionaryEntry entry in dict) result[(string)entry.Key] = Canon(entry.Value); return result; }
    if (value is IEnumerable sequence) { var array = new JsonArray(); foreach (var item in sequence) array.Add(Canon(item)); return array; }
    var obj = new JsonObject();
    foreach (var p in value.GetType().GetProperties(BindingFlags.Public|BindingFlags.Instance).Where(p=>p.GetIndexParameters().Length==0).OrderBy(p=>p.Name,StringComparer.Ordinal)) obj[p.Name]=Canon(p.GetValue(value));
    return obj;
}
