namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// P1114 — the driver's configuration seam. The standalone executable receives a
/// private copy of the environment from its host (<c>ProcessStartInfo.Environment</c>,
/// inherited from the parent); an in-process driver cannot set process-wide
/// variables, so both hosts resolve the same names here: the active run's
/// explicit values first, then the process environment (exactly what the child
/// inherited). One run at a time per process, matching the single local skirmish
/// a game process owns.
/// </summary>
internal static class DriverEnvironment
{
    private static readonly object Gate = new();
    private static IReadOnlyDictionary<string, string?>? _values;

    /// <summary>Bumped whenever a run scope is installed or removed, so caches
    /// keyed on the run configuration (the gunner tuning) rebuild.</summary>
    internal static int Generation { get; private set; }

    internal static string? Get(string name)
    {
        var values = Volatile.Read(ref _values);
        if (values is not null && values.TryGetValue(name, out var value)) return value;
        return Environment.GetEnvironmentVariable(name);
    }

    /// <summary>Installs one run's values until the returned scope is disposed.
    /// A null value means the run explicitly removes the variable.</summary>
    internal static IDisposable Activate(IReadOnlyDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        lock (Gate)
        {
            if (_values is not null)
                throw new InvalidOperationException("A bot driver configuration is already active in this process.");
            _values = values;
            Generation++;
        }
        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            lock (Gate)
            {
                _values = null;
                Generation++;
            }
        }
    }
}
