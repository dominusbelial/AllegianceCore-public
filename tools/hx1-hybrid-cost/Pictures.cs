using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal static class Pictures
{
    private static void Save(Stage stage, Color[] pixels, int width, int height, string file)
    {
        using var image = new Texture2D(stage.Game.GraphicsDevice, width, height);
        image.SetData(pixels);
        using var to = File.Create(file);
        image.SaveAsPng(to, width, height);
    }

    private static string Volumes(Stage stage) => stage.Volumes is { } v ? $"full/half/quarter {v.LastFullResVolumes}/{v.LastHalfResVolumes}/{v.LastQuarterResVolumes}, {v.LastPixelSteps / 1e6f:0.0} Msteps" : "";

    /// <summary>One blast of each type at each distance and age; same seed every time. near: half the picture's height, middle: a
    /// seventh, far: a fortieth.</summary>
    public static void Stills(Stage stage, string output, string types, string distances, string ages, string flag)
    {
        Directory.CreateDirectory(output);
        foreach (int type in types.Split(',').Select(int.Parse))
            foreach (string distance in distances.Split(','))
            {
                stage.Begin(Scene.Named("calm"), flag == "on");
                float share = distance switch { "fill" => 1f, "near" => 0.5f, "middle" => 1f / 7f, "far" => 0.025f, _ => float.Parse(distance, CultureInfo.InvariantCulture) };
                stage.Blast(type, stage.DistanceFor(type, share), -0.25f, 0.12f);
                int start = stage.Replay.Frame;
                foreach (float age in ages.Split(',').Select(a => float.Parse(a, CultureInfo.InvariantCulture)))
                {
                    while (stage.Replay.Frame - start < (int)MathF.Round(age * 60f)) stage.Frame();
                    var pixels = stage.Grab();
                    string hash = Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))[..16];
                    Console.WriteLine($"HX1_PICTURE type {type} {distance} {age:0.0} s flag {flag}: {Volumes(stage)} {hash}");
                    Save(stage, pixels, stage.Width, stage.Height, Path.Combine(output, $"type{type}-{distance}-{flag}-{age:0.0}s.png"));
                }
            }
    }

    /// <summary>A small and a large ship, near and at a middle distance, in the three lengths beside each other; 1080 lines, 60 a
    /// second. Start with --size 1920x1080.</summary>
    public static void Clip(Stage stage, string output)
    {
        Directory.CreateDirectory(output);
        const int Wide = 640, Seconds = 7;
        var parts = new List<string>();
        foreach (var (type, what) in new[] { (3, "small ship"), (4, "big ship") })
            foreach (var (share, distance) in new[] { (0.4f, "near"), (1f / 7f, "middle") })
            {
                foreach (string pace in new[] { "A", "B", "C" })
                {
                    HybridPace.Current = HybridPace.Of(pace);
                    stage.Begin(Scene.Named("calm"), true);
                    string file = Path.Combine(output, $"{type}-{distance}-{pace}.mkv");
                    using var film = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffmpeg",
                        $"-v error -y -f rawvideo -pix_fmt rgba -s {Wide}x{stage.Height} -r 60 -i - -c:v libx264 -preset veryfast -threads 4 -crf 8 \"{file}\"") { RedirectStandardInput = true })!;
                    int start = stage.Replay.Frame;
                    var strip = new Color[Wide * stage.Height];
                    double brightest = 0; string lights = "";
                    stage.Blast(type, stage.DistanceFor(type, share), 0f, 0.42f);   // above the own ship
                    for (int f = 0; f < Seconds * 60; f++)
                    {
                        stage.Frame();
                        var all = stage.Grab();
                        for (int y = 0; y < stage.Height; y++) Array.Copy(all, y * stage.Width + (stage.Width - Wide) / 2, strip, y * Wide, Wide);
                        film.StandardInput.BaseStream.Write(MemoryMarshal.AsBytes(strip.AsSpan()));
                        if (f % 30 != 29) continue;
                        double light = 0;
                        foreach (var p in strip) light += p.R + p.G + p.B;
                        brightest = Math.Max(brightest, light); lights += $" {light / strip.Length:0.00}";
                    }
                    film.StandardInput.Close(); film.WaitForExit();
                    if (film.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed");
                    Console.WriteLine($"HX1_CLIP {what} {distance} {pace}: mean light each half second{lights}");
                    parts.Add(file);
                }
            }
        File.WriteAllLines(Path.Combine(output, "parts.txt"), parts);
    }

    public static void Series(Stage stage, string output, string name, int from, int count, int step, string crop, string flag)
    {
        Directory.CreateDirectory(output);
        stage.Begin(Scene.Named(name), flag == "on");
        while (stage.At < from) stage.Frame();
        var part = new Rectangle(0, 0, stage.Width, stage.Height);
        if (crop.Length > 0)
        {
            int[] size = [.. crop.Split('x').Select(int.Parse)];
            part = new Rectangle((stage.Width - size[0]) / 2, (stage.Height - size[1]) / 2, size[0], size[1]);
        }
        Color[]? before = null;
        for (int i = 0; i < count; i++)
        {
            var all = stage.Grab();
            var pixels = new Color[part.Width * part.Height];
            for (int y = 0; y < part.Height; y++) Array.Copy(all, (part.Y + y) * stage.Width + part.X, pixels, y * part.Width, part.Width);
            // How much the picture changed since the one before: a jump between levels of detail stands out.
            double change = 0;
            if (before is not null)
                for (int p = 0; p < pixels.Length; p++) change += Math.Abs(pixels[p].R - before[p].R) + Math.Abs(pixels[p].G - before[p].G) + Math.Abs(pixels[p].B - before[p].B);
            before = pixels;
            Console.WriteLine($"HX1_SERIES frame {stage.At}: change {change / pixels.Length:0.000}, {Volumes(stage)}");
            Save(stage, pixels, part.Width, part.Height, Path.Combine(output, $"{name}-{flag}-{stage.At:0000}.png"));
            for (int s = 0; s < step; s++) stage.Frame();
        }
    }
}
