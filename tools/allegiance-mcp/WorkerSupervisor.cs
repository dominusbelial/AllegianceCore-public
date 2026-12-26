using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Allegiance.Tools.McpSpawner;

internal sealed partial class WorkerSupervisor : IDisposable
{
    private readonly IWorker[] _workers;
    private ScenarioCoordinator _coordinator;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _mutation = new(1);
    private readonly object _gate = new();
    private readonly Dictionary<int, JsonElement[]> _knownBots = new();
    private readonly Task _coordination;
    private int _spawning, _next, _disposed;
    private volatile bool _paused;
    private readonly Stopwatch _coordinationClock = Stopwatch.StartNew();
    internal double CoordinationSeconds { get { lock (_gate) return _coordinationClock.Elapsed.TotalSeconds; } }
    private static readonly HashSet<string> ToolNames = McpTools.Definitions(supervisor: true).Select(t => t.Name).ToHashSet();
    private static readonly JsonElement EmptyArgs = JsonSerializer.SerializeToElement(new { });

    /// <summary>
    /// SW2 — how long a living worker may take to list its bots after the spawn tool call.
    /// The bots run at idle priority, and SW1 measured a healthy worker needing up to 45.8 s for
    /// one answer on a busy machine, so the start uses the same limit as SW1's heartbeat
    /// (<see cref="SkirmishBotsHost.AnswerLimit"/>). Tests pass a short one.
    /// </summary>
    private readonly TimeSpan _spawnAnswerLimit;
    internal TimeSpan SpawnAnswerLimit => _spawnAnswerLimit;

    internal WorkerSupervisor(IEnumerable<IWorker> workers, bool coordinate = true, Func<int, IWorker>? recoveryFactory = null, TimeSpan? spawnAnswerLimit = null)
    {
        _workers = workers.ToArray();
        _spawnAnswerLimit = spawnAnswerLimit ?? SkirmishBotsHost.AnswerLimit;
        (_workerFactory, _recoveryEnabled) = (recoveryFactory, recoveryFactory is not null);
        _coordinator = new(BotManager.DefenseSettings.Read(DriverEnvironment.Get),
            string.Equals(DriverEnvironment.Get("ALLEGIANCE_BOT_SYNC_WINGS"), "on", StringComparison.OrdinalIgnoreCase));
        _coordination = coordinate ? CoordinateAsync() : Task.CompletedTask;
    }
    internal static async Task<WorkerSupervisor> StartAsync(string host, ushort port, int count, CancellationToken ct, bool recovery = true, double recoveryDeadlineSeconds = 900, BotTransportOptions? transport = null)
    {
        var workers = new List<IWorker>();
        try
        {
            for (int i = 0; i < count; i++) workers.Add(ProcessWorker.Start(host, port, i, count, transport));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            await Task.WhenAll(workers.Select(w => w.CallAsync("__ping", EmptyArgs, timeout.Token)));
            return new(workers, recoveryFactory: i => ProcessWorker.Start(host, port, i, count, transport)) { _recoveryEnabled = recovery, _recoveryDeadline = TimeSpan.FromSeconds(recoveryDeadlineSeconds) };
        }
        catch { foreach (var worker in workers) worker.Dispose(); throw; }
    }

