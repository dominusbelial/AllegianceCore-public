namespace Allegiance.ClientCore.MonoGame;

/// <summary>What the machine the game runs on can do. Ask here, not for the operating system, so that every limit of a browser
/// page stands in one place.</summary>
internal static class HostPlatform
{
    /// <summary>Work can run beside the frame, and a call may wait for it. A page has one thread: Task.Run still works there, but
    /// takes its turn between frames, and anything that waits for it never ends.</summary>
    public static bool HasThreads => !OperatingSystem.IsBrowser();

    /// <summary>A battle with its own server and bots inside the game: skirmish, challenge, training, showcase.</summary>
    public static bool OfflineBattles => !OperatingSystem.IsBrowser();

    /// <summary>Other machines can be reached by their address and can reach this one. A page only opens web connections.</summary>
    public static bool HasSockets => !OperatingSystem.IsBrowser();

    /// <summary>The pod flies home although the lost ship's keys are still held (<see cref="Flight.PodHands"/>).
    /// The desktop keeps the original's rule: a held trigger or thruster ends the autopilot.</summary>
    public static bool PodIgnoresHeldKeys => OperatingSystem.IsBrowser();

    /// <summary>The mouse can be held in the window. A page only sees the pointer, and its own buttons lie over the picture.</summary>
    public static bool HoldsMouse => !OperatingSystem.IsBrowser();

    /// <summary>The flight buttons for fingers come with the first touch. A page cannot tell a phone from a laptop that has a touch
    /// screen and a mouse.</summary>
    public static bool TouchButtonsWaitForFinger => OperatingSystem.IsBrowser();

    /// <summary>The desktop's SDL, OpenGL and OpenAL can be called beside the framework.</summary>
    public static bool HasDesktopLibraries => !OperatingSystem.IsAndroid() && !OperatingSystem.IsBrowser();
}
