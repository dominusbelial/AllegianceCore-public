using Allegiance.TestInfra;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame.Tests;
[Collection("P1125")]
public sealed class P1129HudFrameTests
{
    [Theory]
    [InlineData("Classic")]
    [InlineData("Modern")]
    public void Pod_uses_real_oxygen_and_zeros_native_ejected_gauges(string style)
    {
        using var f = new P1129HudFrameFixture("pod",style);
        var frame=f.Frame(); var model=f.Model();
        Assert.True(frame.IsAdriftLifepod); Assert.True(model.PodVisible);
        Assert.Equal(Allegiance.ClientCore.MonoGame.Rendering.LifepodHud.OxygenSeconds(frame.FuelFraction, null),frame.OxygenSecondsRemaining);
        Assert.Equal(0,frame.AmmoFraction); Assert.Equal(0,frame.EnergyFraction);
        Assert.Contains("AUTOPILOT TO BASE",model.Context.PodReturnInstruction);
        Assert.True(frame.VectorLockEngaged); Assert.True(frame.Cloaked); Assert.Equal(75,frame.CloakStrengthPercent);
    }
    [Theory]
    [InlineData("dead",false,false)]
    [InlineData("ghost",false,true)]
    [InlineData("docked",true,false)]
    [InlineData("ghost-docked",true,true)]
    public void Death_and_ghost_have_distinct_native_gates(string state,bool docked,bool ghost)
    {
        using var f=new P1129HudFrameFixture(state); var model=f.Model();
        Assert.Equal(docked,model.Context.Docked); Assert.Equal(ghost,model.Context.Ghost);
        Assert.Equal(ghost,model.DeathVisible);
        Assert.Equal(!docked&&!model.Context.Dead,model.FlightVisible);
    }
    [Fact]
    public void Command_camera_suppresses_instruments_and_browser_command_adapter_stays_truthful()
    {
        using var f=new P1129HudFrameFixture();
        Assert.True(f.Model().InstrumentsVisible); Assert.False(f.Model(true).InstrumentsVisible);
        f.Head.Set("_cameraMode",CameraMode.Command);
        var property=typeof(Allegiance.ClientCore.MonoGame.Game1).GetProperty("CommandCameraActive",
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
        // P1131: the browser now has the shared command camera, so both heads report it active.
        Assert.True((bool)property.GetValue(f.Head.Game)!);
    }
    [Theory]
    [InlineData("status",true,false)]
    [InlineData("artifact",false,true)]
    [InlineData("boarded",true,false)]
    public void Named_fields_read_live_control_status_and_source_ship(string scenario,bool flag,bool artifact)
    {
        using var f=new P1129HudFrameFixture(scenario); var frame=f.Frame();
        Assert.True(frame.Detected); Assert.True(frame.AutopilotEngaged); Assert.True(frame.VectorLockEngaged);
        Assert.Equal(flag,frame.CarriedFlag); Assert.Equal(artifact,frame.CarriedArtifact);
        Assert.Equal(.4f,frame.TurnYaw); Assert.Equal(-.2f,frame.TurnPitch);
        Assert.Equal(75,frame.CloakStrengthPercent); Assert.Equal(.3f,frame.Throttle);
        Assert.NotNull(frame.ShipTypeName);
        if(scenario=="boarded") { Assert.Equal(9,frame.Speed);Assert.Contains("turret",frame.ShipTypeName,StringComparison.OrdinalIgnoreCase); }
    }
    [Fact]
    public void Hit_confirmation_filters_source_target_and_sector_and_expires_at_160ms()
    {
        using var f=new P1129HudFrameFixture();
        f.Hit(12,10,1); f.Hit(10,10,1); f.Hit(10,12,2);
        Assert.False(f.Model().Context.HitConfirmation);
        f.Hit(10,12,1); Assert.True(f.Model().Context.HitConfirmation);
        f.Head.Set("_nowSeconds",10.159d); Assert.True(f.Model().Context.HitConfirmation);
        f.Head.Set("_nowSeconds",10.16d); Assert.False(f.Model().Context.HitConfirmation);
    }
    [Fact]
    public void Actual_head_drains_hit_events_and_confirms_without_an_audio_device()
    {
        using var f=new P1129HudFrameFixture();
        f.World.Apply(new Allegiance.Core.Wire.ProjectileHullHit {SourceId=10,TargetId=12,ClusterId=1,Radius=1});
        string method=typeof(Allegiance.ClientCore.MonoGame.Game1).GetMethod("UpdateBrowserHitConfirmation",P1124HudInfoFixture.Hidden) is null
            ? "UpdateHitSounds" : "UpdateBrowserHitConfirmation";
        f.Head.Call(method); Assert.Empty(f.World.HitSoundEvents); Assert.True(f.Model().Context.HitConfirmation);
        f.Head.Set("_nowSeconds",10.16d); f.Head.Call(method); Assert.False(f.Model().Context.HitConfirmation);
    }
    [Theory]
    [InlineData("last-base")]
    [InlineData("route")]
    [InlineData("pod-route")]
    public void Objectives_keep_native_text_brackets_bearings_and_real_aleph_routing(string scenario)
    {
        using var f=new P1129HudFrameFixture(scenario); var objectives=f.Model().Context.LastBaseObjectives;
        Assert.Equal(2,objectives.Count); Assert.Equal("ATTACK",objectives[0].BearingLabel);
        Assert.Contains("destroy it to win | Finale 1:29",objectives[0].Text);
        Assert.NotNull(objectives[0].Bearing); Assert.Equal("DEFEND",objectives[1].BearingLabel);
    }
    [Theory]
    [InlineData("flying")]
    [InlineData("mouse")]
    [InlineData("pod")]
    [InlineData("last-base")]
    [InlineData("route")]
    [InlineData("pod-route")]
    public void Warm_shared_capture_objectives_and_instruction_allocate_zero(string scenario)
    {
        using var f=new P1129HudFrameFixture(scenario);
        var instruction=f.Head.Bind<Func<string>>("PodReturnInstruction");
        void Step() { _=f.Frame(); f.Objectives(f.Target.View,f.Target.Projection,f.Target.Eye); _=instruction(); }
        for(int i=0;i<1000;i++) Step();
        long allocated;
        using(new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++) Step();
            allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (allocated != 0)
        {
            var parts = new List<string>();
            foreach (var (name, step) in new (string,Action)[] {("frame",()=>f.Frame()),("objectives",()=>f.Objectives(f.Target.View,f.Target.Projection,f.Target.Eye)),("instruction",()=>instruction())})
            {
                long start=GC.GetAllocatedBytesForCurrentThread(); for(int i=0;i<100;i++)step();
                parts.Add(name+":"+(GC.GetAllocatedBytesForCurrentThread()-start));
            }
            Assert.Fail("allocated="+allocated+"; "+string.Join(",",parts));
        }
        Assert.Equal(0,allocated);
    }
    [Fact]
    public void Moving_objective_projection_is_frame_owned_zero_allocation_and_record_copies_stay_independent()
    {
        using var f=new P1129HudFrameFixture("last-base"); f.Model();
        var objectives=(IReadOnlyList<LastBaseHudView>)f.Head.Get("_lastBaseHud")!;
        var first=objectives[0]; var copied=first with { Text="Copy" };
        var originalBracket=copied.Bracket;
        for(int i=0;i<1000;i++)f.Objectives(f.Target.View,f.Target.Projection,f.Target.Eye+new Vector3(i,0,0));
        long allocated;
        using(new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++)f.Objectives(f.Target.View,f.Target.Projection,f.Target.Eye+new Vector3(i,0,0));
            allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        Assert.Equal(0,allocated);
        Assert.Same(first,objectives[0]); Assert.Equal(originalBracket,copied.Bracket);
        var (text,bracket,bearing,label)=copied;
        Assert.Equal("Copy",text); Assert.Equal(copied.Bracket,bracket); Assert.Equal(copied.Bearing,bearing); Assert.Equal(copied.BearingLabel,label);
    }
    [Fact]
    public void Return_instruction_tracks_live_rebinding_without_warm_formatting()
    {
        using var f=new P1129HudFrameFixture();
        var map=KeyBindingStore.Instance.Map; var old=map.BindingOf("ToggleAutopilot");
        try
        {
            string original=(string)f.Head.Call("PodReturnInstruction")!;
            map.SetBinding("ToggleAutopilot",new(Keys.F24,0),force:true);
            string changed=(string)f.Head.Call("PodReturnInstruction")!;
            Assert.NotEqual(original,changed); Assert.Contains("F24 AUTOPILOT TO BASE",changed);
        }
        finally { map.SetBinding("ToggleAutopilot",old,force:true); }
    }
    [Fact]
    public void Mouse_stick_comes_from_the_real_integrating_controller()
    {
        using var f=new P1129HudFrameFixture("mouse");
        Assert.NotNull(f.Frame().MouseStick);
        f.Head.Set("_mouseFlightEnabled",false);Assert.Null(f.Frame().MouseStick);
    }
    [Fact]
    public void Objective_cache_invalidates_for_notice_spectating_side_and_game_over()
    {
        using var f=new P1129HudFrameFixture("last-base");
        Assert.Equal(2,f.World.LastBaseObjectives().Count); Assert.Empty(f.World.LastBaseObjectives(true));
        Assert.Equal(2,f.World.LastBaseObjectives().Count);
        f.World.Apply(new Allegiance.Core.Wire.LastBaseNotice()); Assert.Empty(f.World.LastBaseObjectives());
    }
}