    /// <summary>
    /// P1114 — the in-process host owns exactly one worker: a <see cref="BotManager"/>
    /// on threads inside the game process. No child process exists, so recovery has
    /// no worker factory.
    /// </summary>
    internal static async Task<WorkerSupervisor> StartInProcessAsync(BotManager manager, CancellationToken ct)
    {
        var worker = new InProcessWorker(manager);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            await worker.CallAsync("__ping", EmptyArgs, timeout.Token);
            return new([worker]) { _recoveryEnabled = false };
        }
        catch { worker.Dispose(); throw; }
    }

    private async Task<WorkerReply> SafeCall(IWorker worker, string method, JsonElement args, CancellationToken ct)
    {
        try { return await worker.CallAsync(method, args, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return new(true, JsonSerializer.SerializeToElement(new { worker = worker.Index + 1, error = ex.Message })); }
    }
    private async Task<WorkerReply[]> FanOut(string method, JsonElement args, CancellationToken ct) =>
        await Task.WhenAll(_workers.Select(w => SafeCall(w, method, args, ct)));

    private async Task CoordinateAsync()
    {
        var lastDecisions = CoordinationDecisions.Empty;
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(1000);
                // Each worker updates independently. A stalled worker must not freeze healthy ones.
                var current = await Task.WhenAll(_workers.Select(async w =>
                {
                    try
                    {
                        var reply = await SafeCall(w, "__state", EmptyArgs, timeout.Token);
                        if (reply.IsError) return (WorkerState?)null;
                        var state = reply.Data.Deserialize<WorkerState>()!;
                        lock (_gate) Remember(w.Index, state.Bots);
                        return state;
                    }
                    catch (OperationCanceledException) { return null; }
                }));
                if (await ObserveFleetAsync(current)) { lastDecisions = CoordinationDecisions.Empty; continue; }
                if (_paused) { await Task.Delay(200, _stop.Token); continue; }
                // A live but unresponsive worker may contain unstaged members. Hold
                // fleet releases and new recalls until its state is known again.
                bool incomplete = _workers.Where(w => w.Alive).Any(w => current[Array.IndexOf(_workers, w)] is not { SampleAgeMs: < 2000 });
                bool oldEpoch = current.OfType<WorkerState>().Any(s => s.Epoch != s.RequiredEpoch);
                // A spawn epoch transition fences staging without interrupting an
                // existing defence deployment. Missing/stale state fails closed.
                var decisions = incomplete ? CoordinationDecisions.Empty : oldEpoch ? lastDecisions with { Releases = [], Home = null }
                    : _coordinator.Decide(current.OfType<WorkerState>().Select(s => s.Coordination),
                        CoordinationSeconds, Volatile.Read(ref _spawning) > 0);
                if (!incomplete && !oldEpoch) lastDecisions = decisions;
                using var sendTimeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                sendTimeout.CancelAfter(1000);
                await Task.WhenAll(_workers.Where(w => w.Alive).Select(async w =>
                {
                    try { await SafeCall(w, "__decisions", JsonSerializer.SerializeToElement(decisions with { Epoch = current[Array.IndexOf(_workers, w)]?.Epoch ?? -1 }), sendTimeout.Token); }
                    catch (OperationCanceledException) { }
                }));
                await Task.Delay(200, _stop.Token);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { break; }
            catch (Exception ex) { Console.Error.WriteLine($"[supervisor] coordination error: {ex.Message}"); await Task.Delay(200, _stop.Token); }
        }
    }
    private void Remember(int index, JsonElement bots)
    {
        if (bots.ValueKind == JsonValueKind.Array) _knownBots[index] = bots.EnumerateArray().Select(b => b.Clone()).ToArray();
    }
    internal async Task PauseAsync(bool paused, CancellationToken ct)
    {
        lock (_gate)
        {
            _paused = paused;
            if (paused) _coordinationClock.Stop(); else _coordinationClock.Start();
        }
        var replies = await FanOut("__pause", JsonSerializer.SerializeToElement(paused), ct);
        if (replies.Any(r => r.IsError)) throw new IOException("Cannot pause: a bot worker was lost");
    }
    internal async Task SetFocusSectorAsync(short? sector, CancellationToken ct)
    {
        var replies = await FanOut("__focus", JsonSerializer.SerializeToElement(sector, BotFocusJson.Default.NullableInt16), ct);
        if (replies.Any(r => r.IsError)) throw new IOException("Cannot update bot focus: a worker was lost");
    }
    /// <summary>SS2 — the side the human commander sits on now; null while they watch.</summary>
    internal async Task SetHumanSideAsync(short? side, CancellationToken ct)
    {
        var replies = await FanOut("__human_side", JsonSerializer.SerializeToElement(side, BotFocusJson.Default.NullableInt16), ct);
        if (replies.Any(r => r.IsError)) throw new IOException("Cannot move the command: a bot worker was lost");
    }
    /// <summary>AC1 — who commands the player's side; done when every worker has taken it over.</summary>
    internal async Task SetPlayerCommandsAsync(PlayerCommand command, CancellationToken ct)
    {
        var replies = await FanOut("__player_commands", JsonSerializer.SerializeToElement(command, PlayerCommandJson.Default.PlayerCommand), ct);
        if (replies.Any(r => r.IsError)) throw new IOException("Cannot move the command: a bot worker was lost");
    }
    internal bool Healthy => _workers.All(w => w.Alive);
    internal int[] ProcessIds => _workers.Select(w => w.Pid).ToArray();
    private object[] WorkerStatus() => _workers.Select(w => (object)new { worker = w.Index + 1, pid = w.Pid,
        status = w.Alive ? "running" : "lost", error = w.Failure, fleet = WorkerFleetStatus(w.Index) }).ToArray();
    private JsonElement[] LostBots()
    {
        lock (_gate) return _workers.Where(w => !w.Alive).SelectMany(w => _knownBots.GetValueOrDefault(w.Index) ?? [])
            .Where(b => !b.TryGetProperty("status", out var status) || status.GetString() == "active")
            .Select(b =>
            {
                var row = JsonNode.Parse(b.GetRawText())!.AsObject();
                row["status"] = "lost"; row["reason"] = "worker process lost";
                return JsonSerializer.SerializeToElement(row);
            }).ToArray();
    }
    private static CallToolResult Result(JsonElement data, bool error = false) => new()
    {
        IsError = error, Content = [new TextContentBlock { Text = data.GetRawText() }],
    };

    internal async Task<CallToolResult> HandleAsync(string name, IDictionary<string, JsonElement>? arguments, CancellationToken ct)
    {
        if (!ToolNames.Contains(name)) return Result(JsonSerializer.SerializeToElement(new { error = $"unknown tool '{name}'" }), true);
        var args = JsonSerializer.SerializeToElement(arguments ?? new Dictionary<string, JsonElement>());
        long requestEpoch = Interlocked.Read(ref _fleetEpoch);
        bool mutating = name is not ("list_active_bots" or "get_perf_stats" or "list_hulls" or "list_parts" or "list_drones" or "get_side_intel" or "get_weapon_coverage");
        if (name is "stop_bots" or "clear_bots" or "despawn_bot")
        {
            var observed = name == "despawn_bot" ? await ResolveRecoveryNameAsync(args, ct) : [];
            int canceled = CancelDesired(name, args, observed);
            lock (_gate)
                if (_recovering || _workers.All(w => !w.Alive))
                    return Result(JsonSerializer.SerializeToElement(new Dictionary<string, object>
                    {
                        [name == "clear_bots" ? "cleared" : "stopped"] = canceled,
                        ["fleet"] = FleetStatus(), ["workers"] = WorkerStatus(),
                    }));
        }
        if (mutating) await _mutation.WaitAsync(ct);
        try
        {
            if (name == "spawn_scenario") return await SpawnScenarioAsync(args, ct);
            if (name == "bot_behavior")
            {
                if (!args.TryGetProperty("name", out var requested) || requested.ValueKind != JsonValueKind.String)
                    return Result(JsonSerializer.SerializeToElement(new { error = "bot_behavior: name is required" }), true);
                string? botName = requested.GetString();
                var inventories = await FanOut("list_active_bots", EmptyArgs, ct);
                IWorker? owner = null;
                for (int i = 0; i < inventories.Length; i++)
                {
                    var inventory = inventories[i];
                    if (inventory.IsError || inventory.Data.ValueKind != JsonValueKind.Array) continue;
                    if (!inventory.Data.EnumerateArray().Any(b => b.TryGetProperty("name", out var n) && n.GetString() == botName
                        && (!b.TryGetProperty("status", out var status) || status.GetString() == "active"))) continue;
                    if (owner is not null)
                        return Result(JsonSerializer.SerializeToElement(new { error = "bot_behavior: ambiguous bot name" }), true);
                    owner = _workers[i];
                }
                if (owner is null)
                    return Result(JsonSerializer.SerializeToElement(new { error = "bot_behavior: active bot not found" }), true);
                var changed = await SafeCall(owner, name, args, ct);
                return Result(changed.Data, changed.IsError);
            }
            if (name is "list_active_bots" or "list_drones")
            {
                var replies = await FanOut(name, args, ct);
                if (Interlocked.Read(ref _fleetEpoch) != requestEpoch)
                    return Result(JsonSerializer.SerializeToElement(new { error = "fleet epoch changed; request inventory again", fleet = FleetStatus() }), true);
                var rows = new List<JsonElement>();
                for (int i = 0; i < replies.Length; i++)
                {
                    if (replies[i].Data.ValueKind != JsonValueKind.Array) continue;
                    if (name == "list_active_bots") lock (_gate) Remember(_workers[i].Index, replies[i].Data);
                    rows.AddRange(replies[i].Data.EnumerateArray());
                }
                if (name == "list_active_bots") rows.AddRange(LostBots());
                else rows = rows.DistinctBy(r => r.GetRawText()).ToList();
                // Include a worker row even if its last inventory was empty.
                if (name == "list_active_bots") rows.AddRange(_workers.Where(w => !w.Alive).Select(w => JsonSerializer.SerializeToElement(new { worker = w.Index + 1, pid = w.Pid, status = "lost", reason = w.Failure })));
                return Result(JsonSerializer.SerializeToElement(rows), replies.All(r => r.IsError));
            }
            if (name == "get_perf_stats")
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(1500);
                // SW1 — each worker has its own answer: a late one must not take the others' numbers with it.
                var replies = await Task.WhenAll(_workers.Select(async w =>
                {
                    try { return await SafeCall(w, "__perf", args, timeout.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    { return new WorkerReply(true, JsonSerializer.SerializeToElement(new { error = "worker stats timed out", worker = w.Index + 1 })); }
                }));
                return Result(PerfReport(replies, WorkerStatus()), replies.All(r => r.IsError));
            }
            if (name == "get_side_intel")
            {
                // P798 — each worker reports only its own side's knowledge; merge
                // the per-(side, mission) rows by taking the richest one (workers
                // share the same intel through the coordination channel, so this
                // is presentation-level de-duplication, never cross-side data).
                var replies = await FanOut(name, args, ct);
                var rows = replies.Where(r => !r.IsError && r.Data.ValueKind == JsonValueKind.Array)
                    .SelectMany(r => r.Data.EnumerateArray()).ToArray();
                int Richness(JsonElement e) =>
                    (e.TryGetProperty("knownSectors", out var ks) && ks.ValueKind == JsonValueKind.Array ? ks.GetArrayLength() : 0)
                    + (e.TryGetProperty("rockCount", out var rc) && rc.ValueKind == JsonValueKind.Number ? rc.GetInt32() : 0)
                    + (e.TryGetProperty("enemyHullCount", out var hc) && hc.ValueKind == JsonValueKind.Number ? hc.GetInt32() : 0);
                var merged = rows.GroupBy(r => (
                        r.TryGetProperty("cookie", out var c) ? c.GetUInt32() : 0,
                        r.TryGetProperty("side", out var s) ? s.GetInt16() : (short)-1))
                    .Select(g => g.OrderByDescending(Richness).First()).ToArray();
                return Result(JsonSerializer.SerializeToElement(merged), replies.All(r => r.IsError));
            }
            if (name is "stop_bots" or "clear_bots" or "despawn_bot")
            {
                var replies = await FanOut(name, args, ct);
                string key = name == "clear_bots" ? "cleared" : "stopped";
                if (name == "clear_bots") lock (_gate) _knownBots.Clear();
                return Result(JsonSerializer.SerializeToElement(new Dictionary<string, object>
                {
                    [key] = replies.Sum(r => r.Data.TryGetProperty(key, out var value) ? value.GetInt32() : 0),
                    ["workers"] = WorkerStatus(), ["failures"] = replies.Where(r => r.IsError).Select(r => r.Data).ToArray(),
                }), replies.Any(r => r.IsError));
            }
            var live = _workers.Where(w => w.Alive).ToArray();
            if (live.Length == 0) return Result(JsonSerializer.SerializeToElement(new { error = "all workers lost", workers = WorkerStatus() }), true);
            var chosen = live[name == "spawn_bot" ? (Interlocked.Increment(ref _next) - 1) % live.Length : 0];
            var reply = await SafeCall(chosen, name, args, ct);
            if (name == "spawn_bot" && !reply.IsError && reply.Data.TryGetProperty("name", out _))
                lock (_gate)
                {
                    var row = JsonNode.Parse(reply.Data.GetRawText())!.AsObject(); row["status"] = "active";
                    _knownBots[chosen.Index] = (_knownBots.GetValueOrDefault(chosen.Index) ?? []).Append(JsonSerializer.SerializeToElement(row)).ToArray();
                }
            return Result(reply.Data, reply.IsError);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return Result(JsonSerializer.SerializeToElement(new { error = ex.Message, workers = WorkerStatus() }), true); }
        finally { if (mutating) _mutation.Release(); }
    }

    private async Task<CallToolResult> SpawnScenarioAsync(JsonElement args, CancellationToken ct)
    {
        long spawnEpoch = Interlocked.Read(ref _fleetEpoch);
        var scenario = PrepareDesired(args);
        // Explicit new operator work can start after a canceled/exhausted fleet;
        // no background retry remains armed by stop/clear.
        if (_workerFactory is not null && !_recovering && _workers.Any(w => !w.Alive))
        {
            bool restart;
            lock (_gate) restart = _fleetState == "stopped";
            if (restart)
            {
                for (int i = 0; i < _workers.Length; i++)
                    if (!_workers[i].Alive) { _workers[i].Dispose(); _workers[i] = _workerFactory(i); }
                using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
                startup.CancelAfter(TimeSpan.FromSeconds(35));
                await FanOut("__ping", EmptyArgs, startup.Token);
            }
        }
        // Preflight all original plans before spawning; retain each child's exact
        // slot counts so an exit during spawn becomes failed slots, never success.
        args = ScenarioArguments(scenario, replay: false);
        var plans = await FanOut("__plan", args, ct);
        if (plans.Where((p, i) => p.IsError && _workers[i].Alive).Any() || plans.All(p => p.IsError))
            return Result(JsonSerializer.SerializeToElement(new { failures = plans.Where(p => p.IsError).Select(p => p.Data), workers = WorkerStatus() }), true);
        var template = plans.First(p => !p.IsError).Data;
        for (int i = 0; i < plans.Length; i++)
            if (plans[i].IsError)
            {
                var totals = template.GetProperty("totals").EnumerateArray().ToArray();
                object Side(int sideIndex) => new { side = totals[sideIndex].GetProperty("side").GetInt16(),
                    requested = WorkerPartition.Split(totals[sideIndex].GetProperty("requested").GetInt32(), _workers.Length)[_workers[i].Index] };
                plans[i] = new(false, template.TryGetProperty("sides", out _)
                    ? JsonSerializer.SerializeToElement(new { sides = Enumerable.Range(0, totals.Length).Select(Side) })
                    : JsonSerializer.SerializeToElement(new { sideA = Side(0), sideB = Side(1) }));
            }
        if (!RegisterDesired(scenario, plans))
            return Result(JsonSerializer.SerializeToElement(new { canceled = true, fleet = FleetStatus() }));
        try
        {
            var held = await FanOut("__hold", JsonSerializer.SerializeToElement(true), ct);
            if (held.Where((r, i) => r.IsError && _workers[i].Alive).Any()) return Result(JsonSerializer.SerializeToElement(new { failures = held.Where(r => r.IsError).Select(r => r.Data), workers = WorkerStatus() }), true);
            var replies = await FanOut("spawn_scenario", args, ct);
            // Refresh inventories to catch disconnects during the other children's
            // slower spawns, and record bots for crash reporting between tool calls.
            // SW2 — late is not dead. The spawn tool call may still be finishing inside the
            // worker and the bots run at idle priority, so a living worker gets the same limit
            // as SW1's heartbeat to list its bots; the wait ends as soon as every worker has
            // answered. A worker whose process ended is lost at once, and a cancelled start
            // ends with the cancel.
            using var stateWait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stateWait.CancelAfter(_spawnAnswerLimit);
            var states = await Task.WhenAll(_workers.Select(async w =>
            {
                try { return await w.CallAsync("__state", EmptyArgs, stateWait.Token); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (OperationCanceledException)
                {
                    if (!w.Alive)
                        return new WorkerReply(true, JsonSerializer.SerializeToElement(new { worker = w.Index + 1, error = w.Failure ?? "worker lost at spawn completion" }));
                    return new WorkerReply(true, JsonSerializer.SerializeToElement(
                        new { worker = w.Index + 1, noAnswer = true, error = $"worker did not answer in {_spawnAnswerLimit.TotalSeconds:0.#} s" }));
                }
                catch (Exception ex) { return new WorkerReply(true, JsonSerializer.SerializeToElement(new { worker = w.Index + 1, error = ex.Message })); }
            }));
            if (Interlocked.Read(ref _fleetEpoch) != spawnEpoch)
                return Result(JsonSerializer.SerializeToElement(new { error = "fleet epoch ended during spawn", fleet = FleetStatus() }), true);
            for (int i = 0; i < states.Length; i++)
            {
                if (!states[i].IsError) lock (_gate)
                {
                    if (_fleetEpoch != spawnEpoch) continue;
                    var state = states[i].Data.Deserialize<WorkerState>()!;
                    Remember(_workers[i].Index, state.Bots);
                    foreach (var row in state.Fleet ?? [])
                    {
                        var slots = _desired.FirstOrDefault(s => s.Id == row.Scenario)?.Slots.GetValueOrDefault(_workers[i].Index);
                        if (slots?.ContainsKey(row.Key) == true) slots[row.Key] = row;
                    }
                }
                else if (replies[i].Data.TryGetProperty("grants", out var grants)) lock (_gate)
                {
                    var known = grants.EnumerateArray().Select(g => { var row = JsonNode.Parse(g.GetRawText())!.AsObject(); row["status"] = "active"; return JsonSerializer.SerializeToElement(row); });
                    _knownBots[_workers[i].Index] = (_knownBots.GetValueOrDefault(_workers[i].Index) ?? []).Concat(known).ToArray();
                }
            }
            var merged = SupervisorResults.MergeScenario(plans, replies, states, WorkerStatus());
            return Result(merged, SupervisorResults.SideRows(merged).Sum(s => s.GetProperty("spawned").GetInt32()) == 0);
        }
        finally
        {
            Interlocked.Decrement(ref _spawning);
            using var timeout = new CancellationTokenSource(2000);
            try { await FanOut("__hold", JsonSerializer.SerializeToElement(false), timeout.Token); }
            catch (OperationCanceledException) { }
        }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        lock (_gate) _recoveryCancel?.Cancel();
        foreach (var worker in _workers) worker.Dispose();
        try { _coordination.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        _stop.Dispose();
    }
}
