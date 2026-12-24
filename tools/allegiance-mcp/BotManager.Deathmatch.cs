using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// P1133 — "economy-free deathmatch": a kill-goal match where no side can mine.
///
/// <para><b>Detection (what a bot can observe).</b> The native kill goal is
/// <c>nGoalTeamKills != 0</c> (<c>IsDeathMatchGame()</c>, <c>Igc/igc.h:1521-1523</c>;
/// the field the port carries as <c>MissionGoals.TeamKills</c>). Whether the MAP
/// has ore is a mission setting every client receives with MISSIONDEF: the
/// helium-3 rocks per home and per neutral sector
/// (<c>nPlayerSectorMineableAsteroids</c> / <c>nNeutralSectorMineableAsteroids</c>,
/// <c>Igc/igc.h:1205-1206</c>; <c>Igc/common.cpp:3023-3037</c> places exactly those).
/// The economy is dead when the kill goal is the only win goal and both counts
/// are zero. Mining cannot happen without a <c>c_aabmMineHe3</c> rock
/// (<c>Igc/igc.h:761</c>), so no miner/constructor purchase can pay for anything.
/// </para>
///
/// <para><b>What is NOT evidence (LM1).</b> The rocks a side has seen. Under fog a
/// side starts with its home surroundings only (15 of 414 rocks on m2xspiderw,
/// none of them helium-3), so "no known rock is mineable" was true at the start
/// of ordinary kill-goal matches: the fleet then flew without scouts, never found
/// the way to the battle sector and nobody fired a shot. A map FILE always
/// advertises the native defaults (2 and 4) and therefore keeps its economy.
/// </para>
///
/// <para><b>Ordinary games are untouched:</b> <see cref="EconomyFreeDeathmatch"/>
/// is false for every non-kill game, for a kill game that also carries another
/// win goal (conquest/flags/artifacts/prosperity/territory), and for a kill game
/// whose map has, or may have, a mineable rock.</para>
/// </summary>
internal sealed partial class BotManager
{
    /// <summary>Distance from an enemy home (restart-capable) station inside which
    /// a hunter is "camping". Bot policy. Native stations carry no weapon mounts
    /// (<c>Igc/stationIGC.cpp</c> has no fire path and <c>DataStationTypeIGC</c>
    /// has no weapon field), but the home station repairs and re-arms every ship
    /// that launches from it (<c>DataStationTypeIGC.SabmRepair</c>/<c>SabmReload</c>,
    /// <c>Igc/igc.h:750-752</c>; consumed at <c>Core/Sim/Ship.cs</c> launch), so
    /// holding permanently inside that envelope is spawn camping the enemy's
    /// respawn point — the "camping in the station's guns" edge case.</summary>
    internal const float EnemyHomeStandoff = 2000f;

    /// <summary>One consistent, observable economy snapshot for a bot's own world.
    /// The ore counts are null until MISSIONDEF has delivered the mission parameters.</summary>
    internal readonly record struct EconomyObservation(
        MissionGoals? Goals, bool WorldReady, int KnownAsteroids, int MineableAsteroids,
        int? HomeSectorOre, int? NeutralSectorOre)
    {
        internal bool IsDeathmatch => Goals?.IsDeathMatchGame == true;

        /// <summary>Any win goal other than the kill count. Territory's disabled
        /// sentinel is 100 (<c>Igc/igc.h:1511-1554</c>), handled by the model.</summary>
        internal bool HasOtherWinGoal => Goals is { } g
            && (g.IsConquestGame || g.IsFlagsGame || g.IsArtifactsGame || g.IsProsperityGame || g.IsTerritoryGame);
    }

    /// <summary>Read the economy facts from the bot's own client world. Only tables
    /// the client already received are read; no server query, no other side's data.</summary>
    internal static EconomyObservation ObserveEconomy(ClientWorld world)
    {
        int known = 0, mineable = 0;
        foreach (var asteroid in world.Asteroids.Values)
        {
            known++;
            // c_aabmMineHe3 (Igc/igc.h:761). Depletion is the live ore fraction the
            // client tracks (AsteroidLive, FM_S_ASTEROID_UPDATE); an unknown live
            // record uses the static ore.
            if (!asteroid.HasCapability(DataAsteroidIGC.AabmMineHe3)) continue;
            float ore = world.AsteroidLive.TryGetValue(asteroid.AsteroidId, out var live)
                ? asteroid.Ore * Math.Max(0, live.OreFraction) : asteroid.Ore;
            if (ore > 0) mineable++;
        }
        return new(world.Mission?.Goals, world.WorldReady, known, mineable,
            world.Mission?.Params?.NPlayerSectorMineableAsteroids, world.Mission?.Params?.NNeutralSectorMineableAsteroids);
    }

