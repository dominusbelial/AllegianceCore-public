using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

internal sealed partial class BotManager
{
    internal static bool ResearchTacticsEnabled(ResearchBriefing briefing)
        => briefing.TechMode == "research"
            || !Allegiance.Core.Strategy.CivExecutionPlan.TryRead(briefing.Plan, out _, out _);
    private readonly object _researchGate = new();
    private readonly Dictionary<short, ResearchCommander> _research = new();
    private readonly Dictionary<short, short> _researchRocks = new();
    private readonly Dictionary<short, (string Epoch, ResearchTactics Policy)> _researchTactics = new();
    private Thread? _researchThread;
    // Set only by the owned Skirmish host; multiplayer drivers retain their policy.
    private volatile string? _humanCommanderName = DriverEnvironment.Get("ALLEGIANCE_SKIRMISH_COMMANDER");
    private readonly Dictionary<ConnectionSession, (long Generation, short Human)> _humanDonations = new();
    private double _nextHumanDonation;
    // SS2 — the side that human sits on, -1 for none. It moves with the seat (SetHumanCommandSide).
    private volatile int _humanCommandSide = DriverEnvironment.Get(SkirmishBotSettings.CommanderSideEnvVar) switch
    { null => 0, { } side => short.TryParse(side, out var id) ? id : -1 };
    internal bool HumanCommands(short side) => side == _humanCommandSide && !string.IsNullOrEmpty(_humanCommanderName)
        || _humanSideCommand is { HumanCommands: true } && side == _humansVsAi!.HumanSide;   // P1156b2

    /// <summary>SS2 — the human commander changed seat. The side they take stops its own research and orders at once;
    /// the side they leave gets its commander back on the next research pass.</summary>
    internal void SetHumanCommandSide(short? side)
    {
        int left = _humanCommandSide;
        _humanCommandSide = side ?? -1;
        if (string.IsNullOrEmpty(_humanCommanderName)) return;
        Console.WriteLine($"[human-commander] side={(side is { } id ? id.ToString() : "none")}");
        if (left >= 0 && left != side) lock (_researchGate) _playerRan.TryAdd((short)left, []);   // AC1
        if (side is not { } taken) return;
        lock (_researchGate)
        {
            ParkCommander(taken);   // AC1
        }
    }

    private void DonateToHumanCommander(ConnectionSession peer)
    {
        if (string.IsNullOrEmpty(_humanCommanderName)) return;
        lock (peer.Gate)
        {
            var world = peer.World;
            if (world.Mission?.Stage != MissionStageMessage.StageStarted
                || world.MySideId is not { } side || side != _humanCommandSide || world.MyShipId is not { } me) return;
            var human = world.Ships.Values.FirstOrDefault(s => s.SideId == side && s.CharacterName == _humanCommanderName);
            if (human is null || human.ShipId == me) return;
            // Wait for their native opt-out; otherwise SetAutoDonate resolves the
            // chain back to the old commander (fsship.cpp:1313-1326).
            if (world.AutoDonateTargetByShipId.ContainsKey(human.ShipId)) return;
            var key = (world.MissionGeneration, human.ShipId);
            if (_humanDonations.GetValueOrDefault(peer, (-1, (short)-1)) == key) return;
            peer.SendAutoDonate(human.ShipId);
            // Vote once per match. A later human stop-donation order must stick.
            _humanDonations[peer] = key;
        }
    }

    /// <summary>P703 side-keyed live research telemetry; worker zero owns all commanders.</summary>
    internal ResearchCommander.Report[] ResearchStatus()
    {
        // Constructor-free fixtures exercise get_perf_stats as well.
        if (_researchGate is null) return [];
        lock (_researchGate) return _research.Values.Select(c => c.Telemetry).OfType<ResearchCommander.Report>().OrderBy(r => r.Side).ToArray();
    }

    internal ResearchTactics TacticsForSide(short side, string epoch)
    {
        if (!_researchTactics.TryGetValue(side, out var tactics) || tactics.Epoch != epoch)
        {
            RemoveRaidEndCallback(side);
            _researchTactics[side] = tactics = (epoch, new ResearchTactics());
        }
        return tactics.Policy;
    }

