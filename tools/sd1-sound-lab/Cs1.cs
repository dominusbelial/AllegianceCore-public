using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>CS1 — <c>cs1 &lt;out dir&gt;</c>: the hum of a construction, "cloak disengaged" and what a lost drone gives, one file each,
/// played by the client's own <see cref="SoundManager"/> in the new mix and written by OpenAL Soft's "wave" output. The hum is heard
/// from a ship that starts beside the site and flies away from it. The files hold game sounds, so they stay out of the repository.</summary>
internal static class Cs1
{
    public static int Run(string output)
    {
        output = Path.GetFullPath(output);
        string raw = Path.Combine(output, "device.wav"), conf = Path.Combine(output, "alsoft.conf");
        if (Environment.GetEnvironmentVariable("ALSOFT_CONF") != conf)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(conf, $"[general]\ndrivers = wave\nchannels = stereo\nfrequency = 48000\nsample-type = float32\nstereo-mode = speakers\nhrtf = false\n[wave]\nfile = {raw}\n");
            var again = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") again.ArgumentList.Add(typeof(Cs1).Assembly.Location);
            again.ArgumentList.Add("cs1"); again.ArgumentList.Add(output);
            again.Environment["ALSOFT_CONF"] = conf; again.Environment["ALSOFT_DRIVERS"] = "wave";
            again.Environment["ALLEGIANCE_PLAYER_SETTINGS"] = Path.Combine(output, "player.json");
            using var child = Process.Start(again)!; child.WaitForExit();
            return child.ExitCode;
        }
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        using var content = new ContentManager(new GameServiceContainer(), Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content"));
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), "PCore001.igc")));
        var types = (IReadOnlyDictionary<short, DataStationTypeIGC>)core.StationTypes;
        var parts = new List<(string Name, long From, long To)>();
        using (var sound = new SoundManager(content, new AudioDevice(diagnostic: Console.WriteLine)))
        {
            sound.Load();
            if (!sound.IsLoaded) { Console.WriteLine("no sound"); return 1; }
            sound.NewMix = true; sound.Sound3DEnabled = true;
            long Bytes() => new FileInfo(raw).Length - 100;
            void Part(string name, double seconds, Action start, Action<double>? each = null)
            {
                var clock = Stopwatch.StartNew(); double last = 0; long from = Bytes(); start();
                while (clock.Elapsed.TotalSeconds < seconds)
                {
                    double now = clock.Elapsed.TotalSeconds; each?.Invoke(now);
                    FrameworkDispatcher(); sound.UpdateAudioFrame((float)(now - last)); last = now; Thread.Sleep(16);
                }
                parts.Add((name, from, Bytes()));
            }
            void Eye(float x) => sound.SetListenerCamera(new Vector3(x, 0f, 0f), Matrix.CreateLookAt(new Vector3(x, 0f, 0f), new Vector3(x, 0f, -1f), Vector3.Up));
            void Lost(ClientSoundEventKind kind, string name = "") => sound.PlayDroneLost(new(kind, 9, Name: name), types);
            Eye(0f); Part("warm-up", 1, () => { });
            Part("construction-hum", 14, () => sound.StartConstruction(1, ConstructionSoundPlanner.MaxVolume, new SimVec(300f, 0f, -200f)),
                t => { float x = -400f * MathF.Max(0f, (float)t - 3f); Eye(x); sound.UpdateConstruction(1, ConstructionSoundPlanner.VolumeForDistance(300f - x), new SimVec(300f, 0f, -200f)); });
            Part("gap", 0.5, () => { sound.StopConstruction(1); Eye(0f); });
            Part("cloak-disengaged", 3, () => sound.PlayVoice("vo_sal_cloakdisengage"));
            Part("lost-miner", 4, () => Lost(ClientSoundEventKind.MinerLost));
            Part("lost-carrier", 4, () => Lost(ClientSoundEventKind.CarrierLost));
            string builder = types.Values.First(t => t.ConstructorDestroyedSound == 781).BuilderName;
            Part("lost-outpost-constructor", 4, () => Lost(ClientSoundEventKind.ConstructorLost, builder + "9"));
            Part("lost-layer-beep", 2, () => Lost(ClientSoundEventKind.DroneLost));
            Part("end", 1, () => { });
        }
        var (samples, rate) = Analyze.ReadWav(raw);
        foreach (var (name, from, to) in parts)
        {
            if (name is "warm-up" or "gap" or "end") continue;
            int start = (int)(from / 8) * 2, end = Math.Min(samples.Length, (int)(to / 8) * 2);
            Analyze.WriteWav(Path.Combine(output, name + ".wav"), samples.AsSpan(start, end - start), rate);
        }
        foreach (string left in new[] { raw, conf }) File.Delete(left);
        return Analyze.Run([.. parts.Where(p => File.Exists(Path.Combine(output, p.Name + ".wav"))).Select(p => Path.Combine(output, p.Name + ".wav"))]);
    }

    private static void FrameworkDispatcher() => Microsoft.Xna.Framework.FrameworkDispatcher.Update();
}
