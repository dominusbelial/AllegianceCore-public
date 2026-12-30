using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>WL1 — the look of the whole game in one choice.</summary>
public sealed class WholeLookTests
{
    private static readonly WholeLook[] Ready = [WholeLook.New, WholeLook.Best, WholeLook.Original];

    [Fact]
    public void A_new_player_has_the_new_look()
    {
        var fresh = new IntroPreferences();
        Assert.False(fresh.ClassicEffects);
        var now = new LookState { Visuals = fresh.Visuals, Sky = new UpscalingSettings().Sky, NewSoundMix = fresh.NewSoundMix, NewEffects = fresh.NewEffects, Remodelled = false };
        Assert.Equal(WholeLook.New, WholeLooks.Which(now, remodels: false, newMix: true));
    }

    [Fact]
    public void Every_ready_look_is_recognised_and_none_is_another()
    {
        foreach (var look in Ready) Assert.Equal(look, WholeLooks.Which(WholeLooks.Of(look), remodels: true, newMix: true));
        var own = WholeLooks.Of(WholeLook.Original); own.NewEffects = true;
        Assert.Equal(WholeLook.Own, WholeLooks.Which(own, true, true));
        var black = WholeLooks.Of(WholeLook.New); black.Sky = "black";   // the light sky fits every look
        Assert.Equal(WholeLook.New, WholeLooks.Which(black, true, true));
    }

    [Theory]
    [InlineData(WholeLooks.OriginalVisuals)]
    [InlineData(WholeLooks.BestVisuals)]
    public void The_lists_name_only_switches_that_exist(string list)
    {
        VisualOptions.Parse(list, out var warnings);
        Assert.Empty(warnings);
        var original = WholeLooks.OriginalVisuals.Split(',').Select(pair => pair.Split('=')[0]).ToHashSet();
        Assert.All(list.Split(','), pair => Assert.Contains(pair.Split('=')[0], original));   // or going back would leave it on
    }

    [Fact]
    public void Remodelled_rocks_belong_to_the_new_look()
    {
        Assert.True(WholeLooks.Of(WholeLook.New).Visuals!.IsOn(VisualFlags.AsteroidRemodelKey));
        Assert.False(WholeLooks.Of(WholeLook.Original).Visuals!.IsOn(VisualFlags.AsteroidRemodelKey));
    }

    [Theory]
    [InlineData(WholeLook.New, 0)]
    [InlineData(WholeLook.Best, 1)]
    [InlineData(WholeLook.Original, 0)]
    public void Explosions_light_the_ships_in_the_best_look_only(WholeLook look, int choice)
        => Assert.Equal(choice, WholeLooks.Of(look).Visuals!.Choice(VisualFlags.ExplosionLightKey));

    [Fact]
    public void Every_size_of_a_spark_is_equally_bright()
    {
        double Mean(int w, int h) => Rendering.ExplosionEjectaRenderer.SparkLevel(w, h).Average(c => c.A);
        double full = Mean(256, 64);
        Assert.All(new[] { (128, 32), (64, 16), (32, 8), (16, 4), (4, 1), (1, 1) }, size => Assert.InRange(Mean(size.Item1, size.Item2), full * 0.93, full * 1.07));
    }

    /// <summary>What the owner approved for each look. A new effect that is approved gets a row here, so that it cannot stay off unnoticed.</summary>
    [Theory]
    [InlineData(VisualFlags.ExplosionEjectaKey, true, true, false)]
    [InlineData(VisualFlags.FinalShotKey, true, true, true)]
    [InlineData(VisualFlags.PreLockKey, false, true, false)]
    [InlineData(VisualFlags.SunKey, true, true, false)]
    [InlineData(VisualFlags.SkyLightKey, true, true, false)]
    [InlineData(VisualFlags.PlanetsKey, true, true, false)]
    [InlineData(VisualFlags.AsteroidRemodelKey, true, true, false)]
    [InlineData(VisualFlags.TrailSoftEndKey, true, true, false)]
    [InlineData(VisualFlags.EngineFactionTintKey, true, true, false)]
    [InlineData(VisualFlags.BombWarningKey, true, true, true)]
    [InlineData(VisualFlags.MenuSkyKey, true, true, true)]
    public void Each_look_has_what_was_approved_for_it(string flag, bool inNew, bool inBest, bool inOriginal)
    {
        foreach (var (look, on) in new[] { (WholeLook.New, inNew), (WholeLook.Best, inBest), (WholeLook.Original, inOriginal) })
        {
            var player = new VisualOptions();   // a profile that never chose anything
            WholeLooks.Copy(WholeLooks.Of(look).Visuals, player);
            Assert.True(player.IsOn(flag) == on, $"{flag} in {WholeLooks.Name(look)}");
        }
    }

