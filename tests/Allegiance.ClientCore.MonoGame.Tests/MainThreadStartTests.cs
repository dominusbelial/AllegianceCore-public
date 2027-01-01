using System.Runtime.CompilerServices;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class MainThreadStartTests
{
    // After an await the rest of Main runs on a pool thread. macOS ends a program that opens its window there, so Main may await only
    // where it returns without a window. The player edition of 1.0.2 ended at every start on a Mac because of the update check.
    [Fact]
    public void Main_awaits_only_where_it_returns_without_a_window()
    {
        string program = Path.Combine(Path.GetDirectoryName(Here())!, "../../src/Allegiance.ClientCore.MonoGame/Program.cs");
        var awaits = File.ReadLines(program).Select(line => line.Trim()).Where(line => !line.StartsWith("//") && line.Contains("await ")).ToList();
        Assert.NotEmpty(awaits);
        Assert.All(awaits, line => Assert.StartsWith("return await ", line));
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
