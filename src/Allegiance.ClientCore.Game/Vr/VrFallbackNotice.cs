namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>MA-031 — the one message a player gets when the headset is dropped. The log
/// has the technical reason.</summary>
internal static class VrFallbackNotice
{
    /// <summary>How long it stays up. The settings panel keeps a retry row afterwards.</summary>
    public const double Seconds = 20;

    /// <param name="why">What was dropped.</param>
    /// <param name="retryKey">The key that tries again, or null where nothing can.</param>
    public static string Text(VrStop why, string? retryKey) => (why switch
    {
        VrStop.ImagesNotCreated => "VR is off: the headset images could not be created.",
        VrStop.ImagesLost => "VR is off: the headset images were lost.",
        _ => "VR is off: the headset stopped or could not start.",
    }) + " The game goes on in this window."
       + (retryKey is null ? "" : $" Press {retryKey} to try VR again.");

    public const string Trying = "Trying the headset again...";
}
