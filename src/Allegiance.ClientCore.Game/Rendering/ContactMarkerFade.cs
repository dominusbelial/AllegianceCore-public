namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>SI1 — the optional fade-in of a new contact's HUD marker (<see cref="VisualFlags.ContactMarkerFadeKey"/>),
/// for both HUD styles. It starts at a quarter so the marker is there from the first frame.</summary>
public static class ContactMarkerFade
{
    public const double Seconds = 0.3;
    public const float Start = 0.25f;

    public static float At(double secondsInSight) =>
        Start + (1f - Start) * (float)Math.Clamp(secondsInSight / Seconds, 0, 1);
}
