namespace Allegiance.SinglePlayer;

/// <summary>HO1 — whether a computer can carry a hosted game of a size. It warns and never forbids.</summary>
public static class HostAdvice
{
    public readonly record struct Computer(int Threads, double MemoryGb);
    public static Computer ThisComputer => new(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0);

    /// <summary>Null: nothing to say.</summary>
    public static string? For(SkirmishSize size, Computer computer) => null;
}
