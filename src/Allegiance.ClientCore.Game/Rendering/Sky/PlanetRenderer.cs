using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SK3B — draws the sector's planet with <c>Planet.fx</c>: a real globe on one square, lit by the sector's sun. It holds the maps of
/// one world only, the present sector's. They are read on a background thread, handed to the graphics card a slice per
/// frame, and the planet then fades in. Drawing allocates nothing.
/// </summary>
public sealed class PlanetRenderer : IDisposable
{
    public const string ShaderPath = "Content/Shaders/Planet.ogl.mgfxo";
    /// <summary>A full turn takes 40 minutes: visible when one looks for it.</summary>
    public const double DegreesPerSecond = 0.15;
    private const double DriftSeconds = 100, DriftLength = 0.05;
    private const int UploadBytesPerFrame = 1 << 20;
    private const float FadeSeconds = 0.8f;
    private struct Corner : IVertexType
    {
        public Vector3 Position, Ray;
        private static readonly VertexDeclaration Layout = new(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 0));
        readonly VertexDeclaration IVertexType.VertexDeclaration => Layout;
    }

    private static readonly short[] Indices = [0, 1, 2, 2, 1, 3];

    private readonly GraphicsDevice _gd;
    private readonly Effect _effect;
    private readonly HdCompressedUpload _gl;
    private readonly string _pack;
    private readonly EffectParameter _viewProj, _eye, _sun, _sunColour, _air, _haze, _soak, _shape, _cloudLight, _cloudDark, _dusk, _glowA, _glowB, _glowC, _turn, _drift, _show;
    private readonly EffectParameter[] _maps;
    private readonly EffectTechnique[] _techniques;
    private readonly Corner[] _corners = new Corner[4];
    private readonly SamplerState[] _samplers = new SamplerState[PlanetPack.Maps.Length];

    private PlanetWorld? _world;
    private CancellationTokenSource? _stop;
    private Task<PlanetMap?[]>? _reading;
    private HdCompressedUpload.Cube?[]? _cubes;
    private long _began, _shown;
    private bool _complete;
    private float _halfFace = 512f;
    private readonly HashSet<PlanetWorld> _failed = [];

    /// <param name="pack">The folder from <see cref="PlanetPack.Find"/>.</param>
    public PlanetRenderer(GraphicsDevice gd, Effect effect, HdCompressedUpload gl, string pack)
    {
        (_gd, _effect, _gl, _pack) = (gd, effect, gl, pack);
        (_viewProj, _eye, _sun, _sunColour) = (P("ViewProj"), P("Eye"), P("Sun"), P("SunColour"));
        (_air, _haze, _soak, _shape) = (P("Air"), P("Haze"), P("Soak"), P("Shape"));
        (_cloudLight, _cloudDark, _dusk) = (P("CloudLight"), P("CloudDark"), P("Dusk"));
        (_glowA, _glowB, _glowC, _turn, _drift, _show) = (P("GlowA"), P("GlowB"), P("GlowC"), P("Turn"), P("Drift"), P("Show"));
        _maps = [P("ColourTexture"), P("HeightTexture"), P("MaskTexture"), P("CloudTexture"), P("ThinTexture"), P("FlowTexture")];
        _techniques = [T("Ember"), T("Tempest"), T("Haven")];
        Build();
    }

    /// <summary>Drivers build a shader when it first draws, which takes a moment for one this long. Do it now, on one hidden pixel, not
    /// later in the frame in which the planet appears.</summary>
    private void Build()
    {
        var (targets, viewport, blend, depth, raster, sampler) = (_gd.GetRenderTargets(), _gd.Viewport, _gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState, _gd.SamplerStates[0]);
        using var pixel = new RenderTarget2D(_gd, 1, 1);
        _gd.SetRenderTarget(pixel);
        (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState) = (BlendState.AlphaBlend, DepthStencilState.None, RasterizerState.CullNone);
        foreach (var technique in _techniques)
        {
            _effect.CurrentTechnique = technique;
            _viewProj.SetValue(Matrix.Identity);
            technique.Passes[0].Apply();
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _corners, 0, 4, Indices, 0, 2);
        }
        _gd.SetRenderTargets(targets);
        (_gd.Viewport, _gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState, _gd.SamplerStates[0]) = (viewport, blend, depth, raster, sampler);
    }

    private EffectParameter P(string name) => _effect.Parameters[name] ?? throw new InvalidOperationException($"the planet shader has no {name}");
    private EffectTechnique T(string name) => _effect.Techniques[name] ?? throw new InvalidOperationException($"the planet shader has no technique {name}");

    /// <summary>Mission time: everybody in the game sees the same side.</summary>
    public double Seconds { get; set; }
    /// <summary>For weak cards: no long shadows of mountains and clouds. They take 15 of the texture reads per pixel.</summary>
    public bool Cheap { get; set; }
    /// <summary>For proofs: degrees turned since time 0, instead of from <see cref="Seconds"/>, and no share of the sector's own.</summary>
    internal double? Turned { get; set; }
    /// <summary>For proofs: the clock of clouds and lightning, instead of <see cref="Seconds"/>.</summary>
    internal double? Clock { get; set; }
    /// <summary>For proofs: brightness of the whole planet instead of <see cref="PlanetNumbers.DimIn"/>.</summary>
    internal float? Dim { get; set; }

    /// <summary>The planet is there and faded in.</summary>
    public bool Settled => _complete && Opacity >= 1f;
    public bool Failed(PlanetWorld world) => _failed.Contains(world);
    internal PlanetWorld? Loaded => _complete ? _world : null;
    /// <summary>Graphics memory of the maps, in bytes.</summary>
    public long TextureBytes { get; private set; }

    /// <summary>How much of the planet is there, 0..1.</summary>
    public float Opacity
    {
        get
        {
            if (_shown == 0) return 0f;
            float t = Math.Clamp((float)Stopwatch.GetElapsedTime(_shown).TotalSeconds / FadeSeconds, 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>Once per frame: the world of the present sector, or null. Loads what is wanted and frees what is not.</summary>
    public void Want(PlanetWorld? world)
    {
        if (world is { } broken && _failed.Contains(broken)) world = null;
        if (world != _world)
        {
            Free();
            _world = world;
            if (world is not { } next) return;
            _began = Stopwatch.GetTimestamp();
            _stop = new CancellationTokenSource();
            var (pack, stop) = (_pack, _stop.Token);
            _reading = Task.Run(() => PlanetPack.Read(pack, next, stop), stop);
        }
        if (_world is not { } now || _complete) return;
        try
        {
            if (_reading is { IsCompleted: true } done)
            {
                _reading = null;
                var maps = done.GetAwaiter().GetResult();
                _halfFace = maps[0]!.Size * 0.5f;
                _cubes = new HdCompressedUpload.Cube?[maps.Length];
                for (int i = 0; i < maps.Length; i++)
                    if (maps[i] is { } map) { _cubes[i] = new(_gl, _gd, map); TextureBytes += _cubes[i]!.Bytes; }
                return;   // the slices start with the next frame
            }
            if (_cubes is null) return;
            int left = UploadBytesPerFrame;
            foreach (var cube in _cubes)
            {
                if (cube is null || cube.Done) continue;
                left -= cube.Upload(left);
                if (left <= 0) return;
            }
            // Keep the textures, let go of the files.
            for (int i = 0; i < _cubes.Length; i++) (_ready[i], _cubes[i]) = (_cubes[i]?.Texture, null);
            _cubes = null;
            _complete = true;
            Console.WriteLine($"[planet] {now}: {TextureBytes / 1048576.0:0.0} MB of maps, ready {Stopwatch.GetElapsedTime(_began).TotalMilliseconds:0} ms after entering the sector");
        }
        catch (Exception e)
        {
            // Decoration: whatever is wrong with the files or the card, the game goes on with the map's own picture.
            Console.WriteLine($"[planet] {now} cannot be shown ({e.Message}): the map's own planet picture instead");
            _failed.Add(now);
            Free();
        }
    }
    private readonly TextureCube?[] _ready = new TextureCube?[PlanetPack.Maps.Length];

    private void Free()
    {
        _stop?.Cancel();
        (_stop, _reading, _world, _shown, _complete, TextureBytes) = (null, null, null, 0, false, 0);
        if (_cubes is not null) foreach (var cube in _cubes) cube?.Dispose();
        _cubes = null;
        for (int i = 0; i < _ready.Length; i++)
        {
            _maps[i].SetValue((Texture?)null);
            _ready[i]?.Dispose();
            _ready[i] = null;
        }
    }

    /// <summary>The planet's axes in the world: X and Z through the equator, Y through the north pole. (<paramref name="latitude"/>,
    /// <paramref name="longitude"/>) faces the viewer; north is up, rolled by <paramref name="roll"/>. All in degrees.</summary>
    internal static (Vec X, Vec Y, Vec Z) Axes(Vec direction, double latitude, double longitude, double roll)
    {
        var t = -direction;
        var up = Math.Abs(t.Z) > 0.98f ? Vec.UnitY : Vec.UnitZ;
        up = Vec.Normalize(up - t * Vec.Dot(up, t));
        const double toRadians = Math.PI / 180;
        var (sin, cos) = ((float)Math.Sin(roll * toRadians), (float)Math.Cos(roll * toRadians));
        up = up * cos + Vec.Cross(t, up) * sin;
        var east = Vec.Cross(up, t);
        var (sinLa, cosLa) = ((float)Math.Sin(latitude * toRadians), (float)Math.Cos(latitude * toRadians));
        var (sinLo, cosLo) = ((float)Math.Sin(longitude * toRadians), (float)Math.Cos(longitude * toRadians));
        // Place, east and north of the point that faces the viewer, in planet space.
        Vec d = new(cosLa * sinLo, sinLa, cosLa * cosLo), e = new(cosLo, 0, -sinLo), n = Vec.Cross(d, e);
        return (t * d.X + east * e.X + up * n.X, t * d.Y + east * e.Y + up * n.Y, t * d.Z + east * e.Z + up * n.Z);
    }

    /// <summary>How far the clouds are ahead of the ground. <paramref name="turned"/> counts all turns: cut to one turn, the clouds would
    /// jump each time the ground has gone round.</summary>
    internal static (float Cos, float Sin) CloudsAhead(double turned, double drift)
    {
        double ahead = -turned * drift * Math.PI / 180;
        return ((float)Math.Cos(ahead), (float)Math.Sin(ahead));
    }

    /// <summary>The sky's planet slot: after the sun's disc, before its glow.</summary>
    public void Draw(SkyDraw sky)
    {
        // Seen through an aleph another sector has no planet: only the present sector's maps are in memory.
        if (sky.Glimpse || !_complete || sky.Look.Planet is not { } planet || planet.World != _world) return;
        if (_shown == 0) _shown = Stopwatch.GetTimestamp();
        var numbers = PlanetNumbers.Of(planet.World);
        double seconds = Clock ?? Seconds;
        double turned = Turned ?? seconds * DegreesPerSecond;
        var (x, y, z) = Axes(planet.Direction, numbers.Latitude, numbers.Facing + (Turned is null ? planet.Longitude : 0) - turned, numbers.Roll);
        Vector3 Local(Vec v) => new(Vec.Dot(v, x), Vec.Dot(v, y), Vec.Dot(v, z));

        // Far enough away that a globe of radius 1 has the planet's width.
        float distance = 1f / MathF.Sin(planet.HalfAngle), reach = MathF.Tan(MathF.Asin(Math.Min(numbers.Top * 1.002f / distance, 0.995f)));
        var side = Vec.Normalize(Vec.Cross(Math.Abs(planet.Direction.Z) > 0.9f ? Vec.UnitX : Vec.UnitZ, planet.Direction));
        var top = Vec.Cross(planet.Direction, side);
        for (int i = 0; i < 4; i++)
        {
            var ray = planet.Direction + side * ((2 * (i & 1) - 1) * reach) + top * ((2 * (i >> 1) - 1) * reach);
            _corners[i].Position = new Vector3(ray.X, ray.Y, ray.Z) * 5000f;
            _corners[i].Ray = Local(ray);
        }

        _viewProj.SetValue(sky.View * sky.Projection);
        _eye.SetValue(new Vector4(Local(-planet.Direction) * distance, 2f / (sky.Projection.M22 * Math.Max(1, _gd.Viewport.Height))));
        _sun.SetValue(new Vector4(Local(sky.Look.SunDirection), numbers.Sun.X));
        // The sun's own colour on it, half as strong and at the same brightness: a tint, not another painting.
        var light = SunProfile.CoreColour(sky.Look.Sun.Glow);
        light *= light;
        light = Vec.Lerp(Vec.One, light, 0.5f);
        light /= Math.Max(SkyMath.Luminance(light), 0.05f);
        _sunColour.SetValue(new Vector4(light.X, light.Y, light.Z, numbers.Sun.Y));
        _air.SetValue(Xna(numbers.Air)); _haze.SetValue(Xna(numbers.Haze)); _soak.SetValue(Xna(numbers.Soak)); _shape.SetValue(Xna(numbers.Shape));
        _cloudLight.SetValue(Xna(numbers.CloudLight)); _cloudDark.SetValue(Xna(numbers.CloudDark)); _dusk.SetValue(Xna(numbers.Dusk));
        _glowA.SetValue(Xna(numbers.GlowA)); _glowB.SetValue(new Vector4(numbers.GlowB.X, numbers.GlowB.Y, numbers.GlowB.Z, 0f));
        _glowC.SetValue(new Vector4(numbers.GlowC.X, numbers.GlowC.Y, numbers.GlowC.Z, (float)(seconds % 4096)));
        var ahead = CloudsAhead(turned, numbers.Drift);
        _turn.SetValue(new Vector4(ahead.Cos, ahead.Sin, _halfFace, Cheap ? 0f : 1f));
        double part = seconds / DriftSeconds;
        double first = part - Math.Floor(part), second = part + 0.5 - Math.Floor(part + 0.5);
        _drift.SetValue(new Vector4((float)((first - 0.5) * DriftLength), (float)((second - 0.5) * DriftLength), (float)Math.Abs(2 * first - 1), 0f));
        _show.SetValue(new Vector4(Dim ?? numbers.DimIn(sky.Look), Opacity, 0f, 0f));
        for (int i = 0; i < _maps.Length; i++) { _maps[i].SetValue(_ready[i]); _samplers[i] = _gd.SamplerStates[i]; }

        _effect.CurrentTechnique = _techniques[(int)planet.World];
        _gd.BlendState = BlendState.AlphaBlend;   // premultiplied
        _gl.Seamless(true);
        try
        {
            _effect.CurrentTechnique.Passes[0].Apply();
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _corners, 0, 4, Indices, 0, 2);
        }
        finally
        {
            _gl.Seamless(false);
            for (int i = 0; i < _maps.Length; i++) { _gd.Textures[i] = null; _gd.SamplerStates[i] = _samplers[i]; }
        }
    }

    private static Vector4 Xna(System.Numerics.Vector4 v) => new(v.X, v.Y, v.Z, v.W);

    public void Dispose() => Free();   // the effect belongs to the shader cache
}
