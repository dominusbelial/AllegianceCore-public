using System.Numerics;
using System.Runtime.CompilerServices;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SK1: the sky of one sector as a function of direction. There is no texture coordinate anywhere in it, so it has no
/// seam and no pole. A ray goes out from the viewer through a volume of glowing gas and dark dust; nearer dust hides
/// farther glow, which gives the cloud its depth. The sun itself is never in here (shared rule 3): clouds are only
/// brighter on the side that faces it.
/// </summary>
internal sealed class SkyField
{
    private readonly SectorLook _look;
    private readonly int _seed;
    private readonly Vector3 _centre, _right, _up, _forward;   // the cloud's own axes; forward points away from the viewer
    private readonly Vector3 _size;
    private readonly Vector3 _sun;                            // toward the sun, in those axes
    private readonly float _bound;
    /// <summary>Stars inside the cloud, in the cloud's own axes. They light it.</summary>
    internal readonly Vector3[] Cores;
    private readonly float _shoulder;                         // SkyLimits.ShoulderFor
    private readonly Vector3[] _coreDirections;
    private readonly Vector3 _main, _second, _deep;
    private readonly float _bankShift;                        // which part of the noise the dust banks come from
    private readonly Vector3 _veilMain, _veilSecond;   // SK4
    private const int Steps = 18;

    public SkyField(SectorLook look)
    {
        _look = look;
        _shoulder = SkyLimits.ShoulderFor(look);
        _seed = (int)(look.Seed & 0xFFFFF);
        var random = new SkyRandom(SkyNoise.Avalanche(look.Seed ^ 0x51ED270B));

        _forward = look.CloudDirection;
        var side = SkyMath.Normalize(SkyMath.Cross(Math.Abs(_forward.Z) > 0.9f ? Vector3.UnitX : Vector3.UnitZ, _forward));
        var top = SkyMath.Cross(_forward, side);
        // Turn the cloud in the picture by a random amount, without Sin and Cos.
        var turn = new Vector2(random.Range(-1f, 1f), random.Range(-1f, 1f));
        turn = SkyMath.Dot(turn, turn) < 0.01f ? Vector2.UnitX : turn / MathF.Sqrt(SkyMath.Dot(turn, turn));
        // Long clouds lie flat more often than they stand up.
        if (Math.Abs(turn.X) < Math.Abs(turn.Y)) turn = new Vector2(turn.Y, turn.X);
        _right = side * turn.X + top * turn.Y;
        _up = top * turn.X - side * turn.Y;
        _centre = _forward;
        _size = look.Family switch
        {
            SkyFamily.Emission => new Vector3(random.Range(0.58f, 0.74f), random.Range(0.40f, 0.52f), 0.45f),
            SkyFamily.Wisps => new Vector3(random.Range(0.62f, 0.80f), random.Range(0.27f, 0.36f), 0.36f),
            _ => new Vector3(random.Range(1.25f, 1.55f), random.Range(0.50f, 0.64f), 0.60f),
        };
        _bound = Math.Max(_size.X, Math.Max(_size.Y, _size.Z)) * 1.25f;
        _sun = Local(look.SunDirection);

        int cores = look.Family == SkyFamily.Dust ? 2 : 1 + (int)(random.Next() % 2);
        Cores = new Vector3[cores];
        for (int i = 0; i < cores; i++)
            Cores[i] = new Vector3(random.Range(-0.22f, 0.22f) * _size.X, random.Range(-0.20f, 0.20f) * _size.Y, random.Range(-0.05f, 0.25f));

        _coreDirections = [.. Cores.Select(WorldDirection)];

        _main = look.CloudColour;
        // Close to a star gas looks pale.
        _second = SkyMath.Lerp(look.CloudColour, look.SecondColour, 0.70f) * 0.85f + new Vector3(0.16f);
        _deep = look.CloudColour * look.CloudColour;   // thin outer gas: the same hue, deeper
        // SK4: the veil has the cloud's own colour and places in its second colour. In the dust family it turns the other way on the
        // colour circle, so that linked sectors with one cloud colour differ more.
        var own = VeilColour(SkyMath.Lerp(_deep, look.CloudColour, 0.5f));
        (_veilMain, _veilSecond) = look.Family == SkyFamily.Dust
            ? (VeilColour(Mirror(look.CloudColour, look.SecondColour)), own) : (own, VeilColour(look.SecondColour));

        // A bank may cut into the light of the cloud, but must not cover all of it: that sector would be almost black.
        // Of a few places in the noise take the one that lets nearest to two thirds of the light around the stars through.
        if (look.Family != SkyFamily.Dust) return;
        float best = float.MaxValue, chosen = 0f;
        for (int i = 0; i < 8; i++)
        {
            _bankShift = 4.7f + 3.1f * i;
            float open = 0f;
            for (int k = 0; k < 9; k++)
            {
                var d = WorldDirection(Cores[0] + new Vector3((k % 3 - 1) * 0.16f, (k / 3 - 1) * 0.16f, 0f));
                Evaluate(V(d.X), V(d.Y), V(d.Z), out _, out _, out _, out var through);
                open += through[0];
            }
            if (Math.Abs(open / 9f - 0.66f) < best) (best, chosen) = (Math.Abs(open / 9f - 0.66f), _bankShift);
        }
        _bankShift = chosen;
    }

