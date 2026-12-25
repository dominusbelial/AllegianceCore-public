using System.Globalization;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;

/// <summary>Lists every projectile type of a core with the weapons that fire it and what its native picture looks like.</summary>
static class Table
{
    public static int Run(string[] args)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, args.Length > 1 && args[1] != "models" ? args[1] : "PCore001.igc")));
        var weapons = core.PartTypes.Values.Where(t => t.Type is DataPartTypeIGC.Weapon).ToLookup(t => ((DataPartTypeIGC.Weapon)t.Type).ProjectileTypeId);
        foreach (var (id, p) in core.ProjectileTypes.OrderBy(k => k.Key))
        {
            var v = ProjectileVisual.Resolve(p);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{id}|{v.Kind}|{v.ModelName}|{v.TextureName}|r={v.Radius}|w={v.Width}|rot={v.Rotation}|v={p.Speed}|life={p.Lifespan}|{string.Join(", ", weapons[id].Select(w => w.Name))}|{Look(art, v)}"));
        }
        if (args.Contains("models")) Models(art);
        return 0;
    }

    /// <summary>FX5 — the 3D rounds' own shape: how far each mesh reaches, how thick it is along its flight, and its skin.</summary>
    private static void Models(string art)
    {
        foreach (string stem in new[] { "dn_ptlascan1", "dn_ptlascan2" })
        {
            var file = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, stem + ".mdl")));
            foreach (var m in file.Meshes)
            {
                var at = Enumerable.Range(0, m.VertexCount).Select(v => (X: m.Positions[3 * v], Y: m.Positions[3 * v + 1], Z: m.Positions[3 * v + 2], U: m.TexCoords[2 * v], V: m.TexCoords[2 * v + 1])).ToArray();
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{stem}: {m.VertexCount} corners, {m.Indices.Length / 3} triangles, x {at.Min(p => p.X):0.00}..{at.Max(p => p.X):0.00}, y {at.Min(p => p.Y):0.00}..{at.Max(p => p.Y):0.00}, z {at.Min(p => p.Z):0.00}..{at.Max(p => p.Z):0.00}"));
                foreach (var ring in at.GroupBy(p => MathF.Round(p.Z)).OrderBy(g => g.Key))
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  z {ring.Key:0}: radius {ring.Max(p => MathF.Sqrt(p.X * p.X + p.Y * p.Y)):0.00}, u {ring.Min(p => p.U):0.00}..{ring.Max(p => p.U):0.00}, v {ring.Min(p => p.V):0.00}..{ring.Max(p => p.V):0.00}"));
            }
            var t = MdlTextureDecoder.Decode(File.ReadAllBytes(Path.Combine(art, stem + "bmp.mdl")), flipVertical: true);
            var pixels = new Color[t.Width * t.Height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(t.Rgba[4 * i], t.Rgba[4 * i + 1], t.Rgba[4 * i + 2]);
            var a = ShotArt.FromPixels(pixels, t.Width, t.Height);
            Console.WriteLine($"  skin {t.Width}x{t.Height}: main {a.Main}, second {a.Accent}");
            foreach (var g in pixels.GroupBy(c => (c.R / 32, c.G / 32, c.B / 32)).OrderByDescending(g => g.Count()).Take(6))
                Console.WriteLine($"    {100.0 * g.Count() / pixels.Length:0} % around {g.First()}");
        }
    }

    /// <summary>The style the game gives a picture type.</summary>
    public static ShotStyle? StyleOf(in ProjectileVisual visual, Microsoft.Xna.Framework.Graphics.Texture2D picture)
    {
        var pixels = new Color[picture.Width * picture.Height];
        picture.GetData(pixels);
        return ShotStyle.Of(visual, ArtOf(visual.TextureName, pixels, picture.Width, picture.Height));
    }

    private static ShotArt ArtOf(string stem, Color[] pixels, int w, int h)
        => ShotStyle.RingOf(stem) is { } ring ? ShotArt.RingFromPixels(pixels, w, h, ring.Ring) : ShotArt.FromPixels(pixels, w, h);

    /// <summary>The same without a graphics device, for the list: form, colours as RRGGBB, size.</summary>
    private static string Look(string art, in ProjectileVisual visual)
    {
        string file = Path.Combine(art, visual.TextureName + "bmp.mdl");
        if (visual.TextureName == "" || !File.Exists(file)) return "model";
        var t = MdlTextureDecoder.Decode(File.ReadAllBytes(file), flipVertical: true);
        var pixels = new Color[t.Width * t.Height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(t.Rgba[4 * i], t.Rgba[4 * i + 1], t.Rgba[4 * i + 2]);
        if (ShotStyle.Of(visual, ArtOf(visual.TextureName, pixels, t.Width, t.Height)) is not { } s) return "none";
        static string Hex(Vector3 c) { var k = new Color(c); return $"{k.R:X2}{k.G:X2}{k.B:X2}"; }
        return string.Create(CultureInfo.InvariantCulture, $"{(s.Repair ? "Repair ring" : s.Form)} {Hex(s.Main)} {Hex(s.Accent)} radius={s.Radius:0.00} half={s.HalfLength:0} pace={s.Pace:0.00}");
    }
}
