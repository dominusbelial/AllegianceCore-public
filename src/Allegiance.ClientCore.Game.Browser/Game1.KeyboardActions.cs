using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private double _browserLastMissile = double.NegativeInfinity;
    public object KeyboardMetrics => new
    {
        keyHelpOpen = KeyHelpOpen, keyHelpTopic = _browserHelpManual?.CurrentTopic,
        bindings = KeyBindingStore.Instance.Map.Definitions.Select(d => new { action = d.Name, key = KeyBindingStore.Instance.Map.LabelOf(d.Name) }).ToArray(),
        targetId = _autoTarget?.Id, targetType = _autoTarget?.Kind.ToString(), targetName = _autoTarget?.Name,
        speed = _ownSim.Velocity.Length(), forward = _ownSim.Orientation.GetForward(), up = _ownSim.Orientation.GetUp(),
        cargoMount = _browserCargoMount, inventoryPartId = _browserInventoryPart?.PartId, inventoryMount = _browserInventoryPart?.MountId,
        roll = _ownSim.Controls.Roll, radarMode = _radarMode.ToString(),
    };

    private void ApplyBrowserKeyboardActions(KeyboardState keys, ShipEntity own)
    {
        bool Edge(string action) => ActionDown(keys, action) && !ActionDown(_lastFlightKeys, action);
        var world = _session.World;
        HandleRemainderTargetKeys(keys, false);
        HandleP623TargetingKeys(keys, false);
        HandleSimpleTargetingKeys(keys);
        if (Edge("ToggleAutopilot"))
        {
            if (_autoPilotEngaged) _autoPilotEngaged = false;
            else
            {
                if (_autoTarget is null)
                {
                    if (PickNearestTarget(_ownSim.Position, _ownSim.Orientation) is { } picked) CommitTargetForPlayer(picked);
                }
                if (_autoTarget is { } target) EngageAutopilotToward(target, "Autopilot to " + target.Name);
            }
        }
        // Native GetThrottle (WinTrek.cpp:10966-10974); use the same shared conversion as desktop.
        // P1146 A-01c — LEVEL: native sets bThrottleChange every frame this held key
        // has a current target (:10881 newButton6, :10966-10975), even when the
        // matched value equals the axis value already held.
        if (ActionDown(keys, "MatchSpeed") && _autoTarget is { } selected && _ownSim.HaveHull && _ownSim.MaxSpeed > 0)
        {
            float speed = selected.Kind == TargetKind.Ship && world.Ships.TryGetValue(selected.Id, out var ship) && ship.Latest is { } pose ? pose.Velocity.Length() : 0;
            _throttle = FlightInput.MatchSpeedThrottle(speed, _ownSim.MaxSpeed.Value);
            _throttleWriters |= FlightInput.ThrottleWriter.MatchSpeed;
        }
        // The WRITE stays press-edge (P445); the disengage flag is native's LEVEL
        // (IsTrekKeyDown, :10939-10961) — `keys` is the focus-gated sample.
        if (Edge("Throttle33")) _throttle = -.3f;
        if (Edge("Throttle66")) _throttle = .3f;
        if (ActionDown(keys, "Throttle33") || ActionDown(keys, "Throttle66"))
            _throttleWriters |= FlightInput.ThrottleWriter.Preset;
        if (ActionDown(keys, "FireMissile") && _nowSeconds - _browserLastMissile >= .25 && world.MissileLock.IsReady)
        { _session.SendFireMissile(); _browserLastMissile = _nowSeconds; }
        if (!ActionDown(keys, "FireMissile")) _browserLastMissile = _nowSeconds - .25;
        if (CameraKeyTransition(_cameraMode, CameraMode.Chase, ActionDown(keys, "ViewChase"),
            ref _browserViewChaseWasDown, false, own.StationId >= 0) is { } camera)
        {
            Watch.Stop(); _cameraMode = camera; _consolePanes = default;
        }
        HandleRadarKey(keys, false);
        if (Edge("CycleView") || Edge("ViewExternal")) ToggleContactView();
        if (Edge("CycleHudSkin")) _hudSettings.Style = _hudSettings.Style == HudStyle.Classic ? HudStyle.Modern : HudStyle.Classic;
        if (Edge("ScreenShot")) DownloadScreenshot?.Invoke();
    }

}