    private Vector3 Local(Vector3 v) => new(SkyMath.Dot(v, _right), SkyMath.Dot(v, _up), SkyMath.Dot(v, _forward));

    /// <summary>World direction of a point given in the cloud's axes.</summary>
    internal Vector3 WorldDirection(Vector3 local)
        => SkyMath.Normalize(_centre + _right * local.X + _up * local.Y + _forward * local.Z);

    /// <summary>How bright the sky may get in a direction. Only the few degrees around a star inside the cloud may pass the limit
    /// for clouds: with the same limit there, the cores went flat and the whole cloud looked like fog.</summary>
    internal float ShoulderAt(Vector3 direction)
    {
        float near = 0f;
        foreach (var core in _coreDirections)
        {
            float t = (SkyMath.Dot(direction, core) - 0.9945f) * (1f / 0.0055f);   // 0 at six degrees, 1 at the star
            if (t > 0f) near = Math.Max(near, t * t);
        }
        return _shoulder + Math.Min(_shoulder * 1.7f, Math.Max(0f, 0.18f - _shoulder)) * near;
    }

    private static Vector<float> V(float x) => new(x);
    private static Vector<float> Smooth(float low, float high, Vector<float> x)
    {
        var t = Vector.Min(Vector.Max((x - V(low)) * V(1f / (high - low)), Vector<float>.Zero), Vector<float>.One);
        return t * t * (V(3f) - V(2f) * t);
    }

    /// <summary>Linear light of the clouds and how much of what lies behind them comes through (1 = all).</summary>
    public void Evaluate(Vector<float> dx, Vector<float> dy, Vector<float> dz,
        out Vector<float> red, out Vector<float> green, out Vector<float> blue, out Vector<float> through)
    {
        red = green = blue = Vector<float>.Zero;
        through = Vector<float>.One;
        // The ray in the cloud's axes; the viewer stands one unit in front of the middle.
        var rx = dx * V(_right.X) + dy * V(_right.Y) + dz * V(_right.Z);
        var ry = dx * V(_up.X) + dy * V(_up.Y) + dz * V(_up.Z);
        var rz = dx * V(_forward.X) + dy * V(_forward.Y) + dz * V(_forward.Z);
        // Miss the whole volume? Closest approach of the ray to the middle.
        var miss = Vector.BitwiseOr(Vector.GreaterThan(Vector<float>.One - rz * rz, V(_bound * _bound)), Vector.LessThan(rz, V(0.05f)));
        if (Vector.EqualsAll(miss, new Vector<int>(-1))) return;

        var half = V(_size.Z * 1.15f);
        var step = half * V(2f / Steps);
        // Every ray starts a little nearer or farther, by smooth noise, so the steps never show as shells.
        var t = rz - half + step * (V(0.5f) + V(0.5f) * SkyNoise.Gradient(dx * V(9f), dy * V(9f), dz * V(9f), _seed + 77));
        for (int i = 0; i < Steps; i++, t += step)
        {
            var px = rx * t; var py = ry * t; var pz = rz * t - Vector<float>.One;
            var qx = px * V(1f / _size.X); var qy = py * V(1f / _size.Y); var qz = pz * V(1f / _size.Z);
            var distance = Vector.SquareRoot(qx * qx + qy * qy + qz * qz);
            var inside = Vector.GreaterThan(t, V(0.12f));
            if (Vector.GreaterThanAll(distance, V(1.25f)) || Vector.EqualsAll(inside, Vector<int>.Zero)) continue;
            Medium(px, py, pz, distance, out var gas, out var dust, out var facing);
            gas = Vector.ConditionalSelect(inside, gas, Vector<float>.Zero);
            dust = Vector.ConditionalSelect(inside, dust, Vector<float>.Zero);

            // Light from the stars inside.
            var glow = Vector<float>.Zero;
            foreach (var core in Cores)
            {
                var cx = px - V(core.X); var cy = py - V(core.Y); var cz = pz - V(core.Z);
                glow += V(0.022f) / (V(0.007f) + cx * cx + cy * cy + cz * cz);
            }
            var hot = Smooth(0.45f, 2.0f, glow);
            var pale = Smooth(0.06f, 0.50f, glow);
            var light = gas * (V(_look.Family == SkyFamily.Dust ? 0.16f : 0.05f) + glow) * facing * step * through;
            red += light * Tone(_deep.X, _main.X, _second.X, pale, hot);
            green += light * Tone(_deep.Y, _main.Y, _second.Y, pale, hot);
            blue += light * Tone(_deep.Z, _main.Z, _second.Z, pale, hot);

            // exp(-x) as 1/(1+x/4)^4: the same bits everywhere, which Exp does not promise.
            var thin = Vector<float>.One / (Vector<float>.One + (gas * V(_look.Family == SkyFamily.Dust ? 0.12f : 0.9f) + dust) * step * V(0.25f));
            thin *= thin;
            through *= thin * thin;
        }
        var gain = V(_look.Brightness * (_look.Family switch { SkyFamily.Emission => 1.45f, SkyFamily.Wisps => 0.85f, _ => 0.50f }));
        red *= gain; green *= gain; blue *= gain;
    }

