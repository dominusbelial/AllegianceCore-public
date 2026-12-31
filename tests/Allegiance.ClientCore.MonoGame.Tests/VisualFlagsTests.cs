using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P979 — the <c>visuals.*</c> flag framework: one table drives the profile
/// group, the <c>--visuals</c> launch override, the options page and the
/// startup log. Every flag defaults OFF (the native look stays the default
/// path); unknown profile keys are ignored, and a missing group resolves to the
/// defaults.
/// </summary>
public sealed class VisualFlagsTests
{
    /// <summary>A player cannot know what "a" is.</summary>
    [Fact]
    public void Every_choice_has_a_name_a_player_understands_and_keeps_its_key_in_the_file()
    {
        foreach (var flag in VisualFlags.Definitions)
        {
            if (flag.Kind != VisualFlagKind.Choice) { Assert.Null(flag.ChoiceNames); continue; }
            Assert.Equal(flag.Choices!.Length, flag.ChoiceNames!.Length);
            Assert.Equal(flag.ChoiceNames.Length, flag.ChoiceNames.Distinct().Count());
            for (int i = 0; i < flag.Choices.Length; i++)
            {
                var (key, name) = (flag.Choices[i], flag.ChoiceNames[i]);
                Assert.True(name.Length > 2 && char.IsUpper(name[0]) && name != key, $"{flag.Key}: '{name}'");
                if (key == "classic") Assert.Equal("Original", name);
                if (key == "a") Assert.Equal("New", name);
                var options = new VisualOptions();
                options.SetChoice(flag.Key, i);
                Assert.Equal(name, VisualOptions.DescribeValue(flag, options));
                Assert.Contains($"\"{flag.Key}\":\"{key}\"", System.Text.Json.JsonSerializer.Serialize(options));
                Assert.Contains($"{flag.Key}={key}", options.Describe());
                Assert.Equal(i, VisualOptions.Parse($"{flag.Key}={key}", out _).Choice(flag.Key));
            }
        }
    }

