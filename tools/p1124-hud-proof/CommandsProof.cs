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
    private HudModel? _reviewCommandsModel;
    private readonly int[] _reviewCommandsTimes = new int[10001];
    private long _reviewCommandsFrames,_reviewCommandsTicks,_reviewCommandsBytes,_reviewCommandsMaxBytes;
    public void ReviewCommandsResetCost()
    { Array.Clear(_reviewCommandsTimes); _reviewCommandsFrames=_reviewCommandsTicks=_reviewCommandsBytes=_reviewCommandsMaxBytes=0; }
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
        void Dispatch(KeyboardState state) { HandleCommandActionKeys(state,false);HandleFlightCommandKeys(state);HandleLeaderCommandKey(state); }
        Dispatch(new(keys.ToArray()));Dispatch(default);
    }
    public void ReviewCommandsSelect(short id)
    {
        if(id<0) { _commandee=null;_commandGroup.Clear();return; }
        // Same flight cycle, no fabricated recipient.
        for(int i=0;i<=_session.World.Ships.Count;i++)
        { if(_commandee?.Id==id)return;SelectCommandee(cycle:true); }
        throw new InvalidOperationException("Commandee not reachable in actual flight candidates: "+id);
    }
#if BROWSER
    public void ReviewCommandsMapSector(short sector) => SelectMapSector(sector);
#endif
    public void ReviewCommandsRipcord(short sector) => _session.SendRipcordRequest(sector);
    public object ReviewCommandsInfo()
    {
        var world=_session.World;var own=world.Ships[world.MyShipId!.Value];var model=_reviewCommandsModel;
        long cumulative=0;int p95=0;
        for(int i=0;i<_reviewCommandsTimes.Length;i++){cumulative+=_reviewCommandsTimes[i];if(cumulative>=_reviewCommandsFrames*.95){p95=i;break;}}
        return new {utc=DateTimeOffset.UtcNow,own.ShipId,own.SectorId,own.StationId,own.ParentId,own.BoardTurretId,
            ripcordStationType=_shopCatalog!.StationTypes!.Values.First(s=>s.HasCapability(DataStationTypeIGC.SabmRipcord)).StationTypeId,
            queued=world.MyQueuedCommand,accepted=world.MyAcceptedCommand,current=world.MyCurrentCommand,
            commandee=_commandee is {} c?new {c.Id,c.Name}:null,
            arrows=model?.Context.OrderArrows,leader=model?.Context.LeaderCommand,
            ripcord=model?.Context.Ripcord,turret=model?.Context.Turret,label=model?.Context.Commandee,
            world.RipcordActive,world.IsTeamLeader,
            ships=world.Ships.Values.Select(s=>new{s.ShipId,s.CharacterName,s.SideId,s.SectorId,s.StationId,s.ParentId,s.HullId,
                s.AcceptedCommandId,s.AcceptedTargetType,s.AcceptedTargetId,drone=s.Player?.DtidDrone}).ToArray(),
            radar=ReviewRadarInfo(),
            cost=new{frames=_reviewCommandsFrames,meanMs=_reviewCommandsFrames==0?0:1000d*_reviewCommandsTicks/System.Diagnostics.Stopwatch.Frequency/_reviewCommandsFrames,
                p95Ms=p95/1000d,allocatedBytes=_reviewCommandsBytes,maxAllocatedBytes=_reviewCommandsMaxBytes}};
    }
}
