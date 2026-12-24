using System.Diagnostics;
using System.Text;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.StaticCoreText;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>LF1: a launcher edited in <c>Expendables.csv</c>, from a text core on a real server to the hangar of a real client.
/// The table rules themselves are in <c>LF1LauncherRowsTests</c> (Allegiance.Core.Tests).</summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class LF1LauncherHangarLiveTests
{
    /// <summary>The hangar offers the last missile launcher of the table with its new name and price.</summary>
    [SkippableTheory]
    [Trait("Tier", "Live")]
    [InlineData(true)]
    [InlineData(false)]
    public void The_hangar_offers_an_edited_launcher(bool sidecar)
    {
        Require.Artwork();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        string root = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "lf1", Guid.NewGuid().ToString("N")), text = Path.Combine(root, "text");
        StaticCoreRoundtrip.Export(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")), text);
        if (!sidecar) File.Delete(Path.Combine(text, StaticCoreRoundtrip.MetaFileName));
        File.Copy(Path.Combine(art, "XXV_simple.igc"), Path.Combine(root, "XXV_simple.igc"));

        // The last missile launcher in the table.
        string table = Path.Combine(text, "Expendables.csv");
        var lines = File.ReadAllLines(table, Encoding.Latin1);
        var missiles = File.ReadAllLines(Path.Combine(text, "ExpendableMissiles.csv"), Encoding.Latin1).Skip(1).Select(l => l.Split('\t')[0]).ToHashSet();
        int at = Array.FindLastIndex(lines, l => missiles.Contains(l.Split('\t')[0]));
        Assert.True(at > 1);
        var cells = lines[at].Split('\t');
        short id = short.Parse(cells[0]), part = short.Parse(cells[1]);
        string[] titles = CoreFiles.Expendables.Header.Split('\t');
        cells[Array.IndexOf(titles, "PRICE")] = "321";
        cells[Array.IndexOf(titles, "NAME")] = "LF1 Edited Missile";
        cells[Array.IndexOf(titles, "TECH REQUIRED")] = "0"; // so that every faction may buy it from the start
        lines[at] = string.Join('\t', cells);
        File.WriteAllLines(table, lines, Encoding.Latin1);

        string? old = Environment.GetEnvironmentVariable(ExternalPaths.ArtworkEnvVar);
        try
        {
            using var server = new Srv { SpawnInitialMinersAtBoot = false };
            server.Boot(new ServerConfig
            {
                ArtPath = root, StaticCore = "text.igc", Port = 0, Transport = new() { Mode = "pool" },
                Games = [new() { Name = "LF1", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
            });
            // The client loads the same folder through its own production path.
            Environment.SetEnvironmentVariable(ExternalPaths.ArtworkEnvVar, root);
            using var client = new ConnectionSession();
            void Pump(Func<bool> done, string what)
            {
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < 15)
                {
                    server.TickSim();
                    lock (client.Gate) if (done()) return;
                    Thread.Sleep(2);
                }
                Assert.Fail("timed out: " + what);
            }
            client.Connect(server.BoundPort, "LF1Pilot");
            client.SendLogonRequest(new() { CharacterName = "LF1Pilot", FedsrvVer = LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1 });
            Pump(() => client.World.SideRoster is not null, "sides");
            client.SendPositionReq(0);
            Pump(() => client.World.MyShipId is { } me && client.World.Ships.TryGetValue(me, out var s) && s.StationId != -1
                && client.World.MissionCore is not null && client.World.DevelopmentTechsFor(0) is not null, "docked");
            ShopCatalog offer;
            lock (client.Gate)
            {
                var w = client.World;
                var station = w.MissionCore!.StationTypes[w.Stations[w.Ships[w.MyShipId!.Value].StationId].StationTypeId];
                offer = ShopCatalog.FromCore(w.MissionCore)!.FilteredFor(station.TtbmLocal, w.DevelopmentTechsFor(0));
            }
            var offered = Assert.Single(offer.Launchers!, l => l.Part.PartId == part).Part;
            Assert.Equal(("LF1 Edited Missile", 321), (offered.Name, offered.Price));
            var sold = server.Missions[0].Core.Launchers[part];
            Assert.Equal(id, sold.ExpendabletypeId);
            var missile = server.Missions[0].Core.MissileTypes[id];
            Assert.Equal(("LF1 Edited Missile", 321), (missile.LauncherName, missile.Price));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ExternalPaths.ArtworkEnvVar, old);
            Directory.Delete(root, true);
        }
    }
}
