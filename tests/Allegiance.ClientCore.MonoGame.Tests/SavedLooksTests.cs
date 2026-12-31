using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>EG1 — a look saved by 1.0.0 or 1.0.1 stays that look when the look gets something new.</summary>
public sealed class SavedLooksTests
{
    private static readonly WholeLook[] Ready = [WholeLook.New, WholeLook.Best, WholeLook.Original];

    /// <summary>A profile as 1.0.0 wrote it, with some options changed by hand.</summary>
    private static string Json(WholeLook look, params (string Key, object Value)[] changed)
    {
        var all = SavedLooks.Before(look).ToDictionary(p => p.Key, p => VisualFlags.Find(p.Key) is { Kind: VisualFlagKind.Choice } ? p.Value : (object)(p.Value == "on"));
        all["viewRange"] = 12000;   // no look decides this
        foreach (var (key, value) in changed) all[key] = value;
        return JsonSerializer.Serialize(all);
    }

    private static WholeLook Reads(VisualOptions visuals, WholeLook like)
    {
        var now = WholeLooks.Of(like); now.Visuals = visuals;
        return WholeLooks.Which(now, true, true);
    }

    [Theory]
    [InlineData(WholeLook.New)] [InlineData(WholeLook.Best)] [InlineData(WholeLook.Original)]
    public void A_look_of_an_older_version_is_that_look_today(WholeLook look)
    {
        var read = JsonSerializer.Deserialize<VisualOptions>(Json(look))!;
        Assert.Equal(look, Reads(read, look));
        Assert.Equal(12000f, read.Value(VisualFlags.ViewRangeKey));
        var again = JsonSerializer.Deserialize<VisualOptions>(JsonSerializer.Serialize(read))!;   // only once
        Assert.Null(again.MovedTo);
        Assert.Equal(look, Reads(again, look));
    }

    [Theory]
    [InlineData(WholeLook.New)] [InlineData(WholeLook.Best)] [InlineData(WholeLook.Original)]
    public void One_option_changed_by_hand_and_everything_stays_as_it_was_left(WholeLook look)
    {
        foreach (var (key, value) in SavedLooks.Before(look))
        {
            if (VisualFlags.Find(key) is not { } flag) continue;
            if (key == VisualFlags.FinalShotKey || key == VisualFlags.PreLockKey && look == WholeLook.Best) continue;   // the next test
            object other = flag.Kind == VisualFlagKind.Toggle ? value != "on" : flag.Choices!.Last(c => c != value);
            string json = Json(look, (key, other));
            if (Ready.Any(l => SavedLooks.Before(l).All(p => p.Key == key ? p.Value == (other as string ?? ((bool)other ? "on" : "off")) : p.Value == SavedLooks.Before(look)[p.Key]))) continue;
            var read = JsonSerializer.Deserialize<VisualOptions>(json)!;
            Assert.Null(read.MovedTo);
            foreach (var (k, v) in SavedLooks.Before(look))
                if (k != key && VisualFlags.Find(k) is { } f) Assert.Equal(v, f.Kind == VisualFlagKind.Toggle ? read.IsOn(k) ? "on" : "off" : VisualOptions.ChoiceName(f, read));
        }
    }

    [Fact]
    public void What_a_look_gives_everybody_now_does_not_count_as_a_change()
    {
        var read = JsonSerializer.Deserialize<VisualOptions>(Json(WholeLook.Best, ("finalShot", true), ("hud.preLock", true)))!;
        Assert.Equal(WholeLook.Best, Reads(read, WholeLook.Best));
        Assert.True(read.IsOn(VisualFlags.FinalShotKey) && read.IsOn(VisualFlags.PreLockKey));
        read = JsonSerializer.Deserialize<VisualOptions>(Json(WholeLook.New))!;
        Assert.True(read.IsOn(VisualFlags.FinalShotKey));    // new for everyone
        Assert.False(read.IsOn(VisualFlags.PreLockKey));
    }

    [Fact]
    public void An_option_that_no_longer_exists_counts_as_a_change()
    {
        var read = JsonSerializer.Deserialize<VisualOptions>(Json(WholeLook.Best, ("engine.nozzleGlow", true)))!;
        Assert.Null(read.MovedTo);
        Assert.False(read.IsOn(VisualFlags.EngineGlowFadeKey));
    }

    [Fact]
    public void What_was_never_written_was_the_new_look_and_no_choice_is_made_up()
    {
        var read = JsonSerializer.Deserialize<VisualOptions>("""{"radialVisibility":true}""")!;
        Assert.Null(read.MovedTo);
        Assert.DoesNotContain("chaff.look", JsonSerializer.Serialize(read));
    }

    [Theory]
    [InlineData("""{"engine.factionTint":true,"engine.nozzleGlow":false}""", true)]                          // from before
    [InlineData("""{"engine.factionTint":false,"engine.nozzleGlow":false}""", false)]                        // an own mix with native's glow
    [InlineData("""{"engine.factionTint":false,"engine.halfSphere":true}""", true)]                          // chosen by hand
    [InlineData("""{"engine.factionTint":true,"engine.halfSphere":false}""", false)]
    public void An_own_mix_gets_the_half_spheres_unless_it_has_the_originals_engine_glow(string json, bool on)
        => Assert.Equal(on, JsonSerializer.Deserialize<VisualOptions>(json)!.IsOn(VisualFlags.EngineHalfSphereKey));

