#if !SMALLGAME
using System.Text.Json;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>EG1 — moves a saved look to what it is now. A profile holds every switch by itself and not the name of the look, so a look
/// that gets something new would read as "Your own" for a player who had picked it. A profile written by 1.0.0 or 1.0.1 that is exactly
/// one of its looks takes that look's present switches; one that differs in any of them stays as the player left it.</summary>
public static class SavedLooks
{
    /// <summary>A profile without this switch was written by 1.0.0 or before: every later one writes it.</summary>
    public const string NewSince = VisualFlags.EngineHalfSphereKey;

    /// <summary>A profile with <see cref="NewSince"/> and without this switch was written by 1.0.1.</summary>
    public const string NewSince102 = VisualFlags.SkyLightningKey;

    /// <summary>What 1.0.0 had when nothing was chosen. A switch of a look that a later version changes must be in here, and in
    /// <see cref="Looks"/> where that look had another value.</summary>
    private const string Defaults =
        "subtleDust=on,simStars=on,simGlare=on,starStreaks=on,space.simPalette=off,space.sun=on,space.skyLight=on,space.planets=on,"
        + "aleph.glimpse=off,aleph.transitSwell=off,aleph.bombPulse=off,aleph.look=a,shots.look=a,laserCannon.look=a,"
        + "shieldHits.look=a,miningBeam.look=a,damageFlash.look=edge,booster.look=a,hullHits.look=classic,"
        + "stationRing.look=classic,heavyWeapons.look=classic,modelLights.look=a,factionArt.look=a,launchView=a,"
        + "chaff.look=classic,trail.perEngine=off,trail.softEnd=on,engine.factionTint=on,engine.glowFromThrust=off,engine.glowFade=off,"
        + "engine.nozzleGlow=off,explosions.ejecta=off,hud.preLock=off,ships.damageWear=off,stations.damageWear=off,asteroids.remodel=on,"
        + "finalShot=off";

    /// <summary>Off in every look of 1.0.0 and on in <paramref name="look"/> now: whoever had switched it on by hand wanted what the look
    /// gives today and still has that look.</summary>
    private static bool CameLater(string key, WholeLook look) => key.Equals(VisualFlags.FinalShotKey, StringComparison.OrdinalIgnoreCase)
        || look == WholeLook.Best && key.Equals(VisualFlags.PreLockKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>The looks of 1.0.0, as what each changed in <see cref="Defaults"/>.</summary>
    private static readonly (WholeLook Look, string Changed)[] Looks =
    [
        (WholeLook.New, ""),
        (WholeLook.Best, "aleph.glimpse=on,aleph.transitSwell=on,aleph.bombPulse=on,hullHits.look=a,stationRing.look=a,heavyWeapons.look=a,"
            + "modelLights.look=b,factionArt.look=b,chaff.look=a,ships.damageWear=on,stations.damageWear=on"),
        (WholeLook.Original, "subtleDust=off,simStars=off,simGlare=off,starStreaks=off,space.sun=off,space.skyLight=off,space.planets=off,"
            + "aleph.look=classic,shots.look=classic,laserCannon.look=standard,shieldHits.look=classic,miningBeam.look=classic,"
            + "damageFlash.look=off,booster.look=classic,modelLights.look=classic,factionArt.look=classic,launchView=classic,"
            + "trail.softEnd=off,engine.factionTint=off,asteroids.remodel=off"),
    ];

    /// <summary>The same for 1.0.1, which had the final shot on for everybody.</summary>
    private const string Defaults101 =
        "subtleDust=on,simStars=on,simGlare=on,starStreaks=on,space.simPalette=off,space.sun=on,space.skyLight=on,space.planets=on,"
        + "aleph.glimpse=off,aleph.transitSwell=off,aleph.bombPulse=off,aleph.look=a,shots.look=a,laserCannon.look=a,"
        + "shieldHits.look=a,miningBeam.look=a,damageFlash.look=edge,booster.look=a,hullHits.look=classic,"
        + "stationRing.look=classic,heavyWeapons.look=classic,modelLights.look=a,factionArt.look=a,launchView=a,"
        + "chaff.look=classic,trail.perEngine=off,trail.softEnd=on,engine.factionTint=on,engine.glowFromThrust=off,engine.glowFade=off,"
        + "engine.halfSphere=on,explosions.ejecta=on,hud.preLock=off,ships.damageWear=off,stations.damageWear=off,asteroids.remodel=on,"
        + "menu.picture=on,menu.sky=on";

    /// <summary>The looks of 1.0.1, as what each changed in <see cref="Defaults101"/>.</summary>
    private static readonly (WholeLook Look, string Changed)[] Looks101 =
    [
        (WholeLook.New, ""),
        (WholeLook.Best, "aleph.glimpse=on,aleph.transitSwell=on,aleph.bombPulse=on,hullHits.look=a,stationRing.look=a,heavyWeapons.look=a,"
            + "engine.glowFromThrust=on,engine.glowFade=on,modelLights.look=b,factionArt.look=b,chaff.look=a,hud.preLock=on,"
            + "ships.damageWear=on,stations.damageWear=on"),
        (WholeLook.Original, "subtleDust=off,simStars=off,simGlare=off,starStreaks=off,space.sun=off,space.skyLight=off,space.planets=off,"
            + "aleph.look=classic,shots.look=classic,laserCannon.look=standard,shieldHits.look=classic,miningBeam.look=classic,"
            + "damageFlash.look=off,booster.look=classic,modelLights.look=classic,factionArt.look=classic,launchView=classic,"
            + "trail.softEnd=off,engine.factionTint=off,engine.halfSphere=off,explosions.ejecta=off,asteroids.remodel=off,menu.picture=off"),
    ];

    /// <summary>The switches of a look of 1.0.0, or of 1.0.1.</summary>
    internal static Dictionary<string, string> Before(WholeLook look, bool v101 = false)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (defaults, looks) = v101 ? (Defaults101, Looks101) : (Defaults, Looks);
        foreach (string pair in (defaults + "," + looks.First(l => l.Look == look).Changed).Split(',', StringSplitOptions.RemoveEmptyEntries))
            all[pair[..pair.IndexOf('=')]] = pair[(pair.IndexOf('=') + 1)..];
        return all;
    }

