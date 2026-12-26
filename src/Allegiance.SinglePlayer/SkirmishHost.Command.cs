using System.Text.Json;
using System.Text.Json.Serialization;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Allegiance.Tools.McpSpawner;
using Srv = Allegiance.Server.Server;

namespace Allegiance.SinglePlayer;

/// <summary>AC1 — who commands the player's side: the player or the side's bot commander. It begins with every battle as the menu says and
/// is stored nowhere: <see cref="Options"/>, from which the menu is remembered, never changes.</summary>
public sealed partial class SkirmishHost
{
    private readonly object _commandGate = new();
    private bool? _playerCommands;
    private DroneOrder[] _playerOrders = [];
    private int _commandAsked, _commandTold;
    private Task _commandTeller = Task.CompletedTask;

    /// <summary>The same battles as the AI pilot: offline, and without a result that counts for others.</summary>
    public bool AllowsAiCommander => AllowsAiPilot;

    /// <summary>The player has the seat; else the bot commander has it.</summary>
    public bool PlayerCommands { get { lock (_commandGate) return _playerCommands ?? MenuSaysPlayer; } }
    public bool MenuSaysPlayer => Options.Commander == SkirmishCommander.You;

    /// <summary>The bots know the newest answer.</summary>
    public bool CommandSettled { get { lock (_commandGate) return _commandTold == _commandAsked; } }

    /// <summary>The ship of the side's one bot commander, or null. The server is asked, because the game itself knows bots only by the names it
    /// shows. It never waits: while the simulation is at work the answer is null, and the next frame asks again.</summary>
    public short? BotCommanderShip(short side)
    {
        if (CommanderSource is { } source) return source(side);
        if (!Monitor.TryEnter(_simGate)) return null;
        try { return BotCommanderShip(_server, side); }
        finally { Monitor.Exit(_simGate); }
    }
    /// <summary>For tests without a server.</summary>
    internal Func<short, short?>? CommanderSource { private get; set; }

    internal static short? BotCommanderShip(Srv server, short side)
    {
        foreach (var live in server.Ships)
            if (live.Ship.SideId == side && IsBotCommander(live.Ship.Name, side)) return live.Ship.Id;
        return null;
    }
    internal static bool IsBotCommander(string? name, short side) => name?.StartsWith(BotManager.CommanderName(side), StringComparison.Ordinal) == true;

    /// <summary>Returns at once; the newest wish wins. The bots are told until they have answered.</summary>
    /// <param name="orders">When handing back: the player's last order to each ship.</param>
    public void SetPlayerCommands(bool player, IEnumerable<DroneOrder>? orders = null)
    {
        lock (_commandGate)
        {
            if (Volatile.Read(ref _disposed) != 0 || player == PlayerCommands) return;
            _playerCommands = player;
            _playerOrders = orders?.ToArray() ?? [];
            _commandAsked++;
            if (_commandTeller.IsCompleted) _commandTeller = Task.Run(TellBotsAsync);
        }
    }

    private async Task TellBotsAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            int asked;
            PlayerCommand command;
            lock (_commandGate)
            {
                if (_commandTold == _commandAsked) { _commandTeller = Task.CompletedTask; return; }
                asked = _commandAsked;
                command = new(_playerCommands!.Value, _playerOrders);
            }
            try
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                if (command.Orders is { Length: > 0 } orders) command = command with { Orders = OnSimulation(server => StandingOrders(server, orders)) };
                await TellBotsAsync(command, _stop.Token);
                lock (_commandGate) _commandTold = asked;
                Console.WriteLine($"[ai-commander] {(command.Player ? "the player commands" : "the AI commands")}: the bots know it after {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:F0} ms");
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
            {
                Console.Error.WriteLine("[ai-commander] the bots did not take the command change, trying again: " + ex.Message);
                try { await Task.Delay(1000, _stop.Token); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task TellBotsAsync(PlayerCommand command, CancellationToken ct)
    {
        if (_inProcessBots is { } bots) { await bots.SetPlayerCommandsAsync(command, ct); return; }
        long id = Interlocked.Increment(ref _request);
        var reply = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = reply;
        try
        {
            await _writes.WaitAsync(ct);
            try
            {
                await _driver!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new SkirmishCommandCommand(id, "command", command),
                    SkirmishCommandContext.Default.SkirmishCommandCommand).AsMemory(), ct);
                await _driver.StandardInput.FlushAsync(ct);
            }
            finally { _writes.Release(); }
            if (await reply.Task.WaitAsync(SkirmishBotsHost.AnswerLimit, ct) is { } error) throw new IOException(error);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    /// <summary>A build order holds while its builder heads for that rock or builds: not when the server refused it or it was replaced.</summary>
    private static DroneOrder[] StandingOrders(Srv server, DroneOrder[] orders)
    {
        var ships = server.Missions[0].Sectors.SelectMany(s => s.Models.OfType<Core.Sim.Ship>()).ToDictionary(s => s.Id);
        return orders.Where(o => ships.TryGetValue(o.Ship, out var ship)
            && (o.Command != OrderChange.CidBuild || ship.BuilderAsteroidTarget?.Data.AsteroidId == o.TargetId
                || ship.Sector?.BuildingEffects.Any(e => ReferenceEquals(e.Builder, ship)) == true)).ToArray();
    }

    /// <summary><see cref="_stop"/> is cancelled already.</summary>
    private void EndCommandMoves()
    {
        Task teller;
        lock (_commandGate) teller = _commandTeller;
        teller.GetAwaiter().GetResult();
    }
}

internal sealed record SkirmishCommandCommand(long Id, string Command, PlayerCommand Value);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SkirmishCommandCommand))]
internal sealed partial class SkirmishCommandContext : JsonSerializerContext;