    [Fact]
    public void The_profile_is_saved_once_with_the_look_it_was_moved_to()
    {
        string path = Path.Combine(Path.GetTempPath(), "eg1-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"visuals\":" + Json(WholeLook.Best) + ",\"OtherLook\":{\"Visuals\":" + Json(WholeLook.Original) + ",\"ClassicEffects\":true}}");
            var prefs = IntroPreferences.Load(path);
            Assert.Equal(WholeLook.Best, Reads(prefs.Visuals!, WholeLook.Best));
            Assert.Equal(WholeLook.Original, Reads(prefs.OtherLook!.Visuals!, WholeLook.Original));
            Assert.Contains("engine.halfSphere", File.ReadAllText(path));
            var second = IntroPreferences.Load(path);
            Assert.Null(second.Visuals!.MovedTo); Assert.Null(second.OtherLook!.Visuals!.MovedTo);
            Assert.Equal(WholeLook.Best, Reads(second.Visuals!, WholeLook.Best));
        }
        finally { File.Delete(path); }
    }

    private static string Json101(WholeLook look, params (string Key, object Value)[] changed)
    {
        var all = SavedLooks.Before(look, v101: true).ToDictionary(p => p.Key, p => VisualFlags.Find(p.Key) is { Kind: VisualFlagKind.Choice } ? p.Value : (object)(p.Value == "on"));
        foreach (var (key, value) in changed) all[key] = value;
        return JsonSerializer.Serialize(all);
    }

    [Theory]
    [InlineData(WholeLook.New)] [InlineData(WholeLook.Best)] [InlineData(WholeLook.Original)]
    public void A_look_of_1_0_1_is_that_look_today(WholeLook look)
    {
        var read = JsonSerializer.Deserialize<VisualOptions>(Json101(look))!;
        Assert.Equal(look, Reads(read, look));
        string fire = VisualOptions.ChoiceName(VisualFlags.Find(VisualFlags.ExplosionFireKey)!, read);
        Assert.Equal(look == WholeLook.Best ? "a" : "standard", fire);
        var again = JsonSerializer.Deserialize<VisualOptions>(JsonSerializer.Serialize(read))!;
        Assert.Null(again.MovedTo);
        Assert.Equal(look, Reads(again, look));
    }

    [Theory]
    [InlineData(WholeLook.New)] [InlineData(WholeLook.Best)] [InlineData(WholeLook.Original)]
    public void One_option_of_1_0_1_changed_by_hand_and_everything_stays(WholeLook look)
    {
        foreach (var (key, value) in SavedLooks.Before(look, v101: true))
        {
            var flag = VisualFlags.Find(key)!;
            object other = flag.Kind == VisualFlagKind.Toggle ? value != "on" : flag.Choices!.Last(c => c != value);
            var read = JsonSerializer.Deserialize<VisualOptions>(Json101(look, (key, other)))!;
            Assert.True(read.MovedTo is null, key);
            Assert.Equal("standard", VisualOptions.ChoiceName(VisualFlags.Find(VisualFlags.ExplosionFireKey)!, read));
        }
    }

    /// <summary>Copied from tag v1.0.1: <c>VisualFlagsTests</c>, <c>WholeLooks.OriginalVisuals</c> and <c>BestVisuals</c>.</summary>
    [Fact]
    public void The_second_table_is_what_1_0_1_wrote()
    {
        var plain = SavedLooks.Before(WholeLook.New, v101: true); var best = SavedLooks.Before(WholeLook.Best, v101: true);
        var original = SavedLooks.Before(WholeLook.Original, v101: true);
        Assert.Equal((38, 38, 38), (plain.Count, best.Count, original.Count));
        Assert.Equal(("on", "on", "on"), (plain["engine.halfSphere"], plain["explosions.ejecta"], plain["menu.picture"]));
        Assert.Equal(("on", "on", "b"), (best["engine.glowFromThrust"], best["hud.preLock"], best["modelLights.look"]));
        Assert.Equal("menu.sky", Assert.Single(original, p => p.Value == "on").Key);
    }

    /// <summary>Written out from the version that is out, so that a change of the table cannot pass unnoticed.</summary>
    [Fact]
    public void The_table_is_what_1_0_0_wrote()
    {
        var best = SavedLooks.Before(WholeLook.Best); var original = SavedLooks.Before(WholeLook.Original);
        Assert.Equal((37, 37), (best.Count, original.Count));
        Assert.Equal(("on", "off", "b", "off"), (best["engine.factionTint"], best["engine.glowFromThrust"], best["modelLights.look"], best["explosions.ejecta"]));
        Assert.All(original.Where(p => p.Value is "on"), p => Assert.Fail(p.Key));   // nothing new is on in the original
        Assert.All(original.Where(p => p.Key.EndsWith(".look")), p => Assert.Contains(p.Value, new[] { "classic", "standard", "off" }));
    }
}
