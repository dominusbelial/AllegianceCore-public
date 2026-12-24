using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.TestInfra;

// The same production transitions, framing, pick handlers and wire serializer in each assembly.
public sealed class P1131CommandViewFixture : IDisposable
{
    public readonly P1130CommandsFixture Commands;
    public P1124HudInfoFixture Head => Commands.Head;
    public readonly int Width, Height;
    public readonly Action<KeyboardState,bool,float,MouseState,Viewport,bool> Pan;
    public readonly Func<KeyboardState,bool,bool> Transitions;
    public readonly Func<IReadOnlyList<string>> Lines;
    public readonly Func<MouseState,int,int,float,Action?,bool> Bar;
    internal readonly Action<List<Game1.AutopilotTarget>> Rectangle;
    internal readonly Action<Game1.AutopilotTarget,bool> Shift;
    public readonly Action<MouseState,Viewport> Position;
    internal readonly Action<Game1.AutopilotTarget?,MouseState> Right;
    public CommandCamera Camera => (CommandCamera)Head.Get("_commandCamera")!;
    public P1131CommandViewFixture(string style="Classic", int width=1920)
    {
        Width=width; Height=width==1920?1080:480; Commands=new(style,width);
        foreach(string name in new[]{"_commandCamera","_commandHeld","_commandHudLines","_commandHudMarks","_commandHudMarkNames"})
        {
            var field=typeof(Game1).GetField(name,P1124HudInfoFixture.Hidden)!;
            field.SetValue(Head.Game,Activator.CreateInstance(field.FieldType));
        }
        Head.Set("_commandHudRecipientCount",-1); Head.Set("_commandRecipientColumn",0);
        Head.Set("_positionBuoyId",(short)30000);
        string chase=typeof(Game1).GetField("_browserChase",P1124HudInfoFixture.Hidden) is null?"_chaseCamera":"_browserChase";
        string cockpit=chase=="_chaseCamera"?"_cockpitCamera":"_browserCockpit";
        Head.Set(chase,new ChaseCamera(350,90,10,ExternalCameras.FarPlane));
        Head.Set(cockpit,new CockpitCamera());
        Pan=Head.Bind<Action<KeyboardState,bool,float,MouseState,Viewport,bool>>("StepCommandCamera");
        Transitions=Head.Bind<Func<KeyboardState,bool,bool>>("HandleCommandTransitions");
        Lines=Head.Bind<Func<IReadOnlyList<string>>>("BuildCommandHudLines");
        Bar=Head.Bind<Func<MouseState,int,int,float,Action?,bool>>("TryCommandBarPickAt");
        Rectangle=Head.Bind<Action<List<Game1.AutopilotTarget>>>("ApplyCommandRectangle");
        Shift=Head.Bind<Action<Game1.AutopilotTarget,bool>>("ApplyCommandShipSelection");
        Right=Head.Bind<Action<Game1.AutopilotTarget?,MouseState>>("ApplyRightPointerPick");
        Position=Head.Bind<Action<MouseState,Viewport>>("IssueCommandAtPositionInViewport");
    }
    public void Key(string action,bool suppressed=false)
    {
        var map=KeyBindingStore.Instance.Map;var old=map.BindingOf(action);
        try
        {
            map.SetBinding(action,new(Keys.F24,0),force:true);
            Transitions(new(Keys.F24),suppressed); Transitions(new(Keys.F24),suppressed); Transitions(default,suppressed);
        }
        finally { map.SetBinding(action,old,force:true); }
    }
    public (Matrix View,Matrix Projection,Vector3 Eye) Compute()
    {
        object?[] args=[Vector3.Zero,(float)Width/Height,.016f,null];
        Assert.True((bool)typeof(Game1).GetMethod("TryComputeCommandCamera",P1124HudInfoFixture.Hidden)!.Invoke(Head.Game,args)!);
        return ((Matrix,Matrix,Vector3))args[3]!;
    }
    public bool PickBar(int x,int y,float progress=1) => Bar(new((int)CommandBarLayout.Left(Width,progress)+x,
        (int)CommandBarLayout.Top(Height,progress)+y,0,ButtonState.Released,ButtonState.Released,ButtonState.Released,
        ButtonState.Released,ButtonState.Released),Width,Height,progress,null);
    public void SelectRectangle()
    {
        var candidates=new List<Game1.CandidateObject>();
        foreach(short id in new short[]{100,101,110,102})
        {
            var ship=Commands.World.Ships[id];
            candidates.Add(new(ship.Latest!.Position,Game1.TargetKind.Ship,id,ship.CharacterName,ship.SideId));
        }
        Rectangle(Game1.ResolveCommandRectangle(candidates,p=>(.1f+p.X*.00001f,.1f),new(.2f,.2f),Vector2.Zero,0,10));
    }
    private static float[] Numbers(Matrix m) => new[]{m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44}
        .Select(v=>v==0?0:v).ToArray();
    public object Snapshot(string phase)
    {
        var matrices=Compute();
        return new {phase,mode=Head.Get("_cameraMode")!.ToString(),Camera.Focus,Camera.Distance,Camera.Displacement,Camera.TopDown,Camera.Tracking,
            camera=new {view=Numbers(matrices.View),projection=Numbers(matrices.Projection),eye=new[]{matrices.Eye.X,matrices.Eye.Y,matrices.Eye.Z}},lines=Lines().ToArray(),group=Head.Get("_commandGroup"),commandee=Head.Get("_commandee"),
            wing=Head.Get("_commandWing"),column=Head.Get("_commandRecipientColumn"),verb=Head.Get("_commandVerb"),
            compose=Head.Get("_composeState"),sends=Commands.Transport.Messages.Select(Convert.ToHexString).ToArray()};
    }
    public void Dispose()=>Commands.Dispose();
    public static string Export(string scenario,string style,int width)
    {
        using var f=new P1131CommandViewFixture(style,width);var snapshots=new List<object>();
        if(scenario is "docked" or "ghost")
        {
            f.Commands.World.Apply(new ShipStatusMessage {ShipId=10,HullId=scenario=="ghost"?(short)-1:(short)1,SectorId=1,StationId=20,State=ShipStatusMessage.StateDocked});
            if(typeof(Game1).GetField("_dockedActive",P1124HudInfoFixture.Hidden) is not null) f.Head.Set("_dockedActive",true);
        }
        if(scenario=="drone-history")
        {
            string field=typeof(Game1).GetField("_browserChase",P1124HudInfoFixture.Hidden) is null?"_chaseCamera":"_browserChase";
            var chase=(ChaseCamera)f.Head.Get(field)!;
            for(int i=0;i<5;i++)chase.Matrices(Vector3.Zero,Matrix.CreateRotationZ(.4f),1.777f,.016f,out _);
        }
        f.Key("ViewCommand"); snapshots.Add(f.Snapshot("open"));
        if(scenario=="camera")
        {
            f.Key("ToggleCommand");snapshots.Add(f.Snapshot("top-down"));
            f.Commands.Target.Select("Ship",100,"Ship 100");f.Key("TrackCommandView");snapshots.Add(f.Snapshot("tracking"));
            f.Pan(default,false,.1f,new(0,0,0,0,0,0,0,0),new(0,0,width,f.Height),true);snapshots.Add(f.Snapshot("edge-pan"));
        }
        if(scenario is "drone" or "drone-history")
        {
            f.Commands.Key("CycleCommandee");f.Key("DroneFollow");snapshots.Add(f.Snapshot("follow"));
            f.Key("DroneCockpit");snapshots.Add(f.Snapshot("cockpit"));
        }
        if(scenario is "group" or "bar" or "position" or "build")
        {
            f.SelectRectangle(); snapshots.Add(f.Snapshot("rectangle"));
            f.Shift(new(Game1.TargetKind.Ship,120,"Ship 120"),true);snapshots.Add(f.Snapshot("shift-add"));
            if(scenario=="bar")
            { f.Head.Call("ChooseWing",1);snapshots.Add(f.Snapshot("wing"));f.PickBar(60,10);snapshots.Add(f.Snapshot("column"));f.PickBar(10,60);snapshots.Add(f.Snapshot("verb")); }
            if(scenario == "build")
            {
                f.Head.Set("_commandGroup",new List<Game1.AutopilotTarget>());
                f.Head.Set("_commandee",new Game1.AutopilotTarget(Game1.TargetKind.Ship,130,"Ship 130"));
                f.Commands.World.Apply(new ExportAsteroid {Asteroid=new Allegiance.Core.DataAsteroidIGC(1,[0,0,0],[0,1,0],[0,0,1],[0,0,0],
                    1,1,0x20,60,100,100,"","","",2,"Si1",255)});
                f.PickBar(255,60);f.Right(new(Game1.TargetKind.Asteroid,60,"Si1"),default);snapshots.Add(f.Snapshot("build-pick"));
                f.Commands.World.Apply(new ShipStatusMessage{ShipId=130,HullId=4,SectorId=2,StationId=-1,ParentId=-1,State=ShipStatusMessage.StateFlying});
                f.Head.Call("UpdateCommanderBuildOrders");snapshots.Add(f.Snapshot("build-arrival"));
            }
            if(scenario == "position")
            {
                f.Head.Set("_ptrDragStart",new System.Numerics.Vector2(width/2,f.Height/2));
                f.Position(new(width/2,f.Height/2,0,0,0,0,0,0),new(0,0,width,f.Height));snapshots.Add(f.Snapshot("position"));
            }
            if(scenario=="group")
            { f.Right(new(Game1.TargetKind.Station,22,"Base 22"),default);snapshots.Add(f.Snapshot("right-pick")); }
        }
        if(scenario is "docked" or "ghost")
        {
            typeof(Allegiance.ClientCore.State.ClientWorld).GetProperty("ViewedClusterId")!.SetValue(f.Commands.World,(short?)2);
            snapshots.Add(new {sector=f.Head.Call("RenderSector",(short)1),docked=f.Head.Call("get_CommandViewerDocked")});
            snapshots.Add(f.Snapshot("docked"));
        }
        return JsonSerializer.Serialize(new{style,width,snapshots},new JsonSerializerOptions{IncludeFields=true});
    }
}
