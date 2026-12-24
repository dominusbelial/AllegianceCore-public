using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>P1170 — the infection gauge in the shared HUD model, and its place in every HUD style.</summary>
public sealed class P1170InfectionHudTests
{
    private static readonly HudFrame Frame = new(.8f, .7f, .8f, .9f, 1, 1, 100, .6f, false, false, true, 0, false, 0, false, false, 0, 0,
        Array.Empty<WeaponStatusRow>(), false, 0);

    [Theory]
    [InlineData(20, false, "INFECTED 20%", HudInfection.FadesAdvice, false)]
    [InlineData(50, true, "INFECTED 50%", HudInfection.DockAdvice, false)]
    [InlineData(79, true, "INFECTED 79%", HudInfection.DockAdvice, false)]
    [InlineData(80, true, "INFECTED 80%", HudInfection.CriticalAdvice, true)]
    [InlineData(100, true, "INFECTED 100%", HudInfection.CriticalAdvice, true)]
    public void The_words_say_what_to_do(byte percent, bool holding, string label, string advice, bool critical)
    {
        var infection = new HudInfection(percent, 50, holding);
        Assert.Equal((label, advice, critical), (infection.Label, infection.Advice, infection.Critical));
        // The HUD fonts carry printable ASCII only.
        foreach (string text in new[] { label, advice, InfectionState.HoldingWarning, InfectionState.CriticalWarning,
            InfectionState.HiveNotice, InfectionState.CuredNotice }) Assert.Equal(text, HudFormat.Printable(text));
    }

    [Theory]
    [InlineData(20, false, HudInfection.FadesAdvice)]
    [InlineData(50, true, HudInfection.CarriedAdvice)]
    [InlineData(90, true, HudInfection.CarriedAdvice)]
    public void A_brought_back_infection_is_not_sent_to_the_dock(byte percent, bool holding, string advice)
    {
        Assert.Equal(advice, new HudInfection(percent, 50, holding, Carried: true).Advice);
        Assert.True(HudInfection.CarriedAdvice.Length <= HudInfection.CriticalAdvice.Length);     // fits the same line
        foreach (string text in new[] { HudInfection.CarriedAdvice, InfectionState.CarriedWarning, InfectionState.CarriedCriticalWarning })
            Assert.Equal(text, HudFormat.Printable(text));
    }

    /// <summary>P1189 — the cure gauge has a name and advice of its own, on the same bar.</summary>
    [Theory]
    [InlineData(20, false, false, "BEING CURED 20%", HudInfection.FadesAdvice)]
    [InlineData(60, true, false, "BEING CURED 60%", HudInfection.StopAdvice)]
    [InlineData(90, true, false, "BEING CURED 90%", HudInfection.CriticalStopAdvice)]
    [InlineData(90, true, true, "BEING CURED 90%", HudInfection.CarriedStopAdvice)]
    public void The_cure_gauge_has_words_of_its_own(byte percent, bool holding, bool carried, string label, string advice)
    {
        var cure = new HudInfection(percent, 50, holding, carried, Cure: true);
        Assert.Equal((label, advice), (cure.Label, cure.Advice));
        Assert.Contains(advice, cure.Widest);
        foreach (string text in new[] { label, advice, InfectionState.CureHoldingWarning, InfectionState.CureCriticalWarning, InfectionState.CureCarriedWarning,
            InfectionState.CureCarriedCriticalWarning, InfectionState.CureStoppedNotice, InfectionState.HomeNotice }) Assert.Equal(text, HudFormat.Printable(text));
    }

    [Fact]
    public void The_gauge_shows_only_in_flight_and_only_while_infected()
    {
        var infected = Frame with { Infection = new(40, 50, false) };
        Assert.NotNull(HudModel.Create(infected).Infection);
        Assert.NotNull(HudModel.Create(infected, new() { CentreHudVisible = false }).Infection);
        Assert.Null(HudModel.Create(Frame).Infection);
        Assert.Null(HudModel.Create(null).Infection);
        foreach (var context in new HudContext[] { new() { Docked = true }, new() { Dead = true }, new() { Hidden = true }, new() { CommandView = true } })
            Assert.Null(HudModel.Create(infected, context).Infection);
    }

    [Fact]
    public void The_gauge_is_the_servers_reading()
    {
        var world = new ClientWorld();
        Assert.Null(HudInfection.From(world.Infection));
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(7, 0, default, 1u, default, new(), default, new float[3], 1f, 1f, 1f, 1f, 1f, 1f, 1f) });
        world.Apply(new InfectionUpdate { ShipId = 7, LevelPercent = 62, HoldPercent = 50, HiveSideId = 1, Holding = true });
        Assert.Equal(new HudInfection(62, 50, true), HudInfection.From(world.Infection));
        world.Apply(new InfectionUpdate { ShipId = 7, Reason = InfectionReason.Docked });
        Assert.Null(HudInfection.From(world.Infection));
    }

    public static TheoryData<string, string, string> Windows
    {
        get
        {
            var cases = new TheoryData<string, string, string>();
            foreach (string size in new[] { "800x480", "1280x720", "1920x1080" })
                foreach (string style in new[] { "Classic", "Modern", "Compact" }) cases.Add(size, style, "1");
            cases.Add("800x480", "Compact", "1.5");
            cases.Add("2560x1440", "Compact", "2");
            return cases;
        }
    }

    /// <summary>Every HUD scene drawn by the production renderers: nothing lies under the gauge, and voice
    /// captions and the cockpit interior keep clear of it. See tools/hud2-proof/InfectionProof.cs.</summary>
    [SkippableTheory, MemberData(nameof(Windows)), Trait("Requires", "Gpu")]
    public async Task The_gauge_covers_nothing_and_nothing_covers_it(string size, string style, string scale)
    {
        DirectoryInfo root = new(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "AllegianceCore.slnx"))) root = root.Parent!;
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root.FullName,
            ArgumentList = { Path.Combine(root.FullName, "tools", "hud2-proof", "bin", configuration, "net10.0", "hud2-proof.dll"),
                "--infection", size, style, scale },
        };
        start.Environment["SDL_VIDEODRIVER"] = "offscreen";
        start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment["LIBGL_ALWAYS_SOFTWARE"] = "1";
        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try { await child.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { child.Kill(true); Assert.Fail("infection proof timed out"); }
        string log = await stdout + await stderr;
        Require.GraphicsDevice(log);
        Assert.DoesNotContain("_FAIL", log);
        Assert.Contains("errors=0", log);
        Assert.Contains("INFECTION flight 62 [", log);
        Assert.Contains("INFECTION flight cure 88 [", log);
    }
}
