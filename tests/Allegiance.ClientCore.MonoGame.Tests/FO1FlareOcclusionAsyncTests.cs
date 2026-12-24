using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>FO1 — verdict timing of the async flare occlusion test and the watchdog,
/// driven by a fake GPU. The real GPU half is checked by tools/fo1-flare-occlusion-proof.</summary>
public sealed class FO1FlareOcclusionAsyncTests
{
    private const float AlephNorm = 0.20f;

    private sealed class FakeGpu : IFlareDepthQueries
    {
        public int Capacity { get; init; } = 4;
        public bool HasDepth = true, SceneNearer = true, Ready;
        public Action? OnIssue, OnPoll;
        public readonly List<FlareQueryRequest> Issued = [];

        public bool Issue(IReadOnlyList<FlareQueryRequest> batch)
        {
            OnIssue?.Invoke();
            if (HasDepth) Issued.AddRange(batch);
            return HasDepth;
        }

        public bool TryGetResult(int slot, out bool sceneNearer)
        {
            OnPoll?.Invoke();
            sceneNearer = Ready && SceneNearer;
            return Ready;
        }
    }

    private sealed class Clock
    {
        private long _ticks;
        public long Now() => _ticks;
        public void Advance(double ms) => _ticks += (long)(ms / 1000.0 * Stopwatch.Frequency);
    }

    private static Color[]? MustNotRead(Rectangle _) => throw new InvalidOperationException("synchronous readback");

    // Always a fake clock, standing still unless a test advances it. On the real one, a test thread that waits 20 ms
    // for a processor inside a fake call trips the watchdog, and the probe turns itself off.
    private static FlareOcclusionProbe Async(FakeGpu gpu, Clock? clock = null, List<string>? log = null)
        => new(FlareOcclusionMode.Async, MustNotRead, gpu, (clock ?? new Clock()).Now, log is null ? null : log.Add);

    // Same order as Game1: begin, sample, then the flare asks.
    private static bool Frame(FlareOcclusionProbe probe, short warp = 7)
    {
        probe.BeginFrame();
        probe.SampleDeferred();
        return probe.Query(warp, 100, 100, AlephNorm, 1280, 720, 1280, 720);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(20)]
    public void The_flare_is_visible_until_the_answer_arrives_then_hidden(int gpuFrames)
    {
        var gpu = new FakeGpu();
        var probe = Async(gpu);
        Assert.False(Frame(probe));                 // asks
        Assert.False(Frame(probe));                 // submits
        for (int i = 1; i < gpuFrames; i++) Assert.False(Frame(probe));
        Assert.Single(gpu.Issued);                  // one outstanding test, however slow the GPU
        Assert.Equal(1, probe.InFlightCount);

        gpu.Ready = true;
        Assert.True(Frame(probe));
    }

    [Fact]
    public void The_old_verdict_stands_while_a_refresh_is_in_flight()
    {
        var gpu = new FakeGpu { Ready = true };
        var probe = Async(gpu);
        for (int i = 0; i < 3; i++) Frame(probe);
        gpu.Ready = false;
        gpu.SceneNearer = false;
        for (int i = 0; i < 2 * FlareOcclusionProbe.RefreshFrames; i++) Assert.True(Frame(probe));
        gpu.Ready = true;
        Assert.False(Frame(probe));
    }

    [Fact]
    public void An_answer_older_than_the_verdict_age_never_hides_the_flare()
    {
        var gpu = new FakeGpu();
        var probe = Async(gpu);
        for (int i = 0; i < FlareOcclusionProbe.MaxVerdictAgeFrames + 2; i++) Assert.False(Frame(probe));
        gpu.Ready = true;
        Assert.False(Frame(probe));
        // The stale answer is not used, but a fresh test follows and is.
        Assert.False(Frame(probe));
        Assert.True(Frame(probe));
    }

    [Fact]
    public void Refresh_rate_is_kept_when_the_gpu_is_fast()
    {
        var gpu = new FakeGpu { Ready = true };
        var probe = Async(gpu);
        for (int i = 0; i < 60; i++) Frame(probe);
        Assert.InRange(gpu.Issued.Count, 9, 12);
    }

