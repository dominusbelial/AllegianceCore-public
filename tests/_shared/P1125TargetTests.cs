using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

[CollectionDefinition("P1125", DisableParallelization = true)]
public sealed class P1125Collection;

[Collection("P1125")]
public sealed class P1125TargetTests
{
    [Theory]
    [InlineData("TargetEnemyFighter", 102)]
    [InlineData("TargetEnemyBomber", 112)]
    [InlineData("TargetEnemyMiner", 122)]
    [InlineData("TargetEnemyConstructor", 132)]
    [InlineData("TargetFriendlyFighter", 100)]
    [InlineData("TargetFriendlyBomber", 110)]
    [InlineData("TargetFriendlyMiner", 120)]
    [InlineData("TargetFriendlyConstructor", 130)]
    [InlineData("TargetFriendlyLifepod", 140)]
    public void Class_keys_select_nearest_then_cycle_and_previous(string family, short first)
    {
        using var f = new P1125TargetFixture();
        f.Key(family + "Nearest"); Assert.Equal(first, ((Game1.AutopilotTarget)f.Head.Get("_autoTarget")!).Id);
        f.Key(family); Assert.Equal(first + 1, ((Game1.AutopilotTarget)f.Head.Get("_autoTarget")!).Id);
        f.Key(family + "Prev"); Assert.Equal(first, ((Game1.AutopilotTarget)f.Head.Get("_autoTarget")!).Id);
        Assert.Equal(first, f.World.MyCurrentCommand?.TargetId);
    }

    [Theory]
    [InlineData("TargetWarp", 30, 31)]
    [InlineData("TargetFlag", 40, 41)]
    [InlineData("TargetArtifact", 42, 43)]
    [InlineData("TargetFriendlyBase", 20, 22)]
    [InlineData("TargetEnemyBase", 21, 23)]
    [InlineData("TargetAlliedBase", 26, 27)]
    public void Non_ship_triads_select_real_candidates_and_cycle(string family, short nearest, short next)
    {
        using var f = new P1125TargetFixture(); f.SeedCommandTargets();
        f.Key(family + "Nearest"); Assert.Equal(nearest, ((Game1.AutopilotTarget)f.Head.Get("_autoTarget")!).Id);
        f.Key(family); Assert.Equal(next, ((Game1.AutopilotTarget)f.Head.Get("_autoTarget")!).Id);
        f.Key(family + "Prev"); Assert.Equal(nearest, ((Game1.AutopilotTarget)f.Head.Get("_autoTarget")!).Id);
        Assert.Equal(nearest, f.World.MyCurrentCommand?.TargetId);
    }

    [Fact]
    public void Hostile_damage_and_killed_target_use_the_live_world_queues()
    {
        using var f = new P1125TargetFixture();
        f.World.Apply(new VictimDamaged { AttackerId = 102, Damage = 10 });
        f.World.Apply(new VictimDamaged { AttackerId = 103, Damage = 20 });
        f.Head.Call("UpdateHostileTracking"); Assert.Empty(f.World.VictimDamages);
        f.Key("TargetHostile"); Assert.Equal((short)103, f.World.MyCurrentCommand?.TargetId);
        f.Key("TargetHostile"); Assert.Equal((short)102, f.World.MyCurrentCommand?.TargetId);
        f.World.Apply(KillShip.FromVictim(102, IgcObjectType.Ship, 10));
        f.Head.Call("UpdateTargetKilled"); Assert.Empty(f.World.TargetKilledModels);
        Assert.Equal((short)152, f.World.MyCurrentCommand?.TargetId); // native rescue-first fallback
        Assert.NotEqual((short)102, ((Game1.AutopilotTarget)f.Head.Get("_autoTarget")!).Id);
    }

    [Fact]
    public void Center_self_clear_and_no_match_produce_real_selection_feedback()
    {
        using var f = new P1125TargetFixture();
        f.Key("TargetCenter"); Assert.NotNull(f.Head.Get("_autoTarget"));
        f.Key("TargetNothing"); Assert.Null(f.Head.Get("_autoTarget")); Assert.Null(f.World.MyCurrentCommand);
        f.Key("TargetSelf"); Assert.Equal((short)10, f.World.MyCurrentCommand?.TargetId);
        Assert.Equal(OrderChange.CidNone, f.World.MyCurrentCommand?.CommandId);
        f.Key("TargetFlagNearest"); Assert.Null(f.Head.Get("_autoTarget"));
        Assert.Equal("TargetFlag", f.Head.Get("_targetNoMatchNoun"));
        Assert.Equal(12.5, f.Head.Get("_targetNoMatchUntil"));
    }

    [Theory]
    [InlineData("ship", true, false)]
    [InlineData("offscreen", false, false)]
    [InlineData("lock", true, true)]
    [InlineData("station", true, false)]
    public void Hud_values_are_present_and_projected_for_the_requested_situation(string scenario, bool bracket, bool locked)
    {
        using var json = JsonDocument.Parse(P1125TargetFixture.ExportHud(scenario, 1920, 1080, "Chase", "Modern"));
        var root = json.RootElement;
        Assert.Equal(bracket, root.GetProperty("Target").ValueKind != JsonValueKind.Null);
        Assert.Equal(locked, root.GetProperty("Lock").ValueKind != JsonValueKind.Null);
        Assert.True(root.GetProperty("TargetPane").GetProperty("Present").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("TargetBearing").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("VelocityMarker").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("FlightReference").ValueKind);
        if (scenario == "lock") Assert.NotEqual(JsonValueKind.Null, root.GetProperty("Lead").ValueKind);
    }

