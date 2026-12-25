using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Identity;
using Allegiance.Core.Model;
using Allegiance.ClientCore.Session;
using System.Diagnostics;

namespace Allegiance.Tools.McpSpawner;

internal sealed partial class BotManager
{
    private readonly bool _backfill;
    private readonly string _backfillClientVersion;
    private readonly HumansVsAiMode? _humansVsAi;
    private readonly Dictionary<string, ActiveBot> _backfillFinaleMembers = new(StringComparer.OrdinalIgnoreCase);
    private readonly BackfillRetry _probeRetry = new();
    private readonly Dictionary<short, BackfillRetry> _commanderRetries = new();
    private bool _probeRecoveryLogged;
    private static double BackfillNow => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private sealed class BackfillRetryPendingException : Exception;

    internal void PrepareBackfill(int seats)
    {
        if (!_backfill) throw new InvalidOperationException("Backfill was not enabled at startup");
        // Same existing small-battle preset used by the owned skirmish driver.
        // It judges each side by its present size, so a team that grows leaves it by itself.
        ConfigureMeetingEngagement(_humansVsAi is not null || seats <= 6);
    }

    /// <summary>P1156b — the server sends its bots BOT_LOGINS before SIDE_ROSTER, so its absence is an answer.</summary>
    private void CheckHumansVsAi(ConnectionSession probe)
    {
        lock (probe.Gate)
        {
            if (probe.World.BotLoginShips is null)
                throw new BotSetupException($"--humans-vs-ai: {_host}:{_port} did not accept this driver as a bot. Check that "
                    + $"{BotLogonSecret.BotVariable} is the server's botAuthenticationSecret, that the game has humansVsAi, "
                    + "and that the server is new enough (P1156b).");
        }
    }

    /// <summary>P1172 — the server named the zombie rules when this driver logged on (MA-042).</summary>
    internal bool ZombieGame
    {
        get
        {
            var probe = Probe;
            lock (probe.Gate) return probe.RequiredTerms?.Rulesets.Any(r => r.Name == KnownRulesets.Zombie.Name) == true;
        }
    }

    /// <summary>P1172 — in the middle of a strike: a wave of the research commander, a raid, or the finale's bombers and
    /// their escorts. A pilot in a pod has already lost that ship. The caller holds <c>_gate</c>.</summary>
    private static bool IsStriking(ActiveBot bot, HashSet<short> wave) => !bot.IsPod
        && (bot.FinaleBomberReserved || bot.FinaleBomberActive || bot.FinaleEscort || wave.Contains(bot.ShipId));

    private HashSet<short> StrikeWave(short side)
    {
        lock (_researchGate)
            return _researchTactics.TryGetValue(side, out var tactics) ? tactics.Policy.StrikeMembers() : [];
    }

    /// <summary>The server's present <c>maxPlayersPerTeam</c>, from the mission definition.</summary>
    internal int MaxPlayersPerTeam()
    {
        var probe = Probe;
        lock (probe.Gate) return probe.World.Mission?.Params is { } p ? p.NMaxPlayersPerTeam : int.MaxValue;
    }

    private static string? ProbeFailure(ConnectionSession probe)
    {
        if (probe.IsDisposed) return "probe disposed";
        if (probe.Reconnecting) return null; // the owned reconnect window gets first refusal
        if (probe.Lost) return "probe lost";
        if (!probe.Connected) return "probe disconnected";
        if (probe.Ack is not { FValidated: true }) return "probe not validated";
        return null;
    }

