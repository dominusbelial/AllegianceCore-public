// MA-045 — numbers for the ruleset modern-1 (docs/PART_DAMAGE_RULES.md). Needs ALLEGIANCE_ARTWORK_PATH.
//
//   ma045-part-damage-lab hulls                       which hulls have part damage, and why the others have none
//   ma045-part-damage-lab shoot [--fights 300]        fighters shoot at four ships until they die
//   ma045-part-damage-lab match --out DIR --ruleset on|off [--seconds 900] [--seed 45] [--size Medium] [--kills 60]
//                                                     bots only, on the Skirmish menu's own host, in real time
using System.Globalization;
using Allegiance.Core;
using Allegiance.Core.Model;
using MA045PartDamageLab;

string Option(string name, string otherwise) => Array.IndexOf(args, name) is var i and >= 0 ? args[i + 1] : otherwise;
int Number(string name, int otherwise) => int.Parse(Option(name, otherwise.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
switch (args.FirstOrDefault())
{
    case "hulls": FiringRange.Hulls(new Shapes(art)); return 0;
    case "shoot": FiringRange.Shoot(new Shapes(art), Number("--fights", 300)); return 0;
    case "match":
        return await BotMatch.RunAsync(Option("--out", ".scratch/ma045/match"), Option("--ruleset", "on") == "on",
            Number("--seconds", 900), Number("--seed", 45), Option("--size", "Medium"), (short)Number("--kills", 60));
    default: Console.Error.WriteLine("say hulls, shoot or match"); return 2;
}
