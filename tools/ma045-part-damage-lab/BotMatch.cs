using System.Diagnostics;
using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Srv = Allegiance.Server.Server;

namespace MA045PartDamageLab;

/// <summary>Bots only, on the Skirmish menu's own host, for a fixed time; a match that ends is followed by the next.</summary>
internal static class BotMatch
{
    private sealed class Life { public int Step; public bool Gun; }

    public static async Task<int> RunAsync(string output, bool ruleset, int seconds, int seed, string size, short kills)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        var progress = Console.Out;
        using var log = TextWriter.Synchronized(new StreamWriter(Path.Combine(output, "server.log")) { AutoFlush = true });
        Console.SetOut(log);
        var options = new SkirmishOptions
        {
            Seed = seed, Size = Enum.Parse<SkirmishSize>(size, true), StartAsSpectator = true, InProcessBots = true,
            Ruleset = ruleset ? "modern-1" : null, Goals = new() { ConquestPercentage = 100, TeamKills = kills },
        };
        int lost = 0, hurt = 0, atFloor = 0, gunOff = 0, livesHurt = 0, livesFloor = 0, livesGun = 0, engineHits = 0, gunHits = 0, ended = 0, slowLost = 0;
        var lengths = new List<double>();
        var byHull = new SortedDictionary<string, (int Lost, int Hurt, int Gun)>();
        using var host = await SkirmishHost.StartAsync(options);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var server = (Srv)typeof(SkirmishHost).GetField("_server", fields)!.GetValue(host)!;
        var gate = typeof(SkirmishHost).GetField("_simGate", fields)!.GetValue(host)!;
        Mission? mission = null;
        double started = double.NaN, lastSeen = 0;
        var lives = new Dictionary<Ship, Life>();
        void Killed(double now, IShipIgc victim, IModelIgc? killer, float amount, Vector3 a, Vector3 b)
        {
            if (victim is not Ship ship || ship.IsNpc || ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod)) return;
            lost++;
            lives.Remove(ship, out var life);
            var row = byHull.GetValueOrDefault(ship.HullType.Name);
            byHull[ship.HullType.Name] = (row.Lost + 1, row.Hurt + (life?.Step > 0 ? 1 : 0), row.Gun + (life?.Gun == true ? 1 : 0));
            if (life is null) return;
            if (life.Step > 0) hurt++;
            if (life.Step == PartDamageRules.EngineSteps) atFloor++;
            if (life.Gun) gunOff++;
            if (ship.EngineShare < 1) slowLost++;
        }
        void Watch()
        {
            if (!ReferenceEquals(mission, server.Missions[0]))
            {
                // The server ends a match and builds the next mission in one tick, so "Over" is never seen here.
                if (!double.IsNaN(started)) { ended++; lengths.Add(lastSeen - started); }
                mission = server.Missions[0];
                started = double.NaN;
                lives.Clear();
                if (mission.PartDamage is { } rules)
                    rules.Counted = (ship, part) =>
                    {
                        if (part == HullPart.Engine) engineHits++; else gunHits++;
                        if (!lives.TryGetValue(ship, out var life)) lives[ship] = life = new();
                        int step = ship.PartDamage?.EngineStep ?? 0;
                        if (life.Step == 0 && step > 0) livesHurt++;
                        if (life.Step < PartDamageRules.EngineSteps && step == PartDamageRules.EngineSteps) livesFloor++;
                        life.Step = Math.Max(life.Step, step);
                        if (!life.Gun && ship.PartDamage?.OfflineMount >= 0) { life.Gun = true; livesGun++; }
                    };
                var hook = mission.Site.GetType().GetField("ShipKilled")!;
                // Before the server's own handler, which puts the pilot into a pod. One site serves all matches.
                var previous = (Delegate?)hook.GetValue(mission.Site);
                if (previous?.GetInvocationList().Any(d => d.Method.Name.Contains(nameof(Killed))) != true)
                    hook.SetValue(mission.Site, Delegate.Combine((Action<double, IShipIgc, IModelIgc?, float, Vector3, Vector3>)Killed, previous));
            }
            if (mission.Stage == MissionStage.Started && double.IsNaN(started)) started = server.SimNow;
            lastSeen = server.SimNow;
        }
        var wall = Stopwatch.StartNew();
        double report = 0;
        while (wall.Elapsed.TotalSeconds < seconds)
        {
            if (host.Failure is { } failure) { progress.WriteLine("host: " + failure); break; }
            lock (gate) Watch();
            if (wall.Elapsed.TotalSeconds >= report)
            {
                report += 60;
                lock (gate) progress.WriteLine($"{wall.Elapsed.TotalSeconds:0} s: {(ruleset ? "on" : "off")}, stage {mission!.Stage}, kills {string.Join(":", mission.Sides.Select(s => s.Kills))}, ships lost {lost}, engines hurt {livesHurt}, gun offline {livesGun}, ended {ended}");
            }
            await Task.Delay(200);
        }
        string text = $"""
            ruleset {(ruleset ? "modern-1" : "none")}, {size}, seed {seed}, {wall.Elapsed.TotalSeconds:0} s real time, first side to {kills} kills or conquest
            matches ended: {ended}{(lengths.Count == 0 ? "" : $" (after {string.Join(", ", lengths.Select(l => $"{l:0} s"))})")}
            players' ships lost: {lost}
            ships whose engines were hurt: {livesHurt}, to the floor: {livesFloor}; ships with a gun offline: {livesGun}
            of the lost ships: engines hurt {hurt}, at the floor {atFloor}, a gun offline {gunOff}; still slow when they died {slowLost}
            hits that counted: engines {engineHits}, guns {gunHits}
            by hull (lost / engines hurt / gun offline): {string.Join("; ", byHull.Select(h => $"{h.Key} {h.Value.Lost}/{h.Value.Hurt}/{h.Value.Gun}"))}
            """;
        await File.WriteAllTextAsync(Path.Combine(output, "result.txt"), text + "\n");
        progress.WriteLine(text);
        return 0;
    }
}
