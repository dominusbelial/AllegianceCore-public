using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>One stroke of lightning far away in the clouds of the sky.</summary>
internal sealed class SkyStrike
{
    public required double Start { get; init; }
    public required Vec Direction { get; init; }
    /// <summary>How far the light reaches in the cloud, in radians.</summary>
    public required float Reach { get; init; }
    /// <summary>When each flicker begins, after <see cref="Start"/>, and how bright it is.</summary>
    public required (float At, float Strength)[] Flickers { get; init; }
    /// <summary>The visible stroke, or empty for light inside the cloud: pairs of points with the thickness of that piece.</summary>
    public required (Vec From, Vec To, float Width)[] Bolt { get; init; }

    /// <summary>The glow around the stroke: smoother lines than the stroke, each with its thickness.</summary>
    public (Vec[] Line, float Width)[] Glow { get; init; } = [];

    private const float Rise = 0.025f;
    public const float Fall = 0.16f;
    /// <summary>What stands above the storm afterwards, or null.</summary>
    public SkySprite? Sprite => Sprites?.Value;
    /// <summary>Made when it is first asked for: that takes a moment, so not on the game's own thread.</summary>
    public Lazy<SkySprite>? Sprites { get; init; }
    public double End => Start + Flickers[^1].At + (Sprites is null ? 6f * Fall : SkySprite.Lasts);

    /// <summary>The light in the cloud: up at once, down softly.</summary>
    public float Light(double now) => Sum(now, Fall);
    /// <summary>The stroke itself is gone sooner than the light it leaves.</summary>
    public float Stroke(double now) => Sum(now, Fall * 0.45f);

    private float Sum(double now, float fall)
    {
        float sum = 0f;
        foreach (var (at, strength) in Flickers)
        {
            float t = (float)(now - Start) - at;
            if (t > 0f) sum = Math.Max(sum, strength * Math.Min(1f, t / Rise) * MathF.Exp(-Math.Max(0f, t - Rise) / fall));
        }
        return sum;
    }
}

/// <summary>
/// Thunderstorms in the sky, asked for by the owner on 2026-12-30. Some sectors have two to four places in their clouds where it flashes now and
/// then. A sector always has the same places; when and how it flashes is chance. Only a picture: nothing in the match knows of it.
/// </summary>
internal sealed class SkyStorm(int seed)
{
    /// <summary>Between two strokes, in seconds. With at most three flickers each there are never more than three flashes in any second,
    /// the limit for people who cannot take flicker.</summary>
    internal const float ShortestPause = 1.6f, MeanPause = 5f;
    internal const int MostFlickers = 3;
    /// <summary>A stroke is known this long before it shows, so that its mesh is ready.</summary>
    internal const float Ahead = 0.15f;
    /// <summary>In how many strokes the stroke itself is seen.</summary>
    internal const float BoltShare = 0.12f;
    /// <summary>After how many strokes a sprite stands above the storm.</summary>
    internal const float SpriteShare = 0.16f;
    /// <summary>For films: a sprite after every stroke.</summary>
    internal bool AlwaysSprites { get; set; }
    private readonly Random _random = new(seed);
    private double _next = double.NaN, _last;
    public SkyStrike? Strike { get; private set; }

