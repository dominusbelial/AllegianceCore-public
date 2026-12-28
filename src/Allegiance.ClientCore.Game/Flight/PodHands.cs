namespace Allegiance.ClientCore.MonoGame.Flight;

/// <summary>A pilot is shot down with the hands on the controls. The original ends any autopilot
/// at a held trigger or thruster (WinTrek.cpp:8269-8317), so the pod's own flight home
/// (appmsg.cpp:230-237) ended on its first frame and the pod stayed where it was. Controls count
/// again once all of them were let go, at least <see cref="GraceMs"/> after the loss.</summary>
public struct PodHands
{
    public const long GraceMs = 1000;
    private long _ejectedMs;
    private bool _held;

    public void Ejected(long nowMs) => (_ejectedMs, _held) = (nowMs, true);

    /// <summary>One frame: true while the controls still belong to the lost ship.</summary>
    public bool StillThere(bool controlsUsed, long nowMs)
        => _held && (_held = controlsUsed || nowMs - _ejectedMs < GraceMs);
}
