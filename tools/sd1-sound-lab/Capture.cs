using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Microsoft.Xna.Framework;

/// <summary>The real client plays the recording in real time; OpenAL Soft's own "wave" output writes what a sound card
/// would get, as 32-bit float, so that peaks above full scale are seen instead of clipped.</summary>
internal static class Capture
{
    public static int Run(string recording, string output, string[] plans)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        string raw = Path.Combine(output, "device.wav"), conf = Path.Combine(output, "alsoft.conf");
        File.WriteAllText(conf, $"[general]\ndrivers = wave\nchannels = stereo\nfrequency = 48000\nsample-type = float32\nstereo-mode = speakers\nhrtf = false\n[wave]\nfile = {raw}\n");
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
        string local = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
        if (Environment.GetEnvironmentVariable("ALSOFT_CONF") != conf)
        {
            // OpenAL reads the C environment, which .NET does not change; start again with it set.
            var again = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") again.ArgumentList.Add(typeof(Capture).Assembly.Location);
            foreach (string a in (string[])["capture", recording, output, .. plans]) again.ArgumentList.Add(a);
            again.Environment["ALSOFT_CONF"] = conf;
            again.Environment["ALSOFT_DRIVERS"] = "wave";
            // Nothing here may touch the real profile.
            again.Environment["XDG_CONFIG_HOME"] = Path.Combine(output, "config");
            again.Environment["ALLEGIANCE_PLAYER_SETTINGS"] = Path.Combine(output, "player.json");
            again.Environment["ALLEGIANCE_HUD_SETTINGS"] = Path.Combine(output, "hud.json");
            again.Environment["ALLEGIANCE_GRAPHICS_SETTINGS"] = Path.Combine(output, "graphics.json");
            using var child = Process.Start(again)!;
            child.WaitForExit();
            return child.ExitCode;
        }
        Directory.CreateDirectory(Path.Combine(output, "config"));
        new HudSettings { ControlHintSeen = true }.Save(Path.Combine(output, "hud.json"));
        new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "Pilot", Lobby = "http://127.0.0.1:1" }.Save();
        using var game = new Game1(new Game1.LaunchOptions { PlayerName = "Pilot", LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = 320, WindowHeight = 180 });
        game.Content.RootDirectory = content;
        var player = new Player(game, recording, output, raw, plans);
        game.Components.Add(player);
        game.Run();
        foreach (var (name, from, to, stats) in player.Done)
        {
            var (samples, rate) = Analyze.ReadWav(raw);
            int start = (int)(from / 8) * 2, end = Math.Min(samples.Length, (int)(to / 8) * 2);
            Analyze.WriteWav(Path.Combine(output, name + ".wav"), samples.AsSpan(start, end - start), rate);
            File.WriteAllLines(Path.Combine(output, name + ".counts.csv"), stats);
        }
        return player.Failed ? 1 : 0;
    }
}

