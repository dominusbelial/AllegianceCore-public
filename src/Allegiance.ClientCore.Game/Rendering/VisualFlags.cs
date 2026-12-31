using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>How one <c>visuals.*</c> flag is expressed in the profile, the launch
/// override and the options page.</summary>
public enum VisualFlagKind
{
    /// <summary>An on/off switch (profile value <c>true</c>/<c>false</c>).</summary>
    Toggle,

    /// <summary>A numeric setting in world units (profile value a number).</summary>
    Range,

    /// <summary>AL1 — one of a few named pictures (profile value the name). The options row steps through them.</summary>
    Choice,
}

/// <summary>
/// P979 — ONE row of the visuals flag table. Adding a visual enhancement means
/// adding a row here plus its use site; there is no per-flag plumbing.
/// <para><b>Defaults (Domingo, 2026-11-08 / 2026-11-09).</b> Visual enhancements
/// may depart from native's look because native's look is a 1999 artefact. A new
/// flag starts OFF; once Domingo has played it and approved it as the new look it
/// becomes default ON (2026-11-09: radial visibility, the four sim-space flags and
/// the HDR scene, "the new default for the MonoGame client"). The native path
/// always stays reachable by switching the flag off, pinned by tests. A flag changes how things LOOK, never a game rule
/// or what the server lets the client know (fog/sensor rules are behaviour;
/// drawing an object the client already has is visual).</para>
/// </summary>
/// <param name="Key">The profile/launch key, e.g. <c>radialVisibility</c>.</param>
/// <param name="Label">Short human label shown on the Visuals options page.</param>
/// <param name="Description">The one-line description shown next to the label.</param>
/// <param name="Kind">Toggle or numeric range.</param>
/// <param name="DefaultOn">Toggle default: OFF until approved as the new look (see above).</param>
/// <param name="DefaultValue">Numeric default (world units).</param>
/// <param name="MinValue">Numeric clamp floor.</param>
/// <param name="MaxValue">Numeric clamp ceiling.</param>
/// <param name="Step">Numeric step used by the options page's raise/lower rows.</param>
/// <param name="Hotkey">Menu hotkey for a toggle row ('\0' = none).</param>
/// <param name="RequiresKey">P989 — another flag this one DEPENDS on. The flag
/// itself is always parsed/persisted; when its dependency resolves off (or the
/// device refused it) the enhancement is a no-op at its use site and the
/// options row says so. Table data, so no per-flag plumbing.</param>
/// <param name="Choices">AL1 — the names of a <see cref="VisualFlagKind.Choice"/>, in the order the options row and the flight
/// key step through.</param>
/// <param name="ChoiceNames">What a player reads for each of <paramref name="Choices"/>, which stay the keys of files and launch options:
/// "Original" for the look of 2000, "New" for the one that was chosen, and what a further one looks like.</param>
/// <param name="DefaultChoice">AL2 — the name a player gets who never chose one; null means the first.</param>
/// <param name="NeedsRockPack">AS2 — the options row is hidden unless a remodel pack with rocks is installed.</param>
public sealed record VisualFlag(
    string Key,
    string Label,
    string Description,
    VisualFlagKind Kind,
    bool DefaultOn = false,
    float DefaultValue = 0f,
    float MinValue = 0f,
    float MaxValue = 0f,
    float Step = 0f,
    char Hotkey = '\0',
    string? RequiresKey = null,
    bool NeedsRockPack = false,
    string[]? Choices = null,
    string? DefaultChoice = null,
    string[]? ChoiceNames = null)
{
    /// <summary>AL2 — the place of <see cref="DefaultChoice"/> in <see cref="Choices"/>.</summary>
    public int DefaultChoiceIndex { get; } = DefaultChoice is null ? 0 : Array.IndexOf(Choices!, DefaultChoice);
}

/// <summary>
/// P979 — the table of visual-enhancement flags. Keep it a TABLE: every future
/// visual task (skybox, tonemap/palette, lighting) appends a row and reads its
/// value at its use site; the profile parsing, launch override, options page and
/// startup log are all table-driven and need no change.
/// </summary>
public static class VisualFlags
{
    /// <summary>Draw objects by true camera distance instead of the planar far
    /// clip (the no-pop-in rule). See <see cref="RadialVisibility"/>.</summary>
    public const string RadialVisibilityKey = "radialVisibility";

    /// <summary>Server-timestamped, reorder-tolerant remote-ship DRAW history.
    /// Visual only: aim, targeting, collision and outbound state stay on wire truth.</summary>
    public const string RemoteTimelineKey = "remoteTimeline";

    /// <summary>The radial-visibility range in metres (native's dead-ahead
    /// distance, <c>WinTrek/WinTrek.cpp:323</c>).</summary>
    public const string ViewRangeKey = "viewRange";

    public const string SubtleDustKey = "subtleDust";
    public const string SimStarsKey = "simStars";
    public const string SimGlareKey = "simGlare";
    public const string StarStreaksKey = "starStreaks";
    /// <summary>P984 — the linear HDR scene pipeline: render the 3-D scene into a
    /// floating-point target, keep the lit content linear and apply ONE output
    /// transform before the HUD. Dotted key: the <c>space.</c> namespace groups
    /// the 3-D look flags (this one and P985's <c>space.simPalette</c>), so the
    /// profile reads <c>visuals.space.hdrPipeline</c>. The profile group itself
    /// stays flat; the dot is just part of the key.</summary>
    public const string HdrPipelineKey = "space.hdrPipeline";

    /// <summary>P984 — pick the ACES approximation instead of the neutral curve in
    /// the single output transform (comparison switch; only meaningful when
    /// <see cref="HdrPipelineKey"/> is on).</summary>
    public const string HdrAcesKey = "space.hdrAces";

    /// <summary>SU1 — a glowing sun chosen per sector, hidden by what stands in front of it, with light over the scene and bright rims
    /// on hulls against it. Replaces the simple sun of the procedural sky and the flare of the black one. Native draws eight
    /// flat, additive flare pictures without testing what covers the sun (<c>effect/efimage.cpp:573-760</c>). See <see cref="Sky.SunLook"/>.</summary>
    public const string SunKey = "space.sun";

    /// <summary>SK2 — ships, stations and asteroids are lit by the computed sky of their sector instead of native's flat ambient and
    /// constant blue second light (<c>Igc/clusterIGC.h:321-334</c>). Needs the procedural sky and HD lighting. See
    /// <see cref="Sky.HullLight"/>.</summary>
    public const string SkyLightKey = "space.skyLight";

    /// <summary>SK3B — the sector's planet as a real globe with ground, clouds, air and night side, lit by the sector's sun. Native draws a
    /// flat, unlit picture that faces the camera (<c>effect/efimage.cpp:528-565</c>). Needs the procedural sky, and the private planet
    /// pack for more than native's picture. See <see cref="Sky.PlanetLook"/>.</summary>
    public const string PlanetsKey = "space.planets";

    /// <summary>Lightning in the clouds of some sectors' skies (<see cref="Sky.SkyStorm"/>). Native's sky never changes.</summary>
    public const string SkyLightningKey = "space.lightning";

    /// <summary>Huge rocks that circle in the sky and pass the sun, mostly covering a part of it (<see cref="Sky.SkyBody"/>). Native has nothing like it.</summary>
    public const string EclipsesKey = "space.eclipses";

