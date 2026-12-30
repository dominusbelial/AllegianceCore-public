using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NVec = System.Numerics.Vector<float>;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

internal enum SkyBodyForm { Boulder, Twin, Shard, Swarm }

/// <summary>
/// A huge rock far outside the sector that circles in its sky and now and then passes the sun. Asked for by the owner on 2026-12-30: eclipses,
/// full or partial, in different shapes, "giving the sense we are rotating on a larger system". Everything follows from the sector's seed and the
/// match clock, so every pilot in the sector sees the same.
/// </summary>
/// <param name="Along">Where it is a quarter turn after it passed the sun.</param>
/// <param name="HalfAngle">Its size in the sky, in radians.</param>
/// <param name="Lean">The furthest it ever passes from the sun's middle, in radians. The path swings slowly, so it mostly covers a part.</param>
/// <param name="Period">Seconds for a whole circle. It is not even: see <see cref="Linger"/>.</param>
/// <param name="Swing">Seconds for a whole swing of the path.</param>
internal readonly record struct SkyBody(SkyBodyForm Form, int Seed, Vec Sun, Vec Along, float HalfAngle, float Lean, double Period, double Swing, float Phase, float SwingPhase, Vec Spin)
{
    /// <summary>How much slower than on average it goes while it passes the sun, and faster on the far side: an eclipse stays slow, mostly half a minute to a minute,
    /// and still comes about every five minutes. With an even pace a sector had one in half an hour, and the owner flew two matches without any.</summary>
    internal const float Linger = 0.7f;

    /// <summary>The bodies of a sector: two that take turns before the sun, or none without a sun.</summary>
    public static SkyBody[] Of(SectorLook look)
    {
        if (!look.HasSun) return [];
        var random = new SkyRandom(SkyNoise.Avalanche(look.Seed ^ 0xEC11u));
        float core = MathHelper.ToRadians(look.Sun.CoreDegrees);
        var bodies = new SkyBody[2];
        // The first eclipse comes early in the match, the second rock's about half a circle later, and so on in turns.
        float period = random.Range(540f, 660f), first = random.Range(60f, 170f), second = first + period * random.Range(0.42f, 0.58f);
        int form = (int)(random.Unit() * 4f);
        for (int i = 0; i < bodies.Length; i++)
        {
            var sun = SkyMath.Normalize(look.SunDirection);
            var along = SkyMath.Normalize(Vec.Cross(sun, random.OnSphere()));
            float half = core * random.Range(1.5f, 2.1f);
            var shape = (SkyBodyForm)((form + i) % 4);
            // A swarm is thin: as far out as a single rock, only a crumb of it would touch the sun.
            bodies[i] = new(shape, (int)(random.Next() & 0xFFFF), sun, along, half, shape == SkyBodyForm.Swarm ? half * 0.7f : half + core * 0.35f,
                period, random.Range(1900f, 3300f), 1f - (i == 0 ? first : second) / period, random.Unit(), random.OnSphere());
        }
        return bodies;
    }

    /// <summary>Where it stands at this second of the match.</summary>
    public Vec Direction(double seconds)
    {
        float miss = Miss(seconds), even = MathF.Tau * (float)((seconds / Period + Phase) % 1.0), a = even - Linger * MathF.Sin(even);
        var side = Vec.Cross(Sun, Along);
        return Vec.Normalize((Sun * MathF.Cos(a) + Along * MathF.Sin(a)) * MathF.Cos(miss) + side * MathF.Sin(miss));
    }

    /// <summary>How far beside the sun's middle the path lies now.</summary>
    public float Miss(double seconds) => Lean * MathF.Sin(MathF.Tau * (float)((seconds / Swing + SwingPhase) % 1.0));

    /// <summary>The turn of the rock itself, once in about ten minutes.</summary>
    public Matrix Turned(double seconds)
        => Matrix.CreateFromAxisAngle(new Vector3(Spin.X, Spin.Y, Spin.Z), MathF.Tau * (float)((seconds / 640.0 + Phase) % 1.0));

    /// <summary>The single rocks: offset from the middle and size, both as a share of <see cref="HalfAngle"/>, in the plane of the sky.</summary>
    public (Vector2 At, float Size)[] Rocks()
    {
        if (Form != SkyBodyForm.Swarm) return [(Vector2.Zero, 1f)];
        var random = new SkyRandom(SkyNoise.Avalanche((uint)Seed ^ 0x5A3Bu));
        var rocks = new (Vector2, float)[16];
        for (int i = 0; i < rocks.Length; i++)
            // A long, thin train: first a few large ones in the middle, then small ones around.
            rocks[i] = (new Vector2(random.Range(-2.6f, 2.6f), random.Range(-0.85f, 0.85f)), i < 4 ? random.Range(0.38f, 0.58f) : random.Range(0.08f, 0.26f));
        return rocks;
    }

    /// <summary>About how much of a sun of this half-width it covers, 0..1, as if every rock were a ball. For light that needs no outline.</summary>
    public float Covered(double seconds, float sunHalfAngle)
    {
        var d = Direction(seconds);
        if (Vec.Dot(d, Sun) < 0.9f) return 0f;
        var (right, up) = Plane(d);
        // The sun's middle in the plane of the sky around the body.
        var sun = new Vector2(Vec.Dot(Sun, right), Vec.Dot(Sun, up));
        float sum = 0f;
        foreach (var (at, size) in Rocks()) sum += Overlap(Vector2.Distance(sun, at * HalfAngle), size * HalfAngle * 0.88f, sunHalfAngle);
        return Math.Min(1f, sum);
    }

    /// <summary>The plane of the sky at a body: along its way and across it.</summary>
    public (Vec Right, Vec Up) Plane(Vec d)
    {
        var across = Vec.Normalize(Vec.Cross(Sun, Along));
        var right = Vec.Normalize(Vec.Cross(across, d));
        return (right, Vec.Cross(d, right));
    }

    /// <summary>The share of a disc of half-width <paramref name="sun"/> under one of half-width <paramref name="body"/> at this distance.</summary>
    internal static float Overlap(float apart, float body, float sun)
    {
        if (apart >= body + sun) return 0f;
        if (apart <= Math.Abs(body - sun)) return body >= sun ? 1f : body * body / (sun * sun);
        float a = MathF.Acos(Math.Clamp((apart * apart + body * body - sun * sun) / (2f * apart * body), -1f, 1f));
        float b = MathF.Acos(Math.Clamp((apart * apart + sun * sun - body * body) / (2f * apart * sun), -1f, 1f));
        float area = body * body * (a - MathF.Sin(2f * a) / 2f) + sun * sun * (b - MathF.Sin(2f * b) / 2f);
        return Math.Clamp(area / (MathF.PI * sun * sun), 0f, 1f);
    }

    /// <summary>The surface: how far it lies from the middle in this direction, 1 at most.</summary>
    internal static float Radius(SkyBodyForm form, int seed, Vec d)
    {
        float r = form switch
        {
            // Two balls that touch.
            SkyBodyForm.Twin => Math.Max(Ball(d, new Vec(0.40f, 0f, 0f), 0.56f), Ball(d, new Vec(-0.46f, 0.08f, 0f), 0.46f)),
            SkyBodyForm.Shard => 1f / new Vec(d.X, d.Y / 0.50f, d.Z / 0.42f).Length(),
            _ => 1f / new Vec(d.X, d.Y / 0.86f, d.Z / 0.78f).Length(),
        };
        float broad = SkyNoise.Cloud(new NVec(d.X * 1.7f), new NVec(d.Y * 1.7f), new NVec(d.Z * 1.7f), seed, 3)[0];
        float sharp = SkyNoise.Ridge(new NVec(d.X * 3.1f), new NVec(d.Y * 3.1f), new NVec(d.Z * 3.1f), seed + 77, 4)[0];
        return r * Math.Clamp(0.90f + 0.20f * broad - 0.24f * (sharp - 0.4f), 0.45f, 1.12f) * 0.94f;
    }

    // Where a ray from the origin, which lies in or near the ball, leaves it.
    private static float Ball(Vec d, Vec middle, float radius)
    {
        float along = Vec.Dot(d, middle), under = along * along - middle.LengthSquared() + radius * radius;
        return under <= 0f ? 0.18f : Math.Max(0.18f, along + MathF.Sqrt(under));
    }
}

