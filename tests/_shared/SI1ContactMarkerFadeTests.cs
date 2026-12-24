using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.TestInfra;

/// <summary>SI1 — one answer to "can I see it" on the HUD, and the optional marker fade, in both styles. Runs against
/// the desktop and the browser client.</summary>
[Collection("P1125")]
public sealed class SI1ContactMarkerFadeTests
{
    private static readonly Dictionary<short, DataHullTypeIGC> Hulls =
        new() { [1] = default(DataHullTypeIGC) with { HullId = 1, Length = 20, ScannerRange = 1000, Signature = 1 } };

    [Fact]
    public void Fade_starts_visible_and_is_over_after_three_tenths()
    {
        Assert.Equal(0.25f, ContactMarkerFade.At(0), 4);
        Assert.Equal(0.625f, ContactMarkerFade.At(0.15), 4);
        Assert.Equal(1f, ContactMarkerFade.At(0.3), 4);
        Assert.Equal(1f, ContactMarkerFade.At(500), 4);
        Assert.False(new VisualOptions().IsOn(VisualFlags.ContactMarkerFadeKey));
    }

    [Theory]
    [InlineData("Classic")]
    [InlineData("Modern")]
    public void The_marker_shows_at_once_and_only_the_option_fades_it(string style)
    {
        using var f = new P1125TargetFixture(1920, 1080, "Chase", style);
        f.AddShip(910, 1, 1, new(0, 0, -200), default);
        double now = 500;
        f.World.NowSeconds = () => now;
        f.World.UpdateOwnSight(Hulls, default, new(0, 0, 1));
        Assert.True(f.World.Ships[910].Visible);
        var roster = new P1126RadarFixture(f);
        var visuals = (VisualOptions)f.Head.Get("_visuals")!;

        HudContact Contact(double at)
        {
            now = at; roster.Capture(); roster.Build();
            return roster.Contacts.Single(c => c.Name == "Ship 910");
        }

        var plain = Contact(500);
        Assert.Equal(1f, plain.Fade);
        visuals.SetToggle(VisualFlags.ContactMarkerFadeKey, true);
        Assert.Equal(plain with { Fade = 0.25f }, Contact(500));     // nothing but the fade differs
        Assert.Equal(0.625f, Contact(500.15).Fade, 3);
        Assert.Equal(1f, Contact(500.4).Fade);
        // A ship the pilot picked is never held back.
        f.Select("Ship", 910, "Ship 910");
        Assert.Equal(1f, Contact(500).Fade);
    }

    [Theory]
    [InlineData("Classic")]
    [InlineData("Modern")]
    public void An_enemy_nobody_sees_has_no_marker(string style)
    {
        using var f = new P1125TargetFixture(1920, 1080, "Chase", style);
        f.AddShip(910, 1, 1, new(0, 0, -5000), default);
        f.World.Apply(new Allegiance.Core.Wire.ShipStatusMessage { ShipId = 910, HullId = 1, SectorId = 1, StationId = -1,
            ParentId = -1, Unknown = true, State = Allegiance.Core.Wire.ShipStatusMessage.StateFlying });
        f.World.UpdateOwnSight(Hulls, default, new(0, 0, 1));
        var roster = new P1126RadarFixture(f);
        roster.Build();
        Assert.DoesNotContain(roster.Contacts, c => c.Name == "Ship 910");
    }
}
