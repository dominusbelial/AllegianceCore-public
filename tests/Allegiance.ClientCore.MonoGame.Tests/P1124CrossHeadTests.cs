using System.Reflection;
using System.Runtime.Loader;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class P1124CrossHeadTests
{
    // Isolate KNI and MonoGame (which deliberately define the same API names),
    // while exercising the production Game1 builder methods in both assemblies.
    private sealed class BrowserContext(string entry) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(entry);
        protected override Assembly? Load(AssemblyName name) => _resolver.ResolveAssemblyToPath(name) is { } path
            ? LoadFromAssemblyPath(path) : null;
    }

    [Theory]
    [InlineData("flight", "Classic")]
    [InlineData("flight", "Modern")]
    [InlineData("docked", "Classic")]
    [InlineData("docked", "Modern")]
    [InlineData("order", "Classic")]
    [InlineData("order", "Modern")]
    [InlineData("ballot", "Classic")]
    [InlineData("ballot", "Modern")]
    [InlineData("countdown", "Classic")]
    [InlineData("countdown", "Modern")]
    [InlineData("boarded", "Classic")]
    [InlineData("boarded", "Modern")]
    public void Actual_desktop_and_browser_C1_models_and_minimap_inputs_are_equal(string scenario, string style)
    {
        string root = P1124HudWiringTests.RepositoryRoot();
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string entry = Path.Combine(root, "tests", "Allegiance.ClientCore.Game.Browser.Tests", "bin", configuration,
            "net10.0", "Allegiance.ClientCore.Game.Browser.Tests.dll");
        Assert.True(File.Exists(entry), "The build-only browser-test project reference must produce the second head.");
        var context = new BrowserContext(entry);
        try
        {
            var assembly = context.LoadFromAssemblyPath(entry);
            var export = assembly.GetType(typeof(P1124HudInfoFixture).FullName!)!.GetMethod("Export")!;
            string browser = (string)export.Invoke(null, [scenario, style])!;
            Assert.Equal(P1124HudInfoFixture.Export(scenario, style), browser);
        }
        finally { context.Unload(); }
    }
}
