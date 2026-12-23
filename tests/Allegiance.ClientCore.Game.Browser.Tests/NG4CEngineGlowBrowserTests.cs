using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Browser.Tests;

/// <summary>NG4C — the engine glow options through the browser's gather step and the real ship records, for
/// the ship's owner and for another player.</summary>
public sealed class NG4CEngineGlowBrowserTests
{
    private static readonly DataHullTypeIGC Hull = default(DataHullTypeIGC) with
    {
        HullId = 514, ModelName = "fig30", Length = 16.44f, Mass = 1,
        MaxTurnRates = [1, 1, 1], TurnTorques = [1, 1, 1], Hardpoints = [], PmEquipment = new short[8],
    };
    private static readonly MdlFrame[] Frames =
        [.. new[] { 1.8f, -1.8f }.Select(x => new MdlFrame { Name = "thrust", Position = [x, 0f, -3.2f], Forward = [0f, 0f, 1f], Up = [0f, 1f, 0f] })];
    private static readonly EngineNozzle[] Nozzles = [new(new SimVec(1.8f, 0, -3.2f), .4f, 3.6f), new(new SimVec(-1.8f, 0, -3.2f), .4f, 3.6f)];
    private const int W = ShipControlState.ForwardButton, S = ShipControlState.BackwardButton, Boost = ShipControlState.AfterburnerButton;

    private static Ship Flying(short id, int buttons, float throttle)
        => new(id, Hull, SimVec.Zero, SimVec.Zero, Orientation.Identity) { Controls = new ControlData(0, 0, 0, throttle), StateM = buttons };

    /// <summary>Ship 2 as seen by its owner, or by ship 1 through the sector broadcast.</summary>
    private sealed class Viewer
    {
        public readonly BrowserSceneEffects Effects = new();
        private readonly ClientWorld _world = new();
        private readonly bool _owner;
        private double _now;
        private uint _time = 100;

