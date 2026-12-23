using System.Reflection;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.State;
using Allegiance.Core.Audio;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;

// MA-016 — every way a voice line starts, through the real SoundManager and the
// shipped recordings (OpenAL's null driver plays them in real time):
//
//   hud2-proof --caption-sources <client Content directory>
static class CaptionSourceProof
{
    private sealed class Heard : IVoiceLineListener
    {
        public readonly List<(string What, long Id, string Stem, string? Speaker)> Log = [];
        public void LineStarted(long id, string stem, string? speaker) => Log.Add(("start", id, stem, speaker));
        public void LineEnded(long id) => Log.Add(("end", id, "", null));
        public void LineCut(long id) => Log.Add(("cut", id, "", null));
        public string[] Starts => Log.Where(l => l.What == "start").Select(l => l.Stem).ToArray();
    }

    public static int Run(string contentDirectory)
    {
        int errors = 0;
        // A manager disposes the recordings it loaded, so each case has its own content.
        ContentManager Content() => new(new GameServiceContainer(), Path.GetFullPath(contentDirectory));
        void Case(string name, Action<SoundManager, Heard> act, params string[] expected)
        {
            using var content = Content();
            using var sound = new SoundManager(content);
            sound.Load();
            if (!sound.IsLoaded) { Console.WriteLine("SOURCES_NO_AUDIO_DEVICE"); Environment.Exit(3); }
            var heard = new Heard();
            sound.LineListener = heard;
            act(sound, heard);
            sound.UpdateAudioFrame(.016f);
            bool ok = heard.Starts.SequenceEqual(expected);
            if (!ok) errors++;
            Console.WriteLine($"{(ok ? "SOURCE_OK" : "SOURCE_FAIL")} {name}: {string.Join(", ", heard.Starts)}");
        }
        void Check(string name, bool ok) { if (!ok) errors++; Console.WriteLine($"{(ok ? "SOURCE_OK" : "SOURCE_FAIL")} {name}"); }
        static NativeVoiceCue Cue(string stem) => NativeVoiceCatalog.Definitions.Values.First(c => c.Stem == stem);
        static short Id(string stem) => NativeSoundCatalog.IdOf(Cue(stem).Name);

        // The ways a line starts.
        Case("quick chat", (s, h) =>
        {
            s.PlayVoice(Cue("vo_player_needhelp") with { Speaker = "Longflight" });
            Check("nothing is reported before the budget admits the line", h.Log.Count == 0);
            s.UpdateAudioFrame(.016f);
            Check("the sender comes along", h.Log is [(_, _, _, "Longflight")]);
        }, "vo_player_needhelp");
        Case("file name", (s, _) => s.PlayVoice("vo_player_foundenemybase"), "vo_player_foundenemybase");
        Case("native sound id", (s, _) => s.StartSoundId(Id("vo_player_attackbase")), "vo_player_attackbase");
        Case("own-ship warning", (s, _) => s.PlayHullLow(), "vo_sal_hullcritical");
        Case("station event", (s, _) => s.PlayStationEvent(new(ClientSoundEventKind.StationDestroyed, 1, 42),
            new Dictionary<short, Allegiance.Core.DataStationTypeIGC> { [42] = default(Allegiance.Core.DataStationTypeIGC) with { DestroyedSound = 861 } }),
            "vo_destroy_outpost");
        Case("match timer", (s, _) => s.PlayCountdownMilestone("vo_time_1min"), "vo_time_1min");
        Case("training slide", (s, h) =>
        {
            using var slide = s.PlaySlideSound("vo_miner_report4duty");
            Check("a slide speaks as Training", h.Log is [(_, _, _, VoiceCaptions.Training)]);
        }, "vo_miner_report4duty");
        Case("sound effects are not lines", (s, _) => { s.PlayPayday(); s.PlayError(); });

        // The ways it does not.
        Case("muted", (s, _) => { s.MasterVolume = 0; s.PlayVoice("vo_player_needhelp"); s.PlayHullLow(); });
        Case("voice volume at zero", (s, _) => { s.SetCategoryVolume(SoundCategory.Warning, 0); s.PlayVoice("vo_player_needhelp"); });
        Case("dropped by the voice budget", (s, _) => { Budget(s, new(0, 0)); s.PlayVoice("vo_player_needhelp"); });
        Case("refused while the same line plays", (s, _) => { s.PlayVoice("vo_player_needhelp"); s.UpdateAudioFrame(.016f); s.PlayVoice("vo_player_needhelp"); },
            "vo_player_needhelp");
        Case("waiting for its turn", (s, _) => { s.PlayVoice("vo_player_needhelp"); s.PlayVoice("vo_player_attackbase"); }, "vo_player_needhelp");

        // How it stops.
        Case("dropped halfway", (s, h) =>
        {
            s.PlayVoice("vo_player_needhelp");
            s.UpdateAudioFrame(.016f);
            Budget(s, new(0, 0));
            s.UpdateAudioFrame(.016f);
            Check("a line dropped halfway is cut", h.Log.Select(l => l.What).SequenceEqual(["start", "cut"]));
        }, "vo_player_needhelp");
        Case("played out", (s, h) =>
        {
            s.PlayVoice("vo_player_needhelp");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 10 && !h.Log.Any(l => l.What == "end")) { Thread.Sleep(15); s.UpdateAudioFrame(.016f); }
            Check("a line played to its end is ended", h.Log.Select(l => l.What).SequenceEqual(["start", "end"]));
        }, "vo_player_needhelp");
        Console.WriteLine($"SOURCES_DONE errors={errors}");
        return errors;
    }

    private static void Budget(SoundManager sound, VoiceBudgetConfig budget) =>
        typeof(SoundManager).GetField("_voiceBudgetCfg", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(sound, budget);
}
