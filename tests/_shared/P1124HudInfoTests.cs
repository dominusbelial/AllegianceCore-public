using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection(AllocationMeasurementCollection.Name)]
public sealed class P1124HudInfoTests
{
    [Theory]
    [InlineData("flight", "Classic")]
    [InlineData("flight", "Modern")]
    [InlineData("order", "Classic")]
    [InlineData("ballot", "Modern")]
    [InlineData("docked", "Classic")]
    [InlineData("docked", "Modern")]
    [InlineData("countdown", "Classic")]
    [InlineData("countdown", "Modern")]
    [InlineData("boarded", "Modern")]
    public void Actual_head_builders_read_world_values(string scenario, string style)
    {
        using var json = JsonDocument.Parse(P1124HudInfoFixture.Export(scenario, style));
        var root = json.RootElement;
        Assert.Equal("Sol", root.GetProperty("Console").GetProperty("SectorName").GetString());
        Assert.Equal(2, root.GetProperty("Console").GetProperty("Lives").GetInt32());
        Assert.Equal(4, root.GetProperty("Console").GetProperty("MissionKills").GetInt32());
        Assert.Equal(scenario == "countdown" ? 870 : 30, root.GetProperty("MissionClockSeconds").GetInt32());
        Assert.Equal(scenario == "countdown", root.GetProperty("MissionCountdown").GetBoolean());
        Assert.Equal(2, root.GetProperty("sites").GetArrayLength());
        Assert.Single(root.GetProperty("edges").EnumerateArray());
        Assert.Equal(13, root.GetProperty("warnings").GetProperty("2").GetInt32());
        Assert.Equal(1, root.GetProperty("enemies").GetProperty("2").GetInt32());
        Assert.Equal(0, root.GetProperty("owners").GetProperty("1").GetProperty("Owner").GetInt32());
        Assert.Equal(1, root.GetProperty("owners").GetProperty("1").GetProperty("Secondary").GetInt32());
        Assert.Contains(root.GetProperty("highlights").EnumerateArray(), e => e.GetInt32() == 2);
        if (scenario == "order")
        {
            Assert.Contains("Home", root.GetProperty("Console").GetProperty("AcceptedOrder").GetString());
            Assert.Contains("Home", root.GetProperty("Console").GetProperty("QueuedOrder").GetString());
        }
        if (scenario == "ballot") Assert.Equal("Change commander?", root.GetProperty("Console").GetProperty("VoteText").GetString());
        if (scenario == "docked") Assert.Equal("Ceto", root.GetProperty("Console").GetProperty("ViewedSectorName").GetString());
        if (scenario == "boarded") Assert.Equal("Carrier", root.GetProperty("Console").GetProperty("CarrierName").GetString());
        else
        {
            if (scenario != "docked") Assert.NotEmpty(root.GetProperty("InventoryPane").GetProperty("Rows").EnumerateArray());
            Assert.Contains("Gatling", root.GetProperty("FlightPartsLine").GetString());
            var cargoLine = root.GetProperty("CargoLine").GetString()!;
            Assert.Contains(">> SELECTED ", cargoLine);
            Assert.DoesNotContain("@", cargoLine);   // names, not mount and part numbers
        }
    }

