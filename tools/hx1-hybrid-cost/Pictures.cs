using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Rendering;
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

    /// <summary>How much a blast hides: the same moments before a black and before a blue background.</summary>
    public static void Hide(Stage stage, string types, string flag)
    {
        var gd = stage.Game.GraphicsDevice;
        using var batch = new SpriteBatch(gd);
        using var pixel = new Texture2D(gd, 1, 1);
        pixel.SetData([Color.White]);
        foreach (int type in types.Split(',').Select(int.Parse))
        {
            var pictures = new List<Color[]>[] { [], [] };
            for (int blue = 0; blue < 2; blue++)
            {
                PassMarks.Reached = blue == 0 ? null : part =>
                {
                    if (part != "before") return;
                    batch.Begin(SpriteSortMode.Deferred, BlendState.Additive, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
                    batch.Draw(pixel, new Rectangle(0, 0, stage.Width, stage.Height), new Color(0, 0, 80, 255));
                    batch.End();
                };
                stage.Begin(Scene.Named("calm"), flag == "on");
                stage.Blast(type, stage.DistanceFor(type, 0.3f), -0.35f, 0.2f);
                for (int i = 0; i < 16; i++)
                {
                    for (int f = 0; f < 30; f++) stage.Frame();
                    pictures[blue].Add(stage.Grab());
                }
            }
            PassMarks.Reached = null;
            int open = pictures[1][^1][0].B - pictures[0][^1][0].B;   // an empty corner after the blast
            double ball = Math.PI / 4 * Math.Pow(0.3 * stage.Height, 2);
            for (int i = 0; i < 16; i++)
            {
                int half = 0, most = 0;
                for (int p = 0; p < stage.Width * stage.Height; p++)
                {
                    Color a = pictures[0][i][p], b = pictures[1][i][p];
                    if (a.B > 255 - open) continue;   // too bright to tell
                    int left = b.B - a.B;
                    if (left < open * 0.5) half++;
                    if (left < open * 0.25) most++;
                }
                Console.WriteLine($"HX1_HIDE type {type} flag {flag} {(i + 1) * 0.5:0.0} s: more than half hidden {half / ball:0.00}, more than three quarters {most / ball:0.00} of the fireball's disc");
            }
        }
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
