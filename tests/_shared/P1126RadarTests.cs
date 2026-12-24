using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection("P1125")]
public sealed class P1126RadarTests
{
    [Fact]
    public void All_mode_contains_every_kind_relations_overlays_and_selected_rock()
    {
        using var f=new P1125TargetFixture(); P1126RadarFixture.Seed(f);
        f.Head.Set("_radarMode",RadarMode.All);
        var roster=new P1126RadarFixture(f); roster.Build();
        foreach(var kind in Enum.GetValues<HudContactKind>()) Assert.Contains(roster.Contacts,c=>c.Kind==kind);
        Assert.Contains(roster.Contacts,c=>c.IsSelf);
        Assert.Contains(roster.Contacts,c=>c.IsEnemy && c.NearestEnemy);
        Assert.Contains(roster.Contacts,c=>c.IsAllied);
        Assert.Contains(roster.Contacts,c=>c.DetectionEye);
        Assert.Contains(roster.Contacts,c=>c.QueuedOrder);
        Assert.Contains(roster.Contacts,c=>c.AcceptedOrder);
        Assert.Contains(roster.Contacts,c=>c.CarriedFlag);
        Assert.Contains(roster.Contacts,c=>c.CarriedArtifact);
        Assert.Contains(roster.Contacts,c=>c.Ripcord && c.RipcordSeconds>0);
        Assert.Contains(roster.Contacts,c=>c.Kind==HudContactKind.Ship && c.Fill>0);
        Assert.Contains(roster.Contacts,c=>c.Kind==HudContactKind.Probe && c.Fill>0);
        Assert.Contains(roster.Contacts,c=>c.Kind==HudContactKind.Mine && c.Fill>0);
        Assert.Contains(roster.Contacts,c=>c.Threat);
        Assert.Contains(roster.Contacts,c=>c.Kind==HudContactKind.Asteroid && c.Fill>0);
        Assert.Contains(roster.Contacts,c=>c.Selected && c.Kind==HudContactKind.Asteroid && c.ScreenRadius>0);
    }
    [Theory]
    [InlineData("All")]
    [InlineData("Default")]
    [InlineData("Target")]
    [InlineData("Minimal")]
    public void Warm_crowded_roster_and_labels_allocate_zero(string mode)
    {
        using var f=new P1125TargetFixture(); P1126RadarFixture.Seed(f,true);
        f.Head.Set("_radarMode",Enum.Parse<RadarMode>(mode));
        var roster=new P1126RadarFixture(f); var labels=new RadarLabelCache();
        void Step() { roster.Build(); for(int i=0;i<roster.Contacts.Count;i++) labels.Resolve(i,roster.Contacts[i],Enum.Parse<RadarMode>(mode),false); }
        // Parse is deliberately outside the measured path.
        var radarMode=Enum.Parse<RadarMode>(mode);
        void WarmStep() { roster.Capture(); roster.Build(); for(int i=0;i<roster.Contacts.Count;i++) labels.Resolve(i,roster.Contacts[i],radarMode,false); }
        Step(); for(int i=0;i<200;i++) WarmStep();
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++) WarmStep();
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0,allocated);
    }
    [Fact]
    public void Snapshot_mutations_change_real_roster_and_remote_render_pose_is_used()
    {
        using var f=new P1125TargetFixture(); P1126RadarFixture.Seed(f);
        f.Head.Set("_radarMode",RadarMode.All);
        var roster=new P1126RadarFixture(f); roster.Build();
        var before=roster.Contacts.Single(c=>c.Name=="Ship 102");
        f.AddShip(102,1,1,new(600,0,-600),default);
        roster.Capture(); roster.Build();
        var after=roster.Contacts.Single(c=>c.Name=="Ship 102");
        Assert.NotEqual(before.Position,after.Position); Assert.NotEqual(before.Range,after.Range);
        f.World.Apply(new ExportWarp { Warp=f.World.Warps[30] with { ClusterId=2 } });
        roster.Capture(); roster.Build();
        Assert.DoesNotContain(roster.Contacts,c=>c.Name=="Warp 30");
    }
    [Fact]
    public void Colour_safe_side_mapping_retains_native_hue_ties_without_warm_allocations()
    {
        var blue=new Microsoft.Xna.Framework.Color(0,120,255);
        Assert.Equal(new Microsoft.Xna.Framework.Color(86,180,233),HudPalette.Side(blue));
        Assert.Equal(new Microsoft.Xna.Framework.Color(230,159,0),HudPalette.Side(Microsoft.Xna.Framework.Color.Red));
        for(int i=0;i<100;i++) _=HudPalette.Side(blue);
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++) _=HudPalette.Side(blue);
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0,allocated);
    }
    [Fact]
    public void Saved_auto_density_uses_live_roster_while_manual_profile_values_are_respected()
    {
        using var f=new P1125TargetFixture();
        var settings=(HudSettings)f.Head.Get("_hudSettings")!;
        f.Head.Set("_hudAutoLevel",new HudAutoLevel());
        settings.Level=HudLevel.Auto;
        var expected=new HudAutoLevel();
        int ships=f.World.Ships.Count(p=>p.Key!=10 && !p.Value.IsNotVisible && !p.Value.Unknown && p.Value.ParentId<0 && p.Value.SectorId==1);
        expected.Advance(10,ships); f.Head.Call("UpdateHudAutoLevel",10d);
        Assert.Equal(expected.Level,settings.EffectiveLevel);
        settings.Level=HudLevel.Combat;f.Head.Call("UpdateHudAutoLevel",12d);
        Assert.Equal(HudLevel.Combat,settings.ActiveLevel);
        settings.RadarDeclutter=true;settings.RadarLabelMax=3;settings.ColorBlindSafe=true;
        Assert.Equal(3,settings.RadarLabelPlan(1).MaxExtraLabels);
    }
    [Fact]
    public void Shared_cycle_key_is_edge_triggered_and_suppressed_while_composing()
    {
        using var f=new P1125TargetFixture(); var map=KeyBindingStore.Instance.Map;
        var saved=map.BindingOf("CycleRadar");
        try {
            map.SetBinding("CycleRadar",new(Keys.F24,0),force:true);
            f.Head.Set("_radarMode",RadarMode.All);
            void Key(bool composing, bool down) => f.Head.Call("HandleRadarKey",down?new KeyboardState(Keys.F24):default,composing);
            Key(false,true); Assert.Equal(RadarMode.Default,f.Head.Get("_radarMode"));
            Key(false,true); Assert.Equal(RadarMode.Default,f.Head.Get("_radarMode"));
            Key(false,false); Key(true,true); Key(false,true); Assert.Equal(RadarMode.Default,f.Head.Get("_radarMode"));
            Key(false,false); Key(false,true); Assert.Equal(RadarMode.Target,f.Head.Get("_radarMode"));
            Key(false,false); Key(false,true); Assert.Equal(RadarMode.Minimal,f.Head.Get("_radarMode"));
            Key(false,false); Key(false,true); Assert.Equal(RadarMode.All,f.Head.Get("_radarMode"));
        } finally { map.SetBinding("CycleRadar",saved,force:true); }
    }
}
