namespace RsOracle.Runner;

/// <summary>
/// RS-H05 — one checkpoint: the tick, the mission stream's ordinal, the
/// drain/whole state hash and (on a replay side) the playback cursors. The driver
/// keeps the last checkpoint both sides agree on; a bisect replays from boot to a
/// midpoint between that checkpoint and the first divergent tick.
/// </summary>
public sealed record Checkpoint(long Tick, long MissionOrdinal, string StateDigest,
    int[]? StreamCursors, int? ClockCursor)
{
    public string ToJson() =>
        $"{{\"tick\":{Tick},\"missionOrdinal\":{MissionOrdinal},\"state\":\"{StateDigest}\"}}";

    public bool SameAs(Checkpoint other) =>
        Tick == other.Tick && MissionOrdinal == other.MissionOrdinal && StateDigest == other.StateDigest;

    public override string ToString() =>
        $"{Tick} ord={MissionOrdinal} state={StateDigest} " +
        $"cursors={(StreamCursors is null ? "-" : string.Join(",", StreamCursors))} clock={ClockCursor?.ToString() ?? "-"}";
}

/// <summary>RS-H05 — checkpoint file IO: one JSON line per checkpoint, plus the
/// "last common" artifact the driver keeps when it stops at a divergence.</summary>
public static class CheckpointFile
{
    public static void Append(string path, Checkpoint checkpoint)
        => File.AppendAllText(path, checkpoint.ToJson() + "\n");

    public static IReadOnlyList<string> ReadLines(string path)
        => File.Exists(path) ? File.ReadAllLines(path) : [];

    public static void WriteLastCommon(string path, Checkpoint checkpoint, int sideIndex)
        => File.WriteAllText(path, $"side={sideIndex} tick={checkpoint.Tick} ord={checkpoint.MissionOrdinal} state={checkpoint.StateDigest}\n");
}
