using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA028 — the cockpit display says what the HUD says and nothing else, stands where the HUD leaves room, and
/// has text only where it can be read. The last tests run the real game.</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class MA028CockpitDisplayTests
{
    private static readonly WeaponStatusRow Gun = new(0, "PE Gat Gun 3", true, 40, 200, WeaponStatus.Ready);
    private static readonly WeaponStatusRow Second = new(1, "Mini-Gun 1", true, 0, 200, WeaponStatus.Depleted);
    private static readonly WeaponStatusRow Rack = new(2, "Seeker 1", false, 4, 4, WeaponStatus.NotReady, IsLauncher: true);

    private static HudFrame Frame(float share, params WeaponStatusRow[] weapons) => new(
        HullFraction: share, ShieldFraction: share, AmmoFraction: share, FuelFraction: share, EnergyFraction: share, Power: 0f,
        Speed: 90f, Throttle: share * 2f - 1f, AfterburnerActive: false, Firing: false, GroupFire: false, SelectedMount: 0,
        Flashing: false, WarpFlash: 0f, Mining: false, Cloaked: false, KillBonusPercent: 0f, RollDegrees: 0f,
        WeaponSystems: weapons, IsAdriftLifepod: false, OxygenSecondsRemaining: 0);

    private static CockpitDisplayContent Read(HudFrame? frame, bool turret = false, bool gauges = true, bool weapons = true,
        bool modern = true, bool safe = false)
    {
        var content = new CockpitDisplayContent();
        content.Read(frame, turret, gauges, weapons, modern, safe);
        return content;
    }

    [Fact]
    public void The_flag_starts_off_and_its_row_says_that_it_needs_the_cabin()
    {
        var flag = Assert.Single(VisualFlags.Definitions, d => d.Key == VisualFlags.CockpitDisplaysKey);
        Assert.Equal("cockpit-displays", flag.Key);
        Assert.False(flag.DefaultOn);
        Assert.Equal(VisualFlags.CockpitInteriorKey, flag.RequiresKey);
        Assert.Contains("only while the cabin is drawn", flag.Description);

        string Row(string visuals)
        {
            var state = new OptionsMenuModel.OptionsState(MusicOn: true, FilterChatsToAll: true, LinearControls: false, FlipY: false,
                VirtualJoystick: true, Deadzone: 0.1f, Visuals: VisualOptions.Parse(visuals, out var warnings));
            Assert.Empty(warnings);
            var menu = new OptionsMenuModel();
            menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
            menu.Activate(state);
            return Assert.Single(menu.Rows(state), r => r.Label.StartsWith("Cockpit display")).Label;
        }
        Assert.EndsWith("(inactive: needs Cockpit interior)", Row("cockpit-displays=on"));
        Assert.DoesNotContain("inactive", Row("cockpit-displays=on,cockpit-interior=on"));
    }

    /// <summary>A player's HUD skin (MA048) colours the weapon's state on the HUD, so it does here too.</summary>
    [Fact]
    public void The_weapon_state_has_the_colour_of_a_players_skin()
    {
        var ink = Rendering.Skins.HudSkinInk.For(new("s", "mine", "Mine", "1", new(true, true, default),
            new("#010203", "#112233", "#445566", "#000000", "#000000"), Base: "modern"));
        var content = new CockpitDisplayContent();
        content.Read(Frame(1f, Gun, Second) with { SelectedMount = 1 }, false, true, true, true, false, ink);
        Assert.Equal(("DEPLETED", new Color(0x44, 0x55, 0x66)), (content.WeaponNote, content.WeaponNoteColor));
        content.Read(Frame(1f, Gun, Second), false, true, true, true, false, ink);
        Assert.Equal(("READY", new Color(0x11, 0x22, 0x33)), (content.WeaponNote, content.WeaponNoteColor));
        Assert.NotEqual(content.WeaponNoteColor, Read(Frame(1f, Gun, Second)).WeaponNoteColor);
    }

    /// <summary>Full, empty, everything between, damage, a boost key held, a turret: always the HUD model's own values,
    /// in each skin's own rounding.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_value_equals_the_huds(bool modern)
    {
        void Same(HudFrame frame, bool turret = false)
        {
            var hud = HudModel.Create(frame, new HudContext { Turret = turret });
            var rows = Read(frame, turret, modern: modern).Rows.ToArray();
            Assert.Equal(hud.Gauges.Select(g => g.Label).Order(), rows.Select(r => r.Label).Order());
            foreach (var gauge in hud.Gauges)
            {
                var row = rows.Single(r => r.Label == gauge.Label);
                Assert.Equal(modern ? HudStringCache.Percent(gauge.Fraction) : HudFormat.FormatPercent(gauge.Fraction) + "%", row.Value);
                Assert.Equal(new Color(gauge.Color.R, gauge.Color.G, gauge.Color.B), row.Color);
            }
        }
        for (int i = 0; i <= 1000; i++) Same(Frame(i / 1000f, Gun));
        for (int i = 0; i < 100; i++) Same(Frame((i + 0.5f) / 100f, Gun));   // where the skins round differently
        Same(Frame(-0.5f, Gun));
        Same(Frame(1.5f, Gun));
        Same(Frame(0.43f, Gun) with { Flashing = true });
        Same(Frame(0.2f, Gun) with { ControlState = ShipControlState.ForwardButton });
        Same(Frame(0.2f, Gun) with { Power = 0.7f, AfterburnerActive = true });
        Same(Frame(0.9f, Gun), turret: true);
        Same(Frame(0.6f, Gun) with { IsAdriftLifepod = true });
    }

    [Fact]
    public void What_the_hud_does_not_know_or_hides_is_not_shown()
    {
        void AllUnknown(CockpitDisplayContent content) =>
            Assert.All(content.Rows.ToArray(), r => Assert.Equal(CockpitDisplayContent.Unknown, r.Value));
        var none = Read(null);
        AllUnknown(none);
        Assert.Equal(6, none.Rows.Length);
        Assert.Equal(CockpitDisplayContent.Unknown, none.Weapon);
        AllUnknown(new CockpitDisplayContent());
        AllUnknown(Read(Frame(0.7f, Gun), gauges: false));
        AllUnknown(Read(Frame(float.NaN, Gun)));

        var mixed = Read(Frame(1f, Gun) with { ShieldFraction = float.NaN }).Rows.ToArray();
        Assert.Equal("--", mixed.Single(r => r.Label == "SHIELD").Value);
        Assert.Equal("100%", mixed.Single(r => r.Label == "ARMOR").Value);
        // Old values do not stay behind.
        var again = Read(Frame(1f, Gun));
        again.Read(null, false, true, true, true, false);
        AllUnknown(again);
    }

    [Fact]
    public void The_weapon_is_the_one_the_hud_names()
    {
        (string, string) Weapon(HudFrame frame, bool list = true)
        {
            var content = Read(frame, weapons: list);
            return (content.Weapon, content.WeaponNote);
        }
        var frame = Frame(1f, Gun, Second, Rack);
        Assert.Equal(("PE Gat Gun 3", "READY"), Weapon(frame));
        Assert.Equal(("Mini-Gun 1", "DEPLETED"), Weapon(frame with { SelectedMount = 1 }));
        Assert.Equal(("WEAPONS: ALL", ""), Weapon(frame with { GroupFire = true }));
        Assert.Equal(("WEAPONS: ALL", "PE Gat Gun 3"), Weapon(Frame(1f, Gun, Rack) with { GroupFire = true }));
        Assert.Equal(("MOUNT 3", "--"), Weapon(frame with { SelectedMount = 3 }));
        Assert.Equal(("MOUNT 0", "--"), Weapon(Frame(1f)));
        Assert.Equal(("--", "--"), Weapon(frame with { SelectedMount = -1 }));
        Assert.Equal(("WEAPONS: ALL", ""), Weapon(Frame(1f) with { GroupFire = true }));
        // The inventory pane takes the place of the list that has the state.
        Assert.Equal(("PE Gat Gun 3", ""), Weapon(frame, list: false));
    }

    [Fact]
    public void The_colour_blind_safe_palette_changes_low_values_only()
    {
        var plain = Read(Frame(0.3f, Gun)).Rows.ToArray();
        var safe = Read(Frame(0.3f, Gun), safe: true).Rows.ToArray();
        for (int i = 0; i < plain.Length; i++)
        {
            Assert.Equal(plain[i].Value, safe[i].Value);
            if (plain[i].Label == "THRUST") Assert.Equal(plain[i].Color, safe[i].Color);
            else Assert.Equal(new Color(255, 179, 71), safe[i].Color);
        }
        Assert.Equal(Read(Frame(0.8f, Gun)).Rows.ToArray(), Read(Frame(0.8f, Gun), safe: true).Rows.ToArray());
    }

    [Fact]
    public void Only_a_shown_change_is_a_change_and_reading_makes_no_garbage()
    {
        var drawn = new CockpitDisplayContent();
        var now = Read(Frame(0.7f, Gun));
        Assert.False(now.SameAs(drawn));
        drawn.CopyFrom(now);
        Assert.True(now.SameAs(drawn));
        Assert.True(Read(Frame(0.7f, Gun) with { FuelFraction = 0.7001f, Speed = 12f, RollDegrees = 3f }).SameAs(drawn));
        Assert.False(Read(Frame(0.7f, Gun) with { FuelFraction = 0.71f }).SameAs(drawn));
        Assert.False(Read(Frame(0.7f, Gun) with { Flashing = true }).SameAs(drawn));
        Assert.False(Read(Frame(0.7f, Gun with { Status = WeaponStatus.Reloading })).SameAs(drawn));
        Assert.False(Read(Frame(0.7f, Second with { MountId = 0 })).SameAs(drawn));

        var frames = Enumerable.Range(0, 50).Select(i => Frame(i / 50f, Gun, Second, Rack)).ToArray();
        void All()
        {
            foreach (var frame in frames)
            {
                now.Read(frame, false, true, true, true, false);
                if (!now.SameAs(drawn)) drawn.CopyFrom(now);
            }
        }
        for (int i = 0; i < 50; i++) All();
        // One warmed pass inside the guard (MA027's rule): a collection between
        // the counter reads charges the pass with a retired block (P1060).
        long least;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            All();
            least = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, least);
    }

    private static (bool Seen, bool Readable, Vector2[] Corners) Place(int width, int height, float yaw = 0f, float fovDegrees = 50f)
    {
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(fovDegrees), (float)width / height, 1f, 10000f);
        var view = Matrix.CreateRotationY(yaw);
        var footprints = new CockpitFootprints();
        footprints.Begin(width, height, view, projection);
        footprints.AddCircle(new Vector2(width * 0.7f, height * 0.85f), 80f);   // a contact: a hole, but not a plain panel
        int from = footprints.Count;
        CockpitHudZones.Protect(footprints, width, height);
        var corners = new Vector2[4];
        bool seen = CockpitDisplayPanel.TryProject(Matrix.Identity, view, projection, width, height, corners);
        return (seen, seen && CockpitDisplayPanel.Readable(corners, footprints, from, footprints.Count), corners);
    }

    /// <summary>At 1920x1080 the whole face is clear of every place the HUD keeps, and its digits are 13 pixels high.
    /// Where digits would be under 11, or a HUD place cuts into it, there is no text.</summary>
    [Fact]
    public void Text_is_there_only_where_it_can_be_read()
    {
        var (seen, readable, corners) = Place(1920, 1080);
        Assert.True(seen && readable);
        Assert.InRange(CockpitDisplayPanel.GlyphPixels(corners), 13f, 13.2f);
        // An exact upright rectangle.
        Assert.Equal(corners[0].X, corners[3].X, 2);
        Assert.Equal(corners[0].Y, corners[1].Y, 2);
        // The image's used part has the face's own proportions, or its letters would be stretched.
        float face = (corners[1].X - corners[0].X) / (corners[3].Y - corners[0].Y);
        Assert.InRange(face, 0.98f * CockpitDisplayPanel.UsedWidth / CockpitDisplayPanel.TargetHeight,
            1.02f * CockpitDisplayPanel.UsedWidth / CockpitDisplayPanel.TargetHeight);

        foreach (var (w, h) in new[] { (2560, 1080), (2560, 1440), (3440, 1440), (3840, 2160) }) Assert.True(Place(w, h).Readable, $"{w}x{h}");
        foreach (var (w, h) in new[] { (800, 480), (1280, 720), (1366, 768), (1600, 900) })
        {
            var small = Place(w, h);
            Assert.True(small.Seen && !small.Readable, $"{w}x{h}");
            Assert.True(CockpitDisplayPanel.GlyphPixels(small.Corners) < CockpitDisplayPanel.SmallestGlyphPixels, $"{w}x{h}");
        }
        // Large enough, but the minimap reaches into it.
        var narrow = Place(1920, 1200);
        Assert.True(CockpitDisplayPanel.GlyphPixels(narrow.Corners) > 14f && !narrow.Readable);
        // A wide field of view makes it small; a look over the shoulder has it behind the eye.
        Assert.False(Place(1920, 1080, fovDegrees: 75f).Readable);
        Assert.False(Place(1920, 1080, yaw: MathF.PI).Seen);
    }

    /// <summary>The real game against a loopback server. <c>--displays</c>: MA027's comparison of every contact and HUD
    /// pixel, with the display in the cabin. <c>--only-display</c>: values beside the HUD's, update rate, device state,
    /// and ship change, death, docking, sector change, resize, a lost target and an error in drawing.</summary>
    [SkippableTheory, Trait("Requires", "Gpu"), Trait("Requires", "Artwork"), Trait("Tier", "Live")]
    [InlineData("800x480", "classic", "--displays")]
    [InlineData("800x480", "modern", "--displays")]
    [InlineData("1920x1080", "classic", "--displays")]
    [InlineData("1920x1080", "modern", "--displays")]
    [InlineData("800x480", "classic", "--only-display")]
    [InlineData("800x480", "modern", "--only-display")]
    [InlineData("1920x1080", "classic", "--only-display")]
    [InlineData("1920x1080", "modern", "--only-display")]
    public Task The_display_is_right_and_covers_nothing(string size, string skin, string checks) =>
        MA027CockpitInteriorTests.RunProof(size, skin, checks);
}
