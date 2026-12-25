using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;
namespace Allegiance.TestInfra;

public sealed class P1129HudFrameFixture : IDisposable
{
    public P1125TargetFixture Target { get; }
    public P1124HudInfoFixture Head => Target.Head;
    public ClientWorld World => Head.World;
    public ShipEntity Own => Head.Own;
    public delegate HudFrame CaptureFrame(ClientWorld world, ShipEntity ship, ServerShipUpdate update,
        IReadOnlyList<WeaponStatusRow> weapons, bool flashing, float warpFlash);
    public readonly CaptureFrame Capture;
    public readonly Action<Matrix, Matrix, Vector3> Objectives;
    public readonly Action<IReadOnlyList<HitSoundEntity>, short?, short?> Hits;
    public P1129HudFrameFixture(string scenario = "flying", string style = "Classic", int width = 1920)
    {
        Target = new(width, width == 1920 ? 1080 : 480, "Chase", style);
        Target.SeedCommandTargets();
        // Uninitialized Game1 ownership, as with the existing C1-C3 fixtures.
        foreach (string name in new[] { "_lastBaseViews", "_lastBaseText", "_lastBaseRoutes", "_lastBaseWarps", "_lastBaseWaypoints", "_lastBasePodNavigation", "_bombWarning" })
        {
            var field = typeof(Game1).GetField(name, P1124HudInfoFixture.Hidden)!;
            field.SetValue(Head.Game, Activator.CreateInstance(field.FieldType));
        }
        Head.Set("_lastBaseHud", Array.Empty<LastBaseHudView>());
        if (typeof(Game1).GetField("_ownShipPrediction", P1124HudInfoFixture.Hidden) is not null)
            Head.Set("_ownShipPrediction", true);
        Head.Set("_throttle", .3f);
        if (scenario is "pod" or "pod-route")
            World.Apply(new ShipStatusMessage { ShipId = 10, HullId = 5, SectorId = 1, StationId = -1, State = ShipStatusMessage.StateFlying });
        if (scenario is "docked" or "ghost-docked")
            World.Apply(new ShipStatusMessage { ShipId = 10, HullId = 1, SectorId = 1, StationId = 20, State = ShipStatusMessage.StateDocked });
        if (scenario is "dead" or "ghost" or "ghost-docked")
        {
            World.Apply(new KillShip { ShipId = 10, BDeathCredit = true, BKillCredit = true, IdCredit = 12, TypeCredit = (short)IgcObjectType.Ship });
            if (scenario.StartsWith("ghost", StringComparison.Ordinal))
                World.Apply(new PlayerInfo { ShipId = 10, ISide = 0, CharacterName = "Pilot", NDeaths = 4 });
        }
        World.Apply(new SingleShipUpdate { OidTarget = 10, Ship = ServerShipUpdate.FromValues(10, ShipControlState.CoastButton | ShipControlState.CloakActive | ShipControlState.AllWeapons,
            default, 2000,
            SimVec.Zero, Orientation.Identity, new(3,4,0), [0,0,0], .7f,.8f,.9f,.5f,.6f,0,.4f) });
        if (scenario == "mouse")
        {
            var mouse=new MouseFlightController(); mouse.Update(40,-20);
            Head.Set("_mouseFlight",mouse); Head.Set("_mouseFlightEnabled",true);
        }
        if (scenario is "status" or "artifact" or "boarded")
        {
            Head.Set("_autoPilotEngaged",true);
            var controls=new ControlData(.4f,-.2f,0,.6f);
            if (typeof(Game1).GetField("_lastSentControls",P1124HudInfoFixture.Hidden) is not null) Head.Set("_lastSentControls",controls);
            var sim=Head.Get("_ownSim")!;
            sim.GetType().GetProperty("Controls")!.SetValue(sim,controls);
            short parent=-1;
            if (scenario=="boarded")
            { Target.AddShip(11,2,0,SimVec.Zero,new(0,0,9)); parent=11; }
            World.Apply(new ShipStatusMessage { ShipId=10,HullId=1,SectorId=1,StationId=-1,ParentId=parent,
                Detected=true,State=parent>=0?ShipStatusMessage.StateTurret:ShipStatusMessage.StateFlying });
            World.Apply(new GainFlag {ShipidRecipient=parent>=0?parent:(short)10,SideidFlag=scenario=="artifact"?(short)-2:(short)1});
        }
        World.Apply(new OwnShipCloakUpdate { Cloaking = .25f });
        if (scenario is "last-base" or "route" or "pod-route") World.Apply(new LastBaseNotice { FinaleSecondsRemaining = 89,
            Targets = [new(0, 20, 1, 0, 0, -100, "Home"), new(1, 21, (short)(scenario is "route" or "pod-route" ? 2 : 1), 0, 0, -500, "Garrison")] });
        Capture = Head.Bind<CaptureFrame>("CaptureHudFrame");
        Objectives = Head.Bind<Action<Matrix,Matrix,Vector3>>("ComputeLastBaseHud");
        Hits = Head.Bind<Action<IReadOnlyList<HitSoundEntity>,short?,short?>>("CaptureHudHitConfirmation");
        if (scenario == "pod-route") Target.Select("Station",21,"Garrison");
        if (scenario == "hit") Hit(10,12,1);
    }
    public void Hit(short source, short target, short sector)
    {
        World.Apply(new ProjectileHullHit { SourceId=source, TargetId=target, ClusterId=sector, Radius=1 });
        Hits(World.TakeHitSoundEvents(), World.MyShipId, Own.SectorId);
    }
    public HudFrame Frame() => Capture(World, Own, Own.Latest!, Array.Empty<WeaponStatusRow>(), false, 0);
    public HudModel Model(bool command = false)
    {
        Objectives(Target.View, Target.Projection, Target.Eye);
        object life = Head.Call("CaptureHudLife",World,Own,false)!;
        bool Life(string name) => (bool)life.GetType().GetProperty(name)!.GetValue(life)!;
        return HudModelAdapter.Create(Frame(), command ? CameraMode.Command : CameraMode.Chase,
            docked: Life("Docked"), dead: Life("Dead"), ghost: Life("Ghost"), commandView: command,
            lastBaseObjectives: (IReadOnlyList<LastBaseHudView>)Head.Get("_lastBaseHud")!,
            hitConfirmation: (double)Head.Get("_nowSeconds")! < (double)Head.Get("_hudHitUntil")!,
            podReturnInstruction: (string)Head.Call("PodReturnInstruction")!);
    }
    public void Dispose() => Target.Dispose();
    public static string Export(string scenario, string style, int width)
    {
        using var f = new P1129HudFrameFixture(scenario,style,width);
        var model = f.Model(scenario == "command");
        return JsonSerializer.Serialize(new { frame = f.Frame(), model.FlightVisible, model.InstrumentsVisible,
            model.PodVisible, model.DeathVisible, model.Context.Docked, model.Context.Dead, model.Context.Ghost,
            model.Context.CommandView, model.Context.HitConfirmation, model.Context.PodReturnInstruction,
            objectives = model.Context.LastBaseObjectives.Select(o => new { o.Text, o.BearingLabel,
                bracket = o.Bracket is { } b ? new { b.CharacterName, b.IsEnemy, x=b.Center.X,y=b.Center.Y } : null,
                bearing = o.Bearing is { } v ? new[] {v.X,v.Y} : null }) });
    }
}