    /// <summary>LA1 — the sky the player flies in also stands behind the main menu, its pages and the server list, darker under pages of text.
    /// Native draws the artwork of its intro screen there (<c>WinTrek/introscreen.cpp:1184</c>). The player's own <c>menu.jpg</c> comes first. Not in the browser.</summary>
    public const string MenuSkyKey = "menu.sky";

    /// <summary>LA1 — the painted picture that comes with the game stands behind the main menu, its pages and the server list instead of the
    /// sky. The player's own <c>menu.jpg</c> comes first. Not in the original's look, a headset or the browser.</summary>
    public const string MenuPictureKey = "menu.picture";

    /// <summary>P989 — the FS2-Open-flavoured "sim" colour grade: the filmic
    /// (ACES-approximate) curve at exposure 0.9 with world saturation 0.75 and a
    /// restrained bloom (threshold 1.2 linear, contribution 0.08). It DRIVES the
    /// existing single output transform — no new pass — and is a no-op unless
    /// <see cref="HdrPipelineKey"/> really produced the float scene target.
    /// Starting values are <c>docs/reports/FS2OPEN_STUDY_P978.md</c> §5.3 (saturation
    /// tuned 0.85 -> 0.75, see <see cref="SimPalette.Saturation"/>); they
    /// are OUR scene's tuning, not SCP's content-unit constants.</summary>
    public const string SimPaletteKey = "space.simPalette";

    /// <summary>P997 review — retire the construction shell the moment the finished
    /// station (or the rock's retirement) arrives. OFF = native: the station is
    /// created at the start of the shrink phase and the shell keeps shrinking and
    /// fading around it until <c>m_timeComplete</c>
    /// (<c>Igc/buildingeffectigc.h:160-183,310-358</c>, <c>clintlib/appmsg.cpp:1692-1718</c>).</summary>
    public const string ConstructionHandoffKey = "constructionHandoff";

    /// <summary>P1014 — three-column loadout presentation, sharing ShopModel.
    /// Default ON since 2026-11-16 (Domingo playtested it: "i like the new screen,
    /// i think they should be the default"); OFF restores the native-layout loadout.</summary>
    public const string LoadoutV2Key = "hangar.loadoutV2";

    /// <summary>MA-010, MA-011 — one sentence in the loadout screen that says what the ship or part under the pointer or the
    /// focus is for (<see cref="ShopTexts"/>). OFF = as before: native shows only its own item description.</summary>
    public const string ItemPurposeKey = "hangar.itemPurpose";

    /// <summary>P1035 — the Jet military vector HUD skin (P972 §4). Default OFF
    /// while Jet is built story by story (P1035–P1043): with the flag off Jet is
    /// not in the Shift+F12 cycle and <c>Request("jet")</c> refuses; a persisted
    /// <c>"Skin":"jet"</c> displays Modern without rewriting the saved value.
    /// Visual only: the skin is presentation and never changes a game rule.</summary>
    public const string JetSkinKey = "hud.jetSkin";

    /// <summary>Ships always drawn at full detail: no far-tier sprite (the port's
    /// P628 addition) and no native LODGeo reduction (native selects a simpler
    /// mesh by projected pixel radius, thinggeo.cpp:1618-1624). Default ON since
    /// 2026-11-20 (Domingo: distant sprite ships "look weird"; 2026-11-19: "i dont
    /// want it to hide any detail"); OFF restores the native/P628 path. Visual only.</summary>
    public const string ShipFullDetailKey = "ships.fullDetail";
    /// <summary>NB1 — text, marker and voice for an enemy Nova Bomb in the sector.</summary>
    public const string BombWarningKey = "hud.bombWarning";

    /// <summary>PF1 — the flower in a neutral colour while a missile fired now would reach the target from beyond the lock range. Off by
    /// default: native shows nothing there (<c>Igc/magazineigc.cpp:134-143</c>). It changes the picture only.</summary>
    public const string PreLockKey = "hud.preLock";

    /// <summary>P1107 — the compact Modern HUD: one font step smaller for the
    /// secondary labels/readouts, smaller and thinner own-status rings with the
    /// percentage centred inside, a tightened gauge cluster and slim horizontal
    /// target-pane hull/shield bars instead of ring gauges. Modern only (Classic
    /// never reads it); default ON since 2026-11-28 (Domingo approved it in flight).</summary>
    public const string CompactHudKey = "compactHud";

    // P1123 — custom aleph visuals; native bomb star swell is unconditional.
    public const string AlephGlimpseKey = "aleph.glimpse";
    public const string AlephTransitSwellKey = "aleph.transitSwell";
    public const string AlephBombPulseKey = "aleph.bombPulse";

    /// <summary>AL1 — the shape of the alephs: <see cref="AlephLook"/>. <c>classic</c> is the P562 funnel, unchanged; a, b
    /// and c are the port's own. Default <c>a</c> since 2026-12-24 (AL2: the owner chose it). Looks only: place, size, direction and the area that takes a ship through do not
    /// read it. The bomb countdown (<c>effect/alephgeo.cpp:157-186</c>) runs in all of them.</summary>
    public const string AlephLookKey = "aleph.look";

    /// <summary>FX4 — how weapon shots are drawn: <see cref="ShotLook"/>. <c>classic</c> is native's own picture of each
    /// projectile type (<c>Igc/projectileIGC.cpp:50-80</c>), unchanged; a and b are the port's own. Looks only: where a shot
    /// is, how long it lives and from how far it is drawn do not read it. Desktop only: the browser has no such row.</summary>
    public const string ShotLookKey = "shots.look";

    /// <summary>FX5 — how the bolts of the laser cannons (Lsr Can and Mini-LC, native models <c>dn_ptlascan1</c> and
    /// <c>dn_ptlascan2</c>, <c>Igc/projectileIGC.cpp:50-56</c>) are drawn: <see cref="LaserCannonLook"/>. <c>standard</c> follows
    /// <see cref="ShotLookKey"/>; a and b are the port's own. Looks only, desktop only, like that one.</summary>
    public const string LaserCannonLookKey = "laserCannon.look";

    /// <summary>FX3 — how a shield hit looks: <see cref="ShieldHitLook"/>. <c>classic</c> is native's lens (NG2B, NG2C), unchanged; a
    /// and b are the port's own, on the same shield shape. When, where and how long a hit shows, and four at most on a ship
    /// (<c>WinTrek/trekigc.cpp:1626</c>), do not read it.</summary>
    public const string ShieldHitsLookKey = "shieldHits.look";

    /// <summary>FX3 — how a mining ship's beam looks: <see cref="MiningBeamLook"/>. <c>classic</c> is native's bolt (MB1,
    /// <c>effect/efgeo.cpp:858-980</c>), unchanged; a and b are the port's own. Which ships show one does not read it.</summary>
    public const string MiningBeamLookKey = "miningBeam.look";

