using System.Diagnostics;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>NG2C — runs tools/ng2-shield-flares-proof in its <c>pixels</c> mode: the real renderer on a real
/// GL device. For the cap and for the flat fallback it checks that a flare behind an opaque surface adds
/// nothing, one in front does, depth is not written, one layer adds the texture's light once and the device
/// state is restored.</summary>
public sealed class NG2CFlarePixelTests
{
    [SkippableFact, Trait("Requires", "Artwork"), Trait("Requires", "Gpu")]
    public async Task Flares_are_hidden_by_the_hull_and_added_once()
    {
        Require.Artwork();
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var repo = output;
        while (!File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx")))
            repo = repo.Parent ?? throw new DirectoryNotFoundException("Solution root");
        var work = Directory.CreateTempSubdirectory("ng2c-");
        try
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = repo.FullName, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(Path.Combine(repo.FullName, "tools/ng2-shield-flares-proof/bin", output.Parent!.Name,
                output.Name, "ng2-shield-flares-proof.dll"));
            start.ArgumentList.Add(work.FullName);
            start.ArgumentList.Add("pixels");
            start.Environment["SDL_VIDEODRIVER"] = "offscreen";
            start.Environment["ALSOFT_DRIVERS"] = "null";
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(true); throw; }
            string log = await stdout + await stderr;
            Require.GraphicsDevice(log);
            Assert.True(process.ExitCode == 0, log);
            Assert.Contains("NG2C_PIXELS_PASS", log);
            Assert.Equal(14, log.Split('\n').Count(line => line.StartsWith("NG2C ok")));
        }
        finally { work.Delete(true); }
    }
}
