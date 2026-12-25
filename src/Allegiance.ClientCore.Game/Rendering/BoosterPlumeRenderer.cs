using System;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>BP1 — draws looks A and B of <see cref="BoosterLook"/> from <see cref="BoosterPlumes"/> with BoosterPlume.fx: one draw
/// call for all smoke, one for the small flames and one for the others, as long as 16-bit indices reach. Nothing is allocated once the arrays have grown to
/// the largest battle seen.</summary>
public sealed class BoosterPlumeRenderer : IDisposable
{
    public const string ShaderPath = "Content/Shaders/BoosterPlume.ogl.mgfxo";

    internal struct Vertex : IVertexType
    {
        public Vector4 Position, Local, Eye, Shape, Bend;
        public Color Main;

        public static readonly VertexDeclaration Declaration = new(
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.Position, 0),
            new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(32, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1),
            new VertexElement(48, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2),
            new VertexElement(64, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 3),
            new VertexElement(80, VertexElementFormat.Color, VertexElementUsage.Color, 0));
        readonly VertexDeclaration IVertexType.VertexDeclaration => Declaration;
    }

    private const int Sides = 6, Rings = 4, TubeVertices = Sides * Rings, TubeTriangles = (Rings - 1) * Sides * 2 + 2 * (Sides - 2);
    private const int MaxTubes = 65535 / TubeVertices, MaxCards = 8000;

    private readonly GraphicsDevice _gd;
    private readonly Effect _effect;
    private readonly EffectParameter _viewProj, _noiseTexture;
    private readonly EffectTechnique _flamePlain, _flameJet, _flameBlaze, _puffPlain, _puff;
    private readonly Texture2D _noise;
    // Only the far side of a tube is drawn: it is there also when the eye is inside.
    private readonly RasterizerState _farSide = new() { CullMode = CullMode.CullClockwiseFace };
    private readonly RasterizerState _cullNone = new() { CullMode = CullMode.None };
    private readonly int[] _order = new int[BoosterPlumes.MaxShips];
    // Flames too small to show a pattern have their own array, for the simple technique: most of a large battle.
    private Vertex[] _tubes = new Vertex[TubeVertices * 64], _smallTubes = new Vertex[TubeVertices * 64], _cards = new Vertex[4 * 1024];
    private short[] _cardIndices = [];
    private readonly short[] _tubeIndices = new short[MaxTubes * TubeTriangles * 3];
    private int _tubeCount, _smallCount, _cardCount;
    private Matrix _matrix;
    private Vector3 _world, _eye, _forward, _right, _up;
    private float _pixelAtUnit;

    public BoosterPlumeRenderer(Effect effect)
    {
        _effect = effect;
        _gd = effect.GraphicsDevice;
        _noise = AlephNoise.Create(_gd);
        _viewProj = effect.Parameters["ViewProj"] ?? throw new InvalidOperationException("BoosterPlume shader has no ViewProj");
        _noiseTexture = effect.Parameters["NoiseTexture"] ?? throw new InvalidOperationException("BoosterPlume shader has no NoiseTexture");
        _flamePlain = T("FlamePlain"); _flameJet = T("FlameJet"); _flameBlaze = T("FlameBlaze"); _puffPlain = T("PuffPlain"); _puff = T("Puff");
        int at = 0;
        for (int tube = 0; tube < MaxTubes; tube++)
        {
            int v = tube * TubeVertices;
            for (int ring = 0; ring < Rings - 1; ring++)
                for (int s = 0; s < Sides; s++)
                {
                    int a = v + ring * Sides + s, b = v + ring * Sides + (s + 1) % Sides;
                    Triangle(a, b, a + Sides); Triangle(b, b + Sides, a + Sides);
                }
            int end = v + (Rings - 1) * Sides;
            for (int s = 1; s < Sides - 1; s++) { Triangle(v, v + s + 1, v + s); Triangle(end, end + s, end + s + 1); }
        }

        void Triangle(int a, int b, int c) { _tubeIndices[at++] = (short)a; _tubeIndices[at++] = (short)b; _tubeIndices[at++] = (short)c; }
        EffectTechnique T(string name) => _effect.Techniques[name] ?? throw new InvalidOperationException($"BoosterPlume shader has no technique {name}");
    }

    public int DrawCalls { get; private set; }
    public int Flames => _tubeCount + _smallCount;
    public int Cards => _cardCount;

    /// <summary>Low effects: plain flames, and half the puffs without a pattern.</summary>
    public bool Simple { get; set; }

    /// <summary>For measurements: leave out the flames or the smoke.</summary>
    public bool NoFlames { get; set; }
    public bool NoSmoke { get; set; }

    public void Draw(BoosterPlumes plumes, Vector3 eye, in Matrix view, in Matrix projection, int viewportHeight, SectorLighting? light)
    {
        DrawCalls = 0; _tubeCount = _smallCount = _cardCount = 0;
        _matrix = view * projection;
        _world = eye;
        // The world is camera-relative; an eye of a headset sits a little beside its origin.
        var axes = CameraAxes.From(view);
        _eye = -(axes.Right * view.M41 + axes.Up * view.M42 + axes.Backward * view.M43);
        _forward = -axes.Backward; _right = axes.Right; _up = axes.Up;
        _pixelAtUnit = 2f / (MathF.Max(projection.M22, 1e-4f) * Math.Max(viewportHeight, 1));

        if (!NoSmoke) GatherSmoke(plumes, light);
        if (!NoFlames) foreach (var ship in plumes.Ships) AddFlames(plumes, ship);
        if (Flames + _cardCount == 0) return;

        _viewProj.SetValue(_matrix);
        _noiseTexture.SetValue(_noise);
        _gd.BlendState = AlephLookRenderer.Over;
        _gd.DepthStencilState = DepthStencilState.DepthRead;
        if (_cardCount > 0)
        {
            _gd.RasterizerState = _cullNone;
            Indices(Math.Min(_cardCount, MaxCards));
            _effect.CurrentTechnique = Simple ? _puffPlain : _puff;
            _effect.CurrentTechnique.Passes[0].Apply();
            for (int first = 0; first < _cardCount; first += MaxCards, DrawCalls++)
            {
                int n = Math.Min(_cardCount - first, MaxCards);
                _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _cards, first * 4, n * 4, _cardIndices, 0, n * 2, Vertex.Declaration);
            }
        }
        Tubes(_smallTubes, _smallCount, _flamePlain);
        Tubes(_tubes, _tubeCount, Simple ? _flamePlain : plumes.Look == BoosterLook.Blaze ? _flameBlaze : _flameJet);
        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    private void Tubes(Vertex[] tubes, int count, EffectTechnique technique)
    {
        if (count == 0) return;
        _gd.RasterizerState = _farSide;
        _effect.CurrentTechnique = technique;
        technique.Passes[0].Apply();
        for (int first = 0; first < count; first += MaxTubes, DrawCalls++)
        {
            int n = Math.Min(count - first, MaxTubes);
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, tubes, first * TubeVertices, n * TubeVertices, _tubeIndices, 0, n * TubeTriangles, Vertex.Declaration);
        }
    }

    // ---- flames ----
    private void AddFlames(BoosterPlumes plumes, in BoostingShip ship)
    {
        var at = ship.Position - _world;
        float distance = Vector3.Distance(at, _eye);
        float light = BoosterShape.Light(ship.Power);
        if (light <= 0f) return;
        float kick = BoosterShape.Kick(plumes.SecondsLit(ship.Id));
        int count = ship.Ports?.Count ?? 0;
        if (count == 0)
        {
            // Today's point behind the hull's centre, so that no ship loses its booster.
            float r = ship.Radius * 0.09f;
            Flame(plumes, ship, at + ship.Back * (ship.Radius * ShipEngineTrailParticles.AftCenterFraction), r, ship.Radius * 0.09f, light, kick, 0);
            return;
        }
        for (int i = 0; i < count; i++)
        {
            var port = ship.Ports![i];
            if (!port.Flame) continue;
            Flame(plumes, ship, at + Offset(ship.Right, ship.Up, ship.Back, port, ship.ModelScale), port.Radius * ship.ModelScale, 0f, light, kick, i);
        }
    }

    private static Vector3 Offset(Vector3 right, Vector3 up, Vector3 back, in ExhaustPort port, float scale)
        => (-right * port.Centre.X + up * port.Centre.Y - back * port.Centre.Z) * scale;

    private void Flame(BoosterPlumes plumes, in BoostingShip ship, Vector3 centre, float nozzle, float exact, float light, float kick, int number)
    {
        float radius = exact > 0f ? exact : BoosterShape.FlameRadius(nozzle, ship.Radius);
        float full = BoosterShape.FlameLength(plumes.Look, radius, ship.Radius);
        float length = full * BoosterShape.Reach(ship.Power) * (1f + BoosterShape.KickLength * kick);
        var to = centre - _eye;
        var tip = to + ship.Back * length;
        // The flame's nearest place, for the size of a pixel and for the fade in front of the eye.
        float along = Math.Clamp(-Vector3.Dot(to, ship.Back), 0f, length);
        float distance = (to + ship.Back * along).Length();
        if (Vector3.Dot(to, _forward) < -3f * radius && Vector3.Dot(tip, _forward) < -3f * radius) return;
        light *= EffectLooks.Smooth(1.5f * radius, 6f * radius, distance);
        // Never thinner than a pixel; the light does not grow with it. Very far away it only gets dimmer.
        float pixel = _pixelAtUnit * MathF.Max(to.Length(), 1e-3f), drawn = MathF.Max(radius, pixel * 0.75f);
        light *= radius / drawn;
        if (light < 0.004f) return;
        float detail = Simple ? 0f : EffectLooks.Smooth(1.2f, 3.5f, radius / pixel);

        bool small = !Simple && detail <= 0f;
        ref var tubes = ref small ? ref _smallTubes : ref _tubes;
        ref int count = ref small ? ref _smallCount : ref _tubeCount;
        if ((count + 1) * TubeVertices > tubes.Length) Array.Resize(ref tubes, tubes.Length * 2);
        float scale = 1f / drawn, len = length * scale;
        float seconds = full / (BoosterShape.SmokeLengths(plumes.Look) * full) * BoosterShape.SmokeSeconds(plumes.Look);
        var bent = plumes.Bend(ship.Id, seconds, length);
        // The nozzle's own axes: x right, y up, z back.
        var bend = new Vector4(Vector3.Dot(bent, ship.Right) * scale, Vector3.Dot(bent, ship.Up) * scale, 0f, 0f);
        var from = _eye - centre;
        var eye = new Vector4(Vector3.Dot(from, ship.Right) * scale, Vector3.Dot(from, ship.Up) * scale, Vector3.Dot(from, ship.Back) * scale, len);
        float seed = ((ship.Id * 37 + number * 59) & 255) / 256f;
        var shape = new Vector4(kick, detail, light, seed);
        float tube = (plumes.Look == BoosterLook.Blaze && !Simple && !small ? 3.4f : 2.6f) * 1.16f;
        var colours = plumes.Look == BoosterLook.Blaze ? Color.White : Color.Black;
        int v = count++ * TubeVertices;
        for (int ring = 0; ring < Rings; ring++)
        {
            float h = ring / (Rings - 1f), z = h * len;
            var side = bent * (h * h);
            // Half a radius nearer to the eye at the opening, or the nozzle's own rim would cut the flame.
            float depth = Depth(centre + ship.Back * (h * length + radius * 0.4f) + side);
            for (int s = 0; s < Sides; s++)
            {
                float a = s * MathHelper.TwoPi / Sides, x = MathF.Cos(a) * tube + bend.X * h * h, y = MathF.Sin(a) * tube + bend.Y * h * h;
                ref var p = ref tubes[v++];
                p.Position = new Vector4(centre + (ship.Right * x + ship.Up * y) * drawn + ship.Back * (h * length), depth);
                p.Local = new Vector4(x, y, z, plumes.Now); p.Eye = eye; p.Shape = shape; p.Bend = bend; p.Main = colours;
            }
        }
    }

    /// <summary>Normalised depth of a point; the near plane for one in front of it.</summary>
    private float Depth(Vector3 p)
    {
        float w = p.X * _matrix.M14 + p.Y * _matrix.M24 + p.Z * _matrix.M34 + _matrix.M44;
        float z = p.X * _matrix.M13 + p.Y * _matrix.M23 + p.Z * _matrix.M33 + _matrix.M43;
        return w <= 1e-3f ? 0f : Math.Clamp(z / w, 0f, 1f);
    }

    // ---- smoke ----
    private void GatherSmoke(BoosterPlumes plumes, SectorLighting? light)
    {
        var trails = plumes.Trails;
        int count = 0;
        for (int i = 0; i < trails.Length; i++)
        {
            if (!trails[i].InUse) continue;
            // Farthest first: near smoke covers far smoke.
            int k = count++;
            while (k > 0 && trails[_order[k - 1]].Distance < trails[i].Distance) { _order[k] = _order[k - 1]; k--; }
            _order[k] = i;
        }
        var tint = EnhancedVfx.LitSmokeTint(light);
        var lit = Vector3.Min(tint * 1.55f, new Vector3(0.95f));
        var shadow = new Vector4(tint * 0.42f, 0f);
        var sun = light is { } l ? -PoseConverter.ToXna(l.KeyDirection) : Vector3.Up;
        for (int i = 0; i < count; i++) AddTrail(plumes, trails[_order[i]], new Color(lit), shadow, sun);
    }

    private void AddTrail(BoosterPlumes plumes, BoosterPlumes.Trail trail, Color lit, Vector4 shadow, Vector3 sun)
    {
        var ship = trail.Ship;
        int ports = ship.Ports?.Count ?? 0;
        if (ports == 0) { Stream(plumes, trail, default, ship.Radius * 0.12f, true, lit, shadow, sun, 0); return; }
        for (int i = 0; i < ports; i++)
        {
            var port = ship.Ports![i];
            if (port.Smoke) Stream(plumes, trail, port, MathF.Min(MathF.Max(port.Radius * ship.ModelScale, 0.045f * ship.Radius), 0.22f * ship.Radius), false, lit, shadow, sun, i);
        }
    }

    private void Stream(BoosterPlumes plumes, BoosterPlumes.Trail trail, in ExhaustPort port, float width, bool centre, Color lit, Vector4 shadow, Vector3 sun, int number)
    {
        var ship = trail.Ship;
        var look = plumes.Look;
        float life = BoosterShape.SmokeSeconds(look);
        float flame = BoosterShape.FlameLength(look, BoosterShape.FlameRadius(centre ? width : port.Radius * ship.ModelScale, ship.Radius), ship.Radius);
        float speed = BoosterShape.SmokeLengths(look) * flame / life;
        // The own ship from behind: nothing between the camera and the ship, so that neither it nor what is ahead is covered.
        float clear = ship.Own ? Vector3.Distance(ship.Position - _world, _eye) : 0f;
        Vector3 before = default;
        for (int i = 0; i < trail.Count; i++)
        {
            ref readonly var puff = ref trail[i];
            float age = plumes.Now - puff.Born, part = age / life;
            var offset = centre ? puff.Back * (ship.Radius * ShipEngineTrailParticles.AftCenterFraction) : Offset(puff.Right, puff.Up, puff.Back, port, ship.ModelScale);
            uint hash = EnhancedVfx.Hash((uint)(puff.Number * 8 + number + 1));
            float a = (hash & 1023) / 1023f, b = ((hash >> 10) & 1023) / 1023f, c = ((hash >> 20) & 1023) / 1023f;
            float size = BoosterShape.PuffRadius(look, Math.Clamp(part, 0f, 1f), width, ship.Radius);
            // Each puff drifts a little to its own side as it grows.
            var drift = (puff.Right * (a - 0.5f) + puff.Up * (b - 0.5f)) * (size - width) * 0.8f;
            var at = puff.Position - _world + offset + (puff.Velocity + puff.Back * speed) * age + drift;
            var last = before; bool first = i == 0; before = at;
            if (part >= 1f || part < 0f) continue;
            var to = at - _eye;
            float distance = to.Length();
            if (distance < 1e-3f || Vector3.Dot(to, _forward) < -size) continue;
            float flames = age * speed / flame;
            float density = BoosterShape.PuffDensity(look, part, flames) * BoosterShape.Light(puff.Power);
            float pixels = size / (_pixelAtUnit * distance);
            // A stream needs fewer cards when it is small. Every second one fades out and the others grow denser.
            float keep = Simple ? 0f : EffectLooks.Smooth(4f, 9f, pixels);
            density *= (puff.Number & 1) == 0 ? 1f + 0.8f * (1f - keep) : keep;
            density *= EffectLooks.Smooth(0.5f, 1.5f, pixels) * EffectLooks.Smooth(0.8f * size, 3.5f * size, distance);
            if (ship.Own) density *= 0.7f * EffectLooks.Smooth(0.30f, 0.75f, distance / MathF.Max(clear, 1f));
            if (Simple) density *= 0.55f;   // without the pattern's holes the same puffs look twice as thick
            if (density < 0.003f) continue;

            var away = to / distance;
            var step = first && trail.Count > 1 ? Vector3.Zero : at - last;
            var flow = first ? puff.Back : step;
            var along = flow - away * Vector3.Dot(flow, away);
            float seen = along.Length(), stretch = 1f;
            if (seen > 1e-3f * MathF.Max(flow.Length(), 1e-6f))
            {
                along /= seen;
                // As long as the way to the next puff asks for, so that there are no beads.
                if (!first) stretch = Math.Clamp(seen * (keep < 1f ? 2.6f : 1.5f) / size, 1f, 4f);
            }
            else along = _right;
            var across = Vector3.Cross(away, along);
            Card(at, along * (size * stretch), across * size, new Vector4(Vector3.Dot(sun, along), Vector3.Dot(sun, across), -Vector3.Dot(sun, away), BoosterShape.PuffHeat(look, flames)),
                new Vector4(stretch, Simple ? 0f : look == BoosterLook.Blaze ? 1f : 0.42f, density, c), part, plumes.Now, lit, shadow);
        }
    }

    private void Card(Vector3 at, Vector3 x, Vector3 y, Vector4 sun, Vector4 shape, float age, float now, Color lit, Vector4 shadow)
    {
        if ((_cardCount + 1) * 4 > _cards.Length) Array.Resize(ref _cards, _cards.Length * 2);
        int v = _cardCount++ * 4;
        float depth = Depth(at);
        for (int i = 0; i < 4; i++)
        {
            float u = (i & 1) * 2 - 1, w = 1 - (i >> 1) * 2;
            ref var p = ref _cards[v + i];
            p.Position = new Vector4(at + x * u + y * w, depth);
            p.Local = new Vector4(u, w, age, now); p.Eye = sun; p.Shape = shape; p.Bend = shadow; p.Main = lit;
        }
    }

    private void Indices(int cards)
    {
        int have = _cardIndices.Length / 6;
        if (have >= cards) return;
        int want = Math.Min(MaxCards, Math.Max(cards, Math.Max(have * 2, 64)));
        Array.Resize(ref _cardIndices, want * 6);
        for (int q = have; q < want; q++)
        {
            int i = q * 6, v = q * 4;
            _cardIndices[i] = (short)v; _cardIndices[i + 1] = (short)(v + 1); _cardIndices[i + 2] = (short)(v + 2);
            _cardIndices[i + 3] = (short)(v + 2); _cardIndices[i + 4] = (short)(v + 1); _cardIndices[i + 5] = (short)(v + 3);
        }
    }

    public void Dispose()
    {
        _noise.Dispose();
        _farSide.Dispose();
        _cullNone.Dispose();
    }
}