    /// <summary>BP1 — how a booster's exhaust looks: <see cref="BoosterLook"/>. <c>standard</c> is the port's picture since P358;
    /// <c>classic</c> is native's (<c>effect/thinggeo.cpp:758-917</c>), where a hull without an exhaust frame shows nothing; a and b
    /// are the port's own. Which ships have one, thrust, fuel and sound do not read it. Desktop only.</summary>
    public const string BoosterLookKey = "booster.look";
    /// <summary>HH1 — how a hit that reaches the hull looks: <see cref="HullHitLook"/>. <c>classic</c> is native's flash and two bits
    /// (<c>effect/thinggeo.cpp:1324-1345</c>); a is the port's own. Which hits show does not read it. Desktop only.</summary>
    public const string HullHitsLookKey = "hullHits.look";
    /// <summary>IB1 — what a hit throws off an asteroid: <c>classic</c> is native's flash and two bits
    /// (<c>effect/thinggeo.cpp:1324-1345</c>); <c>a</c> is <see cref="RockHitRenderer"/>. Which hits show does not read it. Desktop only.</summary>
    public const string RockHitsLookKey = "rockHits.look";
    /// <summary>The shock ring of a destroyed base: <c>classic</c> is native's; <c>a</c> is <see cref="HeavyShockRing"/>.</summary>
    public const string StationRingLookKey = "stationRing.look";
    /// <summary>UL1 — how an explosion lights the hulls and rocks around it (<see cref="EffectLights.Film"/>): <c>standard</c> is the
    /// port's brief glow close by; <c>a</c> burns as long as the fire and reaches by its size. Needs HD lighting. Desktop only.</summary>
    public const string ExplosionLightKey = "explosions.light";
    /// <summary>UL2 — the fire itself: <c>standard</c> is the hybrid's, <c>a</c> has folds of a fixed size and shades its own smoke. Its
    /// size and times are native's in both. Desktop only.</summary>
    public const string ExplosionFireKey = "explosions.fire";
    /// <summary>UL2 — the end of a base: <c>standard</c> is one blast, <c>a</c> adds small ones on its hull before and after it
    /// (<see cref="BaseEndBlasts"/>). For looks only. Desktop only.</summary>
    public const string ExplosionBaseKey = "explosions.base";
    /// <summary>UL2 — the pieces a blast throws out: <c>standard</c> is flat dark plates, <c>a</c> solid lit ones with glowing torn edges
    /// (<see cref="WreckPieces"/>). Desktop only.</summary>
    public const string ExplosionDebrisKey = "explosions.debris";
    /// <summary>SP2 — the sounds of ordinary blasts: <c>standard</c> is the original's three waves, <c>a</c> the port's own
    /// (<c>BlastSounds</c>), several for each size. Desktop only.</summary>
    public const string ExplosionSoundKey = "explosions.sound";
    /// <summary>RS1 — the Aleph Resonators, the heaviest missiles and the Nova Bomb: <see cref="HeavyWeaponsLook"/>.</summary>
    public const string HeavyWeaponsLookKey = "heavyWeapons.look";

    /// <summary>DF1 — what the screen does when your own ship is hit: <see cref="DamageFlashLook"/>. All choices are the port's own;
    /// native only blinks the gauges, and they blink with every choice.</summary>
    public const string DamageFlashLookKey = "damageFlash.look";

    /// <summary>NL1 — how the lights of ships, probes and stations are drawn: <see cref="ModelLightsLook"/>. Which lights there
    /// are, where, in what colour and when they flash is native's in every choice.</summary>
    public const string ModelLightsLookKey = "modelLights.look";

    /// <summary>FA1 — the faction's own picture behind the loadout and the team lobby: <see cref="FactionArtLook"/>. Native shows one on both
    /// (<c>WinTrek/load.cpp:845-858</c>, <c>WinTrek/teamscreen.cpp:2479-2491</c>). Desktop only: the browser's art has none of them.</summary>
    public const string FactionArtLookKey = "factionArt.look";

    /// <summary>LV1 — the view from outside when your ship leaves a station: <see cref="LaunchViewLook"/>. <c>off</c> is the port before
    /// LV1; <c>classic</c> is native's (<c>WinTrek/trekigc.cpp:2917-2925</c>); a and b are the port's own. The ship flies the same with
    /// each. Not in the browser.</summary>
    public const string LaunchViewKey = "launchView";

    /// <summary>FS1 — when the fall of a base ends the match, its last seconds are shown again from outside before the result. Native goes
    /// straight to the result. Not in the browser or in VR.</summary>
    public const string FinalShotKey = "finalShot";

    /// <summary>SM1 — the marks on the sector map: <see cref="SectorMapLook"/>. <c>classic</c> is native's (<c>WinTrek/sectormap.cpp:1101-1265</c>);
    /// <c>a</c> says the same with plates and numbers. Also in the browser.</summary>
    public const string SectorMapLookKey = "sectorMap.look";

    /// <summary>P1154 — one motion-trail ribbon per engine instead of the single native
    /// ribbon. Native builds exactly ONE <c>TrailGeo</c> per ship, anchored at the model's
    /// first frame named <c>"trail"</c> (<c>effect/thinggeo.cpp:921-954</c>), so a
    /// three-engine hull shows one ribbon. ON draws one ribbon at every distinct
    /// <c>"thrust"</c> frame — the frames native itself draws nozzle glows at
    /// (<c>thinggeo.cpp:1426-1443</c>) — with the per-ribbon half-width capped so the
    /// set is never wider than the native ribbon and neighbours never overlap. Ships with
    /// fewer than 2 or more than 4 distinct thrust frames keep the single native ribbon
    /// (cost cap). Visual only: a game rule never reads it.</summary>
    public const string TrailPerEngineKey = "trail.perEngine";

    /// <summary>TS1 — a young motion trail fades out at its real end, and a trail fades where it passes close to the camera.
    /// Native takes 1/16 off per section however many there are (<c>effect/efgeo.cpp:570-592</c>), so a trail younger than
    /// eight seconds, for example after an aleph, stops in a bright straight line. A full trail is the same either way.
    /// Off is native's trail.</summary>
    public const string TrailSoftEndKey = "trail.softEnd";

    /// <summary>NG4 — engine glows with a halo in the ship's side colour behind a hot core. Native's glow
    /// colour is a thrust ramp shared by every side (<c>effect/thinggeo.cpp:440-460</c>), which is what OFF
    /// draws. Ships only; see <see cref="EngineFactionGlow"/>.</summary>
    public const string EngineFactionTintKey = "engine.factionTint";

    /// <summary>NG4B/NG4C — the thrust keys drive the engine glow: forward raises it, backward turns it off,
    /// and every change takes about half a second. Native's glow follows the throttle axis only, at once
    /// (<c>WinTrek/WinTrek.cpp:8008</c>; the afterburner forces 1, <c>effect/thinggeo.cpp:449-451</c>), which
    /// is what OFF draws. Reads the movement buttons every viewer already receives in the ship's state; see
    /// <see cref="ShipEffectRules.ThrustGlow"/> and <see cref="EngineGlowRamp"/>.</summary>
    public const string EngineGlowFromThrustKey = "engine.glowFromThrust";

    /// <summary>NG4C — the engine glow moves to a new throttle level in about 0.3 s. Native changes it at once
    /// (<c>effect/thinggeo.cpp:469-477</c>). Display only; see <see cref="EngineGlowRamp"/>.</summary>
    public const string EngineGlowFadeKey = "engine.glowFade";

    /// <summary>EG1 — a lit half sphere comes out of every engine, under native's star (<c>effect/thinggeo.cpp:1419-1443</c>): see
    /// <see cref="EngineBulb"/>. Ships only. Desktop only: the browser has no such row. It took the place of NG4C's
    /// <c>engine.nozzleGlow</c>, under a new name, because every profile saved before has that one as off.</summary>
    public const string EngineHalfSphereKey = "engine.halfSphere";

