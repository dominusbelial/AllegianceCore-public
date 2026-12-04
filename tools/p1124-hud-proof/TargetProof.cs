// P1125 scratch overlay, included only by prepare.py --slice C2.
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.Flight;
using Microsoft.Xna.Framework;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private string _reviewTargetScene = "ship";
    private Allegiance.Core.Collision.Vector3? _reviewVelocityGoal;
    public bool ReviewPreviewEnabled { get; set; } = true;
    public void ReviewC2Target(string kind, short id, string scenario)
    {
        _autoPilotEngaged = false;
#if BROWSER
        _browserRadarMode = RadarMode.Default;
#else
        _radarMode = RadarMode.Default;
#endif
        if (scenario is "velocity" or "cockpit-velocity" && _reviewTargetScene is not ("velocity" or "cockpit-velocity")
            && TryOwnPose(out var velocityPosition, out var velocityOrientation, out _))
            _reviewVelocityGoal = velocityPosition + velocityOrientation.GetRight() * 5000 + velocityOrientation.GetUp() * 2000;
        _reviewTargetScene = scenario;
        _cameraMode = scenario is "lock" or "cockpit-velocity" ? CameraMode.Cockpit : CameraMode.Chase;
        CommitTargetForPlayer(new(Enum.Parse<TargetKind>(kind), id,
            kind == "Ship" ? _session.World.Ships[id].CharacterName : _session.World.Stations[id].Name));
    }
    private void ReviewC2Camera(ref Matrix view, ref Matrix projection, ref Vector3 eye)
    {
        if (_autoTarget is not { } target || !ResolveTargetPosition(target, out var position)) return;
        if (_reviewTargetScene is "velocity" or "cockpit-velocity" or "lock") return; // actual pilot camera/aim
        var center = PoseConverter.ToXna(position);
        float radius = TargetRadius(ObjectTypeFor(target.Kind) ?? IgcObjectType.Ship, target.Id);
        float distance = _reviewTargetScene == "crowd" ? 2200 : MathF.Max(180, radius * 5);
        eye = center + new Vector3(0, distance * .25f, distance);
        var direction = _reviewTargetScene == "offscreen" ? Vector3.UnitX : center - eye;
        view = Matrix.CreateLookAt(Vector3.Zero, direction, Vector3.Up);
    }
    private ControlData ReviewC2Controls(ControlData original)
    {
        if (_reviewTargetScene is "velocity" or "cockpit-velocity" && _reviewVelocityGoal is { } goal
            && TryOwnPose(out var velocityPosition, out var velocityOrientation, out var velocityValue))
        {
            var away = AutopilotSteering.SteerToward(velocityPosition, velocityOrientation, goal, velocityValue);
            return away with { Throttle = Math.Min(away.Throttle, .2f) };
        }
        if (_reviewTargetScene != "lock" || _autoTarget is not { } target || !TryOwnPose(out var pos, out var orient, out var velocity)
            || !ResolveTargetPosition(target, out var destination)) return original;
        return AutopilotSteering.SteerToward(pos, orient, destination, velocity);
    }
    // Human faction's terminal stealth fighter grants native lead (the scout does not).
    public const short ReviewC2Hull = 17;
    public static IReadOnlyList<ExpandedPartData> ReviewC2BuildFit(ShopCatalog catalog, short hullId)
    {
        var hull = catalog.Hulls.Single(h => h.HullId == hullId);
        var parts = new List<ExpandedPartData>();
        foreach (var equipment in new[] { EquipmentType.Weapon, EquipmentType.Shield, EquipmentType.Afterburner, EquipmentType.Cloak })
        {
            var choices = catalog.Parts.Where(p => p.EquipmentType == equipment && p.SuccessorPartId < 0 && hull.CanMountPart(p, 0))
                .OrderByDescending(p => p.Price).ThenBy(p => p.PartId).ToArray();
            if (choices.Length > 0) parts.Add(new(choices[0].PartId, equipment == EquipmentType.Weapon ? short.MaxValue : (short)1, 0, 255));
        }
        var launcher = catalog.Launchers!.Where(l => l.Kind == LauncherKind.Missile && l.Part.SuccessorPartId < 0 && hull.CanMountPart(l.Part, 0)
            && l.Part.Type is DataPartTypeIGC.MissileLauncher ml && catalog.MissileTypes![ml.ExpendableTypeId].LockTime > 0)
            .OrderByDescending(l => catalog.MissileTypes![((DataPartTypeIGC.MissileLauncher)l.Part.Type).ExpendableTypeId].LockAngle).First();
        parts.Add(new(launcher.Part.PartId, launcher.Ammo, 0, 255));
        return parts;
    }
    public object ReviewC2Fit()
    {
        var own = _session.World.Ships[(_session.World.MyShipId ?? _session.World.JoinedShipId)!.Value];
        var parts = ReviewC2BuildFit(_shopCatalog!, ReviewC2Hull);
        _session.ResetBuyLoadoutAcks(); _session.SendBuyLoadout(ReviewC2Hull, false, parts);
        return new { hullId = ReviewC2Hull, parts };
    }
