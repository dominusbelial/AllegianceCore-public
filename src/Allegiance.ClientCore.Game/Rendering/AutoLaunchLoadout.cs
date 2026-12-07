namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Head-neutral docked selection shared by AutoProof and browser quick play.</summary>
public static class AutoLaunchLoadout
{
    /// <summary>Preserve AutoProof's bounded Q/E navigation, including numeric ids
    /// that are not offered and an empty token meaning keep current hardware.</summary>
    public static bool SelectRequested(ShopModel shop, string token)
    {
        if (token.Length == 0) return true;
        short? target = null;
        if (LiveProof.AutoProofPlan.IsNumericToken(token) && short.TryParse(token, out var number)) target = number;
        else foreach (var hull in shop.BuyableHulls)
            if (string.Equals(hull.Name, token, StringComparison.OrdinalIgnoreCase)) { target = hull.HullId; break; }
        if (target is not { } id) return false;
        for (int guard = 0; guard <= shop.BuyableHulls.Count && shop.EffectiveHullId != id; guard++)
            shop.CycleHull(true);
        return true;
    }

    /// <summary>Native first offered affordable core-order hull and its default parts
    /// (clintlib/clintlib.h:1850-1868,2110-2160), using the existing shop policy.</summary>
    public static bool SelectDefault(ShopModel shop) => shop.AffordabilityKnown
        && shop.RestoreDefaultLoadout() && shop.TryLaunch();
}
