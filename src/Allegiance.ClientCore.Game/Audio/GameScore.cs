using Microsoft.Xna.Framework.Audio;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>GM1 — where the player is, as far as the music is concerned.</summary>
public enum ScorePlace { None, Menu, Hangar, Patrol, Battle }

/// <summary>GM1 — which track plays how loud. No audio in here. Patrol and battle have the same length and harmony and
/// run together from the same moment, so a fight fades from one to the other on the beat.</summary>
public sealed class ScoreMix
{
    public static readonly ScorePlace[] Tracks = [ScorePlace.Menu, ScorePlace.Hangar, ScorePlace.Patrol, ScorePlace.Battle];
    /// <summary>An enemy ship nearer than this starts the battle music.</summary>
    public const float BattleDistance = 2500;
    /// <summary>The battle music stays this long after the last enemy or hit, so it does not go back and forth.</summary>
    public const double CalmAfterSeconds = 12;
    private const float IntoBattleSeconds = 1.5f, OutOfBattleSeconds = 5, OtherSeconds = 2;

    private readonly float[] _gain = new float[Tracks.Length];
    private double _calmAt = double.NegativeInfinity;

    /// <summary>GM3 — a skirmish always has music, an online match when the player turned it on, training never.</summary>
    public static bool InMatch(bool skirmish, bool training, bool onlineMusic) => skirmish || (onlineMusic && !training);

    /// <summary>0..1, equal power across a change.</summary>
    public float Gain(int track) => MathF.Sin(_gain[track] * MathF.PI / 2);

    /// <summary>Flight with an enemy near or a fresh hit is a battle.</summary>
    public ScorePlace Flight(bool threatened, double now)
    {
        if (threatened) _calmAt = now + CalmAfterSeconds;
        return now < _calmAt ? ScorePlace.Battle : ScorePlace.Patrol;
    }

    public void Step(ScorePlace place, float seconds)
    {
        if (place is not (ScorePlace.Patrol or ScorePlace.Battle)) _calmAt = double.NegativeInfinity;
        float fade = place == ScorePlace.Battle ? IntoBattleSeconds : place == ScorePlace.Patrol && _gain[3] > 0 ? OutOfBattleSeconds : OtherSeconds;
        for (int i = 0; i < _gain.Length; i++)
            _gain[i] = Math.Clamp(_gain[i] + (Tracks[i] == place ? seconds : -seconds) / fade, 0, 1);
    }
}

/// <summary>GM1 — the port's own music: <c>menu.ogg</c>, <c>hangar.ogg</c>, <c>patrol.ogg</c> and <c>battle.ogg</c> from one
/// folder. Read in the background. A missing or broken file is silent.</summary>
internal sealed class GameScore : IDisposable
{
    private sealed class Track(string? file)
    {
        public string? File = file;   // until it is asked for
        public Task<SoundPcm>? Read;
        public SoundEffect? Effect;
        public AudioVoice? Voice;
    }

    private readonly ScoreMix _mix = new();
    private readonly Track[] _tracks;
    private readonly Func<SoundEffect, AudioVoice> _voice;
    private Func<SoundPcm, AudioVoice?>? _mixed;   // BR1
    private ScorePlace _place;
    private bool _failed;

    /// <summary>The player's own tracks in the <c>music</c> folder beside <c>player.json</c>, else the ones that come with the game.</summary>
    public static string DefaultFolder => Environment.GetEnvironmentVariable("ALLEGIANCE_MUSIC_PATH") is { Length: > 0 } path ? path
        : FolderFor(Path.GetDirectoryName(Path.GetFullPath(IntroPreferences.FilePath))!, AppContext.BaseDirectory);

    /// <summary>All tracks come from one folder: patrol and battle have to fit each other.</summary>
    internal static string FolderFor(string player, string game)
    {
        string own = Path.Combine(player, "music");
        return Files(own).Any(File.Exists) ? own : Path.Combine(game, "Content", "Music");
    }