    // ── SK4: the veil ────────────────────────────────────────────────────────

    /// <summary>Linear light (square law) of the veil's even gas and of its thin wisps, brightest channel. The filmic output (ACES) turns
    /// a stored 25 of 255 into 12 and a stored 40 into 29, so these look high without it.</summary>
    private const float VeilGas = 0.030f, VeilWisps = 0.040f;
    /// <summary>The part of the gas that is even; the rest follows the shapes.</summary>
    private const float VeilEven = 0.65f, VeilShaped = 0.63f;
    /// <summary>Where the gas ends, and over how much of the noise. It fills about two thirds of the sky. Dark space between is not only
    /// for the look: a veil without gaps makes linked sectors too alike (<see cref="SkyLimits.MinNeighbourDifference"/>).</summary>
    private const float VeilEdge = -0.093f, VeilEdgeWidth = 0.12f;
    /// <summary>Which part of the noise the regions come from: of those tried, one that leaves no direction of a shipped sector empty.</summary>
    private const int VeilRegions = 1066;

    /// <summary>The colour as far from <paramref name="main"/> as <paramref name="second"/> is, on the other side.</summary>
    private static Vector3 Mirror(Vector3 main, Vector3 second)
    {
        static float Channel(float m, float s) => Math.Clamp(2f * MathF.Sqrt(m) - MathF.Sqrt(s), 0.2f, 1f);
        var c = new Vector3(Channel(main.X, second.X), Channel(main.Y, second.Y), Channel(main.Z, second.Z));
        return c * c;
    }

    /// <summary>Brightest channel 1, but up to a third more for deep reds and blues, which the eye sees as darker than greens.</summary>
    private static Vector3 VeilColour(Vector3 c)
    {
        c /= Math.Max(c.X, Math.Max(c.Y, c.Z));
        return c * Math.Clamp(MathF.Sqrt(MathF.Sqrt(0.6f / SkyMath.Luminance(c))), 1f, 1.33f);
    }