    [Fact]
    public void Warm_C1_builders_map_and_measured_geometry_allocate_zero_bytes()
    {
        using var fixture = new P1124HudInfoFixture("all");
        var console = fixture.Bind<Func<HudConsoleText>>("BuildConsoleText");
        var cargo = fixture.Bind<Func<string?>>("BuildCargoHudText");
        var parts = fixture.Bind<Func<string?>>("BuildFlightPartsHudText");
        var notices = fixture.Bind<Func<HudNotice[]>>("BuildTipNotices");
        var weapons = fixture.Bind<Func<ShipEntity, float, IReadOnlyList<WeaponStatusRow>>>("BuildWeaponStatusRows");
        var inventory = fixture.Bind<Func<ShipEntity, ServerShipUpdate, HudInventoryPane?>>("BuildInventoryPane");
        Assert.Equal("100/200  |  READY", HudStringCache.WeaponStatus(100, 200, true, "READY"));
        Assert.Equal("--  |  READY", HudStringCache.WeaponStatus(0, 0, false, "READY"));
        var feedback = fixture.Game.GetType().GetMethod("UpdateBrowserHudFeedback", P1124HudInfoFixture.Hidden)
            ?.CreateDelegate<Action>(fixture.Game);
        var gameState = new HudGameStateInputs();
        var buffers = new HudSnapshotBuffers();
        var map = new FlightMinimapInputs(); var geometry = new MinimapLayoutCache();
        Func<string, System.Numerics.Vector2> measure = static text => new(text.Length * 7, 16);
        for (int i = 0; i < 1000; i++) Step();
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) Step();
            allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        }
        var labels = new List<string>();
        if (allocated != 0)
        {
            foreach (var (label, action) in new (string, Action)[] {
                ("console", () => console()), ("cargo", () => cargo()), ("parts", () => parts()),
                ("notices", () => notices()), ("weapons", () => weapons(fixture.Own, .5f)),
                ("inventory", () => inventory(fixture.Own, fixture.Own.Latest!)),
                ("map", () => map.Capture(fixture.World, P1124HudInfoFixture.Catalog, 10, 10000)),
                ("geometry", () => geometry.Get(map.Sites, map.Edges, map.Current, 1920, 1080, measure)) })
            {
                long b = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++) action();
                labels.Add(label + ": " + (GC.GetAllocatedBytesForCurrentThread() - b));
            }
        }
        Assert.True(allocated == 0, string.Join(", ", labels));
        void Step()
        {
            feedback?.Invoke(); gameState.Capture(fixture.World, true);
            buffers.CaptureConsole(console()); cargo(); parts(); buffers.Notices.Set(notices());
            buffers.WeaponSystems.Set(weapons(fixture.Own, .5f));
            if (inventory(fixture.Own, fixture.Own.Latest!) is { } pane) buffers.CaptureInventory(pane);
            HudStringCache.WeaponStatus(100, 200, true, "READY");
            map.Capture(fixture.World, P1124HudInfoFixture.Catalog, 10, 10000);
            geometry.Get(map.Sites, map.Edges, map.Current, 1920, 1080, measure);
        }
    }

    [Fact]
    public void Cached_text_and_geometry_follow_real_mutations()
    {
        using var fixture = new P1124HudInfoFixture();
        var cargo = fixture.Bind<Func<string?>>("BuildCargoHudText");
        string? old = cargo(); fixture.SetSelection(0); Assert.NotEqual(old, cargo());
        var console = fixture.Bind<Func<HudConsoleText>>("BuildConsoleText");
        var previous = console(); Assert.Same(previous, console());
        fixture.World.Apply(new Ballot { BallotText = "A new ballot", BallotId = 4, TimeExpiration = uint.MaxValue });
        Assert.Equal("A new ballot", console().VoteText); Assert.NotSame(previous, console());
        var cache = new MinimapLayoutCache();
        var sites = new List<StarmapLayout.ClusterSite> { new(1, "Sol", 0, 0), new(2, "Ceto", 1, 0) };
        Func<string, System.Numerics.Vector2> measure = static text => new(text.Length * 7, 16);
        var first = cache.Get(sites, [], 1, 800, 480, measure);
        Assert.Same(first, cache.Get(sites, [], 1, 800, 480, measure));
        sites[0] = new(1, "Renamed", .1f, .2f);
        Assert.NotSame(first, cache.Get(sites, [], 1, 800, 480, measure));
        Assert.Contains(cache.Get(sites, [], 1, 800, 480, measure, "N").FooterLabels, l => l.Text.Contains("[N] EXPAND"));
    }

    [Fact]
    public void Ordinary_and_critical_feedback_keep_native_slots_and_expiry()
    {
        using var fixture = new P1124HudInfoFixture();
        for (int i = 0; i < 5; i++) fixture.Call("PushTip", "ordinary " + i, false);
        for (int i = 0; i < 6; i++) fixture.Call("PushTip", "critical " + i, true);
        var console = fixture.Bind<Func<HudConsoleText>>("BuildConsoleText");
        Assert.Equal(new[] { "ordinary 4", "ordinary 3", "ordinary 2" }, console().OrdinaryTips);
        Assert.Equal(4, console().CriticalTips.Count);
        fixture.Set("_nowSeconds", 17.5d); fixture.Call("PruneHudTips");
        Assert.Empty(console().CriticalTips); Assert.Equal(3, console().OrdinaryTips.Count);
    }
}