    /// <summary>Pure decision: is this an economy-free deathmatch? <paramref name="why"/>
    /// always names the deciding facts so the live log and tests show the reason.</summary>
    internal static bool EconomyFreeDeathmatch(in EconomyObservation s, out string why)
    {
        if (s.Goals is null) { why = "no mission goals observed"; return false; }
        if (!s.IsDeathmatch) { why = $"not a deathmatch (teamKills = {s.Goals.TeamKills})"; return false; }
        if (s.HasOtherWinGoal)
        {
            why = "deathmatch with another win goal (conquest/flags/artifacts/prosperity/territory) keeps the economy";
            return false;
        }
        if (!s.WorldReady) { why = "world static set not complete yet"; return false; }
        if (s.MineableAsteroids > 0)
        {
            why = $"economy present: {s.MineableAsteroids} of {s.KnownAsteroids} known asteroids are mineable He3";
            return false;
        }
        if (s.HomeSectorOre is not { } home || s.NeutralSectorOre is not { } neutral)
        {
            why = "mission parameters (ore per sector) not observed yet";
            return false;
        }
        if (home > 0 || neutral > 0)
        {
            why = $"the map has ore ({home} He3 rocks per home sector, {neutral} per neutral sector); {s.KnownAsteroids} asteroids known so far";
            return false;
        }
        why = $"deathmatch kill goal only; the map was made with no mineable He3 ({s.KnownAsteroids} known asteroids)";
        return true;
    }

    /// <summary>Manager-level probe observation (the manager's own probe client is a
    /// real peer on a real side). Bounded at 1 Hz; orchestration decisions that are
    /// mission-wide (research, finale, exploration) read this instead of one bot.</summary>
    private bool _economyFreeProbe;
    private string _economyFreeProbeWhy = "";
    private double _economyFreeProbeAt = double.NegativeInfinity;
    private long _economyFreeProbeGeneration = -1;
    private bool _economyFreeLogged;
    /// <summary>P1133 — last research-briefing epoch whose commander was stopped for the mode.</summary>
    private string _economyFreeResearchLog = "";

    internal bool ProbeEconomyFree(double now)
    {
        // Reflection-built managers in the bot regression tests have no probe
        // session (field initializers never run): they are never a live match.
        if (Probe is null) return false;
        lock (Probe.Gate)
        {
            if (now - _economyFreeProbeAt < 1 && _economyFreeProbeGeneration == Probe.World.MissionGeneration)
                return _economyFreeProbe;
            var observation = ObserveEconomy(Probe.World);
            bool economyFree = EconomyFreeDeathmatch(observation, out string why);
            _economyFreeProbe = economyFree;
            _economyFreeProbeWhy = why;
            _economyFreeProbeAt = now;
            _economyFreeProbeGeneration = Probe.World.MissionGeneration;
            if (economyFree && !_economyFreeLogged)
            {
                _economyFreeLogged = true;
                Console.WriteLine($"[deathmatch] economy-free mode detected: {why}");
            }
            return economyFree;
        }
    }

    /// <summary>Bounded wait used by <c>spawn_scenario</c> so the fleet's composition is
    /// decided on the streamed static set instead of an empty world. Stops early for a
    /// non-deathmatch or a game with another win goal (nothing can change that).</summary>
    internal bool TryProbeEconomyFree(int waitMs, out EconomyObservation observation, out string why)
    {
        if (Probe is null) { observation = default; why = "no probe session"; return false; }
        long deadline = Environment.TickCount64 + Math.Max(0, waitMs);
        while (true)
        {
            lock (Probe.Gate) observation = ObserveEconomy(Probe.World);
            bool economyFree = EconomyFreeDeathmatch(observation, out why);
            // A missing mission record is "not observed yet", not "not a deathmatch":
            // keep waiting for the briefing. A known non-kill or multi-goal game, or a
            // map made with ore, can never change its mind.
            bool settled = observation.Goals is not null
                && (!observation.IsDeathmatch || observation.HasOtherWinGoal
                    || observation.HomeSectorOre > 0 || observation.NeutralSectorOre > 0);
            if (economyFree || settled || Environment.TickCount64 >= deadline) return economyFree;
            Thread.Sleep(100);
        }
    }

    /// <summary>Per-bot observation, refreshed at 1 Hz from the bot's OWN world.</summary>
    private static bool BotEconomyFree(ActiveBot bot, double now)
    {
        if (bot.Cs is not { } cs) return false;
        lock (cs.Gate)
        {
            if (now - bot.EconomyFreeCheckedAt < 1
                && bot.EconomyFreeGeneration == cs.World.MissionGeneration) return bot.EconomyFree;
            var observation = ObserveEconomy(cs.World);
            bot.EconomyFree = EconomyFreeDeathmatch(observation, out bot.EconomyFreeWhy);
            bot.EconomyFreeCheckedAt = now;
            bot.EconomyFreeGeneration = cs.World.MissionGeneration;
            return bot.EconomyFree;
        }
    }

