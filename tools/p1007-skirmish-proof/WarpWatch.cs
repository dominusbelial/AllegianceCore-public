using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Srv = Allegiance.Server.Server;

/// <summary>WP1 — bots-only matches in a row on one map file: who goes through the warps, who stands still, and
/// whether anyone flies to a place where a warp was in the match before. Observes only.
/// <c>--warp-watch --matches 2 --seconds 480 [--seed N] [--size Small] [--map m2xspiderw.igc] --output DIR</c></summary>
internal static class WarpWatch
{
    private const double StillSeconds = 60;
    private const float StillRange = 60, Near = 500, Clear = 1500;

    private sealed class Track
    {
        public short Sector = -1; public Vector3 At, Anchor; public double Since; public bool Docked = true, Counted;
        public string Kind = "";
    }

    internal static async Task<int> RunAsync(Func<string, string, string> option)
    {
        string output = Path.GetFullPath(option("--output", ".scratch/warp-watch"));
        Directory.CreateDirectory(output);
        int matches = int.Parse(option("--matches", "2"), CultureInfo.InvariantCulture);
        float seconds = float.Parse(option("--seconds", "480"), CultureInfo.InvariantCulture);
        var options = new SkirmishOptions
        {
            Seed = option("--seed", "") is { Length: > 0 } s ? int.Parse(s, CultureInfo.InvariantCulture) : null,
            Size = Enum.Parse<SkirmishSize>(option("--size", "Small"), true), Speed = SkirmishSpeed.Showcase,
            Map = option("--map", new SkirmishOptions().Map), StartAsSpectator = true,
            Goals = new() { GameLengthSeconds = seconds },
        };
        var progress = Console.Out;
        using var log = new StreamWriter(Path.Combine(output, "server.log")) { AutoFlush = true };
        Console.SetOut(TextWriter.Synchronized(log));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(matches * (seconds * 1.5 + 240) + 300));
        var results = new List<object>();
        SkirmishHost? host = null;
        try
        {
            host = await SkirmishHost.StartAsync(options, driverPath: option("--driver", SkirmishHost.FindDriver()), cancellationToken: deadline.Token);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var server = (Srv)typeof(SkirmishHost).GetField("_server", fields)!.GetValue(host)!;
            var gate = typeof(SkirmishHost).GetField("_simGate", fields)!.GetValue(host)!;
            Dictionary<short, (short Sector, Vector3 At)>? before = null;
            Mission? last = null;
            for (int match = 1; match <= matches; match++)
            {
                Mission mission;
                while (true)
                {
                    lock (gate) mission = server.Missions[0];
                    if (!ReferenceEquals(mission, last) && mission.Stage == MissionStage.Started) break;
                    await Task.Delay(250, deadline.Token);
                }
                last = mission;
                Dictionary<short, (short Sector, Vector3 At)> places;
                lock (gate) places = mission.Warps.ToDictionary(w => w.Warp.WarpId, w => (w.Warp.ClusterId, w.Position));
                // Only old places that are well clear of every warp of this match can tell the two apart. The
                // same places turned half round the sector are the comparison: nobody has a reason to go there.
                List<(short Sector, Vector3 At)> ClearPlaces(Func<Vector3, Vector3> turn) => before is null ? [] :
                    before.Values.Select(p => (p.Sector, At: turn(p.At))).Where(p => places.Values.All(w => w.Sector != p.Sector || (w.At - p.At).Length() > Clear)).ToList();
                var old = ClearPlaces(p => p); var control = ClearPlaces(p => new(-p.X, -p.Y, p.Z));
                var tracks = new Dictionary<short, Track>();
                var transits = new Dictionary<string, int>(); var jumps = new Dictionary<string, int>();
                var flown = new Dictionary<string, double>(); var still = new List<object>();
                int oldVisits = 0, controlVisits = 0; double start, now, previous;
                lock (gate) start = previous = now = mission.LastUpdate;
                void Count(Dictionary<string, int> to, string kind) => to[kind] = to.GetValueOrDefault(kind) + 1;
                void EndStill(short id, Track t, double at)
                {
                    if (!t.Counted) return;
                    double nearest = places.Values.Where(w => w.Sector == t.Sector).Select(w => (double)(w.At - t.Anchor).Length()).DefaultIfEmpty(-1).Min();
                    still.Add(new { ship = id, kind = t.Kind, sector = t.Sector, from = Math.Round(t.Since - start), seconds = Math.Round(at - t.Since), nearestWarp = Math.Round(nearest) });
                    t.Counted = false;
                }
                while (true)
                {
                    bool over;
                    lock (gate)
                    {
                        now = mission.LastUpdate; double dt = now - previous; previous = now;
                        over = mission.Stage != MissionStage.Started;
                        var present = new HashSet<short>();
                        foreach (var sector in mission.Sectors)
                        foreach (var ship in sector.Models.OfType<Ship>())
                        {
                            present.Add(ship.Id);
                            if (!tracks.TryGetValue(ship.Id, out var t)) tracks[ship.Id] = t = new();
                            string kind = ship.PilotType switch
                            {
                                Ship.PilotTypeMiner => "miner", Ship.PilotTypeBuilder => "constructor",
                                Ship.PilotTypePlayer => ship.HullType.HasCapability(Allegiance.Core.DataHullTypeIGC.HabmLifepod) ? "pod" : "bot", _ => "drone",
                            };
                            bool docked = ship.StationId is not null || ship.Dead;
                            if (docked) { EndStill(ship.Id, t, now); t.Docked = true; t.Sector = sector.Id; continue; }
                            flown[kind] = flown.GetValueOrDefault(kind) + dt;
                            if (!t.Docked && t.Sector != sector.Id && kind == t.Kind)
                            {
                                // Half a second before, a ship that took a warp was at its mouth; one that jumped was not.
                                bool warp = places.Values.Any(w => w.Sector == t.Sector && (w.At - t.At).Length() < 800);
                                Count(warp ? transits : jumps, kind);
                            }
                            if (t.Docked || t.Sector != sector.Id || (ship.Position - t.Anchor).Length() > StillRange)
                            { EndStill(ship.Id, t, now); t.Anchor = ship.Position; t.Since = now; }
                            else if (now - t.Since >= StillSeconds) t.Counted = true;
                            bool At(List<(short Sector, Vector3 At)> list) => list.Any(p => p.Sector == sector.Id && (p.At - ship.Position).Length() < Near
                                && (t.Docked || t.Sector != sector.Id || (p.At - t.At).Length() >= Near));
                            if (At(old)) oldVisits++;
                            if (At(control)) controlVisits++;
                            t.Docked = false; t.Sector = sector.Id; t.At = ship.Position; t.Kind = kind;
                        }
                        foreach (var (id, t) in tracks) if (!present.Contains(id)) { EndStill(id, t, now); t.Docked = true; }
                        if (over) foreach (var (id, t) in tracks) EndStill(id, t, now);
                    }
                    if (over || now - start > seconds * 1.3) break;
                    await Task.Delay(500, deadline.Token);
                }
                results.Add(new
                {
                    match, length = Math.Round(now - start), warps = places.OrderBy(p => p.Key).Select(p => new { id = p.Key, sector = p.Value.Sector, x = p.Value.At.X, y = p.Value.At.Y, z = p.Value.At.Z }),
                    warpsMoved = before is null ? (int?)null : places.Count(p => before.TryGetValue(p.Key, out var b) && (b.At - p.Value.At).Length() > 1),
                    transits, jumps, flownMinutes = flown.ToDictionary(f => f.Key, f => Math.Round(f.Value / 60, 1)),
                    oldPlaces = old.Count, oldVisits, controlPlaces = control.Count, controlVisits, still,
                });
                before = places;
                progress.WriteLine($"{options.Map} {options.Size} match {match}: {now - start:F0} s, transits {JsonSerializer.Serialize(transits)}, jumps {JsonSerializer.Serialize(jumps)}, still {still.Count}, old/control visits {oldVisits}/{controlVisits} of {old.Count}/{control.Count} places");
            }
            return 0;
        }
        catch (Exception ex) { progress.WriteLine("watch failed: " + ex.Message); return 1; }
        finally
        {
            File.WriteAllText(Path.Combine(output, "warps.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            if (host is not null)
                foreach (var file in Directory.EnumerateFiles(host.DirectoryPath, "err.worker-*.log"))
                    File.Copy(file, Path.Combine(output, Path.GetFileName(file)), true);
            host?.Dispose();
            Console.SetOut(progress);
        }
    }
}