    /// <summary>FX1 — sparks, smoke and debris thrown out by explosions. Native has no
    /// ejecta (effect/explosion.cpp:149-202 draws decals and the shock ring only). Effective
    /// only on the Volumetric effects tier: <see cref="ExplosionEjectaActive"/>.</summary>
    public const string ExplosionEjectaKey = "explosions.ejecta";
#if SMALLGAME
    private const bool EjectaByDefault = false;
#else
    private const bool EjectaByDefault = true;
#endif

    /// <summary>FX1 — the ejecta rule. HX1 — Low detail has the fire without the sparks, smoke and debris.</summary>
    public static bool ExplosionEjectaActive(VisualOptions visuals, EffectsQuality quality, EffectsDetail detail) =>
        detail != EffectsDetail.Low && ExplosionFireActive(visuals, quality);

    /// <summary>DW1 — damaged remodelled ships show panel seams, then edge wear, then molten cracks,
    /// step by step with their native damage smoke. PBR lighting and an HD pack with damage masks
    /// only; native hulls keep one texture at any hull strength.</summary>
    public const string ShipDamageWearKey = "ships.damageWear";

    /// <summary>DW1 — the same for stations.</summary>
    public const string StationDamageWearKey = "stations.damageWear";

    /// <summary>AS2 — remodelled asteroids from the remodel pack, wherever it has one. Native draws a rock from
    /// its own model and texture (<c>Igc/asteroidigc.cpp:33</c>), which is what OFF draws. Looks only: position,
    /// radius, collision and spin stay native. See <see cref="RemodelledRocks"/>.</summary>
    public const string AsteroidRemodelKey = "asteroids.remodel";

    /// <summary>MA027 — a plain cabin around the pilot in the cockpit view: canopy rails, a low console and side
    /// frames. Native hides the own hull there and draws nothing instead
    /// (<c>WinTrek/WinTrek.cpp:7297-7300</c>), which is what OFF draws. The cabin gives way to everything in the
    /// scene and on the HUD, and a frame whose protection cannot be worked out has none: see
    /// <see cref="CockpitFootprints"/> and <see cref="CockpitInteriorGate"/>. Not in VR or the browser.</summary>
    public const string CockpitInteriorKey = "cockpit-interior";

    /// <summary>MA028 — one display on the console of that cabin with a copy of the own ship's gauges and active
    /// weapon. Without the cabin it does nothing. The HUD keeps every value. See <see cref="CockpitDisplay"/>.</summary>
    public const string CockpitDisplaysKey = "cockpit-displays";

    /// <summary>P1164 — the Crystal Lance (crystal race, not native): projectile types whose texture is
    /// <see cref="Allegiance.Core.Visual.ProjectileVisual.LaserStreakTexture"/> draw as a red beam with a
    /// white-hot core, fire once per press and are drawn from the server's round. No stock projectile uses
    /// that texture. OFF draws such a round as the plain tracer box. See <see cref="CrystalLanceBeams"/>.</summary>
    public const string CrystalLanceKey = "crystalLance";

    /// <summary>SI1 — the HUD marker of a ship that comes into sight fades in over about 0.3 s. Native shows it at
    /// full strength in its first frame (<c>WinTrek/WinTrek.cpp:7969,8047</c>), which is what OFF draws. Marker only:
    /// the model, the sound and targeting are never held back. See <see cref="ContactMarkerFade"/>.</summary>
    public const string ContactMarkerFadeKey = "contacts.markerFade";

