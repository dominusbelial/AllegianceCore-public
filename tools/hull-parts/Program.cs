// MA044B — names the collision parts of hulls from their engine points and weapon mounts (HullPartRule).
//
//   dotnet run --project tools/hull-parts -- 162 124 144     the parts of these hulls, in ship units
//   dotnet run --project tools/hull-parts -- all [--tsv]     every flyable hull of the stock core, and the totals
//
// Needs the original artwork (ALLEGIANCE_ARTWORK_PATH). Hull ids are those of PCore001.igc.
using System.Globalization;
using Allegiance.Core;
using Allegiance.Tools.HullParts;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 0 || (args[0] != "all" && !args.All(a => short.TryParse(a, out _))))
{
    Console.Error.WriteLine("usage: hull-parts HULL_ID... | all [--tsv]");
    return 2;
}
string root = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
var core = HullReport.LoadCore(root);
if (args[0] != "all")
{
    foreach (string id in args)
    {
        if (!core.HullTypes.TryGetValue(short.Parse(id), out var hull) || HullReport.Read(root, hull) is not { } r)
        {
            Console.Error.WriteLine($"hull {id}: not in the core, or no collision file");
            return 1;
        }
        Console.WriteLine($"{hull.Name} (hull {id}, {hull.ModelName}, length {hull.Length}): {r.Parts.Length} parts, {r.Engines.Length} engine points, "
            + $"{r.Weapons.Length} weapon mounts, {r.MountsWithoutFrame} mounts without a frame; drawn at {r.DrawnScale:F3} of the collision shape's scale");
        for (int i = 0; i < r.Engines.Length; i++) Console.WriteLine($"  engine point {i}: {Text(r.Engines[i] * r.Scale)}");
        foreach (var w in r.Weapons) Console.WriteLine($"  mount {w.Index} {w.Frame} ({(w.Fixed ? "fixed" : "turret")}): {Text(w.At * r.Scale)}");
        foreach (var p in r.Parts)
            Console.WriteLine($"  part {p.Index}: {r.Names[p.Index],-8} volume {p.VolumeShare:P0}  box {Text(p.Min * r.Scale)} to {Text(p.Max * r.Scale)}  "
                + $"engine points at {Percent(p.EngineDistances)}  mounts at {Percent(p.WeaponDistances)} of the radius");

        string Percent(IEnumerable<double> d) => "[" + string.Join(", ", d.Select(x => $"{100 * x / r.Cvh.Radius:F0}%")) + "]";
    }
    return 0;
}

var flyable = core.HullTypes.Values.Where(HullReport.IsFlyable).OrderBy(h => h.HullId).ToArray();
var read = flyable.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(h => HullReport.Read(root, h)).ToArray();
var hulls = read.OfType<HullReport>().ToArray();
if (args.Contains("--tsv"))
{
    Console.WriteLine("hull\tname\tmodel\tparts\tengine points\tmounts\tmounts without frame\tnames");
    foreach (var r in hulls)
        Console.WriteLine($"{r.Hull.HullId}\t{r.Hull.Name}\t{r.Hull.ModelName}\t{r.Parts.Length}\t{r.Engines.Length}\t{r.Weapons.Length}\t{r.MountsWithoutFrame}\t{string.Join(",", r.Names)}");
    return 0;
}
bool Has(HullReport r, PartName name) => r.Names.Contains(name);
void Line(string what, Func<HullReport, bool> test) =>
    Console.WriteLine($"{what,-58}{hulls.Count(test),5} hulls {hulls.Where(test).Select(r => r.Hull.ModelName).Distinct().Count(),5} models");
Console.WriteLine($"{core.HullTypes.Count} hulls in the core, {flyable.Length} flyable, {read.Count(r => r is null)} of those without a collision file");
Line("flyable, with a collision file", _ => true);
Line("one part", r => r.Parts.Length == 1);
Line("several parts", r => r.Parts.Length > 1);
Line("clear engine part", r => Has(r, PartName.Engine));
Line("clear weapon part", r => Has(r, PartName.Weapon));
Line("both", r => Has(r, PartName.Engine) && Has(r, PartName.Weapon));
Line("neither", r => !Has(r, PartName.Engine) && !Has(r, PartName.Weapon));
Line("no engine point in the model", r => r.Engines.Length == 0);
Line("no weapon mount in the core", r => r.Hull.Hardpoints.Length == 0);
Line("weapon mounts, but none has a frame", r => r.Hull.Hardpoints.Length > 0 && r.Weapons.Length == 0);
Line("engine points and mounts known", r => r.Gap is not null);
Line("  and at least 25% of the radius apart", r => r.Gap >= 0.25);

// How much hangs on the limits: hulls with an engine part / a weapon part / both, and the hulls whose names change.
Console.WriteLine("\nother limits:");
var limits = HullPartRule.Limits;
Vary("engine points where the game draws the glow", r => HullPartRule.Name(
    HullPartFacts.Measure(r.Cvh, [.. r.Engines.Select(e => e * r.DrawnScale)], r.Weapons), r.Cvh.Radius));
foreach (var (what, other) in new[] { ("near and far x 0.5", limits with { Near = .025, Far = .05 }), ("near and far x 1.5", limits with { Near = .075, Far = .15 }),
    ("near and far x 2", limits with { Near = .10, Far = .20 }), ("margin 0", limits with { Margin = 0 }), ("margin x 2", limits with { Margin = .04 }),
    ("main hull 40%", limits with { MainHull = .4 }), ("main hull 66%", limits with { MainHull = .66 }) })
    Vary(what, r => HullPartRule.Name(r.Parts, r.Cvh.Radius, other));

void Vary(string what, Func<HullReport, PartName[]> name)
{
    var several = hulls.Where(r => r.Parts.Length > 1).Select(r => (r, names: name(r))).ToArray();
    Console.WriteLine($"  {what,-46} engine {several.Count(x => x.names.Contains(PartName.Engine)),3}, weapon {several.Count(x => x.names.Contains(PartName.Weapon)),3}, "
        + $"both {several.Count(x => x.names.Contains(PartName.Engine) && x.names.Contains(PartName.Weapon)),3}; {several.Count(x => !x.names.SequenceEqual(x.r.Names))} hulls get other names"
        + (several.Where(x => x.r.Hull.HullId is 162 or 124 or 144 && !x.names.SequenceEqual(x.r.Names)).Select(x => $"; {x.r.Hull.ModelName}: {string.Join(",", x.names)}") is var three ? string.Concat(three) : ""));
}
Console.WriteLine("\nhulls with several parts:");
foreach (var r in hulls.Where(r => r.Parts.Length > 1))
    Console.WriteLine($"  {r.Hull.HullId,4} {r.Hull.Name,-26}{r.Hull.ModelName,-14} engine {r.Names.Count(n => n == PartName.Engine)}, weapon {r.Names.Count(n => n == PartName.Weapon)}, "
        + $"body {r.Names.Count(n => n == PartName.Body)}, unknown {r.Names.Count(n => n == PartName.Unknown)}  ({r.Engines.Length} engine points, {r.Weapons.Length} mounts, {r.MountsWithoutFrame} without a frame)");
return 0;

static string Text(Allegiance.Core.Collision.Vector3 v) => $"({v.X:F1}, {v.Y:F1}, {v.Z:F1})";
