using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>CH1 — the Classic HUD has no part left in the port's own teal.</summary>
public sealed partial class ClassicHudColourTests
{
    /// <summary>Files whose cool colours are not a HUD panel's, or mean something. A new panel does not belong here: write its colours as
    /// <see cref="HudInk"/> fields or through <see cref="HudInk.Of"/>.</summary>
    private static readonly Dictionary<string, string> Meant = new()
    {
        ["HudInk.cs"] = "the rule itself",
        ["HudColor.cs"] = "names the teal; its users are looked at below",
        ["ModernHudRenderer.cs"] = "draws only the Modern skin",
        ["Game1.Inspector.cs"] = "the model inspector, a developer's tool",
        ["Game1.VrComfort.cs"] = "VR comfort frame",
        ["Game1.VrHud.cs"] = "marks in the headset's world",
        ["CockpitDisplay.cs"] = "the VR cockpit's instruments",
        ["CockpitDisplayContent.cs"] = "the VR cockpit's instruments",
        ["CockpitInteriorMesh.cs"] = "the VR cockpit's metal",
        ["CommandGridRenderer.cs"] = "native's own blue grid",
        ["DockedScreenRenderer.cs"] = "green: the part fits",
        ["LoadoutV2Renderer.cs"] = "green: the part is better",
        ["DirectorHud.cs"] = "the director's small HUD, the same in every style",
        ["Game1.DirectorHud.cs"] = "a sector without a base: a neutral white",
        ["FactionArtRenderer.cs"] = "backdrop of a picture",
        ["HudRenderer.cs"] = "native's blue shield bars and green order arrow",
        ["LaserStreakRenderer.cs"] = "a shot",
        ["LensFlareRenderer.cs"] = "native's lens flare",
        ["LockArt.cs"] = "marks beside native's lock flower",
        ["RadarBracketRenderer.cs"] = "kinds of contact without a side, where native's icon is missing",
        ["TargetSelectionStyle.cs"] = "friend and foe; the neutral one has a classic ink where it is drawn",
        ["SectorMapLook.cs"] = "writing on a plate in a side's colour",
        ["SectorMapMarkPainter.cs"] = "the plates; Classic always draws native's marks",
        ["NativeInvestmentPane.cs"] = "the original's own colours, cited there",
        ["NativeMenuPane.cs"] = "the original's own colours, cited there",
        ["NativePane.cs"] = "the original's own colours, cited there",
        ["NativeTeamPane.cs"] = "the original's own colours, cited there",
        ["StarmapRenderer.cs"] = "threat levels and native's flash of the chosen sector",
    };

    /// <summary>What a cool colour may stand in besides HudInk: a branch for Modern alone, or a plate that Classic replaces.</summary>
    [GeneratedRegex(@"HudInk|PortLinePlate|\bmodern \?|ShipRenderer|MissileDiffuseColor")] private static partial Regex Answered();
    [GeneratedRegex(@"(?:\bColor|=\s*new|=>\s*new)\(\s*([0-9.]+)f?\s*,\s*([0-9.]+)f?\s*,\s*([0-9.]+)f?\s*(?:,\s*[0-9.]+f?\s*)?\)")] private static partial Regex Literal();
    [GeneratedRegex(@"\bColor\.(\w+)")] private static partial Regex Named();

