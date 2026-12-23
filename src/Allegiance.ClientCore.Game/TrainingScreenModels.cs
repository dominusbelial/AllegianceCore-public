using static Allegiance.ClientCore.Training.TrainingMissionIds;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// TR-2 — the chooser shown when the player picks "Single Player" on the intro
/// screen. Native's big single-player button IS training (WinTrek/introscreen.cpp:1221
/// trainBigButtonPane → OnButtonTraining :1558), so the port offers a choice between
/// Training and Skirmish. Skirmish keeps P727's setup; Training opens the mission list.
/// </summary>
public sealed class SinglePlayerChooserModel
{
    public const int RowCount = 2;

    /// <summary>The two choices, in order. Native trains from the big button; P727's
    /// skirmish lives behind the same single-player entry, hence the split.</summary>
    public static readonly string[] Labels = { "Training", "Skirmish" };

    public int Selected;

    public void Move(int delta) => Selected = (Selected + delta + Labels.Length) % Labels.Length;

    /// <summary>Rows for the header-less menu (pure label list).</summary>
    public string[] Rows => Labels;

    /// <summary>Activate the highlighted row: <c>true</c> = Training, <c>false</c> = Skirmish.</summary>
    public bool Activate() => Selected == 0;
}

/// <summary>
/// TR-2 — the pure, unit-testable model of the training screen: the list of native
/// missions with their names and descriptions. Native renders the mission numbers
/// (and their descriptive art) as <c>missionNumberN</c> bitmaps switched on the selected
/// mission (trainingscreen.mdl <c>missionInfoImage = SwitchImage(missionNumber, ...)</c>),
/// with one button per mission (trainingscreen.cpp:50-58). The port renders the same
/// list as text. P785 — the Introduction entry is playable like native: the Train
/// button routes TM1 to the tm_1_introduction slideshow (trainingscreen.cpp:182-185;
/// Training.cpp:85-89 starts no mission for it), so every listed mission (2,3,4,5,6,8)
/// plus TM1 is enabled. Free Flight (mission 10) is deliberately absent from the
/// chooser: native has no button for it (it launches only via the bStartTraining debug
/// flag, trainingscreen.cpp:105-108).
/// </summary>
public sealed class TrainingScreenModel
{
    /// <summary>One selectable training mission (Training.h:21-32).</summary>
    public sealed record TrainingEntry(int MissionId, string Name, string Description, bool Playable,
        bool IsNew = false);

    /// <summary>
    /// First Flight, then the native training screen's missions (trainingscreen.cpp:50-58 lists 1,2,3,4,5,6,8 —
    /// mission 7/Live was removed, noted "//TM7 removed" at :27). Names/descriptions are the
    /// well-known canonical Allegiance mission titles; native draws them as bitmaps
    /// (trainingmissionNbmp), so the port uses textual equivalents.
    /// </summary>
    public static readonly TrainingEntry[] Missions =
    {
        // MA-008 — a port addition above the native list, which keeps its rows, order and names.
        new(PortFirstFlight, "First Flight", "New in this version: launch, fly, shoot and dock in a few minutes.",
            Playable: true, IsNew: true),
        new(Tm1Introduction, "Introduction", "How to fly, shoot and command your wingmen.", Playable: true),
        new(Tm2BasicFlight, "Basic Flight", "Radar, turning, throttle, gauges, booster and autopilot home.", Playable: true),
        new(Tm3BasicWeaponry, "Basic Weaponry", "Weapon mounts, ammo, energy and firing techniques.", Playable: true),
        new(Tm4EnemyEngagement, "Enemy Engagement", "Engage and destroy hostile craft in combat.", Playable: true),
        new(Tm5CommandView, "Command View", "The command map, buying and giving orders.", Playable: true),
        new(Tm6PracticeArena, "Practice Arena", "A safe arena to practise ships and loadouts.", Playable: true),
        new(Tm8Nanite, "Nanite", "The nanite repair drone and survivability.", Playable: true),
    };

    // WinTrek/trainingscreen.cpp:31,42,92-98,168-179: recommendation lives
    // across screen instances, advances only when launching the recommended lesson.
    public static int RecommendedMission { get; private set; } = Tm1Introduction;
    public int Index = System.Array.FindIndex(Missions, m => m.MissionId == RecommendedMission);

    public void RecommendNext(int missionId)
    {
        if (missionId == RecommendedMission)
            RecommendedMission = missionId >= Tm6PracticeArena ? Tm8Nanite : missionId + 1;
    }

    /// <summary>Native's recommendation, except that a player who never finished a lesson starts on First
    /// Flight (MA-008, a port addition) until native's own recommendation has moved on.</summary>
    public void SelectRecommendation(bool finishedALesson = true)
    {
        int first = !finishedALesson && RecommendedMission == Tm1Introduction ? PortFirstFlight : RecommendedMission;
        Index = System.Array.FindIndex(Missions, m => m.MissionId == first);
    }

    public TrainingEntry Selected => Missions[Index];

    public int Count => Missions.Length;

    public void Move(int delta) => Index = (Index + delta + Missions.Length) % Missions.Length;

    /// <summary>Row labels for the chooser menu, marking locked missions.</summary>
    public string[] Rows()
    {
        var rows = new string[Missions.Length];
        for (int i = 0; i < Missions.Length; i++)
            rows[i] = Missions[i].Name + (Missions[i].IsNew ? "  [NEW]" : "")
                + (Missions[i].Playable ? "" : "  (coming soon)");
        return rows;
    }

    /// <summary>The selected mission is playable (P785: every listed mission,
    /// including the slideshow-only Introduction).</summary>
    public bool CanStart => Selected.Playable;

    /// <summary>P785 — display name of a mission id (the post-slideshow title);
    /// unknown ids fall back to the number (native's missionNumber bitmap).</summary>
    public static string NameOf(int missionId) =>
        System.Array.Find(Missions, m => m.MissionId == missionId) is { } e ? e.Name : $"Mission {missionId}";
}

/// <summary>MA-008 — the small screen after First Flight: go straight into an Easy skirmish, or back to
/// the training list. A port addition; native ends its lessons with a slideshow.</summary>
public sealed class TrainingHandoffModel
{
    public const int SkirmishRow = 0, BackRow = 1, RowCount = 2;

    public static readonly string[] Rows = { "Start an Easy skirmish", "Back to training" };

    public int Selected;

    public void Move(int delta) => Selected = (Selected + delta + RowCount) % RowCount;
}
