using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>MA007 — the session half of quick play, shared by the browser page and the
/// desktop client. Each step either sends one ordinary client message or reads the
/// server's answer to it. The hosts own only the scheduling (the browser awaits, the
/// desktop polls from its frame) and what the player sees.</summary>
public static class QuickPlaySteps
{
    /// <summary>How long one server answer may take.</summary>
    public const int AnswerMilliseconds = 10_000;
    /// <summary>Longest silent stretch before the mission starts; a moving countdown re-arms it.</summary>
    public const int StartMilliseconds = 60_000;
    /// <summary>The <c>POSITIONREQ</c> side that leaves the choice to the server (native NA).</summary>
    public const short ServerPicksSide = -1;

    public const string NoAffordableShip = "No affordable default ship is available at this station.";
    public const string PurchaseRefused = "The server refused the default ship purchase.";

    /// <summary>A running game with a known capacity and a free place. Unknown facts fail closed.</summary>
    public static bool GameOpen(bool inProgress, int players, int capacity)
        => inProgress && capacity > 0 && players < capacity;

    /// <summary>The server seated this player on a real side with a ship.</summary>
    public static bool Seated(ConnectionSession session)
        => session.World.MySideId is >= 0 && session.World.MyShipId is not null;

    /// <summary>The wallet and the side's technology are known, so the default ship can be chosen.</summary>
    public static bool ShopReady(ConnectionSession session, ShopModel? shop)
        => shop is { AffordabilityKnown: true }
            && session.World.MySideId is { } side && session.World.DevelopmentTechsFor(side) is not null;

    /// <summary>Choose native's default loadout (clintlib/clintlib.h:1850-1868) and buy it
    /// without launching. False when nothing at this station is affordable.</summary>
    /// <param name="fighterFirst">Not the first ship the station offers but a fighter, when it has one the pilot can pay.</param>
    public static bool SendDefaultPurchase(ConnectionSession session, ShopModel shop, bool fighterFirst = false)
    {
        if (!(fighterFirst && SelectFighter(shop)) && !AutoLaunchLoadout.SelectDefault(shop)) return false;
        // Reset immediately before sending: a dock-sync ACK is not a purchase receipt.
        session.ResetBuyLoadoutAcks();
        session.SendBuyLoadout(shop.EffectiveHullId, fLaunch: false, parts: shop.ChosenParts);
        return true;
    }

    /// <summary>The shapes of the Ga'Taraan fighter and of what a base sells in its place once it is researched: who comes to watch sees them first.</summary>
    private static readonly string[] ShowFighters = ["wc_gtfig", "wc_gtadv"];

    /// <summary>The core's own fighter mark is on miners and builders too, so the name decides; a stealth fighter is another ship.</summary>
    internal static bool IsFighter(DataHullTypeIGC hull) => ShowPlace(hull) < ShowFighters.Length
        || hull.Name.Contains("fighter", StringComparison.OrdinalIgnoreCase) && !hull.Name.Contains("st", StringComparison.OrdinalIgnoreCase);

    private static int ShowPlace(DataHullTypeIGC hull)
        => Array.FindIndex(ShowFighters, s => string.Equals(hull.ModelName, s, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at ? at : ShowFighters.Length;

    private static bool SelectFighter(ShopModel shop)
        => shop.AffordabilityKnown && shop.BuyableHulls.Where(h => IsFighter(h))
            .OrderBy(ShowPlace).ToArray()
            .Any(h => shop.SelectDefaultLoadout(h.HullId) && shop.TryLaunch());

    /// <summary>Null while the purchase is unanswered, else whether everything was bought.</summary>
    public static bool? PurchaseAnswer(ConnectionSession session)
        => session.BuyLoadoutAcks is { Count: > 0 } answers ? answers[^1].FBoughtEverything : null;

    public static bool MissionStarted(ConnectionSession session)
        => session.World.Mission?.Stage == MissionStageMessage.StageStarted;

    /// <summary>The own ship has left its station and the server has placed it in space.</summary>
    public static bool Airborne(ConnectionSession session)
        => session.World.MyShipId is { } me && session.World.Ships.TryGetValue(me, out var ship)
            && ship.StationId < 0 && ship.Latest is not null;
}