/// <summary>Draws the <see cref="SkyBody"/>s: lit by the sector's sun, so before it they are black with a thin bright edge. No depth target:
/// the triangles are put in order from back to front whenever the rock has turned a little.</summary>
internal sealed class SkyBodiesRenderer(GraphicsDevice gd) : IDisposable
{
    private const float Distance = 5000f;
    private readonly BasicEffect _effect = new(gd) { TextureEnabled = false, VertexColorEnabled = false };
    private readonly Dictionary<(SkyBodyForm, int), Rock> _rocks = [];
    private SectorLook? _look;
    public SkyBody[] Bodies { get; private set; } = [];
    /// <summary>The match clock, in seconds.</summary>
    public double Seconds { get; set; }
    /// <summary>How much of the present sector's sun they cover, 0..1.</summary>
    public float Covered { get; private set; }

    /// <summary>For films and tests: these instead of the sector's own.</summary>
    internal SkyBody[]? Given { get; set; }

    private sealed class Rock(VertexBuffer vertices, DynamicIndexBuffer indices, Vector3[] middles, ushort[] triangles)
    {
        public readonly VertexBuffer Vertices = vertices;
        public readonly DynamicIndexBuffer Indices = indices;
        public readonly Vector3[] Middles = middles;
        public readonly ushort[] Triangles = triangles, Sorted = new ushort[triangles.Length];
        public Vector3 SortedFor;
    }

