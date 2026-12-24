using System.Globalization;
using Allegiance.ClientCore.MonoGame.Audio;

/// <summary>Can a cue be told from the battle around it? The battle is a capture; the cue is the game's own wave at the
/// level each mix gives it. For every third of an octave: the loudest 200 ms of the cue against the battle's middle and
/// loudest tenth of 200 ms windows. A cue is heard where one band of it stands out, so the best band counts.</summary>
internal static class Cues
{
    private static readonly double[] Bands = Enumerable.Range(0, 24).Select(i => 50 * Math.Pow(2, i / 3d)).ToArray();

    public static int Run(string today, string fresh)
    {
        const string content = "src/Allegiance.ClientCore.MonoGame/bin/Release/net10.0/Content";
        var before = Levels(Analyze.ReadWav(today));
        var after = Levels(Analyze.ReadWav(fresh));
        float at300 = Sound3DModel.DbToLinear(Sound3DModel.DistanceGainDb(Native3DMix.MinDistance(Native3DRole.ProjectileAmbient), 300));
        // name, wave, factor today, dB of the new mix. The hit on a shield or hull is at the ship, so distance takes nothing.
        (string, string, double, double)[] cues =
        [
            ("missile warning", "missilelockonme", 1, BattleMixRules.VoiceDb), ("lock on the target", "missilelock", 1, BattleMixRules.VoiceDb),
            ("voice: shields offline", "vo_sal_shieldsoffline", 1, BattleMixRules.VoiceDb), ("new enemy in sight", "newtarget", 1, BattleMixRules.VoiceDb),
            ("hit on my shield", "hitmeshield1", 1, BattleMixRules.HitShieldDb), ("hit on my hull", "hitmearmor1", 1, BattleMixRules.HitHullDb),
            ("enemy gun at 300 m", "pulselaser", at300, BattleMixRules.NearGunDb),
        ];
        Console.WriteLine("cue                      today: middle / loudest tenth     new: middle / loudest tenth   (dB above the battle, band)");
        foreach (var (name, wave, factor, db) in cues)
        {
            SoundPcm pcm;
            try { pcm = SoundPcm.ReadContent(Path.GetFullPath(content), "Sounds/" + wave); }
            catch (IOException) { Console.WriteLine($"{name}: no wave '{wave}'"); continue; }
            var x = new float[pcm.Frames * 2];
            for (int i = 0; i < pcm.Frames; i++)
                x[i * 2] = x[i * 2 + 1] = BitConverter.ToInt16(pcm.Data, i * pcm.FrameBytes) / 32768f * (pcm.Channels == 1 ? 0.7071f : 1);
            var cue = Levels((x, pcm.SampleRate));
            string Best(double[][] battle, double gain)
            {
                double Over(int b, double share) => cue[b][^1] + gain - battle[b][(int)((battle[b].Length - 1) * share)];
                int best = Enumerable.Range(0, Bands.Length).Where(b => cue[b].Length > 0 && Bands[b] < pcm.SampleRate * 0.4).MaxBy(b => Over(b, 0.5));
                return string.Create(CultureInfo.InvariantCulture, $"{Over(best, 0.5),6:0.0} {Over(best, 0.9),6:0.0}  {Bands[best],5:0} Hz");
            }
            Console.WriteLine($"{name,-24} {Best(before, 20 * Math.Log10(factor))}      {Best(after, 20 * Math.Log10(factor) + db)}");
        }
        return 0;
    }

    /// <summary>Per band the sorted levels of all 200 ms windows, in dB.</summary>
    private static double[][] Levels((float[] Samples, int Rate) wav)
    {
        var (x, rate) = wav;
        int window = rate / 5, frames = x.Length / 2, windows = Math.Max(1, frames / window);
        var result = new double[Bands.Length][];
        Parallel.For(0, Bands.Length, b =>
        {
            if (Bands[b] * 1.13 > rate * 0.45) { result[b] = []; return; }
            var chain = Enumerable.Range(0, 2).Select(_ => new[]
            {
                Analyze.Biquad.Pass(rate, Bands[b] / 1.12, true), Analyze.Biquad.Pass(rate, Bands[b] / 1.12, true),
                Analyze.Biquad.Pass(rate, Bands[b] * 1.12, false), Analyze.Biquad.Pass(rate, Bands[b] * 1.12, false),
            }).ToArray();
            var power = new double[windows];
            for (int i = 0; i < frames; i++)
                for (int c = 0; c < 2; c++)
                {
                    double v = x[i * 2 + c];
                    foreach (var f in chain[c]) v = f.Next(v);
                    if (i / window < windows) power[i / window] += v * v / window;
                }
            result[b] = power.Select(Analyze.Meter.Db).Order().ToArray();
        });
        return result;
    }
}
