using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Xunit.Abstractions;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1160b — whole local matches with bots, one after another in one process: stock, expansion, stock. In the middle
/// one the new race's bots buy its fighter and hit the enemy with its gun; in the others neither exists.
/// </summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
[Trait("Requires", "Artwork")]
public sealed class P1160BSkirmishLiveTests(P1160BExpansion expansion, ITestOutputHelper output) : IClassFixture<P1160BExpansion>
{
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stock_then_expansion_then_stock(bool inProcess)
    {
        Require.Artwork();
        string? artwork = Environment.GetEnvironmentVariable(Allegiance.Core.ExternalPaths.ArtworkEnvVar);
        Environment.SetEnvironmentVariable(Allegiance.Core.ExternalPaths.ArtworkEnvVar, expansion.Dir);
        try
        {
            await Play(inProcess, SkirmishCore.Stock, output);
            await Play(inProcess, expansion.Choice, output);
            await Play(inProcess, SkirmishCore.Stock, output);
        }
        finally { Environment.SetEnvironmentVariable(Allegiance.Core.ExternalPaths.ArtworkEnvVar, artwork); }
    }

    internal static async Task Play(bool inProcess, SkirmishCore core, ITestOutputHelper output)
    {
        bool hive = !core.IsStock;
        var options = new SkirmishOptions().On(core) with
        {
            PlayerCiv = hive ? P1160BExpansion.Race : 1, EnemyCiv = 25, TechMode = "research", Seed = 1160,
            InProcessBots = inProcess, BotCounts = [8, 8], StartCountdownSeconds = 1,
        };
        using var host = await SkirmishHost.StartAsync(options);
        var hits = new ConcurrentQueue<(short Side, short Hull, float Raw)>();
        host.OnSimulation(server =>
        {
            object sim = typeof(Srv).GetField("_host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
            sim.GetType().GetField("StrategyDamage")!.SetValue(sim, (Action<Ship, Model?, HitSource, byte, float, double>)(
                (victim, attacker, _, _, raw, _) => { if (attacker is Ship a && a.SideId != victim.SideId) hits.Enqueue((a.SideId ?? (short)-1, a.HullType.HullId, raw)); }));
            return true;
        });
        bool GunHit((short Side, short Hull, float Raw) h) => Math.Abs(h.Raw - P1160BExpansion.GunPower) < 0.01f;
        var bought = new ConcurrentDictionary<(short Side, short Hull), int>();
        // P1191 — a side's research commander opens the core by itself. When it cannot, it never takes its seat.
        var peerName = typeof(Srv).GetMethod("PeerName", BindingFlags.Instance | BindingFlags.NonPublic)!;
        bool commander = false;
        using var stop = new CancellationTokenSource();
        var watch = Stopwatch.StartNew();
        var poll = Task.Run(async () =>
        {
            while (watch.Elapsed.TotalSeconds < 170)
            {
                foreach (var (side, hull) in host.OnSimulation(server => server.Ships.Where(s => s.Ship.StationId is null)
                    .Select(s => (s.Ship.SideId ?? (short)-1, s.Ship.HullType.HullId)).ToArray()))
                    bought.TryAdd((side, hull), 0);
                commander |= host.OnSimulation(server => server.Ships.Any(s => s.Ship.SideId == 0
                    && peerName.Invoke(server, [s.Ship]) is string name && name.StartsWith("research-cmd0", StringComparison.Ordinal)));
                if (hits.Count(h => h.Side == 0 && (!hive || h.Hull == P1160BExpansion.Fighter && GunHit(h))) >= 5) break;
                await Task.Delay(250);
            }
            stop.Cancel();
        });
        try { await SkirmishSmoke.PlayAsync(host, TimeSpan.FromSeconds(175), stop.Token); }
        catch (OperationCanceledException) { }
        await poll;
        var seen = hits.ToArray();
        output.WriteLine($"{core.Name} inProcess={inProcess} {watch.Elapsed.TotalSeconds:0}s: hulls {string.Join(' ', bought.Keys.Order())}; "
            + $"hits by side 0: {seen.Count(h => h.Side == 0)}, with the new gun: {seen.Count(GunHit)}, "
            + $"by the new fighter: {seen.Count(h => h.Hull == P1160BExpansion.Fighter)}");
        Assert.True(host.BotsAlive, host.Failure);
        Assert.Equal(0, host.OnSimulation(server => server.SimPassStageFailures));
        Assert.True(commander, "the research commander of side 0 never joined");
        Assert.Contains(seen, h => h.Side == 0);
        if (hive)
        {
            Assert.Contains(bought.Keys, k => k == (0, P1160BExpansion.Fighter));
            Assert.Contains(seen, h => h.Side == 0 && h.Hull == P1160BExpansion.Fighter && GunHit(h));
        }
        Assert.DoesNotContain(bought.Keys, k => k.Hull == P1160BExpansion.Fighter && (!hive || k.Side != 0));
        Assert.DoesNotContain(seen, h => GunHit(h) && (!hive || h.Side != 0));
    }
}
