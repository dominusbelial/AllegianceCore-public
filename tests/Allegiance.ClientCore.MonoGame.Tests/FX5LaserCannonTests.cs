using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Visual;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>FX5 — the looks of the laser cannon bolts behind <c>visuals.laserCannon.look</c>: the setting and its row, the four
/// types and no others, and the numbers of size, distance and flash. What is drawn (nothing before the muzzle or ahead of the head,
/// no allocations, thin lines, depth) is measured by <c>fx4-shot-proof check</c>, which <see cref="FX4ShotLookTests"/> runs. No
/// test here touches a player profile.</summary>
public sealed class FX5LaserCannonTests
{
    private static readonly ShotArt Red = new(new(1f, 0.1f, 0.04f), new(1f, 1f, 0.04f), 0.5f);

    private static ProjectileVisual Model(string name, float radius) => new(ProjectileVisualKind.Model, name, "", radius, 0f, 0f, 1f, 1f, 1f);

    [Fact]
    public void Electric_is_the_default_and_every_unknown_value_falls_back_to_it()
    {
        Assert.Equal(LaserCannonLook.Standard, ShotLookShape.CannonOf(null));
        var options = new VisualOptions();
        Assert.Equal(LaserCannonLook.Arc, ShotLookShape.CannonOf(options));
        foreach (int index in new[] { -1, 3, 99 })
        {
            options.SetChoice(VisualFlags.LaserCannonLookKey, 2);
            Assert.Equal(LaserCannonLook.Plasma, ShotLookShape.CannonOf(options));
            options.SetChoice(VisualFlags.LaserCannonLookKey, index);
            Assert.Equal(LaserCannonLook.Arc, ShotLookShape.CannonOf(options));
        }
        var stored = JsonSerializer.Deserialize<VisualOptions>("""{"laserCannon.look":"b"}""");
        Assert.Equal(LaserCannonLook.Plasma, ShotLookShape.CannonOf(VisualOptions.Resolve(stored, "laserCannon.look=classic", out var warnings)));
        Assert.Single(warnings);
        Assert.Equal(Enum.GetValues<LaserCannonLook>().Length, VisualFlags.Find(VisualFlags.LaserCannonLookKey)!.Choices!.Length);
        // A choice nobody made is not written.
        Assert.DoesNotContain("laserCannon.look", JsonSerializer.Serialize(new VisualOptions()));
    }

