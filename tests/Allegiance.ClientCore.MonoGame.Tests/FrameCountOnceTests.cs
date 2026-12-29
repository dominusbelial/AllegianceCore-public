using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>One drawn frame is one record. Two calls per frame halved every mean and
/// made the "p95" the 90th percentile of the real frames (2026-10-22 to 2026-12-28).</summary>
public class FrameCountOnceTests
{
    [Fact]
    public void The_session_recorder_is_fed_from_one_place()
    {
        int calls = Directory.EnumerateFiles(Source(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Sum(f => Regex.Count(File.ReadAllText(f), @"^\s*UpdateSessionPerformance\(\);", RegexOptions.Multiline));
        Assert.Equal(1, calls);
    }

    private static string Source([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Allegiance.ClientCore.Game");
}
