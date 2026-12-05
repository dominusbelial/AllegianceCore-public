using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Allegiance.Core.Wire;

namespace RsOracle.Bundles;

public sealed record CrcControl(uint Expected, string Source);
public sealed record Input(string Path, string Sha256);
public sealed record Vector(string Id, string Provenance, string Source, string[] NativeCitations, string Role, string Hex, string Sha256);

// The original tests and their assertions execute unchanged except for value-returning
// taps. Expected arrays are retained by reference until test end to include manual writes.
public static class Capture
{
    public static readonly SortedDictionary<string, Vector> Vectors = new(StringComparer.Ordinal);
    private static readonly List<(byte[] Data, string Source, string Role)> Pending = [];
    private static readonly HashSet<byte[]> Produced = new(ReferenceEqualityComparer.Instance);
    public static readonly HashSet<string> ReachedLiterals = new(StringComparer.Ordinal);
    public static string Case = "";
    public static byte[] Production(byte[] data, string source, string role)
    {
        Produced.Add(data); Add(data, source, "csharp-production", role); return data;
    }
    public static byte[] Derived(byte[] data, string source, string role)
    {
        if (role == "literal-array") ReachedLiterals.Add(source);
        Produced.Add(data); Pending.Add((data, source, role)); return data;
    }
    public static byte[] Track(byte[] data, string source, string role)
    {
        if (role == "literal-array") ReachedLiterals.Add(source);
        Pending.Add((data, source, role)); return data;
    }
    public static void Equal(byte[]? expected, byte[]? actual, string source)
    {
        Xunit.Assert.Equal(expected, actual);
        if (expected is not null)
        {
            if (!Pending.Any(p => ReferenceEquals(p.Data, expected))) Produced.Add(expected);
            Pending.Add((expected, source, "asserted-expected"));
        }
    }
    public static void Flush()
    {
        foreach (var (data, source, role) in Pending)
            Add(data, source, Produced.Contains(data) ? "csharp-production" : "hand-worked", role);
        Pending.Clear(); Produced.Clear();
    }
    public static void Add(byte[] data, string source, string provenance, string role, string[]? cites = null)
    {
        cites ??= WireSources.Citations.GetValueOrDefault(source.Split(':')[0], []);
        if (provenance == "hand-worked" && cites.Length != 0) provenance = "literal-native-cited";
        string hash = Program.Hash(data);
        string id = $"{Case}|{source}|{role}|{hash[..12]}";
        Vectors[id] = new(id, provenance, source, cites, role, Convert.ToHexStringLower(data), hash);
    }
}

