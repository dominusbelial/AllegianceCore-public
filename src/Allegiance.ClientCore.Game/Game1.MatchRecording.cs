using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-039 — "Record my matches": when a recorder is attached, when it is finished, and the sign.</summary>
public sealed partial class Game1
{
    private MatchRecorder? _matchRecorder;
    private ConnectionSession? _recordedSession;
    private readonly MatchRecordingSign _recordingSign = new();

    /// <summary>Desktop only (browser and Quest are out of MA-039's scope).</summary>
    private bool MatchRecordingAvailable => !_offlinePanel && !OperatingSystem.IsAndroid() && HostPlatform.HasThreads;

    /// <summary>The folder beside player.json, so an isolated profile has its own recordings.</summary>
    internal static string RecordingsFolder(string settingsPath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "recordings");

    private MatchRecordingLibrary RecordingLibrary => new(RecordingsFolder(_playerPrefsPath ?? IntroPreferences.FilePath));

    /// <summary>Attach a recorder to the session that is about to join. Off, or in training, a benchmark or a
    /// calibration, this creates nothing at all.</summary>
    private void StartMatchRecording(bool training, string host, string? password, string? mapName)
    {
        FinishMatchRecording();
        if (training || _trainingSession is not null || _benchmark is not null || _calibration is not null || !MatchRecordingAvailable) return;
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        // FS1 — the final shot is played from a recording. Without "Record my matches" it is a file that goes with the game.
        _recorderIsForFinalShot = !prefs.RecordMatches;
        if (_recorderIsForFinalShot && !FinalShotOn) return;
        _skirmish?.KeepFinalTape(FinalShotOn);
        var session = _session;
        _matchRecorder = new(new()
        {
            Library = _recorderIsForFinalShot ? new(FinalShotFolder) : RecordingLibrary,
            LimitBytes = (_recorderIsForFinalShot ? 512 : prefs.RecordingLimitMb) * 1024L * 1024L, GameVersion = InstalledClientVersion,
            Side = () => session.World.MySideId, Core = () => session.World.MissionCore, MapName = mapName is null ? null : Path.GetFileNameWithoutExtension(mapName),
            // RM1 — what the server tells about the map after the join (MISSIONDEF's mission parameters, kept
            // on the client's mission) names a recording whose join knew no map.
            Map = () => session.World.Mission?.Params?.SzCustomMapFile,
            Secrets = [host, password, _connectListingTarget?.Address],
        });
        session.Recording = _matchRecorder;
        _recordedSession = session;
        Console.WriteLine(_recorderIsForFinalShot ? "[final-shot] ready for the end of the match" : "[recording] my matches are recorded in this session");
    }

    /// <summary>Per frame: end the file when its connection has ended, and update the sign.</summary>
    private void UpdateMatchRecording()
    {
        if (_matchRecorder is not { } recorder) return;
        if (_recordedSession is not { } session || session != _session || session.IsDisposed || session.Lost)
        {
            FinishMatchRecording();
            return;
        }
        if (!_recorderIsForFinalShot) _recordingSign.Update(recorder.State, recorder.DeletedForRoom, _nowSeconds);
    }

    private void FinishMatchRecording(bool wait = false)
    {
        if (_matchRecorder is not { } recorder) return;
        bool lost = _recordedSession?.Lost == true;
        if (_recordedSession is { } session && session.Recording == recorder) session.Recording = null;
        recorder.Finish(lost ? MatchResult.Disconnected : MatchResult.Left);
        if (wait) recorder.Dispose();
        _matchRecorder = null;
        _recordedSession = null;
        _recordingSign.Clear();
    }

    /// <summary>The sign, over flight, hangar and ready screen alike; hidden with the rest of the HUD.</summary>
    private void DrawRecordingSign()
    {
        if (_recordingSign.Current is not { } sign || _hudHidden || _hideHud
            || _state is not (ClientState.Flying or ClientState.ReadyCheck or ClientState.SideSelect)) return;
        var renderer = _hudSettings.Style == HudStyle.Modern && _modernHudRenderer is { } modern ? modern : _hudRenderer;
        renderer.DrawRecordingSign(sign.Text, sign.Recording, GraphicsDevice.Viewport);
    }

    private void ToggleRecordMatches()
    {
        EnsureOptionsPrefs();
        _optionsPrefs.RecordMatches = !_optionsPrefs.RecordMatches;
        _optionsPrefs.Save(_playerPrefsPath);
        Console.WriteLine($"[intro] game options: record my matches -> {(_optionsPrefs.RecordMatches ? "on" : "off")}");
    }

    private void CycleRecordingLimit()
    {
        EnsureOptionsPrefs();
        var sizes = IntroPreferences.RecordingLimits;
        _optionsPrefs.RecordingLimitMb = sizes[(Array.IndexOf(sizes, _optionsPrefs.RecordingLimitMb) + 1) % sizes.Length];
        _optionsPrefs.Save(_playerPrefsPath);
    }
}
