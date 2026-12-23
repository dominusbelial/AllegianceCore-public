using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Browser.Pages;

/// <summary>Translate the existing LOGONACK / DELPOSITIONREQ refusals; never retry automatically.
/// The words are shared with the desktop (<see cref="JoinRefusalText"/>).</summary>
public readonly record struct BrowserJoinFailure(string Message, bool NameConflict = false)
{
    public static BrowserJoinFailure From(string reason, DelPositionReqReason? missionReason = null)
    {
        var (message, nameConflict) = JoinRefusalText.From(reason, missionReason,
            "Reload this page after the browser build is updated.");
        return new(message, nameConflict);
    }
}