        public Viewer(bool owner, bool fromThrust, bool fade, bool calm)
        {
            _owner = owner;
            short me = (short)(owner ? 2 : 1);
            _world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromModel(me, Flying(me, 0, 1f), _time) });
            foreach (short id in new short[] { 1, 2 })
                _world.Apply(new ExportShip { ShipId = id, HullId = Hull.HullId, SideId = 0, CharacterName = "Pilot" });
            Effects.Visuals.SetToggle(VisualFlags.EngineGlowFromThrustKey, fromThrust);
            Effects.Visuals.SetToggle(VisualFlags.EngineGlowFadeKey, fade);
            Effects.Visuals.SetToggle(VisualFlags.EngineNozzleGlowKey, calm);
        }

        public void Receive(int buttons, float throttle)
        {
            _time += 50;
            var ship = Flying(2, buttons, throttle);
            if (_owner) _world.Apply(new SingleShipUpdate { OidTarget = 2, Ship = ServerShipUpdate.FromModel(2, ship, _time) });
            else _world.Apply(HeavyShipsUpdate.Decode(HeavyShipsUpdate.FromShips(_time, SimVec.Zero, [ship]).Encode()));
        }

        public (List<EngineGlowView> Glows, List<EngineHaloView> Halos, List<EngineDiscView> Discs) Frame()
        {
            _now += 1 / 60.0;
            Effects.BeginFrame(_world, _world.Ships[(short)(_owner ? 2 : 1)], 1 / 60f, _now);
            Effects.GatherEngines(_world, _world.Ships[2], SimVec.Zero, SimVec.Zero, Orientation.Identity, Hull, 1 / 60f, Frames, 2f, nozzles: Nozzles);
            return ([.. Effects.Glows], [.. Effects.GlowHalos], [.. Effects.GlowDiscs]);
        }
    }

    public static TheoryData<bool, bool, bool> Combinations()
    {
        var data = new TheoryData<bool, bool, bool>();
        for (int i = 0; i < 8; i++) data.Add((i & 1) != 0, (i & 2) != 0, (i & 4) != 0);
        return data;
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void Owner_and_viewer_see_the_same_glow_through_every_change(bool fromThrust, bool fade, bool calm)
    {
        var owner = new Viewer(true, fromThrust, fade, calm);
        var viewer = new Viewer(false, fromThrust, fade, calm);
        foreach (var (buttons, throttle) in new[] { (0, 1f), (W, 1f), (S, 1f), (W | S, 1f), (W | Boost, 1f), (0, -1f) })
        {
            owner.Receive(buttons, throttle); viewer.Receive(buttons, throttle);
            for (int i = 0; i < 12; i++)
            {
                var a = owner.Frame(); var b = viewer.Frame();
                Assert.Equal(a.Glows, b.Glows); Assert.Equal(a.Halos, b.Halos); Assert.Equal(a.Discs, b.Discs);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void Booster_draws_exactly_what_it_draws_with_all_options_off(bool fromThrust, bool fade, bool calm)
    {
        var plain = new Viewer(true, false, false, false);
        var tested = new Viewer(true, fromThrust, fade, calm);
        foreach (var view in new[] { plain, tested }) { view.Receive(0, 0f); view.Frame(); view.Receive(S | Boost, 0f); }
        for (int i = 0; i < 3; i++)
        {
            var expected = plain.Frame(); var actual = tested.Frame();
            Assert.Equal(2, expected.Glows.Count);
            Assert.Equal(expected.Glows, actual.Glows); Assert.Equal(expected.Halos, actual.Halos);
            Assert.Empty(actual.Discs);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Holding_backward_dims_out_every_engine_light(bool calm)
    {
        var view = new Viewer(true, true, false, calm);
        view.Receive(0, 1f);
        var lit = view.Frame();
        Assert.Equal(calm ? 2 : 0, lit.Discs.Count);
        Assert.Equal(calm ? 0 : 2, lit.Glows.Count);
        view.Receive(S, 1f);
        for (int i = 0; i < 25; i++)                     // still drawn on the way down
        {
            var fading = view.Frame();
            Assert.Equal(2, calm ? fading.Discs.Count : fading.Glows.Count);
            Assert.True(fading.Halos[0].Opacity < lit.Halos[0].Opacity);
        }
        for (int i = 0; i < 6; i++) view.Frame();
        var dark = view.Frame();
        Assert.Empty(dark.Glows); Assert.Empty(dark.Halos); Assert.Empty(dark.Discs);
        view.Receive(0, 1f);
        for (int i = 0; i < 31; i++) view.Frame();
        Assert.Equal(lit.Halos[0].Opacity, view.Frame().Halos[0].Opacity, 4);
    }

    [Fact]
    public void Leaving_the_cockpit_starts_at_the_target()
    {
        var world = new ClientWorld();
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromModel(1, Flying(1, 0, 1f), 100) });
        world.Apply(new ExportShip { ShipId = 1, HullId = Hull.HullId, SideId = 0, CharacterName = "Pilot" });
        var effects = new BrowserSceneEffects();
        effects.Visuals.SetToggle(VisualFlags.EngineGlowFadeKey, true);
        effects.Visuals.SetToggle(VisualFlags.EngineFactionTintKey, false);
        void Frame(double now, bool drawGlow)
        {
            effects.BeginFrame(world, world.Ships[1], 1 / 60f, now);
            effects.GatherEngines(world, world.Ships[1], SimVec.Zero, SimVec.Zero, Orientation.Identity, Hull, 1 / 60f, Frames, 2f, drawGlow);
        }
        Frame(.1, true);
        float full = effects.Glows[0].HalfExtent;
        world.Apply(new SingleShipUpdate { OidTarget = 1, Ship = ServerShipUpdate.FromModel(1, Flying(1, 0, 0f), 200) });
        Frame(.12, false);
        Assert.Empty(effects.Glows);
        Frame(.14, true);
        Assert.Equal(NativeScene.GlowView(SimVec.Zero, NativeScene.NozzleGlow(true, 0, world.Ships[1].Latest!.Controls.Throttle), 2f).HalfExtent,
            effects.Glows[0].HalfExtent, 4);
        Assert.True(effects.Glows[0].HalfExtent < full);
    }
}
