using System.Text.Json;
using Allegiance.ClientCore.Browser.Pages;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.Game.Browser.Tests;

public sealed class P1132QuickPlayTests
{
    private static readonly Uri Page = new("https://game.invalid/play/");
    private static BrowserServer Server(string id = "first") => new(id, "server", 6073, "mission", "PCore001.igc",
        true, "issuer", "wss://game.invalid/game", AcceptsGuests: true, MaxPlayers: 64,
        Missions: [new(1, "running", Game: new(true, 32))]);

    [Fact]
    public void A_quick_play_ship_waits_until_the_pilot_steers()
    {
        FlightInputState nothing = default, left = new FlightInputState() with { YawLeft = true };
        Assert.False(QuickPlayWait.PilotTookOver(false, nothing, false, false, false));
        Assert.True(QuickPlayWait.PilotTookOver(false, left, false, false, false));
        Assert.True(QuickPlayWait.PilotTookOver(false, nothing with { ThrottleChanged = true }, false, false, false));
        Assert.True(QuickPlayWait.PilotTookOver(false, nothing, false, true, false));
        Assert.True(QuickPlayWait.PilotTookOver(false, nothing, false, false, true));
        Assert.True(QuickPlayWait.PilotTookOver(true, nothing, true, false, false));
        Assert.False(QuickPlayWait.PilotTookOver(true, left, false, true, true));   // typing in the chat
        Assert.False(QuickPlayWait.PadUsed(default));
        Assert.True(QuickPlayWait.PadUsed(new GamePadState(new Vector2(.5f, 0), default, 0, 0)));
    }

    [Fact]
    public void First_joinable_listing_and_first_running_open_mission_preserve_directory_order()
    {
        var first = Server() with { Missions = [new(1, "waiting"), new(2, "locked", true, Game: new(true, 32)),
            new(3, "full", PlayerCount: 32, Game: new(true, 32)), new(4, "open", Game: new(true, 32)),
            new(5, "later", Game: new(true, 32))] };
        var choice = BrowserQuickPlay.First(Page, [Server("locked") with { PasswordRequired = true }, first, Server("later")], "2.0.0", true);
        Assert.Same(first, choice!.Server);
        Assert.Equal(4u, choice.Mission!.Cookie);
        Assert.Equal("later", BrowserQuickPlay.First(Page, [first, Server("later")], "2.0.0", false, "later")!.Server.Id);
        Assert.Null(BrowserQuickPlay.First(Page, [first], "2.0.0", true, "absent"));
    }

    [Theory]
    [InlineData("full")]
    [InlineData("capacity unknown")]
    [InlineData("password")]
    [InlineData("route")]
    [InlineData("origin")]
    [InlineData("core")]
    [InlineData("guests")]
    [InlineData("version")]
    [InlineData("not running")]
    [InlineData("mission capacity unknown")]
    public void Ineligible_listing_is_skipped(string reason)
    {
        var bad = reason switch
        {
            "full" => Server() with { PlayerCount = 64 },
            "capacity unknown" => Server() with { MaxPlayers = 0 },
            "password" => Server() with { PasswordRequired = true },
            "route" => Server() with { WebSocketUrl = null },
            "origin" => Server() with { WebSocketUrl = "wss://other.invalid/game" },
            "core" => Server() with { CoreFile = "other.igc" },
            "guests" => Server() with { AcceptsGuests = false },
            "version" => Server() with { MinClientVersion = "3.0.0" },
            "not running" => Server() with { Missions = [new(1, "waiting", Game: new(false, 32))] },
            _ => Server() with { Missions = [new(1, "unknown", Game: new(true))] },
        };
        Assert.Equal("second", BrowserQuickPlay.First(Page, [bad, Server("second")], "2.0.0", true)!.Server.Id);
        Assert.Null(BrowserQuickPlay.First(Page, [bad], "2.0.0", true));
    }

    [Fact]
    public void Signed_in_identity_and_legacy_single_mission_keep_the_existing_gates()
    {
        var legacy = Server() with { Missions = null, Game = new(true, 64), AcceptsGuests = false, MinClientVersion = "v2.0.0" };
        Assert.Null(BrowserQuickPlay.First(Page, [legacy], null, false));
        Assert.Null(BrowserQuickPlay.First(Page, [legacy], "2.0.0", true));
        Assert.NotNull(BrowserQuickPlay.First(Page, [legacy], "V2.0.0", false));
        Assert.Null(BrowserQuickPlay.First(Page, [legacy with { Verified = false }], "2.0.0", false));
        string json = JsonSerializer.Serialize(new[] { Server() }, BrowserJoinJson.Default.BrowserServerArray);
        var decoded = JsonSerializer.Deserialize(json, BrowserJoinJson.Default.BrowserServerArray)!;
        Assert.Equal(1u, BrowserQuickPlay.First(Page, decoded, "2.0.0", true)!.Mission!.Cookie);
    }