    /// <summary>Called by the driver's single tracked background task. A fresh
    /// probe stays private until seating/ready-up succeeds. Publication uses the
    /// behavior/research owner gates; the driver drains admissions before recovery.</summary>
    internal void MaintainBackfillSessions(bool recoverProbe)
    {
        if (_loopCts.IsCancellationRequested) return;
        var old = Probe;
        if (ProbeFailure(old) is { } reason)
        {
            if (!_probeRecoveryLogged)
            {
                Console.WriteLine($"[backfill] probe lost reason={reason}");
                _probeRecoveryLogged = true;
            }
            if (recoverProbe && _probeRetry.Due(BackfillNow))
            try
            {
                using var ownership = new PendingOwnership(DisposePeer);
                var fresh = ownership.Own(new ConnectionSession());
                fresh.World.CountOnlyProjectiles = true;
                fresh.World.ReckonRemotes = false;
                short side = ConnectProbe(fresh);
                _loopCts.Token.ThrowIfCancellationRequested();
                lock (_pauseGate)
                lock (_researchPauseGate)
                lock (_commanders)
                {
                    foreach (short key in _commanders.Where(p => ReferenceEquals(p.Value, old)).Select(p => p.Key).ToArray())
                        _commanders.Remove(key);
                    // Auto-pick may choose a different side after the outage.
                    // The probe still doubles as exactly one commander.
                    if (_commanders.Remove(side, out var replaced)) DisposePeer(replaced);
                    ProbeSide = side;
                    _probeReadyShipId = fresh.World.MyShipId!.Value;
                    _commanders[side] = fresh;
                    _commanderRetries.Remove(side); // this side was successfully seated by the probe
                    Probe = fresh;
                    ownership.Transfer();
                }
                DisposePeer(old);
                _probeRetry.Succeeded();
                _probeRecoveryLogged = false;
                Console.WriteLine($"[backfill] probe restored side={side} ship={fresh.World.MyShipId}");
            }
            catch (OperationCanceledException) when (_loopCts.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is not BotSetupException)
            {
                double delay = _probeRetry.Failed(BackfillNow, Random.Shared.NextDouble());
                Console.WriteLine($"[backfill] probe retry in {delay:F1}s: {ex.Message}");
            }
        }
        // A probe's resume clears its world/briefing. Commander maintenance
        // must not depend on that stale briefing or on probe recovery succeeding.
        if (ProbeSide < 0) return;
        foreach (short side in ValidSides())
        {
            if (_loopCts.IsCancellationRequested) return;
            if (!HasBotCommander(side)) continue;
            try { EnsureCommander(side); }
            catch (BackfillRetryPendingException) { } // other sides can still recover
        }
    }

    internal (long Generation, bool Ready, short[] Sides, BackfillPilot[] Pilots, string? NotReadyReason) BackfillRoster(string[] patterns)
    {
        // Snapshot owned combat clients before the probe gate, matching the
        // behavior loop's lock order. Commander/research peers live only in
        // _commanders and never enter this removal inventory.
        Dictionary<string, (bool Protected, string Role, bool Striking)> owned;
        HashSet<short>? wave = _humansVsAi is { } mode && ZombieGame ? StrikeWave(mode.AiSide) : null;
        lock (_gate) owned = _bots.Where(IsParticipating).ToDictionary(b => b.Name, b =>
        {
            var hull = Catalog.RepresentativeCore().HullTypes[b.HullId];
            bool economic = b.Behavior != "combat" || hull.HasCapability(DataHullTypeIGC.HabmMiner)
                || hull.HasCapability(DataHullTypeIGC.HabmBuilder);
            return (economic, b.Role, wave is not null && IsStriking(b, wave));
        }, StringComparer.OrdinalIgnoreCase);
        var probe = Probe;
        lock (probe.Gate)
        {
            var world = probe.World;
            string? reason = ProbeFailure(probe) ?? (probe.Reconnecting ? "probe reconnecting"
                : world.Mission?.Stage == Allegiance.Core.Wire.MissionStageMessage.StageOver ? "stage over"
                : !world.WorldReady || world.MySideId is not >= 0 ? "world not ready" : null);
            // P1156b — with the server's own list of bot logins, a name decides nothing.
            if (_humansVsAi is not null)
                return (world.MissionGeneration, reason is null,
                    world.SideRoster?.Sides.Where(s => s.SideId >= 0).Select(s => s.SideId).ToArray() ?? [],
                    world.Ships.Values.Where(s => s.Player is { IsHuman: true, ISide: >= 0 }).Select(s =>
                    {
                        var (name, side) = (s.Player!.CharacterName, s.Player.ISide);
                        bool bot = world.BotLoginShips?.Contains(s.ShipId) == true;
                        bool ours = owned.TryGetValue(name, out var local) && bot;
                        return new BackfillPilot(name, side, bot, !ours || local.Protected || world.TeamLeaderShipIdFor(side) == s.ShipId,
                            ours ? local.Role : bot ? "commander/external" : "human", ours,
                            !world.Roster.ReadyByShipId.TryGetValue(s.ShipId, out bool ready) || ready, ours && local.Striking);
                    }).ToArray(), reason);
            var names = world.Ships.Values.Where(s => s.Player is { IsHuman: true })
                .ToDictionary(s => s.Player!.CharacterName, s => s.ShipId, StringComparer.OrdinalIgnoreCase);
            return (world.MissionGeneration, reason is null,
                world.SideRoster?.Sides.Where(s => s.SideId >= 0).Select(s => s.SideId).ToArray() ?? [],
                world.ScoreRoster.Select(p =>
                {
                    bool ours = owned.TryGetValue(p.CharacterName, out var local);
                    bool leader = names.TryGetValue(p.CharacterName, out short id) && world.TeamLeaderShipIdFor(p.SideId) == id;
                    return new BackfillPilot(p.CharacterName, p.SideId, BotNameRules.IsBot(patterns, p.CharacterName),
                        !ours || local.Protected || leader, ours ? local.Role : "commander/external", ours,
                        // Port-only orchestration: unknown readiness retains the
                        // old count; an explicit PLAYER_READY(false) frees a seat.
                        !names.TryGetValue(p.CharacterName, out short readyId)
                            || !world.Roster.ReadyByShipId.TryGetValue(readyId, out bool ready) || ready);
                }).ToArray(), reason);
        }
    }

