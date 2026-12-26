using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Coordinates relative to the view centre, +X right and +Y down.
/// Gauge offsets are native tutorial landmarks (WinTrek/indicator.cpp:514-566),
/// not bitmap sizes. A renderer chooses its own scale and artwork.</summary>
public readonly record struct HudPoint(float X, float Y);

public readonly record struct HudGauge(
    GaugeKind Kind, float Fraction, HudPoint NativeOffset, string Label,
    HudColor Color, bool DamageFlash, bool Visible);

public readonly record struct HudLock(HudPoint Center, MissileLockFeedback.LockState State, double NowSeconds, float Fraction = 1, float? ScreenRadius = null);
/// <summary>P804 — the client-solved lead/aim descriptor. <c>Granted</c> is the
/// native hull/relay capability gate for the cockpit lead SURFACE
/// (indicator.cpp:286-320), <c>Visible</c> the projected point's in-view test and
/// <c>TargetVisible</c> the port target-ring's.</summary>
public readonly record struct HudLead(HudPoint Center, HudPoint TargetCenter, bool InRange, float Green, double NowSeconds,
    bool Granted = false, bool Visible = true, bool TargetVisible = true);
/// <summary>Accepted/current order turn-arrow directions, normalized in
/// centre-relative screen space (+X right, +Y down). SameTarget collapses the
/// pair to the native single yellow arrow (indicator.cpp:786-791).</summary>
public readonly record struct HudOrderArrows(HudPoint? AcceptedDirection, HudPoint? CurrentDirection, bool SameTarget);
public readonly record struct HudTarget(HudPoint Center, bool Engaged, string? Name,
    float? HullFraction, float? ShieldFraction, bool? IsEnemy, float? OreFraction, float? Distance = null, float? ClosingSpeed = null, HudColor? SideColor = null, float? ScreenRadius = null);

/// <summary>The native bottom target pane (WinTrek/consoledata.cpp:40-199,
/// Artwork/dialog.mdl:4040-4242). Unlike <see cref="HudTarget"/> (the projected
/// in-world selection bracket), this pane stays present whenever a target is
/// selected even if it does not project into the current view. Unknown readings
/// stay null and the renderer leaves the corresponding native slot empty.</summary>
public readonly record struct HudTargetPane(
    bool Present,
    string? Name,
    string? TypeDescription,
    string? SideName,
    HudColor SideColor,
    float? HullFraction,
    float? ShieldFraction,
    float? Distance,
    float? Speed,
    float? OreFraction,
    float? KillBonusPercent,
    bool InRange,
    bool IsShip,
    // HUD-18 — native TargetRangeString's LOCATION: fallback when GetRange is
    // -1 (Artwork/dialog.mdl:4053-4060; WinTrek/consoledata.cpp:70-87). Null
    // when a RANGE distance is present.
    string? SectorName = null,
    // HUD-18 — native GHTTI (Artwork/dialog.mdl:1280-1355), GlassHUD-only;
    // the port draws it in the Modern (alternate-layout) pane. Null when
    // docked (:1327-1330).
    string? TimeToIntercept = null,
    // P1037 — the signed range rate from the ONE shared derivation
    // (TargetClosingSpeed, positive = separation decreasing), independent of
    // whether the target projects into the current view (P972 §4.3). Null when
    // unknown so a renderer leaves the field blank.
    float? ClosingSpeed = null);
public readonly record struct HudNotice(string Text, bool Critical, float Opacity);

/// <summary>P948 — the transient mouse-option readout ("MOUSE SENSITIVITY 60 %")
/// the HUD shows for a moment after the sensitivity keys or the options panel
/// change the value. <see cref="Opacity"/> fades 1 → 0 across the notice's tail
/// so it does not linger. Style-independent: the shared <see cref="HudRenderer"/>
/// draws it for Classic and (through inheritance) Modern.</summary>
public readonly record struct MouseOptionNotice(string Text, float Opacity);

/// <summary>HUD-6 resolved own-ship centre-HUD status (the
/// <c>DefaultCenterHudOn</c> group, Artwork/dialog.mdl:2604-2623). Unknown
/// telemetry stays null; renderers present only the available fields.</summary>
public readonly record struct HudOwnStatus(
    float? KillBonusPercent,
    float? SignaturePercent,
    bool DetectionEyeVisible,
    bool CloakActive,
    bool CloakDrained,
    bool AutopilotEngaged,
    bool VectorLockEngaged,
    bool CarriedFlag,
    bool CarriedArtifact,
    bool Visible,
    // HUD-12 — native cloak strength percentage 100·(1−GetCloaking())
    // (consoledata.cpp:480-489); null until the owner-only stream delivers the
    // continuous fraction.
    float? CloakStrengthPercent = null);

