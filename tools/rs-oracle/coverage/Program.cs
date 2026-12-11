using System.Diagnostics;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Roslyn syntax, rather than regular expressions, distinguishes declarations
// from invocations, comments, strings, multiline signatures and local functions.
// All Core declarations are deliberately included: a conservative superset also
// covers delegates, reflection and virtual calls that a static call graph misses.
internal static class Program
{
    private sealed record Entry(string Id, string Path, int Line, string Kind, string Type,
        string Name, string Signature, string[] Labels);

    private static string Compact(SyntaxNode? node) => node?.WithoutTrivia().NormalizeWhitespace().ToFullString() ?? "";
    private static string TypeName(SyntaxNode node) => string.Join(".", node.Ancestors()
        .OfType<BaseTypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.ValueText));

    private static (string Kind, string Name, string Signature)? Declaration(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax n => ("method", n.Identifier.ValueText,
            Compact(n.ExplicitInterfaceSpecifier) + n.Identifier.ValueText + Compact(n.TypeParameterList) + Parameters(n.ParameterList)),
        ConstructorDeclarationSyntax n => ("constructor", n.Identifier.ValueText,
            (n.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static " : "") + n.Identifier.ValueText + Parameters(n.ParameterList)),
        DestructorDeclarationSyntax n => ("destructor", n.Identifier.ValueText, "~" + n.Identifier.ValueText + "()"),
        OperatorDeclarationSyntax n => ("operator", n.OperatorToken.ValueText, "operator " + n.OperatorToken.ValueText + Parameters(n.ParameterList)),
        ConversionOperatorDeclarationSyntax n => ("conversion", Compact(n.Type), n.ImplicitOrExplicitKeyword.ValueText + " " + Compact(n.Type) + Parameters(n.ParameterList)),
        LocalFunctionStatementSyntax n => ("local-function", n.Identifier.ValueText,
            n.Identifier.ValueText + Compact(n.TypeParameterList) + Parameters(n.ParameterList)),
        PropertyDeclarationSyntax n => ("property", n.Identifier.ValueText, Compact(n.ExplicitInterfaceSpecifier) + n.Identifier.ValueText),
        IndexerDeclarationSyntax n => ("indexer", "this", "this" + Compact(n.ParameterList)),
        EventDeclarationSyntax n => ("event", n.Identifier.ValueText, Compact(n.ExplicitInterfaceSpecifier) + n.Identifier.ValueText),
        AccessorDeclarationSyntax n => ("accessor", n.Keyword.ValueText,
            (n.Parent?.Parent switch
            {
                PropertyDeclarationSyntax p => Compact(p.ExplicitInterfaceSpecifier) + p.Identifier.ValueText,
                IndexerDeclarationSyntax p => "this" + Compact(p.ParameterList),
                EventDeclarationSyntax p => p.Identifier.ValueText,
                _ => throw new InvalidOperationException("unknown accessor parent"),
            }) + "." + n.Keyword.ValueText),
        VariableDeclaratorSyntax n when n.Parent?.Parent is BaseFieldDeclarationSyntax =>
            ("field", n.Identifier.ValueText, n.Identifier.ValueText),
        EnumMemberDeclarationSyntax n => ("enum-value", n.Identifier.ValueText, n.Identifier.ValueText),
        BaseTypeDeclarationSyntax n => ("type", n.Identifier.ValueText, TypeSignature(n)),
        DelegateDeclarationSyntax n => ("delegate", n.Identifier.ValueText,
            n.Identifier.ValueText + Compact(n.TypeParameterList) + Parameters(n.ParameterList)),
        GlobalStatementSyntax n => ("entrypoint", "top-level", "top-level@" + n.SpanStart),
        IfStatementSyntax n when n.Condition is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression } test
            && test.Left.ToString() == "fmid" && test.Right is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Fmid" } member =>
            ("wire-handler", member.Expression.ToString(), member.Expression + ".Fmid"),
        CaseSwitchLabelSyntax { Value: LiteralExpressionSyntax n } label
            when n.IsKind(SyntaxKind.StringLiteralExpression) && label.Ancestors().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "ApplyCli") =>
            ("cli-label", "--" + n.Token.ValueText, "--" + n.Token.ValueText),
        LiteralExpressionSyntax n when n.IsKind(SyntaxKind.StringLiteralExpression)
            && n.Token.ValueText is "--config" or "--config="
            && n.Ancestors().OfType<ClassDeclarationSyntax>().Any(c => c.Identifier.ValueText == "ServerConfigArguments") =>
            ("cli-label", "--config", "--config"),
        LiteralExpressionSyntax n when n.IsKind(SyntaxKind.StringLiteralExpression)
            && n.Token.ValueText.StartsWith("ALLEGIANCE_", StringComparison.Ordinal)
            && n.Token.ValueText.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_') =>
            ("config-input", n.Token.ValueText, n.Token.ValueText),
        _ => null,
    };

    private static string Parameters(ParameterListSyntax list) => "(" + string.Join(",", list.Parameters
        .Select(p => string.Join(" ", p.Modifiers.Select(m => m.ValueText).Append(Compact(p.Type))).Trim())) + ")";

    private static string TypeSignature(BaseTypeDeclarationSyntax declaration)
    {
        var type = declaration as TypeDeclarationSyntax;
        return declaration.Identifier.ValueText + Compact(type?.TypeParameterList)
            + (type?.ParameterList is { } parameters ? Parameters(parameters) : "");
    }

    private static IEnumerable<SyntaxTree> Variants(string text, string path)
    {
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var first = CSharpSyntaxTree.ParseText(text, options, path);
        var symbols = first.GetRoot().DescendantTrivia(descendIntoTrivia: true)
            .Select(t => t.GetStructure()).Select(n => n switch
            {
                IfDirectiveTriviaSyntax d => d.Condition,
                ElifDirectiveTriviaSyntax d => d.Condition,
                _ => null,
            }).OfType<ExpressionSyntax>().SelectMany(n => n.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            .Select(n => n.Identifier.ValueText).Distinct().Order(StringComparer.Ordinal).ToArray();
        if (symbols.Length > 12) throw new InvalidOperationException(path + ": too many conditional symbols for exhaustive source inventory");
        yield return first;
        for (int bits = 1; bits < (1 << symbols.Length); bits++)
            yield return CSharpSyntaxTree.ParseText(text, options.WithPreprocessorSymbols(symbols
                .Where((_, index) => (bits & (1 << index)) != 0)), path);
    }

    public static int Main(string[] args)
    {
        if (args.Length != 1 && args.Length != 4) throw new ArgumentException("coverage-scan <repository-root> [--overlay relative-path replacement-file]");
        if (args.Length == 4 && args[1] != "--overlay") throw new ArgumentException("expected --overlay");
        var root = Path.GetFullPath(args[0]);
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true };
        foreach (var value in new[] { "ls-files", "-z", "--", "src/Allegiance.Server/**/*.cs", "src/Allegiance.Server/*.cs",
            "src/Allegiance.Core/**/*.cs", "src/Allegiance.Core/*.cs" }) start.ArgumentList.Add(value);
        using var git = Process.Start(start)!;
        var paths = git.StandardOutput.ReadToEnd().Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct().Order(StringComparer.Ordinal).ToArray();
        git.WaitForExit();
        if (git.ExitCode != 0 || paths.Length == 0) throw new InvalidOperationException("tracked C# inventory failed");
        var entries = new List<Entry>();
        var commands = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var input = args.Length == 4 && path == args[2] ? args[3] : Path.Combine(root, path);
            foreach (var tree in Variants(File.ReadAllText(input), path))
            {
                int variantStart = entries.Count;
                var syntax = tree.GetRoot();
                var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
                if (errors.Length != 0) throw new InvalidOperationException(path + ": " + string.Join("; ", errors.Select(e => e.ToString())));
                foreach (var node in syntax.DescendantNodes())
                {
                    if (Declaration(node) is not { } declaration) continue;
                    var (kind, name, signature) = declaration;
                    // Local functions in separate methods may have the same signature.
                    var outer = string.Join("/", node.Ancestors().Where(a => a is MethodDeclarationSyntax or LocalFunctionStatementSyntax or ConstructorDeclarationSyntax)
                        .Reverse().Select(a => Declaration(a)!.Value.Signature));
                    var type = TypeName(node);
                    var ns = string.Join(".", node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => Compact(n.Name)));
                    var id = path + "::" + ns + "." + type + "::" + kind + ":" + (outer.Length == 0 ? "" : outer + "/") + signature;
                    var labels = node is MethodDeclarationSyntax { Identifier.ValueText: "ExecuteConsoleCommand" }
                        ? node.DescendantNodes().OfType<CaseSwitchLabelSyntax>().Select(n => n.Value)
                            .Concat(node.DescendantNodes().OfType<ConstantPatternSyntax>().Select(n => n.Expression))
                            .OfType<LiteralExpressionSyntax>().Where(n => n.IsKind(SyntaxKind.StringLiteralExpression))
                            .Select(n => n.Token.ValueText).Distinct().Order(StringComparer.Ordinal).ToArray()
                        : [];
                    foreach (var label in labels) commands.Add(label);
                    entries.Add(new Entry(id, path, tree.GetLineSpan(node.Span).StartLinePosition.Line + 1, kind, type, name, signature, labels));
                }
                var duplicates = entries.Skip(variantStart).GroupBy(e => e.Id)
                    .Where(g => g.Count() != 1 && g.First().Kind is not ("type" or "config-input" or "cli-label")).ToArray();
                if (duplicates.Length != 0) throw new InvalidOperationException("duplicate declaration IDs: " + string.Join("; ", duplicates.Select(g => g.Key)));
            }
        }
        // Same contract in several preprocessor variants shares one assignment.
        // Partial types remain distinct by source file; members stay individual.
        entries = entries.DistinctBy(e => e.Id).ToList();
        Console.WriteLine(JsonSerializer.Serialize(new { files = paths, declarations = entries.OrderBy(e => e.Id, StringComparer.Ordinal), commands },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }));
        return 0;
    }
}
