using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
sealed class Live:ITickPhaseObserver
{
    public int Tick;
    public required Trace Trace;
    readonly Dictionary<ulong,Ship> ships=[];
    readonly List<(ulong Id,object Body,short Sector)> walls=[];
    public void Phase(byte stage,Mission mission,Sector? sector)
    {
        if(sector is null)return;
        Trace.Step=Tick;Trace.Label=$"live.{sector.Id}";
        if(stage==HashStages.Resolution){foreach(var (id,ship) in ships)if(ReferenceEquals(ship.Sector,sector))Trace.State(id,ship);foreach(var wall in walls)if(wall.Sector==sector.Id)Trace.State(wall.Id,wall.Body);}
    }
    public static string Run(JsonElement s)
    {
        var trace=new Trace();var mission=World.MissionWithSectors(s.GetProperty("sectors").GetInt32(),trace);mission.NativeShipPhasesEnabled=true;mission.NativeCollisionQueueEnabled=true;
        var observer=new Live{Trace=trace};mission.PhaseObserver=observer;
        foreach(var v in s.GetProperty("models").EnumerateArray())
        {
            ulong id=v.GetProperty("id").GetUInt64();var a=v.GetProperty("initial").EnumerateArray().Select(Oracle.Float).ToArray();
            var o=new Orientation();o.SetBasis(a[6],a[7],a[8],a[9],a[10],a[11],a[12],a[13],a[14]);
            var hull=DataHullTypeIGC.Decode(Convert.FromHexString(v.GetProperty("hull").GetString()!));
            if(s.TryGetProperty("expandedRadius",out var radius))hull=hull with{Length=Oracle.Float(radius)*2};
            if(s.TryGetProperty("contactHp",out var hp))hull=hull with{HitPoints=Oracle.Float(hp)};
            var ship=new Ship((short)id,hull,new(a[0],a[1],a[2]),new(a[3],a[4],a[5]),o);
            for(int k=0;k<3;k++)ship.SetTurnRate(k,a[15+k]);mission.PlaceShip(ship,mission.Sectors[v.GetProperty("sector").GetInt32()]);if(s.TryGetProperty("contactSide",out var side))ship.SideId=side.GetInt16();observer.ships[id]=ship;Oracle.Ids[ship]=id;
        }
        if(s.TryGetProperty("walls",out var walls))foreach(var v in walls.EnumerateArray())
        {
            ulong id=v.GetProperty("id").GetUInt64();var sector=mission.Sectors[v.GetProperty("sector").GetInt32()];var p=Oracle.Vector(v.GetProperty("position"));float r=Oracle.Float(v.GetProperty("radius"));object body;
            if(v.GetProperty("kind").GetString()=="asteroid"){
                var rock=new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with{AsteroidId=(short)id,Position=[p.X,p.Y,p.Z],Radius=(short)r,HitPoints=1000,ModelName="missing"}){Mission=mission,Sector=sector};
                ((System.Collections.IList)typeof(Sector).GetField("_mineable",Oracle.Private)!.GetValue(sector)!).Add(rock);body=rock;
            }else{
                var station=new Station(DataStationIGC.Decode(new byte[DataStationIGC.Size]) with{StationId=(short)id,ClusterId=sector.Id,Position=[p.X,p.Y,p.Z],SideId=1},DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size]) with{Radius=r,MaxArmorHitPoints=1000,ModelName="missing"}){Mission=mission};
                ((System.Collections.IList)typeof(Sector).GetField("_stationRuntimes",Oracle.Private)!.GetValue(sector)!).Add(station);body=station;
            }
            Oracle.Ids[body]=id;observer.walls.Add((id,body,sector.Id));
        }
        double now=0;var tidi=new TimeDilationController(new(.05));
        foreach(var t in s.GetProperty("ticks").EnumerateArray())
        {
            foreach(var c in t.GetProperty("controls").EnumerateArray())
            {
                var ship=observer.ships[c.GetProperty("id").GetUInt64()];var a=c.GetProperty("values").EnumerateArray().Select(Oracle.Float).ToArray();ship.Controls=new(a[0],a[1],a[2],a[3]);ship.StateM=c.GetProperty("state").GetInt32();
            }
            now+=Oracle.Time(t.GetProperty("dt"))*tidi.Scale;mission.Update(now);tidi.Observe(Oracle.Time(t.GetProperty("cost")),Oracle.Time(t.GetProperty("wall")));observer.Tick++;
        }
        return trace.Output.ToString();
    }
}
