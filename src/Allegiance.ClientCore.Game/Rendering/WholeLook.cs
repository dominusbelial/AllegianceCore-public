using System.Text.Json.Serialization;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>WL1 — the look of the whole game in one choice. A port addition; <see cref="New"/> is the default.</summary>
public enum WholeLook { New, Best, Original, Own }

/// <summary>WL1 — everything the choice covers. What the player sees and hears of the battle; never what decides it: the view range
/// and the target marks are not in here.</summary>
public sealed class LookState
{
    public VisualOptions? Visuals { get; set; }
    public string Sky { get; set; } = "procedural";
    /// <summary>Counts only with a remodel pack.</summary>
    public bool Remodelled { get; set; } = true;
    public bool NewSoundMix { get; set; } = true;
    public bool NewEffects { get; set; } = true;
    /// <summary>The original's explosions, smoke and flat light instead of the port's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClassicEffects { get; set; }
    /// <summary>The HUD skin the player had on this side; null is the look's own (<see cref="WholeLooks.HudOf"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HudSkin { get; set; }
}

public static class WholeLooks
{
    /// <summary>Without the switches that need a restart (the HDR scene) or belong to the HUD, except the pre-lock sign, which is not
    /// the original's.</summary>
    public const string OriginalVisuals =
        "subtleDust=off,simStars=off,simGlare=off,starStreaks=off,space.simPalette=off,space.sun=off,space.skyLight=off,space.planets=off,space.lightning=off,space.eclipses=off,"
        + "aleph.glimpse=off,aleph.transitSwell=off,aleph.bombPulse=off,aleph.look=classic,shots.look=classic,laserCannon.look=standard,"
        + "shieldHits.look=classic,miningBeam.look=classic,damageFlash.look=off,booster.look=classic,hullHits.look=classic,rockHits.look=classic,"
        + "stationRing.look=classic,explosions.light=standard,explosions.fire=standard,explosions.base=standard,explosions.debris=standard,explosions.sound=standard,heavyWeapons.look=classic,modelLights.look=classic,factionArt.look=classic,launchView=classic,"
        + "chaff.look=classic,trail.perEngine=off,trail.softEnd=off,engine.factionTint=off,engine.glowFromThrust=off,engine.glowFade=off,"
        + "engine.halfSphere=off,explosions.ejecta=off,hud.preLock=off,ships.damageWear=off,stations.damageWear=off,asteroids.remodel=off,"
        + "menu.picture=off,menu.sky=on";   // every look has a sky of its own

    /// <summary>What <see cref="WholeLook.Best"/> adds to the defaults.</summary>
    public const string BestVisuals =
        "aleph.glimpse=on,aleph.transitSwell=on,aleph.bombPulse=on,hullHits.look=a,rockHits.look=a,stationRing.look=a,explosions.light=a,explosions.fire=a,"
        + "explosions.base=a,explosions.debris=a,heavyWeapons.look=a,"
        + "engine.glowFromThrust=on,engine.glowFade=on,modelLights.look=b,factionArt.look=b,chaff.look=a,hud.preLock=on,ships.damageWear=on,stations.damageWear=on,"
        + "space.lightning=on,space.eclipses=on";

    private static readonly VisualFlag[] Covered = [.. OriginalVisuals.Split(',').Select(pair => VisualFlags.Find(pair.Split('=')[0])).OfType<VisualFlag>()];

    public static bool Covers(string flag) => Covered.Any(f => f.Key == flag);

    public static string Name(WholeLook look) => look switch
    {
        WholeLook.New => "New", WholeLook.Best => "Best looking", WholeLook.Original => "Original", _ => "Your own",
    };

    public static string Describe(WholeLook look) => look switch
    {
        WholeLook.New => "new ships, sky, effects and sounds",
        WholeLook.Best => "the new look with every effect, for a strong graphics card",
        WholeLook.Original => "ships, sky, effects, sounds and HUD as in 2000",
        _ => "the mix you made yourself",
    };

    /// <summary>The state behind a choice; <see cref="WholeLook.Own"/> has none and reads as new.</summary>
    public static LookState Of(WholeLook look) => look == WholeLook.Original
        ? new() { Visuals = VisualOptions.Parse(OriginalVisuals, out _), Sky = "native", Remodelled = false, NewSoundMix = false, NewEffects = false, ClassicEffects = true }
        : new() { Visuals = VisualOptions.Parse(look == WholeLook.Best ? BestVisuals : "", out _) };

    /// <summary>The HUD that comes with a look: the original has the classic one; the new look leaves it for the modern one and keeps any
    /// other skin.</summary>
    public static string HudOf(LookState look, string shown)
        => look.HudSkin ?? (look.ClassicEffects ? HudSkinIds.Classic : shown == HudSkinIds.Classic ? HudSkinIds.Modern : shown);

    /// <summary>Which choice this is; the HUD does not count, so any skin can go with any look. The black sky is the light one for slow computers: it fits every look.</summary>
    public static WholeLook Which(LookState now, bool remodels, bool newMix)
    {
        foreach (var look in new[] { WholeLook.New, WholeLook.Best, WholeLook.Original })
            if (Same(now, Of(look), remodels, newMix)) return look;
        return WholeLook.Own;
    }

    /// <summary>The next row of the menu. An own mix is offered again as long as it is kept.</summary>
    public static WholeLook Next(WholeLook look, bool hasOwn) => look switch
    {
        WholeLook.New => WholeLook.Best,
        WholeLook.Best => WholeLook.Original,
        WholeLook.Original when hasOwn => WholeLook.Own,
        _ => WholeLook.New,
    };

    /// <summary>The covered switches of <paramref name="from"/>, all of them written out.</summary>
    public static VisualOptions Pick(VisualOptions? from)
    {
        var picked = new VisualOptions();
        Copy(from, picked);
        return picked;
    }

    public static void Copy(VisualOptions? from, VisualOptions to)
    {
        from ??= new();
        foreach (var flag in Covered)
            if (flag.Kind == VisualFlagKind.Toggle) to.SetToggle(flag.Key, from.IsOn(flag.Key));
            else to.SetChoice(flag.Key, from.Choice(flag.Key));
    }

    private static bool Same(LookState a, LookState b, bool remodels, bool newMix)
        => (a.Sky == b.Sky || a.Sky == "black") && (!remodels || a.Remodelled == b.Remodelled) && (!newMix || a.NewSoundMix == b.NewSoundMix)
            && a.NewEffects == b.NewEffects && a.ClassicEffects == b.ClassicEffects
            && Covered.All(f => f.Kind == VisualFlagKind.Toggle
                ? (a.Visuals ?? new()).IsOn(f.Key) == (b.Visuals ?? new()).IsOn(f.Key)
                : (a.Visuals ?? new()).Choice(f.Key) == (b.Visuals ?? new()).Choice(f.Key));
}
