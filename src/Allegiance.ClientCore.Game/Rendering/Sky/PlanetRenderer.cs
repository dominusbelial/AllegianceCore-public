using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SK3B — draws the sector's planet with <c>Planet.fx</c>: a real globe on one square, lit by the sector's sun. It holds the maps of
/// one world only, the present sector's. They are read on a background thread, handed to the graphics card a slice per
/// frame, and the planet then fades in. Drawing allocates nothing. SK3D: Rust has a form of the shader of its own, and Shatter a renderer
/// (<see cref="ShatterRenderer"/>); both are made when such a sector is first entered.
/// </summary>
public sealed class PlanetRenderer : IDisposable
{
    public const string ShaderPath = "Content/Shaders/Planet.ogl.mgfxo", RustShaderPath = "Content/Shaders/PlanetRust.ogl.mgfxo";
    /// <summary>A full turn takes 40 minutes: visible when one looks for it.</summary>
    public const double DegreesPerSecond = 0.15;
    private const double DriftSeconds = 100, DriftLength = 0.05;
    /// <summary>The maps go to the graphics card in small pieces for this long in each frame: how long a piece takes differs by ten times.</summary>
    private const int UploadPiece = 1 << 18;
    private const double UploadMs = 1.5;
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

    /// <summary>The planet shader, or its form for Rust, with its parameters.</summary>
    private sealed class Air(Effect effect)
    {
        public readonly Effect Effect = effect;
        public readonly EffectParameter ViewProj = P(effect, "ViewProj"), Eye = P(effect, "Eye"), Sun = P(effect, "Sun"), SunColour = P(effect, "SunColour"),
            AirMix = P(effect, "Air"), Haze = P(effect, "Haze"), Soak = P(effect, "Soak"), Shape = P(effect, "Shape"), CloudLight = P(effect, "CloudLight"),
            CloudDark = P(effect, "CloudDark"), Dusk = P(effect, "Dusk"), GlowA = P(effect, "GlowA"), GlowB = P(effect, "GlowB"), GlowC = P(effect, "GlowC"),
            Turn = P(effect, "Turn"), Drift = P(effect, "Drift"), Show = P(effect, "Show");
        /// <summary>In the order of the shader's textures, and which of <see cref="PlanetPack.Maps"/> each one is.</summary>
        public readonly EffectParameter[] Maps = [P(effect, "ColourTexture"), P(effect, "HeightTexture"), P(effect, "MaskTexture"), P(effect, "CloudTexture"),
            P(effect, "ThinTexture"), P(effect, "FlowTexture"), .. effect.Parameters["RoughTexture"] is { } rough ? new[] { rough } : []];
        private static EffectParameter P(Effect effect, string name) => effect.Parameters[name] ?? throw new InvalidOperationException($"the planet shader has no {name}");
    }

    private readonly GraphicsDevice _gd;
    private readonly HdCompressedUpload _gl;
    private readonly string _pack;
    private readonly Func<string, Effect?> _shader;
    private readonly Air _first;
    private Air? _rust;
    private ShatterRenderer? _shatter;
    private readonly EffectTechnique?[] _techniques = new EffectTechnique?[4];
    private readonly Corner[] _corners = new Corner[4];
    private readonly SamplerState[] _samplers = new SamplerState[PlanetPack.Maps.Length];

    private PlanetWorld? _world;
    private CancellationTokenSource? _stop;
    private Task<(PlanetMap?[] Maps, Vec[]? Globe)>? _reading;
    private PlanetMap?[]? _coming;   // BR1 — on a page: what has come so far
    private HdCompressedUpload.Cube?[]? _cubes;
    private long _began, _shown;
    private bool _complete;
    private float _halfFace = 512f;
    private readonly HashSet<PlanetWorld> _failed = [];

