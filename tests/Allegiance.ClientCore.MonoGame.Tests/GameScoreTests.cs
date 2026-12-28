using Allegiance.ClientCore.MonoGame.Audio;
using Microsoft.Xna.Framework.Audio;

namespace Allegiance.ClientCore.MonoGame.Tests;

public class GameScoreTests
{
    private static void Run(ScoreMix mix, ScorePlace place, float seconds)
    {
        for (float t = 0; t < seconds; t += 1 / 60f) mix.Step(place, 1 / 60f);
    }

    [Theory]
    [InlineData(ScorePlace.Menu, 0)]
    [InlineData(ScorePlace.Hangar, 1)]
    [InlineData(ScorePlace.Patrol, 2)]
    [InlineData(ScorePlace.Battle, 3)]
    [InlineData(ScorePlace.None, -1)]
    public void One_track_is_left_after_a_change(ScorePlace place, int track)
    {
        var mix = new ScoreMix();
        Run(mix, place == ScorePlace.Menu ? ScorePlace.Hangar : ScorePlace.Menu, 6);
        Run(mix, place, 6);
        for (int i = 0; i < ScoreMix.Tracks.Length; i++) Assert.Equal(i == track ? 1 : 0, mix.Gain(i), 3);
    }

    [Fact]
    public void A_change_keeps_its_loudness_half_way()
    {
        var mix = new ScoreMix();
        Run(mix, ScorePlace.Patrol, 6);
        Run(mix, ScorePlace.Battle, .75f);
        Assert.Equal(1, mix.Gain(2) * mix.Gain(2) + mix.Gain(3) * mix.Gain(3), 1);
        Assert.InRange(mix.Gain(3), .6f, .8f);
    }

    [Fact]
    public void The_battle_goes_on_for_a_while_after_the_last_enemy()
    {
        var mix = new ScoreMix();
        Assert.Equal(ScorePlace.Patrol, mix.Flight(false, 10));
        Assert.Equal(ScorePlace.Battle, mix.Flight(true, 11));
        Assert.Equal(ScorePlace.Battle, mix.Flight(false, 11 + ScoreMix.CalmAfterSeconds - .1));
        Assert.Equal(ScorePlace.Patrol, mix.Flight(false, 11 + ScoreMix.CalmAfterSeconds));
        mix.Flight(true, 40);
        mix.Step(ScorePlace.Hangar, .1f);   // docked: the next flight starts calm
        Assert.Equal(ScorePlace.Patrol, mix.Flight(false, 41));
    }

    [Fact]
    public void Missing_and_broken_files_are_silent()
    {
        string folder = Directory.CreateTempSubdirectory("score").FullName;
        try
        {
            Assert.Null(GameScore.Open(folder, _ => throw new InvalidOperationException()));
            File.WriteAllText(Path.Combine(folder, "menu.ogg"), "not a sound");
            using var score = GameScore.Open(folder, _ => throw new InvalidOperationException())!;
            for (int i = 0; i < 40; i++) { score.Update(i < 20 ? ScorePlace.Menu : ScorePlace.Battle, 1, .1f); Thread.Sleep(5); }
            Assert.All(ScoreMix.Tracks, t => Assert.Equal(SoundState.Stopped, score.State(t)));
        }
        finally { Directory.Delete(folder, true); }
    }

    private static string Track(string folder, ScorePlace place) => Path.Combine(folder, place.ToString().ToLowerInvariant() + ".ogg");

    /// <summary>One case per track: decoding all four in one test went over the 10 s limit on GitHub's machines.</summary>
    [Theory]
    [InlineData(ScorePlace.Menu)] [InlineData(ScorePlace.Hangar)] [InlineData(ScorePlace.Patrol)] [InlineData(ScorePlace.Battle)]
    public void Every_track_that_comes_with_the_game_can_be_played(ScorePlace place)
    {
        Assert.Equal(4, ScoreMix.Tracks.Count());
        Assert.Contains(place, ScoreMix.Tracks);
        Assert.True(TrainingVoicePcm.Read(Track(Path.Combine(AppContext.BaseDirectory, "Content", "Music"), place)).Data.Length > 1_000_000);
    }

