// MA038 — the blind clips. The real game client plays the same flight twice in a real window, once with the flag off and
// once with it on, and every frame of its picture goes into a clip. Nothing in the picture or the file name says which is
// which; that is only in the key file.
//
//   DISPLAY=:N ma038-delay-comparison clips <dir> --ffmpeg <program with VP9> [--size 1280x720] [--seconds 8]
//        [--crf 54] [--style Classic|Modern] [--parallel 3] [--pairs 6] [--check] [--look]
//
// --look takes 0, 60 and 200 ms with two and six ships instead (SC1).
// --check also keeps pictures and drawn positions, and compares the positions with the ones the lab measures.
// Writes <dir>/pair-N-A.webm and pair-N-B.webm, and <dir>/key/KEY.csv.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MA038DelayComparison;

public static class Clips
{
    private const string Version = "ma038";
    private static readonly (Setting Setting, int Ships, int Seed)[] Scenes =
    [
        (new(0.060, 0.00, 0.020, Transport.Tcp), 2, 3851), (new(0.060, 0.01, 0.020, Transport.Tcp), 6, 3852),
        (new(0.120, 0.01, 0.020, Transport.Tcp), 2, 3853), (new(0.120, 0.00, 0.020, Transport.Tcp), 6, 3854),
        (new(0.200, 0.05, 0.020, Transport.Tcp), 2, 3855), (new(0.200, 0.01, 0.020, Transport.Tcp), 6, 3856),
    ];

    private static readonly (Setting Setting, int Ships, int Seed)[] Look =
        [.. from delay in new[] { 0.0, 0.060, 0.200 } from ships in new[] { 2, 6 } select (new Setting(delay, 0, 0.020, Transport.Tcp), ships, 3860 + ships)];

    private static string Option(string[] args, string name, string fallback) => Array.IndexOf(args, name) is >= 0 and var i ? args[i + 1] : fallback;

