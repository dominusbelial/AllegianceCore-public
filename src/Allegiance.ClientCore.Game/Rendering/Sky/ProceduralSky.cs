using System.Numerics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>One star of a procedural sky. It stays a point of a few pixels at every resolution.</summary>
/// <param name="Colour">Display colour (0..1) at the middle of the point.</param>
/// <param name="Size">Radius in pixels at 1080 lines.</param>
internal readonly record struct SkyStar(Vector3 Direction, Vector3 Colour, float Size);

/// <summary>
/// The average light of a sky per direction, stars and clouds without the sun (shared rule 4), for SK2.
/// Nine linear-light coefficients per channel in the usual order (1, y, z, x, xy, yz, 3z²-1, xz, x²-y²).
/// </summary>
public sealed class SkyLight
{
    private readonly Vector3[] _c;
    internal SkyLight(Vector3[] coefficients) => _c = coefficients;
    public IReadOnlyList<Vector3> Coefficients => _c;

    /// <summary>Average linear light over the whole sky.</summary>
    public Vector3 Mean => _c[0] * 0.282095f;

    /// <summary>Average linear light, cosine weighted, that a surface with this normal receives: a white surface
    /// would show this colour.</summary>
    public Vector3 Toward(Vector3 n)
    {
        var sum = Vector3.Zero;
        for (int i = 0; i < 9; i++) sum += _c[i] * (Basis(i, n) * (i == 0 ? 1f : i < 4 ? 2f / 3f : 0.25f));
        return Vector3.Max(sum, Vector3.Zero);
    }

    internal static float Basis(int i, Vector3 d) => i switch
    {
        0 => 0.282095f,
        1 => 0.488603f * d.Y,
        2 => 0.488603f * d.Z,
        3 => 0.488603f * d.X,
        4 => 1.092548f * d.X * d.Y,
        5 => 1.092548f * d.Y * d.Z,
        6 => 0.315392f * (3f * d.Z * d.Z - 1f),
        7 => 1.092548f * d.X * d.Z,
        _ => 0.546274f * (d.X * d.X - d.Y * d.Y),
    };
}

/// <summary>
/// SK1: the finished sky of one sector, computed once, before any graphics call. Six square pictures, one per side of
/// a cube, each with a border that continues the sky past the edge: filtering at an edge therefore reads real sky on
/// both sides and shows no seam. It needs no cube-map support and no shader, so it is the same on every head.
/// </summary>
internal sealed class ProceduralSky
{
    /// <summary>Border texels on each side of a face.</summary>
    public const int Border = 2;
    /// <summary>Stored value 1 means this display brightness; no channel of a cloud is brighter
    /// (<see cref="SkyLimits.ChannelPeak"/>). The 8-bit steps are therefore only 0.6 of a screen step, and the grain at the
    /// output hides those. A 10-bit or float texture would cost up to twice the memory and is not available everywhere.</summary>
    public const float Scale = 0.6f;
    public const int FaceSize = 1024;
    /// <summary>Android, <c>--sky-lowres</c> and machines with few processor cores.</summary>
    public const int SmallFaceSize = 512;

    public required SectorLook Look { get; init; }
    public required int Size { get; init; }
    public int Stride => Size + 2 * Border;
    /// <summary>Red, green, blue, 255: 8 bits each, face after face.</summary>
    public required uint[][] Faces { get; init; }
    public required SkyStar[] Stars { get; init; }
    public required SkyLight Light { get; init; }

    /// <summary>Middle, right and down of the six sides.</summary>
    internal static readonly (Vector3 Middle, Vector3 Right, Vector3 Down)[] Sides =
    [
        (Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ), (-Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ),
        (Vector3.UnitY, -Vector3.UnitX, -Vector3.UnitZ), (-Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ),
        (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX), (-Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX),
    ];