    /// <summary>SK4: faint gas all around, so that no direction is black: large bent regions with frayed borders, thin wisps in them and
    /// dark lanes across, each kind of cloud with its own mix. <paramref name="cloud"/> is the luminance of the main cloud and
    /// <paramref name="through"/> what comes past its dust: the veil lies behind both and gives way where the cloud is brighter, so the
    /// cloud keeps its look and has no edge against it.</summary>
    internal void Veil(Vector<float> dx, Vector<float> dy, Vector<float> dz, Vector<float> cloud, Vector<float> through,
        out Vector<float> red, out Vector<float> green, out Vector<float> blue)
    {
        var x = dx * V(_right.X) + dy * V(_right.Y) + dz * V(_right.Z);
        var y = dx * V(_up.X) + dy * V(_up.Y) + dz * V(_up.Z);
        var z = dx * V(_forward.X) + dy * V(_forward.Y) + dz * V(_forward.Z);
        // Around the main cloud the veil steps back, so that its outline stays.
        var room = Vector<float>.One - Smooth(0.50f, 0.92f, z) * V(0.70f);
        // The sun's own glow already lights the sky around it (SU1); both together would be a fog.
        if (_look.HasSun) room *= Vector<float>.One - Smooth(0.60f, 0.93f, x * V(_sun.X) + y * V(_sun.Y) + z * V(_sun.Z)) * V(0.95f);

        var (stretch, bend, wisps, lanes, edge) = _look.Family switch
        {
            SkyFamily.Emission => (new Vector3(1.7f, 1.7f, 1.7f), 0.75f, 1.0f, 0.75f, 0.45f),
            SkyFamily.Wisps => (new Vector3(0.9f, 3.0f, 1.8f), 0.60f, 1.3f, 0.55f, 0.55f),
            _ => (new Vector3(1.4f, 2.2f, 1.7f), 0.55f, 0.7f, 0.85f, 0.45f),
        };
        // Same trick as in the cloud: noise that is pushed around by slower noise looks like something that flowed.
        var wx = SkyNoise.Cloud(x * V(1.3f), y * V(1.3f), z * V(1.3f), _seed + 51, 2);
        var wy = SkyNoise.Cloud(x * V(1.3f), y * V(1.3f), z * V(1.3f), _seed + 52, 2);
        var wz = SkyNoise.Cloud(x * V(1.3f), y * V(1.3f), z * V(1.3f), _seed + 53, 2);
        x = x * V(stretch.X) + wx * V(bend); y = y * V(stretch.Y) + wy * V(bend); z = z * V(stretch.Z) + wz * V(bend);

        var noise = SkyNoise.Cloud(x, y, z, _seed + 60, 4, 0.52f);
        var shape = Smooth(-0.55f, 0.62f, noise);
        // Whole regions hold gas and others none. The finer noise and the wisps fray the border between them.
        var region = SkyNoise.Gradient(x * V(0.70f), y * V(0.70f), z * V(0.70f), _seed + VeilRegions) + noise * V(0.29f) - V(0.35f * 0.39f);
        red = green = blue = Vector<float>.Zero;
        // Wisps are 1.02 at most: too little to bring gas here, and the costly rest can be left out.
        if (Vector.LessThanAll(region, V(VeilEdge - VeilEdgeWidth - 1.02f * 0.39f))) return;
        var strands = SkyNoise.Ridge(x * V(1.5f), y * V(1.5f), z * V(1.5f), _seed + 70, 4);
        var filled = Smooth(VeilEdge - VeilEdgeWidth, VeilEdge + VeilEdgeWidth, region + strands * V(0.39f));
        if (Vector.EqualsAll(filled, Vector<float>.Zero)) return;
        var lane = Smooth(0.02f, 0.02f + edge, SkyNoise.Cloud(x * V(1.25f), y * V(1.25f), z * V(1.25f), _seed + 80, 3, 0.55f));
        var light = filled * (V(VeilGas) * (V(VeilEven) + V(VeilShaped) * shape * shape) + strands * strands * shape * V(VeilWisps * wisps))
            * (Vector<float>.One - lane * V(lanes)) * V(_look.Brightness) * through * room;
        light *= light / (light + cloud + V(1e-6f));

        var other = Smooth(-0.10f, 0.60f, wx) * V(0.7f);
        red = light * (V(_veilMain.X) + V(_veilSecond.X - _veilMain.X) * other);
        green = light * (V(_veilMain.Y) + V(_veilSecond.Y - _veilMain.Y) * other);
        blue = light * (V(_veilMain.Z) + V(_veilSecond.Z - _veilMain.Z) * other);
    }

    private static Vector<float> Tone(float deep, float main, float second, Vector<float> pale, Vector<float> hot)
    {
        var c = V(deep) + V(main - deep) * pale;
        return c + (V(second) - c) * hot * V(0.90f);
    }

