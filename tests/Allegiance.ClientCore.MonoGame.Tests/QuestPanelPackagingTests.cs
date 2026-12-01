using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1113 (Quest Q1) — packaging guards for the Android head as a Meta Horizon
/// OS 2-D PANEL app. These read the head's committed project/manifest sources
/// (no Android SDK involved, so they run in the fast tier): the platform
/// entries Meta documents for a panel app, the arm64-only release ABIs, and the
/// fact that Q1 must NOT declare the immersive (<c>com.oculus.intent.category.VR</c>)
/// activity — that is Q4.
/// </summary>
public class QuestPanelPackagingTests
{
    private static readonly XNamespace Android = "http://schemas.android.com/apk/res/android";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string HeadFile(string relative)
        => Path.Combine(RepoRoot(), "src/Allegiance.ClientCore.Android", relative);

    [Fact]
    public void Application_id_stays_org_allegiance_client()
    {
        var csproj = File.ReadAllText(HeadFile("Allegiance.ClientCore.Android.csproj"));
        Assert.Contains("<ApplicationId>org.allegiance.client</ApplicationId>", csproj);
    }

    [Fact]
    public void Manifest_declares_the_supported_quest_devices()
    {
        var doc = XDocument.Load(HeadFile("Properties/AndroidManifest.xml"));
        var meta = doc.Descendants("meta-data")
            .Single(e => (string?)e.Attribute(Android + "name") == "com.oculus.supportedDevices");
        Assert.Equal("quest2|questpro|quest3|quest3s", (string?)meta.Attribute(Android + "value"));
    }

    [Fact]
    public void Manifest_declares_the_immersive_app_class_and_the_panel_stays_inside_it()
    {
        var doc = XDocument.Load(HeadFile("Properties/AndroidManifest.xml"));

        // P1117 (Quest Q5) supersedes Q1's panel-only declaration: the app is an
        // immersive OpenXR app now, so 6DoF head tracking is required (Meta
        // "Application Manifests for Release Builds"); the 2-D panel activity the
        // fallback runs is still declared inside the same app.
        var head = doc.Descendants("uses-feature")
            .Single(e => (string?)e.Attribute(Android + "name") == "android.hardware.vr.headtracking");
        Assert.Equal("true", (string?)head.Attribute(Android + "required"));
        Assert.Contains("com.oculus.intent.category.2D", File.ReadAllText(HeadFile("MainActivity.cs")));
    }

    [Fact]
    public void Manifest_makes_the_pointer_touch_emulation_optional()
    {
        var doc = XDocument.Load(HeadFile("Properties/AndroidManifest.xml"));
        foreach (var feature in new[] { "android.hardware.touchscreen", "android.hardware.faketouch" })
        {
            var e = doc.Descendants("uses-feature")
                .Single(x => (string?)x.Attribute(Android + "name") == feature);
            Assert.Equal("false", (string?)e.Attribute(Android + "required"));
        }
    }

    [Fact]
    public void Panel_size_overlay_declares_the_documented_default_and_floor()
    {
        var doc = XDocument.Load(HeadFile("Properties/QuestPanelOverlay.xml"));
        var activity = doc.Descendants("activity")
            .Single(e => (string?)e.Attribute(Android + "name") == "org.allegiance.client.MainActivity");

        var layout = activity.Element("layout");
        Assert.NotNull(layout);
        Assert.Equal("1024dp", (string?)layout!.Attribute(Android + "defaultWidth"));
        Assert.Equal("640dp", (string?)layout.Attribute(Android + "defaultHeight"));
        Assert.Equal("360dp", (string?)layout.Attribute(Android + "minWidth"));
        Assert.Equal("500dp", (string?)layout.Attribute(Android + "minHeight"));
    }

    [Fact]
    public void Panel_activity_stays_a_2D_panel_in_landscape()
    {
        var src = File.ReadAllText(HeadFile("MainActivity.cs"));

        // The documented identifier of a panel activity (immersive apps declare
        // ...category.VR instead, which P1117 puts on the second activity).
        Assert.Contains("\"com.oculus.intent.category.2D\"", src);
        Assert.Contains("Intent.ActionMain", src);
        Assert.Contains("Intent.CategoryDefault", src);
        Assert.Contains("ScreenOrientation = ScreenOrientation.Landscape", src);
        Assert.Contains("[Register(\"org.allegiance.client.MainActivity\")]", src);

        // P1117 moved the LAUNCHER role to the immersive activity; the panel is
        // started by explicit Intent (the OpenXR fallback, or `am start`). The
        // category itself may only appear in prose here, not in the filter.
        Assert.DoesNotContain("Intent.CategoryLauncher", src);
        Assert.DoesNotContain("\"com.oculus.intent.category.VR\",", src);
    }

    [Fact]
    public void Release_is_arm64_only_and_debug_keeps_the_x64_emulator_abi()
    {
        var doc = XDocument.Load(HeadFile("Allegiance.ClientCore.Android.csproj"));
        var rids = doc.Descendants("RuntimeIdentifiers").ToList();
        Assert.Equal(2, rids.Count);

        var release = rids.Single(e => ((string?)e.Attribute("Condition"))!.Contains("Release"));
        var debug = rids.Single(e => ((string?)e.Attribute("Condition"))!.Contains("Debug"));

        Assert.Equal("android-arm64", release.Value.Trim());
        Assert.Equal(new[] { "android-arm64", "android-x64" },
            debug.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }
}