    /// <summary>Every flag, in options-page order.</summary>
    public static IReadOnlyList<VisualFlag> Definitions { get; } = new[]
    {
        new VisualFlag(
            RadialVisibilityKey,
            "Even view distance",
            "ships appear at the same distance in every direction, not suddenly at the edge",
            VisualFlagKind.Toggle,
            DefaultOn: true,
            Hotkey: 'R'),
        new VisualFlag(
            RemoteTimelineKey,
            "Smoother ship movement",
            "other ships move by the server's clock",
            VisualFlagKind.Toggle,
            Hotkey: 'M'),
        new VisualFlag(
            ViewRangeKey,
            "View distance",
            "how far away ships are still drawn",
            VisualFlagKind.Range,
            DefaultValue: 10000f,
            MinValue: 1000f,
            MaxValue: 50000f,
            Step: 1000f),
        new VisualFlag(SubtleDustKey, "Faint dust", "fine dust around the ship; needs Space dust", VisualFlagKind.Toggle, DefaultOn: true, Hotkey: 'S'),
        new VisualFlag(SimStarsKey, "Realistic stars", "few, white stars, infinitely far away", VisualFlagKind.Toggle, DefaultOn: true, Hotkey: 'T'),
        new VisualFlag(SimGlareKey, "Soft sun glare", "a small sun with a gentle flare", VisualFlagKind.Toggle, DefaultOn: true, Hotkey: 'G'),
        new VisualFlag(StarStreaksKey, "Star streaks", "short star tails while the view turns", VisualFlagKind.Toggle, DefaultOn: true, Hotkey: 'K'),
        // P984 — the HDR foundation (default ON since 2026-11-09; switching it off
        // restores the 8-bit native path). The ACES row is a comparison switch, so it is listed
        // right after the pipeline it belongs to.
        new VisualFlag(
            HdrPipelineKey,
            "Wide light range (HDR)",
            "keeps detail in very bright and very dark parts",
            VisualFlagKind.Toggle,
            DefaultOn: true,
            Hotkey: 'H'),
        new VisualFlag(
            HdrAcesKey,
            "Film-like contrast",
            "stronger contrast, as in films",
            VisualFlagKind.Toggle,
            Hotkey: 'A',
            RequiresKey: HdrPipelineKey),
        // P989 — the sim grade rides the SAME output transform (and the same
        // bloom pass) the HDR foundation built, so it is a toggle, not a new
        // renderer. 'P' is the one free Visuals-page hotkey left.
        new VisualFlag(
            SimPaletteKey,
            "Muted colours",
            "calmer colours with less glow",
            VisualFlagKind.Toggle,
            Hotkey: 'P',
            RequiresKey: HdrPipelineKey),
        // SU1 — on since SK3F: the owner chose it for everyone on 2026-12-27.
        new VisualFlag(
            SunKey,
            "New sun",
            "a glowing sun per sector that ships and rocks can hide (new and black sky)",
            VisualFlagKind.Toggle,
            DefaultOn: true),
        // SK2 — on since SK3F.
        new VisualFlag(
            SkyLightKey,
            "Light from the sky",
            "the sky colours ships, stations and rocks (needs the new sky and Detailed lighting)",
            VisualFlagKind.Toggle,
            DefaultOn: true),
        // SK3B — on since SK3F.
        new VisualFlag(
            PlanetsKey,
            "Planets",
            "the sector's planet as a real globe with a night side (new sky only)",
            VisualFlagKind.Toggle,
            DefaultOn: true),
        // Asked for by the owner on 2026-12-30.
        new VisualFlag(
            SkyLightningKey,
            "Lightning in the sky",
            "far-off storms flash in the clouds of some sectors (new sky only)",
            VisualFlagKind.Toggle),
        // Asked for by the owner on 2026-12-30.
        new VisualFlag(
            EclipsesKey,
            "Eclipses",
            "huge rocks circle in the sky and pass the sun (needs the new sky and the new sun)",
            VisualFlagKind.Toggle),
        // LA1 — on: the owner chose the picture for everyone on 2026-12-28.
        new VisualFlag(
            MenuPictureKey,
            "Picture behind the menu",
            "a fighter and an aleph behind the menu; off shows the sky",
            VisualFlagKind.Toggle,
            DefaultOn: true),
        // LA1 — on: the owner asked for a sky there on 2026-12-28.
        new VisualFlag(
            MenuSkyKey,
            "Sky behind the menu",
            "the main menu and its pages stand before the sky, not before black",
            VisualFlagKind.Toggle,
            DefaultOn: true),
        // P997 review — native keeps the 10 s shrink tail around the new station.
        new VisualFlag(
            ConstructionHandoffKey,
            "Quick construction finish",
            "the building shell disappears as soon as the station is there",
            VisualFlagKind.Toggle,
            Hotkey: 'B'),
        new VisualFlag(
            LoadoutV2Key,
            "New loadout screen",
            "ships, parts and equipment side by side",
            VisualFlagKind.Toggle,
            DefaultOn: true),
        // MA-010 — shown by the Loadout V2 screen only.
        new VisualFlag(
            ItemPurposeKey,
            "What is this for?",
            "one sentence in the shop: when to pick this ship or part (Iron Coalition)",
            VisualFlagKind.Toggle,
            RequiresKey: LoadoutV2Key),
        // P1035 — the Jet skin itself; OFF until the Jet epic's release gate.
        new VisualFlag(
            JetSkinKey,
            "Jet HUD",
            "military vector HUD — in development",
            VisualFlagKind.Toggle),
        new VisualFlag(
            ShipFullDetailKey,
            "Full detail far away",
            "distant ships never become simpler shapes",
            VisualFlagKind.Toggle,
            DefaultOn: true),
        // NB1 — on by default: the owner asked for it on 2026-12-25. Native gives no warning.
        new VisualFlag(BombWarningKey, "Nova Bomb warning", "text, flashing marker and red alert voice for an enemy Nova Bomb in your sector",
            VisualFlagKind.Toggle, DefaultOn: true),
        // PF1 — asked for by the owner on 2026-12-26. Native shows its flower from the range of a ship at rest.
        new VisualFlag(PreLockKey, "Missile pre-lock", "the target flower in white when a missile would already reach",
            VisualFlagKind.Toggle),
        // P1123 — independent enhancements, all off by default.
        new VisualFlag(AlephGlimpseKey, "View through alephs", "the sky behind, and a flash when you pass",
            VisualFlagKind.Toggle, DefaultOn: false, Hotkey: 'L'),
        new VisualFlag(AlephTransitSwellKey, "Aleph swells on passage", "its star grows when a visible ship passes",
            VisualFlagKind.Toggle, DefaultOn: false, Hotkey: 'W'),
        new VisualFlag(AlephBombPulseKey, "Aleph bomb warning", "the funnel pulses red while a bomb counts down",
            VisualFlagKind.Toggle, DefaultOn: false, Hotkey: 'E'),
        // AL1 — native has one aleph (effect/alephgeo.cpp); the classic choice is the port's P562 picture of it.
        // AL2 — a is the default. The order stays: it is the order of AlephLook, of the options row and of Alt+Y.
        new VisualFlag(AlephLookKey, "Aleph look", "a deep funnel, a gas spiral or bent space; Alt+Y in flight",
            VisualFlagKind.Choice, Hotkey: 'Y', Choices: ["classic", "a", "b", "c"], DefaultChoice: "a", ChoiceNames: ["Original", "New", "Gas spiral", "Bent space"]),
#if !SMALLGAME
        // FX4 — a is the default: the owner chose it on 2026-12-24. Classic and b stay for the player to choose.
        new VisualFlag(ShotLookKey, "Weapon shots", "new: electric; or flowing plasma; Alt+O in flight",
            VisualFlagKind.Choice, Choices: ["classic", "a", "b"], DefaultChoice: "a", ChoiceNames: ["Original", "New", "Flowing plasma"]),
        // FX5 — a is the default: the owner chose it on 2026-12-24. The order is that of LaserCannonLook. No key: the help page has no room for one more line.
        new VisualFlag(LaserCannonLookKey, "Laser cannon", "bolts of big ships; new: electric; or boiling plasma",
            VisualFlagKind.Choice, Choices: ["standard", "a", "b"], DefaultChoice: "a", ChoiceNames: ["Like weapon shots", "New", "Boiling plasma"]),
        // FX3 — a is the default: the owner chose both on 2026-12-24. The order is that of ShieldHitLook and MiningBeamLook, and of Alt+H and Alt+D.
        new VisualFlag(ShieldHitsLookKey, "Shield hits", "new: glowing cells; or ripples; Alt+H in flight",
            VisualFlagKind.Choice, Choices: ["classic", "a", "b"], DefaultChoice: "a", ChoiceNames: ["Original", "New", "Ripples"]),
        new VisualFlag(MiningBeamLookKey, "Mining beam", "new: a blue arc; or a golden drill; Alt+D in flight",
            VisualFlagKind.Choice, Choices: ["classic", "a", "b"], DefaultChoice: "a", ChoiceNames: ["Original", "New", "Golden drill"]),
        // DF1 — the owner asked for a better one on 2026-12-24. The order is that of DamageFlashLook.
        new VisualFlag(DamageFlashLookKey, "Damage flash", "when your ship is hit; the original showed nothing",
            VisualFlagKind.Choice, Choices: ["full", "edge", "off"], DefaultChoice: "edge", ChoiceNames: ["Whole view red", "Red edges", "Off"]),
        // BP1 — a is the default: the owner chose it on 2026-12-24. The order is that of BoosterLook.
        new VisualFlag(BoosterLookKey, "Booster exhaust", "original: none on some ships; new: a clean jet",
            VisualFlagKind.Choice, Choices: ["standard", "classic", "a", "b"], DefaultChoice: "a", ChoiceNames: ["One plume", "Original", "New", "Wild flames"]),
        // HH1 — the order is that of HullHitLook. No key: the help page has no room for one more line.
        new VisualFlag(HullHitsLookKey, "Hull hits", "with the shield down; new: sparks and electric arcs",
            VisualFlagKind.Choice, Choices: ["classic", "a"], DefaultChoice: "classic", ChoiceNames: ["Original", "New"]),
        // IB1 — chosen by the owner on 2026-12-31 out of six.
        new VisualFlag(RockHitsLookKey, "Asteroid hits", "new: stones of the rock itself, dust and short sparks",
            VisualFlagKind.Choice, Choices: ["classic", "a"], DefaultChoice: "classic", ChoiceNames: ["Original", "New"]),
        // Asked for by the owner on 2026-12-26.
        new VisualFlag(StationRingLookKey, "Base blast ring", "the shock ring of a destroyed base; new: larger",
            VisualFlagKind.Choice, Choices: ["classic", "a"], DefaultChoice: "classic", ChoiceNames: ["Original", "New"]),
        // UL1 — asked for by the owner on 2026-12-30, the first part of an Ultra look.
        new VisualFlag(ExplosionLightKey, "Explosion light", "on ships, bases and rocks; new: far, as long as the fire",
            VisualFlagKind.Choice, Choices: ["standard", "a"], DefaultChoice: "standard", ChoiceNames: ["Brief glow", "New"]),
        // UL2 — asked for by the owner on 2026-12-30, the second part of an Ultra look.
        new VisualFlag(ExplosionFireKey, "Explosion fire", "new: finer folds the larger the blast, darker smoke",
            VisualFlagKind.Choice, Choices: ["standard", "a"], DefaultChoice: "standard", ChoiceNames: ["Standard", "New"]),
        new VisualFlag(ExplosionBaseKey, "Base breaking up", "new: small blasts on it before and after the big one",
            VisualFlagKind.Choice, Choices: ["standard", "a"], DefaultChoice: "standard", ChoiceNames: ["One blast", "New"]),
        new VisualFlag(ExplosionDebrisKey, "Explosion debris", "new: solid pieces of hull, their torn edges glow",
            VisualFlagKind.Choice, Choices: ["standard", "a"], DefaultChoice: "standard", ChoiceNames: ["Flat", "New"]),
        // SP2 — a is the default: the owner chose it on 2026-12-31. The order is that of BlastSounds.Characters.
        new VisualFlag(ExplosionSoundKey, "Explosion sounds", "new: own ones for ships, rocks and bases",
            VisualFlagKind.Choice, Choices: ["standard", "a"], DefaultChoice: "a", ChoiceNames: ["Original", "New"]),
        // RS1 — native draws them like any missile or probe. The order is that of HeavyWeaponsLook.
        new VisualFlag(HeavyWeaponsLookKey, "Big weapons", "new: Resonators, anti-base missiles, Nova Bombs glow",
            VisualFlagKind.Choice, Choices: ["classic", "a"], DefaultChoice: "classic", ChoiceNames: ["Original", "New"]),
        // NL1 — a is the default: the owner chose it on 2026-12-25. The order is that of ModelLightsLook.
        new VisualFlag(ModelLightsLookKey, "Ship lights", "new: small lamps on ships, probes and bases",
            VisualFlagKind.Choice, Choices: ["classic", "a", "b"], DefaultChoice: "a", ChoiceNames: ["Original", "New", "New, stronger"]),
        // FA1 — a is the default: the owner chose it on 2026-12-25. The order is that of FactionArtLook.
        new VisualFlag(FactionArtLookKey, "Faction art", "your faction's emblem behind loadout and lobby",
            VisualFlagKind.Choice, Choices: ["off", "classic", "a", "b"], DefaultChoice: "a", ChoiceNames: ["Off", "Original", "New", "New, brighter"]),
        // LV1 — a is the default: the owner chose it on 2026-12-25; classic is the original's. The order is that of LaunchViewLook.
        new VisualFlag(LaunchViewKey, "Launch view", "leaving a base, seen from outside; new: a swing round",
            VisualFlagKind.Choice, Choices: ["off", "classic", "a", "b"], DefaultChoice: "a", ChoiceNames: ["Off", "Original", "New", "Fly-by"]),
        // FS1 — asked for by the owner on 2026-12-26; on for everyone, in every look, since 2026-12-28.
        new VisualFlag(FinalShotKey, "Final shot", "a replay of what decided the match, before the result",
            VisualFlagKind.Toggle, DefaultOn: true),
#endif
        // SM1 — a: the owner chose it on 2026-12-25. The order is that of SectorMapLook.
        new VisualFlag(SectorMapLookKey, "Sector map", "new: plates with the number of ships instead of dots",
            VisualFlagKind.Choice, Choices: ["classic", "a"], DefaultChoice: "a", ChoiceNames: ["Original", "New"]),
        // P1154 — native draws ONE trail ribbon per ship; this draws one per engine.
        new VisualFlag(
            TrailPerEngineKey,
            "Trail for each engine",
            "one trail for each engine instead of one for the ship",
            VisualFlagKind.Toggle,
            Hotkey: 'N'),
        // TS1 — on: the owner asked for it on 2026-12-26; off is native's hard end.
        new VisualFlag(TrailSoftEndKey, "Soft trail end", "a new trail fades out at its end and near the camera",
            VisualFlagKind.Toggle, DefaultOn: true),
        // NG4 — native's glow colour depends on thrust only.
        new VisualFlag(
            EngineFactionTintKey,
            "Engine glow in side colour",
            "a halo in the colour of the ship's side",
            VisualFlagKind.Toggle,
            // Domingo 2026-12-22 approved it from the NG4 captures.
            DefaultOn: true,
            Hotkey: 'F'),
        // NG4B — native's glow ignores the thrust keys.
        new VisualFlag(
            EngineGlowFromThrustKey,
            "Engine glow follows thrust",
            "forward makes the engines brighter, backward darker",
            VisualFlagKind.Toggle,
            Hotkey: 'O'),
        // NG4C — native changes the glow at once.
        new VisualFlag(
            EngineGlowFadeKey,
            "Engine glow fades",
            "the glow changes smoothly instead of jumping",
            VisualFlagKind.Toggle,
            Hotkey: 'I'),
#if !SMALLGAME
        // EG1 — native lights nothing in the opening of an engine. On: the owner chose it on 2026-12-28.
        new VisualFlag(
            EngineHalfSphereKey,
            "Engine half spheres",
            "a half sphere of light comes out of every engine",
            VisualFlagKind.Toggle,
            DefaultOn: true,
            Hotkey: 'Z'),
#endif
        // FX1 — native explosions throw nothing outward. HX1 — on since 2026-12-28: the owner chose it for the new look. The
        // browser build keeps it off until its cost is measured there.
        new VisualFlag(
            ExplosionEjectaKey,
            "Explosion sparks and debris",
            "explosions throw out sparks, smoke and debris (needs the new explosions)",
            VisualFlagKind.Toggle,
            DefaultOn: EjectaByDefault,
            Hotkey: 'J'),
        // DW1 — native hulls do not change with damage.
        new VisualFlag(
            ShipDamageWearKey,
            "Visible ship damage",
            "damage shows on remodelled hulls (needs Detailed lighting)",
            VisualFlagKind.Toggle),
        new VisualFlag(
            StationDamageWearKey,
            "Visible station damage",
            "damage shows on remodelled stations (needs Detailed lighting)",
            VisualFlagKind.Toggle),
        // AS2 — native rocks.
        new VisualFlag(
            AsteroidRemodelKey,
            "Remodelled asteroids",
            "detailed rocks from the remodel pack",
            VisualFlagKind.Toggle,
            DefaultOn: true,   // WL1 — part of the new look; nothing without a pack
            NeedsRockPack: true),
        // MA027 — native draws no cabin.
        new VisualFlag(
            CockpitInteriorKey,
            "Cockpit interior",
            "a plain cabin that never covers what you need to see",
            VisualFlagKind.Toggle),
        // MA028 — native has no cabin to put one in.
        new VisualFlag(
            CockpitDisplaysKey,
            "Cockpit display",
            "your gauges and weapon on the cabin's console (only while the cabin is drawn)",
            VisualFlagKind.Toggle,
            RequiresKey: CockpitInteriorKey),
        // P1164 — crystal race only; stock cores have no such projectile.
        new VisualFlag(
            CrystalLanceKey,
            "Crystal Lance beam",
            "crystal race laser: red beam, one shot per press",
            VisualFlagKind.Toggle),
        // SI1 — native shows a new contact's marker at once.
        new VisualFlag(
            ContactMarkerFadeKey,
            "New markers fade in",
            "the marker of a new ship appears softly; nothing else waits for it",
            VisualFlagKind.Toggle),
        // P1107 — a proportion/legibility pass for the Modern HUD. Visual only.
        new VisualFlag(
            CompactHudKey,
            "Compact HUD",
            "smaller Modern labels, neater gauges, bar-style target hull",
            VisualFlagKind.Toggle,
            // Domingo 2026-11-28 flew it on the 20v20 ("looks good", "make it the default
            // while using the modern hud"): the compact proportions are the Modern look.
            // OFF restores the pre-P1107 Modern layout; Classic never reads it.
            DefaultOn: true),
#if !SMALLGAME
        // CS1 — classic is the default: the owner chose it on 2026-12-25. The order is that of ChaffLook.
        new VisualFlag(ChaffLookKey, "Chaff", "new: a cloud of bright foil glints",
            VisualFlagKind.Choice, Choices: ["classic", "a"], DefaultChoice: "classic", ChoiceNames: ["Original", "New"]),
#endif
    };

