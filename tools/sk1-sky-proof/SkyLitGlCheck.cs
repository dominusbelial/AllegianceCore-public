using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Sim = Allegiance.Core.Collision.Vector3;

/// <summary>SK2 — what only a graphics card can show: the sky shader links and equals the stock one without a sky, a surface gets the same light from
/// the HD shader and from BasicEffect in every direction, and the reflection stays small, next to the sun's edge too.</summary>
internal sealed class SkyLitGlCheck : Game
{
    private const int Size = 8;
    private int _bad;
    private Texture2D? _paint, _lights;
    private Vector4 _wear;
    private Effect _stock = null!, _sky = null!;
    private BasicEffect _basic = null!;
    private RenderTarget2D _target = null!;
    private Texture2D _base = null!, _flat = null!, _black = null!, _white = null!, _rough = null!;
    public SkyLitGlCheck() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64, GraphicsProfile = GraphicsProfile.HiDef };

    private void Must(bool good, string what) { Console.WriteLine($"[check] {(good ? "ok  " : "FAIL")} {what}"); if (!good) _bad++; }

    private Texture2D Plain(Color c) { var t = new Texture2D(GraphicsDevice, 1, 1); t.SetData([c]); return t; }

    public int Check()
    {
        RunOneFrame();
        string shaders = Path.Combine(AppContext.BaseDirectory, "Content/Shaders");
        _stock = new(GraphicsDevice, File.ReadAllBytes(Path.Combine(shaders, "NativePbr.ogl.mgfxo")));
        _sky = new(GraphicsDevice, File.ReadAllBytes(Path.Combine(shaders, "NativePbrSky.ogl.mgfxo")));
        _basic = new(GraphicsDevice);
        _target = new(GraphicsDevice, Size, Size, false, SurfaceFormat.Vector4, DepthFormat.None);
        (_base, _flat, _black, _white, _rough) = (Plain(new Color(120, 110, 100)), Plain(new Color(128, 128, 255)), Plain(Color.Black), Plain(Color.White), Plain(new Color(150, 150, 150)));

        var native = SectorLighting.FromCluster([0.3f, -0.5f, 0.8f], 0xffffaaaa);
        var toward = Vector3.Normalize(new(-0.7f, 0.2f, 0.4f));
        var lit = native with
        {
            Ambient = new(0.27f, 0.23f, 0.24f), AltColor = new(0.55f, 0.46f, 0.47f),
            Sky = new SkyFill(new Sim(toward.X, toward.Y, toward.Z), new Sim(0.4f, 0.22f, 0.24f), new Sim(0.56f, 0.5f, 0.51f), HullLight.Reflection),
        };
        var normals = new List<Vector3>();
        for (int i = 0; i < 40; i++)
        {
            float z = 1 - (2 * i + 1) / 40f, a = i * 2.399963f, r = MathF.Sqrt(1 - z * z);
            normals.Add(new(r * MathF.Cos(a), r * MathF.Sin(a), z));
        }

        foreach (string technique in new[] { "NativePbr", "EffectLitPbr", "NativePbrHdr", "EffectLitPbrHdr" })
        {
            float same = normals.Max(n => Far(Hd(_stock, technique, native, n, _white, default), Hd(_sky, technique + "Sky", native, n, _white, default)));
            Must(same < 0.0025f, $"{technique}: without a sky at most {same * 255:0.0}/255 from the stock shader");
        }

        // DW1's wear: seams, edges and molten cracks as the stock worn shader draws them.
        using var worn = Plain(new Color(120, 110, 100, 235)); using var seams = Plain(new Color(0, 0, 0, 140));
        (_paint, _lights, _wear) = (worn, seams, new Vector4(0.8f, 0.7f, 0.5f, 0.6f));
        foreach (string technique in new[] { "NativePbr", "NativePbrHdr" })
        {
            float same = normals.Max(n => Far(Hd(_stock, technique + "Worn", native, n, _white, default), Hd(_sky, technique + "Sky", native, n, _white, default)));
            float differs = normals.Max(n => Far(Hd(_stock, technique, native, n, _white, default), Hd(_sky, technique + "Sky", native, n, _white, default)));
            Must(same < 0.0025f && differs > 0.02f, $"{technique}: a worn hull at most {same * 255:0.0}/255 from the stock worn shader");
        }
        (_paint, _lights, _wear) = (null, null, default);

        // What the sky adds to a surface that is not metal: the same from both ways of drawing, and as HullLight.Fill says.
        float apart = 0, wrong = 0, most = 0;
        foreach (var n in normals)
        {
            Vector3 hd = Hd(_sky, "NativePbrSky", lit, n, _black, default) - Hd(_sky, "NativePbrSky", lit with { Sky = lit.Sky!.Value with { Colour = default } }, n, _black, default);
            Vector3 classic = Classic(lit, n) - Classic(lit with { Sky = lit.Sky!.Value with { Colour = default } }, n);
            apart = Math.Max(apart, Far(hd, classic)); most = Math.Max(most, hd.X);
            var fill = HullLight.Fill(lit, new(n.X, n.Y, n.Z), raised: true);
            var key = new Vector3(native.KeyColor.X, native.KeyColor.Y, native.KeyColor.Z) * Math.Max(0, Vector3.Dot(n, new(-native.KeyDirection.X, -native.KeyDirection.Y, -native.KeyDirection.Z)));
            var white = new Vector3(fill.X, fill.Y, fill.Z) + key;   // per pixel and into a float target nothing clips
            wrong = Math.Max(wrong, Far(Classic(lit, n), white * new Vector3(120, 110, 100) / 255f));
        }
        Must(apart < 0.006f && most > 0.1f, $"the sky's light on 40 directions, HD shader against BasicEffect: at most {apart * 255:0.0}/255 apart (it adds up to {most * 255:0}/255)");
        Must(wrong < 0.006f, $"BasicEffect draws the light HullLight.Fill describes: at most {wrong * 255:0.0}/255 off");

        // The reflection, on bare metal in the strongest light, over every direction of surface and cloud.
        float shine = 0, white1 = 0, white0 = 0;
        var dark = lit with { KeyColor = default };
        foreach (string technique in new[] { "NativePbrSky", "NativePbrHdrSky" })
            foreach (var n in normals.Where(n => n.Z > 0.05f))
                foreach (var side in normals)
                {
                    var sky = dark with { Sky = dark.Sky!.Value with { Toward = new(side.X, side.Y, side.Z), Colour = new(0.45f, 0.25f, 0.27f) } };
                    var off = sky with { Sky = sky.Sky!.Value with { Reflection = 0 } };
                    var rim = new Vector3(SunLimits.MaxRim);
                    // The cloud is at least 56 degrees from the sun, which is straight behind the hull when it has an edge.
                    Vector3 with = Hd(_sky, technique, sky, n, _white, default), without = Hd(_sky, technique, off, n, _white, default);
                    shine = Math.Max(shine, Far(with, without));
                    if (side.Z > -SectorLook.MaxSunCosine) white1 = Math.Max(white1, Least(Hd(_sky, technique, sky, n, _white, rim)));
                    if (side.Z > -SectorLook.MaxSunCosine) white0 = Math.Max(white0, Least(Hd(_sky, technique, off, n, _white, rim)));
                }
        Must(shine is > 0.02f and < 0.25f, $"the reflection adds at most {shine:0.00} to bare metal");
        Must(white1 - white0 < 0.08f && white1 < 1f, $"next to the strongest edge the weakest channel reaches {white1:0.00}, without the reflection {white0:0.00}");

        Console.WriteLine(_bad == 0 ? "SK2_GL_PASS" : "SK2_GL_FAIL");
        return _bad == 0 ? 0 : 1;
    }

    private static float Far(Vector3 a, Vector3 b) => Math.Max(Math.Abs(a.X - b.X), Math.Max(Math.Abs(a.Y - b.Y), Math.Abs(a.Z - b.Z)));
    private static float Least(Vector3 c) => Math.Min(c.X, Math.Min(c.Y, c.Z));

    /// <summary>A face with this normal, seen from +Z: the picture's middle.</summary>
    private Vector3 Draw(Effect e, Vector3 normal)
    {
        var across = Vector3.Normalize(Vector3.Cross(Math.Abs(normal.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, normal));
        PbrVertex Corner(float x, float y) => new() { Position = new(x, y, 0), Normal = normal, TexCoord = new(0.5f), Tangent = new(across, 1) };
        GraphicsDevice.SetRenderTarget(_target);
        GraphicsDevice.BlendState = BlendState.Opaque; GraphicsDevice.DepthStencilState = DepthStencilState.None; GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        e.CurrentTechnique.Passes[0].Apply();
        GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleStrip, new[] { Corner(-1, 1), Corner(1, 1), Corner(-1, -1), Corner(1, -1) }, 0, 2);
        GraphicsDevice.SetRenderTarget(null);
        var pixels = new Vector4[Size * Size];
        _target.GetData(pixels);
        var c = pixels[Size * Size / 2 + Size / 2];
        return new(c.X, c.Y, c.Z);
    }

    private Vector3 Classic(SectorLighting light, Vector3 normal)
    {
        SectorLightingEffect.Apply(_basic, light);
        _basic.AmbientLightColor = HullLight.ShipAmbient(light);
        _basic.PreferPerPixelLighting = true;
        (_basic.Texture, _basic.TextureEnabled) = (_base, true);
        return Draw(_basic, normal);
    }

    private Vector3 Hd(Effect e, string technique, SectorLighting light, Vector3 normal, Texture2D metal, Vector3 rim)
    {
        var l = SectorLightingEffect.Derive(light);
        foreach (var (name, map) in new[] { ("BaseMap", _paint ?? _base), ("NormalMap", _flat), ("MetalMap", metal), ("RoughMap", _rough), ("EmissionMap", _lights ?? _black) }) e.Parameters[name].SetValue(map);
        foreach (string name in new[] { "World", "WorldViewProj", "NormalMatrix" }) e.Parameters[name].SetValue(Matrix.Identity);
        e.Parameters["CameraPosition"].SetValue(new Vector3(0, 0, 50));
        e.Parameters["KeyDirection"].SetValue(l.KeyDirection); e.Parameters["KeyColor"].SetValue(l.KeyColor);
        e.Parameters["AltDirection"].SetValue(l.AltDirection); e.Parameters["AltColor"].SetValue(l.AltColor);
        e.Parameters["Ambient"].SetValue(HullLight.ShipAmbient(light));
        e.Parameters["FlashPositions"].SetValue(new Vector4[4]); e.Parameters["FlashColors"].SetValue(new Vector4[4]);
        // No shoulder below white, so that the sums can be compared.
        foreach (var (name, value) in new[] { ("Opacity", 1f), ("CompressedMaps", 0f), ("RoughnessScale", 1f), ("RoughnessBias", 0f), ("RoughnessMin", 0.2f), ("RoughnessMax", 1f), ("MetallicGain", 1f), ("MetallicDeadband", 0f),
            ("MetallicMin", 0f), ("MetallicMax", 1f), ("AmbientMetalFloor", 1f), ("Exposure", 1f), ("TonemapThreshold", 1f), ("TonemapSlope", 0.4f), ("EnvSheen", 0f) }) e.Parameters[name].SetValue(value);
        e.Parameters["WearLook"].SetValue(_wear);
        if (e == _sky)
        {
            e.Parameters["SunRimToward"].SetValue(new Vector4(0, 0, -1, 0)); e.Parameters["SunRimColour"].SetValue(new Vector4(rim, 0));
            e.Parameters["SkyToward"].SetValue(light.Sky is { } s ? new Vector4(s.Toward.X, s.Toward.Y, s.Toward.Z, s.Reflection) : Vector4.Zero);
            e.Parameters["SkyColour"].SetValue(light.Sky is { } c ? new Vector4(c.Colour.X, c.Colour.Y, c.Colour.Z, 0) : Vector4.Zero);
        }
        e.CurrentTechnique = e.Techniques[technique] ?? throw new InvalidOperationException("no technique " + technique);
        return Draw(e, normal);
    }
}
