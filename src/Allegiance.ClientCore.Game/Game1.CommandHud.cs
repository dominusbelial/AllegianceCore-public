using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
using NumericsVec2 = System.Numerics.Vector2;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private readonly record struct FlightCommandHudInputs(HudOrderArrows? Arrows, LeaderBotCommand? Leader,
        string? Ripcord, string? Commandee, bool Turret);
    private FlightCommandHudInputs CaptureFlightCommands(Matrix view, Matrix projection, Vector3 eye)
    {
        _leaderBotCommand = ResolveLeaderBotCommand(_session.World);
        return new(ComputeOrderArrows(view, projection, eye), _leaderBotCommand,
            RipcordStatusLabel(), CommandeeLabel(), IsTurretGunner());
    }
    private AutopilotTarget? _commandLabelTarget;
    private string? _commandLabel;
    private int _ripcordLabelSecond = int.MinValue;
    private string? _ripcordLabel;
    /// <summary>P425 — the HUD commandee readout label, or null when the pilot is
    /// not currently commanding anyone (nothing to draw). Names the same-side
    /// ship/drone selected as <see cref="_commandee"/> plus the issue-order key,
    /// so the pilot always sees who they are about to order and how to send it.
    /// Pure string formatting of the already-selected commandee (no world read —
    /// the selection is authoritative client state).</summary>
    private string? CommandeeLabel()
    {
        if (_commandee is not { } cmd) return null;
        if (_commandLabelTarget != cmd)
        {
            _commandLabelTarget = cmd;
            _commandLabel = $"CMD {cmd.Name} (#{cmd.Id})  [Insert]";
        }
        return _commandLabel;
    }

    /// <summary>P414/HUD-9 — the native ripcord countdown label, "Ripcord in: n",
    /// resolved from the live world ripcord state under the gate lock. Native
    /// <c>GetRipcordTimeLeft</c> adds 0.5 s and <c>NumberString</c> adds another
    /// 0.5 s before truncating (consoledata.cpp:521-532; modeler.cpp:2008), so
    /// the displayed whole second is <c>(int)(left + 1.0)</c>. Null when no
    /// ripcord is active.
    /// P781 — the label disappears once the countdown reaches 0 (native's
    /// <c>m_dtRipcordCountdown = 0</c> pin), but the ripcord STATE survives:
    /// native keeps the frozen model until the server moves the ship
    /// (shipIGC.cpp:286-294), and the port's server teleport is silent toward
    /// the owner on the wire, so the state is expired only after the port-only
    /// 2 s safety grace (<see cref="Allegiance.ClientCore.Flight.RipcordLeadup.SafetyGraceSeconds"/>).
    /// Through the 0 … −2 s window the ship keeps flying the frozen model and
    /// sending SHIP_UPDATE, and the ripcord key still cancels (native
    /// fRipcordActive is still true there).</summary>
    private string? RipcordStatusLabel()
    {
        var world = _session.World;
        lock (_session.Gate)
        {
            // Without a start time the countdown cannot be computed; native
            // IsRipcording(Me) gates the whole image, so a null start time must
            // show nothing rather than a fabricated "Ripcord in: 1"
            // (consoledata.cpp:521; dialog.mdl:5139-5154).
            if (!world.RipcordActive || world.RipcordActiveSinceLocalMs is null) return null;

            float dur = RipcordDurationSeconds(world);
            float left = _ripcordCountdownSound.TimeLeft(world.RipcordActive,
                world.RipcordActiveSinceLocalMs, ClientNowMilliseconds, dur, world.TimeScale);
            if (dur > 0f && left <= 0f)
            {
                // P781 — the label is gone at 0; the state itself is expired
                // only once the countdown has overrun by the port-only safety
                // grace (native pins at 0 until the server's move). The pure
                // RipcordLeadup math is the same TiDi rule the audio cue
                // integrates (shared, not forked — see RipcordLeadup remarks).
                if (world.RipcordActiveSinceLocalMs is { } start
                    && Allegiance.ClientCore.Flight.RipcordLeadup.OverrunSeconds(start, ClientNowMilliseconds, dur, world.TimeScale)
                        <= -Allegiance.ClientCore.Flight.RipcordLeadup.SafetyGraceSeconds)
                {
                    world.ClearRipcord();
                }
                return null;
            }
            // Native double-0.5 rounding is in HudConsoleFormat.RipcordLabel
            // (consoledata.cpp:521; modeler.cpp:2008), which also refuses to
            // fabricate a label when the start time is unknown.
            int second = (int)(left + 1.0);
            if (_ripcordLabel is null || _ripcordLabelSecond != second)
            {
                _ripcordLabelSecond = second;
                _ripcordLabel = HudConsoleFormat.RipcordLabel(world.RipcordActive, world.RipcordActiveSinceLocalMs, left);
            }
            return _ripcordLabel;
        }
    }

    /// <summary>P414 + P479 — the own hull's ripcord countdown duration (seconds),
    /// from the loaded static core via <see cref="_shopCatalog"/> (0 = unknown,
    /// when the core is unavailable — the caller then fails open and keeps the
    /// tag until an abort/other clear). The server counts down exactly this
    /// value (<c>Ship.ResetRipcordTimeLeft</c> → <c>RipcordSpeed</c>), so the
    /// client expiry matches the real teleport timing. P479: the duration is
    /// divided by the owning side's <c>c_gaRipcordTime</c> (learned from the
    /// SIDE_ATTRIBUTE_CHANGE(76) broadcast into
    /// <see cref="ClientWorld.GlobalAttributesFor"/>), the exact server-side
    /// computation — the hull's <c>RipcordSpeed</c> is <c>ripcordSpeed /
    /// GA[c_gaRipcordTime]</c> (<c>shipIGC.cpp:4665</c>).</summary>
    private float RipcordDurationSeconds(ClientWorld world)
    {
        if (RenderShipId(world) is not { } me || !world.Ships.TryGetValue(me, out var ent)) return 0f;
        return RipcordDurationSecondsFor(world, ent);
    }

    /// <summary>
    /// P366 — resolve the leader-only bot dock/launch command for the current
    /// frame, or null when it should NOT be offered. Delegates the pure decision
    /// to <see cref="LeaderBotCommandResolver"/> (testable); all the gating
    /// mirrors native (WinTrek.cpp:4349-4368) — leader-only, selected target is
    /// a same-side bot — so a non-leader sees nothing at all, not a disabled
    /// button.</summary>
    private (short? Id, bool Leader, short? Side, string? Name, short? ShipSide,
        bool Mine, bool Dead, bool HasPose, short? DroneType, short? Station) _leaderCommandKey;
    private LeaderBotCommand? _leaderCommandValue;
    private LeaderBotCommand? ResolveLeaderBotCommand(ClientWorld world)
    {
        short? selId = _autoTarget is { Kind: TargetKind.Ship } t ? t.Id : null;
        world.Ships.TryGetValue(selId ?? -1, out var ship);
        var key = (selId, world.IsTeamLeader, world.MySideId, ship?.CharacterName, ship?.SideId,
            ship?.IsMine ?? false, ship?.IsDead ?? false, ship?.Latest is not null, ship?.Player?.DtidDrone, ship?.StationId);
        if (key != _leaderCommandKey)
        {
            _leaderCommandKey = key;
            _leaderCommandValue = LeaderBotCommandResolver.Resolve(world, selId);
        }
        return _leaderCommandValue;
    }


}
