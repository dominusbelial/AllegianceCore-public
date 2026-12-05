// P1130 scratch-only overlay. Uses real selections, handlers and wire sends.
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    public bool ReviewCommandsEnabled { get; set; } = true;
    private long _reviewModelsBytes, _reviewModelsMaxBytes, _reviewModelsSamples;
    private void ReviewModelsRecord(long bytes)
    { _reviewModelsBytes += bytes; _reviewModelsMaxBytes = Math.Max(_reviewModelsMaxBytes, bytes); _reviewModelsSamples++; }
    private HudModel? _reviewCommandsModel;
    private readonly int[] _reviewCommandsTimes = new int[10001];
    private long _reviewCommandsFrames,_reviewCommandsTicks,_reviewCommandsBytes,_reviewCommandsMaxBytes;
    private long _reviewCommandViewBytes,_reviewCommandViewMaxBytes,_reviewCommandViewFrames,_reviewCommandViewTicks;
    private void ReviewCommandViewRecord(long ticks,long bytes)
    { _reviewCommandViewFrames++; _reviewCommandViewTicks+=ticks; _reviewCommandViewBytes+=bytes; _reviewCommandViewMaxBytes=Math.Max(_reviewCommandViewMaxBytes,bytes); }
    private long _reviewCommandChromeBytes,_reviewCommandChromeMaxBytes,_reviewCommandChromeFrames,_reviewCommandChromeTicks;
    private void ReviewCommandChromeRecord(long ticks,long bytes)
    { _reviewCommandChromeFrames++; _reviewCommandChromeTicks+=ticks; _reviewCommandChromeBytes+=bytes; _reviewCommandChromeMaxBytes=Math.Max(_reviewCommandChromeMaxBytes,bytes); }
    public void ReviewCommandsResetCost()
    { _reviewModelsBytes=_reviewModelsMaxBytes=_reviewModelsSamples=0; _reviewCommandChromeBytes=_reviewCommandChromeMaxBytes=_reviewCommandChromeFrames=_reviewCommandChromeTicks=0; _reviewCommandViewBytes=_reviewCommandViewMaxBytes=_reviewCommandViewFrames=_reviewCommandViewTicks=0; Array.Clear(_reviewCommandsTimes); _reviewCommandsFrames=_reviewCommandsTicks=_reviewCommandsBytes=_reviewCommandsMaxBytes=0; }
    private void ReviewCommandsRecord(long ticks,long bytes)
    {
        _reviewCommandsFrames++;_reviewCommandsTicks+=ticks;_reviewCommandsBytes+=bytes;_reviewCommandsMaxBytes=Math.Max(_reviewCommandsMaxBytes,bytes);
        _reviewCommandsTimes[Math.Min(_reviewCommandsTimes.Length-1,(int)(ticks*1000000/System.Diagnostics.Stopwatch.Frequency))]++;
    }
    public void ReviewCommandsSend(short recipient,short station)
    {
        _session.SendChat("",Allegiance.Core.Sim.ChatTarget.Individual,recipient,
            commandId:OrderChange.CidDefend,objectModel:true,oidTarget:station,otTarget:(short)IgcObjectType.Station);
    }
    public void ReviewCommandsKey(string action)
    {
        var map=KeyBindingStore.Instance.Map;var binding=map.BindingOf(action);
        var keys=new List<Keys>{binding.Key};
        if(binding.Modifiers.HasFlag(InputModifiers.Shift))keys.Add(Keys.LeftShift);
        if(binding.Modifiers.HasFlag(InputModifiers.Control))keys.Add(Keys.LeftControl);
        if(binding.Modifiers.HasFlag(InputModifiers.Alt))keys.Add(Keys.LeftAlt);
        void Dispatch(KeyboardState state) { HandleCommandKeys(state,false,0);HandleCommandActionKeys(state,false);HandleFlightCommandKeys(state);HandleLeaderCommandKey(state); }
        Dispatch(new(keys.ToArray()));Dispatch(default);
    }
    public void ReviewCommandView(string action, float[] focus)
    {
        _reviewRadarCamera = false;
        if (action.Length > 0) ReviewCommandsKey(action);
        if (_cameraMode == CameraMode.Command)
        { _commandCamera.Center(new(focus[0],focus[1],focus[2]),0); _commandCamera.ZoomWheel(-100); _commandCentered = true; }
#if !BROWSER
        _proofMouse = null;
        _camSmoothInit = false;
#endif
    }
    public void ReviewCommandPointer(int x1,int y1,int x2,int y2,bool right)
    {
        HandlePointerPickClick(new(x1,y1,0,right?ButtonState.Released:ButtonState.Pressed,ButtonState.Released,
            right?ButtonState.Pressed:ButtonState.Released,ButtonState.Released,ButtonState.Released),!right,right);
        HandlePointerPickClick(new(x2,y2,0,ButtonState.Released,ButtonState.Released,ButtonState.Released,ButtonState.Released,ButtonState.Released),false,false);
    }
    public void ReviewCommandsSelect(short id)
    {
        if(id<0) { _commandee=null;_commandGroup.Clear();return; }
        // Same flight cycle, no fabricated recipient.
        for(int i=0;i<=_session.World.Ships.Count;i++)
        { if(_commandee?.Id==id && _commandGroup.Count==0)return;SelectCommandee(cycle:true); }
        throw new InvalidOperationException("Commandee not reachable in actual flight candidates: "+id);
    }
