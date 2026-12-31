using System.Reflection;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>Domingo 2026-12-31: his fighter, flown by the AI pilot beside the bomber, fired at nothing. A target must be a ship its side sees.</summary>
public sealed class SeenTargetsTests
{
    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(true, false, true)]     // on the own scanner
    [InlineData(false, true, true)]     // a friend sees it
    [InlineData(false, false, false)]   // nobody does: it is not on the screen either
    public void Guards_and_fighters_go_only_for_a_ship_that_is_seen(bool ownScanner, bool sideSees, bool target)
    {
        Require.Artwork();
        var world = new ClientWorld();
        BM1BombRunWorld.Fill(world);
        BM1BombRunWorld.Pilot(world, 11, "Me");
        BM1BombRunWorld.Pilot(world, 21, "Enemy", side: 1);
        BM1BombRunWorld.Flying(world, 11, BM1BombRunWorld.Fighter);
        BM1BombRunWorld.Flying(world, 21, BM1BombRunWorld.Fighter, x: 400);
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        typeof(ClientWorld).GetProperty("MyShipId", any)!.SetValue(world, (short?)11);
        typeof(ClientWorld).GetProperty("MySideId", any)!.SetValue(world, (short?)0);
        typeof(ClientWorld).GetProperty("OwnSightActive", any)!.SetValue(world, true);   // a player's client, not a bot's
        var enemy = world.Ships[21];
        typeof(ShipEntity).GetProperty("OwnSight", any)!.SetValue(enemy, ownScanner);
        typeof(ShipEntity).GetField("Viewer", any)!.SetValue(enemy, world);
        typeof(ShipEntity).GetField("StatusSeen", any)!.SetValue(enemy, sideSees);

        Assert.Equal(target, enemy.Seen);
        Assert.Equal(target ? [(short)21] : [], BotManager.HeroEnemies(world, 0, 1, new Vector3(300, 0, 0)).Select(e => e.Id));
    }
}