    /// <summary>The places of a sector's storm: in its clouds, away from the sun and from each other. Empty for a quiet sector.</summary>
    internal static Vec[] PlacesOf(ProceduralSky sky)
    {
        var random = new Random((int)(sky.Look.Seed & 0x7FFFFFFF) ^ 0x57A7);
        if (random.Next(3) == 0) return [];
        var found = new List<(Vec Direction, float Light)>();
        for (int i = 0; i < 600; i++)
        {
            float z = 2f * random.NextSingle() - 1f, a = MathF.Tau * random.NextSingle(), r = MathF.Sqrt(1f - z * z);
            var d = new Vec(r * MathF.Cos(a), r * MathF.Sin(a), z);
            if (sky.Look.HasSun && Vec.Dot(d, sky.Look.SunDirection) > 0.88f) continue;
            found.Add((d, Brightness(sky, d)));
        }
        var places = new List<Vec>();
        int wanted = 2 + random.Next(3);
        // Not the brightest places: a flash there burns out and shows no cloud.
        foreach (var (d, light) in found.OrderBy(f => Math.Abs(f.Light - 0.15f)))
        {
            if (places.Count == wanted || Math.Abs(light - 0.15f) > 0.10f) break;
            if (places.All(p => Vec.Dot(p, d) < 0.80f) && CloudAround(d) > 0.115f) places.Add(d);
        }
        return [.. places];

        // A flash lights up cloud; over nearly black sky it would not be seen.
        float CloudAround(Vec d)
        {
            var (side, up) = Around(d);
            float sum = 0f;
            for (int i = 0; i < 16; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / 8f);
                sum += Brightness(sky, Vec.Normalize(d + (i < 8 ? 0.12f : 0.25f) * (cos * side + sin * up)));
            }
            return sum / 16f;
        }
    }

    private static (Vec Side, Vec Up) Around(Vec d)
    {
        var side = Vec.Normalize(Vec.Cross(d, Math.Abs(d.Z) > 0.8f ? Vec.UnitX : Vec.UnitZ));
        return (side, Vec.Cross(side, d));
    }

    internal static float Brightness(ProceduralSky sky, Vec d)
    {
        for (int f = 0; f < 6; f++)
        {
            var (middle, right, down) = ProceduralSky.Sides[f];
            float m = Vec.Dot(d, middle), u = Vec.Dot(d, right) / m, v = Vec.Dot(d, down) / m;
            if (m <= 0f || Math.Abs(u) > 1f || Math.Abs(v) > 1f) continue;
            int x = ProceduralSky.Border + (int)((u + 1f) * 0.5f * (sky.Size - 1)), y = ProceduralSky.Border + (int)((v + 1f) * 0.5f * (sky.Size - 1));
            uint c = sky.Faces[f][y * sky.Stride + x];
            return ((c & 255) + (c >> 8 & 255) + (c >> 16 & 255)) / 765f;
        }
        return 0f;
    }

    /// <summary>Moves on to <paramref name="now"/>; true when a new stroke began.</summary>
    public bool Step(double now, Vec[] places, Vec looking = default)
    {
        if (places.Length == 0) { Strike = null; _next = double.NaN; return false; }
        // A new sector, or a clock that jumped (a replay): start over.
        if (double.IsNaN(_next) || now < _last || now - _last > 5) (_next, Strike) = (now + 1.0 + 2.0 * _random.NextDouble(), null);
        _last = now;
        if (Strike is { } old && now > old.End) Strike = null;
        if (now < _next) return false;
        Strike = Make(now, Place(places, looking));
        // The pause counts from the last flicker.
        _next = now + Strike.Flickers[^1].At + (Strike.Sprites is null ? 0f : 1.15f) + ShortestPause + Math.Min(18.0, -(MeanPause - ShortestPause) * Math.Log(1.0 - _random.NextDouble()));
        return true;
    }

    /// <summary>In how many strokes a storm in front of the camera is taken, if there is one. By chance alone nearly all would be out of the picture.</summary>
    internal const float SeenShare = 0.65f;
    private Vec Place(Vec[] places, Vec looking)
    {
        var place = places[_random.Next(places.Length)];
        if (looking == default || _random.NextDouble() >= SeenShare) return place;
        var seen = places.Where(p => Vec.Dot(p, looking) > 0.75f).ToArray();
        return seen.Length > 0 ? seen[_random.Next(seen.Length)] : place;
    }

    public void Quiet() => (Strike, _next) = (null, double.NaN);

    private float Range(float low, float high) => low + (high - low) * _random.NextSingle();

    private Lazy<SkySprite> SpriteAbove(Vec storm)
    {
        var (forms, size, seed) = (SkySprite.Pick(_random), Range(0.18f, 0.34f), _random.Next());
        return new(() => SkySprite.Make(storm, forms, size, new Random(seed)));
    }

    private SkyStrike Make(double now, Vec place)
    {
        var centre = Near(place, 0.22f);
        bool sprite = AlwaysSprites || _random.NextDouble() < SpriteShare;
        // A sprite is a flash of its own.
        // A corner of a cloud, a whole cloud, or a large part of the sky (the owner, 2026-12-30). The large ones flicker less.
        double kind = _random.NextDouble();
        float reach = kind < 0.42 ? Range(0.13f, 0.26f) : kind < 0.78 ? Range(0.32f, 0.52f) : Range(0.62f, 0.95f);
        var flickers = new (float, float)[1 + _random.Next(sprite || reach > 0.6f ? MostFlickers - 1 : MostFlickers)];
        float at = 0f;
        for (int i = 0; i < flickers.Length; i++, at += Range(0.10f, 0.30f)) flickers[i] = (at, i == 0 ? Range(0.55f, 1f) : Range(0.35f, 1f));
        // Far off, the stroke itself is mostly hidden in the cloud (the owner, 2026-12-30).
        var (bolt, glow) = _random.NextDouble() < BoltShare ? Bolt(centre) : ([], []);
        return new SkyStrike
        {
            Start = now + Ahead, Direction = centre, Reach = reach, Flickers = flickers,
            Bolt = bolt, Glow = glow,
            Sprites = sprite ? SpriteAbove(centre) : null,
        };
    }

    private Vec Near(Vec d, float angle)
        => Vec.Normalize(d + angle * new Vec(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f)));

    private ((Vec, Vec, float)[] Bolt, (Vec[], float)[] Glow) Bolt(Vec centre)
    {
        var glow = new List<(Vec[], float)>();
        var pieces = new List<(Vec, Vec, float)>();
        var side = Vec.Normalize(Vec.Cross(centre, Near(Math.Abs(centre.Z) > 0.8f ? Vec.UnitX : Vec.UnitZ, 0.8f)));
        float length = Range(0.07f, 0.16f);
        Branch(centre - side * length * 0.5f, centre + side * length * 0.5f, 0.0006f, 6, 2);
        return ([.. pieces], [.. glow]);

        void Branch(Vec from, Vec to, float width, int halvings, int more)
        {
            var points = new List<Vec> { from, to };
            // Halve every piece and push the new point sideways, less each time: the usual way to draw lightning.
            for (int h = 0; h < halvings; h++)
            {
                if (h == 3) glow.Add(([.. points.Select(Vec.Normalize)], width));
                for (int i = points.Count - 1; i > 0; i--)
                {
                    float bend = Vec.Distance(points[i], points[i - 1]) * 0.17f;
                    points.Insert(i, (points[i] + points[i - 1]) * 0.5f + bend * new Vec(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f)));
                }
            }
            for (int i = 1; i < points.Count; i++)
            {
                // Thinner toward the end.
                float left = 1f - 0.75f * i / points.Count;
                pieces.Add((Vec.Normalize(points[i - 1]), Vec.Normalize(points[i]), width * left));
                if (more <= 0 || halvings < 4 || _random.NextDouble() > 0.055) continue;
                var ahead = to - from;
                var away = Vec.Normalize(ahead) + 0.9f * new Vec(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f));
                Branch(points[i], points[i] + away * (ahead.Length() * Range(0.18f, 0.42f)), width * left * 0.6f, halvings - 2, more - 1);
            }
        }
    }
}