    internal void ArmBackfillFinale()
    {
        string[] names;
        lock (_pauseGate)
        lock (_gate)
        {
            foreach (var bot in _bots.Where(b => IsParticipating(b) && b.Behavior == "combat"
                && (_humansVsAi is null || b.Side == _humansVsAi.AiSide)))
                _backfillFinaleMembers[bot.Name] = bot;
            names = _backfillFinaleMembers.Keys.ToArray();
        }
        // Use the existing showcase controller, including pending map discovery
        // and its automatic re-arm across rotations. No timer/strategy is ported.
        // P1156b — only the AI side ends a Humans vs AI match by itself; for the humans that is their decision.
        ConfigureFinale(_humansVsAi is null ? new ShowcaseFinale.Settings() : ShowcaseFinale.HumansVsAi, names);
    }

    internal string[] BackfillFinaleCoverage()
    {
        lock (_pauseGate)
        lock (_gate) return _bots.Where(b => IsParticipating(b) &&
            (b.Finale is { } run && (!run.Rotated || b.FinaleResetObserved && b.LifeGeneration > run.Generations.GetValueOrDefault(b))
                || _pendingFinales?.Any(p => p.Names.Contains(b.Name)) == true)).Select(b => b.Name).ToArray();
    }

    private void InheritBackfillFinale(string name)
    {
        // An external seat replacement inherits the vacant combat slot in the
        // existing controller. Preserve its clock and discovery/re-arm state;
        // otherwise repeated human visits could leave an entirely new fleet
        // outside the showcase's small-fleet exploration/finale lifecycle.
        lock (_pauseGate)
        lock (_researchPauseGate)
        lock (_gate)
        {
            if (_backfillFinaleMembers.Count == 0) return; // initial fleet not armed yet
            var fresh = _bots.Single(b => b.Name == name);
            var departed = _backfillFinaleMembers.Values.FirstOrDefault(b => b.Side == fresh.Side && !IsParticipating(b));
            if (departed is null)
            {
                if (fresh.Side == _humansVsAi?.AiSide) JoinBackfillFinale(fresh);
                return;
            }
            if (_pendingFinales is { } pending)
                for (int i = 0; i < pending.Count; i++)
                {
                    var p = pending[i];
                    pending[i] = (p.Settings, p.Names.Select(n => n == departed.Name ? fresh.Name : n).ToArray(), p.PendingAt);
                }
            foreach (var run in _finales ?? [])
                lock (run.Sync)
                {
                    int slot = Array.IndexOf(run.Bots, departed);
                    if (slot < 0) continue;
                    run.Bots[slot] = fresh;
                    run.Generations.Remove(departed);
                    run.InitialKills.Remove(departed);
                    run.RearmBlockedSince.Remove(departed);
                    SeatInFinale(run, fresh);
                }
            departed.Finale = null;
            _backfillFinaleMembers.Remove(departed.Name);
            _backfillFinaleMembers[fresh.Name] = fresh;
        }
    }

