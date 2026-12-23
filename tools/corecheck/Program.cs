using Allegiance.Tools.CoreCheck;

return CoreCheckCli.Run(args, Console.Out, Console.Error);

namespace Allegiance.Tools.CoreCheck
{
    /// <summary>
    ///   corecheck check   &lt;core&gt; [--art &lt;folder&gt;]   everything wrong with a core (exit 1 when there are errors)
    ///   corecheck compare &lt;old&gt; &lt;new&gt;              what changed between two cores
    /// A core is an .igc file or a folder of text tables. Guide: docs/CORE_CHECKER.md (MA-049, MA-050).
    /// </summary>
    public static class CoreCheckCli
    {
        public const int Ok = 0, HasErrors = 1, Usage = 2;

        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            if (args is ["check", _] or ["check", _, "--art", _])
            {
                string? art = args.Length == 4 ? args[3] : null;
                if (art is not null && !Directory.Exists(art)) { error.WriteLine($"There is no folder called '{art}'."); return Usage; }
                return Check(args[1], art, output);
            }
            if (args is ["compare", var a, var b]) return Compare(a, b, output, error);
            error.WriteLine("Use one of:\n  corecheck check <core> [--art <artwork folder>]\n  corecheck compare <old core> <new core>\n" +
                "A core is an .igc file, or a folder of tables made by core2txt.");
            return Usage;
        }

        /// <summary>A faction starts with dozens of techs, so a long list only names the ones that came or went.</summary>
        private static string OldToNew(Change c)
        {
            if (!CoreItems.IsTech(c.Column) || Math.Max(c.Old.Length, c.New.Length) < 40) return $"{c.Old} -> {c.New}";
            string[] old = Numbers(c.Old), now = Numbers(c.New);
            return string.Join("; ", new[] { ("added ", now.Except(old).ToArray()), ("removed ", old.Except(now).ToArray()) }
                .Where(x => x.Item2.Length > 0).Select(x => x.Item1 + string.Join(", ", x.Item2)));

            static string[] Numbers(string techs) => techs.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Where(t => char.IsAsciiDigit(t[0])).ToArray();
        }

        private static int Check(string core, string? art, TextWriter output)
        {
            var problems = CoreChecker.Check(core, art);
            int errors = problems.Count(p => p.Rule.IsError), warnings = problems.Count - errors;
            Section("ERRORS: the game refuses these, or cannot use them", true);
            Section("WARNINGS: the core works, but look at these", false);
            output.WriteLine($"{Name(core)}: {Count(errors, "error")}, {Count(warnings, "warning")}.");
            return errors > 0 ? HasErrors : Ok;

            void Section(string title, bool isError)
            {
                var sections = problems.Where(p => p.Rule.IsError == isError).GroupBy(p => p.Rule).OrderBy(g => CoreChecker.Rules.ToList().IndexOf(g.Key)).ToList();
                if (sections.Count == 0) return;
                output.WriteLine(title);
                foreach (var g in sections)
                {
                    output.WriteLine($"\n  {g.Key.Heading} ({g.Count()})");
                    // Fifty parts waiting for the same tech are one thing to read, not fifty.
                    var groups = g.GroupBy(p => (p.What, p.Good)).ToList();
                    bool oneGood = groups.Count > 1 && groups.All(x => x.Key.Good == groups[0].Key.Good);
                    if (oneGood) output.WriteLine($"  Good: {groups[0].Key.Good}.");
                    foreach (var same in groups)
                    {
                        output.WriteLine(same.Count() == 1 ? $"  - {same.First().Item}: {same.Key.What}."
                            : $"  - {same.Key.What}:\n      {string.Join("\n      ", same.Select(p => p.Item))}");
                        if (!oneGood) output.WriteLine($"    Good: {same.Key.Good}.");
                    }
                }
                output.WriteLine();
            }
        }

        private static int Compare(string a, string b, TextWriter output, TextWriter error)
        {
            List<Change> changes;
            string reading = a;
            try
            {
                var old = CoreComparer.Load(a);
                reading = b;
                changes = CoreComparer.Compare(old, CoreComparer.Load(b));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                error.WriteLine($"{Name(reading)} cannot be compared: {e.Message}");
                return HasErrors;
            }
            foreach (var kind in changes.GroupBy(c => c.Kind))
            {
                output.WriteLine($"{kind.Key} ({kind.Count()})");
                foreach (var c in kind)
                    output.WriteLine(c.Column.Length == 0 ? $"  {c.Item}: {c.New}" : $"  {c.Item}: {c.Column}: {OldToNew(c)}");
                output.WriteLine();
            }
            output.WriteLine(changes.Count == 0 ? "No difference." : $"{Count(changes.Count, "change")} from {Name(a)} to {Name(b)}.");
            return Ok;
        }

        private static string Name(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{(n == 0 ? "no" : n)} {what}s";
    }
}