#if BROWSER
    private readonly int[] _reviewPreviewTimes = new int[10001], _reviewPreviewBytes = new int[8193];
    private long _reviewPreviewCount, _reviewPreviewTicks, _reviewPreviewAllocated, _reviewPreviewDrawn;
    public void ReviewC2ResetCost() { Array.Clear(_reviewPreviewTimes); Array.Clear(_reviewPreviewBytes);
        _reviewPreviewCount = _reviewPreviewTicks = _reviewPreviewAllocated = _reviewPreviewDrawn = 0; ReviewC2GpuProfile.Reset(); }
    private void ReviewC2RecordPreview(long ticks, long allocated)
    {
        _reviewPreviewCount++; _reviewPreviewTicks += ticks; _reviewPreviewAllocated += allocated;
        if (_classicFlightHud?.TargetModelPreview is not null) _reviewPreviewDrawn++;
        int micros = (int)(ticks * 1_000_000 / System.Diagnostics.Stopwatch.Frequency);
        _reviewPreviewTimes[Math.Min(micros, _reviewPreviewTimes.Length-1)]++;
        _reviewPreviewBytes[(int)Math.Min(allocated / 16, _reviewPreviewBytes.Length-1)]++;
    }
    private object ReviewC2PreviewCost()
    {
        int Percentile(int[] bins, double fraction) { long n=0, goal=(long)Math.Ceiling(_reviewPreviewCount*fraction);
            for(int i=0;i<bins.Length;i++) {n+=bins[i];if(n>=goal)return i;}return 0; }
        return new { frames=_reviewPreviewCount, drawn=_reviewPreviewDrawn, stages=ReviewC2GpuProfile.Snapshot(_reviewPreviewCount),
            meanMs=_reviewPreviewCount==0?0:1000d*_reviewPreviewTicks/System.Diagnostics.Stopwatch.Frequency/_reviewPreviewCount,
            p50Ms=Percentile(_reviewPreviewTimes,.5)/1000d, p95Ms=Percentile(_reviewPreviewTimes,.95)/1000d,
            allocatedMean=_reviewPreviewCount==0?0:(double)_reviewPreviewAllocated/_reviewPreviewCount,
            allocatedP50=16*Percentile(_reviewPreviewBytes,.5), allocatedP95=16*Percentile(_reviewPreviewBytes,.95) };
    }
#endif
    public object ReviewC2Info()
    {
#if BROWSER
        var (view, projection, eye) = _targetCamera;
        bool preview = _classicFlightHud?.TargetModelPreview is not null;
#else
        var (view, projection, eye) = _frameCamera;
        bool preview = _hudTargetModelPreview is not null;
#endif
        var world = _session.World; var own = world.Ships[world.MyShipId!.Value];
        ComputeLeadIndicators(view, projection, eye, out var lead, out var aim);
        return new { utc = DateTimeOffset.UtcNow, own.SectorId, own.StationId, own.ShipId,
            target = _autoTarget, pane = ComputeTargetPane(), bracket = ComputeTargetSelectionBracket(view,projection,eye),
            bearing = ComputeTargetBearing(view,projection,eye), lockBracket = ComputeLockBracket(view,projection,eye), lead, aim,
            velocity = ComputeVelocityMarker(view,projection), reference = ComputeFlightReference(),
            preview,
#if BROWSER
            previewCost = ReviewC2PreviewCost(),
#endif
            missileTrack = world.MissileTrack, lockState = world.MissileLock, parts = own.Loadout, buyAcks = _session.BuyLoadoutAcks,
            stations = world.Stations.Values.Select(s => new { s.StationId, s.Name, s.ClusterId, s.SideId }).ToArray(), scene = _reviewTargetScene,
            viewport = new { GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height } };
    }
}

internal static class ReviewC2GpuProfile
{
    public static long Capture, Begin, Draw, End;
    public static void Reset() => Capture = Begin = Draw = End = 0;
    public static object Snapshot(long frames) => new { captureMean=frames==0?0:(double)Capture/frames,
        beginMean=frames==0?0:(double)Begin/frames, drawMean=frames==0?0:(double)Draw/frames, endMean=frames==0?0:(double)End/frames };
}
