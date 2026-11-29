// Injected only into scratch proof publishes; never part of the shipped client.
using Allegiance.Core.Imaging;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    public byte[] ReviewSkyCapture()
    {
        if (_flightSky is null || _skySector < 0 || BattlePackReady?.Invoke("scene-paintings") != true)
            throw new InvalidOperationException("Sky paintings are not resident");
        var previous = GraphicsDevice.GetRenderTargets();
        using var target = new RenderTarget2D(GraphicsDevice, 1280, 670, false, SurfaceFormat.Color, DepthFormat.Depth24);
        try
        {
            GraphicsDevice.SetRenderTarget(target); GraphicsDevice.Clear(Color.Black);
            var view = Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up);
            var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(65), 1280f / 670, .1f, 20000f);
            _flightSky.Draw(view, projection, Vector3.Zero);
            var pixels = new Color[1280 * 670]; target.GetData(pixels);
            var rgba = new byte[pixels.Length * 4];
            for (int i = 0; i < pixels.Length; i++)
            { rgba[4*i] = pixels[i].R; rgba[4*i+1] = pixels[i].G; rgba[4*i+2] = pixels[i].B; rgba[4*i+3] = pixels[i].A; }
            return RgbPng.Encode(1280, 670, rgba);
        }
        finally { GraphicsDevice.SetRenderTargets(previous); }
    }
    public object ReviewGalaxyFallbacks()
    {
        var results = new List<object>();
        foreach (string mode in new[] { "valid", "missing", "invalid" })
        {
            var assets = new AtlasCaseAssets(_assets, mode);
            using var renderer = new GalaxyFieldRenderer(GraphicsDevice, assets);
            renderer.SetCluster(new DataClusterIGC { ClusterId = 1058 });
            renderer.SetCluster(new DataClusterIGC { ClusterId = 1058 });
            renderer.SetCluster(new DataClusterIGC { ClusterId = 1057 });
            int expected = mode == "valid" ? 233 : 4;
            if (renderer.SpriteCount != expected || assets.PngOpens != 0 || assets.AtlasOpens != (mode == "missing" ? 0 : 1))
                throw new InvalidDataException("Browser galaxy atlas case failed: " + mode);
            results.Add(new { mode, spriteCount = renderer.SpriteCount, assets.AtlasOpens, assets.PngOpens });
        }
        return results;
    }

    private sealed class AtlasCaseAssets(IAssetSource source, string mode) : IAssetSource
    {
        public int AtlasOpens { get; private set; }
        public int PngOpens { get; private set; }
        public bool Exists(string path) => mode != "missing" && source.Exists(path);
        public IEnumerable<string> Enumerate(string directory) => mode == "missing" ? [] : source.Enumerate(directory);
        public Stream OpenRead(string path)
        {
            if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) PngOpens++;
            if (GalaxyAtlas.IsAssetName(path))
            {
                AtlasOpens++;
                if (mode == "invalid")
                {
                    using var input = source.OpenRead(path); using var copy = new MemoryStream(); input.CopyTo(copy);
                    byte[] bytes = copy.ToArray(); bytes[8] = 255; return new MemoryStream(bytes);
                }
            }
            return source.OpenRead(path);
        }
    }

}