#if BROWSER
    public void ReviewCommandsMapSector(short sector) => SelectMapSector(sector);
#endif
    public void ReviewCommandsRipcord(short sector) => _session.SendRipcordRequest(sector);
    public object ReviewCommandsInfo()
    {
        var world=_session.World;var own=world.Ships[world.MyShipId!.Value];var model=_reviewCommandsModel;
        object? models = null;
#if BROWSER
        models = new { rocks = _sceneRocks.Count, ships = _battleScene?.Ships.Count ?? 0, meshes = DrawnMeshes,
            standIns = DrawnStandIns, pending = _hullUploads?.PendingCount ?? 0, art = SectorArtMetrics };
#endif
        long cumulative=0;int p95=0;
        for(int i=0;i<_reviewCommandsTimes.Length;i++){cumulative+=_reviewCommandsTimes[i];if(cumulative>=_reviewCommandsFrames*.95){p95=i;break;}}
        return new {utc=DateTimeOffset.UtcNow,own.ShipId,own.SectorId,own.StationId,own.ParentId,own.BoardTurretId,
            ripcordStationType=_shopCatalog!.StationTypes!.Values.First(s=>s.HasCapability(DataStationTypeIGC.SabmRipcord)).StationTypeId,
            queued=world.MyQueuedCommand,accepted=world.MyAcceptedCommand,current=world.MyCurrentCommand,
            commandee=_commandee is {} c?new {c.Id,c.Name}:null,
            renderSector=RenderSector(own.SectorId),viewedCluster=world.ViewedClusterId,
            cameraMode=_cameraMode.ToString(), commandView=CommandCameraActive,topDown=_commandCamera.TopDown,
            focus=new[]{_commandCamera.Focus.X,_commandCamera.Focus.Y,_commandCamera.Focus.Z},distance=_commandCamera.Distance,
            group=_commandGroup.Select(g=>g.Id).ToArray(), lines=model?.Context.CommandLines,
            pane=model?.Context.CommandPaneSlide, wing=_commandWing, column=_commandRecipientColumn,verb=_commandVerb,
            arrows=model?.Context.OrderArrows,leader=model?.Context.LeaderCommand,
            ripcord=model?.Context.Ripcord,turret=model?.Context.Turret,label=model?.Context.Commandee,
            world.RipcordActive,world.IsTeamLeader,
            ships=world.Ships.Values.Select(s=>new{s.ShipId,s.CharacterName,s.SideId,s.SectorId,s.StationId,s.ParentId,s.HullId,
                s.AcceptedCommandId,s.AcceptedTargetType,s.AcceptedTargetId,position=s.Latest is {} pose?new[]{pose.Position.X,pose.Position.Y,pose.Position.Z}:null,drone=s.Player?.DtidDrone}).ToArray(),
            radar=ReviewRadarInfo(), models,
            modelsCost=new {samples=_reviewModelsSamples,allocatedBytes=_reviewModelsBytes,maxAllocatedBytes=_reviewModelsMaxBytes},
            chromeCost=new {frames=_reviewCommandChromeFrames,allocatedBytes=_reviewCommandChromeBytes,maxAllocatedBytes=_reviewCommandChromeMaxBytes,
                meanMs=_reviewCommandChromeFrames==0?0:1000d*_reviewCommandChromeTicks/System.Diagnostics.Stopwatch.Frequency/_reviewCommandChromeFrames},
            viewCost=new {frames=_reviewCommandViewFrames,allocatedBytes=_reviewCommandViewBytes,maxAllocatedBytes=_reviewCommandViewMaxBytes,
                meanMs=_reviewCommandViewFrames==0?0:1000d*_reviewCommandViewTicks/System.Diagnostics.Stopwatch.Frequency/_reviewCommandViewFrames},
            cost=new{frames=_reviewCommandsFrames,meanMs=_reviewCommandsFrames==0?0:1000d*_reviewCommandsTicks/System.Diagnostics.Stopwatch.Frequency/_reviewCommandsFrames,
                p95Ms=p95/1000d,allocatedBytes=_reviewCommandsBytes,maxAllocatedBytes=_reviewCommandsMaxBytes}};
    }
}