    [Fact]
    public void Defaults_follow_the_table_and_the_table_is_well_formed()
    {
        var options = new VisualOptions();
        Assert.True(options.RadialVisibility);
        Assert.False(options.RemoteTimeline);
        Assert.Equal(10000f, options.ViewRange);
        Assert.Contains(VisualFlags.Definitions, d => d.Key == VisualFlags.RadialVisibilityKey);
        Assert.Contains(VisualFlags.Definitions, d => d.Key == VisualFlags.ViewRangeKey);
        Assert.Contains(VisualFlags.Definitions, d => d.Key == VisualFlags.RemoteTimelineKey);
        // A table of definitions, not code: every row is complete enough for the
        // options page to render it without special-casing the flag.
        foreach (var definition in VisualFlags.Definitions)
        {
            Assert.False(string.IsNullOrWhiteSpace(definition.Key));
            Assert.False(string.IsNullOrWhiteSpace(definition.Label));
            Assert.False(string.IsNullOrWhiteSpace(definition.Description));
            if (definition.Kind == VisualFlagKind.Range) Assert.True(definition.MaxValue > definition.MinValue);
            if (definition.Kind == VisualFlagKind.Choice) Assert.True(definition.Choices!.Distinct().Count() > 1);
        }
        // P1107 — `compactHud` is the newest row (default ON since 2026-11-28, Modern only).
        // P1154 — `trail.perEngine` is default OFF: native draws one ribbon.
        // TS1 — `trail.softEnd` is default ON: the owner asked for it on 2026-12-26.
        // NG4 — `engine.factionTint` is default ON since 2026-12-22 (native's glow colour is the same for every side).
        // NG4B — `engine.glowFromThrust` is default OFF: native's glow follows the throttle only.
        // NG4C — `engine.glowFade` is default OFF: native changes the glow at once.
        // EG1 — `engine.halfSphere` is default ON: the owner chose it on 2026-12-28 (native lights nothing in the opening).
        // FX1, HX1 — `explosions.ejecta` is default ON, and FS1 — `finalShot` too: the owner chose them for everyone on 2026-12-28.
        // MA010 — `hangar.itemPurpose` is default OFF: native shows only its own item description.
        // MA027 — `cockpit-interior` is default OFF: native draws nothing in the internal view.
        // MA028 — `cockpit-displays` is default OFF: it needs that cabin.
        // WL1 — `asteroids.remodel` is default ON since 2026-12-27: the rocks belong to the new look (AS2 had it off).
        // SK3F — `space.sun`, `space.skyLight` and `space.planets` are default ON: the owner chose them for everyone on 2026-12-27.
        // LA1 — `menu.picture` is default ON: the owner chose it for everyone on 2026-12-28.
        // LA1 — `menu.sky` is default ON: the menus stood before a black screen.
        // AL1 — `aleph.look` has four names. AL2 — `a` is the default: the owner chose it on 2026-12-24.
        // FX4, FX3 — `shots.look`, `shieldHits.look` and `miningBeam.look` are `a`: the owner chose them on 2026-12-24.
        // FX5 — `laserCannon.look` is `a`: the owner chose it on 2026-12-24.
        // DF1 — `damageFlash.look` is `edge`: the full red view was the port's own addition; native only blinks the gauges.
        // BP1 — `booster.look` is `a`: the owner chose it on 2026-12-24.
        // CS1 — `chaff.look` is `classic`: the owner chose native's chaff on 2026-12-25.
        // NL1 — `modelLights.look` is `a`: the owner chose it on 2026-12-25.
        // FA1 — `factionArt.look` is `a`: the owner chose it on 2026-12-25.
        // LV1 — `launchView` is `a`: the owner chose it on 2026-12-25.
        // SM1 — `sectorMap.look` is `a`: the owner chose it on 2026-12-25.
        Assert.Equal("radialVisibility=on remoteTimeline=off viewRange=10000 subtleDust=on simStars=on simGlare=on starStreaks=on space.hdrPipeline=on space.hdrAces=off space.simPalette=off space.sun=on space.skyLight=on space.planets=on space.lightning=off space.eclipses=off menu.picture=on menu.sky=on constructionHandoff=off hangar.loadoutV2=on hangar.itemPurpose=off hud.jetSkin=off ships.fullDetail=on hud.bombWarning=on hud.preLock=off aleph.glimpse=off aleph.transitSwell=off aleph.bombPulse=off aleph.look=a shots.look=a laserCannon.look=a shieldHits.look=a miningBeam.look=a damageFlash.look=edge booster.look=a hullHits.look=classic rockHits.look=classic stationRing.look=classic explosions.light=standard explosions.fire=standard explosions.base=standard explosions.debris=standard explosions.sound=a heavyWeapons.look=classic modelLights.look=a factionArt.look=a launchView=a finalShot=on sectorMap.look=a trail.perEngine=off trail.softEnd=on engine.factionTint=on engine.glowFromThrust=off engine.glowFade=off engine.halfSphere=on explosions.ejecta=on ships.damageWear=off stations.damageWear=off asteroids.remodel=on cockpit-interior=off cockpit-displays=off crystalLance=off contacts.markerFade=off compactHud=on chaff.look=classic", options.Describe());
    }

