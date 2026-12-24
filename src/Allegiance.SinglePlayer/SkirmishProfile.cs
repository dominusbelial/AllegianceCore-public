namespace Allegiance.SinglePlayer;

/// <summary>
/// P1116 (Quest Q4) — the machine profile a local skirmish is sized for.
/// <para>
/// The desktop profile is the pre-P1116 behaviour unchanged: every native
/// battle size is offered, the size cycle is the five-value ladder, and the bot
/// worker budget is derived by <see cref="SkirmishBudget.ForOptions"/> from the
/// shared-machine resolver. The <b>panel</b> profile is the Android/Quest head's
/// offline case: a phone-class CPU runs the server, the bots and the renderer in
/// one process, so it offers only the two small fleets (2v2 default, 4v4
/// maximum), one bot worker on at most three cores, and in-process bots only
/// (no second process and no LAN/internet hosting).
/// </para>
/// <para>
/// This is a platform-sizing policy, not a native gameplay rule: native has no
/// "panel" concept, so nothing here is ported from <c>WinTrek</c>/<c>FedSrv</c>.
/// Gameplay rules stay exactly where they were.
/// </para>
/// </summary>
public sealed record SkirmishProfile
{
    /// <summary>True for the Android/Quest panel head (offline, in-process).</summary>
    public bool OfflinePanel { get; init; }

    /// <summary>The size a fresh setup screen starts on.</summary>
    public SkirmishSize DefaultSize { get; init; }

    /// <summary>The sizes the setup screen's Size row cycles through, in order.</summary>
    public SkirmishSize[] Sizes { get; init; } = [];

    /// <summary>The largest team the profile offers; a bigger request is clamped to <see cref="Sizes"/>' last.</summary>
    public int MaxTeamSize { get; init; }

    /// <summary>Bot workers to spawn; 0 = derive with the shared-machine resolver (desktop).</summary>
    public int BotWorkers { get; init; }

    /// <summary>Cores kept for the render thread, the server ticker and the OS on a panel.</summary>
    public int ReservedCores { get; init; }

    /// <summary>Upper bound on a bot worker's compute budget on a panel.</summary>
    public int MaxCoresPerWorker { get; init; }

    /// <summary>The desktop profile — identical to the behaviour before P1116.</summary>
    public static readonly SkirmishProfile Desktop = new()
    {
        OfflinePanel = false,
        DefaultSize = SkirmishSize.Small,
        Sizes = [SkirmishSize.Small, SkirmishSize.Medium, SkirmishSize.Large, SkirmishSize.Epic, SkirmishSize.Grand],
        MaxTeamSize = 200,
        BotWorkers = 0,
        ReservedCores = 0,
        MaxCoresPerWorker = 0,
    };

    /// <summary>
    /// The Android/Quest panel profile (P1116 item 3). Numbers and why:
    /// <list type="bullet">
    ///   <item><b>2v2 default, 4v4 maximum.</b> A Quest-class CPU shares one core
    ///     budget between the embedded server tick, the bot decision passes and
    ///     the renderer. The P1114 parity runs (report SKIRMISH_INPROC_BOTS_P1114)
    ///     measured 2v2 at ~1.5 ms server tick p95 and 4v4 at ~2.4-3.0 ms on a
    ///     desktop-class CPU; 5v5 and up (the desktop Small) triples the flights in
    ///     the air for no offline-play benefit of the panel form factor.</item>
    ///   <item><b>One bot worker.</b> The in-process host is one
    ///     <c>BotManager</c> (P1114's <c>WorkerPartition(0,1)</c>); a second worker
    ///     would only add a second decision loop competing with the server tick.</item>
    ///   <item><b>Three cores reserved</b> (render + server tick + OS) and the bot
    ///     compute budget capped at 3, which the driver bounds to at most 2
    ///     decision threads (<see cref="SkirmishBudget.ComputeThreads"/>). On an
    ///     8-core Quest-class SoC the bots therefore use at most 2 of 8 cores and
    ///     the render thread always keeps a core; on a 4-core phone-class SoC the
    ///     budget collapses to one compute thread.</item>
    /// </list>
    /// </summary>
    public static readonly SkirmishProfile Panel = new()
    {
        OfflinePanel = true,
        DefaultSize = SkirmishSize.Duo,
        Sizes = [SkirmishSize.Duo, SkirmishSize.Squad],
        MaxTeamSize = 4,
        BotWorkers = 1,
        ReservedCores = 3,
        MaxCoresPerWorker = 3,
    };

    public static SkirmishProfile For(bool offlinePanel) => offlinePanel ? Panel : Desktop;

    /// <summary>The profile's size for a requested one: offered sizes pass through,
    /// a bigger fleet is clamped to the profile's largest offered size.</summary>
    public SkirmishSize ClampSize(SkirmishSize size)
    {
        if (Sizes.Contains(size)) return size;
        int team = SkirmishOptions.TeamSizeOf(size);
        if (team > MaxTeamSize) return Sizes[^1];
        // A smaller fleet than anything offered starts at the profile's smallest.
        return Sizes.FirstOrDefault(s => SkirmishOptions.TeamSizeOf(s) >= team, Sizes[0]);
    }

    /// <summary>Step through the offered sizes, wrapping (delta of ±1).</summary>
    public SkirmishSize NextSize(SkirmishSize current, int delta)
    {
        int index = Math.Max(0, Array.IndexOf(Sizes, ClampSize(current)));
        return Sizes[(index + delta % Sizes.Length + Sizes.Length) % Sizes.Length];
    }

    /// <summary>Apply the profile to a run's options: latch the profile, clamp the
    /// fleet and force in-process bots on a panel (the panel has no child program).</summary>
    public SkirmishOptions Apply(SkirmishOptions options) => options with
    {
        OfflinePanel = OfflinePanel,
        InProcessBots = OfflinePanel || options.InProcessBots,
        Size = ClampSize(options.Size),
    };
}
