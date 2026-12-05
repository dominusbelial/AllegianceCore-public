using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
namespace Allegiance.TestInfra;

// Same executable transition/serialization/model fixture compiled against both heads.
public sealed class P1130CommandsFixture : IDisposable
{
    public P1125TargetFixture Target { get; }
    public P1124HudInfoFixture Head => Target.Head;
    public ClientWorld World => Head.World;
    public P1127ChatFixture.RecordingTransport Transport { get; } = new();
    public readonly Action<KeyboardState,bool> ReceiveKeys;
    public readonly Action<KeyboardState> CommandKeys, LeaderKey;
    public readonly Func<Matrix,Matrix,Vector3,HudOrderArrows?> Arrows;
    public readonly Func<string?> Ripcord, Commandee;
    public readonly Func<bool> Turret;
    public readonly Func<ClientWorld,LeaderBotCommand?> Leader;
    public P1130CommandsFixture(string style = "Classic", int width = 1920)
    {
        Target = new(width, width == 1920 ? 1080 : 480, "Chase", style);
        Target.SeedCommandTargets();
        Target.Eye=new(0,20,800);
        foreach (string name in new[] { "_commandActionInput", "_commandGroup", "_commanderBuildOrders", "_ripcordCountdownSound",
            "_chatRecipient", "_chatPane" })
        {
            var field=typeof(Game1).GetField(name,P1124HudInfoFixture.Hidden)!;
            field.SetValue(Head.Game,Activator.CreateInstance(field.FieldType,true));
        }
        Head.Set("_chatBuffer",new StringBuilder());
        Head.Set("_composeSubjectIds",new List<short>());
        typeof(Allegiance.ClientCore.Session.ConnectionSession).GetField("_transport",P1124HudInfoFixture.Hidden)!.SetValue(Head.Session,Transport);
        ReceiveKeys=Head.Bind<Action<KeyboardState,bool>>("HandleCommandActionKeys");
        CommandKeys=Head.Bind<Action<KeyboardState>>("HandleFlightCommandKeys");
        LeaderKey=Head.Bind<Action<KeyboardState>>("HandleLeaderCommandKey");
        Arrows=Head.Bind<Func<Matrix,Matrix,Vector3,HudOrderArrows?>>("ComputeOrderArrows");
        Ripcord=Head.Bind<Func<string?>>("RipcordStatusLabel");
        Commandee=Head.Bind<Func<string?>>("CommandeeLabel");
        Turret=Head.Bind<Func<bool>>("IsTurretGunner");
        Leader=Head.Bind<Func<ClientWorld,LeaderBotCommand?>>("ResolveLeaderBotCommand");
        var catalog=(ShopCatalog)Head.Get("_shopCatalog")!;
        Head.Set("_shopCatalog",catalog with {Hulls=catalog.Hulls.Select(h=>h with {RipcordSpeed=10}).ToArray()});
    }
    public void Key(string action, bool suppressed=false, bool hold=false)
    {
        var map=KeyBindingStore.Instance.Map; var old=map.BindingOf(action);
        try
        {
            map.SetBinding(action,new(Keys.F24,0),force:true);
            void Dispatch(KeyboardState keys)
            {
                ReceiveKeys(keys,suppressed);
                if(!suppressed) { CommandKeys(keys); LeaderKey(keys); }
            }
            Dispatch(new(Keys.F24)); if(hold) Dispatch(new(Keys.F24)); Dispatch(default);
        }
        finally { map.SetBinding(action,old,force:true); }
    }
    public void Queue(short command=OrderChange.CidDefend, short target=22, IgcObjectType type=IgcObjectType.Station)
        => World.Apply(new QueuedCommandUpdate { CommandId=command,TargetType=type,TargetId=target,SenderId=100 });
    public void Countdown(double elapsed, double scale=1)
    {
        World.ClearRipcord();
        World.NowSeconds=()=>Environment.TickCount64/1000d-elapsed;
        World.Apply(new RipcordActivate { ShipidRipcord=10,OtRipcord=(short)IgcObjectType.Station,OidRipcord=22,SidRipcord=1 });
        World.TimeScale=scale;
        Head.Set("_ripcordCountdownSound",new RipcordCountdownSound());
    }
    public LeaderBotCommand? SetLeader(bool docked=false)
    {
        World.Apply(new SetTeamLeader {SideId=0,ShipId=10});
        Target.AddShip(11,1,0,new(50,0,-200),default);
        World.Apply(new PlayerInfo { ShipId=11,ISide=0,CharacterName="Drone",DtidDrone=1 });
        World.Apply(new ShipStatusMessage { ShipId=11,HullId=1,SectorId=1,StationId=docked?(short)20:(short)-1,
            ParentId=-1,State=docked?ShipStatusMessage.StateDocked:ShipStatusMessage.StateFlying });
        Target.Select("Ship",11,"Drone");
        var leader=Leader(World); Head.Set("_leaderBotCommand",leader); return leader;
    }
    public void RescueOrder()
    {
        var core=(StaticCore)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(StaticCore));
        var catalog=(ShopCatalog)Head.Get("_shopCatalog")!;
        typeof(StaticCore).GetField("<HullTypes>k__BackingField",BindingFlags.Instance|BindingFlags.NonPublic)!
            .SetValue(core,catalog.Hulls.ToDictionary(h=>h.HullId));
        typeof(ClientWorld).GetProperty("MissionCore")!.SetValue(World,core);
        World.Apply(new ExportShip {ShipId=10,HullId=6,SideId=0,CharacterName="Rescuer"});
        World.Apply(new ExportShip {ShipId=150,HullId=5,SideId=0,CharacterName="Pod"});
        Queue(OrderChange.CidPickup,150,IgcObjectType.Ship);
    }
    public HudModel Model() => HudModelAdapter.Create(null,CameraMode.Chase,
        orderArrows:Arrows(Target.View,Target.Projection,Target.Eye),leaderCommand:Leader(World),
        ripcord:Ripcord(),commandee:Commandee(),turret:Turret());
    public void Dispose() { Transport.IsConnected=false; Target.Dispose(); }
    public static string Export(string scenario,string style,int width)
    {
        using var f=new P1130CommandsFixture(style,width);
        var steps=new List<object>();
        void Save(string phase)
        {
            var context=f.Model().Context;
            steps.Add(new { phase, f.World.MyQueuedCommand,f.World.MyAcceptedCommand,f.World.MyCurrentCommand,
                target=f.Head.Get("_autoTarget"), commandee=f.Head.Get("_commandee"), f.World.RipcordActive,
                context.OrderArrows,context.LeaderCommand,context.Ripcord,context.Commandee,context.Turret,
                sends=f.Transport.Messages.Select(Convert.ToHexString).ToArray() });
        }
        if(scenario is "accept" or "reject" or "suppressed" or "clear" or "execute" or "join")
        {
            if(scenario=="execute") f.World.Apply(new ShipStatusMessage {ShipId=10,ParentId=100,State=ShipStatusMessage.StateTurret});
            f.Queue(scenario=="join"?OrderChange.CidJoin:OrderChange.CidDefend,
                scenario=="join"?(short)100:(short)22,scenario=="join"?IgcObjectType.Ship:IgcObjectType.Station); Save("queued");
            f.Key(scenario=="reject"?"RejectCommand":scenario=="execute"?"ExecuteCommand":"AcceptCommand",scenario=="suppressed",hold:true);Save("key");
            if(scenario=="clear") { f.Key("ClearCommand");Save("clear"); }
        }
        if(scenario=="pickup") {f.RescueOrder();Save("pickup-queued");f.Key("AcceptCommand",hold:true);Save("pickup-accepted");}
        if(scenario is "issue" or "group")
        {
            f.Key("CycleCommandee"); Save("cycled"); f.Key("CycleCommandee"); Save("cycled-again");
            if(scenario=="group") f.Head.Set("_commandGroup",new List<Game1.AutopilotTarget> {
                new(Game1.TargetKind.Ship,100,"Ship 100"),new(Game1.TargetKind.Ship,101,"Ship 101") });
            f.Target.Select("Station",22,"Base 22");f.Key("IssueBuild",hold:true);Save("issued");
        }
        if(scenario is "leader" or "launch") { f.SetLeader(scenario=="launch");Save("prompt");f.Key("LeaderCommand",hold:true);Save("sent"); }
        if(scenario=="ripcord") foreach(double t in new[]{.2,4.2,10.2,11.2,12.2}) { f.Countdown(t);Save("elapsed-"+t); }
        if(scenario=="turret") { f.SetLeader();f.World.Apply(new ShipStatusMessage {ShipId=10,ParentId=11,State=ShipStatusMessage.StateTurret});Save("boarded"); }
        return JsonSerializer.Serialize(new {style,width,steps},new JsonSerializerOptions {IncludeFields=true});
    }
}
