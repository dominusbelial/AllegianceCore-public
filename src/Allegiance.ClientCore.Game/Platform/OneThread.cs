using System.Diagnostics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>BR1 — work for another thread. A page has none: there the same call stands in the way of a picture, so it says how long it took
/// when that is more than a picture's time.</summary>
internal static class OneThread
{
    public static Task<T> Run<T>(string what, Func<T> work) => HostPlatform.HasThreads ? Task.Run(work) : Task.Run(() =>
    {
        long started = Stopwatch.GetTimestamp();
        var result = work();
        Told(what, started);
        return result;
    });

    /// <summary>Says so when work since <paramref name="started"/> took longer than a picture.</summary>
    public static void Told(string what, long started)
    {
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (ms > 16) Console.WriteLine($"[thread] {what} held the picture for {ms:F0} ms");
    }
}
