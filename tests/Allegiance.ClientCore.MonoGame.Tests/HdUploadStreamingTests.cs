using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>PW1 — slice plan, upload scheduler, streamed set and pre-warm fit. The GL side
/// is covered by <c>tools/hd2-proof --compressed-test</c>.</summary>
public sealed class HdUploadStreamingTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private sealed class Clock { public double Ms; }

    private sealed class FakeJob(Clock clock, int steps, double cost, string name = "", List<string>? order = null) : IHdUploadJob
    {
        public HdUploadPriority Priority { get; set; } = HdUploadPriority.Visible;
        public int DrawableAfter { get; init; } = int.MaxValue;
        public bool Waits { get; set; }
        public int Done { get; private set; }
        public int Polls { get; private set; }
        public bool Drawable => Done >= DrawableAfter;
        public HdUploadStep Step()
        {
            Polls++;
            if (Waits) return HdUploadStep.Waiting;
            clock.Ms += cost; Done++; order?.Add(name);
            return Done == steps ? HdUploadStep.Finished : HdUploadStep.Progress;
        }
    }

    [Fact]
    public void A_frame_stops_before_the_slice_that_would_pass_the_budget()
    {
        var clock = new Clock();
        var uploads = new HdUploadScheduler(() => clock.Ms);
        var job = new FakeJob(clock, steps: 100, cost: .6);
        uploads.Add(job);
        int frames = 0;
        while (uploads.Count > 0)
        {
            uploads.Pump(2);
            Assert.InRange(uploads.LastFrameMs, .1, 2);
            frames++;
        }
        Assert.Equal(100, job.Done);
        Assert.Equal(34, frames);   // three 0.6 ms slices fit in 2 ms
    }

    [Fact]
    public void A_spent_budget_still_moves_one_slice()
    {
        var clock = new Clock();
        var uploads = new HdUploadScheduler(() => clock.Ms);
        var job = new FakeJob(clock, steps: 3, cost: 5);
        uploads.Add(job);
        Assert.Equal(1, uploads.Pump(0));
        Assert.Equal(1, uploads.Pump(0));
        Assert.Equal(1, uploads.Pump(0));
        Assert.Equal(0, uploads.Count);
        Assert.Equal(0, uploads.Pump(0));
    }

    [Fact]
    public void Visible_work_goes_first_and_undrawable_sets_before_detail()
    {
        var clock = new Clock();
        var order = new List<string>();
        var uploads = new HdUploadScheduler(() => clock.Ms);
        uploads.Add(new FakeJob(clock, 1, 1, "prewarm", order) { Priority = HdUploadPriority.Prewarm });
        uploads.Add(new FakeJob(clock, 1, 1, "sector", order) { Priority = HdUploadPriority.Sector });
        uploads.Add(new FakeJob(clock, 3, 1, "a", order) { DrawableAfter = 1 });
        uploads.Add(new FakeJob(clock, 3, 1, "b", order) { DrawableAfter = 1 });
        uploads.Pump(1000);
        Assert.Equal(["a", "b", "a", "a", "b", "b", "sector", "prewarm"], order);
    }

    [Fact]
    public void A_job_waiting_for_the_disk_is_polled_once_and_blocks_nobody()
    {
        var clock = new Clock();
        var uploads = new HdUploadScheduler(() => clock.Ms);
        var waiting = new FakeJob(clock, 1, 1) { Waits = true };
        var ready = new FakeJob(clock, 2, 1);
        uploads.Add(waiting); uploads.Add(ready);
        Assert.Equal(2, uploads.Pump(12));
        Assert.Equal(1, waiting.Polls);
        Assert.Equal(1, uploads.Count);
    }

    [Fact]
    public void Only_a_bounded_number_of_jobs_read_ahead()
    {
        var clock = new Clock();
        var uploads = new HdUploadScheduler(() => clock.Ms);
        var jobs = Enumerable.Range(0, 100).Select(_ => new FakeJob(clock, 1, 1) { Waits = true }).ToArray();
        foreach (var job in jobs) uploads.Add(job);
        for (int i = 0; i < 5; i++) uploads.Pump(12);
        Assert.Equal(HdUploadScheduler.MaxWaitingJobs, jobs.Count(j => j.Polls > 0));
    }

    [Theory]
    [InlineData(4096, 4096, 7, 0)]
    [InlineData(4096, 1024, 5, 1)]
    [InlineData(64, 2048, 4, 0)]
    [InlineData(2, 2, 7, 0)]
    public void Slices_cover_every_block_once_and_stay_small(int width, int height, int bc, int first)
    {
        var dds = new HdDds(width, height, 1 + (int)Math.Log2(Math.Max(width, height)), bc);
        var plan = HdSlicePlan.Build([dds], [first]);
        Assert.Equal(dds.BytesFrom(first), plan.Slices.Sum(s => (long)s.Bytes));
        Assert.All(plan.Slices, s => Assert.InRange(s.Bytes, 1, HdSlicePlan.SliceBytes));
        foreach (var level in plan.Slices.GroupBy(s => s.Level))
        {
            int row = 0; long offset = dds.LevelOffset(level.Key);
            foreach (var s in level)
            {
                Assert.Equal(row, s.Y); Assert.Equal(offset, s.Offset);
                row += s.Height; offset += s.Bytes;
            }
            Assert.Equal(Math.Max(1, height >> level.Key), row);
            Assert.True(level.Last().EndsLevel);
            Assert.Single(level, s => s.EndsLevel);
        }
        // Coarse to fine, and the file ends where the last level does.
        Assert.Equal(plan.Slices.Select(s => s.Level).OrderDescending(), plan.Slices.Select(s => s.Level));
        Assert.Equal(148 + dds.BytesFrom(0), dds.LevelOffset(dds.Levels - 1) + dds.LevelBytes(dds.Levels - 1));
    }

    [Fact]
    public void Every_map_is_in_the_first_picture()
    {
        HdDds[] maps = [new(4096, 4096, 13, 7), new(2048, 2048, 12, 5), new(128, 128, 8, 4)];
        var plan = HdSlicePlan.Build(maps, [0, 0, 0]);
        var picture = plan.Slices.Take(plan.DrawableAfter).ToArray();
        for (int map = 0; map < 3; map++)
            Assert.Equal(Math.Min(256, maps[map].Width), picture.Where(s => s.Map == map).Max(s => s.Width));
        Assert.True(picture.Sum(s => (long)s.Bytes) < 200_000);
        Assert.All(plan.Slices.Skip(plan.DrawableAfter), s => Assert.True(s.Width > 256));
    }

    private sealed class FakeTarget(int maps) : IHdMapTarget
    {
        public readonly List<byte>[] Data = Enumerable.Range(0, maps).Select(_ => new List<byte>()).ToArray();
        public readonly List<(int, int)> Finest = [];
        public int Allocated;
        public void Allocate(int map) => Allocated++;
        public void Upload(in HdSlice slice, byte[] data) => Data[slice.Map].AddRange(data.Take(slice.Bytes));
        public void SetFinestLevel(int map, int level) => Finest.Add((map, level));
        public void Dispose() { }
    }

    [Fact]
    public void A_stream_delivers_the_file_bytes_and_sharpens_level_by_level()
    {
        var dds = new HdDds(2048, 2048, 12, 7);
        var file = new byte[148 + dds.BytesFrom(0)];
        new Random(1).NextBytes(file);
        WithFile(file, path =>
        {
            var plan = HdSlicePlan.Build([dds], [1]);
            var target = new FakeTarget(1);
            using var stream = new HdMapStream([path], plan, target);
            Assert.True(stream.Step());                 // storage first, no file data needed
            Assert.False(stream.Drawable);
            Assert.True(SpinWait.SpinUntil(() =>
            {
                stream.Step();
                if (stream.Drawable && target.Finest.Count > 0) Assert.True(target.Finest[^1].Item2 <= 3);
                return stream.Complete;
            }, 10_000));
            Assert.Equal(1, target.Allocated);
            Assert.Equal(Enumerable.Range(1, 11).Reverse(), target.Finest.Select(f => f.Item2));
            var expected = Enumerable.Range(1, 11).Reverse()
                .SelectMany(level => file.Skip((int)dds.LevelOffset(level)).Take(dds.LevelBytes(level)));
            Assert.Equal(expected, target.Data[0]);
        });
    }

    [Fact]
    public void A_truncated_file_fails_the_stream_instead_of_hanging()
        => WithFile(new byte[1000], path =>
        {
            var dds = new HdDds(1024, 1024, 11, 7);
            using var stream = new HdMapStream([path], HdSlicePlan.Build([dds], [0]), new FakeTarget(1));
            Assert.Throws<EndOfStreamException>(() => SpinWait.SpinUntil(() => { stream.Step(); return false; }, 10_000));
        });

    private static HdPrewarm.Candidate Material(string name, params long[] bytes) => new(new HdPack.Material(name, name, true), bytes);

    [Fact]
    public void Prewarm_gives_everyone_the_base_detail_then_the_largest_full_detail()
    {
        HdPrewarm.Candidate[] all = [Material("fighter", 1, 4, 8), Material("station", 1, 10, 40), Material("bomber", 1, 5, 20)];
        var fit = HdPrewarm.Fit(all, capBytes: 55, baseStep: 1);
        Assert.Equal(["station", "bomber", "fighter"], HdPrewarm.Fit(all, 1000, 1).Select(c => c.Material.Model));
        Assert.Equal([("station", 40L), ("fighter", 8L), ("bomber", 5L)], fit.Select(c => (c.Material.Model, c.Bytes)));
        Assert.True(fit.Sum(c => c.Bytes) <= 55);
    }

    [Fact]
    public void Prewarm_never_plans_past_its_cap()
    {
        var random = new Random(7);
        for (int run = 0; run < 200; run++)
        {
            var all = Enumerable.Range(0, random.Next(1, 60)).Select(i =>
            {
                long top = random.Next(1, 4000);
                return Material("m" + i, top / 16, top / 4, top);
            }).ToArray();
            long cap = random.Next(1, 40_000);
            Assert.True(HdPrewarm.Fit(all, cap, 1).Sum(c => c.Bytes) <= cap);
        }
    }

    [Fact]
    public void Prewarm_names_the_coarsest_of_equal_steps()
        => Assert.Equal(1, Assert.Single(HdPrewarm.Fit([Material("probe", 1, 4, 4, 4)], 100, 1)).Step);

    [SkippableFact]
    public void Prewarm_models_come_from_the_civilizations_in_the_match()
    {
        Require.Artwork();
        var assets = new DirectoryAssetSource(ExternalPaths.Require(ExternalResourceKind.Artwork));
        var core = ShopCatalog.TryLoad(assets)!.Core!;
        var all = HdPrewarm.ModelsFor(core, core.Civilizations.Keys);
        foreach (var civ in core.Civilizations.Values)
        {
            var models = HdPrewarm.ModelsFor(core, [civ.CivilizationId]);
            var stems = models.Select(m => m.Stem).ToHashSet();
            Assert.Contains(core.StationTypes[civ.InitialStationTypeId].ModelName.Trim().ToLowerInvariant(), stems);
            Assert.Contains(core.HullTypes[civ.Lifepod].ModelName.Trim().ToLowerInvariant(), stems);
            Assert.True(models.Count < all.Count, $"civilization {civ.Name} lists every model");
            var textures = HdPrewarm.TexturesFor(models, assets);
            Assert.NotEmpty(textures);
            Assert.All(textures.Take(20), t => Assert.Contains(t.Model, stems));
            output.WriteLine($"{civ.CivilizationId} {civ.Name}: {models.Count} models, {textures.Select(t => t.Texture.ToLowerInvariant()).Distinct().Count()} textures");
        }
        // Gigacorp's own fighters are not in a Dreghklar-only match (RosterPlanner.CivModelPrefixes).
        Assert.DoesNotContain(HdPrewarm.ModelsFor(core, [1]), m => m.Stem.StartsWith("wc_gc", StringComparison.Ordinal));
        Assert.Contains(HdPrewarm.ModelsFor(core, [18]), m => m.Stem.StartsWith("wc_gc", StringComparison.Ordinal));
        Assert.Empty(HdPrewarm.ModelsFor(core, [9999]));
    }

    [Fact]
    public void Totals_count_slow_frames_and_report_once_a_minute()
    {
        var totals = new HdUploadTotals();
        Assert.False(totals.SummaryDue(0));
        totals.Frame(1, 10); totals.Frame(9, 30, flying: true); totals.Frame(25, 20); totals.Set(1048576);
        Assert.False(totals.SummaryDue(5));
        Assert.Equal("1 sets, 1.00 MiB, worst frame 25.0 ms (flying 9.0), 2 over 8 ms, 1 over 20 ms, 0 evictions", totals.ToString());
        Assert.True(totals.SummaryDue(65));
        Assert.False(totals.SummaryDue(200));
        Assert.Equal(30, totals.PeakResidentBytes);
    }

    private static void WithFile(byte[] data, Action<string> test)
    {
        string path = Path.Combine(Path.GetTempPath(), "pw1-" + Guid.NewGuid());
        File.WriteAllBytes(path, data);
        try { test(path); } finally { File.Delete(path); }
    }
}
