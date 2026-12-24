using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Xunit;

namespace Allegiance.Core.Tests;

using Server = global::Allegiance.Server.Server;

/// <summary>
/// LM1 — MISSIONDEF tells every client how many helium-3 rocks the map was made
/// with per home and per neutral sector (<c>Igc/igc.h:1205-1206</c>). Bots decide
/// from it whether a kill-goal match has an economy, so it must be the real setting.
/// </summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class LM1AdvertisedOreTests
{
    private static MissionParamsMsg Advertised(MapGenConfig? generated)
    {
        using var server = new Server { SpawnInitialMinersAtBoot = false };
        server.Boot(new ServerConfig
        {
            ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0,
            Games = [new GameConfig { Name = "LM1", Map = generated is null ? "XXV_simple.igc" : "", MapGen = generated,
                Teams = 2, CivIds = [25, 25], SideNames = ["Alpha", "Bravo"], Goals = new() { TeamKills = 40 } }],
        });
        // The round trip a client sees.
        return MissionParamsMsg.Decode(server.TestParamsOf(server.Missions[0]).Encode());
    }

    [SkippableTheory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(3, 1, 3, 1)]
    [InlineData(null, null, 9, 8)]   // config defaults 10 and 8; native allows at most 9 (igc.h:1376-1382)
    public void A_generated_map_advertises_its_own_ore_counts(int? home, int? neutral, int expectedHome, int expectedNeutral)
    {
        Require.Artwork();
        var p = Advertised(new() { Type = "SingleRing", Seed = 926,
            PlayerSectorMineableAsteroids = home, NeutralSectorMineableAsteroids = neutral });
        Assert.Equal(expectedHome, p.NPlayerSectorMineableAsteroids);
        Assert.Equal(expectedNeutral, p.NNeutralSectorMineableAsteroids);
        Assert.Null(p.Invalid(bFromClient: true));   // a host may echo the block back
    }

    [SkippableFact]
    public void A_map_file_keeps_the_native_defaults()
    {
        Require.Artwork();
        var p = Advertised(null);
        Assert.Equal(2, p.NPlayerSectorMineableAsteroids);
        Assert.Equal(4, p.NNeutralSectorMineableAsteroids);
    }
}
