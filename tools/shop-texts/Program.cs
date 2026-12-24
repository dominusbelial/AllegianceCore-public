using System.Globalization;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Tools.ShopTexts;

return ShopTextsCli.Run(args, Console.Out, Console.Error);

namespace Allegiance.Tools.ShopTexts
{
    using Texts = ClientCore.MonoGame.Rendering.ShopTexts;

    /// <summary>
    ///   shop-texts check  [core.igc]   compare docs/shop-texts/iron-coalition.tsv with the core; exit 1 when a sentence needs a look
    ///   shop-texts write  [core.igc]   write that check table again, after the sentences were looked at
    ///   shop-texts report [core.igc]   the sentences as Markdown tables, for a person to read
    /// Without a core it takes PCore001.igc from ALLEGIANCE_ARTWORK_PATH. Run from the repository root.
    /// </summary>
    public static class ShopTextsCli
    {
        public const string TablePath = "docs/shop-texts/iron-coalition.tsv";
        private const string Header = "kind\titem\tnumber\tsentence\tthe core says\trule in the code";

        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            if (args is not ([("check" or "write" or "report"), _] or ["check" or "write" or "report"]))
            {
                error.WriteLine("Use: shop-texts check|write|report [core.igc]");
                return 2;
            }
            string path = args.Length > 1 ? args[1] : Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), ShopCatalog.CoreFileName);
            var core = StaticCore.Load(IgcReader.ParseFile(path));
            if (args[0] == "report") { output.Write(Report(core)); return 0; }
            var problems = Problems(core);
            foreach (string problem in problems) output.WriteLine(problem);
            if (args[0] == "write")
            {
                if (problems.Count > 0) return 1;
                Directory.CreateDirectory(Path.GetDirectoryName(TablePath)!);
                File.WriteAllText(TablePath, Table(core));
                output.WriteLine($"wrote {TablePath}");
                return 0;
            }
            var changes = Changes(File.ReadAllText(TablePath), Table(core));
            foreach (string change in changes) output.WriteLine(change);
            output.WriteLine($"{problems.Count + changes.Count} to look at");
            return problems.Count + changes.Count > 0 ? 1 : 0;
        }

        /// <summary>Items without a line, lines without an item, and claims that the core does not support.</summary>
        public static IReadOnlyList<string> Problems(StaticCore core) => Problems(core, Texts.Lines);

        public static IReadOnlyList<string> Problems(StaticCore core, IReadOnlyList<ShopTextLine> lines)
        {
            var facts = new ShopFacts(core);
            var problems = new List<string>();
            foreach (var item in facts.Items.Where(i => !lines.Any(l => l.Kind == i.Kind && l.Name == i.Name)))
                problems.Add($"{item.Kind} \"{item.Name}\" has no sentence and is not listed as missing");
            foreach (var line in lines)
            {
                if (facts.Find(line.Kind, line.Name) is not { } item) { problems.Add($"{line.Kind} \"{line.Name}\" is not in the core"); continue; }
                if (line.Sentence.Length == 0) continue;
                try
                {
                    foreach (var fact in facts.Check(item, line.Basis).Where(f => !f.Holds))
                        problems.Add($"{line.Kind} \"{line.Name}\": \"{line.Sentence}\" is not supported: {fact.Text}");
                }
                catch (InvalidDataException e) { problems.Add($"{line.Kind} \"{line.Name}\": {e.Message}"); }
            }
            return problems;
        }

        public static string Table(StaticCore core)
        {
            var facts = new ShopFacts(core);
            return Header + "\n" + string.Concat(Texts.Lines.Select(l => (Line: l, Item: facts.Find(l.Kind, l.Name))).Where(x => x.Item is not null).Select(x =>
                $"{x.Line.Kind}\t{x.Line.Name}\t{x.Item!.Value.Id}\t{(x.Line.Sentence.Length > 0 ? x.Line.Sentence : "(missing)")}\t"
                + $"{string.Join("; ", facts.Check(x.Item.Value, x.Line.Basis).Select(f => f.Text))}\t{x.Line.Rule}\n"));
        }

        /// <summary>The rows that differ, each naming the sentence that somebody has to read again.</summary>
        public static IReadOnlyList<string> Changes(string before, string now)
        {
            static Dictionary<string, string[]> Rows(string table) => table.Split('\n').Skip(1).Where(r => r.Length > 0)
                .Select(r => r.TrimEnd('\r').Split('\t')).ToDictionary(c => c[0] + " \"" + c[1] + "\"");
            var old = Rows(before);
            var rows = Rows(now);
            return [.. rows.Where(r => !old.ContainsKey(r.Key)).Select(r => $"{r.Key} is not in the check table"),
                .. old.Where(r => !rows.ContainsKey(r.Key)).Select(r => $"{r.Key} is in the check table, but has no line or no item"),
                .. rows.Where(r => old.TryGetValue(r.Key, out var was) && !was.SequenceEqual(r.Value))
                    .Select(r => $"look again at {r.Key}: \"{r.Value[3]}\"\n    was: {string.Join(" | ", old[r.Key].Skip(2))}\n    now: {string.Join(" | ", r.Value.Skip(2))}")];
        }

        public static string Report(StaticCore core)
        {
            var facts = new ShopFacts(core);
            var text = new StringWriter { NewLine = "\n" };
            foreach (var group in Texts.Lines.GroupBy(l => l.Kind))
            {
                text.WriteLine($"\n### {group.Key switch { ShopTextKind.Ship => "Ships", ShopTextKind.Part => "Parts", ShopTextKind.Tech => "Technologies", ShopTextKind.Station => "Stations", _ => "Drones" }}\n");
                text.WriteLine("| Item | Sentence | The core says | Unsure |\n|---|---|---|---|");
                foreach (var line in group)
                    if (facts.Find(line.Kind, line.Name) is { } item)
                        text.WriteLine($"| {line.Name} | {(line.Sentence.Length > 0 ? line.Sentence : "**missing**")} | "
                            + $"{string.Join("; ", facts.Check(item, line.Basis).Select(f => f.Text))}{(line.Rule.Length > 0 ? $" ({line.Rule})" : "")} | {line.Doubt} |");
            }
            return text.ToString();
        }
    }
}
