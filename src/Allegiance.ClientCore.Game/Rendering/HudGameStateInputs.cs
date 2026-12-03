using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>The existing desktop game-state pane, including its mission clock.
/// Native WinTrek.cpp:8128-8143 feeds this container; dialog.mdl:5091-5106's
/// standalone clock badge is never fed. Retains text while inputs are unchanged.</summary>
public sealed class HudGameStateInputs
{
    private (int? Stage, int? Money, int? Clock, float? Length) _key;
    private IReadOnlyList<ScoreRosterEntry>? _roster;
    private readonly Dictionary<short, bool> _active = [];
    private IReadOnlyList<TeamPaneLayout.Line> _lines = [];

    public IReadOnlyList<TeamPaneLayout.Line> Capture(ClientWorld world, bool visible)
    {
        if (!visible) return [];
        int? clock = world.Mission is { } mission && world.MissionElapsedSeconds() is { } elapsed
            ? MissionClock.DisplaySeconds(mission.GameLengthSeconds, elapsed) : null;
        var key = (world.Mission?.Stage, world.MyMoney, clock, world.Mission?.GameLengthSeconds);
        bool unchanged = _key == key && ReferenceEquals(_roster, world.ScoreRoster) && _lines.Count > 0;
        for (int i = 0; i < world.ScoreRoster.Count && unchanged; i++)
        {
            short side = world.ScoreRoster[i].SideId;
            unchanged = _active.TryGetValue(side, out bool active) && active == world.IsSideActive(side);
        }
        if (unchanged) return _lines;
        _key = key; _roster = world.ScoreRoster; _active.Clear();
        var lines = new List<TeamPaneLayout.Line>
        {
            new(TeamPaneLayout.LineKind.Title, "GAME STATE"),
            new(TeamPaneLayout.LineKind.Note, $"MISSION STAGE: {world.Mission?.Stage}  |  MONEY: {world.MyMoney}")
        };
        if (clock is { } seconds && world.Mission is { } clockMission)
            lines.Add(new(TeamPaneLayout.LineKind.Note,
                $"{MissionClock.Label(clockMission.GameLengthSeconds)}: {MissionClock.Format(seconds)}"));
        foreach (var group in world.ScoreRoster.GroupBy(e => e.SideId).OrderBy(g => g.Key))
        {
            _active[group.Key] = world.IsSideActive(group.Key);
            lines.Add(new(TeamPaneLayout.LineKind.SideHeader,
                $"SIDE {group.Key}: {(world.IsSideActive(group.Key) ? "ACTIVE" : "ELIMINATED")}  PILOTS {group.Count()}  KILLS {group.Sum(e => e.Kills)}"));
        }
        return _lines = lines;
    }
}