/// <summary>Draws a <see cref="SkyStorm"/> between the clouds and the stars. A flash lights up the sky's own picture around it, so the folds of the
/// cloud stand out; without a flash nothing is drawn. The mesh is made once per stroke.</summary>
internal sealed class SkyLightningRenderer(GraphicsDevice gd, int seed)
{
    private const int Grid = 72;
    private static readonly Vector3 CloudTint = new(1.7f, 1.9f, 2.4f), StrokeTint = new(0.75f, 0.88f, 1.2f), HaloTint = new(0.13f, 0.17f, 0.30f);
    private readonly SkyStorm _storm = new(seed);
    private sealed record Mesh(SkyStrike Strike, float Low, VertexPositionColorTexture[][] Faces, VertexPositionColorTexture[] Stroke, VertexPositionColorTexture[] Halo);
    private Task<Mesh>? _coming;
    private Mesh? _mesh;

    /// <summary>The client's clock, in seconds.</summary>
    public double Now { get; set; }

    internal bool AlwaysSprites { set => _storm.AlwaysSprites = value; }
    public void Quiet() => _storm.Quiet();

    public void Draw(Vec[] places, Texture2D[] faces, SkyEffect effect, Matrix view, Matrix projection, float distance)
    {
        // The texture's border differs with the size of the sky.
        float low = ProceduralSky.Border / (float)faces[0].Width;
        _storm.Step(Now, places, new Vec(-view.M13, -view.M23, -view.M33));
        if (_storm.Strike is not { } strike) return;
        if (_coming is { IsCompletedSuccessfully: true }) (_mesh, _coming) = (_coming.Result, null);
        else if (_coming is { IsCompleted: true }) _coming = null;
        if (_mesh is null || _mesh.Strike != strike || _mesh.Low != low) Prepare(strike, low, distance);
        if (_mesh?.Strike != strike) return;
        var (_, _, lit, line, halo) = _mesh;
        gd.BlendState = BlendState.Additive;
        float light = strike.Light(Now);
        if (light > 0.004f)
            for (int f = 0; f < 6; f++)
                if (_mesh.Low == low && lit[f].Length > 0) Triangles(lit[f], faces[f], CloudTint * light);
        if (strike.Sprite is { } sprite)
        {
            float after = (float)(Now - strike.Start) - strike.Flickers[^1].At;
            var far = Matrix.CreateScale(distance);
            Sprite(sprite.Upper, SkySprite.Light(after, strands: false), far);
            Sprite(sprite.Strands, SkySprite.Light(after, strands: true), far);
        }
        float stroke = strike.Stroke(Now);
        if (stroke > 0.01f && line.Length > 0)
        {
            Triangles(halo, null, HaloTint * stroke);
            Triangles(line, null, StrokeTint * stroke);
        }

        void Sprite(VertexPositionColorTexture[] mesh, float strength, Matrix far)
        {
            if (strength < 0.004f || mesh.Length == 0) return;
            effect.Prepare(null, new Vector3(strength), view, projection, far).CurrentTechnique.Passes[0].Apply();
            gd.DrawUserPrimitives(PrimitiveType.TriangleList, mesh, 0, mesh.Length / 3);
        }

        void Triangles(VertexPositionColorTexture[] mesh, Texture2D? texture, Vector3 tint)
        {
            effect.Prepare(texture, tint, view, projection, Matrix.Identity).CurrentTechnique.Passes[0].Apply();
            gd.DrawUserPrimitives(PrimitiveType.TriangleList, mesh, 0, mesh.Length / 3);
        }
    }

