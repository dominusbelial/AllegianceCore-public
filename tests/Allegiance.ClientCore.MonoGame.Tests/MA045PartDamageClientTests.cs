using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-045 — the pilot's side of the ruleset <c>modern-1</c>: the own-shot echo leaves out the gun the server does
/// not fire, recordings keep the message, and the option belongs to a local skirmish.</summary>
public sealed class MA045PartDamageClientTests
{
    private static ExpandedPartData Part(byte mount) => new() { PartId = (short)(500 + mount), MountId = mount };

    [Fact]
    public void An_offline_gun_draws_no_shots_until_the_server_says_it_works()
    {
        var world = new ClientWorld();
        ExpandedPartData[] loadout = [Part(0), Part(1)];
        double now = 0;
        int[] Mounts()
        {
            var fired = new HashSet<int>();
            var echo = new OwnShotEcho();
            for (int i = 0; i < 128; i++, now += 1.0 / 64)
            {
                var guns = world.PartDamage.Firing(7, loadout).Select(p => new OwnShotWeapon(p.MountId, 100, 0.25f, 0f, 0, 0f, 1000f, 2f, false, 0f, 1, 41)).ToArray();
                foreach (var shot in echo.Update(guns, new OwnShotFireState(ShipControlState.AllWeapons),
                    new OwnShotContext(default, Orientation.Identity, default, 1f, 1f, now, (long)(now * 1000)))) fired.Add(shot.MountId);
            }
            return [.. fired.Order()];
        }
        Assert.Equal([0, 1], Mounts());
        world.Apply(new PartDamageUpdate { ShipId = 7, OfflineMount = 1 });
        Assert.Equal([0], Mounts());
        world.Apply(new PartDamageUpdate { ShipId = 8, OfflineMount = 1 });   // about another ship: ours is a new one
        Assert.Equal([0, 1], Mounts());
        world.Apply(new PartDamageUpdate { ShipId = 7, OfflineMount = 0 });
        Assert.Equal([1], Mounts());
        world.Apply(new PartDamageUpdate { ShipId = 7 });
        Assert.Equal([0, 1], Mounts());
        Assert.Same(loadout, world.PartDamage.Firing(7, loadout));            // no work without damage
    }

    [Fact]
    public void The_engine_share_is_for_the_ship_it_was_sent_for()
    {
        var world = new ClientWorld();
        Assert.Equal(1f, world.PartDamage.EngineShare(7));
        world.Apply(new PartDamageUpdate { ShipId = 7, EngineStep = 4 });
        Assert.Equal(PartDamageRules.EngineFloor, world.PartDamage.EngineShare(7));
        Assert.Equal(1f, world.PartDamage.EngineShare(8));
        Assert.Equal(1f, world.PartDamage.EngineShare(-1));
    }

    [Fact]
    public void Recordings_keep_the_message() => Assert.Contains(PartDamageUpdate.Fmid, MatchRecordingPrivacy.Recorded);

    [SkippableFact, Trait("Requires", "Artwork")]
    public void A_skirmish_takes_the_ruleset_and_a_hosted_game_refuses_it()
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        Assert.Null(new SkirmishOptions().CreateConfig(art).Games[0].Ruleset);
        Assert.Equal("modern-1", new SkirmishOptions { Ruleset = "modern-1" }.CreateConfig(art).Games[0].Ruleset);
        Assert.Contains("local skirmish", Assert.Throws<ArgumentException>(() => new SkirmishOptions { HostLan = true, Ruleset = "modern-1" }.CreateConfig(art)).Message);
    }
}
