using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Browser.Tests;

/// <summary>NG4 — the browser gathers the same engine glows as the desktop.</summary>
public sealed class NG4EngineGlowBrowserTests
{
    private static readonly DataHullTypeIGC Hull = default(DataHullTypeIGC) with
    {
        HullId = 514, ModelName = "fig30", Length = 16.44f, Mass = 1,
        MaxTurnRates = [1, 1, 1], TurnTorques = [1, 1, 1], Hardpoints = [], PmEquipment = new short[8],
    };
    private static MdlFrame Frame(string name, float x, float y, float z) => new()
    { Name = name, Position = [x, y, z], Forward = [0f, 0f, 1f], Up = [0f, 1f, 0f] };
    private static readonly MdlFrame[] Twin = [Frame("lthrust", 1.9f, 0, -3.2f), Frame("lsmoke", 1.9f, 0, -3.2f), Frame("rthrust", -1.7f, 0, -3.2f)];

    private static ClientWorld World(out ShipEntity own)
    {
        var world = new ClientWorld();
        var ship = new Ship(1, Hull, SimVec.Zero, SimVec.Zero, Orientation.Identity) { Controls = new ControlData(0, 0, 0, .2f) };
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromModel(1, ship, 100) });
        world.Apply(new ExportShip { ShipId = 1, HullId = Hull.HullId, SideId = 0, CharacterName = "Pilot" });
        world.Apply(new SideRoster { Sides = [new SideRoster.SideRecord(0, 1, 1, "Alpha", .2f, .4f, .6f)] });
        own = world.Ships[1];
        return world;
    }

    [Fact]
    public void One_glow_per_thrust_frame_none_without_one_and_the_stand_in_fallback()
    {
        var world = World(out var own);
        var effects = new BrowserSceneEffects();
        effects.Visuals.SetToggle(VisualFlags.EngineFactionTintKey, false);
        List<EngineGlowView> Gather(IReadOnlyList<MdlFrame>? frames, bool drawGlow = true)
        {
            effects.BeginFrame(world, own, 1 / 60f, .1);
            effects.GatherEngines(world, own, SimVec.Zero, SimVec.Zero, Orientation.Identity, Hull, 1 / 60f, frames, 2f, drawGlow);
            return [.. effects.Glows];
        }
        var twin = Gather(Twin);
        Assert.Equal(2, twin.Count);
        float value = NativeScene.NozzleGlow(true, 0, own.Latest!.Controls.Throttle);   // the wire rounds the throttle
        var parity = NativeScene.GlowView(SimVec.Zero, value, 2f);
        Assert.All(twin, glow => Assert.Equal((parity.HalfExtent, parity.Rgb), (glow.HalfExtent, glow.Rgb)));
        Assert.True((twin[0].Position - new SimVec(-3.8f, 0, 6.4f)).Length() < 1e-3f);
        Assert.True((twin[1].Position - new SimVec(3.4f, 0, 6.4f)).Length() < 1e-3f);
        Assert.Empty(Gather([Frame("smoke", 0, 0, -3)]));
        float radius = Hull.Length * .5f;
        Assert.Equal(NativeScene.GlowView(new SimVec(0, 0, radius * EngineNozzleGlowRenderer.AftCenterFraction), value,
            radius * EngineNozzleGlowRenderer.StandInScale), Assert.Single(Gather(null)));
        Assert.Empty(Gather(Twin, drawGlow: false));          // the camera is in this ship's cockpit
        Assert.Empty(effects.GlowHalos);
    }

    [Fact]
    public void Faction_tint_uses_the_roster_side_colour_and_clears_with_the_frame()
    {
        var world = World(out var own);
        var effects = new BrowserSceneEffects();
        effects.Visuals.SetToggle(VisualFlags.EngineFactionTintKey, true);
        effects.BeginFrame(world, own, 1 / 60f, .1);
        effects.GatherEngines(world, own, SimVec.Zero, SimVec.Zero, Orientation.Identity, Hull, 1 / 60f, Twin);
        Assert.Equal(2, effects.Glows.Count);
        Assert.Equal(2, effects.GlowHalos.Count);
        Assert.All(effects.GlowHalos, halo => Assert.Equal(EngineFactionGlow.HaloTint(new Vector3(.2f, .4f, .6f)), halo.Rgb));
        effects.BeginFrame(world, own, 1 / 60f, .2);
        Assert.Empty(effects.GlowHalos);
        Assert.Empty(effects.Glows);
    }

    /// <summary>NG4B — <c>visuals.engine.glowFromThrust</c> needs no new data: the buttons are in the state
    /// word of the ship records every viewer already decodes, so owner and viewer draw the same glow.</summary>
    [Theory]
    [InlineData(ShipControlState.ForwardButton, false, 0)]
    [InlineData(ShipControlState.ForwardButton, true, 2)]
    [InlineData(ShipControlState.BackwardButton, true, 0)]
    [InlineData(ShipControlState.LeftButton, true, 0)]
    [InlineData(ShipControlState.AfterburnerButton, false, 2)]
    [InlineData(ShipControlState.AfterburnerButton, true, 2)]
    public void Thrust_key_glow_is_the_same_for_the_owner_and_a_viewer(int buttons, bool option, int glows)
    {
        var flying = new Ship(2, Hull, SimVec.Zero, SimVec.Zero, Orientation.Identity)
        { Controls = new ControlData(0, 0, 0, -1f), StateM = buttons }.WithFuel();

        // Owner: this ship's own record. Viewer: ship 1, who gets it in the sector broadcast.
        var ownerWorld = new ClientWorld();
        ownerWorld.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromModel(2, flying, 100) });
        var viewerWorld = World(out var viewer);
        viewerWorld.Apply(HeavyShipsUpdate.Decode(HeavyShipsUpdate.FromShips(100, SimVec.Zero, [flying]).Encode()));
        foreach (var world in new[] { ownerWorld, viewerWorld })
        {
            world.Apply(new ExportShip { ShipId = 2, HullId = Hull.HullId, SideId = 0, CharacterName = "Flyer" });
            world.Apply(new SideRoster { Sides = [new SideRoster.SideRecord(0, 1, 1, "Alpha", .2f, .4f, .6f)] });
        }

        (List<EngineGlowView>, List<EngineHaloView>) Draw(ClientWorld world, ShipEntity own)
        {
            var effects = new BrowserSceneEffects();
            effects.Visuals.SetToggle(VisualFlags.EngineGlowFromThrustKey, option);
            effects.BeginFrame(world, own, 1 / 60f, .1);
            effects.GatherEngines(world, world.Ships[2], SimVec.Zero, SimVec.Zero, Orientation.Identity, Hull, 1 / 60f, Twin, 2f);
            return ([.. effects.Glows], [.. effects.GlowHalos]);
        }
        var seenByOwner = Draw(ownerWorld, ownerWorld.Ships[2]);
        var seenByViewer = Draw(viewerWorld, viewer);
        Assert.Equal(glows, seenByOwner.Item1.Count);
        Assert.Equal(seenByOwner.Item1, seenByViewer.Item1);
        Assert.Equal(seenByOwner.Item2, seenByViewer.Item2);
    }

    [Fact]
    public void Missile_glow_lights_after_the_ready_time()
    {
        double now = 50;
        var world = World(out var own);
        world.NowSeconds = () => now;
        world.Apply(new FireMissile
        {
            Lock = 1f, MissileTypeId = 34, LauncherId = 1, ClusterId = 1, TargetId = -1,
            Entries = [new MissileLaunchData(new SimVec(0, 0, -50), new SimVec(0, 0, -1), SimVec.Zero, 900)],
        });
        var effects = new BrowserSceneEffects();
        var drawn = new Orientation(); drawn.Set(new SimVec(0, 0, 1));
        int Glows()
        {
            effects.BeginFrame(world, own, 1 / 60f, now);
            effects.GatherMissileGlows(world, world.Missiles[900], drawn, [new SimVec(0, 0, -5.8f)], .25f);
            return effects.Glows.Count;
        }
        Assert.Equal(0, Glows());
        now += .2; Assert.Equal(0, Glows());
        now += .1; Assert.Equal(1, Glows());
        Assert.True((effects.Glows[0].Position - new SimVec(0, 0, -44.2f)).Length() < 1e-3f);
    }
}