public enum HudContactKind { Ship, Station, Warp, Asteroid, Missile, Probe, Mine, Treasure, Tech }
/// <summary>One radar contact plus its overlay/label payload. The radar
/// snapshot fills the raw readings native <c>radarimage.cpp:590-1120</c> uses;
/// <see cref="RadarLabelModel"/> then applies the per-kind LOD/visibility rules
/// before any renderer draws a bracket or label.</summary>
public readonly record struct HudContact(
    HudContactKind Kind, HudPoint Position,
    bool OnScreen, float Opacity, HudColor? SideColor, bool Selected, bool BuildSpot,
    // HUD-5 radar overlays and labels (radarimage.cpp:334-357,590-1120,1199-1416).
    string? Name = null, int? Range = null,
    float? Shield = null, float? Hull = null, float? Fill = null,
    bool IsEnemy = false, bool IsSelf = false, bool IsSameSide = false,
    bool AcceptedOrder = false, bool QueuedOrder = false,
    bool Threat = false, bool ThreatFlash = false,
    bool Subject = false, bool CarriedFlag = false, bool CarriedArtifact = false,
    bool Ripcord = false, bool Highlight = false, bool NearestEnemy = false,
    int? CommandId = null, bool CommandAccepted = false,
    int? RipcordSeconds = null, bool DetectionEye = false,
    // HUD-4 treasure contact that resolves to the native tech icon
    // (radarimage.cpp:506-511).
    bool IsTech = false,
    // HUD-13 — the native bracket-sizing inputs for this contact
    // (radarimage.cpp:307-319): <c>GetScreenRadius()</c> (projected px, capped and
    // floored by <see cref="RadarScreenRadius"/>) and <c>GetDistanceToEdge()</c>
    // (px from the placed point to the nearest viewport edge).
    float? ScreenRadius = null,
    float? DistanceToEdge = null,
    // HUD-16 — the native radar icon surface for this contact (native
    // <c>pmodel-&gt;GetIcon()</c>, radarimage.cpp:591-593), resolved once per
    // contact kind by <see cref="RadarIconNameCache"/>: the '&lt;iconName&gt;bmp'
    // stem from the contact's core type data. Null keeps the procedural shape.
    string? IconStem = null,
    // P783 — the context the native per-kind label tiers read
    // (radarimage.cpp:703-961).
    /// <summary>Native <c>pside-&gt;AlliedSides(pside,psideMine)</c> — an ALLY
    /// (not the exact own side). The ship Target tier and the probe/mine All/
    /// Default/Target tiers treat allies exactly like the own side, while the
    /// ship All/Default tiers only special-case the exact own side.</summary>
    bool IsAllied = false,
    /// <summary>Native <c>separation</c> AFTER <c>separation -= radiusSource +
    /// pmodel-&gt;GetRadius()</c> (radarimage.cpp:626-636) — the value every
    /// <c>rangeClipLabels</c> comparison uses (:749,773,786,803,843,859,866,883,
    /// 909,939,955). Distinct from <see cref="Range"/>, which prints the centre
    /// distance (:626-628). Null falls back to <see cref="Range"/>.</summary>
    float? ClipSeparation = null,
    /// <summary>Missile tier context (radarimage.cpp:819-832): the missile's
    /// target exists AND is on the exact own side
    /// (<c>pmodelTarget-&gt;GetSide() == psideMine</c>, no ally term). Outside the
    /// All LOD only such a missile keeps its icon and range.</summary>
    bool MissileTargetsOwnSide = false,
    /// <summary>Treasure tier context (radarimage.cpp:877-899):
    /// <c>UsefulTreasure(...) != c_iNotUseful</c>. A useful treasure/tech gets a
    /// name in the All LOD only; a not-useful one is label-less everywhere (and
    /// only on the radar at all in All, <see cref="RadarLod.ShowTreasure"/>).</summary>
    bool TreasureUseful = false,
    /// <summary>Native <c>HasCapability(c_sabmPedestal)</c> (radarimage.cpp:784):
    /// a pedestal station uses the fixed 1000 m clip tier instead of the mode
    /// switch.</summary>
    bool IsPedestalStation = false,
    /// <summary>P828 — the contact's distance from the RENDER CAMERA eye in
    /// metres (not the own-ship centre distance <see cref="Range"/> prints, and
    /// not the radius-adjusted <see cref="ClipSeparation"/>). Only the Modern-HUD
    /// radar label declutter reads it (distance fade + nearest-N order); the
    /// classic/native label path ignores it and the label cache deliberately
    /// does not compare it, because a flying contact changes it every frame.
    /// Null on headless fixtures, where the declutter falls back to
    /// <see cref="Range"/>.</summary>
    float? CameraDistance = null,
    /// <summary>
    /// P1039 — the contact's bearing relative to the OWN ship, in radians, −π … +π (0 = dead
    /// ahead, positive = to the ship's LEFT — the same sense as the Jet heading tape, whose
    /// heading increases toward +Y, <see cref="JetFlightGeometry.Attitude"/>). Derived in
    /// the snapshot builder from the SAME world pose the native projection uses
    /// (<see cref="RadarBearing.Relative"/>): the own forward and the sector plane normal, so
    /// the value is invariant under the own ship's roll and grants no 360° knowledge beyond a
    /// contact that is already in the allowed set. PRESENTATION ONLY: no wire field, no
    /// contact-inclusion rule, no targeting or command change. Null when the pose is
    /// unavailable or the contact sits on the plane normal (no horizontal direction exists) —
    /// the renderer then falls back to the ordinary projected scope rather than inventing a
    /// direction.
    /// </summary>
    float? RelativeBearingRadians = null,
    /// <summary>SI1 — how much of this contact's marker is drawn: icon, brackets and label block together
    /// (<see cref="ContactMarkerFade"/>). 1 unless the option is on and the ship has just come into sight.</summary>
    float Fade = 1f);