    /// <summary>CS1 — how a chaff is drawn: <see cref="ChaffLook"/>. <c>classic</c> is native's picture at native's size
    /// (<c>Igc/chaffigc.cpp:42-85</c>); a is the port's own. How long it lives and what it does to a missile do not read it. Desktop only.</summary>
    public const string ChaffLookKey = "chaff.look";

    /// <summary>The row for <paramref name="key"/>, or null for an unknown key.</summary>
    public static VisualFlag? Find(string key)
    {
        // Indexed lookup avoids boxing the read-only list enumerator on every
        // default scene-option read in the browser interpreter (P1066).
        for (int i = 0; i < Definitions.Count; i++)
        {
            var definition = Definitions[i];
            if (string.Equals(definition.Key, key, StringComparison.OrdinalIgnoreCase))
                return definition;
        }
        return null;
    }

    /// <summary>HX1 — the fire that belongs to the ejecta: the flag is on and the Volumetric tier is live, at every detail.</summary>
    public static bool ExplosionFireActive(VisualOptions visuals, EffectsQuality quality) =>
        quality == EffectsQuality.Volumetric && visuals.IsOn(ExplosionEjectaKey);
}

/// <summary>
/// P979 — the live <c>visuals.*</c> state: the player-profile <c>visuals</c>
/// group (flat <c>key: value</c> object in <c>player.json</c>), the
/// <c>--visuals key=on,...</c> launch override, and the object the flight render
/// reads every frame (so an options-page toggle applies at once).
/// <para><b>Missing = the table default, unknown keys ignored.</b> A profile without
/// the group, or one carrying keys this build does not know, resolves to the
/// table defaults without an error. The launch override is the only place that
/// reports an unknown key (a console warning), because a hand-typed typo silently
/// doing nothing is worth saying out loud.</para>
/// </summary>
[JsonConverter(typeof(VisualOptionsJsonConverter))]
public sealed class VisualOptions
{
    private readonly Dictionary<string, bool> _toggles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, float> _numbers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The first flag's live value — the radial no-pop-in rule.</summary>
    public bool RadialVisibility => IsOn(VisualFlags.RadialVisibilityKey);