    private static void SeatInFinale(FinaleRun run, ActiveBot fresh)
    {
        // A new connection starts its own generation counter even
        // when joining a later server match. If re-arm is waiting,
        // this launched fresh seat already belongs to that new world.
        bool afterRotation = run.Rotated && !run.NextRunCreated;
        run.Generations[fresh] = fresh.LifeGeneration - (afterRotation ? 1 : 0);
        run.InitialKills[fresh] = fresh.Kills;
        fresh.FinaleResetObserved = afterRotation;
        fresh.TruceMatch = run.Bots.Max(b => (int?)b.TruceMatch) ?? 0;
        fresh.Finale = run;
    }

    /// <summary>P1156b — the AI side grew past the team the finale was armed with: the new pilot gets a slot of its
    /// own. The caller holds the three gates of <see cref="InheritBackfillFinale"/>.</summary>
    private void JoinBackfillFinale(ActiveBot fresh)
    {
        _backfillFinaleMembers[fresh.Name] = fresh;
        if (_pendingFinales is { } pending)
            for (int i = 0; i < pending.Count; i++) pending[i] = pending[i] with { Names = [.. pending[i].Names, fresh.Name] };
        foreach (var run in _finales ?? [])
            lock (run.Sync)
            {
                if (run.NextRunCreated) continue;   // a finished match's report
                SeatInFinale(run, fresh);           // before anybody can find the pilot in the array
                run.Bots = [.. run.Bots, fresh];
            }
    }

    internal bool QuitBackfillCombat(string name)
    {
        ActiveBot? bot;
        lock (_gate) bot = _bots.FirstOrDefault(b => b.Name == name && b.Behavior == "combat");
        if (bot?.Cs is not { } peer) return false;
        var hull = Catalog.RepresentativeCore().HullTypes[bot.HullId];
        if (hull.HasCapability(DataHullTypeIGC.HabmMiner) || hull.HasCapability(DataHullTypeIGC.HabmBuilder)) return false;
        lock (Probe.Gate) if (Probe.World.TeamLeaderShipIdFor(bot.Side) == bot.ShipId) return false;
        bot.Inactive = true;
        peer.SendLogoff(); // native voluntary departure bypasses reconnect parking (FedSrv.CPP:5787-5802)
        WaitUntil(() =>
        {
            lock (Probe.Gate) return !Probe.World.ScoreRoster.Any(p => p.CharacterName == name);
        }, 3000);
        RemoveInactiveBot(bot, "backfill yielded combat seat");
        return true;
    }

    internal string SpawnBackfillCombat(short side)
    {
        // Reuse the existing mixed-fleet roles and the live tech/wallet selector;
        // no grants, simulated NPCs or new combat strategy.
        int ordinal;
        lock (_gate) ordinal = _bots.Count(b => IsParticipating(b) && b.Side == side);
        var role = ordinal % 4 == 0 ? Showcase.HullRole.Scout
            : ordinal % 4 == 3 ? Showcase.HullRole.Bomber : Showcase.HullRole.Fighter;
        if (_humansVsAi is { } mode && side != mode.AiSide) role = Showcase.HullRole.Fighter;   // P1156b: wingmen
        var core = Catalog.RepresentativeCore();
        var hull = Showcase.RepresentativeHullOfRole(core, role)
            ?? Showcase.RepresentativeHullOfRole(core, Showcase.HullRole.Fighter)
            ?? throw new InvalidOperationException("No player combat hull in the loaded core");
        var parts = Catalog.NativePreferredLoadout(hull.HullId, hull.Name, 0).Parts;
        var spawned = SpawnBot(hull.HullId, hull.Name, side, parts, "combat", role: role.ToString());
        InheritBackfillFinale(spawned.Name);
        return spawned.Name;
    }
}
