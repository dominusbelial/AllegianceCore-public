using System.Globalization;
using Allegiance.Core;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// P1114 — the per-run knobs a skirmish host used to pass as child environment
/// variables (<c>SkirmishHost.cs:105-130</c>). They are read once at driver start
/// and reach the bot code through <see cref="DriverEnvironment"/>, so the same
/// bot code serves the standalone executable (which inherits them) and an
/// in-process driver (which cannot set process-wide variables).
/// </summary>
public sealed record SkirmishBotSettings
{
    /// <summary><c>ALLEGIANCE_BOT_COMPUTE_THREADS</c>: the decision pass's bound.</summary>
    public int ComputeThreads { get; init; } = 2;
    /// <summary><c>ALLEGIANCE_BOT_LOD</c> — the raw inherited value (<c>on</c>/<c>off</c>).</summary>
    public string Lod { get; init; } = "on";
    /// <summary><c>ALLEGIANCE_LOCAL_PILOT</c>: the local pilot whose sector keeps full decision rate.</summary>
    public string LocalPilot { get; init; } = "";
    /// <summary><c>ALLEGIANCE_SKIRMISH_COMMANDER</c>: the human commander's pilot, or empty.</summary>
    public string CommanderPilot { get; init; } = "";
    /// <summary>SS2 — the side the human commander sits on; empty while they only watch. Absent: side 0.</summary>
    public const string CommanderSideEnvVar = "ALLEGIANCE_SKIRMISH_COMMANDER_SIDE";
    public short? CommanderSide { get; init; } = 0;
    internal static string SideValue(short? side) => side?.ToString(CultureInfo.InvariantCulture) ?? "";
    /// <summary><c>ALLEGIANCE_BENCHMARK_METRICS</c>: seed runs collect worker metrics.</summary>
    public bool BenchmarkMetrics { get; init; }
    public double Accuracy { get; init; } = 1;
    public double Reaction { get; init; }
    public double Aggression { get; init; } = 1;
    /// <summary><c>ALLEGIANCE_GUNNERS</c>.</summary>
    public bool Gunners { get; init; } = true;
    /// <summary>Artwork root the bots already resolved (<c>config.ArtPath</c>).</summary>
    public string? ArtworkPath { get; init; }
    /// <summary>P1160b — the file name of the core the server runs, when it is not the stock one. The driver reads
    /// it from the same artwork root. Null: <c>PCore001.igc</c>.</summary>
    public const string StaticCoreEnvVar = "ALLEGIANCE_BOT_STATIC_CORE";
    public string? StaticCore { get; init; }
    /// <summary>P1114 — a LAN host's password reaches the bots like the child's
    /// <c>ALLEGIANCE_LAN_PASSWORD</c>, and the parent's privilege secret is removed.</summary>
    public string? LanPassword { get; init; }

    /// <summary>The run's environment overlay, named exactly like the child's.</summary>
    internal IReadOnlyDictionary<string, string?> Overlay()
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["ALLEGIANCE_BOT_COMPUTE_THREADS"] = ComputeThreads.ToString(CultureInfo.InvariantCulture),
            ["ALLEGIANCE_BOT_LOD"] = Lod,
            ["ALLEGIANCE_LOCAL_PILOT"] = LocalPilot,
            ["ALLEGIANCE_SKIRMISH_COMMANDER"] = CommanderPilot,
            [CommanderSideEnvVar] = SideValue(CommanderSide),
            ["ALLEGIANCE_BOT_ACCURACY"] = Accuracy.ToString(CultureInfo.InvariantCulture),
            ["ALLEGIANCE_BOT_REACTION"] = Reaction.ToString(CultureInfo.InvariantCulture),
            ["ALLEGIANCE_BOT_AGGRESSION"] = Aggression.ToString(CultureInfo.InvariantCulture),
            ["ALLEGIANCE_GUNNERS"] = Gunners ? "on" : "off",
            [StaticCoreEnvVar] = StaticCore,
        };
        // The child only receives this when it is enabled; otherwise it keeps the
        // value it inherited, which is this process's value here.
        if (BenchmarkMetrics) values["ALLEGIANCE_BENCHMARK_METRICS"] = "1";
        if (!string.IsNullOrWhiteSpace(ArtworkPath)) values[ExternalPaths.ArtworkEnvVar] = ArtworkPath;
        if (LanPassword is not null)
        {
            // Child-only configuration: never grant privilege from an inherited developer shell.
            values[BotLogonSecret.PrivilegeVariable] = null;
            values[BotLogonSecret.BotVariable] = null;
            values["ALLEGIANCE_BENCHMARK_METRICS"] = null;
            values["ALLEGIANCE_LAN_PASSWORD"] = LanPassword;
        }
        return values;
    }
}

/// <summary>
/// P1114 — one skirmish bot-driver run. Built from command-line arguments and the
/// inherited environment by <c>allegiance-mcp</c>'s entry point, or from
/// <see cref="SkirmishOptions"/> by <c>SkirmishHost</c>.
/// </summary>
public sealed record SkirmishDriverOptions
{
    public string Host { get; init; } = "127.0.0.1";
    public required ushort Port { get; init; }
    public int Workers { get; init; } = 1;
    /// <summary>Per-side bot counts, exactly the <c>--skirmish a/b</c> count list.</summary>
    public required IReadOnlyList<int> SideCounts { get; init; }
    public bool PaceHome { get; init; }
    /// <summary>MA-034 — early strikes: null is off (the default). Set, it is the server's real finale timeout in seconds
    /// (<c>ShowcaseConfig.FinaleTimeoutSeconds</c>), which the bots then plan with instead of their own 900 s.</summary>
    public double? EarlyStrikeDeadline { get; init; }
    /// <summary>MA-037 — the bots' start numbers follow from this seed. Null: random, as before.</summary>
    public int? StartSeed { get; init; }
    /// <summary>SS2 — the side whose free place belongs to the player. Null: read from the counts, as before.</summary>
    public short? PlayerSide { get; init; }
    /// <summary>Non-null only for an in-process run: the overlay described above.</summary>
    public SkirmishBotSettings? Settings { get; init; }
    /// <summary>The executable's <c>--transport/--ws-*</c> route, forwarded to its worker processes.</summary>
    internal BotTransportOptions? Transport { get; init; }
}
