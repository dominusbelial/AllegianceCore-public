using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>PF1 — the pre-lock from the world's messages to the lock the HUD is given, in both clients.</summary>
[Collection("P1125")]
public sealed class PF1PreLockHudTests
{
    private const short Base = 23, Foe = 102, Friend = 100, Probe = 31, OwnProbe = 32;

    /// <summary>The own ship at the origin flies at 50 along -Z; the missile's lock ends at 400 m, it reaches some 900.</summary>
    private static P1125TargetFixture Fixture(bool on, string style = "Classic", float distance = 700)
    {
        var f = new P1125TargetFixture(style: style);
        var missile = default(DataMissileTypeIGC) with { ExpendableTypeId = 9, InitialSpeed = 20, Acceleration = 4, Lifespan = 10, TurnRate = 1, Radius = 1,
            LauncherName = "Test", ModelName = "" };
        var catalog = (ShopCatalog)f.Head.Get("_shopCatalog")!;
        f.Head.Set("_shopCatalog", catalog with
        {
            Parts = [.. catalog.Parts, new(0, 0, "", "", "Test", "", 0, [], [], 1, 0, 300, -1, 1, "", new DataPartTypeIGC.MissileLauncher(9))],
            MissileTypes = new Dictionary<short, DataMissileTypeIGC> { [9] = missile },
            StationTypes = catalog.StationTypes!.ToDictionary(s => s.Key, s => s.Value with { ModelName = "none" }),
        });
        f.Head.Set("_contactShapes", new CollisionShapes(_ => null));
        f.Head.Set("_visuals", VisualOptions.Parse("hud.preLock=" + (on ? "on" : "off"), out var warnings));
        Assert.Empty(warnings);
        f.World.Apply(new Allegiance.Core.Wire.LoadoutChange { SidShip = 10, HullId = 1, Parts = [new(100, 200, 0, 255), new(300, 4, 0, 255)], Passengers = [] });
        foreach (var (id, side) in new (short, short)[] { (Base, 1), (22, 0) })
            f.World.Apply(new ExportStation { Station = new([0, 0, -distance], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 1, side, id, 1, 255, 255, "Base " + id) });
        foreach (var (id, side) in new (short, short)[] { (Probe, 1), (OwnProbe, 0) })
            f.World.Apply(new ExportProbe { Probe = new DataProbeExport(P0: new(0, 0, -distance), Time0: 0, ProbeId: id, ExportF: true, ProbetypeId: 1,
                SideId: side, ClusterId: 1, ShipId: -1, OtTarget: 0, OidTarget: 0, CreateNow: true) });
        f.AddShip(Foe, 1, 1, new(0, 0, -distance), default);
        f.AddShip(Friend, 1, 0, new(0, 0, -distance), default);
        return f;
    }

    private static void Aim(P1125TargetFixture f, IgcObjectType kind, short id, float locked = 0, bool ready = true) =>
        f.World.Apply(MissileLockUpdate.From(10, id, locked, new(0, 0, -700), "Test", kind, ready));

    private static MissileLockFeedback.LockState? Shown(P1125TargetFixture f) =>
        ((LockBracketView?)f.Head.Call("ComputeLockBracket", f.View, f.Projection, f.Eye))?.State;

