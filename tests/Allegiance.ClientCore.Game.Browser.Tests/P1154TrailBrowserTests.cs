using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Browser.Tests;

/// <summary>
/// P1154 — the browser build draws the motion trail from the model's authored frames too, and
/// honours <c>trail.perEngine</c>. The browser gather feeds the SAME MonoGame-free pool
/// (<see cref="ShipMotionTrailRibbons"/>) the desktop uses, so this proves the browser path
/// carries the native anchor (model frame <c>"trail"</c>, thinggeo.cpp:921-954) and one ribbon
/// per distinct <c>"thrust"</c> frame with the capped half-width, not a duplicated rule.
/// </summary>
public sealed class P1154TrailBrowserTests
{
    private static readonly DataHullTypeIGC Hull = default(DataHullTypeIGC) with
    {
        HullId = 595, ModelName = "utl202", Length = 12.33f, Mass = 1,
        MaxTurnRates = [1, 1, 1], TurnTorques = [1, 1, 1], Hardpoints = [], PmEquipment = new short[8],
    };

    // utl202.mdl: the authored trail point and the three distinct "thrust" frames.
    private static MdlFrame Frame(string name, float x, float y, float z) => new()
    {
        Name = name,
        Position = [x, y, z],
        Forward = [0f, 0f, 1f],
        Up = [0f, 1f, 0f],
    };
    private static readonly MdlFrame[] Utl202 =
    [
        Frame("trail", -1.650f, 1.011f, -7.913f),
        Frame("tthrust", -1.651f, 1.001f, -7.915f),
        Frame("lthrust", -0.965f, -0.726f, -3.036f),
        Frame("rthrust", -2.293f, -0.726f, -3.036f),
    ];

    private static Orientation Level()
    {
        var orientation = new Orientation();
        orientation.Set(new SimVec(0f, 0f, -1f));
        return orientation;
    }

    /// <summary>Assert a computed anchor equals the expected position to 3 decimals — a JIT
    /// FMA choice can shift a transformed hardpoint by one float ulp.</summary>
    private static void AssertNear(SimVec expected, SimVec actual)
    {
        Assert.Equal(expected.X, actual.X, 3);
        Assert.Equal(expected.Y, actual.Y, 3);
        Assert.Equal(expected.Z, actual.Z, 3);
    }

    private static ClientWorld World(out ShipEntity own)
    {
        var world = new ClientWorld();
        var ship = new Ship(1, Hull, new SimVec(100f, 0f, 0f), new SimVec(0f, 0f, -100f), Level())
        { StateM = 0, Controls = new ControlData(0, 0, 0, 0.25f) };
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromModel(1, ship, 100) });
        world.Apply(new ExportShip { ShipId = 1, HullId = Hull.HullId, SideId = 0, CharacterName = "Pilot" });
        world.Apply(new SideRoster { Sides = [new SideRoster.SideRecord(0, 1, 1, "Alpha", .2f, .4f, .6f)] });
        own = world.Ships[1];
        return world;
    }

    [Fact]
    public void Browser_flag_on_gathers_one_ribbon_per_thrust_frame()
    {
        var world = World(out var own);
        var effects = new BrowserSceneEffects();
        effects.Visuals.SetToggle(VisualFlags.TrailPerEngineKey, true);
        var orientation = Level();
        const float scale = 0.75f;
        var position = new SimVec(100f, 0f, 0f);

        effects.BeginFrame(world, own, 1 / 60f, .1);
        effects.GatherEngines(world, own, position, SimVec.Zero, orientation, Hull, 1 / 60f,
            aftWorldOffset: null, trailFrames: Utl202, nativeScale: scale);
        effects.BeginFrame(world, own, 0.6f, .7);            // crosses the native 0.5 s cadence
        position += new SimVec(0f, 0f, -6f);
        effects.GatherEngines(world, own, position, SimVec.Zero, orientation, Hull, 0.6f,
            aftWorldOffset: null, trailFrames: Utl202, nativeScale: scale);

        var strips = effects.Motion.Enumerate().ToList();
        Assert.Equal(3, strips.Count);                      // one per distinct thrust frame
        Assert.All(strips, s => Assert.Equal(1, s.ShipId));
        Assert.All(strips, s => Assert.Equal(1, s.Sections));
        AssertNear(position + NativeFrameAnchors.WorldOffset(new SimVec(-1.651f, 1.001f, -7.915f), scale, orientation), strips[0].Centres[0]);
        AssertNear(position + NativeFrameAnchors.WorldOffset(new SimVec(-0.965f, -0.726f, -3.036f), scale, orientation), strips[1].Centres[0]);
        AssertNear(position + NativeFrameAnchors.WorldOffset(new SimVec(-2.293f, -0.726f, -3.036f), scale, orientation), strips[2].Centres[0]);
        Assert.All(strips, s => Assert.Equal(strips[0].Rights[0], s.Rights[0]));
        Assert.All(strips, s => Assert.Equal((.2f, .4f, .6f), (s.R, s.G, s.B)));
        // Half-width = min(0.25·R/n, 0.45·d_min) ≤ the native single ribbon's width / n.
        float radius = Hull.Length * .5f;
        Assert.True(strips[0].Rights[0].Length() <= radius * NativeScene.TrailWidthFraction / 3f + 1e-4f);
    }

    [Fact]
    public void Browser_flag_off_gathers_the_single_native_ribbon_at_the_trail_frame()
    {
        var world = World(out var own);
        var effects = new BrowserSceneEffects();
        Assert.False(effects.Visuals.IsOn(VisualFlags.TrailPerEngineKey));   // default OFF
        var orientation = Level();
        const float scale = 0.75f;
        var position = new SimVec(100f, 0f, 0f);

        effects.BeginFrame(world, own, 1 / 60f, .1);
        effects.GatherEngines(world, own, position, SimVec.Zero, orientation, Hull, 1 / 60f,
            aftWorldOffset: null, trailFrames: Utl202, nativeScale: scale);
        effects.BeginFrame(world, own, 0.6f, .7);
        position += new SimVec(0f, 0f, -6f);
        effects.GatherEngines(world, own, position, SimVec.Zero, orientation, Hull, 0.6f,
            aftWorldOffset: null, trailFrames: Utl202, nativeScale: scale);

        var strip = Assert.Single(effects.Motion.Enumerate());
        AssertNear(position + NativeFrameAnchors.WorldOffset(new SimVec(-1.650f, 1.011f, -7.913f), scale, orientation),
            strip.Centres[0]);
        Assert.Equal(orientation.GetRight() * (Hull.Length * .5f * NativeScene.TrailWidthFraction), strip.Rights[0]);
    }

    [Fact]
    public void Browser_engine_ribbons_survive_the_reduced_effect_load()
    {
        var world = World(out var own);
        var effects = new BrowserSceneEffects();
        effects.Visuals.SetToggle(VisualFlags.TrailPerEngineKey, true);
        var orientation = Level();
        void Frame(double now)
        {
            effects.BeginFrame(world, own, 1 / 60f, now);
            effects.GatherEngines(world, own, SimVec.Zero, SimVec.Zero, orientation, Hull, 1 / 60f,
                aftWorldOffset: null, trailFrames: Utl202, nativeScale: 1f);
        }
        for (int i = 0; i < 4; i++) Frame(.1 + i / 60d);
        Assert.Equal(3, effects.Motion.StripCount);

        // Reduced load turns exhaust off first; glow and the per-engine ribbons stay (P1069).
        effects.FullEffectLoad = false;
        Frame(.3);
        Assert.Equal(3, effects.Motion.StripCount);
        Assert.Empty(effects.EngineTrailShips);
    }
}
