using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

/// <summary>SU1 — what only a graphics card can show: the covered share goes smoothly from 0 to 1, the core is brighter than white and nothing else
/// has an edge, the sun shaders link and equal the stock ones where no edge falls, and a frame allocates nothing.</summary>
internal sealed class SunGlCheck : Game
{
    private int _bad;
    public SunGlCheck() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64, GraphicsProfile = GraphicsProfile.HiDef };

    public int Check()
    {
        RunOneFrame();
        CheckCover();
        CheckPicture();
        CheckRims();
        CheckGlimpse();
        Console.WriteLine(_bad == 0 ? "SU1_GL_PASS" : "SU1_GL_FAIL");
        return _bad == 0 ? 0 : 1;
    }

    private void Must(bool good, string what) { Console.WriteLine($"[check] {(good ? "ok  " : "FAIL")} {what}"); if (!good) _bad++; }

    private static float Value(Texture2D texel) { var v = new HalfVector4[1]; texel.GetData(v); return v[0].ToVector4().X; }

    private void CheckCover()
    {
        using var test = new SunOcclusion(GraphicsDevice);
        using var batch = new SpriteBatch(GraphicsDevice);
        using var white = new Texture2D(GraphicsDevice, 1, 1);
        white.SetData([Color.White]);
        void Cover(Rectangle part, float seconds = 10f)
        {
            test.Begin();
            batch.Begin();
            batch.Draw(white, part, Color.Black);
            batch.End();
            test.End(seconds);
        }
        const int size = SunOcclusion.Size;
        var seen = new List<float>();
        for (int column = 0; column <= size; column++) { Cover(new(0, 0, column, size)); seen.Add(Value(test.Visible)); }
        Must(Math.Abs(seen[0] - 1f) < 0.01f && seen[^1] < 0.005f, $"uncovered {seen[0]:0.000}, covered {seen[^1]:0.000}");
        Must(Math.Abs(seen[size / 2] - 0.5f) < 0.02f, $"half covered {seen[size / 2]:0.000}");
        var steps = seen.Zip(seen.Skip(1), (a, b) => a - b).ToArray();
        Must(steps.Min() >= -0.002f && steps.Max() < 0.08f, $"33 steps, each between {steps.Min():0.000} and {steps.Max():0.000}");
        Must(Math.Abs(Value(test.VisibleWide) - SunOcclusion.WideFloor) < 0.01f, $"wide glow behind a full cover {Value(test.VisibleWide):0.00}");
        // A rock of a tenth of the sun's width right in the middle.
        Cover(new(0, 0, 0, 0));
        Cover(new(size / 2 - 1, size / 2 - 1, 2, 2));
        Must(Value(test.Visible) is > 0.95f and < 1f, $"a small rock leaves {Value(test.Visible):0.000}");
        // Something fast covers all of it: at 60 frames a second no frame jumps.
        Cover(new(0, 0, 0, 0));
        float last = Value(test.Visible), most = 0;
        for (int i = 0; i < 60; i++) { Cover(new(0, 0, size, size), 1f / 60f); float now = Value(test.Visible); most = Math.Max(most, last - now); last = now; }
        Must(most < 0.17f && last < 0.01f, $"a sudden cover: largest change in a frame {most:0.000}, after a second {last:0.000}");

        // The strength may not depend on the frame time: 240, 60 and 15 frames a second, and a mix of them.
        Cover(new(0, 0, 0, 0));
        var free = new List<float>();
        foreach (float step in new[] { 1f / 240f, 1f / 60f, 1f / 15f, 1f / 240f, 0f })
        {
            for (int i = 0; i < 300; i++) { Cover(new(0, 0, 0, 0), step); if (i % 50 == 49) { free.Add(Value(test.Visible)); free.Add(Value(test.VisibleWide)); } }
        }
        Must(free.Min() > 0.98f && free.Max() < 1.02f, $"an uncovered sun at any frame rate: {free.Min():0.000} to {free.Max():0.000}");

        using var sun = new SunRenderer(GraphicsDevice) { Visibility = test.Visible, WideVisibility = test.VisibleWide };
        var look = Look();
        var view = Matrix.CreateLookAt(Vector3.Zero, Vector3.UnitX, Vector3.UnitZ);
        var projection = Matrix.CreatePerspectiveFieldOfView(1f, 1f, 0.5f, 100000f);
        void Frame()
        {
            test.Begin(); test.End(1f / 60f);
            GraphicsDevice.SetRenderTarget(null);
            var sky = new SkyDraw(view, projection, look, null);
            sun.DrawDisc(sky); sun.DrawGlow(sky); sun.DrawVeil(view, projection, look);
            sun.DrawShade(new(20, 20), 10, 0.4f, GraphicsDevice.Viewport);
        }
        for (int i = 0; i < 20; i++) Frame();
        long least = long.MaxValue;
        for (int round = 0; round < 5; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) Frame();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Must(least == 0, $"20 frames allocate {least} bytes");
    }

    private static SectorLook Look() => new(1, 12345, System.Numerics.Vector3.UnitX, true, new(1f, 0.44f, 0.44f), new(0.25f, 0.5f, 1f), new(0.7f, 0.5f, 1f), 1f, SkyFamily.Wisps, -System.Numerics.Vector3.UnitX);

    private void CheckPicture()
    {
        const int size = 512;
        using var sun = new SunRenderer(GraphicsDevice);
        var look = Look();
        foreach (var format in new[] { SurfaceFormat.HalfVector4, SurfaceFormat.Color })
        {
            using var target = new RenderTarget2D(GraphicsDevice, size, size, false, format, DepthFormat.None);
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.Clear(Color.Black);
            GraphicsDevice.DepthStencilState = DepthStencilState.None; GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            const float height = 1f;
            var sky = new SkyDraw(Matrix.CreateLookAt(Vector3.Zero, Vector3.UnitX, Vector3.UnitZ), Matrix.CreatePerspectiveFieldOfView(height, 1f, 0.5f, 100000f), look, null);
            sun.DrawDisc(sky); sun.DrawGlow(sky);
            GraphicsDevice.SetRenderTarget(null);
            var line = new Vector3[size / 2];
            if (format == SurfaceFormat.Color) { var all = new Color[size * size]; target.GetData(all); for (int i = 0; i < line.Length; i++) line[i] = all[size / 2 * size + size / 2 + i].ToVector3(); }
            else { var all = new HalfVector4[size * size]; target.GetData(all); for (int i = 0; i < line.Length; i++) { var v = all[size / 2 * size + size / 2 + i].ToVector4(); line[i] = new(v.X, v.Y, v.Z); } }
            bool falls = Enumerable.Range(1, line.Length - 1).All(i => line[i].X <= line[i - 1].X + 0.003f);
            Must(falls, $"{format}: from the middle outward it only gets darker (no ring)");
            if (format == SurfaceFormat.Color) { Must(line[0] == Vector3.One, $"without HDR the middle is {line[0]}"); continue; }
            Must(line[0].X > 4f && line[0].Z / line[0].X > 0.7f, $"middle {line[0].X:0.0} {line[0].Y:0.0} {line[0].Z:0.0}");
            // The same numbers as the description promises to the readability check.
            float worst = 0;
            for (int i = 40; i < line.Length; i++)
            {
                float degrees = MathHelper.ToDegrees(MathF.Atan((i + 0.5f) / (size / 2f) * MathF.Tan(height / 2)));
                var promised = look.Sun.Shown(degrees, SunGlare.Normal);
                worst = Math.Max(worst, Math.Max(Math.Abs(promised.X - line[i].X), Math.Abs(promised.Z - line[i].Z)));
            }
            Must(worst < 0.02f, $"drawn and described glow differ by {worst:0.000} at most");
        }
    }

    private void CheckRims()
    {
        const int size = 32;
        string shaders = Path.Combine(AppContext.BaseDirectory, "Content/Shaders");
        using var stock = new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine(shaders, "NativePbr.ogl.mgfxo")));
        using var withSun = new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine(shaders, "NativePbrSun.ogl.mgfxo")));
        using var target = new RenderTarget2D(GraphicsDevice, size, size, false, SurfaceFormat.Color, DepthFormat.None);
        using var map = new Texture2D(GraphicsDevice, 2, 2);
        map.SetData([new Color(90, 120, 130, 255), new Color(140, 128, 240, 255), new Color(60, 90, 200, 255), new Color(20, 150, 90, 255)]);
        var toward = new Vector3(0, 0, -1);
        var rim = new SunRim(toward, new(0.6f, 0.5f, 0.4f));
        // A surface seen almost from its edge, with the sun straight behind it.
        Color[] Draw(Effect e, string technique, float tilt, Vector3 colour)
        {
            foreach (string name in new[] { "BaseMap", "NormalMap", "MetalMap", "RoughMap", "EmissionMap" }) e.Parameters[name].SetValue(map);
            foreach (string name in new[] { "World", "WorldViewProj", "NormalMatrix" }) e.Parameters[name].SetValue(Matrix.Identity);
            e.Parameters["CameraPosition"].SetValue(new Vector3(0, 0, 50));
            e.Parameters["KeyDirection"].SetValue(Vector3.Normalize(new(-1, -1, -1))); e.Parameters["KeyColor"].SetValue(new Vector3(0.5f, 0.4f, 0.3f));
            e.Parameters["AltDirection"].SetValue(Vector3.UnitY); e.Parameters["AltColor"].SetValue(new Vector3(0.1f, 0.15f, 0.2f)); e.Parameters["Ambient"].SetValue(new Vector3(0.2f));
            e.Parameters["FlashPositions"].SetValue(new[] { new Vector4(0.2f, 0.1f, 1f, 4f), default, default, default });
            e.Parameters["FlashColors"].SetValue(new[] { new Vector4(0.1f, 0.05f, 0.02f, 1f), default, default, default });
            foreach (var (name, value) in new[] { ("Opacity", 1f), ("CompressedMaps", 0f), ("RoughnessScale", 1f), ("RoughnessBias", 0f), ("RoughnessMin", 0.2f), ("RoughnessMax", 1f), ("MetallicGain", 0.5f), ("MetallicDeadband", 0.1f),
                ("MetallicMin", 0f), ("MetallicMax", 0.9f), ("AmbientMetalFloor", 0.6f), ("Exposure", 1f), ("TonemapThreshold", 0.8f), ("TonemapSlope", 0.4f), ("EnvSheen", 0f) }) e.Parameters[name].SetValue(value);
            if (e == withSun)
            {
                e.Parameters["WearLook"].SetValue(Vector4.Zero);
                e.Parameters["SunRimToward"].SetValue(new Vector4(toward, 0)); e.Parameters["SunRimColour"].SetValue(new Vector4(colour, 0));
            }
            var normal = Vector3.Normalize(new(MathF.Sin(tilt), 0, MathF.Cos(tilt)));
            PbrVertex Corner(float x, float y) => new() { Position = new(x, y, 0), Normal = normal, TexCoord = new((x + 1) / 2, (1 - y) / 2), Tangent = new(0, 1, 0, 1) };
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.BlendState = BlendState.Opaque; GraphicsDevice.DepthStencilState = DepthStencilState.None; GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            e.CurrentTechnique = e.Techniques[technique] ?? throw new InvalidOperationException("no technique " + technique);
            e.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleStrip, new[] { Corner(-1, 1), Corner(1, 1), Corner(-1, -1), Corner(1, -1) }, 0, 2);
            GraphicsDevice.SetRenderTarget(null);
            var pixels = new Color[size * size];
            target.GetData(pixels);
            return pixels;
        }
        static int Apart(Color[] a, Color[] b) => a.Zip(b, (x, y) => Math.Max(Math.Abs(x.R - y.R), Math.Max(Math.Abs(x.G - y.G), Math.Abs(x.B - y.B)))).Max();
        foreach (string technique in new[] { "NativePbr", "EffectLitPbr", "NativePbrHdr", "EffectLitPbrHdr" })
        {
            float tilt = 1.4f;
            var plain = Draw(stock, technique, tilt, default);
            int none = Apart(plain, Draw(withSun, technique + "Sun", tilt, default)), face = Apart(Draw(stock, technique, 0f, default), Draw(withSun, technique + "Sun", 0f, rim.Colour));
            var lit = Draw(withSun, technique + "Sun", tilt, rim.Colour);
            var expected = rim.At(Vector3.Normalize(new(MathF.Sin(tilt), 0, MathF.Cos(tilt))), Vector3.UnitZ);
            float wrong = plain.Zip(lit, (a, b) => b.R == 255 ? 0f : Math.Abs((b.R - a.R) / 255f - expected.X)).Max();
            Must(plain.Max(c => c.R) > 0 && none <= 1 && face <= 1 && wrong < 0.03f, $"{technique}: without edge {none}/255 from stock, facing the viewer {face}/255, edge {expected.X:0.00} as computed within {wrong:0.000}");
        }
    }

    // The real renderer of the look through an aleph, turned straight at the sun of the sector behind it.
    private void CheckGlimpse()
    {
        using var sky = new ProceduralSkyRenderer(GraphicsDevice, small: true);
        using var sun = new SunRenderer(GraphicsDevice) { Glare = SunGlare.Normal };
        using var glimpse = new AlephGlimpseRenderer(GraphicsDevice, () => sky);
        var cluster = new Allegiance.Core.DataClusterIGC(12345, [-1f, 0.2f, 0.1f], 0xffff7070, 0, 0, 7, 0, 100, "sun", "", "", 0, 0, 0, true, false);
        var sunward = SectorLook.From(cluster).SunDirection;
        var toward = new Vector3(sunward.X, sunward.Y, sunward.Z);
        var ensure = typeof(AlephGlimpseRenderer).GetMethod("EnsureTarget", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var cache = typeof(AlephGlimpseRenderer).GetField("_cache", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        const int size = AlephGlimpseRenderer.TargetResolution;
        (bool Drawn, Color[] Pixels) Look(SunGlare? glare)
        {
            sky.UseSun(glare is null ? null : sun);
            sun.Glare = glare ?? SunGlare.Normal;
            glimpse.SunState = glare is { } g ? 1 + (int)g : 0;
            bool drawn = (bool)ensure.Invoke(glimpse, [sky, (short)7, cluster, toward])!;
            var entry = ((System.Collections.IDictionary)cache.GetValue(glimpse)!)[(short)7]!;
            var pixels = new Color[size * size];
            ((RenderTarget2D)entry.GetType().GetField("Target")!.GetValue(entry)!).GetData(pixels);
            return (drawn, pixels);
        }
        static int Bright(Color c) => Math.Max(c.R, Math.Max(c.G, c.B));
        sky.SetCluster(cluster);
        for (int i = 0; i < 600 && !sky.Ready(cluster); i++) Thread.Sleep(50);   // computed on other threads
        var old = Look(null);
        var (drawn, lit) = Look(SunGlare.Normal);
        int middle = Bright(lit[size / 2 * size + size / 2]), edge = 0;
        for (int i = 0; i < size; i++) edge = Math.Max(edge, new[] { lit[i], lit[(size - 1) * size + i], lit[i * size], lit[i * size + size - 1] }.Max(Bright));
        Must(drawn && middle > 240 && edge <= 1, $"look through an aleph at the sun behind it: middle {middle}, edge of the picture {edge}");
        Must(!Look(SunGlare.Normal).Drawn, "the same setting keeps the prepared picture");
        var off = Look(SunGlare.Off);
        Must(off.Drawn && off.Pixels.Sum(Bright) < lit.Sum(Bright), "glare off prepares it anew, darker");
        Must(Look(null).Drawn && Look(null).Pixels.SequenceEqual(old.Pixels), "the flag switched off brings the old picture back");
    }
}