    [Theory]
    [InlineData("Classic", IgcObjectType.Station, Base)]
    [InlineData("Modern", IgcObjectType.Station, Base)]
    [InlineData("Classic", IgcObjectType.Ship, Foe)]
    [InlineData("Modern", IgcObjectType.Ship, Foe)]
    [InlineData("Classic", IgcObjectType.Probe, Probe)]
    [InlineData("Modern", IgcObjectType.Probe, Probe)]
    public void Shown_for_the_target_in_both_styles_and_only_with_the_option(string style, IgcObjectType kind, short id)
    {
        using var on = Fixture(true, style);
        Aim(on, kind, id);
        Assert.Equal(MissileLockFeedback.LockState.PreLock, Shown(on));
        Assert.Equal(MissileLockFeedback.LockState.PreLock, on.Model().Context.Lock!.Value.State);
        Assert.Equal(1f, on.Model().Context.Lock!.Value.Fraction);   // as large as the full flower
        Assert.Equal(0f, on.World.MissileLock.LockFraction);         // the lock itself is untouched

        using var off = Fixture(false, style);
        Aim(off, kind, id);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(off));
        Assert.Null(off.Head.Get("_preLock"));
    }

    [Fact]
    public void Off_by_default() => Assert.False(new VisualOptions().IsOn(VisualFlags.PreLockKey));

    [Fact]
    public void The_server_s_lock_is_shown_as_before()
    {
        using var f = Fixture(true);
        Aim(f, IgcObjectType.Station, Base, locked: .5f);
        Assert.Equal(MissileLockFeedback.LockState.Partial, Shown(f));
        Aim(f, IgcObjectType.Station, Base, locked: 1f);
        Assert.Equal(MissileLockFeedback.LockState.Full, Shown(f));
    }

    [Fact]
    public void Nothing_without_a_target_a_loaded_missile_or_an_enemy_or_beyond_the_reach()
    {
        using var f = Fixture(true);
        Aim(f, IgcObjectType.Station, -1);
        Assert.Null(Shown(f));
        Aim(f, IgcObjectType.Station, Base, ready: false);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(f));
        Aim(f, IgcObjectType.Station, 22);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(f));
        Aim(f, IgcObjectType.Ship, Friend);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(f));
        Aim(f, IgcObjectType.Probe, OwnProbe);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(f));
        f.World.Apply(new ChangeAlliances { Allies = [0, 0, -1, -1, -1, -1] });
        Aim(f, IgcObjectType.Station, Base);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(f));

        using var far = Fixture(true, distance: 1500);
        Aim(far, IgcObjectType.Station, Base);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(far));
        Aim(far, IgcObjectType.Probe, Probe);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(far));

        using var unarmed = Fixture(true);
        unarmed.World.Apply(new Allegiance.Core.Wire.LoadoutChange { SidShip = 10, HullId = 1, Parts = [new(100, 200, 0, 255)], Passengers = [] });
        Aim(unarmed, IgcObjectType.Station, Base);
        Assert.Equal(MissileLockFeedback.LockState.None, Shown(unarmed));
    }

    [Theory]
    [InlineData(IgcObjectType.Station, Base)]
    [InlineData(IgcObjectType.Ship, Foe)]
    [InlineData(IgcObjectType.Probe, Probe)]
    public void A_picture_allocates_nothing(IgcObjectType kind, short id)
    {
        using var f = Fixture(true);
        Aim(f, kind, id);
        // As in play: the own ship is the one the client flies itself.
        var own = (OwnShipSimulator)f.Head.Get("_ownSim")!;
        own.SetHull(default(ShipDeadReckoner.HullStats) with { Mass = 1, MaxSpeed = 100, Thrust = 10 }, 0);
        own.Seed(default, new(0, 0, -50), Orientation.Identity, [0, 0, 0]);
        f.Head.Set("_ownShipPrediction", true);
        var bracket = f.Head.Bind<Func<Matrix, Matrix, Vector3, LockBracketView?>>("ComputeLockBracket");
        var clock = typeof(Game1).GetField("_nowSeconds", P1124HudInfoFixture.Hidden)!;
        for (int i = 0; i < 1000; i++) { clock.SetValue(f.Game, 10 + i * .1); bracket(f.View, f.Projection, f.Eye); }
        Assert.Equal(MissileLockFeedback.LockState.PreLock, Shown(f));
        // Every picture in this window asks for the flight again: the object forgets when it asked last.
        var pre = (MissilePreLock)f.Head.Get("_preLock")!;
        long bytes;
        using (new NoGcAllocationWindow())
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 300; i++) { pre.Update(0, null); bracket(f.View, f.Projection, f.Eye); }
            bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Assert.Equal(0, bytes);
        Assert.True(pre.Shown);
    }
}