    [Fact]
    public void Cached_target_text_and_attitudes_invalidate_when_real_world_values_change()
    {
        using var f = new P1125TargetFixture(); f.Select("Ship", 102, "Ship 102");
        var initial = f.Model().Context;
        f.AddShip(102, 1, 1, new(200,0,-400), new(0,0,30));
        var changed = f.Model().Context;
        Assert.NotEqual(initial.TargetPane!.Value.Distance, changed.TargetPane!.Value.Distance);
        Assert.NotEqual(initial.Target!.Value.Center, changed.Target!.Value.Center);
        var sample = f.World.Ships[102].Latest!;
        Assert.Equal(sample.Orientation.GetForward(), HudWireValues.ReadAttitude(sample).GetForward());
        Assert.Equal("A B", HudStringCache.TargetNativeSafe("A\u263aB"));
        Assert.Same(HudStringCache.TargetNativeSafe("A\u263aB"), HudStringCache.TargetNativeSafe("A\u263aB"));
    }

    [Fact]
    public void Classic_and_Modern_draw_adapters_apply_live_selection_options_after_style_changes()
    {
        using var f = new P1125TargetFixture();
        var settings = (HudSettings)f.Head.Get("_hudSettings")!;
        foreach (string style in new[] { "Modern", "Classic", "Modern", "Classic" })
        {
            settings.Style = Enum.Parse<HudStyle>(style);
            var renderer = (HudRenderer)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
                style == "Modern" ? typeof(ModernHudRenderer) : typeof(HudRenderer));
            foreach (bool? choice in new bool?[] { null, true, false })
            {
                settings.SelectionBracket = choice;
                var model = f.Model();
                Allegiance.ClientCore.MonoGame.Rendering.Skins.HudSkinRenderer.ApplyTargetPresentation(renderer, null, model.Context.SelectionBracket);
                Assert.Equal(choice ?? style == "Modern", renderer.SelectionBracket);
                Assert.Null(renderer.TargetModelPreview);
            }
        }
    }

    [Fact]
    public void Native_selected_static_contact_uses_real_sector_and_projected_radius()
    {
        using var f = new P1125TargetFixture(); f.SeedCommandTargets();
        foreach (var (kind, id, expected) in new (string, short, bool)[] {
            ("Station",20,true), ("Warp",30,true), ("Treasure",40,true), ("Probe",300,false), ("Warp",32,false), ("Ship",102,false) })
        {
            f.Select(kind,id,"selected");
            var contact = (HudContact?)f.Head.Call("ComputeSelectedNonShipContact",f.View,f.Projection,f.Eye);
            Assert.Equal(expected,contact.HasValue);
            if (contact is { } c) { Assert.True(c.Selected); Assert.True(c.ScreenRadius > 0); Assert.True(c.DistanceToEdge >= 0); }
        }
        f.Select("Station",20,"Home");
        var station = (HudContact)f.Head.Call("ComputeSelectedNonShipContact",f.View,f.Projection,f.Eye)!;
        Assert.Equal(100,station.Range); Assert.True(station.IsSameSide); Assert.False(station.IsEnemy);
    }

    [Fact]
    public void Warm_native_selected_static_contact_allocates_zero_bytes()
    {
        using var f = new P1125TargetFixture(); f.SeedCommandTargets();
        var build = f.Head.Bind<Func<Matrix,Matrix,Vector3,HudContact?>>("ComputeSelectedNonShipContact");
        foreach (var (kind,id) in new (string,short)[] { ("Station",20), ("Warp",30), ("Treasure",40) })
        {
            f.Select(kind,id,"selected");
            for(int i=0;i<1000;i++) _=build(f.View,f.Projection,f.Eye);
            long start=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++) _=build(f.View,f.Projection,f.Eye);
            Assert.Equal(0,GC.GetAllocatedBytesForCurrentThread()-start);
        }
    }

    private delegate void Lead(Matrix view, Matrix projection, Vector3 eye, out LeadIndicatorView? lead, out Vector2? aim);
    [Fact]
    public void Warm_target_builders_and_empty_event_drains_allocate_zero_bytes()
    {
        using var f = new P1125TargetFixture(); f.Select("Ship", 102, "Ship 102");
        f.Head.Call("SendCurrentCommandToServer", f.Head.Get("_autoTarget"));
        var pane = f.Head.Bind<Func<HudTargetPane?>>("ComputeTargetPane");
        var selection = f.Head.Bind<Func<Matrix, Matrix, Vector3, TargetSelectionView?>>("ComputeTargetSelectionBracket");
        var bracket = f.Head.Bind<Func<Matrix, Matrix, Vector3, LockBracketView?>>("ComputeLockBracket");
        var bearing = f.Head.Bind<Func<Matrix, Matrix, Vector3, Vector2?>>("ComputeTargetBearing");
        var velocity = f.Head.Bind<Func<Matrix, Matrix, Vector2?>>("ComputeVelocityMarker");
        var reference = f.Head.Bind<Func<HudFlightReference?>>("ComputeFlightReference");
        var lead = f.Head.Bind<Lead>("ComputeLeadIndicators");
        var hostile = f.Head.Bind<Action>("UpdateHostileTracking"); var killed = f.Head.Bind<Action>("UpdateTargetKilled");
        void Step() { _ = pane(); _ = selection(f.View, f.Projection, f.Eye); _ = bracket(f.View, f.Projection, f.Eye);
            _ = bearing(f.View, f.Projection, f.Eye); _ = velocity(f.View, f.Projection); _ = reference();
            lead(f.View, f.Projection, f.Eye, out _, out _); hostile(); killed(); }
        for (int i = 0; i < 1000; i++) Step();
        Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
        long bytes;
        try { long start = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 1000; i++) Step(); bytes = GC.GetAllocatedBytesForCurrentThread() - start; }
        finally { GC.EndNoGCRegion(); }
        Assert.Equal(0, bytes);
    }
}
