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
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, args.Length > 1 ? args[1] : "PCore001.igc")));
        var weapons = core.PartTypes.Values.Where(t => t.Type is DataPartTypeIGC.Weapon).ToLookup(t => ((DataPartTypeIGC.Weapon)t.Type).ProjectileTypeId);
        foreach (var (id, p) in core.ProjectileTypes.OrderBy(k => k.Key))
        {
            var v = ProjectileVisual.Resolve(p);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{id}|{v.Kind}|{v.ModelName}|{v.TextureName}|r={v.Radius}|w={v.Width}|rot={v.Rotation}|v={p.Speed}|life={p.Lifespan}|{string.Join(", ", weapons[id].Select(w => w.Name))}|{Look(art, v)}"));
        }
        return 0;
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
