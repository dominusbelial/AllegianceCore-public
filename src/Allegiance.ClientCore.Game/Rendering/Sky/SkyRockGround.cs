using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NVec = System.Numerics.Vector<float>;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>The large rocks of a <see cref="PlanetGroup"/>, with craters: a few shapes, each a mesh and a cube map of the direction of its ground
/// (<c>SkyRock.fx</c>). Made on another thread from numbers alone; no art is loaded.</summary>
internal sealed class SkyRockGround
{
    public const string ShaderPath = "Content/Shaders/SkyRock.ogl.mgfxo";
    public static int Shapes => FamiliarRock.Stems.Length;
    private const int Side = 192, Border = Side + 2;

    public Vector3[] Points { get; }
    public ushort[] Triangles { get; }
    /// <summary>The same rock with fewer triangles, for small ones.</summary>
    public Vector3[] FewPoints { get; }
    public ushort[] FewTriangles { get; }
    private readonly FamiliarRock? _familiar;
    /// <summary>Its dark and its light stone.</summary>
    public (Vec Dark, Vec Bright) Colours => _colours ?? _familiar?.Colours ?? (new(0.05f, 0.04f, 0.035f), new(0.26f, 0.20f, 0.16f));
    private readonly (Vec, Vec)? _colours;
    /// <summary>For each size of the cube map, from the largest: its six faces.</summary>
    public Color[][][] Maps { get; }

    private readonly (Vec At, float Cos, float Size, float Fresh)[] _craters;
    private readonly int _seed;
    private readonly Vec _stretch;

    /// <param name="familiar">The asteroid of the game it looks like; null makes one up.</param>
    public SkyRockGround(int shape, FamiliarRock? familiar = null)
    {
        _familiar = familiar;
        var random = new SkyRandom(SkyNoise.Avalanche((uint)shape ^ 0x70C5u));
        _seed = 3100 + 17 * shape;
        _stretch = new(1f, random.Range(0.66f, 0.86f), random.Range(0.56f, 0.74f));
        _craters = new (Vec, float, float, float)[familiar is null ? 64 : 0];
        for (int i = 0; i < _craters.Length; i++)
        {
            // One or two that shape the whole rock, and many small ones.
            float size = i < 2 ? random.Range(0.42f, 0.60f) : i < 9 ? random.Range(0.17f, 0.32f) : random.Range(0.045f, 0.13f);
            _craters[i] = (random.OnSphere(), MathF.Cos(size * 1.5f), size, random.Unit());
        }
        (Points, Triangles) = Mesh(5);
        (FewPoints, FewTriangles) = Mesh(3);

        var faces = new Color[6][];
        Parallel.For(0, 6, new ParallelOptions { MaxDegreeOfParallelism = 2 }, face => faces[face] = Face(face));
        var maps = new List<Color[][]> { faces };
        for (int side = Side; side > 1; side /= 2) maps.Add([.. maps[^1].Select(f => Half(f, side))]);
        Maps = [.. maps];
    }

    /// <summary>BR1 — where a page finds the rock of this shape. Making all of them takes its only thread six seconds.</summary>
    public static string ReadyPath(int shape) => $"remodel/skyrock{shape}.sky";

