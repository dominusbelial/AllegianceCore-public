using System.Diagnostics;
namespace Allegiance.ClientCore.MonoGame.Tests;
public sealed class P1126RadarPackTests
{
    [Fact]
    public void Ordinary_scene_builder_covers_native_radar_icon_offsets()
    {
        var start=new ProcessStartInfo("python3") { RedirectStandardOutput=true,RedirectStandardError=true };
        start.ArgumentList.Add(Path.Combine(P1124HudWiringTests.RepositoryRoot(),"tools/p1126-radar-pack-tests.py"));
        using var process=Process.Start(start)!;
        string text=process.StandardOutput.ReadToEnd()+process.StandardError.ReadToEnd();process.WaitForExit();
        Assert.True(process.ExitCode==0,text);Assert.Contains("OK",text);
    }
}
