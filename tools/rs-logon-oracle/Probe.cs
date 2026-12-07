using System.Text.Json.Nodes;
using Srv = Allegiance.Server.Server;

namespace RsLogonOracle;

/// <summary>Prints the booted mission's side table and static-map catalog, so
/// the script fixture can be pinned to the real artwork corpus.</summary>
internal static class Probe
{
    public static int Run(TextWriter stdout)
    {
        using var server = new Srv();
        var config = new Allegiance.Server.ServerConfig
        {
            ArtPath = Program.ArtRoot(),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            Games =
            [
                new Allegiance.Server.GameConfig
                {
                    Name = "RS-H34 probe", Map = "XXV_simple.igc", Teams = 2,
                    CivIds = [1, 3], SideNames = ["Alpha", "Bravo"],
                },
            ],
        };
        server.Boot(config);
        var sides = new JsonArray();
        foreach (var side in server.Missions[0].Sides)
        {
            sides.Add(new JsonObject
            {
                ["id"] = side.Id,
                ["civId"] = side.Civilization.CivilizationId,
                ["name"] = side.Name,
                ["rgba"] = new JsonArray(
                    BitConverter.SingleToUInt32Bits(side.ColorR),
                    BitConverter.SingleToUInt32Bits(side.ColorG),
                    BitConverter.SingleToUInt32Bits(side.ColorB),
                    BitConverter.SingleToUInt32Bits(side.ColorA)),
            });
        }
        var maps = new JsonArray();
        foreach (var map in (Allegiance.Core.Wire.StaticMapRecord[])Program.Get(server, "_staticMaps")!)
        {
            maps.Add(new JsonObject
            {
                ["file"] = map.FileName,
                ["friendly"] = map.FriendlyName,
                ["teams"] = map.Teams,
            });
        }
        stdout.Write(Program.Print(new JsonObject
        {
            ["cookie"] = server.Missions[0].Cookie,
            ["maps"] = maps,
            ["sides"] = sides,
        }));
        return 0;
    }
}