    public void Write(Stream to)
    {
        using var w = new BinaryWriter(to, System.Text.Encoding.UTF8, leaveOpen: true);
        foreach (var c in new[] { Colours.Dark, Colours.Bright }) { w.Write(c.X); w.Write(c.Y); w.Write(c.Z); }
        foreach (var (points, triangles) in new[] { (Points, Triangles), (FewPoints, FewTriangles) })
        {
            w.Write(points.Length); w.Write(triangles.Length);
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(points.AsSpan()));
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(triangles.AsSpan()));
        }
        w.Write(Maps.Length);
        foreach (var level in Maps)
        {
            w.Write(level[0].Length);
            foreach (var face in level) w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(face.AsSpan()));
        }
    }

    /// <summary>As <see cref="Write"/> left it.</summary>
    public SkyRockGround(Stream from)
    {
        using var r = new BinaryReader(from, System.Text.Encoding.UTF8, leaveOpen: true);
        Vec Colour() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        T[] Many<T>(int count) where T : struct
        {
            var all = new T[count];
            from.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(all.AsSpan()));
            return all;
        }
        (Vector3[], ushort[]) Shape() { int points = r.ReadInt32(), corners = r.ReadInt32(); return (Many<Vector3>(points), Many<ushort>(corners)); }
        _craters = [];
        _colours = (Colour(), Colour());
        (Points, Triangles) = Shape();
        (FewPoints, FewTriangles) = Shape();
        Maps = new Color[r.ReadInt32()][][];
        for (int level = 0; level < Maps.Length; level++)
        {
            int texels = r.ReadInt32();
            Maps[level] = [.. Enumerable.Range(0, 6).Select(_ => Many<Color>(texels))];
        }
    }

    private (Vector3[], ushort[]) Mesh(int cuts)
    {
        var (points, triangles) = SkyBodiesRenderer.Ball(cuts);
        var high = new float[points.Count];
        Height([.. points], high, new float[points.Count]);
        for (int t = 0; t < triangles.Count; t += 3)
        {
            // Clockwise from outside.
            Vec a = points[triangles[t]], b = points[triangles[t + 1]], c = points[triangles[t + 2]];
            if (Vec.Dot(Vec.Cross(b - a, c - a), a) > 0f) (triangles[t + 1], triangles[t + 2]) = (triangles[t + 2], triangles[t + 1]);
        }
        return ([.. points.Select((p, i) => new Vector3(p.X, p.Y, p.Z) * high[i])], [.. triangles]);
    }

    private Color[] Face(int face)
    {
        // One more all round, so that the ground's direction is right at the edges too.
        var d = new Vec[Border * Border];
        for (int i = 0; i < d.Length; i++)
            d[i] = ShatterMesh.Direction(face, (i % Border - 0.5f) / Side * 2f - 1f, (i / Border - 0.5f) / Side * 2f - 1f);
        float[] high = new float[d.Length], light = new float[d.Length];
        Height(d, high, light);
        for (int i = 0; i < d.Length; i++) d[i] *= high[i];
        var texels = new Color[Side * Side];
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                int i = (y + 1) * Border + x + 1;
                var n = Vec.Normalize(Vec.Cross(d[i + 1] - d[i - 1], d[i + Border] - d[i - Border]));
                if (Vec.Dot(n, d[i]) < 0f) n = -n;
                texels[y * Side + x] = new Color(n.X * 0.5f + 0.5f, n.Y * 0.5f + 0.5f, n.Z * 0.5f + 0.5f, Math.Clamp(light[i] / 1.6f, 0f, 1f));
            }
        return texels;
    }

    private static Color[] Half(Color[] from, int side)
    {
        int half = side / 2;
        var to = new Color[Math.Max(1, half * half)];
        for (int i = 0; i < to.Length; i++)
        {
            int at = i / half * 2 * side + i % half * 2;
            Color a = from[at], b = from[at + 1], c = from[at + side], e = from[at + side + 1];
            to[i] = new Color((a.R + b.R + c.R + e.R + 2) / 4, (a.G + b.G + c.G + e.G + 2) / 4, (a.B + b.B + c.B + e.B + 2) / 4, (a.A + b.A + c.A + e.A + 2) / 4);
        }
        return to;
    }

    /// <summary>For each direction how far the ground is from the middle, and how light the stone is, about 1.</summary>
    private void Height(Vec[] d, float[] high, float[] light)
    {
        int width = NVec.Count;
        Span<float> x = stackalloc float[width], y = stackalloc float[width], z = stackalloc float[width];
        for (int from = 0; from < d.Length; from += width)
        {
            for (int k = 0; k < width; k++) { var v = d[Math.Min(from + k, d.Length - 1)]; (x[k], y[k], z[k]) = (v.X, v.Y, v.Z); }
            NVec vx = new(x), vy = new(y), vz = new(z);
            NVec At(float f, int seed, int octaves, bool ridge) => ridge ? SkyNoise.Ridge(vx * f, vy * f, vz * f, _seed + seed, octaves) : SkyNoise.Cloud(vx * f, vy * f, vz * f, _seed + seed, octaves);
            NVec broad = At(1.3f, 1, 3, false), rough = At(5.5f, 2, 5, true), grain = At(17f, 3, 4, false), patches = At(2.4f, 4, 3, false);
            for (int k = 0; k < width && from + k < d.Length; k++)
            {
                var v = d[from + k];
                float r = 1f / new Vec(v.X / _stretch.X, v.Y / _stretch.Y, v.Z / _stretch.Z).Length() * (1f + 0.20f * broad[k]);
                if (_familiar is { } known)
                {
                    // Its own picture has the craters already: what is dark there lies a little deeper.
                    float paint = known.Paint(v);
                    high[from + k] = Math.Clamp(known.Outline(v) + 0.016f * Math.Clamp(paint - 1f, -0.7f, 0.7f) + 0.016f * (rough[k] - 0.4f) + 0.006f * grain[k], 0.25f, 1.12f) * 0.97f;
                    light[from + k] = Math.Clamp(0.30f + 0.70f * paint + 0.08f * grain[k], 0.35f, 1.6f);
                    continue;
                }
                float pit = 0f, shade = 1f + 0.30f * patches[k] + 0.16f * grain[k];
                foreach (var (at, cos, size, fresh) in _craters)
                {
                    float dot = Vec.Dot(v, at);
                    if (dot <= cos) continue;
                    float t = MathF.Acos(Math.Min(1f, dot)) / size;   // 1 at the rim
                    // A bowl with a flat floor, a raised rim that falls off outside.
                    float bowl = t < 1f ? -0.24f * (1f - Smooth(0.35f, 1f, t)) : 0f, rim = 0.055f * MathF.Exp(-(t - 1f) * (t - 1f) / 0.030f);
                    pit += (bowl + rim) * size;
                    shade += t < 0.8f ? -0.13f * (1f - fresh) : 0.28f * fresh * fresh * MathF.Exp(-(t - 1f) * (t - 1f) / 0.05f);
                }
                high[from + k] = Math.Clamp(r + pit + 0.030f * (rough[k] - 0.4f) + 0.010f * grain[k], 0.3f, 1.12f) * 0.96f;
                light[from + k] = Math.Clamp(shade, 0.45f, 1.6f);
            }
        }
        static float Smooth(float a, float b, float t) { t = Math.Clamp((t - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }
    }
}

/// <summary>Draws them. Null shapes until the other thread is done: then the plain rocks stand in.</summary>
internal sealed class SkyRockRenderer : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly Effect _effect;
    private readonly EffectParameter _place, _sun, _light, _dark, _bright, _map;
    private Task<SkyRockGround[]>? _making;
    private sealed record Mesh(VertexBuffer Vertices, Vector3[] Middles, ushort[] Triangles);
    private (Mesh Full, Mesh Few, TextureCube Map, Vector3 Dark, Vector3 Bright)[]? _shapes;
    /// <summary>Each rock turns by itself, so each has its own order of triangles.</summary>
    private readonly Dictionary<int, SkyBodiesRenderer.Rock> _rocks = [];

    public SkyRockRenderer(GraphicsDevice gd, Effect effect, Assets.IAssetSource? assets, Assets.IAssetSource? look = null)
    {
        (_gd, _effect) = (gd, effect);
        EffectParameter P(string name) => effect.Parameters[name] ?? throw new InvalidOperationException($"the rock shader has no {name}");
        (_place, _sun, _light, _dark, _bright, _map) = (P("Place"), P("Sun"), P("Light"), P("Dark"), P("Bright"), P("GroundTexture"));
        if (!ContentFiles.ComesInPacks) _making = OneThread.Run("sky rocks", () => Enumerable.Range(0, SkyRockGround.Shapes).Select(i => new SkyRockGround(i, assets is null ? null : FamiliarRock.Read(assets, FamiliarRock.Stems[i], look))).ToArray());
    }

    /// <summary>The sector has changed: other rocks.</summary>
    public void Forget()
    {
        foreach (var rock in _rocks.Values) rock.Indices.Dispose();
        _rocks.Clear();
    }

    /// <summary>Once per frame: takes over what is ready.</summary>
    public bool Ready()
    {
        if (_shapes is not null) return true;
        if (ContentFiles.ComesInPacks) return ReadyOnPage();
        if (_making is not { IsCompletedSuccessfully: true }) return false;
        _shapes = [.. _making.Result.Select(Shown)];
        _making = null;   // with it the asteroids' pictures, 16 MB each
        return true;
    }

    private readonly List<(Mesh Full, Mesh Few, TextureCube Map, Vector3 Dark, Vector3 Bright)> _arrived = [];

    /// <summary>One shape at a time, as their files arrive.</summary>
    private bool ReadyOnPage()
    {
        string path = SkyRockGround.ReadyPath(_arrived.Count);
        if (_broken || !ContentFiles.Here(path)) return false;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { using var from = ContentFiles.Open("Content/" + path); _arrived.Add(Shown(new SkyRockGround(from))); }
        catch (Exception e) { _broken = true; Console.WriteLine($"[sky] no rocks round the planets ({e.Message})"); }
        ContentFiles.LetGo(path);
        OneThread.Told("a sky rock", started);
        if (_arrived.Count < SkyRockGround.Shapes) return false;
        _shapes = [.. _arrived];
        return true;
    }

    private bool _broken;
    /// <summary>A page draws nothing until its files are here; making the plain rocks would hold its picture.</summary>
    public bool Coming => ContentFiles.ComesInPacks && !_broken && _shapes is null;

    private (Mesh Full, Mesh Few, TextureCube Map, Vector3 Dark, Vector3 Bright) Shown(SkyRockGround ground)
    {
        var map = new TextureCube(_gd, (int)Math.Sqrt(ground.Maps[0][0].Length), true, SurfaceFormat.Color);
        for (int level = 0; level < Math.Min(map.LevelCount, ground.Maps.Length); level++)
            for (int face = 0; face < 6; face++) map.SetData((CubeMapFace)face, level, null, ground.Maps[level][face], 0, ground.Maps[level][face].Length);
        var (dark, bright) = ground.Colours;
        return (MeshOf(ground.Points, ground.Triangles), MeshOf(ground.FewPoints, ground.FewTriangles), map, new Vector3(dark.X, dark.Y, dark.Z), new Vector3(bright.X, bright.Y, bright.Z));
    }

    private static readonly Vector3 Pale = new(0.50f, 0.465f, 0.43f);

    private Mesh MeshOf(Vector3[] points, ushort[] triangles)
    {
        var vertices = new VertexBuffer(_gd, Layout, points.Length, BufferUsage.WriteOnly);
        vertices.SetData(points);
        var middles = new Vector3[triangles.Length / 3];
        for (int t = 0; t < middles.Length; t++) middles[t] = (points[triangles[3 * t]] + points[triangles[3 * t + 1]] + points[triangles[3 * t + 2]]) / 3f;
        return new(vertices, middles, triangles);
    }

    private static readonly VertexDeclaration Layout = new(new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0));

    /// <param name="world">The rock's own space to the sky's.</param>
    /// <param name="sun">Toward the sun in the rock's own space.</param>
    /// <param name="look">From the viewer to the rock, in the rock's own space.</param>
    /// <param name="few">Small enough for the mesh with few triangles.</param>
    public void Draw(int id, int shape, bool few, Vector3 look, Matrix world, Matrix viewProjection, Vector3 sun, Vector3 light, float everywhere, bool pale = false)
    {
        var (full, simple, map, dark, bright) = _shapes![shape % _shapes.Length];
        var s = few ? simple : full;
        if (!_rocks.TryGetValue(id, out var rock))
            _rocks[id] = rock = new(s.Vertices, new DynamicIndexBuffer(_gd, IndexElementSize.SixteenBits, s.Triangles.Length, BufferUsage.WriteOnly), s.Middles, s.Triangles);
        SkyBodiesRenderer.Sort(rock, look);
        _place.SetValue(world * viewProjection);
        _sun.SetValue(new Vector4(sun, everywhere));
        _light.SetValue(new Vector4(light, 0f));
        if (pale) (dark, bright) = (Pale * 0.32f, Pale * 1.6f);
        _dark.SetValue(new Vector4(dark, 0f));
        _bright.SetValue(new Vector4(bright, 0f));
        _map.SetValue(map);
        _gd.SetVertexBuffer(s.Vertices);
        _gd.Indices = rock.Indices;
        _effect.CurrentTechnique.Passes[0].Apply();
        _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, s.Triangles.Length / 3);
    }

    public void Dispose()
    {
        if (_shapes is null) return;
        Forget();
        foreach (var (full, few, map, _, _) in _shapes) { full.Vertices.Dispose(); few.Vertices.Dispose(); map.Dispose(); }
    }
}