    /// <summary>The P985 remote-ship presentation timeline.</summary>
    public bool RemoteTimeline => IsOn(VisualFlags.RemoteTimelineKey);

    /// <summary>The radial rule's range in metres.</summary>
    public float ViewRange => Value(VisualFlags.ViewRangeKey);

    /// <summary>P984 — the linear HDR scene pipeline is requested.</summary>
    public bool HdrPipeline => IsOn(VisualFlags.HdrPipelineKey);

    /// <summary>P984 — the output transform uses ACES instead of neutral.</summary>
    public bool HdrAces => IsOn(VisualFlags.HdrAcesKey);

    /// <summary>P989 — the sim colour grade is requested (no-op unless the HDR
    /// pipeline really produced the float scene target: <see cref="SimPalette"/>).</summary>
    public bool SimPalette => IsOn(VisualFlags.SimPaletteKey);

    /// <summary>P1035 — the Jet HUD skin is exposed in the Shift+F12 cycle and to
    /// <c>Request("jet")</c>. Off while the skin is in development.</summary>
    public bool JetSkin => IsOn(VisualFlags.JetSkinKey);
    public bool ShipFullDetail => IsOn(VisualFlags.ShipFullDetailKey);

    /// <summary>P1107 — the compact Modern HUD (smaller secondary text, neater
    /// gauge rings, bar-style target hull/shield). Modern only.</summary>
    public bool CompactHud => IsOn(VisualFlags.CompactHudKey);

    /// <summary>P1154 — one motion-trail ribbon per engine (the native path draws one).</summary>
    public bool TrailPerEngine => IsOn(VisualFlags.TrailPerEngineKey);

    /// <summary>A toggle's live value; an unset/unknown key reads OFF.</summary>
    public bool IsOn(string key)
    {
        if (_toggles.TryGetValue(key, out bool on)) return on;
        return VisualFlags.Find(key)?.DefaultOn ?? false;
    }

    /// <summary>EG1 — the look these options were moved to when they were read from an older profile (<c>SavedLooks</c>).</summary>
    internal WholeLook? MovedTo { get; set; }

    /// <summary>A numeric value; an unset/unknown key reads the table default (0).</summary>
    public float Value(string key)
        => _numbers.TryGetValue(key, out float value) ? value : VisualFlags.Find(key)?.DefaultValue ?? 0f;

    /// <summary>AL1 — which of a choice's names is live, as an index; an unset key reads the
    /// table default (AL2).</summary>
    public int Choice(string key)
        => _numbers.TryGetValue(key, out float value) ? (int)value : VisualFlags.Find(key)?.DefaultChoiceIndex ?? 0;

    /// <summary>AL2 — true when this choice was made (or stored) and is not just the default.</summary>
    internal bool HasChoice(string key) => _numbers.ContainsKey(key);

    /// <summary>AL1 — pick a choice by index; an index outside the list goes back to "never chosen" (unknown keys ignored).</summary>
    public void SetChoice(string key, int index)
    {
        if (VisualFlags.Find(key) is not { Kind: VisualFlagKind.Choice, Choices: { } names } definition) return;
        if (index >= 0 && index < names.Length) _numbers[definition.Key] = index;
        else _numbers.Remove(definition.Key);
    }

    /// <summary>AL1 — the key of a live choice, as files and launch options have it; <see cref="DescribeValue"/> is what a player reads.</summary>
    internal static string ChoiceName(VisualFlag definition, VisualOptions? options)
        => definition.Choices![options?.Choice(definition.Key) ?? definition.DefaultChoiceIndex];

