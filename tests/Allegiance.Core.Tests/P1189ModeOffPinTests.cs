using System.Security.Cryptography;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.StaticCoreText;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Allegiance.Tools.Core2Txt;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>P1189 — without zombie mode the server sends the bytes it sent before the Cure Lance rules, on the stock
/// core and on the crystal core that holds the gun. The pins were taken with the server code of the commit before;
/// this file uses nothing that P1189 added to the server, so it runs there too. WP1 took them again: the warps of this
/// map now move (with that one step off, the old pins still match). SH1 took the hashes again: players start in their own faction's scout.
/// 1.0.1 took the hashes again: the fuel byte of a ship update carries the tank and no longer a flat 100 %.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1189ModeOffPinTests
{
    /// <summary>The crystal core, built from this repository's rows and the player's own stock core.</summary>
    internal static readonly Lazy<string> CrystalCore = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string output = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "p1189-core");
        return ExpansionBuilder.BuildTo(Path.Combine(TestArtRoot.Value, "PCore001.igc"),
            Path.Combine(dir.FullName, "expansions", "crystal"), output).Path;
    });

    [SkippableTheory]
    [InlineData("stock", "0 1 197002 C830CBCEE2D6E0FB")]
    [InlineData("crystal", "0 1 194748 20D8CB18BD1C04CF")]
    public void Zombie_mode_off_is_byte_identical(string core, string expected)
    {
        string got = Run(core);
        Assert.Equal(got, Run(core));
        Assert.True(expected == got, got);
    }

    private static string Run(string core)
    {
        Require.Artwork();
        using var w = new World(new ZombieModeConfig { Enabled = false }, configure: c =>
        {
            c.ArtPath = OwnCoreArtRoot.Path();
            if (core == "stock") return;
            c.StaticCore = CrystalCore.Value;
            c.Games[0].CivIds = [1, 150];
        });
        var mate = w.Seat(4, "MATE", 0);
        var (human, hive, hive2) = w.Fight();
        var sector = human.Sector!;
        w.Launch(mate, sector, new Vector3(4000, 5000, 3000));
        w.Tick(5);
        for (short part = 1010; part <= 1011; part++)
        {
            w.Hit(human, hive, 0.3f, part);                       // half a meter, a full one, and the kill
            w.Tick(5);
            w.Hit(human, hive, 0.3f, part);
            w.Tick(5);
            w.Hit(hive2, mate, 0.6f, part);
            w.Tick(5);
            w.Hit(human, hive, 5f, part);
            w.Hit(hive2, mate, 5f, part);
            w.Tick(20);
            var home = w.Mission.Sectors.SelectMany(s => s.Stations).First(s => s.SideId == 0);
            w.Mission.Site.DockWithStationEvent(human, new DockStation(home));
            w.Tick(5);
            foreach (var ship in new[] { human, hive2 }) w.Launch(ship, sector, new Vector3(4000 + 600 * (ship.Id % 10), 3000, 3000));
            w.Tick(5);
        }
        var bytes = new List<byte>();
        foreach (var p in w.Wire.OrderBy(p => p.Conn))
            if (Convert.FromHexString(p.Hex) is var packet && !PinnedTraffic.IsArrival(packet)) bytes.AddRange(packet);
        return $"{human.SideId} {hive2.SideId} {bytes.Count} {Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..16]}";
    }
}