    [Fact]
    public void Flares_across_the_screen_are_all_tested_up_to_the_slot_count()
    {
        var gpu = new FakeGpu { Capacity = 2 };
        var probe = Async(gpu);
        probe.BeginFrame();
        for (short warp = 1; warp <= 3; warp++)
            probe.Query(warp, warp * 300, 50 * warp, AlephNorm, 1280, 720, 1280, 720);
        probe.BeginFrame();
        probe.SampleDeferred();
        Assert.Equal(new short[] { 1, 2 }, gpu.Issued.Select(r => r.Sample.WarpId));
        Assert.Equal(2, gpu.Issued.Select(r => r.Slot).Distinct().Count());

        // The third gets a slot once one is free.
        gpu.Ready = true;
        for (int i = 0; i < 3; i++) Frame(probe, warp: 3);
        Assert.Contains(gpu.Issued, r => r.Sample.WarpId == 3);
    }

    [Fact]
    public void No_depth_or_no_gpu_tester_means_visible()
    {
        var gpu = new FakeGpu { HasDepth = false, Ready = true };
        var probe = Async(gpu);
        for (int i = 0; i < 20; i++) Assert.False(Frame(probe));
        Assert.Equal(0, probe.InFlightCount);
        gpu.HasDepth = true;                        // slots were given back
        for (int i = 0; i < 3; i++) Frame(probe);
        Assert.True(Frame(probe));

        var none = new FlareOcclusionProbe(FlareOcclusionMode.Async, MustNotRead);
        for (int i = 0; i < 5; i++) Assert.False(Frame(none));
        none.BeginFrame();
        none.SampleDeferred();
        Assert.Equal(0, none.PendingCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_slow_submit_or_poll_turns_the_test_off_and_logs_once(bool onIssue)
    {
        var clock = new Clock();
        var log = new List<string>();
        var gpu = new FakeGpu { Ready = true };
        var probe = Async(gpu, clock, log);
        for (int i = 0; i < 3; i++) Frame(probe);
        Assert.True(Frame(probe));

        if (onIssue) gpu.OnIssue = () => clock.Advance(21);
        else gpu.OnPoll = () => clock.Advance(21);
        for (int i = 0; i < 40; i++) Frame(probe);

        Assert.Equal(FlareOcclusionMode.Off, probe.Mode);
        Assert.False(Frame(probe));
        Assert.Contains("OFF for this session", Assert.Single(log));
        int issued = gpu.Issued.Count;
        for (int i = 0; i < 20; i++) Frame(probe);
        Assert.Equal(issued, gpu.Issued.Count);
    }

    [Theory]
    [InlineData(FlareOcclusionMode.Deferred)]
    [InlineData(FlareOcclusionMode.Blocking)]
    public void The_watchdog_also_covers_the_synchronous_arms(FlareOcclusionMode mode)
    {
        var clock = new Clock();
        var log = new List<string>();
        double cost = 19;
        int reads = 0;
        var probe = new FlareOcclusionProbe(mode, rect =>
        {
            reads++;
            clock.Advance(cost);
            return Enumerable.Repeat(LinearDepth.Encode(0.1f), rect.Width * rect.Height).ToArray();
        }, clock: clock.Now, log: log.Add);
        for (int i = 0; i < 20; i++) Frame(probe);
        Assert.Equal(mode, probe.Mode);             // 19 ms is under the limit
        Assert.Empty(log);

        cost = 662;
        reads = 0;
        for (int i = 0; i < 40; i++) Frame(probe);
        Assert.Equal(1, reads);
        Assert.Equal(FlareOcclusionMode.Off, probe.Mode);
        Assert.Single(log);
        Assert.False(Frame(probe));
    }

    [Fact]
    public void A_failing_query_turns_the_test_off_instead_of_throwing()
    {
        var log = new List<string>();
        var gpu = new FakeGpu { OnIssue = () => throw new InvalidOperationException("lost") };
        var probe = Async(gpu, log: log);
        for (int i = 0; i < 10; i++) Assert.False(Frame(probe));
        Assert.Equal(FlareOcclusionMode.Off, probe.Mode);
        Assert.Single(log);
    }
}
