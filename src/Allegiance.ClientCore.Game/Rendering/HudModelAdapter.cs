using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Boundary adapter for the existing projection helpers. MonoGame math
/// ends here; the model itself contains only values and semantic state.</summary>
public static class HudModelAdapter
{
    public static HudModel Create(HudFrame? frame, CameraMode mode,
        LockBracketView? lockBracket = null, LeadIndicatorView? lead = null,
        string? cameraLabel = null, TargetSelectionView? target = null,
        Vector2? bearing = null, LeaderBotCommand? leaderCommand = null,
        string? ripcord = null, string? commandee = null, bool turret = false,
        string? diagnostics = null, bool hidden = false, bool docked = false,
        bool dead = false, bool commandView = false, bool ghost = false, IReadOnlyList<HudNotice>? notices = null,
        RadarMode radarMode = RadarMode.Default, HudChat? chat = null,
        string? cargoLine = null, string? flightPartsLine = null,
        IReadOnlyList<string>? commandLines = null, bool inventoryVisible = false,
        IReadOnlyList<LastBaseHudView>? lastBaseObjectives = null, bool hitConfirmation = false, string? podReturnInstruction = null,
        IReadOnlyList<HudContact>? contacts = null, float radarPulse = 0f,
        HudConsoleText? console = null,
        Vector2? velocityMarker = null, Vector2? chaseAim = null, HudOrderArrows? orderArrows = null,
        HudInventoryPane? inventoryPane = null,
        HudFlightReference? flightReference = null,
        HudTargetPane? targetPane = null, bool roundRadar = false, float inventorySlide = 0f,
        bool centreHudVisible = true, bool targetHudVisible = true, bool chatHistoryVisible = true,
        float targetPaneSlide = 1f, bool selectionBracket = false,
        HudSnapshotBuffers? buffers = null,
        bool showJoystickIndicator = true,
        int trainingOverlayId = 0,
        string? controlHint = null,
        Allegiance.ClientCore.State.MissileTrackState? missileTrack = null,
        float commandPaneSlide = 0f,
        int commandWing = 0,
        int commandRecipientColumn = 0,
        int commandVerb = 0, string commandHover = "",
        int? missionClockSeconds = null,
        bool missionCountdown = false,
        bool centreReticleInWorld = false,
        bool flightReferenceInWorld = false)
        => HudModel.Create(frame, new HudContext
        {
            CentreReticleInWorld = centreReticleInWorld,
            FlightReferenceInWorld = flightReferenceInWorld,
            PodReturnInstruction = podReturnInstruction, HitConfirmation = hitConfirmation, Camera = mode, CameraLabel = cameraLabel, Hidden = hidden,
            Docked = docked, Dead = dead, CommandView = commandView, Ghost = ghost, Turret = turret, RoundRadar = roundRadar,
            ShowJoystickIndicator = showJoystickIndicator,
            VelocityMarker = velocityMarker is { } velocity ? Point(velocity) : null,
            FlightReference = flightReference,
            ChaseAim = chaseAim is { } aimPoint ? Point(aimPoint) : null,
            OrderArrows = orderArrows,
            Lock = lockBracket is { } lb ? new(Point(lb.Center), lb.State, lb.NowSeconds, lb.Fraction, lb.ScreenRadius) : null,
            Lead = lead is { } li ? new(Point(li.LeadCenter), Point(li.TargetCenter), li.InRange, li.Green, li.NowSeconds,
                li.Granted, li.Visible, li.TargetVisible) : null,
            Target = target is { } ts ? new(Point(ts.Center), ts.Engaged, ts.CharacterName,
                ts.HullFraction, ts.ShieldFraction, ts.IsEnemy, ts.OreFraction, ts.Distance, ts.ClosingSpeed, ts.SideColor, ts.ScreenRadius) : null,
            TargetPane = targetPane,
            TargetBearing = bearing is { } b ? Point(b) : null,
            LeaderCommand = leaderCommand, Ripcord = ripcord, Commandee = commandee,
            // P1038 — the world's incoming-missile snapshot (presentation only; the
            // native warning loop keeps its own rising edges in Game1.Audio).
            MissileTrack = missileTrack,
            Diagnostics = diagnostics, Notices = notices ?? Array.Empty<HudNotice>(),
            LastBaseObjectives = lastBaseObjectives ?? Array.Empty<LastBaseHudView>(),
            RadarPulse = radarPulse, RadarMode = radarMode, Chat = chat,
            CargoLine = cargoLine, FlightPartsLine = flightPartsLine,
            CommandLines = commandLines ?? Array.Empty<string>(), InventoryVisible = inventoryVisible,
            Console = console,
            InventoryPane = inventoryPane,
            Contacts = contacts ?? Array.Empty<HudContact>(),
            InventorySlide = inventorySlide,
            TrainingOverlayId = trainingOverlayId,
            ControlHint = controlHint,
            CentreHudVisible = centreHudVisible,
            TargetHudVisible = targetHudVisible,
            ChatHistoryVisible = chatHistoryVisible,
            TargetPaneSlide = targetPaneSlide,
            SelectionBracket = selectionBracket,
            // P1040 — Jet console/lifecycle presentation values (Classic/Modern never read
            // them; each is the shared tracker/world reading the port already computes).
            CommandPaneSlide = commandPaneSlide,
            CommandWing = commandWing,
            CommandRecipientColumn = commandRecipientColumn,
            CommandVerb = commandVerb, CommandHover = commandHover,
            MissionClockSeconds = missionClockSeconds,
            MissionCountdown = missionCountdown
        }, buffers);

    private static HudPoint Point(Vector2 v) => new(v.X, v.Y);
}
