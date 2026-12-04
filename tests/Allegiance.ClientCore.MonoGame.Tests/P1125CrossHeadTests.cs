using System.Reflection;
using System.Runtime.Loader;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection("P1125")]
public sealed class P1125CrossHeadTests
{
    private sealed class BrowserContext(string entry) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(entry);
        protected override Assembly? Load(AssemblyName name) => _resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
    }
    private static string Browser(string method, params object[] args) => Browser(typeof(P1125TargetFixture), method, args);
    internal static string Browser(Type fixture, string method, params object[] args)
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string entry = Path.Combine(P1124HudWiringTests.RepositoryRoot(), "tests", "Allegiance.ClientCore.Game.Browser.Tests", "bin", configuration,
            "net10.0", "Allegiance.ClientCore.Game.Browser.Tests.dll");
        var context = new BrowserContext(entry);
        try
        {
            var assembly = context.LoadFromAssemblyPath(entry);
            return (string)assembly.GetType(fixture.FullName!)!.GetMethod(method)!.Invoke(null, args)!;
        }
        finally { context.Unload(); }
    }
    public static IEnumerable<object[]> Families() => new[] { "Target", "TargetEnemy", "TargetFriendly", "TargetEnemyBase", "TargetFriendlyBase", "TargetAlliedBase", "TargetWarp", "TargetFlag", "TargetArtifact",
        "TargetEnemyBomber", "TargetEnemyFighter", "TargetEnemyMiner", "TargetEnemyConstructor", "TargetFriendlyBomber", "TargetFriendlyFighter", "TargetFriendlyMiner", "TargetFriendlyConstructor", "TargetFriendlyLifepod", "TargetEnemyMajorBase", "TargetFriendlyMajorBase" }.Select(f => new object[] { f });
    [Theory]
    [MemberData(nameof(Families))]
    public void Actual_target_key_sequences_match_between_heads(string family)
        => Assert.Equal(P1125TargetFixture.ExportSelection(family), Browser("ExportSelection", family));

    [Fact]
    public void Center_self_hostile_killed_next_and_clear_sequences_match_between_heads()
        => Assert.Equal(P1125TargetFixture.ExportSpecial(), Browser("ExportSpecial"));

    public static IEnumerable<object[]> HudCases() =>
        from scenario in new[] { "ship", "offscreen", "lock", "station", "none" }
        from width in new[] { 1920, 800 }
        from camera in new[] { "Chase", "Cockpit", "ExternalFlyBy" }
        from style in new[] { "Classic", "Modern" }
        select new object[] { scenario, width, width == 1920 ? 1080 : 480, camera, style };
    [Theory]
    [MemberData(nameof(HudCases))]
    public void Actual_C2_HudModel_values_match_between_heads(string scenario, int width, int height, string camera, string style)
        => Assert.Equal(P1125TargetFixture.ExportHud(scenario, width, height, camera, style), Browser("ExportHud", scenario, width, height, camera, style));
}