    /// <summary>P1133 — the client's topology has no warp at all (Brawl): there is
    /// nothing to stage behind, so the mode skips the staging hold there only.</summary>
    private static bool WarpLessMap(ActiveBot bot)
    {
        if (bot.Cs is not { } cs) return false;
        lock (cs.Gate) return cs.World.Graph is { Warps.Count: 0 };
    }

    // ── Enemy-home standoff (spawn camping) ──────────────────────────────

    /// <summary>Pure rule: leave the enemy home envelope when standing inside it and
    /// no enemy contact in the sector is offering a fight. An active contact keeps the
    /// hunter in the fight (a target flying past its own base is a legitimate kill);
    /// only the contact-free hold is the camp this task forbids.</summary>
    internal static bool ShouldLeaveEnemyHomeStandoff(bool insideEnvelope, bool enemyContactInSector)
        => insideEnvelope && !enemyContactInSector;

    /// <summary>Pure geometry: the hold point just OUTSIDE the enemy home envelope on
    /// this side of it (along the enemy-home → own-home axis). <paramref name="myPos"/>
    /// is the fallback direction when the own home is not observed.</summary>
    internal static Vector3 StandoffHoldPoint(Vector3 enemyHome, Vector3 ownHome, Vector3 myPos, float standoff)
    {
        var away = ownHome - enemyHome;
        if (away.LengthSquared() < 1f) away = myPos - enemyHome;
        float length = away.Length();
        if (length < 1e-3f) return enemyHome + new Vector3(standoff * 1.25f, 0, 0);
        return enemyHome + away / length * (standoff * 1.25f);
    }

    /// <summary>Drive one hunter out of an enemy home envelope it is camping with no
    /// target. Returns true when this tick was spent withdrawing. Reads only the bot's
    /// own world (visible enemy stations and the bot's pose).</summary>
    private bool TryWithdrawFromEnemyHome(ActiveBot bot, ConnectionSession cs, short sector,
        KillContact[] contacts, double now)
    {
        if (!bot.EconomyFree || sector < 0) return false;
        Vector3 myPos;
        Vector3 enemyHome = default, ownHome = default;
        bool haveEnemy = false;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            myPos = pose.Position;
            var core = Catalog.RepresentativeCore();
            var enemy = cs.World.Stations.Values
                .Where(s => s.SideId >= 0 && s.SideId != bot.Side && !cs.World.AreAllied(bot.Side, s.SideId)
                    && s.ClusterId == sector && s.Position is { Length: 3 }
                    && core.StationTypes.TryGetValue(s.StationTypeId, out var type)
                    && (type.HasCapability(DataStationTypeIGC.SabmRestart) || type.HasCapability(DataStationTypeIGC.SabmStart)))
                .OrderBy(s => (Vec3(s.Position) - myPos).LengthSquared()).FirstOrDefault();
            if (enemy.Position is { Length: 3 } enemyPosition)
            {
                enemyHome = Vec3(enemyPosition);
                haveEnemy = true;
            }
            var own = cs.World.Stations.Values.Where(s => s.SideId == bot.Side && s.Position is { Length: 3 })
                .OrderBy(s => (Vec3(s.Position) - myPos).LengthSquared()).FirstOrDefault();
            if (own.Position is { Length: 3 } ownPosition) ownHome = Vec3(ownPosition);
        }
        if (!haveEnemy) return false;
        float distance = (myPos - enemyHome).Length();
        // A real fight in this sector outranks the standoff: take it instead of leaving.
        bool contact = contacts.Any(c => c.Sector == sector);
        if (!ShouldLeaveEnemyHomeStandoff(distance < EnemyHomeStandoff, contact)) return false;
        var hold = StandoffHoldPoint(enemyHome, ownHome, myPos, EnemyHomeStandoff);
        TraceKills(bot, FlagDuty.Hunt, null, now);
        CombatFlyTo(bot, hold, 100, 400, 0);
        if (now - bot.KillCampWithdrawAt >= 10)
        {
            bot.KillCampWithdrawAt = now;
            Console.WriteLine($"[deathmatch] bot={bot.Name} side={bot.Side} leaving enemy home envelope (d={distance:F0}u < {EnemyHomeStandoff:F0}u, no contact) -> hold point");
        }
        return true;
    }

    private sealed partial class ActiveBot
    {
        /// <summary>P1133 — this bot's own observed economy-free deathmatch state.</summary>
        internal bool EconomyFree;
        internal string EconomyFreeWhy = "";
        internal double EconomyFreeCheckedAt = double.NegativeInfinity;
        internal long EconomyFreeGeneration = -1;
        /// <summary>P1133 — last enemy-home standoff withdraw line.</summary>
        internal double KillCampWithdrawAt = double.NegativeInfinity;
    }
}