    public static int Make(string[] args)
    {
        string output = Path.GetFullPath(args[1]), key = Path.Combine(output, "key");
        double seconds = double.Parse(Option(args, "--seconds", "8"));
        string work = Directory.CreateTempSubdirectory("ma038-").FullName;
        Directory.CreateDirectory(key);
        try
        {
            var rows = new List<string> { "pair,clipWithTheFlagOn,delayOneWayMs,lossPercent,jitterMs,ships,transport,flightSeed" };
            var jobs = new List<string[]>();
            var tapes = new List<(FlightTape Tape, Setting Setting)>();
            var scenes = (args.Contains("--look") ? Look : Scenes).Take(int.Parse(Option(args, "--pairs", "6"))).ToArray();
            RandomNumberGenerator.Shuffle(scenes.AsSpan());
            // Half of the pairs have the flag on in A: a coin for each pair can fall the same way every time.
            var aOn = scenes.Select((_, i) => i % 2 == 0).ToArray();
            RandomNumberGenerator.Shuffle(aOn.AsSpan());
            var screen = Console.Out;
            for (int i = 0; i < scenes.Length; i++)
            {
                var (setting, ships, seed) = scenes[i];
                Console.SetOut(TextWriter.Null);
                // A few flights, and of those the one that stays in the picture best. It is chosen before anything is drawn.
                var tape = Enumerable.Range(0, 6).Select(n => FlightTape.Record(seed + 100 * n, seconds + 2, ships, ahead: true)).MaxBy(t => InView(t, seconds))!;
                Console.SetOut(screen);
                string recording = Path.Combine(work, $"{i + 1}.alrec");
                tapes.Add((tape, setting));
                Write(recording, tape, Link.Deliver(tape, setting, tape.Seed));
                bool aIsOn = aOn[i];
                foreach (char letter in "AB")
                    jobs.Add([recording, Path.Combine(output, $"pair-{i + 1}-{letter}.webm"), letter == 'A' == aIsOn ? "on" : "off", string.Join(' ', tape.Ids)]);
                rows.Add(string.Create(CultureInfo.InvariantCulture, $"{i + 1},{(aIsOn ? 'A' : 'B')},{setting.Delay * 1000:0},{setting.Loss * 100:0},{setting.Jitter * 1000:0},{ships},{setting.Transport},{tape.Seed}"));
            }
            File.WriteAllLines(Path.Combine(key, "KEY.csv"), rows);
            int failed = 0;
            Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Option(args, "--parallel", "3")) }, job =>
            {
                var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (string a in new[] { "clip" }.Concat(job).Concat(args.Skip(2))) start.ArgumentList.Add(a);
                using var child = Process.Start(start)!;
                var errors = child.StandardError.ReadToEndAsync();
                string log = child.StandardOutput.ReadToEnd() + errors.Result;
                child.WaitForExit();
                if (child.ExitCode == 0) return;
                Interlocked.Increment(ref failed);
                Console.Error.WriteLine(log);
            });
            Console.WriteLine($"{jobs.Count - failed} of {jobs.Count} clips in {output}");
            if (failed == 0 && args.Contains("--check"))
            {
                // Both ways together, so that the output does not say which clip is which.
                var apart = new List<double>();
                for (int j = 0; j < jobs.Count; j++) apart.AddRange(Apart(tapes[j / 2].Tape, tapes[j / 2].Setting, jobs[j][2] == "on", Path.ChangeExtension(jobs[j][1], ".csv")));
                Console.WriteLine($"drawn by the game and by the lab: {apart.Count} positions, middle {Comparison.Share(apart, 0.5):0.0000} m apart, {apart.Count(a => a > 0.05)} of them more than 0.05 m, largest {apart.Max():0.00} m");
            }
            return failed == 0 ? 0 : 1;
        }
        finally { Directory.Delete(work, true); }
    }

    /// <summary>The share of the clip in which the ships are inside the picture; the target counts as much as all others.</summary>
    private static double InView(FlightTape tape, double seconds)
    {
        double Share(int ship) => Enumerable.Range(0, (int)(seconds * 20)).Average(i =>
        {
            var at = tape.PositionAt(ship, tape.Start + FlightTape.WarmUp + i / 20d) - new Allegiance.Core.Collision.Vector3(0, 0, 3000);
            return at.X > 60 && Math.Abs(at.Y) < at.X * 0.75 && Math.Abs(at.Z) < at.X * 0.38 ? 1d : 0;      // 50 degrees high, 16:9
        });
        return Share(0) + Enumerable.Range(1, tape.Ids.Length - 1).Average(Share);
    }

    private static IEnumerable<double> Apart(FlightTape tape, Setting setting, bool on, string drawn)
    {
        var rows = File.ReadLines(drawn).Skip(1).Select(l => l.Split(',')).Select(c => (At: double.Parse(c[0]), Ship: short.Parse(c[1]),
            Position: new Allegiance.Core.Collision.Vector3(float.Parse(c[2]), float.Parse(c[3]), float.Parse(c[4])))).ToArray();
        var at = rows.Select(r => r.At).Distinct().ToArray();
        var (frames, _) = Comparison.Draw(tape, setting, on ? Method.On : Method.Off, tape.Seed, at);
        foreach (var row in rows)
        {
            var f = frames[Array.IndexOf(tape.Ids, row.Ship)][Array.BinarySearch(at, row.At)];
            yield return (f.Position - row.Position).Length();
        }
    }

    /// <summary>The player's own time in the answer to a ping counts from the start of the recording, as
    /// <see cref="MatchRecorder"/> writes it.</summary>
    private static byte[] OnTheRecordingsClock(byte[] packet, FlightTape tape)
    {
        var messages = FedPacket.Unpack(packet).ToArray();
        if (messages.Length != 1 || BitConverter.ToUInt16(messages[0], 2) != Ping.Fmid || Ping.Decode(messages[0]) is not { TimeClient: not 0 } ping) return packet;
        ping.TimeClient -= (uint)((tape.Start - FlightTape.Lead) * 1000);
        return FedPacket.Pack([ping.Encode()]);
    }

    /// <summary>A match recording (<see cref="MatchRecordingHeader"/>) with every packet at the moment the link delivers it.</summary>
    private static void Write(string path, FlightTape tape, List<(double At, TapePacket Packet)> arrivals)
    {
        using var body = new MemoryStream();
        long last = 0;
        void Number(long value)
        {
            for (; value >= 0x80; value >>= 7) body.WriteByte((byte)(value | 0x80));
            body.WriteByte((byte)value);
        }
        foreach (var (at, packet) in arrivals)
        {
            long time = Math.Max(last, (long)((at - tape.Start + FlightTape.Lead) * 1e6));
            var bytes = OnTheRecordingsClock(packet.Bytes, tape);
            Number(time - last);
            Number(bytes.Length - FedPacket.CrcWidth);
            body.Write(bytes.AsSpan(0, bytes.Length - FedPacket.CrcWidth));
            last = time;
        }
        var raw = body.ToArray();
        var packed = new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
        if (!BrotliEncoder.TryCompress(raw, packed, out int size, 4, 18)) throw new InvalidOperationException("the recording did not compress");
        var head = new byte[MatchRecordingHeader.BlockHeadSize];
        BinaryPrimitives.WriteInt32LittleEndian(head, raw.Length);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(4), size);
        SHA256.HashData(packed.AsSpan(0, size)).AsSpan(0, 8).CopyTo(head.AsSpan(8));
        var header = new MatchRecordingHeader
        {
            Id = Guid.NewGuid(), StartUtc = DateTime.UnixEpoch, DurationMicroseconds = Math.Max(last, (long)((tape.End - tape.Start + FlightTape.Lead) * 1e6)),
            BodyBytes = head.Length + size, Blocks = 1, Finished = true, Map = "Blind clip", GameVersion = Version,
        };
        using var file = File.Create(path);
        file.Write(header.Encode());
        file.Write(head);
        file.Write(packed.AsSpan(0, size));
    }

    /// <summary>clip &lt;recording&gt; &lt;clip&gt; on|off "ship ids" + the options of "clips"</summary>
    public static int Render(string[] args)
    {
        string recording = args[1], clip = args[2];
        bool on = args[3] == "on";
        var size = Option(args, "--size", "1280x720").Split('x').Select(int.Parse).ToArray();
        string profile = Directory.CreateTempSubdirectory("ma038-profile-").FullName;
        try
        {
            // Nothing here may touch the real profile: some settings only follow the config directory.
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Directory.CreateDirectory(Path.Combine(profile, "config")).FullName);
            Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(profile, "player.json"));
            Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(profile, "hud.json"));
            Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(profile, "graphics.json"));
            Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
            Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
            new HudSettings { Style = Enum.Parse<HudStyle>(Option(args, "--style", "Classic")), ControlHintSeen = true }.Save(Path.Combine(profile, "hud.json"));
            new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "Pilot", Lobby = "http://127.0.0.1:1" }.Save();
            KeyBindingStore.Instance.Map.ResetToDefaults();
            string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
            string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content"), local = Path.Combine(AppContext.BaseDirectory, "Content");
            try { if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content); }
            catch (IOException) when (Directory.Exists(local)) { }            // another clip's process was faster
            using var game = new Game1(new Game1.LaunchOptions
            {
                PlayerName = "Pilot", LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = size[0], WindowHeight = size[1],
                VisualsOverride = on ? "remoteTimeline=on" : "remoteTimeline=off",
            });
            game.Content.RootDirectory = content;
            var camera = new Camera(game, new MatchReplay(recording, Version), on, clip, Option(args, "--ffmpeg", "ffmpeg"), Option(args, "--crf", "54"),
                double.Parse(Option(args, "--seconds", "8")), args.Contains("--check") ? [.. args[4].Split(' ').Select(short.Parse)] : null) { DrawOrder = int.MaxValue };
            game.Components.Add(camera);
            game.Run();
            Console.WriteLine($"{Path.GetFileName(clip)}: {camera.Frames} frames");
            return camera.Done ? 0 : 1;
        }
        finally { Directory.Delete(profile, true); }
    }

    private sealed class Camera(Game1 game, MatchReplay replay, bool on, string clip, string ffmpeg, string crf, double seconds, short[]? ids) : DrawableGameComponent(game)
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const double Hold = FlightTape.Lead + FlightTape.WarmUp - 0.5;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly List<string> _drawn = ["frame,ship,x,y,z"];
        private double _ready = double.NaN;
        private int _stage;
        private long _first;
        private Process? _encoder;
        private Color[] _pixels = [];
        public int Frames;
        public bool Done;

        private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;
        private double At => Get<double>("_rewatchMicroseconds") / 1e6;

        public override void Update(GameTime time)
        {
            if (_watch.Elapsed.TotalSeconds > 900) throw new TimeoutException("the clip did not finish");
            switch (_stage)
            {
                case 0 when _watch.Elapsed.TotalSeconds > 3:
                    typeof(Game1).GetMethod("StartRewatch", Hidden)!.Invoke(game, [replay]);
                    // The profile has the flag off, and the clip may want it on.
                    var world = Get<ConnectionSession>("_session").World;
                    world.RemoteTimelineRemotes = on;
                    // One step of a sixtieth for every picture, however long the picture takes.
                    game.TargetElapsedTime = TimeSpan.FromSeconds(1 / 60d);
                    game.MaxElapsedTime = game.TargetElapsedTime;
                    game.IsFixedTimeStep = true;
                    _stage++;
                    break;
                case 1 when At >= Hold:                                 // stand still until everything is loaded
                    Get<RewatchControls>("_rewatchControls").Press(RewatchButton.Pause);
                    _ready = _watch.Elapsed.TotalSeconds + 6;
                    _stage++;
                    break;
                case 2 when _watch.Elapsed.TotalSeconds > _ready:
                    Get<RewatchControls>("_rewatchControls").Press(RewatchButton.Pause);
                    _stage++;
                    break;
                case 3 when At >= FlightTape.Lead + FlightTape.WarmUp:
                    var start = new ProcessStartInfo(ffmpeg) { RedirectStandardInput = true };
                    foreach (string a in $"-y -loglevel error -f image2pipe -c:v mjpeg -framerate 60 -i pipe:0 -c:v libvpx-vp9 -crf {crf} -b:v 0 -g 600 -auto-alt-ref 1 -lag-in-frames 25 -deadline good -cpu-used 2 -pix_fmt yuv420p -threads 2 -map_metadata -1".Split(' ')) start.ArgumentList.Add(a);
                    start.ArgumentList.Add(clip);
                    _encoder = Process.Start(start)!;
                    _first = (long)Get<double>("_rewatchMicroseconds");
                    _stage++;
                    break;
            }
        }

        public override void Draw(GameTime time)
        {
            if (_stage != 4) return;
            var p = GraphicsDevice.PresentationParameters;
            if (_pixels.Length == 0) _pixels = new Color[p.BackBufferWidth * p.BackBufferHeight];
            GraphicsDevice.GetBackBufferData(_pixels);
            using var picture = new Texture2D(GraphicsDevice, p.BackBufferWidth, p.BackBufferHeight);
            picture.SetData(_pixels);
            using var jpeg = new MemoryStream();
            picture.SaveAsJpeg(jpeg, picture.Width, picture.Height);
            jpeg.WriteTo(_encoder!.StandardInput.BaseStream);
            if (ids is not null)
            {
                string stem = Path.ChangeExtension(clip, null);
                if (Frames % 120 == 60) File.WriteAllBytes($"{stem}-{Frames}.jpg", jpeg.ToArray());
                var poses = (System.Collections.IDictionary)Field("_poses").GetValue(game)!;
                foreach (short id in ids)
                    if (poses[id] is PredictedPose pose)
                        _drawn.Add(string.Create(CultureInfo.InvariantCulture, $"{Get<double>("_rewatchMicroseconds") / 1e6 - FlightTape.Lead:0.######},{id},{pose.Position.X:0.###},{pose.Position.Y:0.###},{pose.Position.Z:0.###}"));
            }
            Frames++;
            if (Frames < seconds * 60) return;
            _stage = 5;
            _encoder.StandardInput.Close();
            _encoder.WaitForExit();
            if (ids is not null) File.WriteAllLines(Path.ChangeExtension(clip, ".csv"), _drawn);
            Done = _encoder.ExitCode == 0 && (long)Get<double>("_rewatchMicroseconds") - _first > (seconds - 0.1) * 1e6;
            game.Exit();
        }
    }
}
