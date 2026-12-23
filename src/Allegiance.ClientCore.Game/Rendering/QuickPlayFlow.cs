namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Quick-play progress and bounded retries. The page performs the ordinary
/// session actions and feeds authoritative acknowledgements (never optimistic sends).
/// Automatic choices/retries are a port UX policy; native exposes hangar buttons.</summary>
public sealed class QuickPlayFlow
{
    public enum Step { Join, Roster, Buy, Launch, Flight, Hangar, Failed }
    public Step Current { get; private set; } = Step.Join;
    public int BuyAttempts { get; private set; }
    public int LaunchAttempts { get; private set; }
    public string? Reason { get; private set; }

    public void Joined() { if (Current == Step.Join) Current = Step.Roster; }
    public void RosterReady() { if (Current == Step.Roster) { Current = Step.Buy; BuyAttempts = 1; } }
    public void Purchased() { if (Current == Step.Buy) { Current = Step.Launch; LaunchAttempts = 1; } }
    public void Launched() { if (Current == Step.Launch) Current = Step.Flight; }
    /// <summary>MA007 — the server is gone, so there is no hangar to fall back to.</summary>
    public void Disconnected(string reason)
    {
        if (Current is Step.Flight or Step.Hangar or Step.Failed) return;
        Reason = reason;
        Current = Step.Failed;
    }
    public void Refused(string reason)
    {
        if (Current is Step.Flight or Step.Hangar or Step.Failed) return;
        Reason = reason;
        if (Current == Step.Buy && BuyAttempts < 2) { BuyAttempts++; return; }
        if (Current == Step.Launch && LaunchAttempts < 2) { LaunchAttempts++; return; }
        Current = Current is Step.Buy or Step.Launch ? Step.Hangar : Step.Failed;
    }
}
