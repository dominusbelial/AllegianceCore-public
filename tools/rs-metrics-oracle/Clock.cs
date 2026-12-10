using System.Diagnostics;
namespace MetricsOracle;
// These are external observation adapters; they contain no telemetry rules.
internal static class Clock {
 internal static long Ticks, Unix = 1796864400;
 internal static long NowMs => Ticks / 1_000_000;
 internal static readonly Queue<DateTimeOffset> UtcSamples=[];
 internal static int UtcReads;
 internal static DateTimeOffset UtcNow {get{UtcReads++;return UtcSamples.TryDequeue(out var sample)?sample:DateTimeOffset.FromUnixTimeSeconds(Unix);}}
 internal static string? Environment(string name) => name == "ALLEGIANCE_BENCHMARK_METRICS" ? "1" : null;
}
internal sealed class ScriptStopwatch {
 internal const long Frequency = 1_000_000_000;
 long start, elapsed; bool running;
 internal static long GetTimestamp() => Clock.Ticks;
 internal static TimeSpan GetElapsedTime(long start, long end) => TimeSpan.FromTicks((end-start)/100);
 internal static TimeSpan GetElapsedTime(long start) => GetElapsedTime(start, Clock.Ticks);
 internal void Restart() { elapsed=0; start=Clock.Ticks; running=true; }
 internal void Stop() { if(running)elapsed+=Clock.Ticks-start; running=false; }
 internal TimeSpan Elapsed => TimeSpan.FromTicks((elapsed+(running?Clock.Ticks-start:0))/100);
}
internal static class Runtime {
 internal static long Allocated, Heap;
 internal static double Pause;
 internal static int[] Collections = new int[3];
 internal static double[] Pauses = [];
 internal static long GetTotalAllocatedBytes(bool precise=false) => Allocated;
 internal static TimeSpan GetTotalPauseDuration() => TimeSpan.FromMilliseconds(Pause);
 internal static int CollectionCount(int generation) => Collections[generation];
 internal static Info GetGCMemoryInfo(System.GCKind kind) => new();
 internal sealed class Info {
  internal TimeSpan[] PauseDurations => Pauses.Select(TimeSpan.FromMilliseconds).ToArray();
  internal long HeapSizeBytes => Heap;
 }
}
internal static class ScriptPool {
 internal static int ThreadCount;
 internal static long PendingWorkItemCount, CompletedWorkItemCount;
 internal static IThreadPoolWorkItem? Work;
 internal static void UnsafeQueueUserWorkItem(IThreadPoolWorkItem work, bool preferLocal) { if(Work!=null)throw new InvalidOperationException("duplicate pending probe"); Work=work; }
 internal static void Complete() { var work=Work; Work=null; work?.Execute(); }
}
internal sealed class ScriptThread(Action action) {
 internal bool IsBackground { get; set; }
 internal string? Name { get; set; }
 internal bool IsAlive => false;
 internal void Start() { _=action; } // driver explicitly drains the actual queue
 internal bool Join(int milliseconds) => true;
 internal static void Sleep(int milliseconds) => throw new InvalidOperationException("oracle attempted sleep");
}