    [Theory]
    [InlineData("standard", LaserCannonLook.Standard)]
    [InlineData("a", LaserCannonLook.Arc)]
    [InlineData("B", LaserCannonLook.Plasma)]
    public void A_look_is_chosen_by_name_survives_the_profile_and_leaves_the_other_shots_alone(string name, LaserCannonLook look)
    {
        var chosen = VisualOptions.Resolve(null, "laserCannon.look=" + name, out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(look, ShotLookShape.CannonOf(chosen));
        Assert.Equal(ShotLook.Arc, ShotLookShape.Of(chosen));
        var profile = JsonSerializer.Deserialize<VisualOptions>($$"""{"laserCannon.look":"{{name}}","shots.look":"classic"}""")!;
        var again = JsonSerializer.Deserialize<VisualOptions>(JsonSerializer.Serialize(profile));
        Assert.Equal(look, ShotLookShape.CannonOf(again));
        Assert.Equal(ShotLook.Classic, ShotLookShape.Of(again));
        foreach (string bad in new[] { "\"classic\"", "7", "true", "null" })
            Assert.Equal(LaserCannonLook.Arc, ShotLookShape.CannonOf(JsonSerializer.Deserialize<VisualOptions>($$"""{"laserCannon.look":{{bad}}}""")));
    }

    [Fact]
    public void The_options_page_shows_the_row()
    {
        var options = new VisualOptions();
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, .1f, Visuals: options);
        var menu = new OptionsMenuModel();
        menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(state);
        string[] names = ["Like weapon shots", "New", "Boiling plasma"];
        for (int i = 0; i < names.Length; i++)
        {
            options.SetChoice(VisualFlags.LaserCannonLookKey, i);
            Assert.Contains(menu.Rows(state), r => r.Label.StartsWith("Laser cannon: " + names[i] + " - "));
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_four_laser_cannon_types_and_no_others_change()
    {
        Require.Artwork();
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc")));
        var heavy = core.ProjectileTypes.Where(t => ShotStyle.CannonOf(ProjectileVisual.Resolve(t.Value), Red, (0f, 250f, 0.5f)) is not null).Select(t => (int)t.Key).Order();
        Assert.Equal([75, 76, 79, 80], heavy);
        var weapons = core.PartTypes.Values.Where(p => p.Type is DataPartTypeIGC.Weapon { ProjectileTypeId: 75 or 76 or 79 or 80 }).Select(p => p.Name).Order();
        Assert.Equal(["EW Lsr Can 1", "EW Lsr Can 2", "EW Mini-LC 1", "EW Mini-LC 2"], weapons);
        // The standard look of the four is still the model with FX4's glow.
        foreach (short id in new short[] { 75, 76, 79, 80 })
            Assert.True(ShotStyle.Of(ProjectileVisual.Resolve(core.ProjectileTypes[id]), Red, (0f, 250f)) is { Over: true, Form: ShotForm.Streak });
    }

    [Fact]
    public void The_bolt_covers_the_models_own_length_and_its_strength_comes_from_the_models_numbers()
    {
        var full1 = ShotStyle.CannonOf(Model("dn_ptlascan1", 125f), Red, (0f, 250f, 0.5f), 0.5f)!.Value;
        var full2 = ShotStyle.CannonOf(Model("dn_ptlascan2", 125f), Red, (0f, 250f, 1.07f), 0.5f)!.Value;
        var mini1 = ShotStyle.CannonOf(Model("dn_ptlascan1", 75f), Red, (0f, 250f, 0.5f), 0.3f)!.Value;
        var mini2 = ShotStyle.CannonOf(Model("DN_PTLASCAN2", 75f), Red, (0f, 250f, 1.07f), 0.3f)!.Value;
        foreach (var (s, length) in new[] { (full1, 125f), (full2, 125f), (mini1, 75f), (mini2, 75f) })
        {
            Assert.Equal(ShotForm.Cannon, s.Form);
            Assert.Equal(0f, s.Offset - s.HalfLength, 3);     // from the shot's position, which is never behind the gun,
            Assert.Equal(length, s.Offset + s.HalfLength, 3);   // to the end of the model as native draws it
            Assert.Equal(Red.Main, s.Main);
        }
        Assert.True(mini1.Radius <= full1.Radius * 0.61f && mini2.Radius <= full2.Radius * 0.61f && mini1.Heart < full1.Heart);
        Assert.True(full2.Radius > full1.Radius && full2.Strength > full1.Strength && mini2.Radius > mini1.Radius);
        // Without a model there is nothing to follow, and nothing else is a cannon.
        Assert.Null(ShotStyle.CannonOf(Model("dn_ptlascan1", 125f), Red, (0f, 0f, 0f)));
        Assert.Null(ShotStyle.CannonOf(Model("bgrnd55", 20f), Red, (0f, 250f, 0.5f)));
        Assert.Null(ShotStyle.CannonOf(new(ProjectileVisualKind.Directional, "", "dn_ptlasbls1", 100f, 0f, 0f, 1f, 1f, 1f), Red, (0f, 250f, 0.5f)));
    }

    [Fact]
    public void Distance_only_takes_light_away_and_without_a_step()
    {
        var full = ShotStyle.CannonOf(Model("dn_ptlascan1", 125f), Red, (0f, 250f, 0.5f))!.Value;
        Assert.Equal(1f, ShotLookShape.CannonFar(full, 100f));
        Assert.InRange(ShotLookShape.CannonFar(full, ShotLookShape.CannonFarFrom), 0.1f, 0.3f);
        for (float d = 0f; d < 6000f; d += 10f)
            Assert.InRange(ShotLookShape.CannonFar(full, d) - ShotLookShape.CannonFar(full, d + 10f), 0f, 0.02f);
    }

    [Fact]
    public void The_flash_is_larger_and_longer_than_an_ordinary_one_and_the_firing_ships_own_is_dim()
    {
        Assert.InRange(ShotLookShape.CannonFlashSeconds, ShotLookShape.FlashSeconds * 1.2f, ShotLookShape.FlashSeconds * 1.6f);
        Assert.True(ShotLookShape.CannonFlashRadius(6f, 400f, false) > ShotLookShape.FlashRadius(6f, 400f) * 1.5f);
        for (float distance = 1f; distance < 800f; distance += 3f)
            for (float age = 0f; age < 0.15f; age += 0.005f)
            {
                float own = ShotLookShape.CannonFlash(age, distance, true), other = ShotLookShape.CannonFlash(age, distance, false);
                Assert.InRange(own, 0f, 0.35f);
                Assert.True(own <= other * 0.36f);
                if (age >= ShotLookShape.CannonFlashSeconds || distance <= 10f || distance >= ShotLookShape.FlashDistance) Assert.Equal(0f, other);
                Assert.InRange(ShotLookShape.CannonFlashRadius(9f, distance, true) / distance, 0f, 1f / 28f + 1e-5f);
            }
    }
}
