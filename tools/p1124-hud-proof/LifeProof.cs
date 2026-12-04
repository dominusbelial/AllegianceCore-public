// P1129 scratch-only overlay. Receipts describe the actual model just drawn.
using Allegiance.ClientCore.MonoGame.Rendering;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    public bool ReviewC4Enabled { get; set; } = true;
    private HudModel? _reviewC4Model;
    private readonly int[] _reviewC4Times = new int[10001];
    private long _reviewC4Frames, _reviewC4Ticks, _reviewC4Bytes, _reviewC4MaxBytes;
    public void ReviewC4ResetCost()
    { Array.Clear(_reviewC4Times); _reviewC4Frames = _reviewC4Ticks = _reviewC4Bytes = _reviewC4MaxBytes = 0; }
    private void ReviewC4Record(long ticks, long bytes)
    {
        _reviewC4Frames++; _reviewC4Ticks += ticks; _reviewC4Bytes += bytes; _reviewC4MaxBytes = Math.Max(_reviewC4MaxBytes, bytes);
        _reviewC4Times[Math.Min(_reviewC4Times.Length-1,(int)(ticks*1000000/System.Diagnostics.Stopwatch.Frequency))]++;
    }
    public object ReviewC4Info()
    {
        var world = _session.World; var own = world.Ships[world.MyShipId!.Value];
        var model = _reviewC4Model;
#if BROWSER
        bool hudRendered=own.StationId<0 || world.OwnIsGhost;
        if (!hudRendered) model=null;
        string screen=own.StationId<0?"Flight":"Hangar";
#else
        bool hudRendered=true;
        string screen=CommandCameraActive?"Command":own.StationId<0?"Flight":"Hangar";
#endif
        long cumulative = 0; int p95 = 0;
        for(int i=0;i<_reviewC4Times.Length;i++) { cumulative+=_reviewC4Times[i]; if(cumulative>=_reviewC4Frames*.95) { p95=i;break; } }
        return new { utc=DateTimeOffset.UtcNow, own.ShipId, own.SectorId, own.StationId, own.IsDead,
            ghost=world.OwnIsGhost, world.MissionLives, hudRendered, screen, docked=own.StationId>=0, dead=own.IsDead, commandView=CommandCameraActive, frame=model?.Telemetry,
            flight=model?.FlightVisible, instruments=model?.InstrumentsVisible, pod=model?.PodVisible, death=model?.DeathVisible,
            drawnDeath=hudRendered && model?.DeathVisible==true,
            hit=model?.Context.HitConfirmation, instruction=model?.Context.PodReturnInstruction,
            objectives=model?.Context.LastBaseObjectives.Select(o=>new {o.Text,o.BearingLabel,bracket=o.Bracket?.CharacterName,bearing=o.Bearing is not null}).ToArray(),
            radar=own.StationId < 0 ? ReviewRadarInfo() : null,
            cost=new {frames=_reviewC4Frames,meanMs=_reviewC4Frames==0?0:1000d*_reviewC4Ticks/System.Diagnostics.Stopwatch.Frequency/_reviewC4Frames,
                p95Ms=p95/1000d,allocatedBytes=_reviewC4Bytes,maxAllocatedBytes=_reviewC4MaxBytes} };
    }
}
