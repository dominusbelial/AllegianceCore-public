using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary><c>same</c> — a hash of the glows of today without the half sphere: the original's stars, the stars in the side's colour, 
/// ships without a model and missiles, near and far. Runs with the same result on two commits whose glows are the same.</summary>
sealed class Same : Game
{
    private Same()
    {
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 360, GraphicsProfile = GraphicsProfile.HiDef };
    }

    public static int Hashes() { using var game = new Same(); game.Run(); return 0; }

    protected override void Draw(GameTime gameTime)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        using var textures = NativeEffectTextures.Load(GraphicsDevice, new DirectoryAssetSource(art));
        using var renderer = new EngineNozzleGlowRenderer(GraphicsDevice, textures);
        using var target = new RenderTarget2D(GraphicsDevice, 1600, 900, false, SurfaceFormat.Color, DepthFormat.Depth24);
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
        var side = new Vector3(0.1f, 0.5f, 0.9f);
        foreach (string name in new[] { "wc_gtfig", "utl19", "wc_icbmb", "cap503" })
        {
            var hull = core.HullTypes.Values.First(h => h.ModelName.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
            var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, name + ".mdl")));
            float radius = hull.Length / 2f, scale = NativeShipResolver.NativeScaleForLength(hull.Length, NativeShipResolver.MaxVertexRadius(mdl.Meshes, NativeShipResolver.LevelsForRadius(name, mdl)));
            foreach (string kind in new[] { "original", "side", "standin", "missile" })
            {
                var glows = new List<EngineGlowView>(); var halos = new List<EngineHaloView>();
                for (int i = 0; i < 24; i++)
                {
                    float far = radius * (3f + i * i * 0.4f), level = i % 6 / 5f;
                    var at = new SimVec((i % 6 - 2.5f) * 0.18f * far, (i / 6 - 1.5f) * 0.2f * far, -far);
                    var facing = new Orientation(); facing.Set(new SimVec(0.3f * (i % 4 - 1.5f), 0.2f, -1f));
                    if (kind == "missile") NativeScene.AppendMissileGlows(glows, at, facing, [new SimVec(0f, 0f, -1f)], i, 5f, scale);
                    else NativeScene.AppendShipGlows(glows, halos, at, facing, radius, level, kind == "standin" ? null : mdl.Frames, scale, kind == "side" ? side : null);
                }
                GraphicsDevice.SetRenderTarget(target); GraphicsDevice.Clear(new Color(20, 30, 50));
                renderer.Draw(glows, halos, Vector3.Zero, Matrix.Identity, projection);
                GraphicsDevice.SetRenderTarget(null);
                var pixels = new byte[1600 * 900 * 4]; target.GetData(pixels);
                Console.WriteLine($"{name,-9} {kind,-9} {glows.Count,4} stars {halos.Count,4} halos  {Convert.ToHexString(SHA256.HashData(pixels))[..32]}");
            }
        }
        Exit();
    }
}
