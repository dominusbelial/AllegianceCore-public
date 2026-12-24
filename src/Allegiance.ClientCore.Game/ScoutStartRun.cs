using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// SS2 — the start of a skirmish in a scout: from the moment the server says the match runs, buy the station's scout with
/// its default loadout and undock, with the same client messages a player's own hangar sends (<see cref="QuickPlaySteps"/>).
/// The game polls <see cref="Update"/> once per frame; nothing here waits for a fixed time, only for the server's answers.
/// Every way out that is not flight ends in the hangar with one line that says why.
/// </summary>
/// <param name="now">Milliseconds, any steady clock.</param>
/// <param name="session">The live session; it may be replaced while the run waits for the match.</param>
/// <param name="shop">The docked ship's shop, or null while the world is not ready for one.</param>
/// <param name="isScout">Which hull counts as a scout.</param>
public sealed class ScoutStartRun(Func<long> now, Func<ConnectionSession> session, Func<ShopModel?> shop, Func<DataHullTypeIGC, bool> isScout)
{
    public enum Outcome { Running, Flying, Hangar }
    private enum Phase { Match, Shop, Purchase, Undock }

    public const string NotOffered = "Your station offers no scout, so you start in the hangar. Pick a ship and launch.";
    public const string NoMoney = "You cannot afford a scout yet, so you start in the hangar. Pick a ship and launch.";
    public const string Refused = "The server refused your scout, so you start in the hangar. Pick a ship and launch.";
    public const string NoAnswer = "The server did not launch your scout in time, so you start in the hangar. Pick a ship and launch.";

    private Phase _phase;
    private long _deadline;

    public Outcome State { get; private set; }
    /// <summary>Why the hangar was the last stop.</summary>
    public string? Reason { get; private set; }
    /// <summary>The scout that was bought.</summary>
    public string Ship { get; private set; } = "";

    /// <summary>The line under way: what happens next and that no key is needed.</summary>
    public string Text(int? countdown) => _phase != Phase.Match ? "Launching your scout..."
        : countdown is > 0 and { } seconds ? $"Your scout launches in {seconds}. No key needed."
        : "Waiting for the match to start. Your scout launches by itself.";

    public void Update()
    {
        var live = session();
        lock (live.Gate)
            while (State == Outcome.Running && Step(live)) { }
    }

    private bool Step(ConnectionSession live)
    {
        // A match that ended or was replaced meanwhile starts over; so does the run.
        if (!QuickPlaySteps.MissionStarted(live)) { _phase = Phase.Match; return false; }
        if (_phase == Phase.Match) return Enter(Phase.Shop);
        if (QuickPlaySteps.Airborne(live)) { State = Outcome.Flying; return false; }
        switch (_phase)
        {
            case Phase.Shop:
                if (shop() is not { } offer || !QuickPlaySteps.ShopReady(live, offer)) return Late();
                var scouts = offer.BuyableHulls.Where(isScout).ToArray();
                if (scouts.Length == 0) return Hangar(NotOffered);
                // Core order, as native walks the hulls for its own default ship (clintlib/clintlib.h:1850-1868).
                foreach (var scout in scouts)
                {
                    if (!offer.SelectDefaultLoadout(scout.HullId) || !offer.TryLaunch()) continue;
                    Ship = scout.Name;
                    live.ResetBuyLoadoutAcks();
                    live.SendBuyLoadout(offer.EffectiveHullId, fLaunch: false, parts: offer.ChosenParts);
                    return Enter(Phase.Purchase);
                }
                return Hangar(NoMoney);
            case Phase.Purchase:
                if (QuickPlaySteps.PurchaseAnswer(live) is not { } bought) return Late();
                if (!bought) return Hangar(Refused);
                live.SendDocked();
                return Enter(Phase.Undock);
            default:
                return Late();
        }
    }

    private bool Late() => now() >= _deadline && Hangar(NoAnswer);
    private bool Enter(Phase phase)
    {
        _phase = phase;
        _deadline = now() + QuickPlaySteps.AnswerMilliseconds;
        return true;
    }
    private bool Hangar(string reason)
    {
        Reason = reason;
        State = Outcome.Hangar;
        return false;
    }
}
