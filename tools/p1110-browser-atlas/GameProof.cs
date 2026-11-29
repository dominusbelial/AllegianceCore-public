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
#if P1110B_PROOF
            var placement = SpaceObjectMath.PlaceDistant(_skySector, 0, 6);
            var direction = new Vector3(placement.Direction.X, placement.Direction.Y, placement.Direction.Z);
            var view = Matrix.CreateLookAt(Vector3.Zero, direction, Vector3.Up);
#else
            var view = Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up);
#endif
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
#if P1110B_PROOF
        return ReviewDistantFallbacks();
#else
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
#endif
    }

#if P1110B_PROOF
    private object ReviewDistantFallbacks()
    {
        var results = new List<object>();
        foreach (string mode in new[] { "valid", "missing", "invalid", "png-only" })
        {
            var assets = new PaintingCaseAssets(mode);
            using var renderer = new DistantObjectRenderer(GraphicsDevice, assets);
            for (int i = 0; i < 3; i++) renderer.SetCluster(new DataClusterIGC { ClusterId = (short)(1057 + i) });
            int expectedPng = mode == "valid" ? 0 : 1;
            int expectedRaw = mode == "png-only" ? 0 : 1;
            if (renderer.LibraryCount != 1 || assets.PngOpens != expectedPng || assets.RawOpens != expectedRaw)
                throw new InvalidDataException("Browser painting case failed: " + mode);
            var textures = (Dictionary<string, Texture2D>)typeof(DistantObjectRenderer)
                .GetField("_textures", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(renderer)!;
            var pixels = new Color[1]; textures.Values.Single().GetData(pixels);
            if (pixels[0] != new Color((byte)3, (byte)1, (byte)0, (byte)7))
                throw new InvalidDataException("Browser painting pixels differ: " + mode);
            results.Add(new { mode, renderer.LibraryCount, assets.RawOpens, assets.PngOpens, rgba = new[] {3,1,0,7} });
        }
        var batch = new PaintingBatchAssets();
        using (var renderer = new DistantObjectRenderer(GraphicsDevice, batch))
        {
            var states = new List<object>();
            for (int i = 0; i < 6; i++)
            {
                renderer.SetCluster(new DataClusterIGC { ClusterId = 1058 });
                var objects = (System.Collections.ICollection)typeof(DistantObjectRenderer)
                    .GetField("_objects", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(renderer)!;
                if (batch.RawOpens != i+1 || renderer.LibraryCount != i+1 || renderer.LibraryReady != (i == 5) ||
                    (i < 5 ? objects.Count != 0 : objects.Count == 0))
                    throw new InvalidDataException("Painting batch did not upload one at a time and reveal atomically");
                states.Add(new { step = i+1, batch.RawOpens, renderer.LibraryCount, renderer.LibraryReady, objects = objects.Count });
            }
            renderer.SetCluster(new DataClusterIGC { ClusterId = 1057 });
            if (batch.RawOpens != 6) throw new InvalidDataException("Ready paintings reloaded on sector change");
            results.Add(new { mode = "six-paintings", states });
        }
        return results;
    }
    private sealed class PaintingBatchAssets : IAssetSource
    {
        private readonly Dictionary<string, byte[]> _files = new();
        public int RawOpens { get; private set; }
        public PaintingBatchAssets()
        {
            for (int i = 0; i < 6; i++)
            {
                string source = $"p589obj/fixture-{i}.png";
                var hash = GalaxyAtlas.SourceHash([(source, new byte[] { (byte)i })]);
                using var file = new MemoryStream(); PremultipliedTexture.Write(file, new(1,1,[3,1,0,7]), hash);
                _files.Add(PremultipliedTexture.AssetName(source,hash), file.ToArray());
            }
        }
        public bool Exists(string path) => _files.ContainsKey(path);
        public IEnumerable<string> Enumerate(string directory) => _files.Keys;
        public Stream OpenRead(string path) { RawOpens++; return new MemoryStream(_files[path]); }
    }
    private sealed class PaintingCaseAssets : IAssetSource
    {
        private const string Source = "p589obj/fixture.png";
        private readonly string _mode, _name;
        private readonly byte[] _png, _raw;
        public int RawOpens { get; private set; }
        public int PngOpens { get; private set; }
        public PaintingCaseAssets(string mode)
        {
            _mode = mode; _png = RgbPng.Encode(1,1,[120,60,30,7]);
            var hash = GalaxyAtlas.SourceHash([(Source, _png)]); _name = PremultipliedTexture.AssetName(Source, hash);
            using var raw = new MemoryStream(); PremultipliedTexture.Write(raw, new(1,1,[3,1,0,7]), hash); _raw = raw.ToArray();
            if (mode == "invalid") _raw[8] = 255;
        }
        public bool Exists(string path) => path == Source || (_mode != "missing" && path == _name);
        public IEnumerable<string> Enumerate(string directory) => _mode == "png-only" ? [Source] : [Source, _name];
        public Stream OpenRead(string path)
        {
            if (path == Source) { PngOpens++; return new MemoryStream(_png); }
            RawOpens++; if (_mode == "missing") throw new FileNotFoundException("Proof missing painting");
            return new MemoryStream(_raw);
        }
    }
#endif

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