public static class WireSources
{
    public static readonly Dictionary<string, List<CrcControl>> CrcControls = new(StringComparer.Ordinal);
    public static readonly Dictionary<string, string> CodecSources = new(StringComparer.Ordinal);
    public static readonly List<Input> Inputs = [];
    public static readonly SortedSet<string> LiteralSites = new(StringComparer.Ordinal);
    public static readonly Dictionary<string, string[]> Citations = new(StringComparer.Ordinal);
    public static void Export()
    {
        foreach (var source in Directory.GetFiles(Path.Combine(Program.Root, "src/Allegiance.Core/Wire"), "*.cs", SearchOption.AllDirectories))
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(source));
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                CodecSources.TryAdd(declaration.Identifier.ValueText, Path.GetRelativePath(Program.Root, source).Replace('\\', '/') + ":" + (declaration.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
        }
        var paths = Directory.GetFiles(Path.Combine(Program.Root, "tests/Allegiance.Core.Tests/Wire"), "*.cs").Order(StringComparer.Ordinal).ToArray();
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var trees = paths.Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), options, Path.GetRelativePath(Program.Root, p).Replace('\\', '/'))).ToList();
        foreach (var tree in trees)
        {
            Inputs.Add(new(tree.FilePath, Program.Hash(File.ReadAllBytes(Path.Combine(Program.Root, tree.FilePath)))));
            Citations[tree.FilePath] = NativeCites(tree.ToString());
        }
        // Test sources use SDK implicit usings and the project's global Xunit using.
        trees.Add(CSharpSyntaxTree.ParseText("namespace Allegiance.TestInfra { internal static class Rsh06ExcludedPrivateTests {} }", options));
        trees.Add(CSharpSyntaxTree.ParseText("global using System; global using System.IO; global using System.Linq; global using System.Collections.Generic; global using Xunit;", options));
        var assemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(new[] { typeof(FedPacket).Assembly.Location, typeof(Allegiance.ClientCore.Replay.BattleReplay).Assembly.Location, typeof(Xunit.Assert).Assembly.Location, typeof(Xunit.FactAttribute).Assembly.Location, typeof(Capture).Assembly.Location })
            .Distinct(StringComparer.Ordinal).Select(p => MetadataReference.CreateFromFile(p)).ToArray();
        var compilation = CSharpCompilation.Create("Rsh06WireSources", trees, assemblies,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        // Keep the published scalar CRC expectations in the original tests as
        // the single source of truth too; never recopy their numeric literals.
        foreach (var tree in trees.Where(t => t.FilePath.EndsWith("/FedMsgCrcTests.cs", StringComparison.Ordinal)))
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (call.Expression.ToString() != "Assert.Equal" || call.ArgumentList.Arguments.Count != 2 ||
                    call.Ancestors().OfType<ClassDeclarationSyntax>().First().Identifier.ValueText != "FedMsgCrcTests") continue;
                var constant = model.GetConstantValue(call.ArgumentList.Arguments[0].Expression);
                if (constant is not { HasValue: true, Value: uint expected }) continue;
                string name = call.Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.ValueText;
                if (!CrcControls.TryGetValue(name, out var controls)) CrcControls[name] = controls = [];
                controls.Add(new(expected, tree.FilePath + ":" + (call.GetLocation().GetLineSpan().StartLinePosition.Line + 1)));
            }
        }
        var rewritten = trees.Select(t => CSharpSyntaxTree.Create((CSharpSyntaxNode)new Tap(compilation.GetSemanticModel(t)).Visit(t.GetRoot())!, options, t.FilePath)).ToArray();
        compilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(rewritten);
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);
        int count = 0;
        foreach (var type in assembly.GetTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        foreach (var method in type.GetMethods().OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            if (!method.IsDefined(typeof(Xunit.FactAttribute), true) && !method.IsDefined(typeof(Xunit.TheoryAttribute), true)) continue;
            var cases = method.GetCustomAttributes<Xunit.InlineDataAttribute>().Select(a => a.GetData(method).Single()).ToArray();
            if (cases.Length == 0) cases = [Array.Empty<object>()];
            for (int i = 0; i < cases.Length; i++)
            {
                Capture.Case = $"{type.Name}.{method.Name}[{i}]";
                var parameters = method.GetParameters();
                var arguments = cases[i].Select((value, index) => value is null || parameters[index].ParameterType.IsInstanceOfType(value) ? value : parameters[index].ParameterType.IsEnum ? Enum.ToObject(parameters[index].ParameterType, value) : Convert.ChangeType(value, parameters[index].ParameterType, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                try { method.Invoke(Activator.CreateInstance(type), arguments); }
                catch (TargetInvocationException e) { throw new InvalidOperationException(Capture.Case, e.InnerException); }
                Capture.Flush(); count++;
            }
        }
        foreach (var plan in Directory.GetFiles(Path.Combine(Program.Root, "data/showcase-plans/PCore001"), "*.json").Order(StringComparer.Ordinal))
            Inputs.Add(new(Path.GetRelativePath(Program.Root, plan).Replace('\\', '/'), Program.Hash(File.ReadAllBytes(plan))));
        foreach (var source in Directory.GetFiles(Path.Combine(Program.Root, "src/Allegiance.Core/Model"), "ResearchPlan*.cs").Order(StringComparer.Ordinal))
            Inputs.Add(new(Path.GetRelativePath(Program.Root, source).Replace('\\', '/'), Program.Hash(File.ReadAllBytes(source))));
        Program.Write("source-vectors.json", Capture.Vectors.Values);
        Program.Write("literal-sites.json", LiteralSites.Select(source => new { source, status = Capture.ReachedLiterals.Contains(source) ? "exported" : "unreached" }));
        if (LiteralSites.Any(source => !Capture.ReachedLiterals.Contains(source))) throw new InvalidOperationException("Unreached byte literal sites: " + string.Join(", ", LiteralSites.Except(Capture.ReachedLiterals)));
        Program.Write("source-coverage.json", new { files = paths.Length, testCases = count,
            excluded = new[] { "ExportWarpWireTests.ExportWarp_RealMap_WireCarriesPartnerWarpId_NativeParity: private corpus; --private exports table manifests, not this live-world test" },
            extraction = "Roslyn semantic all semantically typed byte[]/Span<byte>/ReadOnlySpan<byte> array/collection literals, byte[] locals, equality expectations and production Encode/EncodeBody/Pack calls. Original assertions execute; copied-harness Directory.GetFiles discovery is ordinally sorted to resolve authored-plan ties deterministically; no copied literals." });
    }
    public static string[] NativeCites(string text) => System.Text.RegularExpressions.Regex.Matches(text,
        @"(?:[A-Za-z_][A-Za-z0-9_./]*\.(?:cpp|CPP|h|H|idl)):\d+(?:[-–]\d+)?")
        .Select(m => m.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    private sealed class Tap(SemanticModel model) : CSharpSyntaxRewriter
    {
        private static string Quote(string value) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, true);
        private static bool IsBytes(ITypeSymbol? type) => type is IArrayTypeSymbol a && a.ElementType.SpecialType == SpecialType.System_Byte;
        private static bool IsByteBuffer(ITypeSymbol? type) => IsBytes(type) || type is INamedTypeSymbol named &&
            named.ContainingNamespace.ToString() == "System" && named.Name is "Span" or "ReadOnlySpan" &&
            named.TypeArguments.Length == 1 && named.TypeArguments[0].SpecialType == SpecialType.System_Byte;
        private static string Location(SyntaxNode node) => $"{node.SyntaxTree.FilePath}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
        public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            if (node.AttributeLists.ToString().Contains("SkippableFact", StringComparison.Ordinal)) return null;
            return base.VisitMethodDeclaration(node);
        }
        private SyntaxNode Literal(ExpressionSyntax original, ExpressionSyntax visited)
        {
            if (!IsByteBuffer(model.GetTypeInfo(original).ConvertedType)) return visited;
            string source = Location(original); LiteralSites.Add(source);
            var initializer = original is ArrayCreationExpressionSyntax array ? array.Initializer : original as InitializerExpressionSyntax;
            bool constants = initializer is not null && initializer.Expressions.All(e => model.GetConstantValue(e).HasValue);
            if (original is CollectionExpressionSyntax collection)
                constants = collection.Elements.All(e => e is ExpressionElementSyntax element && model.GetConstantValue(element.Expression).HasValue);
            string? variable = original.Ancestors().OfType<VariableDeclaratorSyntax>().FirstOrDefault()?.Identifier.ValueText;
            bool golden = variable is "exp" or "expected" || original.Ancestors().OfType<ClassDeclarationSyntax>().Any(c => c.Identifier.ValueText == "ByteBuf");
            string tap = constants || golden ? "Track" : "Derived";
            string expr = visited is InitializerExpressionSyntax ? "new byte[] " + visited : visited.ToString();
            return SyntaxFactory.ParseExpression($"global::RsOracle.Bundles.Capture.{tap}((byte[])({expr}), {Quote(source)}, \"literal-array\")");
        }
        public override SyntaxNode? VisitArrayCreationExpression(ArrayCreationExpressionSyntax node) => Literal(node, (ExpressionSyntax)base.VisitArrayCreationExpression(node)!);
        public override SyntaxNode? VisitCollectionExpression(CollectionExpressionSyntax node) => Literal(node, (ExpressionSyntax)base.VisitCollectionExpression(node)!);
        public override SyntaxNode? VisitInitializerExpression(InitializerExpressionSyntax node)
        {
            var visited = (ExpressionSyntax)base.VisitInitializerExpression(node)!;
            // A bare byte[] initializer is legal only on a declaration; other
            // initializer syntax must remain structurally inside its new-expression.
            return node.Parent is EqualsValueClauseSyntax ? Literal(node, visited) : visited;
        }
        public override SyntaxNode? VisitVariableDeclarator(VariableDeclaratorSyntax node)
        {
            var visited = (VariableDeclaratorSyntax)base.VisitVariableDeclarator(node)!;
            if (node.Initializer is null || model.GetDeclaredSymbol(node) is not ILocalSymbol local || !IsBytes(local.Type)) return visited;
            if (node.Initializer.Value is ArrayCreationExpressionSyntax or CollectionExpressionSyntax or InitializerExpressionSyntax) return visited;
            // Production buffers are tapped at the call; keep the other local buffers
            // for handwritten and declarative-builder cases, including mutations.
            if (node.Initializer.Value.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(n => n.Expression.ToString().EndsWith(".Encode", StringComparison.Ordinal))) return visited;
            bool independent = node.Initializer.Value is InvocationExpressionSyntax call &&
                (call.Expression.ToString() == "ByteBuf.Build" || call.Expression.ToString().EndsWith(".GetBytes", StringComparison.Ordinal) && call.ArgumentList.Arguments.All(a => model.GetConstantValue(a.Expression).HasValue));
            string tap = independent ? "Track" : "Derived";
            string expression = visited.Initializer!.Value is InitializerExpressionSyntax ? "new byte[] " + visited.Initializer.Value : visited.Initializer.Value.ToString();
            return visited.WithInitializer(visited.Initializer!.WithValue(SyntaxFactory.ParseExpression(
                $"global::RsOracle.Bundles.Capture.{tap}((byte[])({expression}), {Quote(Location(node))}, {Quote("local:" + node.Identifier.ValueText)})")));
        }
        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var visited = (InvocationExpressionSyntax)base.VisitInvocationExpression(node)!;
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol method) return visited;
            if (method.Name == "GetFiles" && method.ContainingType.ToDisplayString() == "System.IO.Directory")
                return SyntaxFactory.ParseExpression($"global::System.Linq.Enumerable.ToArray(global::System.Linq.Enumerable.Order({visited}, global::System.StringComparer.Ordinal))");
            if (method.Name == "Equal" && method.ContainingType.Name == "Assert" && node.ArgumentList.Arguments.Count == 2 && IsBytes(model.GetTypeInfo(node.ArgumentList.Arguments[0].Expression).Type))
                return SyntaxFactory.ParseExpression($"global::RsOracle.Bundles.Capture.Equal({visited.ArgumentList.Arguments[0]}, {visited.ArgumentList.Arguments[1]}, {Quote(Location(node))})");
            if (IsBytes(method.ReturnType) && method.ContainingNamespace.ToString() == "Allegiance.Core.Wire" && method.Name is "Encode" or "EncodeBody" or "Pack")
                return SyntaxFactory.ParseExpression($"global::RsOracle.Bundles.Capture.Production({visited}, {Quote(Location(node))}, {Quote(method.ContainingType.Name + "." + method.Name)})");
            return visited;
        }
    }
}