    [Fact]
    public void The_pre_lock_sign_goes_with_the_best_look_and_a_choice_by_hand_is_an_own_mix()
    {
        var player = new VisualOptions();
        foreach (var (look, on) in new[] { (WholeLook.Best, true), (WholeLook.Original, false), (WholeLook.Best, true), (WholeLook.New, false) })
        {
            WholeLooks.Copy(WholeLooks.Of(look).Visuals, player);
            Assert.Equal(on, player.IsOn(VisualFlags.PreLockKey));
        }
        var own = WholeLooks.Of(WholeLook.New); own.Visuals!.SetToggle(VisualFlags.PreLockKey, true);
        Assert.Equal(WholeLook.Own, WholeLooks.Which(own, true, true));
    }

    [Fact]
    public void A_saved_choice_wins_over_a_new_default()
    {
        string path = Path.Combine(Path.GetTempPath(), "hx1-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var prefs = IntroPreferences.Load(path); prefs.Visuals = new();
            prefs.Visuals.SetToggle(VisualFlags.PreLockKey, true); prefs.Visuals.SetToggle(VisualFlags.FinalShotKey, false); prefs.Visuals.SetToggle(VisualFlags.ExplosionEjectaKey, false);
            prefs.Save(path);
            var back = IntroPreferences.Load(path).Visuals!;
            Assert.True(back.IsOn(VisualFlags.PreLockKey)); Assert.False(back.IsOn(VisualFlags.FinalShotKey)); Assert.False(back.IsOn(VisualFlags.ExplosionEjectaKey));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_menu_picture_belongs_to_the_new_looks_and_the_original_keeps_its_sky()
    {
        Assert.True(WholeLooks.Of(WholeLook.New).Visuals!.IsOn(VisualFlags.MenuPictureKey));
        Assert.True(WholeLooks.Of(WholeLook.Best).Visuals!.IsOn(VisualFlags.MenuPictureKey));
        Assert.False(WholeLooks.Of(WholeLook.Original).Visuals!.IsOn(VisualFlags.MenuPictureKey));
        Assert.All(Ready, look => Assert.True(WholeLooks.Of(look).Visuals!.IsOn(VisualFlags.MenuSkyKey)));

        var player = new VisualOptions();
        WholeLooks.Copy(WholeLooks.Of(WholeLook.Original).Visuals, player);
        Assert.False(player.IsOn(VisualFlags.MenuPictureKey));
        WholeLooks.Copy(WholeLooks.Of(WholeLook.New).Visuals, player);
        Assert.True(player.IsOn(VisualFlags.MenuPictureKey));
    }

    [Fact]
    public void Nothing_that_decides_a_fight_is_in_a_look()
    {
        string[] covered = [.. WholeLooks.OriginalVisuals.Split(',').Select(pair => pair.Split('=')[0])];
        foreach (string key in new[] { VisualFlags.RadialVisibilityKey, VisualFlags.ViewRangeKey, VisualFlags.RemoteTimelineKey, VisualFlags.ShipFullDetailKey,
            VisualFlags.CompactHudKey, VisualFlags.FinalShotKey, VisualFlags.BombWarningKey, VisualFlags.HdrPipelineKey, VisualFlags.SectorMapLookKey })
            Assert.DoesNotContain(key, covered);

        var player = new VisualOptions();
        player.SetToggle(VisualFlags.CompactHudKey, true); player.SetToggle(VisualFlags.RadialVisibilityKey, false);
        WholeLooks.Copy(WholeLooks.Of(WholeLook.Original).Visuals, player);
        Assert.True(player.IsOn(VisualFlags.CompactHudKey)); Assert.False(player.IsOn(VisualFlags.RadialVisibilityKey));
        Assert.False(player.IsOn(VisualFlags.SunKey));
        WholeLooks.Copy(WholeLooks.Of(WholeLook.New).Visuals, player);
        Assert.True(player.IsOn(VisualFlags.SunKey));
    }

    [Fact]
    public void The_original_brings_the_classic_hud_and_the_way_back_the_players_own()
    {
        var original = WholeLooks.Of(WholeLook.Original); var fresh = WholeLooks.Of(WholeLook.New);
        Assert.Equal("classic", WholeLooks.HudOf(original, "modern"));
        Assert.Equal("modern", WholeLooks.HudOf(fresh, "classic"));
        Assert.Equal("jet", WholeLooks.HudOf(fresh, "jet"));
        fresh.HudSkin = "classic";   // a player who flies the new look with the classic HUD
        Assert.Equal("classic", WholeLooks.HudOf(fresh, "classic"));
        Assert.Equal(WholeLook.New, WholeLooks.Which(fresh, true, true));
    }

    [Fact]
    public void The_menu_goes_round_and_offers_an_own_mix_while_it_is_kept()
    {
        WholeLook[] Round(bool own) { var l = WholeLook.New; return [.. Enumerable.Range(0, 4).Select(_ => l = WholeLooks.Next(l, own))]; }
        Assert.Equal([WholeLook.Best, WholeLook.Original, WholeLook.New, WholeLook.Best], Round(false));
        Assert.Equal([WholeLook.Best, WholeLook.Original, WholeLook.Own, WholeLook.New], Round(true));
    }

    [Fact]
    public void A_kept_mix_survives_the_profile()
    {
        string path = Path.Combine(Path.GetTempPath(), "wl1-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var prefs = IntroPreferences.Load(path); prefs.Save(path);
            Assert.DoesNotContain("Look", File.ReadAllText(path).Replace("LookPacks", ""));   // a profile that never switched stays as it is
            var mix = WholeLooks.Of(WholeLook.Best); mix.Visuals!.SetToggle(VisualFlags.SunKey, false); mix.NewSoundMix = false;
            prefs.OtherLook = mix; prefs.OwnLook = WholeLooks.Of(WholeLook.Original); prefs.Save(path);
            var back = IntroPreferences.Load(path);
            Assert.Equal(WholeLook.Original, WholeLooks.Which(back.OwnLook!, true, true));
            Assert.False(back.OtherLook!.Visuals!.IsOn(VisualFlags.SunKey)); Assert.False(back.OtherLook.NewSoundMix);
            Assert.True(back.OtherLook.Visuals.IsOn(VisualFlags.AlephGlimpseKey));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_options_start_with_the_look_where_there_is_one()
    {
        var state = new OptionsMenuModel.OptionsState(MusicOn: true, FilterChatsToAll: true, LinearControls: false, FlipY: false, false, 0);
        Assert.DoesNotContain(new OptionsMenuModel().Rows(state), r => r.Command == OptionsMenuModel.OptionsCommand.CycleWholeLook);   // the browser
        foreach (var look in Ready)
            Assert.StartsWith("Look: " + WholeLooks.Name(look), new OptionsMenuModel().Rows(state with { Look = look })[0].Label);
        var rows = new OptionsMenuModel().Rows(state with { Look = WholeLook.New, Remodels = "installed" });
        Assert.Equal(OptionsMenuModel.OptionsCommand.OpenRemodels, rows[2].Command);
        Assert.Equal(rows.Count, rows.Select(r => r.Hotkey).Distinct().Count());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void The_original_look_has_no_detailed_textures(bool lighting)
    {
        Assert.Equal(HdDrawMode.Off, HdMaterialRenderer.ModeFor(true, lighting, originalLook: true));
        Assert.NotEqual(HdDrawMode.Off, HdMaterialRenderer.ModeFor(true, lighting));
        Assert.Equal(HdDrawMode.Off, HdMaterialRenderer.ModeFor(false, lighting));
    }
}