    internal string? OrdinaryRaidEpoch(Allegiance.ClientCore.State.ClientWorld world)
    {
        if (!SustainableRaidEnabled) return null;
        var goals = world.MissionGoals;
        return world.ResearchBriefing is { TechMode: "research" } briefing
            && !goals.IsConquestGame && !goals.IsFlagsGame && !goals.IsArtifactsGame
            && !goals.IsProsperityGame && !goals.IsDeathMatchGame && !goals.IsTerritoryGame ? briefing.Epoch : null;
    }

    /// <summary>Independent low-frequency loop: seating a commander must not block combat decisions.</summary>
    private void ResearchLoop()
    {
        double nextLog = 0;
        var cores = new Dictionary<string, StaticCore>();
        while (!_loopCts.IsCancellationRequested)
        {
            try
            {
                lock (_researchPauseGate)
                if (!_paused)
                {
                TickHumanSideCommand();
                TickParkedCommander();   // AC1
                ResearchBriefing? probeBriefing;
                lock (Probe.Gate) probeBriefing = Probe.World.ResearchBriefing;
                if (probeBriefing is not null)
                {
                    ReadyResearchPeer(Probe);
                    // P1133 — no economy, no research programme. A kill-only match with
                    // no mineable He3 on the map cannot pay for the plan's
                    // miners, constructors or stations; keeping the commander would only
                    // buy dead drones and park pilots waiting on a bucket. Observed from
                    // the probe's own world (real wire state), once per pass.
                    EconomyObservation economy;
                    lock (Probe.Gate) economy = ObserveEconomy(Probe.World);
                    bool economyFree = EconomyFreeDeathmatch(economy, out string economyWhy);
                    if (economyFree)
                        lock (_researchGate)
                        {
                            bool had = _research.Count > 0 || _researchTactics.Count > 0;
                            foreach (var commander in _research.Values) commander.ReleaseReservations();
                            _research.Clear();
                            ClearResearchTactics();
                            if (had || _economyFreeResearchLog != probeBriefing.Epoch)
                            {
                                _economyFreeResearchLog = probeBriefing.Epoch;
                                Console.WriteLine($"[deathmatch] research disabled for this mission: {economyWhy}");
                            }
                        }
                    foreach (var side in ValidSides().Where(s => HasBotCommander(s) && !HumanCommands(s) && (!HasMultipleEnemies || MultiSideActive(s))).OrderBy(s => s == ProbeSide ? 1 : 0))
                    {
                        if (economyFree) break;
                        if (_loopCts.IsCancellationRequested) break;
                        ConnectionSession peer;
                        try { peer = EnsureCommander(side); }
                        catch (BackfillRetryPendingException) { continue; }
                        ReadyResearchPeer(peer);
                        peer.SendPing();
                        // Read pilots before taking the commander gate: the combat
                        // loop also takes individual session gates under _gate.
                        string? raidEpoch = null;
                        if (SustainableRaidEnabled)
                            lock (peer.Gate) raidEpoch = OrdinaryRaidEpoch(peer.World);
                        var tactical = ResearchTacticalSnapshot(side, raidEpoch);
                        // P973 — the side's own knowledge record (per mission), read BEFORE
                        // the peer gate so the intel lock is never taken inside it (the
                        // intel scan and SideIntelReport take them in the other order).
                        uint intelCookie;
                        lock (peer.Gate) intelCookie = CookieOf(peer);
                        // A side the intel scan has never sampled (no participating bot, e.g. a
                        // commander-only fixture) has no knowledge record: fall back to the peer's
                        // world instead of filtering every rock out (an empty record is not "saw none").
                        IReadOnlySet<short>? recordedRocks;
                        lock (_intel.Sync)
                            recordedRocks = _intel.Find(intelCookie, side) is { KnownSectors.Count: > 0 } intel
                                ? intel.Rocks.Keys.ToHashSet() : null;
                        lock (peer.Gate)
                        {
                            var briefing = peer.World.ResearchBriefing;
                            // P1156b2 — seating the peer may have taken seconds; look again before spending.
                            if (HumanTookCommand(peer.World, side)) continue;
                            var initial = peer.World.InitialTechsFor(side);
                            if (briefing is null || briefing.SideId != side || initial is null) continue;
                            if (!cores.TryGetValue(briefing.Plan.Core, out var core) || core.Version != briefing.Plan.CoreVersion)
                            {
                                if (Path.GetFileName(briefing.Plan.Core) != briefing.Plan.Core)
                                    throw new InvalidDataException("research core must be a file basename");
                                core = StaticCore.Load(IgcReader.ParseFile(Allegiance.Core.Content.ExpansionPack.Locate(Catalog.ArtRoot, briefing.Plan.Core + ".igc")));
                                cores[briefing.Plan.Core] = core;
                            }
                            if (peer.World.Mission?.Stage == MissionStageMessage.StageStarted
                                && peer.World.MyShipId is { } self && peer.World.AutoDonateTargetByShipId.ContainsKey(self))
                                peer.SendAutoDonate(-1); // Keep our own payday share, native opt-out (FedSrv.CPP:5535-5544).
                            lock (_researchGate)
                            {
                                if (HumanCommands(side)) continue;   // SS2 — taken while this pass was under way
                                UnparkCommander(side);   // AC1
                                // P802 — a lobby CHANGE_TEAM_CIV re-selects the side's plan
                                // (same epoch, new civ). Rebuild the commander so it executes
                                // the NEW civ's plan instead of the boot-time one.
                                if (!_research.TryGetValue(side, out var commander) || commander.Epoch != briefing.Epoch
                                    || commander.PlanCivId != briefing.Plan.CivId
                                    || Allegiance.Core.Strategy.CivExecutionPlan.TryRead(briefing.Plan, out _, out _)
                                        && commander.PlanName != briefing.Plan.Name)
                                {
                                    commander?.ReleaseReservations();
                                    commander = new(side, briefing.Epoch, new ResearchTree(core, briefing.Plan.CivId, briefing.Settings),
                                        briefing.Plan, initial.Value,
                                        Allegiance.Core.Strategy.CivExecutionPlan.TryRead(briefing.Plan, out _, out _) ? new() : _researchRocks,
                                        briefing.Loop, briefing.ResearchTimeScale);
                                    _research[side] = commander;
                                }
                                var picture = ResearchSnapshot(peer, side, recordedRocks);
                                ResumeAfterPlayer(side, commander, picture, briefing.Settings.InitialMinersPerTeam);   // AC1
                                foreach (var action in commander.Tick(picture))
                                    switch (action.Kind)
                                    {
                                        // These are ordinary player actions. No grant, CanBuy bypass or direct sim mutation.
                                        case "donate": peer.SendBucketDonate(action.Id, action.Amount); break;
                                        case "goto":
                                        case "build": peer.SendChat("", ChatTarget.Individual, oidRecipient: action.Id,
                                            commandId: action.Kind == "goto" ? OrderChange.CidGoto : OrderChange.CidBuild, otTarget: (short)IgcObjectType.Asteroid, oidTarget: action.Target); break;
                                        case "chat": peer.SendChat(action.Text, ChatTarget.Team); break;
                                    }
                                // An unlocked showcase receives the marker for
                                // purchases/funding, but its authored march owns
                                // combat destinations. Do not introduce a second
                                // tactical commander merely because it has a plan.
                                if (!ResearchTacticsEnabled(briefing))
                                { RemoveResearchTactics(side); continue; }
                                var policy = TacticsForSide(side, briefing.Epoch);
                                var targets = ObserveTacticalTargets(peer.World, side).Concat(tactical.Targets)
                                    .DistinctBy(t => (t.Type, t.Id)).ToArray();
                                var raid = raidEpoch == briefing.Epoch ? ObserveRaid(peer.World, briefing.Plan, core,
                                    tactical.FinaleTriggered, tactical.Members) : null;
                                var previousRaid = policy.ActiveRaid;
                                var acceptedRaidOrders = raid is not null ? CaptureRaidOrders(tactical.Bots) : [];
                                var orders = policy.Tick(peer.World.SimulationTimeSeconds,
                                    peer.World.Mission?.Stage == MissionStageMessage.StageStarted, tactical.Pilots, targets,
                                    tactical.StrikeRoster, ObserveEnemyProsperity(peer.World, side, core),
                                    peer.World.SideRoster?.Sides.Length > 2 ? () => MultiSideEnemy.Choose(peer.World, side) : null, raid);
                                if (raid is not null)
                                    UpdateRaidOrders(peer.World, side, briefing.Epoch, policy, previousRaid,
                                        tactical.Bots, orders, acceptedRaidOrders);
                                foreach (var order in orders)
                                {
                                    peer.SendChat("", ChatTarget.Individual, oidRecipient: order.Recipient,
                                        commandId: order.Command, otTarget: (short)order.Type, oidTarget: order.Target);
                                    Console.WriteLine($"[commander] side={side} sender={peer.World.MyShipId} recipient={order.Recipient} command={order.Command} target={order.Type}#{order.Target}"
                                        + (policy.EconomicRaidActive && targets.Any(t => t.Type == order.Type && t.Id == order.Target && t.Miner && !t.Friendly)
                                            ? " economyRaid=true" : ""));
                                }
                                if (raid is not null) LogRaidEvents(policy, briefing.Epoch, side);
                                // SC8 — one summary line per strike-wave commit/end, where
                                // the other commander telemetry is printed (not per tick).
                                foreach (var wave in policy.TakeStrikeEvents())
                                {
                                    // Once per wave edge; UTC closes the b63 worker/server
                                    // join gap. Target geometry identifies expansions.
                                    bool targetKnown = peer.World.Stations.TryGetValue(wave.Target, out var target);
                                    string position = target.Position is { Length: 3 } p
                                        ? FormattableString.Invariant($"{p[0]:R},{p[1]:R},{p[2]:R}") : "unknown";
                                    Console.WriteLine(StrikeLogLine(side, wave)
                                        + $" utc={DateTime.UtcNow:O} cookie={peer.World.Mission?.Cookie} generation={peer.World.MissionGeneration}"
                                        + $" targetType={(targetKnown ? target.StationTypeId : -1)} targetPosition={position}");
                                }
                            }
                        }
                    }
                }
                else
                    lock (_researchGate)
                    {
                        foreach (var commander in _research.Values) commander.ReleaseReservations();
                        _research.Clear();
                        ClearResearchTactics();
                    }
                if (Now() >= nextLog)
                {
                    foreach (var row in ResearchStatus()) Console.WriteLine($"[research] side={row.Side} plan={row.Plan} step={row.Step}/{row.TotalSteps} {row.Action} '{row.Name}' progress={row.ProgressPercent:F1}% wallet={row.Money} eta={row.EtaSeconds?.ToString("F1") ?? "unknown"}s techs=[{string.Join(",", row.CompletedTechs)}] stations=[{string.Join(",", row.Stations)}] status={row.Status}");
                    nextLog = Now() + 10;
                }
                }
            }
            catch (OperationCanceledException) when (_loopCts.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                if (Now() >= nextLog) { Console.WriteLine($"[research] waiting/retrying: {ex.Message}"); nextLog = Now() + 10; }
            }
            _loopCts.Token.WaitHandle.WaitOne(250);
        }
    }

