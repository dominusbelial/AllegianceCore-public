namespace Allegiance.ClientCore.MonoGame.Vr;

internal static class VrStartNames
{
    public const string Asked = "--vr or ALLEGIANCE_VR";
}

/// <summary>LA1 — what a look at the computer says about VR, without starting any of it.</summary>
/// <param name="Loader">The OpenXR loader, the library a game talks to, can be loaded.</param>
/// <param name="LoaderName">Its file name here, for somebody who has to bring it.</param>
/// <param name="Runtime">The name of the headset's software (SteamVR, Monado, ...); null when none is set up.</param>
public sealed record VrSoftware(bool Loader, string LoaderName, string? Runtime)
{
    /// <summary>One line that promises no more than was looked at: whether a headset is connected shows only at Play.</summary>
    public string Describe() => Runtime is null ? "no VR software found on this computer; start SteamVR or your headset's program first"
        : Loader ? $"ready: {Runtime}; in VR the headset sets the pace, not VSync or a frame limit"
        : $"{Runtime} is there, but the OpenXR loader ({LoaderName}) is not; without it the game stays on the monitor";
}