    private IEnumerator<Mesh?>? _steps;
    private (SkyStrike, float) _stepsOf;

    /// <summary>On another thread; where there is none (BR1), a few milliseconds of it in each picture.</summary>
    private void Prepare(SkyStrike strike, float low, float distance)
    {
        if (HostPlatform.HasThreads) { _coming ??= Task.Run(() => Steps(strike, low, distance).Last()!); return; }
        if (_steps is null || _stepsOf != (strike, low)) (_steps, _stepsOf) = (Steps(strike, low, distance).GetEnumerator(), (strike, low));
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds < 3)
        {
            _steps.MoveNext();
            if (_steps.Current is not { } made) continue;
            (_mesh, _steps) = (made, null);
            return;
        }
    }

    /// <summary>The mesh, last of all; null between two pieces of the work.</summary>
    private static IEnumerable<Mesh?> Steps(SkyStrike strike, float low, float distance)
    {
        _ = strike.Sprite;
        yield return null;
        var lit = new VertexPositionColorTexture[6][];
        float edge = MathF.Cos(Math.Min(1.4f, strike.Reach * 1.6f));
        int bends = (int)(strike.Start * 1000) & 0xFFFF;
        var weight = new float[(Grid + 1) * (Grid + 1)];
        for (int f = 0; f < 6; f++)
        {
            var list = new List<VertexPositionColorTexture>();
            var (middle, right, down) = ProceduralSky.Sides[f];
            Vec Point(int x, int y) => middle + right * (2f * x / Grid - 1f) + down * (2f * y / Grid - 1f);
            bool any = false;
            for (int y = 0; y <= Grid; y++)
            {
                for (int x = 0; x <= Grid; x++)
                {
                    float w = Weight(Vec.Normalize(Point(x, y)));
                    weight[y * (Grid + 1) + x] = w;
                    any |= w > 0f;
                }
                if (y % 4 == 3) yield return null;
            }
            if (any)
                for (int y = 0; y < Grid; y++)
                {
                    if (y % 8 == 7) yield return null;
                    for (int x = 0; x < Grid; x++)
                    {
                        if (At(x, y) + At(x + 1, y) + At(x, y + 1) + At(x + 1, y + 1) <= 0f) continue;
                        Corner(x, y); Corner(x + 1, y); Corner(x, y + 1);
                        Corner(x, y + 1); Corner(x + 1, y); Corner(x + 1, y + 1);
                    }
                }
            lit[f] = [.. list];

            float At(int x, int y) => weight[y * (Grid + 1) + x];
            void Corner(int x, int y)
            {
                var p = Point(x, y) * distance;
                float w = At(x, y), span = 1f - 2f * low;
                list.Add(new(new Vector3(p.X, p.Y, p.Z), new Color(w, w, w, 1f), new Vector2(low + span * x / Grid, low + span * y / Grid)));
            }
        }
        yield return null;
        var line = Ribbon(strike.Bolt, 1f, 0f, distance);
        yield return null;
        yield return new(strike, low, lit, line, [.. strike.Glow.SelectMany(g => Soft(g.Line, g.Width * 16f, distance))]);

        // Not a round lamp: slow noise bends the edge, so the light fills the cloud unevenly.
        float Weight(Vec d)
        {
            float cos = Vec.Dot(d, strike.Direction);
            if (cos <= edge) return 0f;
            float angle = MathF.Acos(Math.Min(1f, cos)) / strike.Reach;
            var bend = SkyNoise.Cloud(new System.Numerics.Vector<float>(d.X * 5f), new System.Numerics.Vector<float>(d.Y * 5f), new System.Numerics.Vector<float>(d.Z * 5f), bends, 3)[0];
            float t = Math.Clamp(1f - angle * (1f - 0.55f * bend), 0f, 1f);
            t *= Math.Clamp((1.6f - angle) * 4f, 0f, 1f);
            // Strands that catch more of the light, so that an even piece of cloud still gets folds.
            var strands = SkyNoise.Ridge(new System.Numerics.Vector<float>(d.X * 7f), new System.Numerics.Vector<float>(d.Y * 7f), new System.Numerics.Vector<float>(d.Z * 7f), bends + 9, 3)[0];
            return t * t * (3f - 2f * t) * Math.Clamp(0.30f + 1.1f * strands, 0f, 1f);
        }
    }

    /// <summary>A wide strip along a line whose pieces share their edges, so that no spikes stand out at the bends. Thin at both ends.</summary>
    private static List<VertexPositionColorTexture> Soft(Vec[] line, float width, float distance)
    {
        const int rows = 3;   // on each side: a straight fall of the light would show as an edge
        var mesh = new List<VertexPositionColorTexture>();
        var side = new Vec[line.Length];
        for (int i = 0; i < line.Length; i++)
            side[i] = Vec.Normalize(Vec.Cross(line[i], line[Math.Min(i + 1, line.Length - 1)] - line[Math.Max(i - 1, 0)])) * width;
        for (int i = 1; i < line.Length; i++)
            for (int r = -rows; r < rows; r++)
            {
                Add(i - 1, r); Add(i, r); Add(i - 1, r + 1);
                Add(i - 1, r + 1); Add(i, r); Add(i, r + 1);
            }
        return mesh;

        void Add(int i, int row)
        {
            float off = row / (float)rows, light = (1f - off * off) * (1f - off * off) * Math.Min(1f, 3f * MathF.Sin(MathF.PI * i / (line.Length - 1f)));
            var p = (line[i] + side[i] * off) * distance;
            mesh.Add(new(new Vector3(p.X, p.Y, p.Z), new Color(light, light, light, 1f), Vector2.Zero));
        }
    }

    /// <summary>Two strips along every piece, bright in the middle and nothing at the edge.</summary>
    private static VertexPositionColorTexture[] Ribbon((Vec From, Vec To, float Width)[] pieces, float wide, float edge, float distance)
    {
        var mesh = new VertexPositionColorTexture[pieces.Length * 12];
        int n = 0;
        foreach (var (from, to, width) in pieces)
        {
            var along = to - from;
            var side = Vec.Cross(from, along);
            if (side.LengthSquared() < 1e-14f) continue;
            side = Vec.Normalize(side) * width * wide;
            for (int s = -1; s <= 1; s += 2)
            {
                Add(from, 1f); Add(from + side * s, edge); Add(to, 1f);
                Add(to, 1f); Add(from + side * s, edge); Add(to + side * s, edge);
            }
        }
        return mesh[..n];

        void Add(Vec p, float light)
        {
            p *= distance;
            mesh[n++] = new(new Vector3(p.X, p.Y, p.Z), new Color(light, light, light, 1f), Vector2.Zero);
        }
    }
}