public sealed record HudChat(IReadOnlyList<string> Lines, int Offset, string Input,
    bool Composing, double NowSeconds, string Recipient, string? FilterLabel = null,
    NativeComposeState ComposeState = NativeComposeState.NotComposing,
    float ComposeProgress = 0f, HudColor? SideColor = null,
    IReadOnlyList<HudColor?>? LineColors = null,
    /// <summary>P784 — per-line "sender is the side leader" flag, aligned with
    /// <see cref="Lines"/>. Native <c>ChatInfo::m_bFromLeader</c> is stamped
    /// from <c>PlayerInfo::IsTeamLeader()</c> at chat arrival
    /// (clintlib/clintlib.h:235; trekigc.cpp:4498) and the chat pane draws
    /// leader lines in the bold font (<c>TrekResources::GetFont(size,
    /// IsFromLeader())</c>, chatpane.cpp:34,93). Null keeps every line regular.</summary>
    IReadOnlyList<bool>? LeaderLines = null,
    /// <summary>HUD-11 — native <c>NumChatLines</c>: the configured chat-pane
    /// height (<c>ChatLines</c> preference, capped at 6 in the loadout view),
    /// NOT the number of history lines currently shown. Drives the native pane
    /// geometry and the vote/critical-tip Y offsets.</summary>
    int PaneLines = ChatPaneLayout.DefaultLines)
{
    // Frame-owned chat snapshots retain their wrapper while the blink/slide clock advances.
    private double _nowSeconds = NowSeconds;
    private float _composeProgress = ComposeProgress;
    public double NowSeconds { get => _nowSeconds; init => _nowSeconds = value; }
    public float ComposeProgress { get => _composeProgress; init => _composeProgress = value; }
    internal void AdvanceAnimation(double nowSeconds, float progress)
    { _nowSeconds = nowSeconds; _composeProgress = progress; }
}

