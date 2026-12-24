using System.IO.Compression;
using System.Text.Json;
using Allegiance.ClientCore.Replay;
using Allegiance.Core.Recording;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Tests;

/// <summary>SB1 — the six export files from a server's battle log, built here by hand.</summary>
public sealed class SB1BattleLogExportTests : IDisposable
{
    private const short Home = 7, Away = 8;
    private readonly string _dir = Directory.CreateTempSubdirectory("sb1-export-").FullName;
    private string LogFile => Path.Combine(_dir, "battle.albl");
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>
    /// Ten seconds. Ship 1 flies +X at 100 a second and jumps through an aleph at 4.0 s. Ship 2 is pushed 30 units off
    /// a rock at 3.0 s and dies at 6.02 s, killed by ship 1. Ship 3 lies at a base, launches at 2.0 s, docks at 8.0 s.
    /// Ship 4 loses its hull at 5.0 s and goes on as a pod. One round hits, one misses, one missile hits.
    /// </summary>
    private void WriteLog(bool lastBlow = false)
    {
        var map = new BattleLogMap { StartedUtc = "2026-12-24T12:00:00Z", Map = "Test", Core = "core", FirstTick = 1000 };
        map.Sides.Add(new(0, "Team 1", 3, "Race", 1, .5f, 0));
        map.Sectors.Add(new(Home, "Home")); map.Sectors.Add(new(Away, "Away"));
        map.Stations.Add(new(40, Home, 0, 12, "base", new(500, 0, 0), new(0, 0, -1), new(0, 1, 0), 100, 1, 1));
        map.Stations.Add(new(41, Away, 1, 12, "base", new(0, 0, 0), new(0, 0, -1), new(0, 1, 0), 100, 1, 1));
        map.Rocks.Add(new(50, Home, "rock", new(9, 8, 7), new(0, 0, -1), new(0, 1, 0), new(0, 2, 0), .25f, 40, 1));
        map.Alephs.Add(new(60, Home, 61, Away, new(5, 5, 5), 30));
        using var log = new BattleLogWriter(() => new FileStream(LogFile, FileMode.Create, FileAccess.ReadWrite, FileShare.Read), map, long.MaxValue, _ => { });
        for (int tick = 0; tick <= 200; tick++)
        {
            double t = tick * .05, ms = t * 1000;
            var frame = log.Current;
            frame.Tick = new((uint)(1000 + tick), ms, tick * 60, tick < 100 ? 1 : .5f);
            void Ship(int id, Vector3 at, Vector3 speed, short sector = Home, short station = BattleLogPose.InSpace, short hull = 2, byte flags = 0)
            {
                ref var row = ref frame.AddPose();
                (row.Thing, row.Id, row.Type, row.Sector, row.Station, row.Position, row.Velocity) = (BattleLogThing.Ship, id, hull, sector, station, at, speed);
                (row.Forward, row.Up, row.Hull, row.Shield, row.Throttle, row.Flags) = (new(1, 0, 0), new(0, 1, 0), .75f, tick < 100 ? 1 : .5f, .5f, flags);
            }
            ref BattleLogEvent Moment(BattleLogEventKind kind, double at, int id = 0) { ref var e = ref frame.AddEvent(kind, at); (e.Id, e.Sector) = (id, Home); return ref e; }

            Ship(1, new((float)(100 * (tick < 80 ? t : t - 4)), 0, 0), new(100, 0, 0), tick < 80 ? Home : Away);
            if (tick <= 120) Ship(2, new((float)(20 * t), tick < 60 ? 0 : 30, 0), new(20, 0, 0), flags: tick == 60 ? BattleLogPose.Kicked : (byte)0);
            Ship(3, new(500, 0, (float)(-10 * t)), new(0, 0, -10), station: tick is < 40 or >= 160 ? (short)40 : BattleLogPose.InSpace);
            Ship(4, new(0, (float)(10 * t), 0), new(0, 10, 0), hull: tick < 100 ? (short)2 : (short)9);
            if (tick == 100) { ref var e = ref Moment(BattleLogEventKind.ShipLost, 5000, 4); (e.Ending, e.Position) = (BattleLogEnding.Ejected, new(0, 50, 0)); }
            if (tick == 121)
            {
                ref var e = ref Moment(BattleLogEventKind.ShipLost, 6020, 2);
                (e.Ending, e.Position, e.Other, e.OtherId, e.OtherSide) = (BattleLogEnding.Destroyed, new(120.4f, 30, 0), BattleLogThing.Ship, 1, 0);
            }
            if (tick == 20)
                for (int n = 1; n <= 3; n++)
                {
                    ref var e = ref Moment(BattleLogEventKind.ShotStart, 1000 + n * 100);
                    (e.Serial, e.Other, e.OtherId, e.Velocity, e.Value) = (n, BattleLogThing.Ship, n == 2 ? 2 : 1, new(200, 0, 0), 1.5f);
                }
            if (tick == 30)
            {
                ref var e = ref Moment(BattleLogEventKind.ShotEnd, 1510);
                (e.Serial, e.Ending, e.Position, e.Other, e.OtherId) = (1, BattleLogEnding.Hit, new(82, 0, 0), BattleLogThing.Station, 40);
            }
            if (tick == 53) { ref var e = ref Moment(BattleLogEventKind.ShotEnd, 2700); (e.Serial, e.Ending, e.Position) = (2, BattleLogEnding.RanOut, new(300, 0, 0)); }
            if (tick == 10)
            {
                ref var e = ref Moment(BattleLogEventKind.MissileStart, 500, 77);
                (e.Serial, e.Other, e.OtherId, e.Value) = (4, BattleLogThing.Ship, 2, 1);
            }
            if (tick is >= 10 and < 30)
            {
                ref var row = ref frame.AddPose();
                (row.Thing, row.Id, row.Sector, row.Station, row.Position, row.Velocity, row.Forward, row.Up) =
                    (BattleLogThing.Missile, 4, Home, BattleLogPose.InSpace, new((float)(300 * (t - .5)), 0, 0), new(300, 0, 0), new(1, 0, 0), new(0, 1, 0));
            }
            if (tick == 30)
            {
                ref var e = ref Moment(BattleLogEventKind.MissileEnd, 1480, 77);
                (e.Serial, e.Ending, e.Position, e.Other, e.OtherId) = (4, BattleLogEnding.Hit, new(294, 0, 0), BattleLogThing.Ship, 2);
                ref var b = ref Moment(BattleLogEventKind.Blast, 1480, 2);
                (b.Other, b.OtherId, b.Position, b.Value) = (BattleLogThing.Missile, 77, new(294, 0, 0), 12);
            }
            if (tick is 30 or 70) { ref var e = ref Moment(BattleLogEventKind.ShipMining, tick * 50, 1); if (tick == 30) (e.Other, e.OtherId) = (BattleLogThing.Rock, 50); }
            if (tick == 185) { ref var e = ref Moment(BattleLogEventKind.ShipMining, 9250, 1); (e.Other, e.OtherId) = (BattleLogThing.Rock, 51); }
            if (tick == 140)
            {
                ref var e = ref Moment(BattleLogEventKind.StationGone, 7000, 40);
                (e.Ending, e.Other, e.OtherId) = (BattleLogEnding.Destroyed, BattleLogThing.Ship, 1);
                ref var r = ref Moment(BattleLogEventKind.RockGone, 7000, 50);
                r.Ending = BattleLogEnding.Destroyed;
            }
            log.Commit();
            Thread.Sleep(1);
        }
        if (lastBlow)       // the tick that ends the match leaves events and no ships
        {
            ref var e = ref log.Current.AddEvent(BattleLogEventKind.ShipLost, 10_050);
            (e.Id, e.Sector, e.Position, e.Ending) = (1, Away, new(605, 0, 0), BattleLogEnding.Destroyed);
        }
        log.Current.AddEvent(BattleLogEventKind.MatchEnd, lastBlow ? 10_050 : 10_000).Side = 1;
    }

