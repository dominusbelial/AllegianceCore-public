using Allegiance.ClientCore.MonoGame;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P576/P588/P607 — the sky tier + aleph-glimpse LAUNCH defaults: the sky tier
/// defaults to <b>black</b> (P588 — the new DEFAULT, per Domingo's dislike of
/// the dome's "stitched fabric" seams), black draws NO nebula dome, the native
/// and HD tiers remain opt-in, and the aleph destination-glimpse / transit
/// flare defaults <b>OFF</b> in the registry (P1123).
/// </summary>
public class SkyLaunchOptionDefaultsTests
{
    [Fact]
    public void AlephGlimpse_DefaultsToRegistryWithoutOverride()
    {
        // No compatibility override: the visual registry/profile supplies the value.
        var o = new Game1.LaunchOptions();
        Assert.Null(o.AlephGlimpse);
        Assert.False(AlephGlimpseFlag.DefaultOn);
    }

    [Fact]
    public void AlephGlimpse_CanBeSwitchedOff()
    {
        // An explicit --aleph-glimpse off must be representable (P607).
        var o = new Game1.LaunchOptions { AlephGlimpse = false };
        Assert.Equal(false, o.AlephGlimpse);
    }

    [Fact]
    public void AlephGlimpseFlag_OnValuesParseOn()
    {
        // --aleph-glimpse=on / "ON" both resolve ON.
        Assert.Equal(true, AlephGlimpseFlag.Parse("on"));
        Assert.Equal(true, AlephGlimpseFlag.Parse("ON"));
    }

    [Fact]
    public void AlephGlimpseFlag_OffParsesToOff()
    {
        // --aleph-glimpse off / =off parse OFF (P607).
        Assert.Equal(false, AlephGlimpseFlag.Parse("off"));
        Assert.Equal(false, AlephGlimpseFlag.Parse("OFF"));
    }

    [Fact]
    public void AlephGlimpseFlag_AbsentOrGarbageIsNull_PreservesRegistryAtCaller()
    {
        // A bare --aleph-glimpse with no value (null) or an unrecognised value
        // returns null so the caller preserves the profile/registry value.
        Assert.Null(AlephGlimpseFlag.Parse(null));
        Assert.Null(AlephGlimpseFlag.Parse("banana"));
        Assert.False(AlephGlimpseFlag.DefaultOn);
    }

    [Fact]
    public void SkyTier_DefaultsToBlack()
    {
        // P588 — the default sky is now black (point stars + native planet, no
        // dome). Failing-first: before P588 the default was "native".
        var o = new Game1.LaunchOptions();
        Assert.Equal("black", o.SkyTier);
    }

    [Fact]
    public void SkyTier_DefaultResolvesToBlack()
    {
        // P588 — an unset/unknown sky tier must resolve to the default, black.
        Assert.Equal("black", Game1.LaunchOptions.EffectiveSkyTier(null));
        Assert.Equal("black", Game1.LaunchOptions.EffectiveSkyTier(""));
        Assert.Equal("black", Game1.LaunchOptions.EffectiveSkyTier("garbage"));
    }

    [Fact]
    public void SkyTier_EachTierCanBeSelected()
    {
        Assert.Equal("black", Game1.LaunchOptions.EffectiveSkyTier("black"));
        Assert.Equal("native", Game1.LaunchOptions.EffectiveSkyTier("native"));
        Assert.Equal("hd", Game1.LaunchOptions.EffectiveSkyTier("hd"));
        // case-insensitive input yields the canonical lowercase tier
        Assert.Equal("hd", Game1.LaunchOptions.EffectiveSkyTier("HD"));
        Assert.Equal("black", Game1.LaunchOptions.EffectiveSkyTier("BLACK"));
        Assert.Equal("procedural", Game1.LaunchOptions.EffectiveSkyTier("Procedural"));   // SK1
    }

    /// <summary>SK3F — the computed sky for new players, and once for a settings file older than TM2, where "black" was only the
    /// old default. Any later choice stays, and so do the other skies in an old file.</summary>
    [Theory]
    [InlineData(null, "procedural")]
    [InlineData("{}", "procedural")]
    [InlineData("{\"Sky\": \"black\", \"HdPbr\": false}", "procedural")]
    [InlineData("{\"Sky\": \"native\", \"HdPbr\": false}", "native")]
    [InlineData("{\"Sky\": \"hd\", \"HdPbr\": false}", "hd")]
    [InlineData("{\"Sky\": \"black\", \"HdPbr\": false, \"TextureMemoryMib\": 0}", "black")]
    public void Saved_sky_or_the_computed_one(string? file, string expected)
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sk3f-" + System.Guid.NewGuid().ToString("N") + ".json");
        try
        {
            if (file is not null) System.IO.File.WriteAllText(path, file);
            var settings = Rendering.UpscalingSettings.Load(path);
            Assert.Equal(expected, settings.Sky);
            settings.Sky = "black";   // the player's choice, saved
            settings.Save(path);
            Assert.Equal("black", Rendering.UpscalingSettings.Load(path).Sky);
        }
        finally { System.IO.File.Delete(path); }
    }

    [Fact]
    public void BlackSky_DrawsNoDome()
    {
        // P588 — the whole point of the black tier: no nebula dome (the seams
        // Domingo disliked). Native and HD keep their domes.
        Assert.False(Game1.LaunchOptions.SkyTierDrawsDome("black"));
        Assert.True(Game1.LaunchOptions.SkyTierDrawsDome("native"));
        Assert.True(Game1.LaunchOptions.SkyTierDrawsDome("hd"));
        Assert.False(Game1.LaunchOptions.SkyTierDrawsDome("procedural"));   // SK1
    }
}