    /// <summary>Changes <paramref name="read"/>, which was read from <paramref name="saved"/>, and returns the look it was moved to;
    /// null when nothing had to change.</summary>
    internal static WholeLook? Move(JsonElement saved, VisualOptions read)
    {
        var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in saved.EnumerateObject())
            written[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.True => "on", JsonValueKind.False => "off", JsonValueKind.String => property.Value.GetString()!, _ => property.Value.GetRawText(),
            };
        bool v101 = written.ContainsKey(NewSince);
        if (v101 && written.ContainsKey(NewSince102)) return null;
        var defaults = Before(WholeLook.New, v101);   // a switch that is not written was never touched
        foreach (var (look, _) in Looks)
        {
            var before = Before(look, v101);
            if (!before.All(p => !v101 && CameLater(p.Key, look) || (written.GetValueOrDefault(p.Key) ?? defaults[p.Key]).Equals(p.Value, StringComparison.OrdinalIgnoreCase))) continue;
            var now = WholeLooks.Of(look).Visuals!;
            bool moved = false;
            foreach (var flag in VisualFlags.Definitions)
            {
                if (!before.ContainsKey(flag.Key) && !WholeLooks.Covers(flag.Key)) continue;
                if (flag.Kind == VisualFlagKind.Toggle && now.IsOn(flag.Key) != read.IsOn(flag.Key)) read.SetToggle(flag.Key, now.IsOn(flag.Key));
                else if (flag.Kind == VisualFlagKind.Choice && now.Choice(flag.Key) != read.Choice(flag.Key)) read.SetChoice(flag.Key, now.Choice(flag.Key));
                else continue;
                moved = true;
            }
            return moved ? look : null;
        }
        // Someone's own mix that has the original's engine glow keeps it.
        if (!v101 && written.GetValueOrDefault(VisualFlags.EngineFactionTintKey) == "off") read.SetToggle(NewSince, false);
        return null;
    }
}
#endif
