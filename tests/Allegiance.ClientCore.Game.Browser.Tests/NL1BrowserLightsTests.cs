using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Browser.Tests;

/// <summary>NL1 — the browser client uses the same rules as the desktop: a hull with its native model gets no invented
/// lights, a stand-in does, and a damaged probe smokes until it is repaired.</summary>
public sealed class NL1BrowserLightsTests
{
    private static readonly DataHullTypeIGC Hull = default(DataHullTypeIGC) with
    { HullId = 1, Length = 24, Mass = 1, MaxTurnRates = [1, 1, 1], TurnTorques = [1, 1, 1], Hardpoints = [], PmEquipment = new short[8] };

    [Fact]
    public void Only_a_stand_in_gets_the_invented_lights_and_they_fade_with_its_cloak()
    {
        var world = new ClientWorld();
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromModel(1, new Ship(1, Hull, SimVec.Zero, SimVec.Zero, Orientation.Identity), 100) });
        world.Apply(new ExportShip { ShipId = 1, HullId = 1, SideId = 0, CharacterName = "Pilot" });
        var own = world.Ships[1];

        float Strongest(bool standIn, float opacity)
        {
            var effects = new BrowserSceneEffects();
            effects.BeginFrame(world, own, 1 / 60f, .1);
            effects.GatherShip(world, own, SimVec.Zero, SimVec.Zero, Orientation.Identity, Hull, 1 / 60f, 0, null, standIn, opacity);
            if (!standIn) Assert.Empty(effects.Strobes);
            return effects.Strobes.Select(s => s.Alpha).DefaultIfEmpty(0).Max();
        }

        float full = Strongest(true, 1f), cloaked = Strongest(true, .25f);
        Assert.True(full > 0);
        Assert.InRange(cloaked, full * .2f, full * .3f);
        Assert.Equal(0, Strongest(false, 1f));
    }

    [Theory]
    [InlineData(1f, true, false)] [InlineData(.95f, true, false)] [InlineData(.5f, true, true)] [InlineData(.5f, false, false)]
    public void A_probe_smokes_by_its_hull_and_not_under_reduced_load(float hull, bool fullLoad, bool smokes)
    {
        var world = new ClientWorld();
        world.Apply(new EnterGame());
        world.Apply(new ExportProbe
        {
            Probe = new DataProbeExport(P0: new SimVec(1, 0, 0), Time0: 0u, ProbeId: 7, ExportF: true, ProbetypeId: 901,
                SideId: 0, ClusterId: 1, ShipId: 5, OtTarget: -1, OidTarget: -1, CreateNow: true),
        });
        var probe = world.Probes[7];
        typeof(ProbeEntity).GetProperty(nameof(ProbeEntity.Fraction))!.SetValue(probe, hull);
        var effects = new BrowserCombatEffects();
        effects.BeginFrame(world, 1, .1f);
        effects.GatherProbeDamage(probe, 10, .1f, fullLoad);
        effects.FinishFrame(.1f, fullLoad);
        Assert.Equal(smokes, effects.DebrisViews.Count > 0);
    }
}