    private BattleExport.Result Export(string name, double from = 0, double? to = null, short? sector = null, int rate = 30) => BattleExport.Write(new()
    {
        Source = LogFile, OutputFolder = Path.Combine(_dir, name), FromSeconds = from, ToSeconds = to, SectorId = sector, Rate = rate, CoreResolver = _ => null,
    });

    [Fact]
    public void Mining_has_its_times_and_its_rock_and_ends_with_the_window()
    {
        WriteLog();
        string Mining(string name, double from, double? to)
        {
            Export(name, from, to);
            return string.Join(' ', Lines(Path.Combine(_dir, name, "ships.ndjson.gz")).Where(l => l.GetProperty("id").GetInt32() == 1).Select(l => l.GetProperty("mining").GetRawText()));
        }
        Assert.Equal("[[1500,3500,50],[9250,10000,51]]", Mining("whole", 0, null));
        Assert.Equal("[[2000,3000,50]]", Mining("part", 2, 3));
    }

    private static List<JsonElement> Lines(string path)
    {
        using var reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
        var lines = new List<JsonElement>();
        while (reader.ReadLine() is { } line) lines.Add(JsonDocument.Parse(line).RootElement);
        return lines;
    }
    private static JsonElement Json(string path) => JsonDocument.Parse(File.ReadAllBytes(path)).RootElement;
    private static string[] Keys(JsonElement e) => [.. e.EnumerateObject().Select(p => p.Name)];
    private static double[][] Samples(JsonElement line) => [.. line.GetProperty("samples").EnumerateArray().Select(s => s.EnumerateArray().Select(v => v.GetDouble()).ToArray())];
    private static JsonElement Life(List<JsonElement> ships, int id, int life = 0) =>
        ships.Single(s => s.GetProperty("id").GetInt32() == id && s.GetProperty("life").GetInt32() == life);