    public void Prepare(SectorLook look, double seconds, float sunHalfAngle)
    {
        if (_look != look || Given is not null)
        {
            var bodies = Given ?? SkyBody.Of(look);
            if (!ReferenceEquals(bodies, Bodies) && _look != look) Release();
            (_look, Bodies) = (look, bodies);
        }
        Seconds = seconds;
        float left = 1f;
        foreach (var body in Bodies) left *= 1f - body.Covered(seconds, sunHalfAngle);
        Covered = 1f - left;
    }

    /// <summary>In the sky, over the sun's disc.</summary>
    public void Draw(SkyDraw sky)
    {
        if (sky.Glimpse) return;
        var glow = sky.Look.Sun.Glow;
        _effect.LightingEnabled = true;
        _effect.PreferPerPixelLighting = false;
        _effect.SpecularColor = Vector3.Zero;
        _effect.DiffuseColor = new Vector3(0.46f, 0.43f, 0.40f);
        // A trace of the sky's own light, so that the dark side is a shape and not a hole.
        var mean = sky.Light?.Mean ?? Vec.Zero;
        _effect.AmbientLightColor = Vector3.Min(new Vector3(mean.X, mean.Y, mean.Z) * 6f, new Vector3(0.05f));
        _effect.DirectionalLight0.Enabled = true;
        _effect.DirectionalLight1.Enabled = _effect.DirectionalLight2.Enabled = false;
        _effect.DirectionalLight0.Direction = -new Vector3(sky.Look.SunDirection.X, sky.Look.SunDirection.Y, sky.Look.SunDirection.Z);
        _effect.DirectionalLight0.DiffuseColor = Vector3.Lerp(Vector3.One, new Vector3(glow.X, glow.Y, glow.Z) / Math.Max(0.01f, Math.Max(glow.X, Math.Max(glow.Y, glow.Z))), 0.5f);
        _effect.DirectionalLight0.SpecularColor = Vector3.Zero;
        Put(sky.View, sky.Projection, 0f);
    }

    /// <summary>Black, for the tiny camera that measures how much of the sun is left.</summary>
    public void DrawBlack(Matrix view, Matrix projection)
    {
        _effect.LightingEnabled = false;
        _effect.DiffuseColor = Vector3.Zero;
        var depth = gd.DepthStencilState;
        gd.DepthStencilState = DepthStencilState.None;
        Put(view, projection, 0.98f);
        gd.DepthStencilState = depth;
    }

