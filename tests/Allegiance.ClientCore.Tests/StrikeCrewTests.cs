using System.Text.Json;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>Bots man the turrets of their side's strike bombers (<c>finale_crew_seconds</c>).</summary>
public sealed class StrikeCrewTests
{
    [Theory] [InlineData("0")] [InlineData("25")] [InlineData("60")]
    public void The_option_accepts_its_range(string value) => Assert.Equal(double.Parse(value), Read(value).CrewSeconds);

    [Theory] [InlineData("-1")] [InlineData("61")]
    public void A_wrong_value_is_refused(string value) => Assert.Throws<ArgumentException>(() => Read(value));

    [Fact]
    public void It_is_off_by_default() => Assert.Equal(0, McpTools.ReadFinaleSettings(new Dictionary<string, JsonElement>(), false).CrewSeconds);

    private static ShowcaseFinale.Settings Read(string value) => McpTools.ReadFinaleSettings(
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>($$"""{"finale_crew_seconds":{{value}}}""")!, false);

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Pilots_spread_over_the_waiting_bombers_and_leave_other_ships_alone()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        const short bomberHull = 24;   // Hvy Bomber: two fixed guns, two turrets
        var hull = core.HullTypes[bomberHull];
        Assert.Equal(Showcase.HullRole.Bomber, Showcase.ClassifyHull(hull));
        var guns = new List<ExpandedPartData>();
        short gun = core.PartTypes.First(p => p.Value.Type is DataPartTypeIGC.Weapon).Key;
        for (byte mount = 0; mount < hull.MaxWeapons; mount++) guns.Add(new() { PartId = gun, MountId = mount, Amount = 1 });
        var world = new Dictionary<short, ShipEntity>();
        void Add(short id, short side, short station, short parent = -1, short seat = -1)
        {
            var ship = new ShipEntity { ShipId = id };
            // The world alone writes these (internal setters).
            void Set(string name, object value) => typeof(ShipEntity).GetProperty(name)!.SetValue(ship, value);
            Set(nameof(ShipEntity.SideId), side); Set(nameof(ShipEntity.StationId), station); Set(nameof(ShipEntity.HullId), bomberHull);
            Set(nameof(ShipEntity.Loadout), guns); Set(nameof(ShipEntity.ParentId), parent); Set(nameof(ShipEntity.BoardTurretId), seat);
            world[id] = ship;
        }
        Add(10, 0, 5); Add(11, 0, 5); Add(12, 1, 5); Add(13, 0, 6);
        Assert.Equal(new short?[] { 10, 11 }, new short[] { 100, 101 }.Select(me => BotManager.StrikeBomberWithOpenTurret(world.Values, 5, 0, me)).Order().ToArray());
        // Both turrets of the first are manned: everybody goes to the second.
        for (short seat = hull.MaxFixedWeapons; seat < hull.MaxWeapons; seat++) Add((short)(20 + seat), 0, 5, 10, seat);
        Assert.All(new short[] { 100, 101 }, me => Assert.Equal((short)11, BotManager.StrikeBomberWithOpenTurret(world.Values, 5, 0, me)));
        Assert.Null(BotManager.StrikeBomberWithOpenTurret(world.Values, 7, 0, 100));
    }
}