    /// <param name="shader">Loads a compiled shader by its path, or gives null.</param>
    /// <param name="pack">The folder from <see cref="PlanetPack.Find"/>.</param>
    public PlanetRenderer(GraphicsDevice gd, Func<string, Effect?> shader, HdCompressedUpload gl, string pack)
    {
        (_gd, _shader, _gl, _pack) = (gd, shader, gl, pack);
        _first = new(shader(ShaderPath) ?? throw new InvalidOperationException("the planet shader is unavailable"));
        for (int i = 0; i < 3; i++) _techniques[i] = T(_first.Effect, ((PlanetWorld)i).ToString());
        Build(_first, _techniques.AsSpan(0, 3));
    }

    /// <summary>Drivers build a shader when it first draws, which takes a moment for one this long. Do it now, on one hidden pixel, not
    /// later in the frame in which the planet appears.</summary>
    private void Build(Air air, ReadOnlySpan<EffectTechnique?> techniques)
    {
        var (targets, viewport, blend, depth, raster, sampler) = (_gd.GetRenderTargets(), _gd.Viewport, _gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState, _gd.SamplerStates[0]);
        using var pixel = new RenderTarget2D(_gd, 1, 1);
        _gd.SetRenderTarget(pixel);
        (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState) = (BlendState.AlphaBlend, DepthStencilState.None, RasterizerState.CullNone);
        foreach (var technique in techniques)
        {
            air.Effect.CurrentTechnique = technique;
            air.ViewProj.SetValue(Matrix.Identity);
            technique!.Passes[0].Apply();
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _corners, 0, 4, Indices, 0, 2);
        }
        _gd.SetRenderTargets(targets);
        (_gd.Viewport, _gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState, _gd.SamplerStates[0]) = (viewport, blend, depth, raster, sampler);
    }

    private static EffectTechnique T(Effect effect, string name) => effect.Techniques[name] ?? throw new InvalidOperationException($"the planet shader has no technique {name}");

    /// <summary>What Rust or Shatter needs besides its maps. In the frame its maps are read: the planet is not there yet.</summary>
    private void Prepare(PlanetWorld world, Vec[]? globe)
    {
        if (world == PlanetWorld.Rust && _rust is null)
        {
            var rust = new Air(_shader(RustShaderPath) ?? throw new InvalidOperationException("its shader is unavailable"));
            _techniques[(int)world] = T(rust.Effect, "Rust");
            Build(rust, _techniques.AsSpan((int)world, 1));
            _rust = rust;
        }
        if (globe is not null)
            _shatter = new(_gd, _shader(ShatterRenderer.ShaderPath) ?? throw new InvalidOperationException("its shader is unavailable"), globe);
    }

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
    /// <summary>Neither the sector's world nor the one an older pack has for it can be shown.</summary>
    public bool Failed(PlanetLook planet) => _failed.Contains(planet.World) && _failed.Contains(planet.Older);
    internal PlanetWorld? Loaded => _complete ? _world : null;
    /// <summary>The world asked for last, loaded or not.</summary>
    internal PlanetWorld? Wanted => _world;

    /// <summary>The viewer has just come here: a planet that is ready is simply there. Only one that is late fades in.</summary>
    internal void Arrive() { if (_complete) _shown = 1; }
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
    /// <param name="older">The world to show when the pack does not have <paramref name="world"/>.</param>
    public void Want(PlanetWorld? world, PlanetWorld? older = null)
    {
        if (world is { } broken && _failed.Contains(broken)) world = older;
        if (world is { } both && _failed.Contains(both)) world = null;
        if (world != _world)
        {
            Free();
            _world = world;
            if (world is not { } next) return;
            _began = Stopwatch.GetTimestamp();
            if (ContentFiles.ComesInPacks) { _coming = new PlanetMap?[PlanetPack.Maps.Length]; return; }   // BR1
            _stop = new CancellationTokenSource();
            var (pack, stop, gl) = (_pack, _stop.Token, _gl);
            _reading = Task.Run(() =>
            {
                var maps = PlanetPack.Read(pack, next, stop);
                foreach (var map in maps) if (map is not null) gl.Prepare(map.Data.AsSpan(PlanetMap.Header), map.Bc, opaque: false);
                return (maps, next == PlanetWorld.Shatter ? ShatterMesh.Corners(maps[1]!, PlanetNumbers.Of(next).Shape.X) : null);
            }, stop);
        }
        if (_world is not { } now || _complete) return;
        try
        {
            if (_coming is { } coming && PlanetPack.ReadNext(now, coming))
            {
                _coming = null;
                if (now == PlanetWorld.Shatter) _globe = (coming, ShatterMesh.Steps(coming[1]!, PlanetNumbers.Of(now).Shape.X).GetEnumerator());
                else _reading = Task.FromResult((coming, (System.Numerics.Vector3[]?)null));
            }
            if (_globe is { } making)
            {
                if (!making.Steps.MoveNext() || making.Steps.Current is not { } corners) return;   // one piece in each picture
                _globe = null;
                _reading = Task.FromResult((making.Maps, (System.Numerics.Vector3[]?)corners));
            }
            if (_reading is { IsCompleted: true } done)
            {
                _reading = null;
                var (maps, globe) = done.GetAwaiter().GetResult();
                _halfFace = maps[0]!.Width * 0.5f;
                Prepare(now, globe);
                _cubes = new HdCompressedUpload.Cube?[maps.Length];
                for (int i = 0; i < maps.Length; i++)
                    if (maps[i] is { } map) { _cubes[i] = new(_gl, _gd, map); TextureBytes += _cubes[i]!.Bytes; }
                return;   // the slices start with the next frame
            }
            if (_cubes is null) return;
            long started = Stopwatch.GetTimestamp();
            foreach (var cube in _cubes)
                while (cube is { Done: false })
                {
                    cube.Upload(UploadPiece);
                    if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= UploadMs) return;
                }
            // Keep the textures, let go of the files.
            for (int i = 0; i < _cubes.Length; i++) (_ready[i], _cubes[i]) = (_cubes[i]?.Texture, null);
            _cubes = null;
            _complete = true;
            Console.WriteLine($"[planet] {now}: {TextureBytes / 1048576.0:0.0} MB of maps, ready {Stopwatch.GetElapsedTime(_began).TotalMilliseconds:0} ms after it was asked for");
        }
        catch (Exception e)
        {
            // Decoration: whatever is wrong with the files or the card, the game goes on with the map's own picture.
            string instead = older is { } known && known != now && !_failed.Contains(known) ? known.ToString() : "the map's own planet picture";
            Console.WriteLine($"[planet] {now} cannot be shown ({e.Message}): {instead} instead");
            _failed.Add(now);
            Free();
        }
    }
    private (PlanetMap?[] Maps, IEnumerator<System.Numerics.Vector3[]?> Steps)? _globe;
    private readonly Texture?[] _ready = new Texture?[PlanetPack.Maps.Length];

    private void Free()
    {
        _stop?.Cancel();
        (_stop, _reading, _world, _shown, _complete, TextureBytes) = (null, null, null, 0, false, 0);
        if (_cubes is not null) foreach (var cube in _cubes) cube?.Dispose();
        _cubes = null;
        (_coming, _globe) = (null, null);
        _shatter?.Dispose();
        _shatter = null;
        for (int i = 0; i < _ready.Length; i++)
        {
            if (i < _first.Maps.Length) _first.Maps[i].SetValue((Texture?)null);
            if (i < _rust?.Maps.Length) _rust.Maps[i].SetValue((Texture?)null);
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
        if (sky.Glimpse || !_complete || sky.Look.Planet is not { } planet || _world is not { } world || world != planet.World && world != planet.Older) return;
        if (_shown == 0) _shown = Stopwatch.GetTimestamp();
        var numbers = PlanetNumbers.Of(world);
        double seconds = Clock ?? Seconds;
        double turned = Turned ?? seconds * DegreesPerSecond;
        var (x, y, z) = Axes(planet.Direction, numbers.Latitude, numbers.Facing + (Turned is null ? planet.Longitude : 0) - turned, numbers.Roll);
        Vector3 Local(Vec v) => new(Vec.Dot(v, x), Vec.Dot(v, y), Vec.Dot(v, z));

        // The sun's own colour on it, half as strong and at the same brightness: a tint, not another painting.
        var light = SunProfile.CoreColour(sky.Look.Sun.Glow);
        light *= light;
        light = Vec.Lerp(Vec.One, light, 0.5f);
        light /= Math.Max(SkyMath.Luminance(light), 0.05f);
        float pixel = 2f / (sky.Projection.M22 * Math.Max(1, _gd.Viewport.Height)), dim = Dim ?? numbers.DimIn(sky.Look);
        if (_shatter is not null)
        {
            for (int i = 0; i < 4; i++) _samplers[i] = _gd.SamplerStates[i];
            _gl.Seamless(true);
            try { _shatter.Draw(sky, planet, new((x, y, z), numbers, light, turned, pixel, _halfFace, dim, Opacity, Cheap), _ready); }
            finally
            {
                _gl.Seamless(false);
                for (int i = 0; i < 4; i++) { _gd.Textures[i] = null; _gd.SamplerStates[i] = _samplers[i]; }
            }
            return;
        }
        var air = world == PlanetWorld.Rust ? _rust! : _first;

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

        air.ViewProj.SetValue(sky.View * sky.Projection);
        air.Eye.SetValue(new Vector4(Local(-planet.Direction) * distance, pixel));
        air.Sun.SetValue(new Vector4(Local(sky.Look.SunDirection), numbers.Sun.X));
        air.SunColour.SetValue(new Vector4(light.X, light.Y, light.Z, numbers.Sun.Y));
        air.AirMix.SetValue(Xna(numbers.Air)); air.Haze.SetValue(Xna(numbers.Haze)); air.Soak.SetValue(Xna(numbers.Soak)); air.Shape.SetValue(Xna(numbers.Shape));
        air.CloudLight.SetValue(Xna(numbers.CloudLight)); air.CloudDark.SetValue(Xna(numbers.CloudDark)); air.Dusk.SetValue(Xna(numbers.Dusk));
        air.GlowA.SetValue(Xna(numbers.GlowA)); air.GlowB.SetValue(new Vector4(numbers.GlowB.X, numbers.GlowB.Y, numbers.GlowB.Z, numbers.Glint));
        air.GlowC.SetValue(new Vector4(numbers.GlowC.X, numbers.GlowC.Y, numbers.GlowC.Z, (float)(seconds % 4096)));
        var ahead = CloudsAhead(turned, numbers.Drift);
        air.Turn.SetValue(new Vector4(ahead.Cos, ahead.Sin, _halfFace, Cheap ? 0f : 1f));
        double part = seconds / DriftSeconds;
        double first = part - Math.Floor(part), second = part + 0.5 - Math.Floor(part + 0.5);
        air.Drift.SetValue(new Vector4((float)((first - 0.5) * DriftLength), (float)((second - 0.5) * DriftLength), (float)Math.Abs(2 * first - 1), 0f));
        air.Show.SetValue(new Vector4(dim, Opacity, 0f, 0f));
        for (int i = 0; i < air.Maps.Length; i++) { air.Maps[i].SetValue(_ready[i]); _samplers[i] = _gd.SamplerStates[i]; }

        var technique = air.Effect.CurrentTechnique = _techniques[(int)world]!;
        _gd.BlendState = BlendState.AlphaBlend;   // premultiplied
        _gl.Seamless(true);
        try
        {
            technique.Passes[0].Apply();
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _corners, 0, 4, Indices, 0, 2);
        }
        finally
        {
            _gl.Seamless(false);
            for (int i = 0; i < air.Maps.Length; i++) { _gd.Textures[i] = null; _gd.SamplerStates[i] = _samplers[i]; }
        }
    }

    private static Vector4 Xna(System.Numerics.Vector4 v) => new(v.X, v.Y, v.Z, v.W);

    public void Dispose() => Free();   // the effect belongs to the shader cache
}