    /// <summary>SC8/SC9 — the single rig-measurable line per strike-wave edge.
    /// SC9 appends the wave's escorts and the observed station health to both edges
    /// (fractions quoted to 3 decimals; -1 = unknown) and the end edge's arrival
    /// record + duration.</summary>
    internal static string StrikeLogLine(short side, ResearchTactics.StrikeEvent wave)
    {
        static string Fraction(float value) => value < 0
            ? "-1"
            : value.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
        static string Duration(double seconds) => double.IsNaN(seconds) || seconds < 0
            ? "-1"
            : seconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        // P801 — mass fields are appended ONLY on staged events (Required > 0),
        // so the legacy SC8/SC9 log lines stay byte-identical.
        string mass = wave.Required > 0
            ? $" required={wave.Required} assembled={wave.Assembled} wait={Duration(wave.WaitSeconds)}s visible={wave.Visible} loneWolves={wave.LoneWolves} goIn={Duration(wave.GoInSeconds)}s"
            : "";
        return wave.Kind switch
        {
            ResearchTactics.StrikeEventKind.Commit =>
                $"[strike] side={side} wave={wave.Wave} commit members={wave.Members} atRally={wave.AtRally} target=station#{wave.Target} sector={wave.Sector} escorts={wave.Escorts} stationHull={Fraction(wave.StationHull)} stationShield={Fraction(wave.StationShield)} reason={wave.Reason}{mass}",
            ResearchTactics.StrikeEventKind.Abort =>
                $"[strike] side={side} wave={wave.Wave} abort target=station#{wave.Target} sector={wave.Sector} stationHull={Fraction(wave.StationHull)} stationShield={Fraction(wave.StationShield)} reason={wave.Reason}{mass}",
            _ => $"[strike] side={side} wave={wave.Wave} end members={wave.Members} arrived={wave.Arrived} peakOnTarget={wave.PeakOnTarget} escorts={wave.Escorts} dur={Duration(wave.DurationSeconds)}s stationHull={Fraction(wave.StationHull)} stationShield={Fraction(wave.StationShield)} reason={wave.Reason}",
        };
    }

