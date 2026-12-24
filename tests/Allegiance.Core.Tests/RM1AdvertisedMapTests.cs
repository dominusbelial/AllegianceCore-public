using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>RM1 — the server names the map a match is really on, which a recording of it then carries.</summary>
public sealed class RM1AdvertisedMapTests
{
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("the game's own map", "XXV_simple")]
    [InlineData("a generated map", "")]
    [InlineData("a map from the rotation", "m2xspiderw")]
    [InlineData("a generated map from the rotation", "")]
    public void The_server_names_the_map_of_this_match(string which, string expected)
    {
        Require.Artwork();
        var config = new ServerConfig
        {
            ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0,
            // In every case the game's own setting names a file, which is right in the first case only.
            Games = [new GameConfig { Name = "RM1", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        };
        if (which == "a generated map") config.Games[0].MapGen = new() { Type = "SingleRing", Seed = 1 };
        if (which.EndsWith("rotation"))
        {
            // A rotation needs two entries; the same one twice, so the draw does not matter.
            MapRotationEntry Entry() => which.StartsWith("a map") ? new() { Map = "m2xspiderw.igc" } : new() { MapGen = new() { Type = "SingleRing" } };
            config.Showcase.MapRotation = new() { Seed = 1, Entries = [Entry(), Entry()] };
        }
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(config);
        Assert.Equal(expected, server.TestParamsOf(server.Missions[0]).SzCustomMapFile);
    }
}