    private void Put(Matrix view, Matrix projection, float least)
    {
        var raster = gd.RasterizerState;
        gd.BlendState = BlendState.Opaque;
        gd.RasterizerState = RasterizerState.CullCounterClockwise;
        _effect.View = view;
        _effect.Projection = projection;
        foreach (var body in Bodies)
        {
            var d = body.Direction(Seconds);
            if (Vec.Dot(d, body.Sun) < least) continue;
            var (right, up) = body.Plane(d);
            var turned = body.Turned(Seconds);
            int i = 0;
            foreach (var (at, size) in body.Rocks())
            {
                var place = d + (right * at.X + up * at.Y) * body.HalfAngle;
                // Every rock of a swarm is its own, or the triangles would have to be put in order again for each.
                var rock = RockOf(body.Form, body.Seed + i, body.Form != SkyBodyForm.Swarm ? 5 : size > 0.35f ? 4 : 3);
                var turn = i == 0 ? turned : turned * Matrix.CreateFromYawPitchRoll(i * 2.4f, i * 1.7f, i * 0.9f);
                _effect.World = turn * Matrix.CreateScale(body.HalfAngle * size * Distance) * Matrix.CreateTranslation(new Vector3(place.X, place.Y, place.Z) * Distance);
                Sort(rock, Vector3.TransformNormal(new Vector3(place.X, place.Y, place.Z), Matrix.Transpose(turn)));
                gd.SetVertexBuffer(rock.Vertices);
                gd.Indices = rock.Indices;
                _effect.CurrentTechnique.Passes[0].Apply();
                gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, rock.Triangles.Length / 3);
                i++;
            }
        }
        gd.RasterizerState = raster;
    }

    /// <summary>Triangles from far to near along <paramref name="look"/>, which points away from the viewer, in the rock's own space.</summary>
    private static void Sort(Rock rock, Vector3 look)
    {
        look.Normalize();
        if (Vector3.Dot(look, rock.SortedFor) > 0.9995f) return;
        rock.SortedFor = look;
        const int steps = 512;
        Span<int> starts = stackalloc int[steps + 1];
        starts.Clear();
        foreach (var m in rock.Middles) starts[Step(m) + 1]++;
        for (int s = 1; s <= steps; s++) starts[s] += starts[s - 1];
        for (int t = 0; t < rock.Middles.Length; t++)
        {
            int to = 3 * starts[Step(rock.Middles[t])]++;
            rock.Triangles.AsSpan(3 * t, 3).CopyTo(rock.Sorted.AsSpan(to));
        }
        rock.Indices.SetData(rock.Sorted, 0, rock.Sorted.Length, SetDataOptions.Discard);

        int Step(Vector3 m) => Math.Clamp((int)((1f - Vector3.Dot(m, look) / 1.2f) * 0.5f * steps), 0, steps - 1);
    }

    private Rock RockOf(SkyBodyForm form, int seed, int cuts)
    {
        if (_rocks.TryGetValue((form, seed), out var known)) return known;
        var (points, triangles) = Ball(cuts);
        var vertices = new VertexPositionNormalTexture[points.Count];
        for (int i = 0; i < vertices.Length; i++)
        {
            var p = points[i] * SkyBody.Radius(form, seed, points[i]);
            vertices[i].Position = new Vector3(p.X, p.Y, p.Z);
        }
        var middles = new Vector3[triangles.Count / 3];
        for (int t = 0; t < middles.Length; t++)
        {
            ref var a = ref vertices[triangles[3 * t]]; ref var b = ref vertices[triangles[3 * t + 1]]; ref var c = ref vertices[triangles[3 * t + 2]];
            middles[t] = (a.Position + b.Position + c.Position) / 3f;
            var n = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            if (Vector3.Dot(n, middles[t]) < 0f) n = -n;
            else { (triangles[3 * t + 1], triangles[3 * t + 2]) = (triangles[3 * t + 2], triangles[3 * t + 1]); }   // clockwise from outside
            a.Normal += n; b.Normal += n; c.Normal += n;
        }
        for (int i = 0; i < vertices.Length; i++) vertices[i].Normal.Normalize();
        var buffer = new VertexBuffer(gd, VertexPositionNormalTexture.VertexDeclaration, vertices.Length, BufferUsage.WriteOnly);
        buffer.SetData(vertices);
        return _rocks[(form, seed)] = new Rock(buffer, new DynamicIndexBuffer(gd, IndexElementSize.SixteenBits, triangles.Count, BufferUsage.WriteOnly), middles, [.. triangles]);
    }

    /// <summary>A ball of even triangles: an icosahedron, every triangle cut in four, again and again.</summary>
    private static (List<Vec> Points, List<ushort> Triangles) Ball(int cuts)
    {
        float g = (1f + MathF.Sqrt(5f)) / 2f;
        List<Vec> points = [new(-1, g, 0), new(1, g, 0), new(-1, -g, 0), new(1, -g, 0), new(0, -1, g), new(0, 1, g), new(0, -1, -g), new(0, 1, -g), new(g, 0, -1), new(g, 0, 1), new(-g, 0, -1), new(-g, 0, 1)];
        for (int i = 0; i < points.Count; i++) points[i] = Vec.Normalize(points[i]);
        List<ushort> triangles = [0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1];
        for (int c = 0; c < cuts; c++)
        {
            var halves = new Dictionary<(ushort, ushort), ushort>();
            var finer = new List<ushort>(triangles.Count * 4);
            for (int t = 0; t < triangles.Count; t += 3)
            {
                ushort a = triangles[t], b = triangles[t + 1], d = triangles[t + 2], ab = Half(a, b), bd = Half(b, d), da = Half(d, a);
                finer.AddRange([a, ab, da, b, bd, ab, d, da, bd, ab, bd, da]);
            }
            triangles = finer;

            ushort Half(ushort a, ushort b)
            {
                var key = a < b ? (a, b) : (b, a);
                if (halves.TryGetValue(key, out ushort at)) return at;
                points.Add(Vec.Normalize(points[a] + points[b]));
                return halves[key] = (ushort)(points.Count - 1);
            }
        }
        return (points, triangles);
    }

    private void Release()
    {
        foreach (var rock in _rocks.Values) { rock.Vertices.Dispose(); rock.Indices.Dispose(); }
        _rocks.Clear();
    }

    public void Dispose() { Release(); _effect.Dispose(); }
}