/// <summary>Presentation context supplied by the client; no textures, fonts,
/// graphics device or classic skin settings belong here.</summary>
public sealed record HudContext
{
    public CameraMode Camera { get; init; } = CameraMode.Cockpit;
    public bool Hidden { get; init; }
    public bool Docked { get; init; }
    public bool Dead { get; init; }
    public bool CommandView { get; init; }
    /// <summary>P799 — the local ship is a GHOST: its player's mission deaths
    /// exceed the mission's iLives (native <c>IshipIGC::IsGhost()</c>,
    /// <c>Igc/shipIGC.h:2465-2469</c>; the client's deaths count arrives via
    /// PLAYERINFO(10) nDeaths + KILL_SHIP(105) bDeathCredit —
    /// <c>appmsg.cpp:2766-2773</c> — and iLives via MISSIONDEF(38)). Drives the
    /// death banner (<c>m_pnumberIsGhost</c>, <c>WinTrek.cpp:3653</c>) and the
    /// command-view-instead-of-hangar rule (<c>trekigc.cpp:2832-2857</c>).</summary>
    public bool Ghost { get; init; }
    public bool Turret { get; init; }
    public bool HitConfirmation { get; init; }
    public string? PodReturnInstruction { get; init; }
    public string? CameraLabel { get; init; }
    public HudLock? Lock { get; init; }
    public HudLead? Lead { get; init; }
    /// <summary>Projected velocity-direction marker (screen px), cockpit only.
    /// Native directionbmp at indicator.cpp:130-148.</summary>
    public HudPoint? VelocityMarker { get; init; }
    /// <summary>P1036 — the Jet flight reference (P972 §4.2): own source-ship
    /// attitude quaternion, velocity and the sector reference plane's normal,
    /// staged by <c>Game1</c> from the pose it already tracks for the cameras.
    /// Null when no own-ship attitude is available (docked, dead, command view
    /// without a ship, before the first update). Presentation-only: Classic and
    /// Modern never read it, so their pixels stay identical.</summary>
    public HudFlightReference? FlightReference { get; init; }
    /// <summary>Projected weapon-range aim point when in chase/missile view
    /// with no target (indicator.cpp:367-405).</summary>
    public HudPoint? ChaseAim { get; init; }
    /// <summary>Accepted/current order turn arrows (indicator.cpp:411-457).</summary>
    public HudOrderArrows? OrderArrows { get; init; }
    /// <summary>Native ShowJoystickIndicator preference, default on
    /// (WinTrek.cpp:2739,3059).</summary>
    public bool ShowJoystickIndicator { get; init; } = true;
    /// <summary>The VR client draws its own aim reticle in the world, far away
    /// (Game1.VrHud.cs), so the flat centre reticle stays off the near HUD panel.
    /// False everywhere else.</summary>
    public bool CentreReticleInWorld { get; init; }
    /// <summary>A VR eye frame: the VR client shows the Classic centre group (gauge
    /// ring, speed, own-ship status) 10 m out in the seat, drawn on its own by
    /// <see cref="HudRenderer.DrawFlightReference"/>, so every skin leaves its own
    /// centre instruments off its main pass: Classic and Modern their centre
    /// group, Jet its speed and throttle tapes and the horizon cues (heading, pitch
    /// ladder, roll) that VR does not show. False everywhere else.</summary>
    public bool FlightReferenceInWorld { get; init; }
    /// <summary>P1038 — true when the incoming-missile warning is armed: an
    /// in-sector enemy missile is tracking the own ship (native
    /// <c>MISSILE_TRACK_WARNING(208)</c>, <see cref="MissileTrackState"/>). Null when the
    /// client did not supply the snapshot. P1038 — presentation only: Classic/Modern never
    /// read it, and the native audio loop keeps its own rising edges.</summary>
    public MissileTrackState? MissileTrack { get; init; }
    public HudTarget? Target { get; init; }
    public HudTargetPane? TargetPane { get; init; }
    public HudPoint? TargetBearing { get; init; }
    public LeaderBotCommand? LeaderCommand { get; init; }
    public string? Ripcord { get; init; }
    public string? Commandee { get; init; }
    /// <summary>P1040 — native <c>CommandPane</c> slide progress (0 off, 1 on;
    /// <c>dialog.mdl:5416</c> <c>SideBottom(-135,-190)→(-135,40)</c>, .5 s), the shared
    /// <see cref="PaneSlideTracker"/> value for <see cref="SlidingPane.CommandPane"/>.
    /// Presentation only: Classic/Modern read their own tracker.</summary>
    public float CommandPaneSlide { get; init; }
    /// <summary>P1040 — the current command wing index (<c>CommandBarLayout.WingNames</c>),
    /// so the Jet <c>CMD</c> console can label the native wing combo. Presentation only.</summary>
    public int CommandWing { get; init; }
    /// <summary>P1040 — the selected command recipient column (0..3), so the Jet
    /// <c>CMD</c> console can mark the active recipient row. Presentation only.</summary>
    public int CommandRecipientColumn { get; init; }
    /// <summary>P1040 — the armed command verb: the native <c>CommandID</c> the command
    /// handler armed (0 = <c>c_cidNone</c>, 1..9 = attack..build, <c>console.cpp:1276</c>).
    /// Presentation only.</summary>
    public int CommandVerb { get; init; }
    /// <summary>CB2 — the name of the order under the mouse (<see cref="CommandBarHover"/>), empty
    /// for none, for the Jet <c>CMD</c> console. Classic and Modern draw the native pill.</summary>
    public string CommandHover { get; init; } = "";
    /// <summary>P1040 — the shared mission clock in seconds
    /// (<see cref="MissionClock.DisplaySeconds"/>: remaining for a countdown game, elapsed
    /// otherwise, WinTrek.cpp:8128-8143). Null when the world has no mission/elapsed
    /// reading, so no clock is invented.</summary>
    public int? MissionClockSeconds { get; init; }
    /// <summary>P1040 — <see cref="MissionClock.IsCountdownGame"/> for the same mission
    /// (the T− / T+ form of the clock row).</summary>
    public bool MissionCountdown { get; init; }
    public string? Diagnostics { get; init; }
    public IReadOnlyList<HudNotice> Notices { get; init; } = Array.Empty<HudNotice>();
    /// <summary>P745b last-restart-base objectives (attack/defend lines, bracket, bearing).</summary>
    public IReadOnlyList<LastBaseHudView> LastBaseObjectives { get; init; } = Array.Empty<LastBaseHudView>();
    public IReadOnlyList<HudContact> Contacts { get; init; } = Array.Empty<HudContact>();
    public float RadarPulse { get; init; }
    public RadarMode RadarMode { get; init; } = RadarMode.Default;
    /// <summary>Native optional round radar border (WinTrek.cpp:3832;
    /// radarimage.cpp:1130-1177). Defaults to square radar (WinTrek.cpp:2715).</summary>
    public bool RoundRadar { get; init; }
    public HudChat? Chat { get; init; }
    /// <summary>HUD-9 console text and banner frame (sector, carrier, orders,
    /// tips, vote). Null when the client did not supply one.</summary>
    public HudConsoleText? Console { get; init; }
    public string? CargoLine { get; init; }
    /// <summary>CB2 — whether the port's own WEAPONS and CARGO lines at the foot show (Classic and
    /// Modern). Native has no such lines, and in the command view it shows nothing of the cockpit's
    /// at any size: that group is <c>ofInCockpit | ofInChase</c> and only the command bar and the
    /// command view's own panes are left (dialog.mdl:5387-5416). At 800x480 the lines ran across the
    /// bar. They stay away until the bar has slid out.</summary>
    public bool FootLinesVisible => !CommandView && CommandPaneSlide <= 0f;
    public string? FlightPartsLine { get; init; }
    public IReadOnlyList<string> CommandLines { get; init; } = Array.Empty<string>();
    public bool InventoryVisible { get; init; }
    /// <summary>HUD-10 — native inventory pane slide progress (0 off, 1 on;
    /// dialog.mdl:5387 <c>SideBottomRight(-36,-150)→(-36,40)</c>, .5 s).</summary>
    public float InventorySlide { get; init; }
    /// <summary>P805 (row 470) — native ShowCenterHUD preference
    /// (<c>WinTrek.cpp:2898</c>, LoadPreference("CenterHUD") :3300-3301),
    /// default true. Gates the centre HUD group (gauges + own status) exactly
    /// like native's VisibleImage(CenterHudDisplay, ShowCenterHUD),
    /// dialog.mdl:5195-5197.</summary>
    public bool CentreHudVisible { get; init; } = true;
    /// <summary>P805 (row 470) — native ShowTargetHUD preference
    /// (<c>WinTrek.cpp:2899</c>, LoadPreference("TargetHUD") :3302-3303),
    /// default true — native's VisibleImage(TargetDisplay, ShowTargetHUD),
    /// dialog.mdl:5198.</summary>
    public bool TargetHudVisible { get; init; } = true;
    /// <summary>P805 (row 470) — native ShowChatHistoryHUD toggle (menu-only,
    /// NOT persisted: WinTrek.cpp:2897, 5074-5078, idmToggleChatHistoryHUD :3934),
    /// default true. Gates the chat history lines.</summary>
    public bool ChatHistoryVisible { get; init; } = true;
    /// <summary>P805 (row 471) — native target-pane slide progress (0 off, 1 on;
    /// dialog.mdl:5404 <c>TargetDisplayImage SideBottom(-320,-183)→(-320,25), .5 s</c>,
    /// under ofInCockpit | ofInChase | ofGloatCam).</summary>
    public float TargetPaneSlide { get; init; }
    /// <summary>P805 (row 418) — the port's 3-D-view target-selection box is a
    /// SUPERSET native lacks (native marks the target only on the radar,
    /// radarimage.cpp:307-319,352), gated behind HudSettings.SelectionBracket
    /// (default OFF = native). Marks the element's visibility to match.</summary>
    public bool SelectionBracket { get; init; }
    /// <summary>HUD-7 — the resolved native flight equipment/inventory pane
    /// (own ship name + ordered rows). Null when it cannot be resolved (no
    /// hull/catalogue); the renderers then draw nothing rather than inventing
    /// rows.</summary>
    public HudInventoryPane? InventoryPane { get; init; }