    /// <summary>Domingo 2026-11-09 ("those image settings look amazing, it should be
    /// the new default for the MonoGame client"): the approved look is ON for a fresh
    /// profile; remote smoothing and the ACES comparison curve stay opt-in.</summary>
    [Fact]
    public void Approved_look_is_the_default_and_the_rest_stay_opt_in()
    {
        string[] on = { VisualFlags.RadialVisibilityKey, VisualFlags.SubtleDustKey, VisualFlags.SimStarsKey,
                        VisualFlags.SimGlareKey, VisualFlags.StarStreaksKey, VisualFlags.HdrPipelineKey,
                        VisualFlags.LoadoutV2Key,     // Loadout V2 approved 2026-11-16
                        VisualFlags.ShipFullDetailKey,     // full ship detail approved 2026-11-20
                        VisualFlags.BombWarningKey,    // Nova Bomb warning asked for 2026-12-25
                        VisualFlags.TrailSoftEndKey,   // asked for 2026-12-26
                        VisualFlags.SunKey, VisualFlags.SkyLightKey, VisualFlags.PlanetsKey,   // for everyone since 2026-12-27
                        VisualFlags.MenuPictureKey, VisualFlags.MenuSkyKey,   // asked for 2026-12-28
                        VisualFlags.ExplosionEjectaKey, VisualFlags.FinalShotKey,   // for everyone since 2026-12-28
                        VisualFlags.AsteroidRemodelKey,   // part of the new look since 2026-12-27
                        VisualFlags.EngineFactionTintKey,  // faction tint approved 2026-12-22
                        VisualFlags.EngineHalfSphereKey,   // half spheres approved 2026-12-28
                        VisualFlags.CompactHudKey };       // compact Modern HUD approved 2026-11-28
        foreach (var definition in VisualFlags.Definitions)
            if (definition.Kind == VisualFlagKind.Toggle)
                Assert.Equal(System.Array.IndexOf(on, definition.Key) >= 0, definition.DefaultOn);
        var native = VisualOptions.Parse(string.Join(",", System.Linq.Enumerable.Select(on, k => k + "=off")), out var warnings);
        Assert.Empty(warnings);
        foreach (var key in on) Assert.False(native.IsOn(key));
    }

    [Fact]
    public void Toggle_hotkeys_are_unique_on_the_visuals_page()
    {
        // P982 and P985 both claimed 'T' in parallel; the page's U/D are the range steps.
        var keys = VisualFlags.Definitions.Where(d => d.Hotkey != '\0').Select(d => d.Hotkey).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.DoesNotContain('U', keys);
        Assert.DoesNotContain('D', keys);
    }