    [Fact]
    public void The_old_fields_come_first_and_in_the_old_order()
    {
        WriteLog();
        var r = Export("all");
        Assert.Equal(["format", "version", "map", "madeByVersion", "rate", "times", "axes", "shipSampleFields", "sides", "sectors", "source"], Keys(Json(r.BattleJson))[..11]);
        Assert.Equal("server log", Json(r.BattleJson).GetProperty("source").GetString());
        var ship = Lines(r.ShipsFile)[0];
        Assert.Equal(["id", "name", "life", "side", "hull", "hullName", "model", "scale", "startMs", "endMs", "ended", "gaps", "samples"], Keys(ship)[..13]);
        Assert.All(Samples(ship), s => Assert.Equal(15, s.Length));
        Assert.Equal(["startMs", "sector", "shooter", "shooterKind", "side", "type", "model", "texture", "colour", "width", "position", "velocity", "life", "endMs", "ended", "endPosition"], Keys(Lines(r.ShotsFile)[0])[..16]);
        Assert.Equal(["id", "launcher", "target", "targetType", "side", "type", "model", "sector", "startMs", "endMs", "ended", "start", "end", "samples"], Keys(Lines(r.MissilesFile)[0])[..14]);
        Assert.Equal(["timeMs", "sector", "position", "size", "shockRadius", "kind", "blewUp", "id", "type"], Keys(Lines(r.BlastsFile)[0])[..9]);
        var events = Json(r.EventsFile);
        Assert.Equal(["format", "version", "rate", "times", "strength", "events", "perSecond"], Keys(events)[..7]);
        Assert.All(events.GetProperty("events").EnumerateArray(), e => Assert.Equal(["timeMs", "sector", "kind", "strength", "position", "side", "id"], Keys(e)[..7]));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "all"), "*.tmp"));
    }

    [Fact]
    public void Frames_between_ticks_lie_on_the_way_and_a_jump_is_not_smeared()
    {
        WriteLog();
        var ships = Lines(Export("fine", rate: 60).ShipsFile);
        var one = Samples(Life(ships, 1));
        Assert.Equal(601, one.Length);                                       // 10 s with no gap
        Assert.Empty(Life(ships, 1).GetProperty("gaps").EnumerateArray());
        foreach (var s in one)
        {
            double t = s[0] / 1000;
            double truth = s[0] < 4000 ? 100 * t : 100 * (t - 4);
            Assert.Equal(s[0] < 4000 ? Home : Away, s[1]);
            // On the way to within rounding; in the one tick before the jump it stays at the last place known here.
            Assert.InRange(s[2], truth - (s[0] is > 3950 and < 4000 ? 5.1 : .11), truth + .011);
        }
        // Pushed 30 units aside by a rock: here or there, never between.
        Assert.All(Samples(Life(ships, 2)), s => Assert.True(s[3] is 0 or 30, $"{s[3]}"));
    }

    [Fact]
    public void Lives_end_as_they_did_and_a_death_has_its_place_and_its_killer()
    {
        WriteLog();
        var r = Export("ends");
        var ships = Lines(r.ShipsFile);
        var dead = Life(ships, 2);
        Assert.Equal(("destroyed", 6020), (dead.GetProperty("ended").GetString(), dead.GetProperty("endMs").GetInt32()));
        Assert.True(Samples(dead)[^1][0] <= 6020);
        Assert.Equal((120.4, 1), (dead.GetProperty("endPosition")[0].GetDouble(), dead.GetProperty("killedBy").GetProperty("id").GetInt32()));
        var trip = Life(ships, 3);
        Assert.Equal("docked", trip.GetProperty("ended").GetString());
        Assert.InRange(trip.GetProperty("startMs").GetInt32(), 2000, 2034);
        Assert.InRange(trip.GetProperty("endMs").GetInt32(), 7966, 8000);
        Assert.Equal("hull change", Life(ships, 4).GetProperty("ended").GetString());
        Assert.True(Life(ships, 4).GetProperty("ejected").GetBoolean());
        Assert.Equal((9, "end"), (Life(ships, 4, 1).GetProperty("hull").GetInt32(), Life(ships, 4, 1).GetProperty("ended").GetString()));
        Assert.Equal(["[0,1]", "[5033,0.5]"], Life(ships, 1).GetProperty("shield").EnumerateArray().Select(s => s.GetRawText()));

        var events = Json(r.EventsFile);
        var kinds = events.GetProperty("events").EnumerateArray().GroupBy(e => e.GetProperty("kind").GetString()!).ToDictionary(g => g.Key, g => g.ToList());
        // Two shooters firing by turns are two bursts, not three.
        Assert.Equal([2, 1], kinds["shot"].Select(e => e.GetProperty("count").GetInt32()));
        Assert.Equal(120.4, Assert.Single(kinds["ship destroyed"]).GetProperty("position")[0].GetDouble());
        Assert.Single(kinds["launch"]); Assert.Single(kinds["dock"]); Assert.Single(kinds["sector change"]);
        Assert.Single(kinds["missile launch"]); Assert.Single(kinds["missile hit"]); Assert.Single(kinds["station destroyed"]);
        Assert.Single(events.GetProperty("ejects").EnumerateArray());
        Assert.Equal(1, events.GetProperty("perSecond")[6].GetProperty("counts").GetProperty("ship_destroyed").GetInt32());

        var home = Json(r.BattleJson).GetProperty("sectors")[0];
        Assert.Empty(home.GetProperty("stations").EnumerateArray());
        Assert.Equal((7000, "destroyed"), (home.GetProperty("removedStations")[0].GetProperty("endMs").GetInt32(), home.GetProperty("removedStations")[0].GetProperty("ended").GetString()));
        Assert.Equal(50, home.GetProperty("removedAsteroids")[0].GetProperty("id").GetInt32());
        Assert.Equal([(0, 1), (5000, .5)], Json(r.BattleJson).GetProperty("timeScale").EnumerateArray().Select(s => (s[0].GetInt32(), s[1].GetDouble())));
    }

    [Fact]
    public void Shots_and_missiles_say_what_they_hit()
    {
        WriteLog();
        var r = Export("shots");
        var shots = Lines(r.ShotsFile);
        Assert.Equal(["hit", "ran out", "ran out"], shots.Select(s => s.GetProperty("ended").GetString()));   // the third by its lifespan
        Assert.Equal((1510, "station", 40), (shots[0].GetProperty("endMs").GetInt32(), shots[0].GetProperty("hit").GetProperty("kind").GetString(), shots[0].GetProperty("hit").GetProperty("id").GetInt32()));
        var missile = Assert.Single(Lines(r.MissilesFile));
        Assert.Equal((77, 1, 2, "hit", 1480), (missile.GetProperty("id").GetInt32(), missile.GetProperty("launcher").GetInt32(), missile.GetProperty("target").GetInt32(),
            missile.GetProperty("ended").GetString(), missile.GetProperty("endMs").GetInt32()));
        Assert.All(Samples(missile), s => { Assert.Equal(.3 * (s[0] - 500), s[2], .25); Assert.Equal(1, s[5], .001); });
        Assert.Equal("flying", Lines(Export("early", to: 1.3).ShotsFile)[0].GetProperty("ended").GetString());
        var late = Export("late", from: 1.3);
        Assert.Equal(2, late.ShotsAlreadyFlying);     // the third is fired at that very moment
        Assert.True(Lines(late.ShotsFile)[0].GetProperty("flyingAtFrom").GetBoolean());
    }

    [Fact]
    public void The_tick_that_ends_the_match_is_in_the_film()
    {
        WriteLog(lastBlow: true);
        var r = Export("end", rate: 100);
        var ship = Life(Lines(r.ShipsFile), 1);
        Assert.Equal(("destroyed", 10050), (ship.GetProperty("ended").GetString(), ship.GetProperty("endMs").GetInt32()));
        Assert.Equal(604, Samples(ship)[^1][2], .2);              // on its way to the place of the death
        Assert.Equal("end", Life(Lines(r.ShipsFile), 4, 1).GetProperty("ended").GetString());
        Assert.Equal(10050, Json(r.BattleJson).GetProperty("matchEnd").GetProperty("timeMs").GetInt32());
        Assert.Equal(2, Json(r.EventsFile).GetProperty("events").EnumerateArray().Count(e => e.GetProperty("kind").GetString() == "ship destroyed"));
    }

    [Fact]
    public void A_window_or_one_sector_shows_the_same_battle()
    {
        WriteLog();
        var all = Samples(Life(Lines(Export("whole", rate: 25).ShipsFile), 1));
        var part = Samples(Life(Lines(Export("part", from: 3, to: 5, rate: 25).ShipsFile), 1));
        Assert.Equal(51, part.Length);
        Assert.Equal(all.Where(s => s[0] is >= 3000 and <= 5000).Select(s => string.Join(' ', s)), part.Select(s => string.Join(' ', s)));
        var away = Export("away", sector: Away);
        var ship = Assert.Single(Lines(away.ShipsFile));
        Assert.All(Samples(ship), s => Assert.Equal(Away, s[1]));
        Assert.InRange(ship.GetProperty("startMs").GetInt32(), 4000, 4034);
        Assert.Equal(Away, Assert.Single(Json(away.BattleJson).GetProperty("sectors").EnumerateArray()).GetProperty("id").GetInt32());
    }

    [Fact]
    public void Two_runs_give_the_same_bytes_and_a_cut_file_still_exports()
    {
        WriteLog();
        var a = Export("a");
        var b = Export("b");
        foreach (string file in Directory.GetFiles(Path.Combine(_dir, "a")))
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(_dir, "b", Path.GetFileName(file))));
        using (var file = File.OpenWrite(LogFile)) file.SetLength(file.Length - 1000);
        var cut = Export("cut");
        Assert.InRange(cut.Seconds, 1.9, 9.99);       // whole blocks of two seconds
        Assert.Equal("cut off", Json(cut.BattleJson).GetProperty("log").GetProperty("status").GetString());
        Assert.True(cut.Samples > 100);
    }
}
