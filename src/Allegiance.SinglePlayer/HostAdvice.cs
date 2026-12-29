namespace Allegiance.SinglePlayer;

/// <summary>HO1 — whether a computer can carry a hosted game of a size. It warns and never forbids. The numbers are those of the smallest
/// computers it was tried on, in <c>docs/reports/HOST_TAB_HO1.md</c>; nothing is said about sizes and computers beyond them.</summary>
public static class HostAdvice
{
    public readonly record struct Computer(int Threads, double MemoryGb);
    public static Computer ThisComputer => new(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0);

    /// <summary>The least that was tried, with room for the system beside it.</summary>
    private static (int Threads, double MemoryGb) Tried(SkirmishSize size) => size switch
    {
        SkirmishSize.Epic => (4, 3.5), SkirmishSize.Large => (2, 2.5), _ => (2, 1.8),
    };

    /// <summary>Null: nothing to say.</summary>
    public static string? For(SkirmishSize size, Computer computer)
    {
        var (threads, memory) = Tried(size);
        if (computer.Threads < threads) return $"{size} was not tried on fewer than {threads} processors, and this computer has {computer.Threads}: watch the load";
        if (computer.MemoryGb < memory) return FormattableString.Invariant($"{size} may be too much for {computer.MemoryGb:F1} GB of memory: watch the load");
        return null;
    }
}