    /// <summary>Ready fresh/rotated seats through PLAYER_READY, as the ordinary MCP probe
    /// does (native fsmission.cpp:5449-5471). A research-only manager has no combat loop.</summary>
    private static void ReadyResearchPeer(ConnectionSession peer)
    {
        lock (peer.Gate)
            if (peer.World.Mission?.Stage == MissionStageMessage.StageNotStarted && peer.World.MyShipId is { } id
                && !peer.World.Roster.ReadyByShipId.GetValueOrDefault(id)) peer.SendPlayerReady(true, id);
    }

    /// <summary>Take one consistent native wire observation under peer.Gate. No socket in the policy.
    ///
    /// <para>P973 — <paramref name="recordedRocks"/> is the side's own knowledge record
    /// (the P797/P798 per-side intel, which the fog audit reads). A construction target is
    /// picked from the rocks the SIDE has recorded, never from one peer's world alone: the
    /// commander's world is a single peer's view and the knowledge record is sampled once a
    /// second, so a rock a side discovers and then consumes with its own build between two
    /// samples stops existing in every client world — a build on it then named a rock no
    /// recorded knowledge held (the P973 P798 leak). Native exports statics per side only
    /// after SeenBySide
    /// (<c>FedSrv/fsmission.cpp:4169-4250</c>), so "what this side has seen" is the right
    /// candidate set for its builder.</para></summary>
    internal static ResearchCommander.Snapshot ResearchSnapshot(ConnectionSession peer, short side,
        IReadOnlySet<short>? recordedRocks = null)
    {
        var world = peer.World;
        var stations = world.Stations.Values.Where(s => s.SideId == side).ToArray();
        var homeSectors = stations.Select(s => s.ClusterId).ToHashSet();
        var units = world.ResearchProduction.Values.Where(p => p.SideId == side).Select(p =>
            new ResearchCommander.Unit(p.ShipId, p.DroneTypeId, p.StationTypeId,
                world.IsResearchProductionAlive(p.ShipId),
                world.Ships.TryGetValue(p.ShipId, out var ship) ? ship.SectorId : (short)-1,
                // P1077 — the safety net measures "distance to the rock shrinking", so the
                // snapshot carries the constructor's last wire pose (the client world keeps
                // it in ShipEntity.Latest, ServerShipUpdate.Position).
                world.Ships.TryGetValue(p.ShipId, out var posed) && posed.Latest is { } latest
                    ? new[] { latest.Position.X, latest.Position.Y, latest.Position.Z } : null)).ToArray();
        var rocks = world.Asteroids.Values
            .Where(a => recordedRocks is null || recordedRocks.Contains(a.AsteroidId))
            .OrderByDescending(a => homeSectors.Contains(a.ClusterId)).ThenBy(a => a.AsteroidId)
            .Select(a => new ResearchCommander.Rock(a.AsteroidId, a.AabmCapabilities,
                !world.BuildingEffects.ContainsKey(a.AsteroidId), world.BuildingEffects.ContainsKey(a.AsteroidId), a.ClusterId,
                // Use the observing client's current known ore, including depletion
                // (Igc/asteroidigc.h:187-190; FedSrv/fsship.cpp:909).
                world.AsteroidLive.TryGetValue(a.AsteroidId, out var live) ? live.OreFraction * a.OreMax : a.Ore,
                a.Position is { Length: 3 } ? a.Position : null)).ToArray();
        double time = world.SimulationTimeSeconds;
        return new(time, world.Mission?.Stage == MissionStageMessage.StageStarted, world.MyMoney ?? 0,
            world.DevelopmentTechsFor(side) ?? TechTreeBitMask.Empty, stations.Select(s => s.StationTypeId).ToArray(),
            new(world.CompletedDevelopments), units, rocks,
            world.BucketFundingFor(side).ToDictionary(kv => kv.Key,
                kv => new ResearchCommander.Funding(kv.Value.InvestedMoney, kv.Value.InvestedTimeMs)), world.MissionGoals, world.OwnWalletDebited, world.OwnDonationSettled);
    }
}
