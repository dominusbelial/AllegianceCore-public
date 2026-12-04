// P1126 scratch overlay. prepare.py includes this in proof builds only.
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Microsoft.Xna.Framework;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    public bool ReviewRadarEnabled { get; set; } = true;
    private bool _reviewRadarCamera;
    private Vector3 _reviewRadarEye, _reviewRadarCenter;
    public void ReviewRadarConfigure(bool enabled, string mode, short station, float[] eye, float[] center)
    {
        ReviewRadarEnabled=enabled; _radarMode=Enum.Parse<RadarMode>(mode);
        _reviewRadarCamera=true; _reviewRadarEye=new(eye[0],eye[1],eye[2]); _reviewRadarCenter=new(center[0],center[1],center[2]);
        _cameraMode=CameraMode.Chase; _autoPilotEngaged=false; _throttle=-1;
        if (_session.World.Stations.TryGetValue(station,out var s))
            CommitTargetForPlayer(new(TargetKind.Station,station,s.Name));
    }
    public void ReviewRadarRendezvous(float[] goal)
    {
#if BROWSER
        FlyToWaypoint(goal[0],goal[1],goal[2]);
#else
        var world=_session.World; var own=world.Ships[world.MyShipId!.Value];
        var buoy=new Allegiance.Core.DataBuoyIGC(goal,own.SectorId,Allegiance.Core.DataBuoyIGC.CBuoyWaypoint,-30000,true);
        world.RegisterCommandBuoy(buoy);
        _session.SendChatBuoy("",Allegiance.Core.Sim.ChatTarget.Individual,own.ShipId,buoy,commandId:Allegiance.Core.Wire.OrderChange.CidGoto);
        EngageAutopilotToward(new(TargetKind.Buoy,buoy.BuoyId,"Radar rendezvous"),"Radar rendezvous");
#endif
    }
    private void ReviewRadarCamera(ref Matrix view, ref Matrix projection, ref Vector3 eye)
    {
        if (!_reviewRadarCamera) return;
        eye=_reviewRadarEye;
        view=Matrix.CreateLookAt(Vector3.Zero,_reviewRadarCenter-eye,Vector3.Up);
        projection=Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50),GraphicsDevice.Viewport.AspectRatio,1,10000);
    }
    public object ReviewRadarInfo()
    {
        var world=_session.World; var own=world.Ships[world.MyShipId!.Value];
#if BROWSER
        var camera=_targetCamera;
#else
        var camera=_frameCamera;
#endif
        var position=RadarAnchor(own.ShipId,RadarFrame.Ships[own.ShipId]);
        return new { utc=DateTimeOffset.UtcNow, own.SectorId, own.StationId,
            ownPosition=new[]{position.X,position.Y,position.Z}, cameraEye=new[]{camera.Eye.X,camera.Eye.Y,camera.Eye.Z},
            view=new[]{camera.View.M11,camera.View.M12,camera.View.M13,camera.View.M21,camera.View.M22,camera.View.M23,camera.View.M31,camera.View.M32,camera.View.M33},
            projection=new[]{camera.Projection.M11,camera.Projection.M22,camera.Projection.M33,camera.Projection.M34,camera.Projection.M43},
            speed=own.Latest?.Velocity.Length(), mode=_radarMode.ToString(), enabled=ReviewRadarEnabled,
            viewport=new { GraphicsDevice.Viewport.Width,GraphicsDevice.Viewport.Height },
            counts=_drawRadarContacts.GroupBy(c=>c.Kind).ToDictionary(g=>g.Key.ToString(),g=>g.Count()),
            contacts=_drawRadarContacts.Select(c=>new { kind=c.Kind.ToString(),c.Name,c.Range,x=c.Position.X,y=c.Position.Y,c.Selected,c.OnScreen,
                c.IsSelf,c.IsEnemy,c.NearestEnemy,c.Fill,c.ScreenRadius,c.DistanceToEdge }).ToArray(),
            stations=world.Stations.Values.Select(s=>new{s.StationId,s.StationTypeId,s.ClusterId,s.SideId,s.Position}).ToArray(),
            rocks=world.Asteroids.Values.Count(r=>r.ClusterId==own.SectorId),
            cost=ReviewRadarCost() };
    }
    private readonly int[] _reviewRadarTimes=new int[10001];
    private long _reviewRadarSamples,_reviewRadarTicks,_reviewRadarAllocated,_reviewRadarMaxAllocated;
    public void ReviewRadarResetCost() { Array.Clear(_reviewRadarTimes); _reviewRadarSamples=_reviewRadarTicks=_reviewRadarAllocated=_reviewRadarMaxAllocated=0; }
    private void ReviewRadarRecord(long ticks,long allocated)
    {
        _reviewRadarSamples++; _reviewRadarTicks+=ticks; _reviewRadarAllocated+=allocated;
        _reviewRadarMaxAllocated=Math.Max(_reviewRadarMaxAllocated,allocated);
        int micros=(int)(ticks*1_000_000/System.Diagnostics.Stopwatch.Frequency);
        _reviewRadarTimes[Math.Min(micros,_reviewRadarTimes.Length-1)]++;
    }
    private object ReviewRadarCost()
    {
        long cumulative=0; int p95=0;
        for(int i=0;i<_reviewRadarTimes.Length;i++) { cumulative+=_reviewRadarTimes[i]; if(cumulative>=_reviewRadarSamples*.95) {p95=i;break;} }
        return new { frames=_reviewRadarSamples,meanMs=_reviewRadarSamples==0?0:1000d*_reviewRadarTicks/System.Diagnostics.Stopwatch.Frequency/_reviewRadarSamples,
            p95Ms=p95/1000d,allocatedBytes=_reviewRadarAllocated,maxAllocatedBytes=_reviewRadarMaxAllocated };
    }
}