    /// <summary>P785 — the active training overlay id (<c>SetHudOverlayAction</c> →
    /// <c>TrainingOverlay.Current</c>; native <c>s_trainingOverlay</c>,
    /// indicator.cpp:461 <c>RenderTrainingOverlay</c>). 0 = none (native's
    /// NoTrainingOverlay returns immediately, indicator.cpp:486-488). Both HUD styles
    /// render it through the shared <see cref="HudTrainingCallout"/> table.</summary>
    public int TrainingOverlayId { get; init; }
    /// <summary>P949 — the one-time fresh-profile keys hint line (null when it is
    /// not due, already dismissed or expired). Drawn by the shared renderer in
    /// both skins, directly under the native chat pane.</summary>
    public string? ControlHint { get; init; }
}

/// <summary>A renderer-independent snapshot of one HUD frame. HudFrame is the
/// raw telemetry input; this model resolves visibility, resource values, damage
/// flash state, and native layout landmarks before drawing. Classic and future
/// renderers consume the same model. Unknown telemetry stays null.</summary>
public sealed class HudModel
{
    public HudFrame? Telemetry { get; }
    public HudContext Context { get; }
    public IReadOnlyList<HudGauge> Gauges { get; }
    public HudOwnStatus Status { get; }
    public IReadOnlyList<string> Warnings { get; }
    /// <summary>Complete native inventory, including explicitly unavailable
    /// fields. The classic renderer uses the strongly typed groups above;
    /// another renderer can enumerate these semantic elements as well.</summary>
    public IReadOnlyList<HudElement> Elements => HudElements.Build(this);
    /// <summary>HUD-11 — the caller-owned radar label cache (when the caller
    /// supplied snapshot buffers), so HudElements' row counts reuse the same
    /// per-contact cache the renderer draws from instead of resolving the
    /// native label rules once per contact per count pass.</summary>
    public RadarLabelCache? RadarLabels { get; }
    public bool Visible => !Context.Hidden;
    /// <summary>AP1 — where the game draws a line of its own after the HUD (the AI pilot); panels and labels stay off it. Empty: none.</summary>
    public Microsoft.Xna.Framework.Rectangle KeepClear { get; set; }
    public bool FlightVisible => Visible && !Context.Docked && !Context.Dead;
    public bool InstrumentsVisible => FlightVisible && !Context.CommandView;
    // Native indicator.cpp:763 permits internal/chase/missile cameras.
    public bool IndicatorsVisible => InstrumentsVisible && Context.Camera is CameraMode.Cockpit or CameraMode.Chase or CameraMode.ExternalMissile;
    public bool ReticleVisible => IndicatorsVisible && Context.Camera == CameraMode.Cockpit && !Context.CentreReticleInWorld;
    /// <summary>P1170 — the infection gauge while flying. It stays when the centre HUD is switched off,
    /// because nothing else tells the pilot to dock.</summary>
    public HudInfection? Infection => InstrumentsVisible ? Telemetry?.Infection : null;
    public bool MouseStickVisible => IndicatorsVisible && Telemetry?.MouseStick is not null;
    /// <summary>P948 — the transient mouse-option readout draws on any flight
    /// frame (not only while mouse flight is enabled), so a pilot who changes the
    /// sensitivity while flying with the keyboard still sees the value.</summary>
    public bool MouseNoticeVisible => FlightVisible && Telemetry?.MouseNotice is not null;
    // Native RenderDirectionIndicator draws the velocity marker only in the
    // cockpit and only when the rounded source speed is non-zero
    // (indicator.cpp:130-148).
    public bool VelocityMarkerVisible => ReticleVisible && Context.VelocityMarker is not null
        && Telemetry is { } velocityTelemetry && (int)(velocityTelemetry.Speed + 0.5f) != 0;
    // Native RenderJoystickIndicator (indicator.cpp:154-177) is shown in every
    // allowed indicator camera when the ShowJoystickIndicator preference is on
    // (default on, WinTrek.cpp:2739).
    public bool JoystickIndicatorVisible => IndicatorsVisible && Telemetry is not null && Context.ShowJoystickIndicator;
    // Native draws the ballistic lead surface only in the cockpit branch, and
    // only after the hull/relay capability gate and a successful
    // TransformDirectionToImage of the solved lead direction
    // (indicator.cpp:283-330).
    public bool LeadMarkerVisible => IndicatorsVisible && Context.Camera == CameraMode.Cockpit
        && Context.Lead is { Granted: true, Visible: true };
    // Native cockpit predictor (centre crosshair, indicator.cpp:334-362) shows
    // only while the intercept is in range AND the lead direction projects in
    // front; chase/missile views draw the projected aim predictor whenever it is
    // in front (green ramp or out-of-range grey).
    public bool AimPredictorVisible => IndicatorsVisible && Context.Lead is { } aimLead
        && aimLead.Visible && (Context.Camera != CameraMode.Cockpit || aimLead.InRange);
    // Native's no-target / gate-failed grey marker (indicator.cpp:325-405):
    // chase/missile only, and never together with a drawn aim predictor.
    public bool ChaseAimVisible => IndicatorsVisible
        && Context.Camera is CameraMode.Chase or CameraMode.ExternalMissile
        && Context.ChaseAim is not null && Context.Lead is null;
    public bool OrderArrowsVisible => IndicatorsVisible && Context.OrderArrows is { } arrows
        && (arrows.AcceptedDirection is not null || arrows.CurrentDirection is not null);
    // Native TargetDisplay pane mask is ofInCockpit | ofInChase | ofGloatCam
    // (Artwork/dialog.mdl:5402); ofGloatCam is SetTargetGeo's
    // cmExternalOverride (WinTrek/WinTrek.cpp:6844) — the port's
    // CameraMode.ExternalOverride. Command view and external turret/missile
    // views use their own summaries.
    public bool TargetPaneVisible => InstrumentsVisible
        && Context.TargetPane is { Present: true }
        && Context.TargetHudVisible   // P805 — native ShowTargetHUD (WinTrek.cpp:2899,3302)
        && Context.Camera is CameraMode.Cockpit or CameraMode.Chase or CameraMode.ExternalOverride;
    /// <summary>P805 (row 470) — native ShowCenterHUD (WinTrek.cpp:2898,3300;
    /// dialog.mdl:5195-5197): the centre HUD group (flight gauges + own-ship
    /// status) is hidden while this is off. The port's F1 global hide stays on
    /// top of it (Context.Hidden).</summary>
    public bool CentreHudVisible => FlightVisible && Context.CentreHudVisible;
    /// <summary>P805 (row 470) — native ShowChatHistoryHUD (menu-only toggle,
    /// WinTrek.cpp:5074-5078): gates the chat history lines, not the composer.</summary>
    public bool ChatHistoryVisible => Context.ChatHistoryVisible;
    public bool PodVisible => FlightVisible && Telemetry is { IsAdriftLifepod: true };
    // P799 — native DeathBannerPane = SwitchPane(IsGhost, deathbannerbmp)
    // (dialog.mdl:5438-5439; the value stamped at WinTrek.cpp:3653). The gate is
    // IsGhost ALONE — deaths > iLives (shipIGC.h:2465-2469) — not the transient
    // Dead flag the port used before P799: with unlimited lives nobody is ever a
    // ghost, so no death banner ever shows (the pre-P799 parity gap), and a
    // ghost shows it docked in command view exactly like native.
    public bool DeathVisible => Visible && Context.Ghost;
    /// <summary>P1038 — the native boundary warning text (<see cref="HudFrame.WarningMask"/>).
    /// Classic/Modern print it unchanged; Jet maps the same bit to its <c>BOUNDARY</c>
    /// caution line.</summary>
    public const string WarningOutOfBounds = "OUT OF BOUNDS";
    /// <summary>P1038 — the native crowd warning text (same mask).</summary>
    public const string WarningSectorCrowded = "SECTOR CROWDED";
    /// <summary>NB1 — port addition: an enemy Nova Bomb in the sector, with its distance.</summary>
    public const string WarningBomb = "NOVA BOMB";
    internal static string BombText(float distance) => $"{WarningBomb}  {(int)MathF.Round(distance / 10f) * 10} m";
    public string SpeedUnit => "mps"; // Artwork/dialog.mdl:2546-2554.
    public string CameraLabel => Context.CameraLabel ?? (Context.Camera switch
    {
        CameraMode.Cockpit => "COCKPIT",
        CameraMode.ExternalTurret => "EXT TURRET",
        CameraMode.ExternalMissile => "EXT MISSILE",
        CameraMode.GunnerView => "GUNNER",
        _ => "CHASE"
    });

