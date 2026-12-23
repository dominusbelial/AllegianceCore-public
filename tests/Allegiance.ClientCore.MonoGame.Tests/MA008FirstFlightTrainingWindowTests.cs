using System.Diagnostics;
using Allegiance.TestInfra;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-008 — the shipping client, without a display, from the main menu through the training
/// screen and First Flight to its hand-off, then into a running Easy skirmish or back to the list. The
/// pilot only presses keys (or clicks); <c>tools/p912-training-proof/FirstFlightWindow.cs</c> checks the
/// order of steps, the text on screen, the training host's shutdown and the remembered skirmish.</summary>
[Collection("Training")]
public sealed class MA008FirstFlightTrainingWindowTests(ITestOutputHelper output)
{
    [SkippableTheory, Trait("Requires", "Artwork"), Trait("Tier", "Live")]
    [InlineData("Classic", "skirmish")]
    [InlineData("Modern", "skirmish", "mouse", "rebound")]
    [InlineData("Classic", "back", "mouse", "lost")]
    [InlineData("Modern", "back", "manual")]
    public async Task First_Flight_leads_from_the_menu_to_the_chosen_ending(string style, string choice, params string[] options)
    {
        Require.Artwork();
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AllegianceCore.slnx")))
            root = Directory.GetParent(root)?.FullName ?? throw new DirectoryNotFoundException("solution root");
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string proof = Path.Combine(root, "tools", "p912-training-proof", "bin", configuration, "net10.0", "p912-training-proof.dll");
        string content = Path.Combine(root, "src", "Allegiance.ClientCore.MonoGame", "bin", configuration, "net10.0", "Content");
        Assert.True(File.Exists(proof), "Build tools/p912-training-proof before running the window tests.");
        string directory = Path.Combine(root, ".scratch", "ma008", "windows", $"{style}-{choice}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string dotnet = Environment.GetEnvironmentVariable("DOTNET")
            ?? Environment.GetEnvironmentVariable("DOTNET_HOST_PATH")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "dotnet");
        var start = new ProcessStartInfo(dotnet) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[] { proof, "first-flight", content, directory, style, choice }.Concat(options)) start.ArgumentList.Add(argument);
        start.Environment["ALLEGIANCE_NOVSYNC"] = "1";
        start.Environment["SDL_VIDEODRIVER"] = "offscreen";
        start.Environment["DISPLAY"] = "";
        start.Environment["LIBGL_ALWAYS_SOFTWARE"] = "1";
        start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment["DOTNET_gcServer"] = "1";
        start.Environment["XDG_CONFIG_HOME"] = Path.Combine(directory, "xdg");
        start.Environment["ALLEGIANCE_HUD_SETTINGS"] = Path.Combine(directory, "hud.json");
        // Each run is a new player.
        start.Environment["ALLEGIANCE_PLAYER_SETTINGS"] = Path.Combine(directory, "player.json");
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(9));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        string log = await stdout + await stderr;
        await File.WriteAllTextAsync(Path.Combine(directory, "run.log"), log);
        Require.GraphicsDevice(log);
        output.WriteLine($"Evidence: {Path.GetRelativePath(root, directory)}");
        Assert.True(process.ExitCode == 0, $"Window failed: {directory}\n{log[^Math.Min(log.Length, 7000)..]}");
        Assert.Contains($"MA008_WINDOW_PASS {style} {choice}", log);
        Assert.Contains($"end: {choice}; remembered skirmish unchanged", log);
        Assert.DoesNotContain("[training] slideshow", log);
        Assert.DoesNotContain("[training] voice", log);
        if (options.Contains("rebound"))
        {
            Assert.Contains("[training] prompt: Fly close to the marked ship and hold the NumPad5 key to destroy it.", log);
            Assert.DoesNotContain("the Space key", log);
        }
        if (options.Contains("lost")) Assert.Contains("ship restored, step Turn", log);
    }
}