    [Fact]
    public void Every_part_of_the_hud_has_a_classic_ink()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AllegianceCore.slnx"))) root = Path.GetDirectoryName(root)!;
        string game = Path.Combine(root, "src", "Allegiance.ClientCore.Game");
        var wrong = new List<string>();
        foreach (string file in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            string path = Path.GetRelativePath(game, file).Replace('\\', '/');
            if (path.StartsWith("obj/", StringComparison.Ordinal) || path.StartsWith("bin/", StringComparison.Ordinal) || path.Contains("/Jet/")
                || Meant.ContainsKey(Path.GetFileName(file))) continue;
            int number = 0;
            foreach (string line in File.ReadLines(file))
            {
                number++;
                if (PortColour(line)) wrong.Add($"{path}:{number}: {line.Trim()}");
            }
        }
        Assert.True(wrong.Count == 0, "These colours stay the port's teal in the Classic HUD. Make them HudInk, or HudInk.Of(...):\n" + string.Join('\n', wrong));
    }

    [Theory]
    [InlineData("    private static readonly Color Panel = new(0.07f, 0.95f, 0.84f);", true)]
    [InlineData("    _spriteBatch.Draw(_whitePixel, box, new Color(8, 24, 28, 220));", true)]
    [InlineData("    DrawText(font, text, at, Color.Cyan);", true)]
    [InlineData("    private static readonly HudInk Panel = new(0.07f, 0.95f, 0.84f);", false)]
    [InlineData("    _spriteBatch.Draw(_whitePixel, box, HudInk.Of(new Color(8, 24, 28, 220)));", false)]
    [InlineData("    DrawText(font, text, at, Color.Orange); // not Color.Cyan", false)]
    [InlineData("    private static readonly Color Alarm = new(255, 80, 60);", false)]
    [InlineData("    private static readonly Vector3 Up = new(0f, 1f, 0f);", false)]
    public void The_search_finds_a_new_teal_panel(string line, bool found) => Assert.Equal(found, PortColour(line));

    private static bool PortColour(string line)
    {
        string code = line.Split("//")[0];
        if (!code.Contains("Color") || Answered().IsMatch(code)) return false;
        foreach (Match match in Named().Matches(code))
            if (typeof(Color).GetProperty(match.Groups[1].Value, BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is Color named && HudInk.IsPortHue(named)
                && !match.Groups[1].Value.StartsWith("Transparent", StringComparison.Ordinal)) return true;
        foreach (Match match in Literal().Matches(code))
        {
            if (!code[..(match.Index + 6)].Contains("Color") || code.Contains("Vector3 ")) continue;
            float Part(int i) => float.Parse(match.Groups[i].Value, CultureInfo.InvariantCulture);
            float r = Part(1), g = Part(2), b = Part(3);
            bool bytes = !match.Value.Contains('.') && MathF.Max(r, MathF.Max(g, b)) > 1f;
            if (HudInk.IsPortHue(bytes ? new Color((int)r, (int)g, (int)b) : new Color(r, g, b))) return true;
        }
        return false;
    }

    /// <summary>A set of colours made once keeps the ink of the skin that was on then. It has to be made when it is used.</summary>
    [Fact]
    public void No_set_of_colours_is_kept_from_another_skin()
    {
        string[] own = ["Jet", "Modern", "Vr", "Launcher"];
        var kept = new List<string>();
        foreach (var type in typeof(HudInk).Assembly.GetTypes())
        {
            if (type.ContainsGenericParameters || own.Any(o => type.FullName!.Contains(o)) || Meant.ContainsKey(type.Name + ".cs")) continue;
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                var set = field.FieldType;
                if (set.Assembly != typeof(HudInk).Assembly || !set.IsValueType || set == typeof(HudInk) || field.IsLiteral) continue;
                var colours = set.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(q => q.PropertyType == typeof(Color)).ToArray();
                if (colours.Length < 2) continue;
                object value = field.GetValue(null)!;
                if (colours.Any(q => HudInk.IsPortHue((Color)q.GetValue(value)!))) kept.Add($"{type.Name}.{field.Name}");
            }
        }
        Assert.True(kept.Count == 0, "Make these properties, not fields: " + string.Join(", ", kept));
    }

    // ── the rule ────────────────────────────────────────────────────────────

    [Fact]
    public void The_rule_leaves_nothing_cool_and_changes_nothing_warm()
    {
        for (int r = 0; r < 256; r += 15) for (int g = 0; g < 256; g += 15) for (int b = 0; b < 256; b += 15)
        {
            var from = new Color(r, g, b, 180);
            var to = HudInk.ToClassic(from);
            if (!HudInk.IsPortHue(from)) Assert.Equal(from, to);
            else Assert.False(to.R < to.G && to.R < to.B, $"{from} -> {to}");
            Assert.Equal(180, to.A);
            Assert.Equal(to, HudInk.ToClassic(to));
        }
    }

    [Fact]
    public void A_colour_follows_the_switch_and_only_that()
    {
        HudInk teal = new(0.07f, 0.95f, 0.84f);
        var port = new Color(0.07f, 0.95f, 0.84f);
        try
        {
            HudInk.Show(false);
            Assert.Equal(port, (Color)teal);
            Assert.Equal(port, HudInk.Of(port));
            HudInk.Show(true);
            Assert.Equal(HudInk.DialogYellow, (Color)teal);
            Assert.Equal(HudInk.DialogYellow, HudInk.Of(port));
            HudInk.Show(false);
            Assert.Equal(port, (Color)teal);
        }
        finally { HudInk.Show(false); }
    }

    // ── the places ──────────────────────────────────────────────────────────

    public static TheoryData<int, int> Sizes => new() { { 1280, 720 }, { 1920, 1080 }, { 3200, 1800 }, { 5120, 2160 } };

    [Theory, MemberData(nameof(Sizes))]
    public void The_small_map_stands_where_the_original_had_it(int width, int height)
    {
        try
        {
            HudInk.Show(false);
            var port = MinimapGeometry.CornerPanel(width, height);
            Assert.True(port.X > width / 2);
            HudInk.Show(true);
            var (x, y, w, h) = MinimapGeometry.CornerPanel(width, height);
            float s = h / 141f;
            Assert.Equal(151f / 141f, w / h, 2);
            Assert.Equal(49f * s, x, 0);
            Assert.Equal(height - 36f * s, y + h, 0);
            Assert.True(x + w <= InventoryPaneLayout.LeftX(width, height));
            HudInk.Show(true, nativePlaces: false);   // VR
            Assert.Equal(port, MinimapGeometry.CornerPanel(width, height));
        }
        finally { HudInk.Show(false); }
    }
}