    private static string[] Files(string folder) => [.. ScoreMix.Tracks.Select(t => Path.Combine(folder, t.ToString().ToLowerInvariant() + ".ogg"))];

    /// <summary>Null when the folder has none of the tracks.</summary>
    public static GameScore? Open(string folder, Func<SoundEffect, AudioVoice> voice, Func<SoundPcm, AudioVoice?>? mixed = null)
    {
        var files = Files(folder);
        return files.Any(File.Exists) ? new GameScore(files, voice) { _mixed = mixed } : null;
    }

    private GameScore(string[] files, Func<SoundEffect, AudioVoice> voice)
    {
        _voice = voice;
        _tracks = files.Select(f => new Track(File.Exists(f) ? f : null)).ToArray();
        if (!ContentFiles.ComesInPacks) foreach (var track in _tracks) Start(track);
    }

    /// <summary>Reads an Ogg file without holding up the frame, where that needs more than a thread of the pool.</summary>
    internal static Func<string, Task<SoundPcm>>? DecodeMusic { get; set; }

    private static void Start(Track track)
    {
        if (track.File is not { } file) return;
        track.File = null;
        track.Read = DecodeMusic is { } decode ? decode(file) : Task.Run(() => TrainingVoicePcm.Read(file));
    }

    public ScorePlace Flight(bool threatened, double now) => _mix.Flight(threatened, now);
    internal SoundState State(ScorePlace place) => _tracks[Array.IndexOf(ScoreMix.Tracks, place)].Voice?.State ?? SoundState.Stopped;

    public void Update(ScorePlace place, float volume, float seconds)
    {
        for (int i = 0; i < _tracks.Length; i++) Finish(_tracks[i], ScoreMix.Tracks[i]);
        if (place != _place) Console.WriteLine($"[music] {_place} -> {place}");
        _place = place;
        // Only a page still has tracks that nobody asked for: it fetches a track for the place that plays it.
        if (place is ScorePlace.Patrol or ScorePlace.Battle) { Start(_tracks[2]); Start(_tracks[3]); }
        else if (place != ScorePlace.None) Start(_tracks[Array.IndexOf(ScoreMix.Tracks, place)]);
        _mix.Step(place, seconds);
        Play(0, volume, _mix.Gain(0) > 0);
        Play(1, volume, _mix.Gain(1) > 0);
        // Both or neither, and not before both are read: that is what keeps them together.
        bool flying = _mix.Gain(2) > 0 || _mix.Gain(3) > 0;
        if (flying && (_tracks[2].Read ?? _tracks[3].Read) is not null) return;
        Play(2, volume, flying);
        Play(3, volume, flying);
    }

    private void Play(int i, float volume, bool on)
    {
        if (_tracks[i].Voice is not { } voice) return;
        try
        {
            if (on) voice.Volume = Math.Clamp(volume * _mix.Gain(i), 0, 1);
            if (on && voice.State != SoundState.Playing) voice.Play();
            else if (!on && voice.State != SoundState.Stopped) voice.Stop();
        }
        catch (Exception e)   // music never stops the game
        {
            if (!_failed) Console.WriteLine($"[music] {ScoreMix.Tracks[i]} does not play: {e.Message}");
            _failed = true;
        }
    }

    private void Finish(Track track, ScorePlace name)
    {
        if (track.Read is not { IsCompleted: true } read) return;
        track.Read = null;
        try
        {
            var pcm = read.GetAwaiter().GetResult();
            if ((track.Voice = _mixed?.Invoke(pcm)) is not null) return;
            track.Effect = new SoundEffect(pcm.Data, pcm.SampleRate, (AudioChannels)pcm.Channels);
            track.Voice = _voice(track.Effect);
        }
        catch (Exception e) { Console.WriteLine($"[music] {name} cannot be played: {e.Message}"); }
    }

    public void Dispose()
    {
        foreach (var track in _tracks)
        {
            try { track.Voice?.Dispose(); track.Effect?.Dispose(); }
            catch (Exception) { /* the device may be gone already */ }
        }
    }
}
