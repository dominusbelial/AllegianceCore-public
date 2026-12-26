using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary>FX5 — <c>same</c>: prints a hash of every projectile type's picture in every shot look, with fixed seeds and times and the
/// laser cannons in their standard look, as the game puts model and glow together. The seed of a shot in the game comes from the
/// clock, so its pictures cannot be compared between two builds; these can. The file uses only what FX4 had, so that it can be
/// copied into an older build.</summary>
sealed class Same : Game
{
    private Same() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180, GraphicsProfile = GraphicsProfile.HiDef };

    public static int RunAll() { using var game = new Same(); game.Run(); return 0; }

    private static readonly (ShotLook, LaserCannonLook)[] Shots = [(ShotLook.Arc, LaserCannonLook.Standard), (ShotLook.Plasma, LaserCannonLook.Standard)];
    private static readonly (ShotLook, LaserCannonLook)[] Cannons = [.. Shots, (ShotLook.Arc, LaserCannonLook.Arc), (ShotLook.Arc, LaserCannonLook.Plasma)];

    protected override void Draw(GameTime gameTime)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var gd = GraphicsDevice; var source = new DirectoryAssetSource(art);
        using var sprites = new ProjectileSpriteRenderer(gd, source);
        using var models = new ProjectileModelRenderer(gd, source);
        using var looks = new ShotLookRenderer(new Effect(gd, File.ReadAllBytes(Path.Combine("src/Allegiance.ClientCore.MonoGame", ShotLookRenderer.ShaderPath))));
        using var target = new RenderTarget2D(gd, 640, 360, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
        var raw = new byte[640 * 360 * 8];
        foreach (var (id, type) in core.ProjectileTypes.OrderBy(t => t.Key))
        {
            var visual = ProjectileVisual.Resolve(type);
            bool cannon = visual.ModelName.StartsWith("dn_ptlas", StringComparison.OrdinalIgnoreCase);
            if (visual.Kind == ProjectileVisualKind.Model && !cannon) continue;
            var picture = cannon ? models.TextureFor(visual.ModelName) : sprites.TextureFor(visual.TextureName);
            if (picture is null) continue;
            var pixels = new Color[picture.Width * picture.Height]; picture.GetData(pixels);
            var art_ = !cannon && ShotStyle.RingOf(visual.TextureName) is { } ring ? ShotArt.RingFromPixels(pixels, picture.Width, picture.Height, ring.Ring) : ShotArt.FromPixels(pixels, picture.Width, picture.Height);
            if (ShotStyle.Of(visual, art_, cannon ? models.SpanOf(visual.ModelName) : default, models.ScaleOf(visual)) is not { } style) continue;
            // CS1 — a laser cannon also in its own two looks (FX5).
            foreach (var (look, own) in cannon ? Cannons : Shots)
                foreach (bool low in new[] { false, true })
                {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    foreach (var (at, along) in new[] { (new Vector3(-20f, 3f, -60f), Vector3.Normalize(new Vector3(1f, 0.1f, 0.2f))), (new Vector3(40f, 0f, -700f), Vector3.Right), (new Vector3(6f, 0f, -200f), Vector3.Normalize(new Vector3(0.1f, 0f, 1f))) })
                    {
                        gd.SetRenderTarget(target); gd.Clear(Color.Black);
                        gd.BlendState = BlendState.Opaque; gd.DepthStencilState = DepthStencilState.Default;
                        if (cannon) models.Draw(models.MeshFor(visual.ModelName)!, picture, at, along, 0f, Matrix.Identity, projection, models.ScaleOf(visual), modelName: visual.ModelName);
                        looks.Simple = low;
                        looks.Begin(Matrix.Identity, projection, 360);
                        if (own != LaserCannonLook.Standard)
                        {
                            var (from, to) = models.SpanOf(visual.ModelName);
                            var heavy = ShotStyle.CannonOf(visual, art_, (from, to, models.ThicknessOf(visual.ModelName)), models.ScaleOf(visual))!.Value;
                            looks.AddCannon(heavy, at, along, 0.7f, 0.21f, 0.375f, 1f);
                            looks.AddCannonFlash(heavy, at, along, 0.05f, 0.375f, 0.5f, false);
                        }
                        else
                        {
                            looks.Add(style, at, along, 0.7f, 0.21f, 0.375f, 1f, 90f);
                            looks.AddFlash(style, at, along, 0.375f, 0.5f);
                        }
                        looks.Draw(look, own);
                        gd.SetRenderTarget(null);
                        target.GetData(raw); hash.AppendData(raw);
                    }
                    Console.WriteLine($"[same] {id} {look}{(own == LaserCannonLook.Standard ? "" : " cannon " + own)}{(low ? " low" : "")} {Convert.ToHexString(hash.GetHashAndReset())[..16]}");
                }
        }
        Exit();
    }
}
