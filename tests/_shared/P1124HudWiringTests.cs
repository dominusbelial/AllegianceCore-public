using System.Text.RegularExpressions;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class P1124HudWiringTests
{
    public static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AllegianceCore.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository sources required by the wiring guard.");
    }

    [Fact]
    public void Every_desktop_adapter_argument_is_supplied_by_browser_or_explicitly_outside_C1()
    {
        string root = RepositoryRoot();
        string desktop = File.ReadAllText(Path.Combine(root, "src/Allegiance.ClientCore.Game/Game1.Rendering.cs"));
        desktop = desktop[desktop.IndexOf("var model = HudModelAdapter.Create(hud.Telemetry", StringComparison.Ordinal)..];
        desktop = desktop[..desktop.IndexOf("buffers: _hudSnapshotBuffers);", StringComparison.Ordinal)];
        string browser = File.ReadAllText(Path.Combine(root, "src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs"));
        Assert.Contains("CaptureRadarFrame();", browser);
        Assert.Contains("DrawRadar(view, projection, eye,", browser);
        Assert.DoesNotContain("ComputeSelectedNonShipContact", browser);
        Assert.Contains("_targetRadarRenderer.Draw(model,", browser);
        browser = browser[browser.IndexOf("var model = HudModelAdapter.Create(frame", StringComparison.Ordinal)..];
        browser = browser[..browser.IndexOf("hud.Draw(model", StringComparison.Ordinal)];
        static HashSet<string> Arguments(string call) => Regex.Matches(Regex.Replace(call, @"//[^\r\n]*", ""), @"\b(\w+):\s")
            .Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("HudSkinRenderer.ApplyTargetPresentation(", browser);
        var supplied = Arguments(browser);
        // The only remaining gaps belong to the named future slices/options.
        string[] excluded = [
            // Commands: orders, commandee, command pane, ripcord and turret status.
            "orderArrows", "leaderCommand", "ripcord", "commandee", "turret", "commandLines",
            "commandPaneSlide", "commandWing", "commandRecipientColumn", "commandVerb",
            // C4: death/pod overlays and docked command view.
            "lastBaseObjectives", "hitConfirmation", "podReturnInstruction", "docked", "dead", "commandView", "ghost",
            // Desktop options / VR / training (no browser option or mode yet).
            "centreReticleInWorld", "flightReferenceInWorld", "diagnostics", "hidden", "trainingOverlayId",
            "showJoystickIndicator", "controlHint"];
        Assert.Contains("SignaturePercent: CaptureOwnSignaturePercent(", File.ReadAllText(Path.Combine(root, "src/Allegiance.ClientCore.Game/Game1.Rendering.cs")));
        string[] c3 = ["chat", "chatHistoryVisible"];
        foreach (string name in c3) { Assert.Contains(name, supplied); Assert.DoesNotContain(name, excluded); }
        Assert.Contains("SignaturePercent: CaptureOwnSignaturePercent(", File.ReadAllText(Path.Combine(root, "src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs")));
        string[] radar = ["radarMode", "contacts", "roundRadar"];
        foreach (string name in radar) { Assert.Contains(name, supplied); Assert.DoesNotContain(name, excluded); }
        string[] c2 = ["lockBracket", "lead", "target", "bearing", "velocityMarker", "chaseAim", "flightReference",
            "targetPane", "centreHudVisible", "targetHudVisible", "targetPaneSlide", "selectionBracket", "radarPulse", "missileTrack"];
        foreach (string name in c2) { Assert.Contains(name, supplied); Assert.DoesNotContain(name, excluded); }
        Assert.Empty(Arguments(desktop).Except(supplied).Except(excluded));
        string[] c1 = ["notices", "console", "cargoLine", "flightPartsLine", "inventoryPane", "inventoryVisible",
            "inventorySlide", "missionClockSeconds", "missionCountdown"];
        foreach (string name in c1)
        {
            Assert.Contains(name, supplied);
            string Field(string call) => Regex.Match(call, @"\b" + name + @":\s*(?:hud\.Info|info)\.(\w+)").Groups[1].Value;
            Assert.NotEmpty(Field(desktop)); Assert.Equal(Field(desktop), Field(browser));
        }
    }

    [Fact]
    public void Both_heads_compile_shared_builders_and_use_shared_minimap_inputs()
    {
        string root = RepositoryRoot();
        string browserSettings=File.ReadAllText(Path.Combine(root,"src/Allegiance.ClientCore.Game.Browser/Game1.Browser.cs"));
        Assert.Contains("HudSettings.Load(\"hud.json\"",browserSettings);
        string project = File.ReadAllText(Path.Combine(root, "src/Allegiance.ClientCore.Game.Browser/Allegiance.ClientCore.Game.Browser.csproj"));
        Assert.Contains("Game1.RadarRoster.cs", project);
        Assert.Contains("Game1.HudInfo.cs", project); Assert.Contains("Game1.HudFeedback.cs", project);
        foreach (string path in new[] { "Allegiance.ClientCore.Game/Game1.Rendering.cs", "Allegiance.ClientCore.Game.Browser/Game1.Sectors.cs" })
        {
            string text = File.ReadAllText(Path.Combine(root, "src", path));
            Assert.Contains("_flightMinimap.Capture(", text); Assert.Contains(".DrawMini(", text);
        }
    }
}
