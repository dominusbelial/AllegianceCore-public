using Allegiance.TestInfra;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame.Tests;
[Collection("P1125")]
public sealed class P1131CommandViewTests
{
    [Theory][InlineData("Classic")][InlineData("Modern")]
    public void Actual_transitions_toggle_once_track_and_suppress_while_composing(string style)
    {
        using var f=new P1131CommandViewFixture(style);
        f.Key("ViewCommand",true);Assert.Equal(CameraMode.Chase,f.Head.Get("_cameraMode"));
        f.Key("ViewCommand");Assert.Equal(CameraMode.Command,f.Head.Get("_cameraMode"));
        Assert.Equal(6000,(f.Compute().Eye-f.Camera.Focus).Length(),2);
        f.Key("ToggleCommand");Assert.True(f.Camera.TopDown);
        f.Commands.Target.Select("Ship",100,"Ship 100");f.Key("TrackCommandView");f.Compute();
        Assert.True(f.Camera.Tracking);Assert.Equal(new Vector3(20,0,-200),f.Camera.Focus);
        f.Key("ViewCommand");Assert.Equal(CameraMode.Cockpit,f.Head.Get("_cameraMode"));
    }
    [Fact]
    public void Rectangle_shift_and_bar_use_real_compose_and_fanout_state()
    {
        using var f=new P1131CommandViewFixture();f.Key("ViewCommand");f.SelectRectangle();
        var group=(List<Game1.AutopilotTarget>)f.Head.Get("_commandGroup")!;
        Assert.Equal(new short[]{100,101,110},group.Select(x=>x.Id));
        f.Shift(new(Game1.TargetKind.Ship,120,"Ship 120"),true);Assert.Equal(4,group.Count);
        f.Shift(new(Game1.TargetKind.Ship,101,"Ship 101"),true);Assert.Equal(new short[]{100,110,120},group.Select(x=>x.Id));
        Assert.False(f.PickBar(220,10,.5f));Assert.True(f.PickBar(220,10));f.Head.Call("ChooseWing",1);Assert.Equal(5,f.Head.Get("_commandRecipientColumn"));
        Assert.True(f.PickBar(60,10));Assert.Equal(1,f.Head.Get("_commandRecipientColumn"));
        Assert.True(f.PickBar(10,60));Assert.Equal(OrderChange.CidAttack,f.Head.Get("_commandVerb"));
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void Waypoint_click_and_height_drag_serialize_real_buoys_for_every_selected_ship(bool drag)
    {
        using var f=new P1131CommandViewFixture();f.Key("ViewCommand");f.Compute();f.SelectRectangle();
        f.Head.Set("_ptrDragStart",new System.Numerics.Vector2(960,540));
        f.Position(new(960,drag?570:540,0,0,0,0,0,0),new(0,0,1920,1080));
        Assert.Equal(3,f.Commands.Transport.Messages.Count);
        Assert.All(f.Commands.Transport.Messages,m=>Assert.Equal(ChatBuoy.Fmid,FedMessageHeader.Read(m).Fmid));
    }
    [Fact]
    public void Right_pick_fans_the_resolved_verb_and_target_to_the_drag_group()
    {
        using var f=new P1131CommandViewFixture();f.Key("ViewCommand");f.SelectRectangle();
        f.PickBar(10,60);f.Right(new(Game1.TargetKind.Ship,102,"Enemy"),default);
        var chats=f.Commands.Transport.Messages.Where(m=>FedMessageHeader.Read(m).Fmid==ChatMessage.Fmid).Select(m=>ChatMessage.Decode(m)).ToArray();
        Assert.Equal(new short[]{100,101,110},chats.Select(c=>c.OidRecipient));
        Assert.All(chats,c=>{Assert.Equal(OrderChange.CidAttack,c.CommandID);Assert.Equal((short)102,c.OidTarget);});
    }
    [Theory][InlineData(10,0,true)][InlineData(10,1,false)][InlineData(6,0,true)]
    public void Pointer_release_uses_the_native_squared_threshold(int x,int y,bool click)
    {
        using var f=new P1131CommandViewFixture();
        float distance=(float)typeof(Game1).GetMethod("SquaredDrag",P1124HudInfoFixture.Hidden|System.Reflection.BindingFlags.Static)!
            .Invoke(null,[ (float)x,(float)y,new System.Numerics.Vector2(0,0)])!;
        Assert.Equal(click,distance<=Game1.PointerDragCancelSq);
    }
    [Fact]
    public void Build_pick_sends_a_drone_the_single_native_order_and_a_human_builder_the_goto_then_build()
    {
        using var f=new P1131CommandViewFixture();f.Key("ViewCommand");
        f.Head.Set("_commandee",new Game1.AutopilotTarget(Game1.TargetKind.Ship,130,"Constructor"));
        f.Commands.World.Apply(new ExportAsteroid {Asteroid=new Allegiance.Core.DataAsteroidIGC(1,[0,0,0],[0,1,0],[0,0,1],[0,0,0],
            1,1,0x20,60,100,100,"","","",2,"Si1",255)});
        // P1151 — an NPC constructor is a drone (its PLAYERINFO carries a real
        // dtidDrone, or has not landed): native's order is the single c_cidBuild
        // and the DRONE plans its own travel (shipIGC.h:1695-1707 has no cluster
        // test), so no goto-then-build dance.
        f.PickBar(255,60);f.Right(new(Game1.TargetKind.Asteroid,60,"Si1"),default);
        var drone=ChatMessage.Decode(f.Commands.Transport.Messages.Last());Assert.Equal(OrderChange.CidBuild,drone.CommandID);
        Assert.Equal((short)130,drone.OidRecipient);Assert.Equal((short)60,drone.OidTarget);

        // P1151 item 3 — a HUMAN-flown Builder hull can only build where it is
        // (the port registers the construction immediately), so the intention
        // still rides a goto and fires the build once the ship has arrived.
        short side=f.Commands.World.Ships[130].SideId;
        f.Commands.World.Apply(new PlayerInfo { ShipId=130, ISide=side, CharacterName="Pilot" });   // dtidDrone == NA → human
        f.PickBar(255,60);f.Right(new(Game1.TargetKind.Asteroid,60,"Si1"),default);
        var first=ChatMessage.Decode(f.Commands.Transport.Messages.Last());Assert.Equal(OrderChange.CidGoto,first.CommandID);
        Assert.Equal((short)130,first.OidRecipient);Assert.Equal((short)60,first.OidTarget);
        f.Commands.World.Apply(new ShipStatusMessage{ShipId=130,HullId=4,SectorId=2,StationId=-1,ParentId=-1,State=ShipStatusMessage.StateFlying});
        f.Head.Call("UpdateCommanderBuildOrders");
        var final=ChatMessage.Decode(f.Commands.Transport.Messages.Last());Assert.Equal(OrderChange.CidBuild,final.CommandID);
        Assert.Equal((short)130,final.OidRecipient);Assert.Equal((short)60,final.OidTarget);
    }
    [Fact]
    public void Command_marks_refresh_when_a_sector_label_changes()
    {
        using var f=new P1131CommandViewFixture();f.Key("ViewCommand");Assert.Contains("COMMANDER MARK: Ceto",f.Lines());
        f.Commands.World.Apply(new ExportCluster{Cluster=new(1,[0,0,1],0xffffffff,0,0,2,1,0,"Renamed","","",0,0,0,true,false)});
        Assert.Contains("COMMANDER MARK: Renamed",f.Lines());Assert.DoesNotContain("COMMANDER MARK: Ceto",f.Lines());
    }
    [Fact]
    public void Browser_grid_source_collection_is_allocation_free_after_warmup()
    {
        var method=typeof(Game1).GetMethod("CaptureCommandGridObjects",P1124HudInfoFixture.Hidden);
        if(method is null)return; // desktop retains its original scene collector
        using var f=new P1131CommandViewFixture();f.Key("ViewCommand");
        f.Head.Set("_commandGridObjects",new List<Vector3>());
        var capture=method.CreateDelegate<Action>(f.Head.Game);
        for(int i=0;i<100;i++)capture();
        long allocated;
        using(new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++)capture();
            allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        Assert.Equal(0,allocated);
    }
    [Fact]
    public void Grid_toggle_preference_round_trips_through_the_browser_profile_store()
    {
        var storage=new Allegiance.ClientCore.MonoGame.Platform.ResidentProfileStorage();
        Assert.False(CommandGridPreference.Load("console-settings.json",storage));
        CommandGridPreference.Save("console-settings.json",true,storage);
        var reloaded=new Allegiance.ClientCore.MonoGame.Platform.ResidentProfileStorage();reloaded.Import(storage.Snapshot());
        Assert.True(CommandGridPreference.Load("console-settings.json",reloaded));
    }
    private delegate bool RenderPose(Allegiance.ClientCore.State.ShipEntity own, out ServerShipUpdate? pose);
    [Fact]
    public void Browser_unlaunched_docked_reference_never_writes_a_flight_pose_and_is_reused()
    {
        var method=typeof(Game1).GetMethod("TryBrowserRenderPose",P1124HudInfoFixture.Hidden);
        if(method is null)return;
        using var f=new P1131CommandViewFixture();
        f.Commands.World.Apply(new ShipStatusMessage{ShipId=10,HullId=1,SectorId=1,StationId=20,State=ShipStatusMessage.StateDocked});
        var own=f.Commands.World.Ships[10];typeof(Allegiance.ClientCore.State.ShipEntity).GetProperty("Latest")!.SetValue(own,null);
        f.Key("ViewCommand");var capture=method.CreateDelegate<RenderPose>(f.Head.Game);
        Assert.True(capture(own,out var initial));Assert.NotNull(initial);Assert.Null(own.Latest);
        for(int i=0;i<100;i++)capture(own,out _);
        long allocated;
        using(new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<1000;i++)capture(own,out _);
            allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        Assert.Equal(0,allocated);Assert.True(capture(own,out var reused));
        Assert.Same(initial,reused);Assert.Null(own.Latest);
    }
    [Fact]
    public void Browser_command_wheel_uses_native_zoom_and_yields_to_a_drag()
    {
        var method=typeof(Game1).GetMethod("CommandWheel");if(method is null)return;
        using var f=new P1131CommandViewFixture();f.Key("ViewCommand");
        var wheel=method.CreateDelegate<Action<float>>(f.Head.Game);
        wheel(1);Assert.Equal(4800,f.Camera.Distance,2);
        f.Head.Set("_ptrLeftDown",true);wheel(1);Assert.Equal(4800,f.Camera.Distance,2);
    }
    [Fact]
    public void Retained_grid_has_identical_vertices_and_zero_warm_allocations()
    {
        Vector3[] objects=[new(100,200,50),new(-100,-20,-40)];VertexPositionColor[] buffer=[];
        int count=CommandGridRenderer.FillGeometry(objects,Vector3.One,ref buffer);
        Assert.Equal(CommandGridRenderer.Geometry(objects,Vector3.One),buffer.Take(count));
        for(int i=0;i<100;i++)CommandGridRenderer.FillGeometry(objects,Vector3.One,ref buffer);
        long allocated;
        using(new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<1000;i++)CommandGridRenderer.FillGeometry(objects,Vector3.One,ref buffer);
            allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        Assert.Equal(0,allocated);
    }
    [Theory][InlineData("Classic")][InlineData("Modern")]
    public void Warm_command_camera_pan_framing_and_hud_lines_allocate_zero(string style)
    {
        using var f=new P1131CommandViewFixture(style);f.Key("ViewCommand");
        var framing=f.Head.Bind<Action<Vector3>>("UpdateCommandFraming");
        var viewport=new Viewport(0,0,1920,1080);var mouse=new MouseState(960,540,0,0,0,0,0,0);
        void Step(){f.Transitions(default,false);f.Pan(default,false,.016f,mouse,viewport,true);framing(Vector3.Zero);_=f.Lines();}
        for(int i=0;i<1000;i++)Step();
        long allocated;
        using(new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<1000;i++)Step();
            allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        Assert.Equal(0,allocated);
    }
}