    [Theory]
    [InlineData("radialVisibility=on", true, 10000f)]
    [InlineData("radialVisibility=ON", true, 10000f)]
    [InlineData("RadialVisibility=true", true, 10000f)]
    [InlineData("radialVisibility=1", true, 10000f)]
    [InlineData("radialVisibility", true, 10000f)]           // bare key = on
    [InlineData("radialVisibility=off", false, 10000f)]
    [InlineData("radialVisibility=false,viewRange=12000", false, 12000f)]
    [InlineData(" radialVisibility = on , viewRange = 18000 ", true, 18000f)]
    public void Launch_override_parses_toggles_and_numbers(string spec, bool expectedOn, float expectedRange)
    {
        var options = VisualOptions.Parse(spec, out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(expectedOn, options.RadialVisibility);
        Assert.Equal(expectedRange, options.ViewRange);
    }

    [Theory]
    [InlineData("remoteTimeline", true)]
    [InlineData("remoteTimeline=on", true)]
    [InlineData("RemoteTimeline=true", true)]
    [InlineData("remoteTimeline=off", false)]
    public void Remote_timeline_launch_override_is_a_p979_visual_flag(string spec, bool expected)
    {
        var options = VisualOptions.Parse(spec, out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(expected, options.RemoteTimeline);
        Assert.True(options.RadialVisibility);
        Assert.Equal(10000f, options.ViewRange);
    }

    [Fact]
    public void Unknown_or_malformed_override_entries_warn_and_leave_other_keys_applied()
    {
        var options = VisualOptions.Parse(
            "skybox=on,radialVisibility=maybe,viewRange=twelve,radialVisibility=on", out var warnings);
        Assert.True(options.RadialVisibility);
        Assert.Equal(10000f, options.ViewRange);
        Assert.Equal(3, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("unknown key 'skybox'"));
        Assert.Contains(warnings, w => w.Contains("not on/off"));
        Assert.Contains(warnings, w => w.Contains("not a number"));
    }

    [Fact]
    public void Numeric_flags_clamp_to_the_table_bounds_with_a_warning()
    {
        var high = VisualOptions.Parse("viewRange=99999", out var highWarnings);
        Assert.Equal(50000f, high.ViewRange);
        Assert.Single(highWarnings);
        var low = VisualOptions.Parse("viewRange=10", out var lowWarnings);
        Assert.Equal(1000f, low.ViewRange);
        Assert.Single(lowWarnings);
        // Direct setters clamp the same way (the options page steps go through it).
        var direct = new VisualOptions();
        direct.SetValue(VisualFlags.ViewRangeKey, 1f);
        Assert.Equal(1000f, direct.ViewRange);
        direct.SetValue(VisualFlags.ViewRangeKey, float.NaN);
        Assert.Equal(10000f, direct.ViewRange);
    }

    [Fact]
    public void Launch_override_wins_over_the_profile_and_never_aliases_it()
    {
        var profile = new VisualOptions();
        profile.SetToggle(VisualFlags.RadialVisibilityKey, true);
        profile.SetValue(VisualFlags.ViewRangeKey, 14000f);

        var effective = VisualOptions.Resolve(profile, "radialVisibility=off", out var warnings);
        Assert.Empty(warnings);
        Assert.False(effective.RadialVisibility);
        Assert.Equal(14000f, effective.ViewRange);
        // Resolve works on a copy: the profile keeps what the player saved.
        Assert.True(profile.RadialVisibility);
        Assert.Equal(14000f, profile.ViewRange);
    }

    [Fact]
    public void Missing_group_and_unknown_json_keys_are_ignored()
    {
        var missing = JsonSerializer.Deserialize<VisualOptions>("null") ?? new VisualOptions();
        Assert.True(missing.RadialVisibility);
        Assert.Equal(10000f, missing.ViewRange);

        var json = JsonSerializer.Deserialize<VisualOptions>(
            """{ "radialVisibility": true, "remoteTimeline": true, "viewRange": 13000, "futureFlag": true, "tonemap": "film" }""");
        Assert.NotNull(json);
        Assert.True(json!.RadialVisibility);
        Assert.True(json.RemoteTimeline);
        Assert.Equal(13000f, json.ViewRange);

        var garbage = JsonSerializer.Deserialize<VisualOptions>("""{ "viewRange": "wide" }""");
        Assert.Equal(10000f, garbage!.ViewRange);
    }

    [Fact]
    public void Player_profile_round_trips_the_visuals_group()
    {
        string path = Path.Combine(Path.GetTempPath(), "p979-visuals-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var prefs = new IntroPreferences
            {
                Visuals = new VisualOptions(),
            };
            prefs.Visuals.SetToggle(VisualFlags.RadialVisibilityKey, true);
            prefs.Visuals.SetToggle(VisualFlags.RemoteTimelineKey, true);
            prefs.Visuals.SetValue(VisualFlags.ViewRangeKey, 16000f);
            prefs.Save(path);

            string written = File.ReadAllText(path);
            Assert.Contains("\"visuals\"", written);
            Assert.Contains("\"radialVisibility\": true", written);
            Assert.Contains("\"viewRange\": 16000", written);
            Assert.Contains("\"remoteTimeline\": true", written);

            var loaded = IntroPreferences.Load(path);
            Assert.NotNull(loaded.Visuals);
            Assert.True(loaded.Visuals!.RadialVisibility);
            Assert.True(loaded.Visuals.RemoteTimeline);
            Assert.Equal(16000f, loaded.Visuals.ViewRange);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void A_profile_without_the_group_loads_the_table_defaults()
    {
        string path = Path.Combine(Path.GetTempPath(), "p979-visuals-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var prefs = new IntroPreferences();
            Assert.Null(prefs.Visuals);
            prefs.Save(path);
            // The group stays absent until the Visuals page is first used, so a
            // legacy profile loads exactly the table defaults (approved look ON, rest OFF).
            var loaded = IntroPreferences.Load(path);
            Assert.Null(loaded.Visuals);
            Assert.True((loaded.Visuals ?? new VisualOptions()).RadialVisibility);
            var resolved = VisualOptions.Resolve(loaded.Visuals, null, out var warnings);
            Assert.Empty(warnings);
            Assert.True(resolved.RadialVisibility);
            Assert.False(resolved.RemoteTimeline);
            Assert.Equal(10000f, resolved.ViewRange);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
