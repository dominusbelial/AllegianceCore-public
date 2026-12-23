// DW1 — the "check" mode: proves on a real GL context, without any artwork or pack, that
//   - all four worn techniques link, and at zero wear match their stock technique (≤ 1/255);
//   - full wear changes the picture, and the output alpha is the draw's opacity, never a mask;
//   - a masked colour map uploaded as opaque blends exactly like one whose alpha is 1.
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal sealed class GlCheck : Game
{
    private const int Size = 64;
    public GlCheck() => _ = new GraphicsDeviceManager(this)
        { PreferredBackBufferWidth = Size, PreferredBackBufferHeight = Size, GraphicsProfile = GraphicsProfile.HiDef };

    public void Check(string shader, string work)
    {
        RunOneFrame();
        using var target = new RenderTarget2D(GraphicsDevice, Size, Size, false, SurfaceFormat.Color, DepthFormat.None);
        CheckTechniques(shader, target);
        CheckOpaque(work, target);
        Console.WriteLine("DW1_GL_PASS");
    }

    private void CheckTechniques(string shader, RenderTarget2D target)
    {
        using var effect = new Effect(GraphicsDevice, File.ReadAllBytes(shader));
        var random = new Random(1);
        Texture2D Map(Func<int, Color> texel)
        {
            var map = new Texture2D(GraphicsDevice, Size, Size);
            map.SetData(Enumerable.Range(0, Size * Size).Select(texel).ToArray());
            return map;
        }
        int Next() => random.Next(256);
        using var basecolor = Map(_ => new Color(Next(), Next(), Next(), Next()));
        using var normal = Map(_ => new Color(random.Next(96, 160), random.Next(96, 160), 240, 255));
        using var metal = Map(_ => new Color(Next(), 0, 0, 255));
        using var rough = Map(_ => new Color(Next(), 0, 0, 255));
        using var emission = Map(i => i % 5 == 0 ? new Color(Next(), Next(), Next(), Next()) : new Color(0, 0, 0, Next()));
        void Set(string name, float value) => effect.Parameters[name].SetValue(value);
        effect.Parameters["BaseMap"].SetValue(basecolor);
        effect.Parameters["NormalMap"].SetValue(normal);
        effect.Parameters["MetalMap"].SetValue(metal);
        effect.Parameters["RoughMap"].SetValue(rough);
        effect.Parameters["EmissionMap"].SetValue(emission);
        effect.Parameters["World"].SetValue(Matrix.Identity);
        effect.Parameters["WorldViewProj"].SetValue(Matrix.Identity);
        effect.Parameters["NormalMatrix"].SetValue(Matrix.Identity);
        effect.Parameters["CameraPosition"].SetValue(new Vector3(0.3f, 0.2f, 2f));
        effect.Parameters["KeyDirection"].SetValue(Vector3.Normalize(new(-1f, -1f, -1f)));
        effect.Parameters["KeyColor"].SetValue(new Vector3(0.9f, 0.85f, 0.8f));
        effect.Parameters["AltDirection"].SetValue(Vector3.Normalize(new(1f, 1f, -0.5f)));
        effect.Parameters["AltColor"].SetValue(new Vector3(0.15f, 0.2f, 0.3f));
        effect.Parameters["Ambient"].SetValue(new Vector3(0.32f, 0.34f, 0.36f));
        effect.Parameters["FlashPositions"].SetValue(new[] { new Vector4(0.2f, 0.1f, 1f, 4f), default, default, default });
        effect.Parameters["FlashColors"].SetValue(new[] { new Vector4(0.9f, 0.6f, 0.3f, 1f), default, default, default });
        Set("RoughnessScale", 0.9f); Set("RoughnessBias", 0.05f); Set("RoughnessMin", 0.2f); Set("RoughnessMax", 0.95f);
        Set("MetallicGain", 0.8f); Set("MetallicDeadband", 0.1f); Set("MetallicMin", 0f); Set("MetallicMax", 0.9f);
        Set("AmbientMetalFloor", 0.6f); Set("Exposure", 1.05f); Set("TonemapThreshold", 0.8f); Set("TonemapSlope", 0.4f);
        Set("EnvSheen", 0.5f);
        PbrVertex Corner(float x, float y) => new()
        {
            Position = new(x, y, 0f), Normal = Vector3.Backward, TexCoord = new((x + 1f) / 2f, (1f - y) / 2f), Tangent = new(1f, 0f, 0f, 1f),
        };
        PbrVertex[] quad = [Corner(-1, 1), Corner(1, 1), Corner(-1, -1), Corner(1, -1)];
        Color[] Draw(string technique, Vector4 wear)
        {
            effect.CurrentTechnique = effect.Techniques[technique] ?? throw new InvalidOperationException("no technique " + technique);
            effect.Parameters["WearLook"].SetValue(wear);
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.Clear(Color.Transparent);
            GraphicsDevice.BlendState = BlendState.Opaque;
            GraphicsDevice.DepthStencilState = DepthStencilState.None;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            effect.CurrentTechnique.Passes[0].Apply();
            for (int i = 0; i < 5; i++) GraphicsDevice.SamplerStates[i] = SamplerState.PointClamp;
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleStrip, quad, 0, 2);
            GraphicsDevice.SetRenderTarget(null);
            return Read(target);
        }
        foreach (string technique in new[] { "NativePbr", "EffectLitPbr", "NativePbrHdr", "EffectLitPbrHdr" })
            foreach (float compressed in new[] { 0f, 1f })
                foreach (float opacity in new[] { 1f, 0.4f })
                {
                    Set("CompressedMaps", compressed);
                    Set("Opacity", opacity);
                    var stock = Draw(technique, default);
                    int zero = Difference(stock, Draw(technique + "Worn", default));
                    var full = Draw(technique + "Worn", Vector4.One);
                    int worn = Difference(stock, full);
                    int alpha = (int)MathF.Round(opacity * 255f);
                    Console.WriteLine($"DW1_TECHNIQUE {technique} compressed={compressed} opacity={opacity} zero-wear={zero} full-wear={worn}");
                    if (stock.Max(c => c.R) == 0) throw new InvalidOperationException(technique + " drew nothing");
                    if (zero > 1) throw new InvalidOperationException(technique + "Worn differs from stock at zero wear");
                    if (worn < 30) throw new InvalidOperationException(technique + "Worn shows no wear");
                    if (full.Any(c => Math.Abs(c.A - alpha) > 1)) throw new InvalidOperationException(technique + "Worn wrote a mask as opacity");
                }
    }

    private void CheckOpaque(string work, RenderTarget2D target)
    {
        var gl = HdCompressedUpload.TryCreate() ?? throw new InvalidOperationException("no compressed upload");
        string masked = Path.Combine(work, "masked.dds"), solid = Path.Combine(work, "solid.dds");
        WriteBc3(masked, 0x40); WriteBc3(solid, 0xFF);
        using var sprites = new SpriteBatch(GraphicsDevice);
        Color[] Blend(Texture2D texture, BlendState blend)
        {
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.Clear(Color.White);
            sprites.Begin(blendState: blend);
            sprites.Draw(texture, new Rectangle(0, 0, Size, Size), Color.White);
            sprites.End();
            GraphicsDevice.SetRenderTarget(null);
            return Read(target);
        }
        Texture2D Stream(string path, bool opaque)
        {
            var maps = new[] { HdDds.Read(path, "basecolor") };
            var streamed = new HdCompressedUpload.Streamed(gl, GraphicsDevice, maps, [0], colorSrgb: false, opaque);
            streamed.Allocate(0);
            using var file = File.OpenRead(path);
            foreach (var slice in HdSlicePlan.Build(maps, [0]).Slices)
            {
                var bytes = new byte[slice.Bytes];
                file.Position = slice.Offset;
                file.ReadExactly(bytes);
                streamed.Upload(slice, bytes);
                if (slice.EndsLevel) streamed.SetFinestLevel(0, slice.Level);
            }
            return streamed.Textures[0];
        }
        foreach (var (name, load) in new (string, Func<string, bool, Texture2D>)[]
        {
            ("load", (path, opaque) => gl.Load(GraphicsDevice, path, HdDds.Read(path, "basecolor"), 0, colorSrgb: false, opaque)),
            ("stream", Stream),
        })
            foreach (var blend in new[] { BlendState.NonPremultiplied, BlendState.AlphaBlend })
            {
                using var reference = load(solid, false);
                using var opaque = load(masked, true);
                using var raw = load(masked, false);
                var expected = Blend(reference, blend);
                int safe = Difference(expected, Blend(opaque, blend)), unsafeDifference = Difference(expected, Blend(raw, blend));
                Console.WriteLine($"DW1_OPAQUE {name} {blend.Name} opaque={safe} without={unsafeDifference}");
                if (safe != 0) throw new InvalidOperationException("a masked colour map blends as see-through");
                if (unsafeDifference == 0) throw new InvalidOperationException("the check cannot see a see-through map");
            }
    }

    /// <summary>A flat red BC3 texture with one alpha value.</summary>
    private static void WriteBc3(string path, byte alpha)
    {
        const int levels = 7;
        using var writer = new BinaryWriter(File.Create(path));
        var header = new byte[148];
        void U(int offset, uint value) => BitConverter.TryWriteBytes(header.AsSpan(offset), value);
        "DDS "u8.CopyTo(header);
        U(4, 124); U(8, 0x000A1007); U(12, Size); U(16, Size); U(20, Size * Size); U(28, levels);
        U(76, 32); U(80, 4); U(84, 0x30315844); U(108, 0x401008); U(128, 78); U(132, 3); U(140, 1);
        writer.Write(header);
        for (int level = 0; level < levels; level++)
        {
            int blocks = (Math.Max(1, Size >> level) + 3) / 4;
            for (int i = 0; i < blocks * blocks; i++)
                writer.Write([alpha, alpha, 0, 0, 0, 0, 0, 0, 0x00, 0x90, 0x00, 0x90, 0, 0, 0, 0]);
        }
    }

    private static Color[] Read(RenderTarget2D target)
    {
        var pixels = new Color[Size * Size];
        target.GetData(pixels);
        return pixels;
    }

    private static int Difference(Color[] a, Color[] b) => a.Zip(b, (x, y) => Math.Max(Math.Max(Math.Abs(x.R - y.R), Math.Abs(x.G - y.G)),
        Math.Max(Math.Abs(x.B - y.B), Math.Abs(x.A - y.A)))).Max();
}