internal sealed class Player(Game1 game, string recording, string output, string raw, string[] plans) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const double Settle = 4;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _plan = -1, _second, _frames;
    private double _start, _seconds, _until;
    private long _fromByte, _allocated;
    private string _name = "";
    private bool _measuring;
    private readonly List<string> _lines = [];
    private int[][] _last = [];
    public List<(string Name, long From, long To, string[] Counts)> Done { get; } = [];
    public bool Failed { get; private set; }

    private static object? Field(object on, string name) => typeof(Game1).GetField(name, Hidden)!.GetValue(on);
    private double At { get => (double)Field(game, "_rewatchMicroseconds")! / 1e6; set => typeof(Game1).GetField("_rewatchMicroseconds", Hidden)!.SetValue(game, value * 1e6); }
    private SoundManager Sound => (SoundManager)Field(game, "_sound")!;
    private int[][] Counts { get { var s = Sound.Stats; return [s.Asked, s.Started, s.Clipped, s.Cut, s.Resumed, s.Merged]; } }
    private static readonly string[] Names = ["asked", "started", "clipped", "cut", "resumed", "merged"];
    private long Bytes => new FileInfo(raw).Length - 44 - 56;   // the header is a few samples either way

    public override void Update(GameTime gameTime)
    {
        double now = _clock.Elapsed.TotalSeconds;
        if (now < 2) return;
        if (_plan < 0) { Next(); return; }
        if (Field(game, "_rewatch") is null) { Console.WriteLine("playback stopped"); Failed = true; game.Exit(); return; }
        _frames++;
        if (!_measuring)
        {
            if (now < _until) return;
            _measuring = true;
            if (Hid(Sound, "Mixer") is { } mixer) { mixer.GetType().GetMethod("ResetMeters")!.Invoke(mixer, null); _renderTicks = (long)Hid(mixer, "RenderTicks")!; }
            _fromByte = Bytes; _second = 0; _start = now; _frames = 0; _lines.Clear();
            _lines.Add("second,kind," + string.Join(',', Names) + ",audible,frames,kb");
            _last = Counts.Select(c => (int[])c.Clone()).ToArray();
            _allocated = GC.GetTotalAllocatedBytes();
            return;
        }
        if (now - _start < _second + 1) return;
        var counts = Counts;
        long allocated = GC.GetTotalAllocatedBytes();
        for (int k = 0; k < counts[0].Length; k++)
        {
            var d = counts.Select((c, i) => c[k] - _last[i][k]).ToArray();
            if (d.Any(x => x != 0)) _lines.Add($"{_second},{SoundCategories.Label((SoundCategory)k)},{string.Join(',', d)},{Sound.Stats.Audible},{_frames},{(allocated - _allocated) / 1024}");
        }
        _last = counts.Select(c => (int[])c.Clone()).ToArray();
        _allocated = allocated; _frames = 0;
        if (++_second < _seconds) return;
        Done.Add((_name, _fromByte, Bytes, _lines.ToArray()));
        Console.WriteLine($"captured {_name}, recording at {At:0.0} s{MixerLine()}");
        Next();
    }

    private static object? Hid(object on, string name) => on.GetType().GetProperty(name, Hidden)!.GetValue(on);
    private long _renderTicks;

    /// <summary>What the new mix's own thread did since the last line.</summary>
    private string MixerLine()
    {
        if (!Sound.NewMix || Hid(Sound, "Mixer") is not { } mixer) return "";
        long ticks = (long)Hid(mixer, "RenderTicks")!;
        double share = (ticks - _renderTicks) / (double)Stopwatch.Frequency / _seconds;
        double Db(string name) => 20 * Math.Log10((float)Hid(mixer, name)!);
        string line = string.Create(CultureInfo.InvariantCulture, $"; mixer thread {share * 100:0.0} % of one core, limiter at most {Db("LowestBattleGain"):0.0} dB (battle) {Db("LowestGain"):0.0} dB (all), underruns {Hid(Sound, "Underruns")}");
        return line;
    }

    private void Next()
    {
        if (++_plan >= plans.Length) { game.Exit(); return; }
        var part = plans[_plan].Split(':');
        (_name, double from, _seconds) = (part[0], double.Parse(part[1], CultureInfo.InvariantCulture), double.Parse(part[2], CultureInfo.InvariantCulture));
        if (typeof(SoundManager).GetProperty("NewMix") is { } mix) mix.SetValue(Sound, part[3] == "new");
        else if (part[3] == "new") throw new InvalidOperationException("this build has no new mix");
        if (Field(game, "_rewatch") is null || At > from - Settle)
        {
            if (Field(game, "_rewatch") is not null) typeof(Game1).GetMethod("StopRewatch", Hidden)!.Invoke(game, [""]);
            typeof(Game1).GetMethod("StartRewatch", Hidden)!.Invoke(game, [new MatchReplay(recording, "sound-lab")]);
        }
        var jump = Stopwatch.StartNew();
        At = Math.Max(0, from - Settle);
        _measuring = false;
        _until = _clock.Elapsed.TotalSeconds + Settle;
        Console.WriteLine($"{_name}: playing from {At:0} s ({jump.Elapsed.TotalSeconds:0.0} s)");
        _ = output;
    }
}