    [Fact]
    public void The_game_comes_with_all_four_tracks_and_the_players_own_win()
    {
        string player = Directory.CreateTempSubdirectory("score").FullName;
        try
        {
            string shipped = GameScore.FolderFor(player, AppContext.BaseDirectory);
            var length = ScoreMix.Tracks.ToDictionary(t => t, t => { using var ogg = new NVorbis.VorbisReader(Track(shipped, t)); return ogg.TotalSamples; });
            Assert.Equal(length[ScorePlace.Patrol], length[ScorePlace.Battle]);   // they run in step
            string own = Directory.CreateDirectory(Path.Combine(player, "music")).FullName;
            Assert.Equal(shipped, GameScore.FolderFor(player, AppContext.BaseDirectory));   // empty
            File.WriteAllText(Path.Combine(own, "menu.ogg"), "");
            Assert.Equal(own, GameScore.FolderFor(player, AppContext.BaseDirectory));
        }
        finally { Directory.Delete(player, true); }
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, false)]
    public void Online_matches_have_music_only_on_request_and_training_never(bool skirmish, bool training, bool online, bool music) =>
        Assert.Equal(music, ScoreMix.InMatch(skirmish, training, online));

    [Fact]
    public void Online_music_is_off_until_the_player_turns_it_on()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("score").FullName, "player.json");
        try
        {
            Assert.False(new IntroPreferences().OnlineMusic);
            File.WriteAllText(file, "{}");   // a profile from before
            var prefs = IntroPreferences.Load(file);
            Assert.True(prefs.Music);
            Assert.False(prefs.OnlineMusic);
            prefs.OnlineMusic = true;
            prefs.Save(file);
            Assert.True(IntroPreferences.Load(file).OnlineMusic);
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }
    }

    [Fact]
    public void Bot_chatter_is_on_until_the_player_turns_it_off()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("chatter").FullName, "player.json");
        try
        {
            File.WriteAllText(file, "{}");
            var prefs = IntroPreferences.Load(file);
            Assert.True(prefs.BotChatter);
            prefs.BotChatter = false;
            prefs.Save(file);
            Assert.False(IntroPreferences.Load(file).BotChatter);
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, false, 0, VoiceCaptionsOn: false, Volumes: SoundVolumes.Default, NewSoundMix: true, OnlineMusicOn: false, BotChatterOn: true, NewEffectsOn: true);
        var menu = new OptionsMenuModel { Row0 = 1 };
        menu.Activate(state);
        var rows = menu.Rows(state);
        Assert.Contains(rows, r => r.Label == "Bot Chatter: on");
        Assert.Contains(rows, r => r.Label == "New Effects and Backgrounds: on");
        Assert.Equal(OptionsMenuModel.OptionsCommand.ToggleBotChatter, menu.CommandForHotkey('B', state));
        Assert.Equal(rows.Count, rows.Select(r => r.Hotkey).Distinct().Count());
    }

    [Fact]
    public void The_online_switch_is_right_below_the_switch_for_all_music()
    {
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, false, 0, VoiceCaptionsOn: false, Volumes: SoundVolumes.Default, NewSoundMix: true);
        var menu = new OptionsMenuModel { Row0 = 1 };
        menu.Activate(state);
        Assert.DoesNotContain(menu.Rows(state), r => r.Command == OptionsMenuModel.OptionsCommand.ToggleOnlineMusic);
        var rows = menu.Rows(state with { OnlineMusicOn = false });
        Assert.Equal(("Music: on", "Music in Online Matches: off"), (rows[0].Label, rows[1].Label));
        Assert.Equal("Music in Online Matches: on", menu.Rows(state with { OnlineMusicOn = true })[1].Label);
        Assert.Equal(OptionsMenuModel.OptionsCommand.ToggleOnlineMusic, menu.CommandForHotkey('O', state with { OnlineMusicOn = false }));
        Assert.Equal(rows.Count, rows.Select(r => r.Hotkey).Distinct().Count());
    }

    [Fact]
    public void The_switch_and_the_level_are_restored_and_reported()
    {
        using var music = new Music(null!, new AudioDevice(initialize: () => { }));
        int changes = 0;
        music.Restore(true, .5f);
        music.Changed = () => changes++;
        Assert.True(music.Enabled);
        Assert.Equal(.5f, music.Volume);
        music.VolumeUp();
        music.VolumeDown();
        music.Toggle();
        Assert.False(music.Enabled);
        Assert.Equal(3, changes);
    }
}
