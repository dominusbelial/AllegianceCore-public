using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>MA007 — plain words for the server's LOGONACK / DELPOSITIONREQ refusals, shared
/// by the browser page and the desktop's quick play. Only the advice after a version
/// mismatch differs between them.</summary>
public static class JoinRefusalText
{
    public static (string Message, bool NameConflict) From(string reason, DelPositionReqReason? missionReason,
        string versionAdvice)
    {
        if (missionReason == DelPositionReqReason.BadPassword)
            return ("That game password is incorrect. Enter it again and retry.", false);
        if (reason.Contains("already in use", StringComparison.OrdinalIgnoreCase))
            return ("That callsign is already in use in this mission. Try another name.", true);
        if (reason.Contains("callsign is registered", StringComparison.OrdinalIgnoreCase))
            return ("That callsign is registered. Sign in to use it, or try another name.", true);
        if (reason.Contains("version", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("is older than this server's minimum", StringComparison.OrdinalIgnoreCase))
        {
            string detail = reason.Split(" — ", StringSplitOptions.None)[0];
            return ("Client version mismatch: " + detail + ". " + versionAdvice, false);
        }
        if (reason.Contains("requires lobby sign-in", StringComparison.OrdinalIgnoreCase))
            return ("Sign in to join this server.", false);
        return (reason, false);
    }
}