    /// <summary>Compute a sky on <paramref name="workers"/> threads; the result does not depend on their number.
    /// Null when <paramref name="wanted"/> turns false on the way. <paramref name="cloudsOnly"/>: for measurements, no stars.</summary>
    public static ProceduralSky? Create(SectorLook look, int size, int workers = 1, Func<bool>? wanted = null, bool cloudsOnly = false)
    {
        var field = new SkyField(look);
        int stride = size + 2 * Border;
        var faces = new uint[6][];
        for (int f = 0; f < 6; f++) faces[f] = new uint[stride * stride];
        var rows = new Vector3[6 * stride][];
        int next = -1;
        bool givenUp = false;   // once given up, always given up: a sky may become wanted again while others still finish
        void Rows()
        {
            for (int row; (row = Interlocked.Increment(ref next)) < rows.Length;)
            {
                if (wanted?.Invoke() == false) Volatile.Write(ref givenUp, true);
                if (Volatile.Read(ref givenUp)) return;
                rows[row] = Row(field, faces[row / stride], row / stride, row % stride, size);
            }
        }
        // Own threads instead of the thread pool: these run below normal priority, so a frame never waits for a sky.
        var helpers = new Thread[Math.Max(0, workers - 1)];
        for (int i = 0; i < helpers.Length; i++)
        {
            helpers[i] = new Thread(Rows) { IsBackground = true, Name = "procedural sky rows", Priority = ThreadPriority.BelowNormal };
            helpers[i].Start();
        }
        Rows();
        foreach (var helper in helpers) helper.Join();
        if (Volatile.Read(ref givenUp)) return null;

        var stars = cloudsOnly ? [] : MakeStars(look, field);
        // Added up in a fixed order, so that thread timing cannot change the last bit.
        var light = new Vector3[9];
        foreach (var part in rows)
            for (int i = 0; i < 9; i++) light[i] += part[i];
        foreach (var star in stars)
        {
            // A star as light: its colour over the few pixels it covers (1080 lines, 75 degrees).
            var power = star.Colour * star.Colour * (star.Size * star.Size * 1.5e-6f);
            for (int i = 0; i < 9; i++) light[i] += power * SkyLight.Basis(i, star.Direction);
        }
        return new ProceduralSky { Look = look, Size = size, Faces = faces, Stars = stars, Light = new SkyLight(light) };
    }

    private static Vector3[] Row(SkyField field, uint[] face, int side, int row, int size)
    {
        int stride = size + 2 * Border, lanes = Vector<float>.Count;
        var (middle, right, down) = Sides[side];
        float v = (2 * (row - Border) + 1f) / size - 1f;
        var light = new Vector3[9];
        Span<float> x = stackalloc float[lanes], y = stackalloc float[lanes], z = stackalloc float[lanes];
        for (int start = 0; start < stride; start += lanes)
        {
            for (int k = 0; k < lanes; k++)
            {
                var d = Direction(middle, right, down, (2 * (start + k - Border) + 1f) / size - 1f, v);
                (x[k], y[k], z[k]) = (d.X, d.Y, d.Z);
            }
            field.Evaluate(new(x), new(y), new(z), out var r, out var g, out var b, out _);
            for (int k = 0; k < lanes && start + k < stride; k++)
            {
                int column = start + k;
                var shown = Limit(new Vector3(r[k], g[k], b[k]), field.ShoulderAt(new(x[k], y[k], z[k])));
                face[row * stride + column] = Pack(shown);
                if (row < Border || row >= size + Border || column < Border || column >= size + Border) continue;
                float u = (2 * (column - Border) + 1f) / size - 1f, square = 1f + u * u + v * v;
                var weighted = shown * shown * (4f / (size * (float)size) / (square * MathF.Sqrt(square)));
                for (int i = 0; i < 9; i++) light[i] += weighted * SkyLight.Basis(i, new(x[k], y[k], z[k]));
            }
        }
        return light;
    }

    private static Vector3 Direction(Vector3 middle, Vector3 right, Vector3 down, float u, float v)
    {
        float length = MathF.Sqrt(1f + u * u + v * v);
        return new((middle.X + right.X * u + down.X * v) / length, (middle.Y + right.Y * u + down.Y * v) / length,
            (middle.Z + right.Z * u + down.Z * v) / length);
    }