    [Fact]
    public void Join_roster_purchase_and_launch_advance_only_on_receipts()
    {
        var flow = new QuickPlayFlow();
        flow.Launched(); flow.Purchased(); flow.RosterReady();
        Assert.Equal(QuickPlayFlow.Step.Join, flow.Current);
        flow.Joined(); Assert.Equal(QuickPlayFlow.Step.Roster, flow.Current);
        flow.RosterReady(); Assert.Equal(QuickPlayFlow.Step.Buy, flow.Current);
        flow.Purchased(); Assert.Equal(QuickPlayFlow.Step.Launch, flow.Current);
        flow.Launched(); Assert.Equal(QuickPlayFlow.Step.Flight, flow.Current);
        Assert.Equal(1, flow.BuyAttempts); Assert.Equal(1, flow.LaunchAttempts);
        flow.Refused("late packet"); Assert.Equal(QuickPlayFlow.Step.Flight, flow.Current);
    }

    [Theory]
    [InlineData(QuickPlayFlow.Step.Join, QuickPlayFlow.Step.Failed)]
    [InlineData(QuickPlayFlow.Step.Roster, QuickPlayFlow.Step.Failed)]
    [InlineData(QuickPlayFlow.Step.Buy, QuickPlayFlow.Step.Hangar)]
    [InlineData(QuickPlayFlow.Step.Launch, QuickPlayFlow.Step.Hangar)]
    public void Each_refusal_or_timeout_ends_visibly_and_purchase_launch_retry_exactly_once(QuickPlayFlow.Step at, QuickPlayFlow.Step end)
    {
        var flow = At(at);
        flow.Refused("refused or timed out");
        if (at is QuickPlayFlow.Step.Buy or QuickPlayFlow.Step.Launch)
        {
            Assert.Equal(at, flow.Current);
            flow.Refused("second attempt refused");
        }
        Assert.Equal(end, flow.Current);
        Assert.NotNull(flow.Reason);
        Assert.InRange(flow.BuyAttempts, 0, 2); Assert.InRange(flow.LaunchAttempts, 0, 2);
    }

    [Fact]
    public void Retry_can_succeed_in_each_phase_without_rejoining()
    {
        var flow = At(QuickPlayFlow.Step.Buy);
        flow.Refused("purchase refused"); flow.Purchased();
        flow.Refused("launch refused"); flow.Launched();
        Assert.Equal(QuickPlayFlow.Step.Flight, flow.Current);
        Assert.Equal(2, flow.BuyAttempts); Assert.Equal(2, flow.LaunchAttempts);
    }

    private static QuickPlayFlow At(QuickPlayFlow.Step step)
    {
        var flow = new QuickPlayFlow();
        if (step >= QuickPlayFlow.Step.Roster) flow.Joined();
        if (step >= QuickPlayFlow.Step.Buy) flow.RosterReady();
        if (step >= QuickPlayFlow.Step.Launch) flow.Purchased();
        return flow;
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Every_static_core_civilization_gets_its_native_default_hull_and_loadout()
    {
        Require.Artwork();
        var raw = ShopCatalog.TryLoad(ExternalPaths.Resolve(ExternalResourceKind.Artwork))!;
        Assert.NotEmpty(raw.Core!.Civilizations);
        foreach (var civ in raw.Core.Civilizations.Values)
        {
            var station = raw.StationTypes![civ.InitialStationTypeId];
            var offered = raw.FilteredFor(station.TtbmLocal, TechTreeBitMask.FromBytes(civ.TtbmBaseTechs));
            var shop = new ShopModel(offered, civ.Lifepod, [], money: 0);
            Assert.True(AutoLaunchLoadout.SelectDefault(shop), civ.Name + ": " + shop.BlockReason);
            Assert.Equal(offered.Hulls.First(h => h.Price == 0).HullId, shop.EffectiveHullId);
            Assert.NotEmpty(shop.ChosenParts);
            Assert.All(shop.ChosenParts, part => Assert.NotNull(shop.PartById(part.PartId)));
            Console.WriteLine($"civ={civ.CivilizationId} hull={shop.EffectiveHullId} parts={shop.ChosenParts.Count} cost={shop.Cost}");
        }
    }
}
