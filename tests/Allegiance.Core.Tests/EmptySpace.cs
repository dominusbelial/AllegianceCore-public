using Srv = global::Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>TF1 — a map file without rocks does not give a server without rocks. As in native
/// (<c>Allegiance/src/Igc/missionigc.cpp:3978-4007,4048-4051</c>), <c>Mission.PopulateFileMap</c> fills every sector the file left empty, and it
/// draws the places anew at each boot: XXV_simple.igc gets 321. About one boot in fifty puts one in the way of a
/// test that flies or shoots along a fixed line.</summary>
internal static class EmptySpace
{
    /// <summary>Call after <c>Boot</c> and before anyone joins. Rocks a test places itself come later and stay.</summary>
    public static void ClearRocks(Srv server)
    {
        foreach (var mission in server.Missions)
            foreach (var sector in mission.Sectors)
                foreach (var rock in sector.Mineable.ToArray()) sector.RemoveAsteroid(rock);
    }
}