    private static int ChoiceIndex(VisualFlag definition, string? name)
        => Array.FindIndex(definition.Choices!, n => string.Equals(n, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Set a toggle (unknown keys are ignored).</summary>
    public void SetToggle(string key, bool on)
    {
        if (VisualFlags.Find(key) is not { Kind: VisualFlagKind.Toggle }) return;
        _toggles[key] = on;
    }

    /// <summary>Set a numeric value, clamped to the table's range (unknown keys ignored).</summary>
    public void SetValue(string key, float value)
    {
        if (VisualFlags.Find(key) is not { Kind: VisualFlagKind.Range } definition) return;
        if (!float.IsFinite(value)) value = definition.DefaultValue;
        _numbers[key] = Math.Clamp(value, definition.MinValue, definition.MaxValue);
    }

    /// <summary>A copy of this object (the profile value and the effective value
    /// must not alias: an unrelated preferences save must not persist a launch
    /// override into the profile).</summary>
    public VisualOptions Clone()
    {
        var copy = new VisualOptions();
        foreach (var (key, on) in _toggles) copy._toggles[key] = on;
        foreach (var (key, value) in _numbers) copy._numbers[key] = value;
        return copy;
    }

    /// <summary>
    /// Apply a launch override specification: comma-separated <c>key=value</c>
    /// pairs, e.g. <c>radialVisibility=on,viewRange=12000</c>. Toggle values are
    /// <c>on/off</c> (also <c>true/false/1/0</c>); a bare <c>key</c> means on.
    /// Unknown keys and malformed values are appended to
    /// <paramref name="warnings"/> and ignored.
    /// </summary>
    public void ApplySpec(string? spec, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(spec)) return;
        foreach (var raw in spec.Split(','))
        {
            string item = raw.Trim();
            if (item.Length == 0) continue;
            int eq = item.IndexOf('=');
            string key = (eq < 0 ? item : item[..eq]).Trim();
            string value = eq < 0 ? "on" : item[(eq + 1)..].Trim();
            var definition = VisualFlags.Find(key);
            if (definition is null)
            {
                warnings.Add($"--visuals: unknown key '{key}' (ignored)");
                continue;
            }
            if (definition.Kind == VisualFlagKind.Toggle)
            {
                if (TryParseToggle(value, out bool on))
                    SetToggle(definition.Key, on);
                else
                    warnings.Add($"--visuals: '{key}={value}' is not on/off (ignored)");
            }
            else if (definition.Kind == VisualFlagKind.Choice)
            {
                int index = ChoiceIndex(definition, value);
                if (index >= 0) SetChoice(definition.Key, index);
                else warnings.Add($"--visuals: '{key}={value}' is not one of {string.Join('/', definition.Choices!)} (ignored)");
            }
            else
            {
                if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                    || !float.IsFinite(number))
                {
                    warnings.Add($"--visuals: '{key}={value}' is not a number (ignored)");
                    continue;
                }
                if (number < definition.MinValue || number > definition.MaxValue)
                    warnings.Add($"--visuals: '{key}={number}' clamped to [{definition.MinValue:0}, {definition.MaxValue:0}]");
                SetValue(definition.Key, number);
            }
        }
    }

    /// <summary>Parse <paramref name="spec"/> into a fresh option set (all other
    /// flags at their table defaults).</summary>
    public static VisualOptions Parse(string? spec, out IReadOnlyList<string> warnings)
    {
        var options = new VisualOptions();
        var list = new List<string>();
        options.ApplySpec(spec, list);
        warnings = list;
        return options;
    }

    /// <summary>
    /// Resolve the effective options at startup: the profile group (or the table
    /// defaults when absent), then the launch override applied on top.
    /// </summary>
    public static VisualOptions Resolve(VisualOptions? profile, string? launchSpec, out IReadOnlyList<string> warnings)
    {
        var options = profile?.Clone() ?? new VisualOptions();
        var list = new List<string>();
        options.ApplySpec(launchSpec, list);
        warnings = list;
        return options;
    }

    /// <summary>The one-line startup log of every resolved flag.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        foreach (var definition in VisualFlags.Definitions)
            parts.Add(definition.Kind == VisualFlagKind.Toggle
                ? $"{definition.Key}={(IsOn(definition.Key) ? "on" : "off")}"
                : definition.Kind == VisualFlagKind.Choice ? $"{definition.Key}={ChoiceName(definition, this)}"
                : $"{definition.Key}={Format(Value(definition.Key))}");
        return string.Join(' ', parts);
    }

    /// <summary>How a value of this flag reads on the options page and in the launcher ("on"/"off", "New" or "10000 m").</summary>
    public static string DescribeValue(VisualFlag definition, VisualOptions? options)
    {
        if (definition.Kind == VisualFlagKind.Toggle)
            return (options?.IsOn(definition.Key) ?? definition.DefaultOn) ? "on" : "off";
        if (definition.Kind == VisualFlagKind.Choice) return definition.ChoiceNames![options?.Choice(definition.Key) ?? definition.DefaultChoiceIndex];
        return Format(options?.Value(definition.Key) ?? definition.DefaultValue) + " m";
    }

    /// <summary>Invariant integer formatting for the world-unit values.</summary>
    public static string Format(float value) => value.ToString("0", CultureInfo.InvariantCulture);

    private static bool TryParseToggle(string value, out bool on)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "on": case "true": case "1": case "yes": on = true; return true;
            case "off": case "false": case "0": case "no": on = false; return true;
            default: on = false; return false;
        }
    }

    /// <summary>Apply one JSON property (used by the converter; unknown keys ignored).</summary>
    internal void ApplyJson(string key, JsonElement value)
    {
        if (VisualFlags.Find(key) is not { } definition) return;
        if (definition.Kind == VisualFlagKind.Toggle)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.True: SetToggle(definition.Key, true); break;
                case JsonValueKind.False: SetToggle(definition.Key, false); break;
                case JsonValueKind.Number: SetToggle(definition.Key, value.GetDouble() != 0); break;
                case JsonValueKind.String:
                    if (TryParseToggle(value.GetString() ?? "", out bool on)) SetToggle(definition.Key, on);
                    break;
            }
            return;
        }
        if (definition.Kind == VisualFlagKind.Choice)
        {
            if (value.ValueKind == JsonValueKind.String) SetChoice(definition.Key, ChoiceIndex(definition, value.GetString()));
            return;
        }
        double number;
        if (value.ValueKind == JsonValueKind.Number) number = value.GetDouble();
        else if (value.ValueKind == JsonValueKind.String
                 && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            number = parsed;
        else return;
        if (double.IsFinite(number)) SetValue(definition.Key, (float)number);
    }
}

/// <summary>
/// P979 — <c>player.json</c>'s <c>visuals</c> group as a flat
/// <c>{ "radialVisibility": true, "viewRange": 12000 }</c> object. Unknown keys
/// are ignored on read (a profile written by a newer build loads here), and the
/// writer emits every table key with its resolved value so the group documents
/// itself. AL2 — except a choice nobody made: a written default could not be told from a chosen one later.
/// </summary>
public sealed class VisualOptionsJsonConverter : JsonConverter<VisualOptions>
{
    public override VisualOptions Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var result = new VisualOptions();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return result;
        }
        using var document = JsonDocument.ParseValue(ref reader);
        foreach (var property in document.RootElement.EnumerateObject())
            result.ApplyJson(property.Name, property.Value);
#if !SMALLGAME
        result.MovedTo = SavedLooks.Move(document.RootElement, result);
#endif
        return result;
    }

    public override void Write(Utf8JsonWriter writer, VisualOptions value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var definition in VisualFlags.Definitions)
        {
            if (definition.Kind == VisualFlagKind.Toggle)
                writer.WriteBoolean(definition.Key, value.IsOn(definition.Key));
            else if (definition.Kind == VisualFlagKind.Choice)
            {
                if (value.HasChoice(definition.Key))
                    writer.WriteString(definition.Key, VisualOptions.ChoiceName(definition, value));
            }
            else
                writer.WriteNumber(definition.Key, value.Value(definition.Key));
        }
        writer.WriteEndObject();
    }
}