    /// <summary>Linear light to display colour, inside the readability limits (<see cref="SkyLimits"/>).</summary>
    internal static Vector3 Limit(Vector3 linear, float shoulder)
    {
        // Brightness first: a soft shoulder on luminance keeps the hue and never clips.
        float luminance = Luminance(linear);
        // The eye calls a deep blue dark, but it still glows on a screen: hold back its brightest channel too.
        float most = Math.Max(linear.X, Math.Max(linear.Y, linear.Z));
        linear *= 1f / (1f + Math.Max(luminance / shoulder, most / (SkyLimits.ChannelPeak * SkyLimits.ChannelPeak)));
        // Then colour: no strong reds, which would compete with red markers, explosions and engine glow.
        luminance = Luminance(linear);
        float peak = Math.Max(linear.X, Math.Max(linear.Y, linear.Z));
        float low = Math.Min(linear.X, Math.Min(linear.Y, linear.Z));
        if (peak > 1e-7f)
        {
            float red = Math.Clamp((linear.X - Math.Max(linear.Y, linear.Z)) / peak, 0f, 1f);
            float keep = 1f - 0.16f * red;
            linear = new Vector3(luminance) + (linear - new Vector3(luminance)) * keep;
        }
        linear = Vector3.Max(linear, Vector3.Zero);
        return new(MathF.Sqrt(linear.X), MathF.Sqrt(linear.Y), MathF.Sqrt(linear.Z));
    }

    internal static float Luminance(Vector3 linear) => 0.2126f * linear.X + 0.7152f * linear.Y + 0.0722f * linear.Z;

    private static uint Pack(Vector3 display)
    {
        static uint Byte(float v) => (uint)(Math.Clamp(v / Scale, 0f, 1f) * 255f + 0.5f);
        return Byte(display.X) | Byte(display.Y) << 8 | Byte(display.Z) << 16 | 255u << 24;
    }

    internal static Vector3 Unpack(uint t)
        => new Vector3(t & 255, (t >> 8) & 255, (t >> 16) & 255) * (Scale / 255f);

    private static SkyStar[] MakeStars(SectorLook look, SkyField field)
    {
        var random = new SkyRandom(SkyNoise.Avalanche(look.Seed ^ 0x2545F491));
        // Dust banks need a dense field behind them to be seen at all.
        // A multiple of 16, the widest group any processor takes: the random numbers must not depend on it.
        int count = look.Family == SkyFamily.Dust ? 64000 : 8000;
        var stars = new List<SkyStar>(count + 8);
        int lanes = Vector<float>.Count;
        Span<float> x = stackalloc float[lanes], y = stackalloc float[lanes], z = stackalloc float[lanes];
        for (int start = 0; start < count; start += lanes)
        {
            for (int k = 0; k < lanes; k++)
            {
                // Drawn for a whole group; one group per star would make the random numbers depend on its width.
                var d = random.OnSphere();
                // Three in four of the dust family's stars form a band all the way round, like that of a galaxy: a flat
                // ellipsoid seen from inside, away from its middle, so it is densest along the cloud, thins out behind the
                // viewer and has no edge anywhere.
                if (look.Family == SkyFamily.Dust && ((start + k) & 3) != 0) d = field.WorldDirection(new Vector3(d.X, d.Y * 0.35f, d.Z - 0.4f));
                (x[k], y[k], z[k]) = (d.X, d.Y, d.Z);
            }
            field.Evaluate(new(x), new(y), new(z), out _, out _, out _, out var through);
            for (int k = 0; k < lanes && start + k < count; k++)
                stars.Add(new(new(x[k], y[k], z[k]), new(through[k]), 0f));
        }
        for (int i = 0; i < stars.Count; i++)
        {
            float u = random.Unit(), through = stars[i].Colour.X;
            // Many faint, few bright: about the slope of a real sky.
            float bright = 0.10f / (0.115f + u * (look.Family == SkyFamily.Dust ? 0.75f : 0.9f));
            bright = Math.Min(bright, 0.80f);
            var tint = SkyMath.Lerp(new(1f, 0.86f, 0.72f), new(0.78f, 0.88f, 1f), random.Unit());
            // The clouds also take light from the stars behind them.
            stars[i] = new(stars[i].Direction, tint * bright * through, 0.48f + 0.85f * bright * bright);
        }
        stars.RemoveAll(s => s.Colour.X < 0.03f);
        // The stars inside the cloud: the only large ones.
        if (look.Family != SkyFamily.Dust)
        {
            foreach (var core in field.Cores) stars.Add(new(field.WorldDirection(core), new(0.96f, 0.97f, 1f), 1.7f));
            for (int i = 0; i < 2; i++)
                stars.Add(new(field.WorldDirection(new(random.Range(-0.45f, 0.45f), random.Range(-0.3f, 0.3f), 0f)), new(0.82f, 0.85f, 0.92f), 1.35f));
        }
        return [.. stars];
    }
}

