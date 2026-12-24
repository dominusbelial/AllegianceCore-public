using System.Globalization;
using Allegiance.Core.Model;
using Allegiance.Core.Profiling;
using Allegiance.Core.Recording;
using Allegiance.Core.Sim;

namespace Allegiance.Server;

/// <summary>SB1 — the battle log: opens one file per match, feeds it after every tick and closes it.</summary>
public sealed partial class Server
{
    /// <summary>The folder a bare <c>1</c>/<c>true</c> switch writes to, in the working directory.</summary>
    internal const string DefaultBattleLogFolder = "battle-logs";

    /// <summary>Null unless <c>battleLog</c> is on.</summary>
    private string? _battleLogFolder;
    private long _battleLogBytes;
    private readonly List<BattleRecorder> _battles = [];
    private readonly List<BattleLogWriter> _closingBattleLogs = [];

    /// <summary>SB1 test seam — opens the stream instead of a file in the folder.</summary>
    internal Func<string, Stream>? BattleLogStream { get; set; }

    /// <summary>SB1 test seam — the battles being recorded.</summary>
    internal IReadOnlyList<BattleRecorder> TestBattles => _battles;

    /// <summary>The config block first, then <c>ALLEGIANCE_BATTLE_LOG</c>: <c>1</c>/<c>true</c>/<c>on</c> turns it on with
    /// the folder of the config or the default, <c>0</c>/<c>false</c>/<c>off</c> turns it off, any other text is the
    /// folder. Blank is no answer (an unset compose variable). Null means off.</summary>
    internal static string? ResolveBattleLogFolder(BattleLogConfig? config, string? environment)
    {
        string folder = string.IsNullOrWhiteSpace(config?.Folder) ? DefaultBattleLogFolder : config.Folder;
        return environment?.Trim().ToLowerInvariant() switch
        {
            null or "" => config?.Enabled == true ? folder : null,
            "0" or "false" or "off" => null,
            "1" or "true" or "on" => folder,
            _ => environment.Trim(),
        };
    }

    private void OpenBattleLog()
    {
        _battleLogFolder = ResolveBattleLogFolder(_config.BattleLog, Environment.GetEnvironmentVariable("ALLEGIANCE_BATTLE_LOG"));
        if (_battleLogFolder is null) return;
        int megabytes = Math.Max(1, _config.BattleLog?.MaxFileMegabytes ?? new BattleLogConfig().MaxFileMegabytes);
        _battleLogBytes = megabytes * 1024L * 1024L;
        Console.WriteLine($"[boot] battle log = on -> folder '{_battleLogFolder}', one file per match, at most {megabytes} MB each (SB1)");
    }

    /// <summary>After the tick is complete. One null test when the option is off.</summary>
    private void RecordBattles()
    {
        if (_battleLogFolder is null) return;
        using var scope = TickProfiler.Enter("step:battleLog");
        try
        {
            for (int i = _battles.Count - 1; i >= 0; i--)
            {
                var battle = _battles[i];
                if (battle.Writer.Stopped || battle.Mission.Stage != MissionStage.Started || !_missions!.Contains(battle.Mission))
                    CloseBattle(battle, null);
            }
            foreach (var mission in _missions!)
            {
                if (mission.Stage != MissionStage.Started) continue;
                if (mission.Battle is null) OpenBattle(mission);
                (mission.Battle as BattleRecorder)?.EndTick((uint)TickIndex, _timeScale);
            }
        }
        catch (Exception e)
        {
            // Whatever goes wrong here, the match goes on without its log.
            Console.WriteLine($"[battle-log] stopped for good: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
            _battleLogFolder = null;
            foreach (var battle in _battles.ToArray()) CloseBattle(battle, null);
        }
    }

    private void OpenBattle(Mission mission)
    {
        var started = DateTime.UtcNow;
        int game = _missions!.IndexOf(mission) + 1;
        string name = string.Create(CultureInfo.InvariantCulture, $"battle-{started:yyyyMMdd-HHmmss}-game{game}"), folder = _battleLogFolder!;
        var head = new BattleLogMap
        {
            StartedUtc = started.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Map = MissionMapLabel(mission, ""),
            Core = Path.GetFileNameWithoutExtension(_config.StaticCore) ?? "",
            Server = PoolSizingProfileStore.CurrentVersion,
            FirstTick = (uint)TickIndex,
        };
        var stream = BattleLogStream;
        var battle = new BattleRecorder(mission, map => new BattleLogWriter(
            () => stream is null ? CreateBattleFile(folder, name) : stream(name), map, _battleLogBytes, Console.WriteLine,
            expectedPoses: mission.GetShips().Count + 128), head, () => _simNow);
        mission.Battle = battle;
        _battles.Add(battle);
    }

    private static FileStream CreateBattleFile(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        for (int n = 1; ; n++)
        {
            string path = Path.Combine(folder, name + (n == 1 ? "" : $"-{n}") + BattleLogFormat.Extension);
            if (File.Exists(path)) continue;
            var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete, bufferSize: 0);
            Console.WriteLine($"[battle-log] recording to '{path}'");
            return file;
        }
    }

    /// <summary>Never waits for the disk; <see cref="ShutdownBattleLogs"/> does.</summary>
    private void CloseBattle(BattleRecorder battle, short? winner)
    {
        battle.Finish(winner);
        if (ReferenceEquals(battle.Mission.Battle, battle)) battle.Mission.Battle = battle.Writer.Stopped ? StoppedBattle.Instance : null;
        _battles.Remove(battle);
        _closingBattleLogs.RemoveAll(w => w.Stopped);
        _closingBattleLogs.Add(battle.Writer);
    }

    private static BattleRecorder? BattleIn(Sector sector) => sector.Mission?.Battle as BattleRecorder;

    private void EndBattle(Mission mission, short? winner)
    {
        if (mission.Battle is BattleRecorder battle) CloseBattle(battle, winner);
    }

    private void ShutdownBattleLogs()
    {
        foreach (var battle in _battles.ToArray()) CloseBattle(battle, null);
        long until = Environment.TickCount64 + 10_000;
        foreach (var writer in _closingBattleLogs) writer.Wait((int)Math.Max(0, until - Environment.TickCount64));
        _closingBattleLogs.Clear();
    }

    /// <summary>Stands in for a log that ended early, so the same match does not start a second file.</summary>
    private sealed class StoppedBattle : IBattleObserver
    {
        internal static readonly StoppedBattle Instance = new();
        public void ModelAdded(Sector sector, Core.Sim.Model model) { }
        public void ModelRemoved(Sector sector, Core.Sim.Model model) { }
        public void Contact(object ordnance, object target, Core.Collision.Vector3 point, double time) { }
        public void ContactOver() { }
    }
}
