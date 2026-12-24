using Allegiance.TestInfra;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection("P1125")]
public sealed class P1130CommandsTests
{
    [Theory]
    [InlineData("Classic")][InlineData("Modern")]
    public void Accept_reject_clear_and_composing_gate_use_the_real_handler_and_wire(string style)
    {
        using var f=new P1130CommandsFixture(style);
        f.Queue();f.Key("AcceptCommand",suppressed:true);
        Assert.NotNull(f.World.MyQueuedCommand);Assert.Empty(f.Transport.Messages);
        f.Key("AcceptCommand",hold:true);
        Assert.Null(f.World.MyQueuedCommand);Assert.Equal((short)22,f.World.MyAcceptedCommand!.Value.TargetId);
        Assert.Equal(f.World.MyAcceptedCommand,f.World.MyCurrentCommand);
        Assert.Equal(3,f.Transport.Messages.Count); // affirmative voice, queued ack, current target
        Assert.Equal("Affirmative.",ChatMessage.Decode(f.Transport.Messages[0]).Message);
        var ack=OrderChange.Decode(f.Transport.Messages[1]);
        Assert.Equal(OrderChange.CmdQueued,ack.Command);Assert.Equal(OrderChange.CidDefend,ack.CommandId);
        f.Key("ClearCommand");Assert.Null(f.World.MyAcceptedCommand);
        f.Queue();f.Key("RejectCommand",hold:true);Assert.Null(f.World.MyQueuedCommand);
        Assert.Equal(OrderChange.CidNone,OrderChange.Decode(f.Transport.Messages[^1]).CommandId);
    }
    [Theory]
    [InlineData("Classic")][InlineData("Modern")]
    public void Commandee_cycle_issue_and_group_fanout_send_one_native_chat_per_recipient(string style)
    {
        using var f=new P1130CommandsFixture(style);
        f.Key("CycleCommandee",hold:true);var first=f.Head.Get("_commandee");Assert.NotNull(first);
        f.Key("CycleCommandee");Assert.NotEqual(first,f.Head.Get("_commandee"));
        Assert.Contains("[Insert]",f.Commandee());
        f.Target.Select("Station",22,"Base 22");f.Key("IssueBuild",hold:true);
        var message=ChatMessage.Decode(f.Transport.Messages.Single());
        Assert.Equal(OrderChange.CidDefend,message.CommandID);Assert.Equal((short)22,message.OidTarget);
        f.Transport.Messages.Clear();
        f.Head.Set("_commandGroup",new List<Game1.AutopilotTarget> {new(Game1.TargetKind.Ship,100,"Ship 100"),new(Game1.TargetKind.Ship,101,"Ship 101")});
        f.Key("IssueBuild");
        Assert.Equal(new short[]{100,101},f.Transport.Messages.Select(m=>ChatMessage.Decode(m).OidRecipient));
    }
    [Theory]
    [InlineData(false,"DOCK")][InlineData(true,"LAUNCH")]
    public void Leader_prompt_and_key_use_actual_leader_and_drone_state(bool docked,string verb)
    {
        using var f=new P1130CommandsFixture();Assert.Null(f.Leader(f.World));
        var prompt=f.SetLeader(docked);Assert.StartsWith(verb,prompt!.Value.Label);
        f.Key("LeaderCommand",hold:true);var wire=OrderChange.Decode(f.Transport.Messages.Single());
        Assert.Equal((short)11,wire.ShipID);Assert.Equal(OrderChange.CidGoto,wire.CommandId);Assert.Equal(OrderChange.CmdAccepted,wire.Command);
        f.World.Apply(new SetTeamLeader {SideId=0,ShipId=100});Assert.Null(f.Leader(f.World));
    }
    [Theory]
    [InlineData(.2,1,"Ripcord in: 10",true)]
    [InlineData(4.2,1,"Ripcord in: 6",true)]
    [InlineData(4.2,.5,"Ripcord in: 8",true)]
    [InlineData(10.2,1,null,true)]
    [InlineData(11.2,1,null,true)]
    [InlineData(12.2,1,null,false)]
    public void Ripcord_uses_TiDi_native_rounding_zero_pin_and_port_safety_grace(double elapsed,double scale,string? label,bool active)
    {
        using var f=new P1130CommandsFixture();f.Countdown(elapsed,scale);
        Assert.Equal(label,f.Ripcord());Assert.Equal(active,f.World.RipcordActive);
    }
    [Fact]
    public void Accepted_current_arrows_share_target_gate_and_turret_reads_boarding()
    {
        using var f=new P1130CommandsFixture();f.Queue();f.Key("AcceptCommand");
        var arrows=f.Arrows(f.Target.View,f.Target.Projection,f.Target.Eye);
        Assert.NotNull(arrows);Assert.True(arrows.Value.SameTarget);Assert.NotNull(arrows.Value.AcceptedDirection);
        Assert.Equal(arrows.Value.AcceptedDirection,arrows.Value.CurrentDirection);
        Assert.False(f.Turret());f.World.Apply(new ShipStatusMessage {ShipId=10,ParentId=100,State=ShipStatusMessage.StateTurret});Assert.True(f.Turret());
    }
    [Fact]
    public void Join_wing_and_rescue_pickup_emit_the_same_reply_and_followup_messages()
    {
        using var f=new P1130CommandsFixture();
        f.World.Apply(new SetWingId {ShipID=100,WingId=4});f.Queue(OrderChange.CidJoin,100,IgcObjectType.Ship);
        f.Key("AcceptCommand",hold:true);
        Assert.Equal(4,f.World.Ships[10].WingId);
        Assert.Contains(f.Transport.Messages,m=>FedMessageHeader.Read(m).Fmid==SetWingId.Fmid);
        Assert.Null(f.Head.Get("_autoTarget"));
        f.Transport.Messages.Clear();f.RescueOrder();f.Key("AcceptCommand",hold:true);
        var pickup=ChatMessage.Decode(f.Transport.Messages[0]);
        Assert.Equal(OrderChange.CidPickup,pickup.CommandID);Assert.Equal((short)150,pickup.OidRecipient);
        Assert.Equal((short)10,pickup.OidTarget);Assert.Equal((short)IgcObjectType.Ship,pickup.OtTarget);
        Assert.Contains(f.Transport.Messages,m=>FedMessageHeader.Read(m).Fmid==OrderChange.Fmid);
    }
    [Fact]
    public void Shared_flight_pointer_resolver_selects_only_a_friendly_commandee_and_allows_station_targets()
    {
        var objects=new List<Game1.CandidateObject> {
            new(new(0,0,-10),Game1.TargetKind.Ship,11,"Friend",0),
            new(new(0,0,-5),Game1.TargetKind.Ship,12,"Enemy",1),
            new(new(1,0,-10),Game1.TargetKind.Station,20,"Base",0)};
        static (float,float)? Project(Allegiance.Core.Collision.Vector3 p)=>(p.X,p.Y);
        Assert.Equal((short)11,Game1.ResolvePointerPick(objects,Project,0,0,Game1.PointerPickRadius,0,10,true)!.Value.Id);
        Assert.Equal((short)20,Game1.ResolvePointerPick(objects,Project,1,0,Game1.PointerPickRadius,0,10,false)!.Value.Id);
    }
    [Theory]
    [InlineData("Classic")][InlineData("Modern")]
    public void Warm_command_handlers_arrows_and_all_five_model_inputs_allocate_zero(string style)
    {
        using var f=new P1130CommandsFixture(style);f.SetLeader();f.Key("CycleCommandee");f.Queue();f.Key("AcceptCommand");f.Countdown(.2);
        var updateBuild=f.Head.Bind<Action>("UpdateCommanderBuildOrders");
        void Step()
        {
            updateBuild();f.ReceiveKeys(default,false); f.CommandKeys(default); f.LeaderKey(default);
            _=f.Arrows(f.Target.View,f.Target.Projection,f.Target.Eye);_=f.Leader(f.World);_=f.Ripcord();_=f.Commandee();_=f.Turret();
        }
        for(int i=0;i<1000;i++)Step();
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<1000;i++)Step();
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0,allocated);
    }
}