    private HudModel(HudFrame? telemetry, HudContext context, HudSnapshotBuffers? buffers)
    {
        RadarLabels = buffers?.RadarLabels;
        // Copy collections so a subsequent world/loadout update cannot alter a
        // snapshot that a second renderer or an evidence capture still owns.
        Telemetry = telemetry is { } t
            ? Shown(t, context.Turret) with
            {
                WeaponSystems = buffers is { } weaponBuffers ? weaponBuffers.WeaponSystems.Set(t.WeaponSystems)
                    : Array.AsReadOnly(t.WeaponSystems.ToArray())
            }
            : null;
        Context = context with
        {
            Notices = buffers is { } noticeBuffers ? noticeBuffers.Notices.Set(context.Notices)
                : Array.AsReadOnly(context.Notices.ToArray()),
            // HUD-11 — the contact snapshot is the hottest per-frame copy
            // (~214 contacts at 107v107); reuse the caller's buffer when one was
            // supplied, otherwise keep the old isolated copy for other callers.
            Contacts = buffers is { } contactBuffers
                ? contactBuffers.Contacts.Set(context.Contacts)
                : Array.AsReadOnly(context.Contacts.ToArray()),
            Chat = context.Chat is { } chat ? buffers is { } chatBuffers ? chatBuffers.CaptureChat(chat) : chat with
            {
                Lines = Array.AsReadOnly(chat.Lines.ToArray()),
                LineColors = chat.LineColors is { } colors
                    ? Array.AsReadOnly(colors.ToArray()) : null
            } : null,
            Console = context.Console is { } console ? buffers is { } consoleBuffers
                ? consoleBuffers.CaptureConsole(console) : console with
            {
                OrdinaryTips = Array.AsReadOnly(console.OrdinaryTips.ToArray()),
                CriticalTips = Array.AsReadOnly(console.CriticalTips.ToArray())
            } : null,
            CommandLines = buffers is { } commandBuffers ? commandBuffers.CommandLines.Set(context.CommandLines)
                : Array.AsReadOnly(context.CommandLines.ToArray()),
            InventoryPane = context.InventoryPane is { } pane ? buffers is { } rowBuffers
                ? rowBuffers.CaptureInventory(pane)
                : pane with { Rows = Array.AsReadOnly(pane.Rows.ToArray()) } : null
        };
        var gauges = new List<HudGauge>();
        if (Telemetry is { } f)
        {
            Add(GaugeKind.Thrust, -126.5f, 93.5f);
            Add(GaugeKind.Fuel, 126.5f, 93.5f);
            Add(GaugeKind.Energy, 126.5f, -112.5f);
            Add(GaugeKind.Ammo, -126.5f, -112.5f);
            Add(GaugeKind.Hull, -65.5f, 35.5f);
            Add(GaugeKind.Shield, 65.5f, 35.5f);

            void Add(GaugeKind kind, float x, float y) =>
                gauges.Add(Gauge(f, kind) with { NativeOffset = new(x, y), Visible = InstrumentsVisible });
        }
        Gauges = gauges.AsReadOnly();
        Status = BuildStatus(Telemetry, InstrumentsVisible);
        var warnings = new List<string>();
        if (FlightVisible && Telemetry is { } own)
        {
            if (own.BombDistance is { } bomb) warnings.Add(BombText(bomb));
            if ((own.WarningMask & ShipWarningMask.OutOfBounds) != 0) warnings.Add(WarningOutOfBounds);
            if ((own.WarningMask & ShipWarningMask.CrowdedSector) != 0) warnings.Add(WarningSectorCrowded);
        }
        Warnings = warnings.AsReadOnly();
    }