/// <summary>
/// The readability budget of everything behind the hulls (shared rule 5). SU1 and SK2 must meet these with every
/// switch on. <c>tools/sk1-sky-proof measure</c> checks them for every sector of every map.
/// </summary>
public static class SkyLimits
{
    /// <summary>Luminance of the sunlit part of a hull under a white sun, measured in the client
    /// (<c>sk1-sky-proof hulls</c>): the brightest quarter of a fighter, scout, bomber or miner starts at 0.13 to 0.28.</summary>
    public const float LitHull = 0.13f;

    /// <summary>Where the shoulder of this sector's clouds ends, in linear luminance. It follows from <see cref="MinHullContrast"/>: a dim or
    /// coloured sun leaves the hulls darker, so the clouds behind them must be darker too. Native ambient is 0.25
    /// (Igc/clusterIGC.h:331-334).</summary>
    internal static float ShoulderFor(SectorLook look)
    {
        var sun = new Vector3(MathF.Sqrt(look.SunColour.X), MathF.Sqrt(look.SunColour.Y), MathF.Sqrt(look.SunColour.Z));
        var lit = Vector3.Min(sun * 0.75f + new Vector3(0.25f), Vector3.One);
        float most = (LitHull * ProceduralSky.Luminance(lit * lit) + 0.05f) / MinHullContrast - 0.05f;
        // The square law reads dark values about a quarter brighter than the screen shows them, and even a dense cloud only gets
        // two thirds of the way up the shoulder.
        return Math.Max(most, 0.012f) * 1.25f * 1.17f;
    }

    /// <summary>Display value no colour channel of a cloud can pass.</summary>
    internal const float ChannelPeak = 0.6f;

    // What a finished sky has to meet, stars and sun left out. Luminance is relative (sRGB decoded, white = 1).
    /// <summary>The brightest ten-thousandth of the sky.</summary>
    public const float MaxLuminance = 0.13f;
    /// <summary>From here on a sky counts as bright, and only this share of it may be.</summary>
    public const float BrightLuminance = 0.06f;
    public const float MaxBrightPercent = 3f;
    /// <summary>How far red may lead the next channel, as displayed (0..1). Red markers and explosions lead by more than twice that.</summary>
    public const float MaxRedLead = 0.30f;
    /// <summary>Contrast between the sunlit part of a hull and the brightest ten-degree patch of cloud. The
    /// few degrees around a star inside a cloud are left out: they have <see cref="MaxLuminance"/>, and a hull in front of one shows as
    /// a dark shape with a bright edge.</summary>
    public const float MinHullContrast = 1.35f;
    /// <summary>Distance in OKLab between any HUD marker or text colour and any colour of the sky.</summary>
    public const float MinMarkerDistance = 0.15f;
    /// <summary>Mean colour difference of two linked sectors, as a share of their light.</summary>
    public const float MinNeighbourDifference = 0.30f;
}