    /// <summary>How much gas and dust there is at a point, and how strongly it catches the sun.</summary>
    private void Medium(Vector<float> x, Vector<float> y, Vector<float> z, Vector<float> distance,
        out Vector<float> gas, out Vector<float> dust, out Vector<float> facing)
    {
        // Fade to nothing before the edge of the volume.
        var body = Vector<float>.One - Smooth(0.25f, 1.25f, distance);
        // Push the point around with slow noise: straight noise looks like fog, bent noise like something that flowed.
        var wx = SkyNoise.Cloud(x * V(1.9f), y * V(1.9f), z * V(1.9f), _seed + 1, 3);
        var wy = SkyNoise.Cloud(x * V(1.9f), y * V(1.9f), z * V(1.9f), _seed + 2, 3);
        var wz = SkyNoise.Cloud(x * V(1.9f), y * V(1.9f), z * V(1.9f), _seed + 3, 2);
        Vector<float> shape;
        switch (_look.Family)
        {
            case SkyFamily.Wisps:
            {
                // Long and thin along the cloud's own x axis.
                var sx = x * V(1.1f) + wx * V(0.14f); var sy = y * V(7.5f) + wy * V(0.80f); var sz = z * V(4.0f) + wz * V(0.5f);
                shape = SkyNoise.Cloud(sx, sy, sz, _seed + 10, 5, 0.52f);
                var strands = SkyNoise.Ridge(sx * V(1.3f), sy * V(1.3f), sz * V(1.3f), _seed + 20, 4);
                gas = Vector.Max(body * V(1.15f) + shape * V(0.95f) - V(0.62f), Vector<float>.Zero);
                gas *= V(0.35f) + strands * strands * V(7.5f);
                dust = Vector.Max(-shape * V(1.2f) - V(0.25f), Vector<float>.Zero) * body * V(3f);
                break;
            }
            case SkyFamily.Dust:
            {
                var sx = x * V(1.5f) + wx * V(0.35f); var sy = y * V(2.4f) + wy * V(0.35f); var sz = z * V(2.0f) + wz * V(0.35f);
                shape = SkyNoise.Cloud(sx, sy, sz, _seed + 10, 5, 0.52f);
                var bank = SkyNoise.Cloud(sx * V(1.15f) + V(_bankShift), sy * V(1.15f), sz * V(1.15f), _seed + 30, 7, 0.56f);
                gas = Vector.Max(body * V(0.9f) + shape * V(0.9f) - V(0.38f), Vector<float>.Zero) * V(1.7f);
                // The banks stand on the near side of the glow and have hard edges.
                dust = Smooth(0.04f, 0.30f, bank) * body * (Vector<float>.One - Smooth(-0.05f, 0.30f, z)) * V(34f);
                break;
            }
            default:
            {
                var sx = x * V(3.0f) + wx * V(1.05f); var sy = y * V(3.0f) + wy * V(1.05f); var sz = z * V(3.0f) + wz * V(1.05f);
                shape = SkyNoise.Cloud(sx, sy, sz, _seed + 10, 6, 0.56f);
                var strands = SkyNoise.Ridge(sx * V(0.75f), sy * V(0.75f), sz * V(0.75f), _seed + 20, 6);
                gas = Vector.Max(body * V(1.25f) + shape * V(1.15f) - V(0.74f), Vector<float>.Zero);
                gas *= V(0.18f) + strands * strands * V(7.5f);
                dust = Vector.Max(-shape * V(1.5f) + strands * V(0.55f) - V(0.40f), Vector<float>.Zero) * body * (Vector<float>.One - Smooth(-0.15f, 0.2f, z)) * V(26f);
                break;
            }
        }
        // Strictly nothing at the edge of the volume. Whole groups of rays are skipped beyond it, so anything left there would
        // end in a staircase whose steps are as wide as the processor's vectors.
        gas *= Vector<float>.One - Smooth(0.90f, 1.25f, distance);
        // Compare with the cloud a step nearer the sun: less there means this side faces it.
        const float reach = 0.10f;
        var towardSun = SkyNoise.Cloud((x + V(_sun.X * reach)) * V(2.6f), (y + V(_sun.Y * reach)) * V(2.6f), (z + V(_sun.Z * reach)) * V(2.6f), _seed + 40, 2);
        var here = SkyNoise.Cloud(x * V(2.6f), y * V(2.6f), z * V(2.6f), _seed + 40, 2);
        var slope = (here - towardSun) * V(1.5f) + (x * V(_sun.X) + y * V(_sun.Y) + z * V(_sun.Z)) * V(0.7f);
        facing = V(0.45f) + V(1.1f) * Smooth(-0.7f, 0.7f, slope);
    }
}