    /// <summary>The telemetry as the HUD shows it.</summary>
    internal static HudFrame Shown(in HudFrame t, bool turret) => t with
    {
        // Native reads the mounted burner's power, never the key alone
        // (WinTrek/trekigc.cpp:820-825; Igc/shipIGC.h:1137).
        AfterburnerActive = t.Power > 0f,
        AmmoFraction = t.IsAdriftLifepod ? 0 : t.AmmoFraction,
        EnergyFraction = t.IsAdriftLifepod ? 0 : t.EnergyFraction,
        Throttle = turret ? -1f
            : t.AfterburnerActive || (t.ControlState & ShipControlState.MoveButtonsMask) != 0
                ? 1f : t.Throttle
    };

    /// <summary>One gauge's value, name and colour, from <see cref="Shown"/> telemetry. MA028: the cockpit display
    /// reads its values here too, so it cannot differ from the HUD.</summary>
    internal static HudGauge Gauge(in HudFrame f, GaugeKind kind)
    {
        var (value, label) = kind switch
        {
            GaugeKind.Thrust => ((f.Throttle + 1f) / 2f, "THRUST"),
            GaugeKind.Fuel => (f.FuelFraction, f.IsAdriftLifepod ? "OXY" : "FUEL"),
            GaugeKind.Energy => (f.EnergyFraction, "ENERGY"),
            GaugeKind.Ammo => (f.AmmoFraction, "AMMO"),
            GaugeKind.Hull => (f.HullFraction, "ARMOR"),
            GaugeKind.Shield => (f.ShieldFraction, "SHIELD"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        float fraction = HudFormat.Clamp01(value);
        // Native uses the damage timer, not a low-resource threshold,
        // to alternate hull/shield red (Artwork/dialog.mdl:2403-2506).
        bool flash = f.Flashing && kind is GaugeKind.Hull or GaugeKind.Shield;
        HudColor color = flash ? new(1f, 0f, 0f)
            : kind != GaugeKind.Thrust && fraction <= 0.5f
                ? new(0.95f, 0.30f, 0.22f) : HudColor.TealAccent;
        return new(kind, fraction, default, label, color, flash, true);
    }

    /// <summary>Resolve the own-ship centre-HUD status with the native rules
    /// (visibility is the centre console mask <c>ofInCockpit | ofInChase</c>,
    /// dialog.mdl:5397 — approximated by <paramref name="instrumentsVisible"/>
    /// which the whole flight-instrument group already shares).</summary>
    private static HudOwnStatus BuildStatus(HudFrame? f, bool instrumentsVisible)
    {
        if (f is not { } own)
            return new(null, null, false, false, false, false, false, false, false, false);

        bool visible = instrumentsVisible;
        // Native eye visible ⇔ RAW Detected == true. console.cpp:811 does
        // `SetValue((ppi && !ppi->GetDetected()) ? 0 : 1)`, and
        // PlayerInfo::GetDetected() is itself the negation of the raw bit
        // (clintlib.h:438), so the binding is 0 exactly when the raw bit is
        // true; dialog.mdl:2526-2534 shows RadOn only for binding 0, and
        // dialog.mdl:206-207 states "since 'Detected' = 0 when eyed".
        // HUD-17: the server now sends the real own-side bit
        // (ShipDetection.IsDetectedByEnemy), so this matches native in play.
        bool eye = visible && own.Detected;
        // Native IsCloaked = GetCloaking() < 1 (WinTrek/consoledata.cpp:563-575):
        // the icon persists through the DECLOAK ramp, until the visible fraction
        // reaches 1. With the HUD-12 continuous stream that is exactly
        // strength > 0; before the first message the engaged StateM bit is the
        // fallback.
        bool cloak = visible && (own.CloakStrengthPercent is { } strength
            ? strength > 0f
            : own.Cloaked);
        // Native GlassHUD drained icon at energy <= .2 (dialog.mdl:651-656).
        bool drained = cloak && own.EnergyFraction <= 0.2f;
        return new(
            own.KillBonusPercent,
            own.SignaturePercent,
            eye,
            cloak,
            drained,
            visible && own.AutopilotEngaged,
            visible && own.VectorLockEngaged,
            visible && own.CarriedFlag,
            visible && own.CarriedArtifact,
            visible,
            visible ? own.CloakStrengthPercent : null);
    }

    public static HudModel Create(HudFrame? telemetry, HudContext? context = null, HudSnapshotBuffers? buffers = null)
        => new(telemetry, context ?? new(), buffers);
}
