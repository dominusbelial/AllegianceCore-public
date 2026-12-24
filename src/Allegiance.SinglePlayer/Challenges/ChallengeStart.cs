using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.SinglePlayer.Challenges;

/// <summary>
/// MA-037 — the start of a challenge written out as text, and its short code. Two computers with the same code have
/// the same map, sides, money, research orders, bot settings and random numbers. It covers the start only: after it, bots
/// answer to the player and to the clock, and no code can promise the same match.
/// </summary>
public static class ChallengeStart
{
    /// <summary>One line per thing. Positions are rounded to a tenth of a metre, because the last digits of a sine may
    /// differ between processors.</summary>
    internal static string Describe(Mission mission, SkirmishOptions options, int[] botCounts)
    {
        var text = new StringBuilder();
        void Line(FormattableString value) => text.Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        static string At(params float[] position) => string.Join(',', position.Select(v =>
        {
            double rounded = Math.Round(v, 1, MidpointRounding.AwayFromZero);
            return (rounded == 0 ? 0 : rounded).ToString("0.0", CultureInfo.InvariantCulture);   // no "-0.0"
        }));

        foreach (var side in mission.Sides.OrderBy(s => s.Id))
            Line($"side {side.Id} race={side.Civilization.CivilizationId} money={mission.StartingMoneyFor(side)}");
        foreach (var sector in mission.Sectors.OrderBy(s => s.Id))
        {
            Line($"sector {sector.Id} home={sector.Cluster.HomeSector} stars={sector.Cluster.StarSeed} poster={sector.Cluster.PosterName}");
            foreach (var warp in sector.Warps.Select(w => w.Warp).OrderBy(w => w.WarpId))
                Line($"  aleph {warp.WarpId}->{warp.DestinationId} at={At(warp.Position)}");
            foreach (var station in sector.StationRuntimes.OrderBy(s => s.StationId))
                Line($"  base {station.StationId} side={station.SideId} type={station.Data.StationTypeId} at={At(station.Data.Position)}");
            foreach (var rock in sector.Asteroids.OrderBy(a => a.AsteroidId))
                Line($"  rock {rock.AsteroidId} kind={rock.AabmCapabilities} model={rock.ModelName} radius={rock.Radius} ore={At(rock.Ore)} at={At(rock.Position)}");
            foreach (var treasure in sector.Models.OfType<Treasure>().OrderBy(t => t.Id))
                Line($"  crate {treasure.Id} code={treasure.Code} object={treasure.Data.ObjectId} amount={treasure.Amount} at={At(treasure.Data.P0)}");
        }
        foreach (var (side, plan) in mission.ResearchPlans.OrderBy(p => p.Key))
            Line($"orders side={side} plan={plan.Name} steps={string.Join(' ', plan.Steps.Select(s => FormattableString.Invariant($"{s.Action}:{s.Id}")))}");
        Line($"options speed={options.Speed} tech={options.TechMode} skill={options.Difficulty} strikeEarly={options.EarlyBotStrikes} gunners={options.BotGunners} friendlyFire={options.AllowFriendlyFire} lives={options.Lives} killsToWin={options.Goals.TeamKills}");
        Line($"bots {string.Join('/', botCounts)}");
        if (options.StartSeed is { } seed)
        {
            var random = new Random(seed);
            Line($"random match={string.Join(' ', Enumerable.Range(0, 8).Select(_ => random.Next()))}");
            Line($"random bots={string.Join(' ', Enumerable.Range(1, 8).Select(n => BotStartRandom.Next(seed, n, 0, int.MaxValue)))}");
        }
        return text.ToString();
    }

    /// <summary>Builds the start without bots or a player and describes it, for a comparison between computers.</summary>
    public static (string Text, string Code) Of(Challenge challenge, string? artwork = null)
    {
        var options = challenge.ToOptions();
        using var server = new Allegiance.Server.Server { AllowSinglePlayerPause = true, SimulationRandom = new Random(challenge.Map.Seed) };
        server.Boot(options.CreateConfig(artwork));
        string text = Describe(server.Missions[0], options, options.SideSizes!);
        return (text, Code(text));
    }

    /// <summary>The short form a person can read out: 16 hexadecimal digits in groups of four.</summary>
    public static string Code(string description)
    {
        string hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(description)));
        return string.Join('-', Enumerable.Range(0, 4).Select(i => hex.Substring(i * 4, 4)));
    }
}
