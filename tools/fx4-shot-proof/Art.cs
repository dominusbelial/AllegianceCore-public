using System.Globalization;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;

/// <summary>Writes one picture of every native shot texture, next to each other, as a PPM: what the looks have to keep.</summary>
static class Art
{
    public static int Run(string[] args)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var stems = core.ProjectileTypes.Values.Select(ProjectileVisual.Resolve).Where(v => v.TextureName != "").Select(v => v.TextureName).Distinct().Order().ToArray();
        const int cell = 160; int cols = 8, rows = (stems.Length + cols - 1) / cols;
        var o = new byte[cols * cell * rows * cell * 3];
        for (int i = 0; i < stems.Length; i++)
        {
            string file = Path.Combine(art, stems[i] + "bmp.mdl");
            if (!File.Exists(file)) { Console.WriteLine($"{i} {stems[i]} missing"); continue; }
            var t = MdlTextureDecoder.Decode(File.ReadAllBytes(file), flipVertical: true);
            double r = 0, g = 0, b = 0, s = 0;
            // Light by distance from the middle, in eighths of the half width.
            var ring = new double[9]; var count = new int[9];
            for (int y = 0; y < t.Height; y++) for (int x = 0; x < t.Width; x++)
            {
                int k = (y * t.Width + x) * 4; double l = t.Rgba[k] + t.Rgba[k + 1] + t.Rgba[k + 2];
                r += t.Rgba[k] * l; g += t.Rgba[k + 1] * l; b += t.Rgba[k + 2] * l; s += l;
                double d = Math.Sqrt(Math.Pow((x + .5) / t.Width * 2 - 1, 2) + Math.Pow((y + .5) / t.Height * 2 - 1, 2));
                int q = Math.Min(8, (int)(d * 8)); ring[q] += l / 7.65; count[q]++;
            }
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{i} {stems[i]} {t.Width}x{t.Height} rgb={r / s:0},{g / s:0},{b / s:0} light by radius {string.Join(' ', ring.Select((v, q) => (v / Math.Max(1, count[q])).ToString("0")))}"));
            for (int y = 0; y < cell - 4; y++) for (int x = 0; x < cell - 4; x++)
            {
                int k = (y * t.Height / (cell - 4) * t.Width + x * t.Width / (cell - 4)) * 4;
                int at = ((i / cols * cell + y) * cols * cell + i % cols * cell + x) * 3;
                o[at] = t.Rgba[k]; o[at + 1] = t.Rgba[k + 1]; o[at + 2] = t.Rgba[k + 2];
            }
        }
        using var f = File.Create(args[1]);
        f.Write(System.Text.Encoding.ASCII.GetBytes($"P6 {cols * cell} {rows * cell} 255\n")); f.Write(o);
        return 0;
    }
}
