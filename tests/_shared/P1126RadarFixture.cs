using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.TestInfra;

// Reuses the C1/C2 actual-head fixture and feeds the production snapshot/roster.
// No window, fabricated HudContact, or second copy of the roster rules.
public sealed class P1126RadarFixture
{
    private readonly P1125TargetFixture _f;
    private readonly Action<Matrix, Matrix, Vector3, Viewport, double> _build;
    private readonly object _frame;
    private readonly Viewport _viewport;
    private readonly Action _capture;
    public List<HudContact> Contacts { get; }
    private readonly List<ShipSideTagRenderer.ShipTag> _tags = new();
    public P1126RadarFixture(P1125TargetFixture f)
    {
        _f = f;
        _viewport = (Viewport)f.Head.Get("_targetHudViewport")!;
        var flags = P1124HudInfoFixture.Hidden;
        var type = typeof(Game1);
        var frameField = type.GetField("_radarFrame", flags) ?? type.GetField("_frame", flags)!;
        _frame = Activator.CreateInstance(frameField.FieldType, true)!;
        frameField.SetValue(f.Game, _frame);
        Contacts = new(); f.Head.Set("_drawRadarContacts", Contacts);
        f.Head.Set("_drawShipTags", _tags);
        f.Head.Set("_radarPartTechs",new Dictionary<byte[],Allegiance.Core.Model.TechTreeBitMask>());
        f.Head.Set("_nearestEnemyScratch", new List<RadarLabelModel.NearestEnemyCandidate>());
        if (type.GetField("_composeSubjectIds", flags) is { } subjects) subjects.SetValue(f.Game, new List<short>());
        if (type.GetField("_chatRecipient", flags) is { } recipient)
            recipient.SetValue(f.Game, Activator.CreateInstance(recipient.FieldType));
        if (type.GetField("_shipArt", flags) is { } art)
        {
            var values = (System.Collections.IDictionary)Activator.CreateInstance(art.FieldType)!;
            var valueType = art.FieldType.GetGenericArguments()[1];
            foreach (var (id, ship) in f.World.Ships)
                values.Add(id, Activator.CreateInstance(valueType, ship.SideId, ship.HullId, null));
            art.SetValue(f.Game, values);
        }
        _build = f.Head.Bind<Action<Matrix, Matrix, Vector3, Viewport, double>>("BuildRadarRoster");
        var snapshotType=_frame.GetType();
        var instance=Expression.Constant(_frame,snapshotType);
        var viewType=snapshotType.GetNestedType("View",BindingFlags.NonPublic)!;
        var read=viewType.GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Static)!;
        var capture=Expression.Block(
            Expression.Call(instance,snapshotType.GetMethod("CaptureHeader",flags)!,Expression.Call(read,Expression.Constant(f.World),Expression.Constant((short?)10,typeof(short?)),Expression.Constant((short?)1,typeof(short?)))),
            Expression.Call(instance,snapshotType.GetMethod("CaptureSector",flags)!,Expression.Constant(false)),
            Expression.Call(Expression.Constant(f.Game),type.GetMethod("CaptureRadarShips",flags)!,instance,Expression.Constant((short)10),Expression.Constant((short)1)));
        _capture=Expression.Lambda<Action>(capture).Compile();
        Capture();
    }
    public void Capture() => _capture();
    public void Build()
    {
        Contacts.Clear(); _tags.Clear();
        _build(_f.View, _f.Projection, _f.Eye, _viewport, 10);
    }
    public HudContact? SelectedStatic()
    {
        Build();
        foreach (var c in Contacts) if (c.Selected && c.Kind != HudContactKind.Ship) return c;
        return null;
    }
    public static void Seed(P1125TargetFixture f, bool crowded = false)
    {
        f.SeedCommandTargets();
        f.World.Apply(new Ping { TimeClient=10000,TimeServer=10000 });
        f.World.Apply(new PlayerInfo { ShipId=120,ISide=0,PilotType=Ship.PilotTypeMiner,CharacterName="Miner" });
        var miner=f.World.Ships[120].Latest!;
        f.World.Apply(new SingleShipUpdate { OidTarget=120,Ship=ServerShipUpdate.FromValues(120,0x1000,miner.Controls,10000,
            miner.Position,miner.Orientation,miner.Velocity,[0,0,0],.8f,.6f,1,1,1,.5f,1) });
        f.World.Apply(new GainFlag { ShipidRecipient=102,SideidFlag=0 });
        f.World.Apply(new GainFlag { ShipidRecipient=100,SideidFlag=Allegiance.Core.Model.Side.ArtifactSentinelFlag });
        f.World.Apply(new OrderChange { ShipID=10,Command=1,CommandId=OrderChange.CidGoto,ObjectType=IgcObjectType.Ship,ObjectID=101 });
        f.World.Apply(new RipcordActivate { ShipidRipcord=120,OtRipcord=(short)IgcObjectType.Station,OidRipcord=20,SidRipcord=1 });
        f.World.Apply(new SideRoster { Sides = [new(0,1,1,"Alpha",.2f,.6f,1), new(1,3,1,"Bravo",1,.2f,.1f), new(2,2,1,"Ally",.2f,1,.2f)] });
        f.AddShip(800, 1, 2, new(-100, 10, -300), default);
        f.World.Apply(new PlayerInfo { ShipId = 100, ISide = 0, CharacterName = "Detected friend" });
        f.World.Apply(new ShipStatusMessage { ShipId=100, SectorId=1, StationId=-1, ParentId=-1,
            State=ShipStatusMessage.StateFlying, Detected=true });
        f.World.Apply(new VictimDamaged { AttackerId=102, Damage=20 }); f.Head.Call("UpdateHostileTracking");
        f.World.Apply(new QueuedCommandUpdate { CommandId=OrderChange.CidDefend, TargetType=IgcObjectType.Station, TargetId=20 });
        f.World.Apply(new ExportProbe { Probe = new() { ProbeId=300, ProbetypeId=1, SideId=0, ClusterId=1, P0=new(100,0,-150) } });
        f.World.Apply(new ExportMine { Mine = new() { MineId=301, MinetypeId=1, SideId=1, ClusterId=1, P0=new(-100,0,-150), Fraction=200 } });
        f.World.Apply(new FireMissile { LauncherId=102, MissileTypeId=1, ClusterId=1, TargetType=(int)IgcObjectType.Ship, TargetId=10,
            Entries=[new(new(50,0,-200), default, new(0,0,-1),302)] });
        var catalog=(ShopCatalog)f.Head.Get("_shopCatalog")!;
        catalog=catalog with { Hulls=catalog.Hulls.Select(h=>h with { RipcordSpeed=10 }).ToArray(), Parts=catalog.Parts.Select(p=>p with { TtbmRequired=new byte[50], TtbmEffects=new byte[50] }).ToArray(), MissileTypes=new Dictionary<short,DataMissileTypeIGC> { [1]=default(DataMissileTypeIGC) with { Radius=8, IconName="missile" } },
            ProbeTypes=new Dictionary<short,DataProbeTypeIGC> { [1]=default(DataProbeTypeIGC) with { Radius=10, Lifespan=60, IconName="probe" } },
            MineTypes=new Dictionary<short,DataMineTypeIGC> { [1]=default(DataMineTypeIGC) with { MineRadius=75, Lifespan=90, IconName="mine" } } };
        f.Head.Set("_shopCatalog",catalog);
        f.Head.Set("_radarIconNames",new RadarIconNameCache(catalog));
        f.World.Apply(new TreasureSpawn { Data=new([-100,0,-250], [0,0,0],600,0,44,100,1,1,TreasureCode.Part,false) });
        // A shield part is a native useful-tech treasure; unlike weapons it has
        // no mount/pack gate. Its real catalogue model supplies the All label.
        var shield=catalog.Parts[0] with { PartId=105, Type=new DataPartTypeIGC.Shield(1,100,0,0,0), TtbmEffects=new byte[50], ModelName="Shield tech" };
        shield.TtbmEffects[0]=1;
        f.Head.Set("_shopCatalog",catalog with { Parts=[..catalog.Parts,shield] });
        f.World.Apply(new CreateBuckets());
        var core=(Allegiance.Core.Model.StaticCore)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Allegiance.Core.Model.StaticCore));
        var development=default(DataDevelopmentIGC) with { DevelopmentId=1, ModelName="Development", Gas=Enumerable.Repeat(1f,25).ToArray(), TtbmEffects=new byte[50] };
        typeof(Allegiance.Core.Model.StaticCore).GetField("<Developments>k__BackingField",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(core,
            new Dictionary<short,DataDevelopmentIGC> { [1]=development });
        typeof(Allegiance.ClientCore.State.ClientWorld).GetProperty("MissionCore")!.SetValue(f.World,core);
        f.World.Apply(new TreasureSpawn { Data=new([120,0,-280], [0,0,0],600,0,46,1,1,1,TreasureCode.Development,false) });
        f.World.Apply(new TreasureSpawn { Data=new([100,0,-250], [0,0,0],600,0,45,105,1,1,TreasureCode.Part,false) });
        int count=crowded?400:3;
        for(short i=0;i<count;i++)
        {
            short id=(short)(500+i);
            f.World.Apply(new ExportAsteroid { Asteroid=new(1, [i*13-200, i%7*20, -300-i*9], [0,1,0], [0,0,1], [0,0,0,0],
                i%2==0?90:0,300,1,id,1000,30,"rock","","rock",1,i%2==0?"A He3 "+i:"Uranium "+i,240) });
            f.World.Apply(new AsteroidsUpdate { Entries=[new(id,CompactOrientation.Identity,(short)(i%2==0?90:0),240)] });
        }
        f.Select("Asteroid",500,"A He3 0");
    }
    public static string Export(string mode, string style, int width, int height, bool round, bool crowded)
    {
        using var f=new P1125TargetFixture(width,height,"Chase",style); Seed(f,crowded);
        f.Head.Set("_radarMode",Enum.Parse<RadarMode>(mode));
        var settings=(HudSettings)f.Head.Get("_hudSettings")!;
        settings.RoundRadar=round;settings.RadarDeclutter=round;settings.RadarLabelMax=crowded?3:12;settings.ColorBlindSafe=round;
        var roster=new P1126RadarFixture(f); roster.Build();
        var labels=new RadarLabelCache();
        var plan=style=="Classic"?RadarLabelDeclutterOptions.Off:settings.RadarLabelPlan(1);var declutter=new RadarLabelDeclutter();
        declutter.Select(roster.Contacts,Enum.Parse<RadarMode>(mode),false,plan,labels);
        return JsonSerializer.Serialize(new { contacts=roster.Contacts, plan,
            labelSelection=Enumerable.Range(0,roster.Contacts.Count).Select(i=>new { kept=declutter.IsLabelled(i),alpha=declutter.Alpha(i) }).ToArray(),
            labels=roster.Contacts.Select((c,i)=>labels.Resolve(i,c,Enum.Parse<RadarMode>(mode),false)).ToArray(),
            tags=roster._tags.Select(t=>new { x=t.Point.X,y=t.Point.Y,r=t.Colour.R,g=t.Colour.G,b=t.Colour.B,a=t.Colour.A }).ToArray() },new JsonSerializerOptions { IncludeFields=true });
    }
}
