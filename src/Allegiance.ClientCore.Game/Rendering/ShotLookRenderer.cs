using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX4 — draws the looks of <see cref="ShotLook"/> with ShotLook.fx. <see cref="Begin"/>, any number of
/// <see cref="Add"/> and <see cref="AddFlash"/>, then <see cref="Draw"/>: at most seven draw calls for all shots together, and three
/// more for the laser cannons of <see cref="LaserCannonLook"/>.
/// Positions are relative to the camera. Nothing is allocated once the lists have grown to the largest battle seen.</summary>
public sealed class ShotLookRenderer : IDisposable
{
    public const string ShaderPath = "Content/Shaders/ShotLook.ogl.mgfxo";

    /// <summary>Quads per draw call: 16-bit indices reach no further.</summary>
    private const int MaxQuads = 8000;

    internal struct Vertex : IVertexType
    {
        public Vector4 Position, Local, Eye, Shape;
        public Color Main, Accent;

        public static readonly VertexDeclaration Declaration = new(
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.Position, 0),
            new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(32, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1),
            new VertexElement(48, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2),
            new VertexElement(64, VertexElementFormat.Color, VertexElementUsage.Color, 0),
            new VertexElement(68, VertexElementFormat.Color, VertexElementUsage.Color, 1));
        readonly VertexDeclaration IVertexType.VertexDeclaration => Declaration;
    }

    /// <summary>One list per technique: near and far of each form, the flash, and the same three for the laser cannons (FX5).</summary>
    private struct Batch { public Vertex[] Vertices; public int Quads; }

    private const int FlashBatch = 6, CannonBatch = 7, CannonFarBatch = 8, CannonFlashBatch = 9;
    private readonly GraphicsDevice _gd;
    private readonly Effect _effect;
    private readonly EffectParameter _viewProj, _noiseTexture;
    private readonly EffectTechnique[] _arc, _plasma;
    private readonly Texture2D _noise;
    private readonly RasterizerState _cullNone = new() { CullMode = CullMode.None };
    private readonly Batch[] _batches = new Batch[10];
    private readonly EffectTechnique _cannonArc, _cannonPlasma;
    private short[] _indices = [];
    private Matrix _matrix;
    private Vector3 _eye, _forward, _right, _up;
    private float _tanX, _tanY;
    private float _pixelAtUnit, _near;

    public ShotLookRenderer(Effect effect)
    {
        _effect = effect;
        _gd = effect.GraphicsDevice;
        _noise = AlephNoise.Create(_gd);
        _viewProj = effect.Parameters["ViewProj"] ?? throw new InvalidOperationException("ShotLook shader has no ViewProj");
        _noiseTexture = effect.Parameters["NoiseTexture"] ?? throw new InvalidOperationException("ShotLook shader has no NoiseTexture");
        _arc = [T("StreakArc"), T("RingArc"), T("BallArc"), T("StreakFar"), T("RingFar"), T("BallFar"), T("Flash"), T("CannonArc"), T("CannonFar"), T("CannonFlash")];
        _cannonArc = T("CannonArc"); _cannonPlasma = T("CannonPlasma");
        _plasma = [T("StreakPlasma"), T("RingPlasma"), T("BallPlasma"), .. _arc[3..]];
        for (int i = 0; i < _batches.Length; i++) _batches[i].Vertices = new Vertex[4 * 64];
    }

    private EffectTechnique T(string name) => _effect.Techniques[name]
        ?? throw new InvalidOperationException($"ShotLook shader has no technique {name}");

    /// <summary>Quads waiting to be drawn.</summary>
    public int Count { get { int n = 0; foreach (var b in _batches) n += b.Quads; return n; } }

    /// <summary>Draw calls of the last <see cref="Draw"/>.</summary>
    public int DrawCalls { get; private set; }

    /// <summary>Low effects: every shot has the plain form it has far away.</summary>
    public bool Simple { get; set; }

    public void Begin(in Matrix view, in Matrix projection, int viewportHeight)
    {
        for (int i = 0; i < _batches.Length; i++) _batches[i].Quads = 0;
        _matrix = view * projection;
        // The world is camera-relative; an eye of a headset sits a little beside its origin.
        var axes = CameraAxes.From(view);
        _eye = -(axes.Right * view.M41 + axes.Up * view.M42 + axes.Backward * view.M43);
        _forward = -axes.Backward; _right = axes.Right; _up = axes.Up;
        // Half the picture, seen from the eye. A headset's picture is not centred: take its wider half.
        _tanX = (1f + MathF.Abs(projection.M31)) / MathF.Max(projection.M11, 1e-4f);
        _tanY = (1f + MathF.Abs(projection.M32)) / MathF.Max(projection.M22, 1e-4f);
        _near = MathF.Abs(projection.M33) > 1e-6f ? projection.M43 / projection.M33 : 0f;
        _pixelAtUnit = 2f / (MathF.Max(projection.M22, 1e-4f) * Math.Max(viewportHeight, 1));
    }

    /// <summary>World size of one pixel at this distance.</summary>
    public float PixelAt(float distance) => _pixelAtUnit * distance;

    /// <summary>Queue one shot.</summary>
    /// <param name="travelled">Units flown since the gun: a streak's tail does not reach back through the hull that fired it.</param>
    /// <param name="spin">The type's own spin so far, in radians (native <c>Igc/projectileIGC.cpp:76-80</c>).</param>
    /// <param name="life">What <see cref="ShotLookShape.Life"/> leaves of the light.</param>
    public void Add(in ShotStyle style, Vector3 centre, Vector3 direction, float spin, float seconds, float seed, float life, float travelled)
    {
        if (life <= 0f) return;
        float half = 0f;
        if (style.Form == ShotForm.Streak)
        {
            centre += direction * style.Offset;
            float back = style.Over ? style.HalfLength : Math.Clamp(travelled + 1f, 1f, style.HalfLength);
            half = (style.HalfLength + back) * 0.5f;
            centre += direction * ((style.HalfLength - back) * 0.5f);
        }
        var axis = style.Form == ShotForm.Ring ? RingAxis(centre - _eye, direction, seconds * style.Pace, seed) : direction;
        Queue(style, centre, axis, spin, seconds * style.Pace, seed, life, style.Radius, half, style.Heart);
        if (style.SecondRing > 0f)
            Queue(style, centre, RingAxis(centre - _eye, direction, seconds * style.Pace + 1.7f, seed), -spin, seconds * style.Pace, seed * 0.7f, life * 0.8f, style.Radius * style.SecondRing, 0f, 0f);
    }

    /// <summary>A ring flies face forward like a smoke ring and wobbles as it turns. Seen from the side it would close to a
    /// line, so it leans towards the viewer until it is at least a third open.</summary>
    public static Vector3 RingAxis(Vector3 fromEye, Vector3 direction, float seconds, float seed)
    {
        const float Open = 0.42f;
        var side = Vector3.Cross(direction, MathF.Abs(direction.Y) < 0.9f ? Vector3.Up : Vector3.Right);
        side.Normalize();
        var up = Vector3.Cross(side, direction);
        float turn = seconds * 5.0f + seed * MathHelper.TwoPi;
        var axis = Vector3.Normalize(direction + (side * MathF.Cos(turn) + up * MathF.Sin(turn)) * 0.34f);
        float distance = fromEye.Length();
        if (distance < 1e-3f) return axis;
        var away = fromEye / distance;
        // Which way it leans depends on the flight alone, so the wobble never flips it: it changes once, as the ring passes.
        float sign = Vector3.Dot(direction, away) >= 0f ? 1f : -1f;
        float facing = Vector3.Dot(axis, away) * sign;
        var flat = axis - away * (facing * sign);
        if (flat.LengthSquared() < 1e-6f) return axis;
        flat.Normalize();
        // The larger of the two, without a corner.
        float wanted = MathF.Min(1f, 0.5f * (facing + Open + MathF.Sqrt((facing - Open) * (facing - Open) + 0.01f)));
        return away * (wanted * sign) + flat * MathF.Sqrt(1f - wanted * wanted);
    }

    /// <summary>Queue the flash at a gun.</summary>
    public void AddFlash(in ShotStyle style, Vector3 centre, Vector3 direction, float seed, float light)
    {
        if (light <= 0f) return;
        float distance = Vector3.Distance(centre, _eye);
        Queue(style with { Form = ShotForm.Ball }, centre, direction, 0f, 0f, seed, light,
            ShotLookShape.FlashRadius(style.Radius, distance), 0f, 0f, flash: true);
    }

    /// <summary>FX5 — queue a laser cannon's bolt (<see cref="ShotForm.Cannon"/>). It covers the native model's own length: from the
    /// shot's position, which is never behind the gun, to the model's end.</summary>
    public void AddCannon(in ShotStyle style, Vector3 centre, Vector3 direction, float spin, float seconds, float seed, float life)
    {
        if (life <= 0f) return;
        centre += direction * style.Offset;
        Queue(style, centre, direction, spin, seconds, seed, life * ShotLookShape.CannonFar(style, Vector3.Distance(centre, _eye)), style.Radius, style.HalfLength, style.Heart);
    }

    /// <summary>FX5 — queue the flash of a laser cannon.</summary>
    /// <param name="age">0 to 1 over the flash's life.</param>
    public void AddCannonFlash(in ShotStyle style, Vector3 centre, Vector3 direction, float age, float seed, float light, bool own)
    {
        if (light <= 0f) return;
        Queue(style, centre, direction, 0f, age, seed, light, ShotLookShape.CannonFlashRadius(style.Radius, Vector3.Distance(centre, _eye), own), 0f, 0f, flash: true);
    }

    private void Queue(in ShotStyle style, Vector3 centre, Vector3 axis, float spin, float seconds, float seed, float light,
        float radius, float half, float heart, bool flash = false)
    {
        var to = centre - _eye;
        if (Vector3.Dot(to, _forward) < -(half + radius * 2f)) return;
        // The quad stands on the part of a streak that is in front of the eye: a long beam reaches from far ahead to behind it.
        float shift = 0f, part = half, back = -half, front = half;
        if (half > 0f)
        {
            float close = style.Form == ShotForm.Cannon ? MathF.Max(2f, _near) : 2f;
            float ahead = Vector3.Dot(to, _forward), slope = Vector3.Dot(axis, _forward), low = -half, high = half;
            if (slope > 1e-4f) low = MathF.Max(low, (close - ahead) / slope);
            else if (slope < -1e-4f) high = MathF.Min(high, (close - ahead) / slope);
            else if (ahead < close) return;
            if (style.Form == ShotForm.Cannon)
            {
                // FX5 — only the part whose glow is in the picture. The rest would bend the quad past what a flat card can cover.
                Side(_right, _tanX, ref low, ref high); Side(-_right, _tanX, ref low, ref high);
                Side(_up, _tanY, ref low, ref high); Side(-_up, _tanY, ref low, ref high);
                void Side(Vector3 way, float tan, ref float from, ref float until)
                {
                    float at = Vector3.Dot(to, way) - tan * ahead - radius * 3f * (1f + tan), grows = Vector3.Dot(axis, way) - tan * slope;
                    if (grows > 1e-5f) until = MathF.Min(until, -at / grows);
                    else if (grows < -1e-5f) from = MathF.Max(from, -at / grows);
                    else if (at > 0f) until = from;
                }
            }
            if (high <= low) return;
            shift = (low + high) * 0.5f; part = (high - low) * 0.5f;
            if (style.Form == ShotForm.Cannon)
            {
                // FX5 — a quad through the middle of the line cannot reach an end that lies more than 90 degrees beside it. Where
                // the angle between the two ends is halved, both are always less than that.
                float a = (to + axis * low).Length(), b = (to + axis * high).Length();
                shift = low + (high - low) * a / MathF.Max(a + b, 1e-3f);
            }
            (back, front) = style.Form == ShotForm.Cannon ? (low - shift, high - shift) : (-part, part);
            to += axis * shift;
        }
        float distance = to.Length();
        if (distance < 1e-3f) return;
        float pixel = PixelAt(distance), pixels = radius / pixel;
        float detail = Simple ? 0f : ShotLookShape.Detail(pixels);
        light *= flash ? 1f : ShotLookShape.Far(style, pixels);
        // Below a few pixels the shape stops shrinking; its light does not grow with it (the shader's sqrt terms).
        float unit = MathF.Max(radius, pixel * 2.8f);
        if (unit > radius) light *= MathF.Sqrt(radius / unit);

        // The shot's own axes, z along its flight. The spin only turns the pattern.
        var x = Vector3.Cross(MathF.Abs(axis.Y) < 0.99f ? Vector3.Up : Vector3.Right, axis);
        x.Normalize();
        var y = Vector3.Cross(axis, x);
        if (spin != 0f)
        {
            float c = MathF.Cos(spin), s = MathF.Sin(spin);
            (x, y) = (x * c + y * s, y * c - x * s);
        }

        // The quad: through the centre, facing the eye, long side along the streak as the eye sees it.
        var away = to / distance;
        var along = axis - away * Vector3.Dot(axis, away);
        float length = along.Length();
        along = length > 1e-3f ? along / length : x - away * Vector3.Dot(x, away);
        along.Normalize();
        var across = Vector3.Cross(away, along);
        float least = style.Form == ShotForm.Cannon ? 0.005f : 0.08f;
        float reach = unit * (style.Form switch { ShotForm.Streak => 1f, ShotForm.Cannon when !flash => 1f, ShotForm.Ring => 1.52f, _ => 1.66f });
        float from = -reach, until = reach, wide = reach, wideUntil = reach;
        float depth = Depth(centre), depthFrom = depth, depthUntil = depth;
        float bottom = 0f, top = 0f;   // the bolt's ends along the quad
        if (half > 0f)
        {
            var (tail, tailWide) = Project(back);
            var (head, headWide) = Project(front);
            (bottom, top) = (tail, head);
            from = MathF.Min(tail - tailWide, head - headWide); until = MathF.Max(head + headWide, tail + tailWide);
            wide = wideUntil = MathF.Max(tailWide, headWide);
            if (style.Form == ShotForm.Cannon && head - tail > tailWide + headWide)
            {
                // As wide at each end as the glow is there: a bolt that passes the eye is a hundred times wider at one end.
                wide = tailWide; wideUntil = headWide;
                float all = until - from;
                if (headWide > tailWide) wideUntil = tailWide + (headWide - tailWide) * all / (head - from);
                else wide = headWide + (tailWide - headWide) * all / (until - tail);
            }
            depthFrom = Depth(centre + axis * (shift + back)); depthUntil = Depth(centre + axis * (shift + front));
        }

        ref var batch = ref _batches[style.Form == ShotForm.Cannon ? flash ? CannonFlashBatch : detail > 0f ? CannonBatch : CannonFarBatch
            : flash ? FlashBatch : (int)style.Form + (detail > 0f ? 0 : 3)];
        int at = batch.Quads * 4;
        if (at + 4 > batch.Vertices.Length) Array.Resize(ref batch.Vertices, batch.Vertices.Length * 2);
        batch.Quads++;
        float scale = 1f / unit;
        var from0 = _eye - centre;
        var eye = new Vector4(Vector3.Dot(from0, x) * scale, Vector3.Dot(from0, y) * scale, Vector3.Dot(from0, axis) * scale, half * scale);
        var shape = new Vector4(ShotLookShape.MinHalfPixels * pixel * scale, flash ? 1f : detail, light, seed);
        var main = new Color(style.Main.X, style.Main.Y, style.Main.Z, heart);
        var accent = new Color(style.Accent.X, style.Accent.Y, style.Accent.Z, style.Repair ? 1f : style.Strength);
        var vertices = batch.Vertices;
        if (style.Form == ShotForm.Cannon && half > 0f)
        {
            float middle = Depth(centre + axis * shift);
            float lean = Vector3.Dot(across, _forward);
            bool behind = MathF.Min(Ahead(along * from) - MathF.Abs(lean) * wide, Ahead(along * until) - MathF.Abs(lean) * wideUntil) < 1e-2f;
            // Seen end on the glow is wider than the bolt is long, and there is no slope to follow outwards: its depth stays between
            // the ends' own, so that the hull behind a bolt does not come through it.
            bool follow = top - bottom > (wide + wideUntil) * 0.5f;
            float low = depthFrom * Ahead(along * bottom), high = depthUntil * Ahead(along * top);
            Put(at, from, wide, Deep(from, wide)); Put(at + 1, until, wideUntil, Deep(until, wideUntil));
            Put(at + 2, from, -wide, Deep(from, -wide)); Put(at + 3, until, -wideUntil, Deep(until, -wideUntil));

            // FX5 — a corner of a bolt that passes the eye lies behind it. The depth there is no real one: it is the value that
            // makes the picture's depth right along the bolt. With the end's own depth the card would cut the bolt off.
            float Deep(float u, float v)
            {
                if (!follow) return behind ? middle : u < (from + until) * 0.5f ? depthFrom : depthUntil;
                float deep = low + (high - low) * (u - bottom) / (top - bottom) + middle * lean * v;
                float w = Ahead(along * u + across * v);
                if (MathF.Abs(w) < 1e-3f) w = 1e-3f;
                return deep / w;
            }
            float Ahead(Vector3 offset) => Vector3.Dot(to + offset, _forward);
        }
        else
        {
            Put(at, from, wide, depthFrom); Put(at + 1, until, wideUntil, depthUntil);
            Put(at + 2, from, -wide, depthFrom); Put(at + 3, until, -wideUntil, depthUntil);
        }

        void Put(int i, float u, float v, float z)
        {
            var offset = along * u + across * v + axis * shift;
            ref var p = ref vertices[i];
            p.Position = new Vector4(centre + offset, z);
            p.Local = new Vector4(Vector3.Dot(offset, x) * scale, Vector3.Dot(offset, y) * scale, Vector3.Dot(offset, axis) * scale, seconds);
            p.Eye = eye; p.Shape = shape; p.Main = main; p.Accent = accent;
        }

        // Where the streak's end lands on the quad's plane as the eye sees it, and how wide the glow is there.
        (float At, float Wide) Project(float end)
        {
            var point = to + axis * end;
            float ahead = Vector3.Dot(point, away), nearest = distance * least;
            if (ahead < nearest)
            {
                // The end is beside or behind the eye: stop where the line leaves the view.
                float slope = Vector3.Dot(axis, away) * MathF.Sign(end);
                float cut = slope < -1e-3f ? (nearest - distance) / slope : MathF.Abs(end);
                point = to + axis * (MathF.Min(cut, MathF.Abs(end)) * MathF.Sign(end));
                ahead = nearest;
            }
            float grow = distance / ahead;
            float room = 1.05f;
            // Beside the eye the glow is seen under a wide angle, where a flat card has to be larger than the glow is.
            if (least < 0.08f) { float near = MathF.Min(reach / MathF.Max(point.Length(), 1e-3f), 0.75f); room += near * 2.5f; }
            return (Vector3.Dot(point, along) * grow, reach * MathF.Max(grow, 0.2f) * room);
        }
    }

    /// <summary>Normalised depth of a point; the near plane for one in front of it.</summary>
    private float Depth(Vector3 p)
    {
        float w = p.X * _matrix.M14 + p.Y * _matrix.M24 + p.Z * _matrix.M34 + _matrix.M44;
        float z = p.X * _matrix.M13 + p.Y * _matrix.M23 + p.Z * _matrix.M33 + _matrix.M43;
        return w <= 1e-3f ? 0f : Math.Clamp(z / w, 0f, 1f);
    }

    public void Draw(ShotLook look, LaserCannonLook cannon = LaserCannonLook.Standard)
    {
        DrawCalls = 0;
        if (Count == 0) return;
        _viewProj.SetValue(_matrix);
        _noiseTexture.SetValue(_noise);
        _gd.BlendState = AlephLookRenderer.Over;
        _gd.DepthStencilState = DepthStencilState.DepthRead;
        _gd.RasterizerState = _cullNone;
        var techniques = look == ShotLook.Plasma ? _plasma : _arc;
        for (int i = 0; i < _batches.Length; i++)
        {
            ref var batch = ref _batches[i];
            if (batch.Quads == 0) continue;
            Indices(Math.Min(batch.Quads, MaxQuads));
            _effect.CurrentTechnique = i == CannonBatch ? cannon == LaserCannonLook.Plasma ? _cannonPlasma : _cannonArc : techniques[i];
            _effect.CurrentTechnique.Passes[0].Apply();
            for (int first = 0; first < batch.Quads; first += MaxQuads)
            {
                int quads = Math.Min(batch.Quads - first, MaxQuads);
                _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, batch.Vertices, first * 4, quads * 4, _indices, 0, quads * 2, Vertex.Declaration);
                DrawCalls++;
            }
            batch.Quads = 0;
        }
        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    private void Indices(int quads)
    {
        int have = _indices.Length / 6;
        if (have >= quads) return;
        int want = Math.Min(MaxQuads, Math.Max(quads, Math.Max(have * 2, 64)));
        Array.Resize(ref _indices, want * 6);
        for (int q = have; q < want; q++)
        {
            int i = q * 6, v = q * 4;
            _indices[i] = (short)v; _indices[i + 1] = (short)(v + 1); _indices[i + 2] = (short)(v + 2);
            _indices[i + 3] = (short)(v + 2); _indices[i + 4] = (short)(v + 1); _indices[i + 5] = (short)(v + 3);
        }
    }

    public void Dispose()
    {
        _noise.Dispose();
        _cullNone.Dispose();
    }
}
